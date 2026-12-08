using System.Numerics;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;

namespace Reclave.Engine.Physics;

/// <summary>Where a model stands: its matrix (rows as vectors) and the inverse queries move into model space with.</summary>
public readonly record struct ModelTransform
{
    public ModelTransform(in Matrix4x4 matrix)
    {
        Matrix = matrix;
        Inverse = Matrix4x4.Invert(matrix, out var inverse) ? inverse : Matrix4x4.Identity;
    }

    public Matrix4x4 Matrix { get; }

    public Matrix4x4 Inverse { get; }

    public static ModelTransform Identity { get; } = new(Matrix4x4.Identity);

    /// <summary>A plane of model space in the world (MXR.dll 1003F870).</summary>
    public Plane ToWorld(in Plane plane)
    {
        var normal = Vector3.TransformNormal(plane.Normal, Matrix);
        return new Plane(normal, plane.D - Vector3.Dot(normal, Matrix.Translation));
    }
}

/// <summary>
/// A BSP model as physics sees it (CXR_Model_BSP's CXR_PhysicsModel, MXR.dll;
/// analysis/engine/collision.md): media in points and boxes, and contacts of a segment, a sphere
/// and a moving box with the model placed by a matrix. Faces are one-sided for the line; which faces
/// stop a query is decided by the medium behind them against the query's mask. Built once per
/// model and shared; queries use scratch space of the model, one at a time.
/// </summary>
public sealed class BspCollision
{
    private const int MaxBoxFaces = 2048;

    private readonly Vector3[] _vertices;
    private readonly Plane[] _planes;
    private readonly BspNode[] _nodes;
    private readonly int[] _faceIndices;
    private readonly BspFace[] _faces;
    private readonly MediumDescription[] _mediums;
    private readonly MediumFlags[] _mediumFlags;
    private readonly Surface[] _surfaces;
    private readonly int[] _polygonIndices;
    private readonly int[] _polygonFirst;
    private readonly int[] _polygonCount;
    private readonly Box3[] _faceBounds;
    private readonly SplineCollision[] _brushes;
    private readonly int[] _faceStamps;
    private readonly List<int> _boxFaces = [];
    private readonly Vector3[] _polygon;
    private int _stamp;

    public BspCollision(BspModel model)
    {
        _vertices = [.. model.Vertices];
        _planes = [.. model.Planes.Select(plane => new Plane(plane.Normal, plane.D))];
        _nodes = [.. model.Nodes];
        _faceIndices = [.. model.FaceIndices];
        _faces = [.. model.Faces];
        _mediums = [.. model.Mediums];
        _mediumFlags = [.. model.Mediums.Select(medium => medium.MediumFlags)];
        _surfaces = [.. model.Surfaces];
        _faceStamps = new int[_faces.Length];
        (_polygonIndices, _polygonFirst, _polygonCount) = PhysicsPolygons(model);
        // ReviewV4 E4-1: the original packs the physics polygon into first<<8|count (8 bits,
        // 255 at most; 32 on install data), but a corrupt face with more vertices overflowed
        // the fixed 256 scratch. Size the scratch to the data: identical on real data, no
        // crash on corrupt data.
        _polygon = new Vector3[_polygonCount.Length == 0 ? 0 : _polygonCount.Max()];
        _faceBounds = new Box3[_faces.Length];
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var radius = 0f;
        for (var f = 0; f < _faces.Length; f++)
        {
            var face = _faces[f];
            var faceMin = new Vector3(float.MaxValue);
            var faceMax = new Vector3(float.MinValue);
            for (var k = 0; k < face.VertexCount; k++)
            {
                var v = _vertices[model.VertexIndices[face.FirstIndex + k]];
                faceMin = Vector3.Min(faceMin, v);
                faceMax = Vector3.Max(faceMax, v);
                radius = Math.Max(radius, v.Length());
            }

            _faceBounds[f] = new Box3(faceMin, faceMax);
            min = Vector3.Min(min, faceMin);
            max = Vector3.Max(max, faceMax);
        }

        _brushes = [.. model.SplineBrushes.Select(brush => SplineCollision.Build(brush, model.Surfaces))];
        foreach (var brush in _brushes)
        {
            min = Vector3.Min(min, brush.Bounds.Min);
            max = Vector3.Max(max, brush.Bounds.Max);
        }

        LocalBounds = min.X <= max.X ? new Box3(min - new Vector3(0.0001f), max + new Vector3(0.0001f)) : default;
        BoundRadius = radius + 0.0001f;
        HasLinkContext = _brushes.Length > 0 && model.PortalLeafCount > 0;
    }

