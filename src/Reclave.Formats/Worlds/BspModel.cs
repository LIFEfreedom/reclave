using System.Buffers.Binary;
using System.Numerics;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Surfaces;

namespace Reclave.Formats.Worlds;

/// <summary>Plane with <c>Vector3.Dot(Normal, p) + D == 0</c>.</summary>
public readonly record struct BspPlane(Vector3 Normal, float D);

/// <summary>
/// Texture axes of faces. The renderer (MXR.dll 10068320) does not normalize them:
/// s = Dot(U.xyz, p) / |U.xyz|² + U.w, t = Dot(V.xyz, p) / |V.xyz|² + V.w, in texels of the surface's
/// reference texture; |U| = 0.25 gives 4 texels per world unit.
/// </summary>
public readonly record struct BspMapping(Vector4 U, Vector4 V)
{
    public Vector2 Evaluate(Vector3 p)
    {
        var u = new Vector3(U.X, U.Y, U.Z);
        var v = new Vector3(V.X, V.Y, V.Z);
        return new Vector2((Vector3.Dot(u, p) / u.LengthSquared()) + U.W, (Vector3.Dot(v, p) / v.LengthSquared()) + V.W);
    }
}

/// <summary>
/// A convex polygon: <see cref="VertexCount"/> entries of VERTEXINDICES from <see cref="FirstIndex"/>,
/// clockwise seen from the side the plane's normal points to. <see cref="Lightmap"/> indexes the
/// world's LIGHTMAPINFO2 (model 0), -1 when the face has none. <see cref="NormalIndex"/> is the first
/// LIGHTNORMALINDX entry of faces with smooth normals. <see cref="Medium"/> (field 0x14) is the
/// medium behind the face, the one entered by crossing it against its normal: physics decides by
/// it whether the face stops a query. <see cref="FrontMedium"/> (0x16) is the medium in front,
/// which physics never reads (analysis/engine/collision.md §Грань в физике).
/// </summary>
public readonly record struct BspFace(int FirstIndex, int VertexCount, int Mapping, int Surface, int Flags, int Plane, int NormalIndex, int Medium, int FrontMedium, int Lightmap, int LightmapCount)
{
    /// <summary>The surface is transparent.</summary>
    public const int TransparentFlag = 0x1;

    /// <summary>The inner side of a dual-sided medium's volume (hypothesis); spheres ignore such faces.</summary>
    public const int InnerSideFlag = 0x2;

    /// <summary>A physical face: spheres and boxes test only these (every face of the game has it).</summary>
    public const int PhysicalFlag = 0x80;

    /// <summary>The face has lightmaps (<see cref="Lightmap"/>).</summary>
    public const int LightmapFlag = 0x4;

    /// <summary>Per-vertex lighting from LIGHTVERTINFO; no face of the game has it.</summary>
    public const int VertexLightingFlag = 0x8;

    /// <summary>Vertex normals come from LIGHTNORMALINDX instead of the plane.</summary>
    public const int SmoothNormalsFlag = 0x20;

    /// <summary>The renderer queues the face for drawing.</summary>
    public const int DrawnFlag = 0x100;
}

/// <summary>
/// A node of the BSP tree (BSPNODES, 16 bytes; analysis/engine/collision.md §BSPNODES). A node with
/// <see cref="Plane"/> 0 is a leaf: <see cref="Front"/> is then its face count, <see cref="Back"/> its
/// medium and <see cref="FirstFace"/> its first FACEINDICES entry. Node 0 is the one solid leaf every
/// "child 0" points to; the tree starts at node 1. A point on a plane goes to the front child.
/// </summary>
public readonly record struct BspNode(int Plane, int Front, int Back, int Parent, int FirstFace, int Flags, int PortalLeaf)
{
    public bool IsLeaf => Plane == 0;

    /// <summary>A leaf of the structural (portal) tree; a detail subtree may hang under it.</summary>
    public bool IsStructuralLeaf => (Flags & 3) == 3;

    public int FaceCount => Front;

    public int Medium => Back;
}

