using System.Numerics;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;

namespace Reclave.Rendering;

/// <summary>A vertex of the fog passes: where, the colour it carries (alpha 255) and where it reads the fog table.</summary>
public readonly record struct FogVertex(Vector3 Position, uint Color, float TableCoordinate);

/// <summary>What a range of <see cref="FogVolumeGeometry"/> draws: the fog over a fog leaf's faces or a fog portal, blended or added.</summary>
public enum FogPass
{
    Faces,
    AddedFaces,
    Portals,
    AddedPortals,
}

/// <summary>
/// The fog passes of a frame, rebuilt by <see cref="FogVolumes.Build"/>: one vertex list and an index
/// list of triangles for each <see cref="FogPass"/>. The lists keep their storage between frames.
/// </summary>
public sealed class FogVolumeGeometry
{
    private readonly List<int>[] _indices = [[], [], [], []];

    public List<FogVertex> Vertices { get; } = [];

    /// <summary>Triangles of a pass, three vertex numbers each.</summary>
    public List<int> Indices(FogPass pass) => _indices[(int)pass];

    /// <summary>Fog leaves the frame drew, and fog portals.</summary>
    public int Leaves { get; internal set; }

    public int Portals { get; internal set; }

    public bool IsEmpty => Vertices.Count == 0;

    public void Clear()
    {
        Vertices.Clear();
        foreach (var list in _indices)
        {
            list.Clear();
        }

        Leaves = 0;
        Portals = 0;
    }
}

/// <summary>
/// The volumetric fog of a world's BSP model (CXR_Model_BSP, WBSPFog.cpp; analysis/engine/fog-volumes.md).
/// Every visible portal leaf whose medium has the fog flag gets two passes over what is already drawn:
/// its faces again in the fog's colour, as much of it as lies between each vertex and the eye; and,
/// while the eye is on the leaf's side of one of its fog portals and the leaf behind the portal is
/// visible, the portal's faces (FOGPORTALS) the same way, which fogs what the leaf looks out at.
/// A plain medium counts the whole path from vertex to eye below the top of its layer and is read on
/// the hardware path (the linearnhf vertex program, one amount per vertex); a clipfog medium counts
/// only the pieces of the path inside the fog leaves connected to the leaf, tracing the path down the
/// BSP tree (the software path, 100B83A0), and stores a colour per vertex.
/// </summary>
public sealed class FogVolumes
{
    /// <summary>Fog_GetVisiblePortals (MXR.dll 100B86A0) takes at most 32 fog portals of a leaf.</summary>
    public const int MaxPortalsPerLeaf = 32;

    private readonly BspModel _model;
    private readonly BspPortals _portals;
    private readonly FogLeaf[] _leaves;
    private readonly int[] _region;
    private readonly FogMedium[] _media;
    private readonly int[] _stamp;
    private readonly int[] _slot;
    private readonly int _tableWidth;
    private readonly int[] _splineFrame;
    private readonly SplineGrid _grid = new();
    private int _pass;
    private int _frame;
    private int _traceRegion;

    private FogVolumes(BspModel model, BspPortals portals, FogLeaf[] leaves, int[] region, FogMedium[] media, int tableWidth)
    {
        _model = model;
        _portals = portals;
        _leaves = leaves;
        _region = region;
        _media = media;
        _tableWidth = tableWidth;
        _stamp = new int[model.Vertices.Count];
        _slot = new int[model.Vertices.Count];
        _splineFrame = new int[model.SplineBrushes.Count];
    }

    /// <summary>The fog leaves: portal leaf, its medium, its drawn faces and its portals with a fog portal.</summary>
    public IReadOnlyList<FogLeaf> Leaves => _leaves;