    /// <summary>The model's box in its own space: faces and curved brushes, grown by 0.0001.</summary>
    public Box3 LocalBounds { get; }

    /// <summary>The farthest vertex from the model's origin, plus 0.0001 (slot 0x1E).</summary>
    public float BoundRadius { get; }

    /// <summary>
    /// Curved brushes are linked to portal leaves (CBSP_LinkContext, MXR.dll 100A9690) only in a model
    /// that has both, which is model 0 of a world; spheres and boxes see curved brushes only then.
    /// </summary>
    public bool HasLinkContext { get; }

    /// <summary>The model's box placed by a matrix and bounded again (slot 0x1F, 100CD300).</summary>
    public Box3 Bounds(in Matrix4x4 matrix)
    {
        var center = Vector3.Transform(LocalBounds.Center, matrix);
        var half = LocalBounds.Max - LocalBounds.Center;
        var reach = new Vector3(
            MathF.Abs(half.Z * matrix.M31) + MathF.Abs(half.Y * matrix.M21) + MathF.Abs(half.X * matrix.M11),
            MathF.Abs(half.Z * matrix.M32) + MathF.Abs(half.Y * matrix.M22) + MathF.Abs(half.X * matrix.M12),
            MathF.Abs(half.Z * matrix.M33) + MathF.Abs(half.Y * matrix.M23) + MathF.Abs(half.X * matrix.M13));
        return new Box3(center - reach, center + reach);
    }

    /// <summary>The vertex numbers of a face's physics polygon: its polygon without collinear vertices.</summary>
    public ReadOnlySpan<int> PhysicsPolygon(int face) => _polygonIndices.AsSpan(_polygonFirst[face], _polygonCount[face]);

    /// <summary>The model has a BSP tree; every model of the game has one.</summary>
    public bool HasTree => _nodes.Length >= 2;

    /// <summary>
    /// The leaf a point of model space falls in (100C0E80): from node 1, back when n·p + d &lt; 0; 0 is
    /// solid space, −1 — the model has no tree.
    /// </summary>
    public int FindLeaf(Vector3 point)
    {
        if (!HasTree)
        {
            return -1;
        }

        var node = 1;
        while (_nodes[node].Plane != 0)
        {
            node = CollisionMath.Distance(_planes[_nodes[node].Plane], point) < 0 ? _nodes[node].Back : _nodes[node].Front;
        }

        return node;
    }

    /// <summary>The medium at a point (slot 0x23, 100D0A40); solid space outside the model's volumes.</summary>
    public MediumDescription GetMedium(in ModelTransform transform, Vector3 point)
    {
        var leaf = FindLeaf(Vector3.Transform(point, transform.Inverse));
        return leaf switch
        {
            < 0 => MediumDescription.DefaultAir,
            0 => MediumDescription.SolidSpace,
            _ => _mediums[_nodes[leaf].Medium],
        };
    }

    /// <summary>The medium's flags at a point (slot 0x24, 100D0970).</summary>
    public MediumFlags GetMediumFlags(in ModelTransform transform, Vector3 point)
    {
        return LeafFlags(FindLeaf(Vector3.Transform(point, transform.Inverse)));
    }

    /// <summary>
    /// The flags of every medium a world box touches, OR-ed (slot 0x28, 100D0B20): planes go to the
    /// world, the descent goes back when the box's nearest corner is a unit or more behind and front
    /// when its farthest is a unit or more ahead — the engine truncates the distances to integers.
    /// </summary>
    public MediumFlags GetCombinedMediumFlags(in ModelTransform transform, in Box3 box) =>
        HasTree ? CombinedFlags(1, transform, box) : MediumFlags.None;