/// <summary>
/// Geometry of one BSPMODEL directory of an .xw world (version 0x122, faces version 0x200), read as
/// CXR_Model_BSP reads it (MXR.dll 100ACC90): faces, surfaces, spline brushes, the BSP tree with its
/// leaf face lists and media, and, for model 0, the lightmaps, the portals and the PVS. Layout:
/// analysis/formats/bsp.md, analysis/formats/pvs.md.
/// </summary>
public sealed class BspModel
{
    public const int Version = 0x122;
    private const int FaceSize = 28;
    private const int NodeSize = 16;
    private const int MediumSize = 104;
    // ReviewV4 F4-3: the deepest root-to-leaf path on install data is 77 (all 148 worlds,
    // analysis/engine/collision.md). 512 is six times that margin while keeping the worst
    // case runtime recursion (CombinedFlags, LinkFaces and friends, ~200 bytes a frame)
    // near 100 KB, far from any stack.
    private const int MaxNodeDepth = 512;

    private BspModel(Vector3[] vertices, int[] indices, BspPlane[] planes, BspFace[] faces, BspMapping[] mappings, Surface[] surfaces, SplineBrush[] splineBrushes, BspLightmaps? lightmaps,
        BspNode[] nodes, int[] faceIndices, MediumDescription[] mediums, BspPortals? portals)
    {
        Vertices = vertices;
        VertexIndices = indices;
        Planes = planes;
        Faces = faces;
        Mappings = mappings;
        Surfaces = surfaces;
        SplineBrushes = splineBrushes;
        Lightmaps = lightmaps;
        Nodes = nodes;
        FaceIndices = faceIndices;
        Mediums = mediums;
        Portals = portals;
    }

    public IReadOnlyList<Vector3> Vertices { get; }

    public IReadOnlyList<int> VertexIndices { get; }

    public IReadOnlyList<BspPlane> Planes { get; }

    public IReadOnlyList<BspFace> Faces { get; }

    public IReadOnlyList<BspMapping> Mappings { get; }

    /// <summary>The model's surfaces (SURFACES); faces and spline faces index them.</summary>
    public IReadOnlyList<Surface> Surfaces { get; }

    /// <summary>Curved brushes (SPLINEBRUSHES); their faces use this model's surfaces.</summary>
    public IReadOnlyList<SplineBrush> SplineBrushes { get; }

    /// <summary>The world's lightmaps; only model 0 carries them, the other models point into them.</summary>
    public BspLightmaps? Lightmaps { get; }

    /// <summary>The BSP tree (BSPNODES); empty when the model has none.</summary>
    public IReadOnlyList<BspNode> Nodes { get; }

    /// <summary>Face numbers of the leaves (FACEINDICES): leaf n lists FaceCount of them from FirstFace.</summary>
    public IReadOnlyList<int> FaceIndices { get; }

    /// <summary>The media of the model's volumes (MEDIUMS); record 0 is always the model's air.</summary>
    public IReadOnlyList<MediumDescription> Mediums { get; }

    /// <summary>Leaves of the portal tree (PORTALLEAVES2); only model 0 of a world has any.</summary>
    public int PortalLeafCount => Portals?.Leaves.Count ?? 0;

    /// <summary>Portal leaves, portals and the PVS; null when the model has no portal leaves.</summary>
    public BspPortals? Portals { get; }

    /// <summary>Запечённые цвет, направление и интенсивность света моделей и силуэтной тени; отсутствуют в префабах без LIGHTOCTTREE.</summary>
    public BspLightOctree? ShadowLight { get; private init; }