    /// <summary>
    /// The fog of <paramref name="model"/>, or null when it has no portal leaf in a fog medium.
    /// <paramref name="tableWidth"/> is the width of SPECIAL_FOGTABLE, which the software path's
    /// coordinates are cut to.
    /// </summary>
    public static FogVolumes? Of(BspModel model, int tableWidth = 8)
    {
        if (model.Portals is not { } portals)
        {
            return null;
        }

        var leafCount = Math.Min(portals.LeafCount, portals.Leaves.Count);
        var region = new int[leafCount];
        Array.Fill(region, -1);
        for (var leaf = 1; leaf < leafCount; leaf++)
        {
            if (IsFog(portals.Leaves[leaf]) && region[leaf] < 0)
            {
                Flood(model, portals, leaf, leaf, region);
            }
        }

        var faces = new List<int>?[leafCount];
        CollectFaces(model, region, faces);
        var splines = new List<int>?[leafCount];
        CollectSplines(model, region, splines);
        var media = new FogMedium[leafCount];
        var leaves = new List<FogLeaf>();
        for (var leaf = 1; leaf < leafCount; leaf++)
        {
            var record = portals.Leaves[leaf];
            if (!IsFog(record) || (uint)record.Medium >= (uint)model.Mediums.Count)
            {
                continue;
            }

            var fogPortals = new List<int>();
            for (var i = 0; i < record.PortalCount; i++)
            {
                var portal = portals.LeafPortals[record.FirstPortal + i];
                if (portals.Portals[portal].FogPortal != 0)
                {
                    fogPortals.Add(portal);
                }
            }

            media[leaf] = FogMedium.From(model.Mediums[record.Medium]);
            leaves.Add(new FogLeaf(leaf, media[leaf], [.. (faces[leaf] ?? []).Distinct()], [.. fogPortals], [.. splines[leaf] ?? []]));
        }

        return leaves.Count == 0 ? null : new FogVolumes(model, portals, [.. leaves], region, media, tableWidth);
    }

    /// <summary>
    /// Builds the fog passes seen from <paramref name="eye"/> into <paramref name="output"/>:
    /// <paramref name="visibleLeaves"/> are the portal leaves the frame sees (null: all of them).
    /// </summary>
    public void Build(Vector3 eye, IReadOnlyList<bool>? visibleLeaves, FogVolumeGeometry output, SplineFaceSource? splines = null)
    {
        output.Clear();
        if (++_frame == int.MaxValue)
        {
            Array.Clear(_splineFrame);
            _frame = 1;
        }

        foreach (var leaf in _leaves)
        {
            if (!Visible(visibleLeaves, leaf.Leaf))
            {
                continue;
            }

            output.Leaves++;
            NextPass();
            var faces = output.Indices(leaf.Medium.Additive ? FogPass.AddedFaces : FogPass.Faces);
            foreach (var face in leaf.Faces)
            {
                var record = _model.Faces[face];
                Fan(output, faces, leaf, eye, record.FirstIndex, record.VertexCount);
            }

            // 100C42D0, 100C2AE0: a curved brush is drawn once a frame, in the medium of the leaf that
            // draws it, and in a fog medium its faces get the same second pass (10066850).
            if (splines is not null)
            {
                foreach (var brush in leaf.Splines)
                {
                    if (_splineFrame[brush] == _frame)
                    {
                        continue;
                    }

                    _splineFrame[brush] = _frame;
                    for (var face = 0; face < _model.SplineBrushes[brush].Faces.Count; face++)
                    {
                        if (splines(brush, face, _grid))
                        {
                            Patch(output, faces, leaf, eye, _grid);
                        }
                    }
                }
            }

            var drawn = 0;
            foreach (var number in leaf.Portals)
            {
                var portal = _portals.Portals[number];
                if (!Sees(portal, leaf.Leaf, eye, visibleLeaves))
                {
                    continue;
                }

                if (drawn == MaxPortalsPerLeaf)
                {
                    break;
                }

                drawn++;
                output.Portals++;
                var fog = _portals.FogPortals.Portals[portal.FogPortal];
                var indices = output.Indices(leaf.Medium.Additive ? FogPass.AddedPortals : FogPass.Portals);
                for (var f = fog.FirstFace; f < fog.FirstFace + fog.FaceCount; f++)
                {
                    var face = _portals.FogPortals.Faces[f];
                    Fan(output, indices, leaf, eye, face.FirstIndex, face.VertexCount);
                }
            }
        }
    }

    /// <summary>
    /// Whether a fog portal of <paramref name="leaf"/> is drawn (100B86A0): the eye is on the leaf's side of
    /// the portal's plane, or on it, and the leaf on its other side is visible.
    /// </summary>
    public bool Sees(in BspPortal portal, int leaf, Vector3 eye, IReadOnlyList<bool>? visibleLeaves)
    {
        var plane = _model.Planes[portal.Plane];
        var distance = Vector3.Dot(plane.Normal, eye) + plane.D;
        var front = _model.Nodes[portal.FrontNode].PortalLeaf;
        var back = _model.Nodes[portal.BackNode].PortalLeaf;
        int other;
        if (back == leaf)
        {
            distance = -distance;
            other = front;
        }
        else
        {
            other = back;
        }

        return distance >= 0 && Visible(visibleLeaves, other);
    }