    /// <summary>
    /// Whether a segment meets the model, without the contact (slot 0x25 with no info, 100CF470): the
    /// descent looks at leaves, not faces — solid space (node 0) does not count, a leaf counts when its
    /// medium meets the mask — and a cut segment always sends its first part to the front child.
    /// Walls and floors, all in node 0, are invisible to it; sky, clips, water and glass are not.
    /// </summary>
    public bool IntersectLine(in ModelTransform transform, Vector3 p0, Vector3 p1, MediumFlags mask)
    {
        var a = Vector3.Transform(p0, transform.Inverse);
        var b = Vector3.Transform(p1, transform.Inverse);
        if (HasTree && LineLeaves(1, a, b, mask))
        {
            return true;
        }

        var none = CollisionInfo.Create();
        foreach (var brush in _brushes)
        {
            if (brush.IntersectLine(a, b, mask, false, ref none))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a point of the world lies in solid space or in a medium of the mask — the test a moving
    /// box ends with (100D0660). The remake refuses a POINT there (Р15): the engine checks a point
    /// only by the line without info, which misses solid space.
    /// </summary>
    public bool IntersectPoint(in ModelTransform transform, Vector3 point, MediumFlags mask)
    {
        // ReviewV2 №162: узел 0 (сплошное пространство) попадает всегда, как у сферы и в
        // документации, — а не только когда маска содержит Solid.
        var leaf = FindLeaf(Vector3.Transform(point, transform.Inverse));
        return leaf == 0 || (LeafFlags(leaf) & mask) != 0;
    }

    /// <summary>
    /// The first contact of a segment (slot 0x25 with info, 100CF710, 100CE7D0): faces whose medium
    /// behind meets the mask, entered from their front — the start at least 0.001 in front, the end
    /// 0.001 behind — through their physics polygon; halves of a cut segment overlap by 0.01 of it.
    /// Then curved brushes. Time is the fraction of the whole segment, Distance that of its end behind
    /// the plane.
    /// </summary>
    public bool IntersectLine(in ModelTransform transform, Vector3 p0, Vector3 p1, MediumFlags mask, ref CollisionInfo info)
    {
        var a = Vector3.Transform(p0, transform.Inverse);
        var b = Vector3.Transform(p1, transform.Inverse);
        info.IsHit = false;
        var query = new LineQuery(a, b, 1 / Vector3.Distance(a, b), mask);
        var hit = HasTree && LineFaces(1, a, b, query, ref info);
        foreach (var brush in _brushes)
        {
            hit |= brush.IntersectLine(a, b, mask, true, ref info);
        }

        if (!hit)
        {
            return false;
        }

        info.Plane = transform.ToWorld(info.Plane);
        info.Point = Vector3.Transform(info.LocalPoint, transform.Matrix);
        info.Distance = CollisionMath.Distance(info.Plane, p1);
        info.Time = Vector3.Distance(a, info.LocalPoint) / Vector3.Distance(a, b);
        info.IsHit = true;
        return true;
    }

    /// <summary>
    /// Whether a sphere at its end position touches the model (slot 0x26, 100CFA90): the descent
    /// shifts planes by the radius, solid space and a leaf whose medium meets the mask count at once;
    /// then curved brushes when the model links them.
    /// </summary>
    public bool IntersectSphere(in ModelTransform transform, Vector3 center, float radius, MediumFlags mask)
    {
        var none = CollisionInfo.Create();
        return Sphere(transform, center, radius, mask, false, ref none);
    }

    /// <summary>
    /// The contact of a sphere (slot 0x26 with info): faces with the physical flag and without the
    /// inner-side flag whose medium meets the mask, tested from both sides; the deepest contact wins.
    /// A hit in solid space or in a leaf of a matching medium without faces leaves the info empty.
    /// </summary>
    public bool IntersectSphere(in ModelTransform transform, Vector3 center, float radius, MediumFlags mask, ref CollisionInfo info) =>
        Sphere(transform, center, radius, mask, true, ref info);

    /// <summary>Whether a box moving from <paramref name="start"/> overlaps the model at <paramref name="end"/> (slot 0x27).</summary>
    public bool IntersectBox(in ModelTransform transform, in OrientedBox start, in OrientedBox end, MediumFlags mask)
    {
        var none = CollisionInfo.Create();
        return Box(transform, start, end, mask, false, ref none);
    }

    /// <summary>
    /// The contact of a moving box (slot 0x27, 100D0660): faces near the swept bounds, cut into fans
    /// of triangles, tested against the box at the end of the step; the earliest contact wins. When
    /// nothing is touched but the end box's centre is in solid space or in a medium of the mask, the
    /// box hits without info.
    /// </summary>
    public bool IntersectBox(in ModelTransform transform, in OrientedBox start, in OrientedBox end, MediumFlags mask, ref CollisionInfo info) =>
        Box(transform, start, end, mask, true, ref info);

    // Physics polygons (100A7360): a face without vertices where both edges run the same way
    // (|1 − cos| < 0.001 and |sin| < 0.001, 100A5740); changed polygons go after VERTEXINDICES.
    private static (int[] Indices, int[] First, int[] Count) PhysicsPolygons(BspModel model)
    {
        var indices = new List<int>(model.VertexIndices);
        var first = new int[model.Faces.Count];
        var count = new int[model.Faces.Count];
        var kept = new List<int>();
        for (var f = 0; f < model.Faces.Count; f++)
        {
            var face = model.Faces[f];
            kept.Clear();
            for (var i = 0; i < face.VertexCount; i++)
            {
                var previous = model.Vertices[model.VertexIndices[face.FirstIndex + (i > 0 ? i - 1 : face.VertexCount - 1)]];
                var current = model.Vertices[model.VertexIndices[face.FirstIndex + i]];
                var next = model.Vertices[model.VertexIndices[face.FirstIndex + (i < face.VertexCount - 1 ? i + 1 : 0)]];
                var into = CollisionMath.SafeNormalize(current - previous);
                var outOf = CollisionMath.SafeNormalize(next - current);
                if (MathF.Abs(1 - Vector3.Dot(outOf, into)) < 0.001f && Vector3.Cross(into, outOf).Length() < 0.001f)
                {
                    continue;
                }

                kept.Add(model.VertexIndices[face.FirstIndex + i]);
            }

            if (kept.Count == face.VertexCount)
            {
                (first[f], count[f]) = (face.FirstIndex, face.VertexCount);
            }
            else
            {
                (first[f], count[f]) = (indices.Count, kept.Count);
                indices.AddRange(kept);
            }
        }

        return ([.. indices], first, count);
    }

    private MediumFlags LeafFlags(int leaf) => leaf switch
    {
        < 0 => MediumFlags.None,
        0 => MediumFlags.Solid,
        _ => _mediumFlags[_nodes[leaf].Medium],
    };

    private MediumFlags CombinedFlags(int node, in ModelTransform transform, in Box3 box)
    {
        var n = _nodes[node];
        if (n.Plane == 0)
        {
            return _mediumFlags[n.Medium];
        }

        var plane = transform.ToWorld(_planes[n.Plane]);
        var flags = MediumFlags.None;
        if (Truncate(NearestDistance(plane, box)) < -0.01f)
        {
            flags = CombinedFlags(n.Back, transform, box);
        }

        if (Truncate(FarthestDistance(plane, box)) > 0.01f)
        {
            flags |= CombinedFlags(n.Front, transform, box);
        }

        return flags;
    }

    private bool LineLeaves(int node, Vector3 a, Vector3 b, MediumFlags mask)
    {
        if (node == 0)
        {
            return false;
        }

        var n = _nodes[node];
        if (n.Plane == 0)
        {
            return (mask & _mediumFlags[n.Medium]) != 0;
        }

        var plane = _planes[n.Plane];
        var d0 = CollisionMath.Distance(plane, a);
        var d1 = CollisionMath.Distance(plane, b);
        switch (Side(d0) | Side(d1))
        {
            case OnPlane:
                return LineLeaves(n.Front, a, b, mask) || LineLeaves(n.Back, a, b, mask);
            case Front:
                return LineLeaves(n.Front, a, b, mask);
            case Back:
                return LineLeaves(n.Back, a, b, mask);
        }

        var denominator = d1 - d0;
        if (denominator == 0)
        {
            return false;
        }

        var middle = Vector3.Lerp(a, b, -(d0 / denominator));
        return LineLeaves(n.Front, a, middle, mask) || LineLeaves(n.Back, middle, b, mask);
    }

    private bool LineFaces(int node, Vector3 a, Vector3 b, in LineQuery query, ref CollisionInfo info)
    {
        if (node == 0)
        {
            return false;
        }

        var n = _nodes[node];
        var hit = false;
        if (n.Plane == 0)
        {
            for (var k = 0; k < n.FaceCount; k++)
            {
                hit |= LineFace(_faceIndices[n.FirstFace + k], a, b, query, ref info);
            }

            return hit;
        }

        var plane = _planes[n.Plane];
        var d0 = CollisionMath.Distance(plane, a);
        var d1 = CollisionMath.Distance(plane, b);
        int side0 = Side(d0), side1 = Side(d1);
        if ((side0 | side1) == OnPlane)
        {
            hit |= LineFaces(n.Back, a, b, query, ref info);
            hit |= LineFaces(n.Front, a, b, query, ref info);
            return hit;
        }

        if (((side0 | side1) & 3) != 3)
        {
            return LineFaces((side0 & Front) != 0 || (side1 & Front) != 0 ? n.Front : n.Back, a, b, query, ref info);
        }

        var denominator = d1 - d0;
        if ((n.Front == 0 && n.Back == 0) || denominator == 0)
        {
            return false;
        }

        var t = -1 / denominator * d0;
        var near = a + ((b - a) * (t + 0.01f));
        var far = a + ((b - a) * (t - 0.01f));
        if ((side0 & Back) != 0)
        {
            hit |= LineFaces(n.Back, a, near, query, ref info);
            hit |= LineFaces(n.Front, far, b, query, ref info);
        }
        else
        {
            hit |= LineFaces(n.Front, a, near, query, ref info);
            hit |= LineFaces(n.Back, far, b, query, ref info);
        }

        return hit;
    }

    private bool LineFace(int f, Vector3 a, Vector3 b, in LineQuery query, ref CollisionInfo info)
    {
        var face = _faces[f];
        if ((query.Mask & _mediumFlags[face.Medium]) == 0)
        {
            return false;
        }

        var plane = _planes[face.Plane];
        var d0 = CollisionMath.Distance(plane, a);
        if (d0 < 0.001f)
        {
            return false;
        }

        var d1 = CollisionMath.Distance(plane, b);
        if (d1 > -0.001f)
        {
            return false;
        }

        var first = _polygonFirst[f];
        var count = _polygonCount[f];
        var previous = _vertices[_polygonIndices[first + count - 1]];
        for (var i = 0; i < count; i++)
        {
            var current = _vertices[_polygonIndices[first + i]];
            var cross = Vector3.Cross(current - previous, current - a);
            if (Vector3.Dot(cross, b) - Vector3.Dot(cross, a) > 0.001f)
            {
                return false;
            }

            previous = current;
        }

        var t = -1 / (d1 - d0) * d0;
        var point = ((b - a) * t) + a;
        var time = Vector3.Distance(query.Start, point) * query.InverseLength;
        if (!info.IsHit || time < info.Time)
        {
            info.LocalPoint = point;
            info.Time = time;
            info.Distance = CollisionMath.Distance(plane, query.End);
            info.Plane = plane;
            info.Surface = _surfaces[face.Surface];
            info.IsHit = true;
        }

        return true;
    }

    private bool Sphere(in ModelTransform transform, Vector3 center, float radius, MediumFlags mask, bool wantInfo, ref CollisionInfo info)
    {
        var c = Vector3.Transform(center, transform.Inverse);
        if (wantInfo)
        {
            info.IsHit = false;
        }

        var hit = HasTree && SphereNode(1, c, radius, mask, wantInfo, ref info);
        if ((wantInfo || !hit) && HasLinkContext)
        {
            foreach (var brush in _brushes)
            {
                var brushHit = brush.IntersectSphere(c, radius, wantInfo, ref info);
                hit |= brushHit;
                if (brushHit && !wantInfo)
                {
                    break;
                }
            }
        }

        if (hit && wantInfo && info.IsHit)
        {
            info.Plane = transform.ToWorld(info.Plane);
            info.Point = Vector3.Transform(info.LocalPoint, transform.Matrix);
        }

        return hit;
    }

    private bool SphereNode(int node, Vector3 center, float radius, MediumFlags mask, bool wantInfo, ref CollisionInfo info)
    {
        if (node == 0)
        {
            return true;
        }

        var n = _nodes[node];
        if (n.Plane != 0)
        {
            var d = CollisionMath.Distance(_planes[n.Plane], center);
            var front = false;
            var back = false;
            if (-radius < d)
            {
                front = SphereNode(n.Front, center, radius, mask, wantInfo, ref info);
                if (front && !wantInfo)
                {
                    return true;
                }
            }

            if (d < radius)
            {
                back = SphereNode(n.Back, center, radius, mask, wantInfo, ref info);
                if (back && !wantInfo)
                {
                    return true;
                }
            }

            return front || back;
        }

        var leafMedium = _mediumFlags[n.Medium];
        if ((mask & leafMedium) != 0 && !wantInfo)
        {
            return true;
        }

        var found = false;
        var local = CollisionInfo.Create();
        for (var k = 0; k < n.FaceCount; k++)
        {
            var f = _faceIndices[n.FirstFace + k];
            var face = _faces[f];
            if ((face.Flags & BspFace.PhysicalFlag) == 0 || (face.Flags & BspFace.InnerSideFlag) != 0 || (_mediumFlags[face.Medium] & mask) == 0)
            {
                continue;
            }

            var count = _polygonCount[f];
            for (var i = 0; i < count; i++)
            {
                _polygon[i] = _vertices[_polygonIndices[_polygonFirst[f] + i]];
            }

            if (!CollisionMath.SpherePolygon(_polygon.AsSpan(0, count), _planes[face.Plane], center, radius, wantInfo, ref local))
            {
                continue;
            }

            found = true;
            if (!wantInfo)
            {
                return true;
            }

            local.Surface = _surfaces[face.Surface];
            if (!info.IsHit || (local.IsHit && local.Distance < info.Distance))
            {
                info = local;
            }
        }

        return (mask & leafMedium) != 0 || found;
    }

    private bool Box(in ModelTransform transform, in OrientedBox start, in OrientedBox end, MediumFlags mask, bool wantInfo, ref CollisionInfo info)
    {
        var from = start.Transform(transform.Inverse);
        var to = end.Transform(transform.Inverse);
        if (wantInfo)
        {
            info.IsHit = false;
        }

        var query = Box3.Union(from.Bounds(), to.Bounds()).Grow(1);
        var hit = BoxFaces(from, to, query, mask, wantInfo, ref info);
        if (hit && !wantInfo)
        {
            return true;
        }

        if (HasLinkContext)
        {
            foreach (var brush in _brushes)
            {
                var brushHit = brush.IntersectBox(from, to, query, mask, wantInfo, ref info);
                hit |= brushHit;
                if (brushHit && !wantInfo)
                {
                    return true;
                }
            }
        }

        if (!hit)
        {
            // ReviewV2 №162: центр в узле 0 попадает всегда, как у сферы, — маска Solid не требуется.
            var centerLeaf = FindLeaf(to.Bounds().Center);
            hit = centerLeaf == 0 || (LeafFlags(centerLeaf) & mask) != 0;
        }

        if (wantInfo && info.IsHit)
        {
            info.Plane = transform.ToWorld(info.Plane);
            info.Point = Vector3.Transform(info.LocalPoint, transform.Matrix);
        }

        return hit;
    }

    // 100CFDB0 over the faces 100C0800 gathers (mode 7: physical, medium of the mask, bounds).
    private bool BoxFaces(in OrientedBox start, in OrientedBox end, in Box3 query, MediumFlags mask, bool wantInfo, ref CollisionInfo info)
    {
        if (!HasTree)
        {
            return false;
        }

        _boxFaces.Clear();
        if (++_stamp == int.MaxValue)
        {
            Array.Clear(_faceStamps);
            _stamp = 1;
        }

        GatherBoxFaces(1, query, mask);
        var hit = false;
        foreach (var f in _boxFaces)
        {
            var face = _faces[f];
            var first = _polygonFirst[f];
            var count = _polygonCount[f];
            var v0 = _vertices[_polygonIndices[first]];
            for (var i = 2; i < count; i++)
            {
                var local = CollisionInfo.Create();
                if (!CollisionMath.TriangleBox(v0, _vertices[_polygonIndices[first + i - 1]], _vertices[_polygonIndices[first + i]], start, end, wantInfo, ref local))
                {
                    continue;
                }

                if (!wantInfo)
                {
                    return true;
                }

                hit = true;
                local.Surface = _surfaces[face.Surface];
                if (!info.IsHit || (local.IsHit && local.Time < info.Time))
                {
                    info = local;
                }
            }
        }

        return hit;
    }

    // 100BFE80: back when the box's nearest corner is not a unit ahead, front when its farthest is
    // not a unit behind (distances truncated to integers); a face once per query, taken when the box
    // is not a unit or more in front of it and the bounds overlap; 2 048 at most.
    private void GatherBoxFaces(int node, in Box3 box, MediumFlags mask)
    {
        if (node == 0)
        {
            return;
        }

        var n = _nodes[node];
        if (n.Plane != 0)
        {
            var plane = _planes[n.Plane];
            var farthest = Truncate(FarthestDistance(plane, box));
            if (Truncate(NearestDistance(plane, box)) < 0.001f)
            {
                GatherBoxFaces(n.Back, box, mask);
            }

            if (farthest > -0.001f)
            {
                GatherBoxFaces(n.Front, box, mask);
            }

            return;
        }

        for (var k = 0; k < n.FaceCount; k++)
        {
            var f = _faceIndices[n.FirstFace + k];
            if (_faceStamps[f] == _stamp)
            {
                continue;
            }

            _faceStamps[f] = _stamp;
            var face = _faces[f];
            if (Truncate(NearestDistance(_planes[face.Plane], box)) > 0.001f
                || (face.Flags & BspFace.PhysicalFlag) == 0
                || (_mediumFlags[face.Medium] & mask) == 0)
            {
                continue;
            }

            var bounds = _faceBounds[f];
            if (bounds.Max.X < box.Min.X || box.Max.X < bounds.Min.X
                || bounds.Max.Y < box.Min.Y || box.Max.Y < bounds.Min.Y
                || bounds.Max.Z < box.Min.Z || box.Max.Z < bounds.Min.Z)
            {
                continue;
            }

            if (_boxFaces.Count >= MaxBoxFaces)
            {
                return;
            }

            _boxFaces.Add(f);
        }
    }

    private const int Front = 1;
    private const int Back = 2;
    private const int OnPlane = 4;

    // An end within 0.01 of a plane is on it.
    private static int Side(float distance) => distance >= -0.01f ? (distance <= 0.01f ? OnPlane : Front) : Back;

    // The engine's __ftol2: towards zero.
    private static int Truncate(float distance) => (int)distance;

    // The box's corner farthest along the plane's normal (1006D600) and the nearest (10081ED0).
    private static float FarthestDistance(in Plane plane, in Box3 box) =>
        ((plane.Normal.X >= 0 ? box.Max.X : box.Min.X) * plane.Normal.X)
        + ((plane.Normal.Y >= 0 ? box.Max.Y : box.Min.Y) * plane.Normal.Y)
        + ((plane.Normal.Z >= 0 ? box.Max.Z : box.Min.Z) * plane.Normal.Z)
        + plane.D;

    private static float NearestDistance(in Plane plane, in Box3 box) =>
        ((plane.Normal.X <= 0 ? box.Max.X : box.Min.X) * plane.Normal.X)
        + ((plane.Normal.Y <= 0 ? box.Max.Y : box.Min.Y) * plane.Normal.Y)
        + ((plane.Normal.Z <= 0 ? box.Max.Z : box.Min.Z) * plane.Normal.Z)
        + plane.D;

    // The whole segment of a line query in model space, for the time and distance of a contact.
    private readonly record struct LineQuery(Vector3 Start, Vector3 End, float InverseLength, MediumFlags Mask);
}