    /// <exception cref="InvalidDataException">An entry is missing, has an unknown version or is out of range.</exception>
    public static BspModel Read(DataFile file, DataFileEntry directory)
    {
        var version = Entry(directory, "VERSION").UserData0;
        if (version != Version)
        {
            throw new InvalidDataException($"Unsupported BSP model version 0x{version:X}.");
        }

        var vertices = ReadArray(file, directory, "VERTICES", 12, span => new Vector3(Single(span, 0), Single(span, 4), Single(span, 8)));
        var indices = ReadArray(file, directory, "VERTEXINDICES", 4, span => BinaryPrimitives.ReadInt32LittleEndian(span));
        var planes = ReadArray(file, directory, "PLANES", 16, span => new BspPlane(new Vector3(Single(span, 0), Single(span, 4), Single(span, 8)), Single(span, 12)));
        var mappings = ReadArray(file, directory, "MAPPINGS", 32, span => new BspMapping(
            new Vector4(Single(span, 0), Single(span, 4), Single(span, 8), Single(span, 12)),
            new Vector4(Single(span, 16), Single(span, 20), Single(span, 24), Single(span, 28))));
        var facesEntry = Entry(directory, "FACES");
        if (facesEntry.UserData1 != 0x200)
        {
            throw new InvalidDataException($"Unsupported FACES version 0x{facesEntry.UserData1:X}.");
        }

        // int32 (always -1), int32 first index, uint16 count, mapping, surface, flags, plane,
        // first normal index, medium, back medium, first lightmap, lightmap count (10068320).
        var faces = ReadArray(file, directory, "FACES", FaceSize, span =>
        {
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(span[14..]);
            var lightmapCount = (flags & BspFace.LightmapFlag) != 0 ? BinaryPrimitives.ReadUInt16LittleEndian(span[26..]) : 0;
            return new BspFace(
                BinaryPrimitives.ReadInt32LittleEndian(span[4..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[8..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[10..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[12..]),
                flags,
                BinaryPrimitives.ReadUInt16LittleEndian(span[16..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[18..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[20..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[22..]),
                lightmapCount > 0 ? BinaryPrimitives.ReadUInt16LittleEndian(span[24..]) : -1,
                lightmapCount);
        });
        var surfacesEntry = Entry(directory, "SURFACES");
        var surfaces = SurfaceBinary.ReadAll(file.ReadData(surfacesEntry), surfacesEntry.UserData0);

        foreach (var index in indices)
        {
            if ((uint)index >= (uint)vertices.Length)
            {
                throw new InvalidDataException($"Vertex index {index} out of range.");
            }
        }

        // ReviewV11 F11-1: every face is built from its own corners, so faces that share one long range
        // of VERTEXINDICES multiply it. In the game's 7428 models their sum is at most the indices.
        long corners = 0;
        foreach (var face in faces)
        {
            if (face.FirstIndex < 0 || face.VertexCount < 3 || (long)face.FirstIndex + face.VertexCount > indices.Length ||
                face.Plane >= planes.Length || face.Mapping >= mappings.Length || face.Surface >= surfaces.Length)
            {
                throw new InvalidDataException("Face references out of range.");
            }

            corners += face.VertexCount;
        }

        if (corners > indices.Length)
        {
            throw new InvalidDataException($"The faces have {corners} corners over {indices.Length} VERTEXINDICES.");
        }

        var splineBrushes = directory.Find("SPLINEBRUSHES")?.FindAll("SPLINEBRUSH").Select(brush => SplineBrush.Read(file, brush)).ToArray() ?? [];
        foreach (var face in splineBrushes.SelectMany(brush => brush.Faces))
        {
            if ((uint)face.Surface >= (uint)surfaces.Length)
            {
                throw new InvalidDataException("Spline face surface out of range.");
            }
        }

        var lightmaps = directory.Find("LIGHTMAPS2") is null ? null : BspLightmaps.Read(file, directory);
        var nodes = ReadNodes(file, directory);
        var faceIndices = directory.Find("FACEINDICES") is null ? [] : ReadArray(file, directory, "FACEINDICES", 4, span => BinaryPrimitives.ReadInt32LittleEndian(span));
        var mediums = directory.Find("MEDIUMS") is null ? [] : ReadArray(file, directory, "MEDIUMS", MediumSize, span => SurfaceBinary.ReadMedium(span));
        if (nodes.Length > 0 && mediums.Length == 0)
        {
            throw new InvalidDataException("BSP nodes without a MEDIUMS entry.");
        }

        // ReviewV4 F4-2: node 0 is the shared solid leaf every "child 0" points to
        // (FindLeaf loops while Plane != 0, CombinedFlags recurses into the children): an inner
        // node 0 passes the range checks above and hangs both. The walk below skips child 0,
        // so enforce the leaf here.
        if (nodes.Length > 0 && !nodes[0].IsLeaf)
        {
            throw new InvalidDataException("BSP node 0 must be the solid leaf.");
        }

        foreach (var node in nodes)
        {
            if (node.IsLeaf
                ? node.Medium >= mediums.Length || node.FirstFace < 0 || (long)node.FirstFace + node.FaceCount > faceIndices.Length
                : node.Plane >= planes.Length || node.Front >= nodes.Length || node.Back >= nodes.Length)
            {
                throw new InvalidDataException("BSP node references out of range.");
            }
        }

        // ReviewV3 F-2: walk the node tree from the root iteratively, the way LinkFaces
        // recurses it in PortalView: a cycle overflows the stack where it cannot be caught,
        // and a shared subtree takes exponential time. Node 0 is the shared solid leaf by
        // design and leaves have no children, so only inner nodes are tracked.
        if (nodes.Length > 1)
        {
            var seen = new HashSet<int> { 1 };
            var stack = new Stack<(int Node, int Depth)>();
            stack.Push((1, 0));

            // ReviewV10 F-2: who walks the tree takes every face of every leaf it comes to, so ranges
            // that overlap, or a leaf under many nodes, are billions of faces in a small file. In the
            // game's 7428 models the leaves never list more faces than FACEINDICES holds.
            long leafFaces = nodes[1].IsLeaf ? nodes[1].FaceCount : 0;
            void PushChild(int child, int depth)
            {
                if (child == 0)
                {
                    return;
                }

                if (nodes[child].IsLeaf)
                {
                    leafFaces += nodes[child].FaceCount;
                    if (leafFaces > faceIndices.Length)
                    {
                        throw new InvalidDataException($"The leaves list more faces than the {faceIndices.Length} FACEINDICES.");
                    }

                    return;
                }

                if (!seen.Add(child))
                {
                    throw new InvalidDataException($"BSP node {child} is shared.");
                }

                stack.Push((child, depth));
            }

            while (stack.Count > 0)
            {
                var (index, depth) = stack.Pop();
                if (depth > MaxNodeDepth)
                {
                    throw new InvalidDataException($"BSP node {index} is deeper than {MaxNodeDepth}.");
                }

                var inner = nodes[index];
                if (inner.IsLeaf)
                {
                    continue;
                }

                PushChild(inner.Front, depth + 1);
                PushChild(inner.Back, depth + 1);
            }
        }


        foreach (var index in faceIndices)
        {
            if ((uint)index >= (uint)faces.Length)
            {
                throw new InvalidDataException($"Leaf face {index} out of range.");
            }
        }

        foreach (var face in faces)
        {
            if (face.Medium >= mediums.Length || face.FrontMedium >= mediums.Length)
            {
                throw new InvalidDataException("Face medium out of range.");
            }
        }

        var portals = BspPortals.Read(file, directory, nodes, planes.Length, vertices.Length, indices);
        return new BspModel(vertices, indices, planes, faces, mappings, surfaces, splineBrushes, lightmaps, nodes, faceIndices, mediums, portals)
        { ShadowLight = BspLightOctree.Read(file, directory) };
    }

    // Version 0x200 stores 16 bytes a node; older models (296 of them) 20, of which the loader keeps
    // the first 16 (MXR.dll 100D2400).
    private static BspNode[] ReadNodes(DataFile file, DataFileEntry directory)
    {
        if (directory.Find("BSPNODES") is not { } entry)
        {
            return [];
        }

        var count = entry.UserData0;
        var stride = count > 0 ? entry.DataSize / count : NodeSize;
        if (count < 0 || (stride != NodeSize && stride != 20) || (long)count * stride != entry.DataSize)
        {
            throw new InvalidDataException($"BSPNODES: {entry.DataSize} bytes do not hold {count} nodes.");
        }

        var data = file.ReadData(entry);
        var nodes = new BspNode[count];
        for (var i = 0; i < count; i++)
        {
            var span = data.AsSpan(i * stride, NodeSize);
            nodes[i] = new BspNode(
                BinaryPrimitives.ReadUInt16LittleEndian(span),
                BinaryPrimitives.ReadUInt16LittleEndian(span[2..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[4..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[6..]),
                BinaryPrimitives.ReadInt32LittleEndian(span[8..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[12..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[14..]));
        }

        return nodes;
    }

    private static DataFileEntry Entry(DataFileEntry directory, string name) =>
        directory.Find(name) ?? throw new InvalidDataException($"BSPMODEL has no {name} entry.");

    private static T[] ReadArray<T>(DataFile file, DataFileEntry directory, string name, int elementSize, ElementReader<T> read)
    {
        var entry = Entry(directory, name);
        var count = entry.UserData0;
        if (count < 0 || (long)count * elementSize != entry.DataSize)
        {
            throw new InvalidDataException($"{name}: {entry.DataSize} bytes do not hold {count} elements of {elementSize}.");
        }

        var data = file.ReadData(entry);
        var items = new T[count];
        for (var i = 0; i < count; i++)
        {
            items[i] = read(data.AsSpan(i * elementSize, elementSize));
        }

        return items;
    }

    private static float Single(ReadOnlySpan<byte> span, int offset) =>
        BinaryPrimitives.ReadSingleLittleEndian(span[offset..]);

    private delegate T ElementReader<out T>(ReadOnlySpan<byte> element);
}