    /// <summary>
    /// The colour and the fog table coordinate of a vertex of <paramref name="leaf"/> seen from <paramref name="eye"/>.
    /// </summary>
    public (uint Color, float TableCoordinate) VertexFog(FogLeaf leaf, Vector3 vertex, Vector3 eye)
    {
        if (!leaf.Medium.Clip)
        {
            // The linearnhf vertex program: the medium's colour, the amount itself as the coordinate.
            return (leaf.Medium.Color | 0xFF000000, leaf.Medium.Amount(vertex, eye));
        }

        _traceRegion = _region[leaf.Leaf];
        var traced = Trace(1, vertex, eye);
        return (traced | 0xFF000000, FogMedium.TableCoordinate(traced >> 24, _tableWidth));
    }

    /// <summary>
    /// The fog along the path through the BSP tree (100B83A0): the path splits at each node's plane (a point on
    /// it goes behind); a structural leaf in the leaf's fog region adds its piece (100B7D80), any other leaf none.
    /// </summary>
    private uint Trace(int index, Vector3 start, Vector3 end)
    {
        if (index == 0)
        {
            return 0;
        }

        var node = _model.Nodes[index];
        if (node.IsStructuralLeaf)
        {
            var leaf = node.PortalLeaf;
            if ((uint)leaf >= (uint)_region.Length || _region[leaf] != _traceRegion)
            {
                return 0;
            }

            return _media[leaf].PathColor(start, end);
        }

        if (node.IsLeaf)
        {
            return 0;
        }

        var plane = _model.Planes[node.Plane];
        var a = Vector3.Dot(plane.Normal, start) + plane.D;
        var b = Vector3.Dot(plane.Normal, end) + plane.D;
        var startSide = a <= 0 ? 2 : 1;
        var endSide = b <= 0 ? 2 : 1;
        switch (startSide | endSide)
        {
            case 1:
                return Trace(node.Front, start, end);
            case 2:
                return Trace(node.Back, start, end);
        }

        if ((node.Front == 0 && node.Back == 0) || b - a == 0)
        {
            return 0;
        }

        var middle = Vector3.Lerp(start, end, -(a / (b - a)));
        var (first, second) = startSide == 1 ? (node.Front, node.Back) : (node.Back, node.Front);
        var near = first != 0 ? Trace(first, start, middle) : 0;
        var far = second != 0 ? Trace(second, middle, end) : 0;
        return near == 0 ? far : far == 0 ? near : FogMedium.Combine(near, far);
    }

    // Polygon vertices of VERTEXINDICES from first, as a fan; each vertex is fogged once per leaf and pass.
    private void Fan(FogVolumeGeometry output, List<int> indices, FogLeaf leaf, Vector3 eye, int first, int count)
    {
        var v0 = Vertex(output, leaf, eye, _model.VertexIndices[first]);
        var previous = Vertex(output, leaf, eye, _model.VertexIndices[first + 1]);
        for (var i = 2; i < count; i++)
        {
            var next = Vertex(output, leaf, eye, _model.VertexIndices[first + i]);
            indices.Add(v0);
            indices.Add(previous);
            indices.Add(next);
            previous = next;
        }
    }

    // A tessellated spline face: its own vertices, the triangles in the order the frame draws them.
    private void Patch(FogVolumeGeometry output, List<int> indices, FogLeaf leaf, Vector3 eye, SplineGrid grid)
    {
        var first = output.Vertices.Count;
        foreach (var position in grid.Positions)
        {
            var (color, coordinate) = VertexFog(leaf, position, eye);
            output.Vertices.Add(new FogVertex(position, color, coordinate));
        }

        foreach (var (a, b, c) in grid.Triangles())
        {
            indices.Add(first + a);
            indices.Add(first + b);
            indices.Add(first + c);
        }
    }

    private int Vertex(FogVolumeGeometry output, FogLeaf leaf, Vector3 eye, int vertex)
    {
        if (_stamp[vertex] == _pass)
        {
            return _slot[vertex];
        }

        var position = _model.Vertices[vertex];
        var (color, coordinate) = VertexFog(leaf, position, eye);
        _stamp[vertex] = _pass;
        _slot[vertex] = output.Vertices.Count;
        output.Vertices.Add(new FogVertex(position, color, coordinate));
        return _slot[vertex];
    }

    private void NextPass()
    {
        if (++_pass == int.MaxValue)
        {
            Array.Clear(_stamp);
            _pass = 1;
        }
    }

    private static bool Visible(IReadOnlyList<bool>? visibleLeaves, int leaf) =>
        visibleLeaves is null || ((uint)leaf < (uint)visibleLeaves.Count && visibleLeaves[leaf]);

    private static bool IsFog(in BspPortalLeaf leaf) => (leaf.MediumFlags & (int)MediumFlags.Fog) != 0;

    // EnableWithPortalFloodFill (100C0920): the fog leaves reachable from a fog leaf through portals, open or not.
    private static void Flood(BspModel model, BspPortals portals, int start, int region, int[] regions)
    {
        var pending = new Stack<int>();
        regions[start] = region;
        pending.Push(start);
        while (pending.TryPop(out var leaf))
        {
            var record = portals.Leaves[leaf];
            for (var i = 0; i < record.PortalCount; i++)
            {
                var portal = portals.Portals[portals.LeafPortals[record.FirstPortal + i]];
                var front = model.Nodes[portal.FrontNode].PortalLeaf;
                var other = front == leaf ? model.Nodes[portal.BackNode].PortalLeaf : front;
                if ((uint)other < (uint)regions.Length && regions[other] < 0 && IsFog(portals.Leaves[other]))
                {
                    regions[other] = region;
                    pending.Push(other);
                }
            }
        }
    }

    // The curved brushes of each fog leaf: the portal leaves their bounds reach down the tree, as
    // WorldVisibility.LeavesOf links a box (the original links them at load; the walk is not decoded).
    private static void CollectSplines(BspModel model, int[] regions, List<int>?[] splines)
    {
        var pending = new Stack<int>();
        for (var brush = 0; brush < model.SplineBrushes.Count; brush++)
        {
            var bounds = model.SplineBrushes[brush].Bounds;
            pending.Push(1);
            while (pending.TryPop(out var index))
            {
                if (index == 0 || index >= model.Nodes.Count)
                {
                    continue;
                }

                var node = model.Nodes[index];
                if (node.IsStructuralLeaf || node.IsLeaf)
                {
                    var leaf = node.PortalLeaf;
                    if (node.IsStructuralLeaf && leaf > 0 && leaf < splines.Length && regions[leaf] >= 0)
                    {
                        var list = splines[leaf] ??= [];
                        if (!list.Contains(brush))
                        {
                            list.Add(brush);
                        }
                    }

                    continue;
                }

                var plane = model.Planes[node.Plane];
                var n = plane.Normal;
                var far = new Vector3(n.X >= 0 ? bounds.Max.X : bounds.Min.X, n.Y >= 0 ? bounds.Max.Y : bounds.Min.Y, n.Z >= 0 ? bounds.Max.Z : bounds.Min.Z);
                var near = new Vector3(n.X >= 0 ? bounds.Min.X : bounds.Max.X, n.Y >= 0 ? bounds.Min.Y : bounds.Max.Y, n.Z >= 0 ? bounds.Min.Z : bounds.Max.Z);
                if (Vector3.Dot(n, far) + plane.D > 0)
                {
                    pending.Push(node.Front);
                }

                if (Vector3.Dot(n, near) + plane.D < 0)
                {
                    pending.Push(node.Back);
                }
            }
        }
    }

    // The drawn faces under each structural leaf of a fog region, its detail subtree included (as PortalView links them).
    private static void CollectFaces(BspModel model, int[] regions, List<int>?[] faces)
    {
        var pending = new Stack<(int Node, int Leaf)>();
        pending.Push((1, 0));
        while (pending.TryPop(out var item))
        {
            var (index, leaf) = item;
            if (index == 0 || index >= model.Nodes.Count)
            {
                continue;
            }

            var node = model.Nodes[index];
            if ((node.Flags & 1) != 0)
            {
                leaf = node.PortalLeaf;
            }

            if (!node.IsLeaf)
            {
                pending.Push((node.Back, leaf));
                pending.Push((node.Front, leaf));
                continue;
            }

            if (leaf <= 0 || leaf >= faces.Length || regions[leaf] < 0)
            {
                continue;
            }

            var list = faces[leaf] ??= [];
            for (var i = 0; i < node.FaceCount; i++)
            {
                var face = model.FaceIndices[node.FirstFace + i];
                if ((model.Faces[face].Flags & BspFace.DrawnFlag) != 0)
                {
                    list.Add(face);
                }
            }
        }
    }
}

/// <summary>A portal leaf in a fog medium: its medium's fog, its drawn faces and its portals that have a fog portal.</summary>
public sealed record FogLeaf(int Leaf, FogMedium Medium, int[] Faces, int[] Portals, int[] Splines);

/// <summary>
/// Fills <paramref name="grid"/> with face <paramref name="face"/> of spline brush <paramref name="brush"/>
/// as the frame draws it; false when the face is not drawn.
/// </summary>
public delegate bool SplineFaceSource(int brush, int face, SplineGrid grid);
