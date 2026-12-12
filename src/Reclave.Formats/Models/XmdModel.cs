using System.Buffers.Binary;
using System.Numerics;
using Reclave.Formats.Compression;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Surfaces;

namespace Reclave.Formats.Models;

/// <summary>
/// A part of a mesh with one surface (CTM_Cluster, MXR.dll 1008BF20): the first vertex frame
/// (positions, unit normals), texture coordinates and triangles with indices local to the cluster,
/// clockwise seen from the side the normals point to. Clusters of skinned models also carry
/// <see cref="BoneWeights"/>.
/// </summary>
public sealed record XmdCluster(int Surface, Vector3[] Positions, Vector3[] Normals, Vector2[] TextureCoordinates, int[] Indices)
{
    public int Triangles => Indices.Length / 3;

    /// <summary>How the vertices follow the skeleton's nodes; null for a rigid cluster.</summary>
    public XmdBoneWeights? BoneWeights { get; init; }
}

/// <summary>
/// The node weights of a cluster's vertices (BONEVERTEXINFO and BONEINFLUENCE, MXR.dll 1008BF20):
/// vertex v follows <see cref="Count"/>[v] nodes from influence <see cref="First"/>[v] on, node
/// <see cref="Nodes"/>[i] with weight <see cref="Weights"/>[i]. The weights are those the engine
/// keeps after loading: the first ones clamped so that their sum stays within 1, the last one
/// 1 − the sum of the others.
/// </summary>
public sealed record XmdBoneWeights(int[] First, int[] Count, int[] Nodes, float[] Weights);

/// <summary>
/// A convex hit body (CXR_ThinSolid, MXR.dll 100A5000). Points whose signed distance to every
/// plane is non-positive are inside it. <see cref="Node"/> selects the skeleton node whose matrix
/// places the body; <see cref="HitCode"/> identifies the hit location.
/// </summary>
public sealed record XmdSolid(int Node, int HitCode, IReadOnlyList<Plane> Planes);

/// <summary>
/// One level of detail (EXTENDEDMODEL): surfaces and clusters (CTriangleMeshCore::Read 1008D330),
/// and the level's own copy of the skeleton, if any.
/// </summary>
public sealed record XmdMesh(IReadOnlyList<Surface> Surfaces, IReadOnlyList<XmdCluster> Clusters, Vector3 BoundsMin, Vector3 BoundsMax)
{
    public Skeleton? Skeleton { get; init; }

    public IReadOnlyList<XmdSolid> Solids { get; init; } = [];
}

/// <summary>
/// An .xmd model (CXR_Model_TriangleMesh, MXR.dll 1004CD50): one EXTENDEDMODEL directory per level
/// of detail, full detail first; a level without its own surfaces uses those of level 0. The reader
/// takes the first vertex frame (the bind pose for skinned models), the skeleton and the bone
/// weights and convex collision bodies; further vertex frames are skipped. Z is up, units are world
/// units, the model faces +X. Layout: analysis/formats/xmd.md.
/// </summary>
public sealed class XmdModel
{
    private const float Quantum16 = 1f / 65535f;

    private XmdModel(XmdMesh[] levels, float[] levelDistances)
    {
        Levels = levels;
        LevelDistances = levelDistances;
    }

    public IReadOnlyList<XmdMesh> Levels { get; }

    /// <summary>LODBIAS: level k + 1 is drawn beyond distance k.</summary>
    public IReadOnlyList<float> LevelDistances { get; }

    /// <summary>MXR1004B100: последний превышенный порог; равенство сохраняет более подробный уровень.</summary>
    public int SelectLevel(float distance)
    {
        for (var index = Math.Min(LevelDistances.Count, Levels.Count - 1) - 1; index >= 0; index--)
        {
            if (distance > LevelDistances[index]) { return index + 1; }
        }
        return 0;
    }

    /// <summary>
    /// The skeleton of level 0, which the engine poses and draws every level with
    /// (GetParam(1), MXR.dll 10042620). Weapons and props keep only attach points in it.
    /// </summary>
    public Skeleton? Skeleton => Levels[0].Skeleton;

    /// <summary>
    /// The surface a cluster of <paramref name="level"/> is drawn with. A coarser level whose surface
    /// names only textures the game does not have takes the one surface the full level draws: the
    /// far level of cubelantern1_0 (Eam2 and others) names CUBELANTERN11, which no container holds,
    /// and the engine's SPECIAL_DEFAULT drew the distant lanterns as white, red, green and blue
    /// cubes (decisions.md, «Отличия»). Everything else keeps its own surface.
    /// </summary>
    public static Surface DrawnSurface(IReadOnlyList<XmdMesh> levels, int level, int index, Func<string, bool> textureExists)
    {
        var surface = levels[level].Surfaces[index];
        if (level == 0 || !LacksTextures(surface, textureExists)) { return surface; }
        var full = levels[0];
        var drawn = full.Clusters.Select(cluster => cluster.Surface).Distinct().ToList();
        return drawn.Count == 1 && (uint)drawn[0] < full.Surfaces.Count && !LacksTextures(full.Surfaces[drawn[0]], textureExists)
            ? full.Surfaces[drawn[0]] : surface;
    }

    private static bool LacksTextures(Surface surface, Func<string, bool> textureExists)
    {
        var names = surface.Sequences.SelectMany(sequence => sequence.KeyFrames).SelectMany(frame => frame.Layers)
            .Select(layer => layer.Texture).Where(name => name.Length > 0 && !name.StartsWith('$')).ToList();
        return names.Count > 0 && !names.Any(textureExists);
    }

    /// <summary>The full-detail level's convex hit bodies.</summary>
    public IReadOnlyList<XmdSolid> Solids => Levels[0].Solids;

    public static XmdModel Open(string path, bool allLevels = false)
    {
        using var file = DataFile.Open(path);
        return Read(file, allLevels);
    }

    /// <exception cref="InvalidDataException">The model is malformed.</exception>
    public static XmdModel Read(DataFile file, bool allLevels = false)
    {
        var directories = file.Root.Where(entry => entry.Name == "EXTENDEDMODEL").ToList();
        if (directories.Count == 0)
        {
            throw new InvalidDataException("The file holds no EXTENDEDMODEL.");
        }

        // ReviewV6 #277 (F6-1): one unpacking budget for the whole file, derived from
        // its length - a fresh budget per level let N levels unpack past it.
        var budget = (int)Math.Min(file.Length * DiskCompression.MaxFileExpansion, int.MaxValue);
        var levels = new List<XmdMesh>();
        foreach (var directory in allLevels ? directories : directories.Take(1))
        {
            levels.Add(ReadMesh(file, directory, levels.Count > 0 ? levels[0].Surfaces : null, ref budget));
        }

        var bias = directories[0].Find("LODBIAS");
        var distances = bias is null ? [] : Floats(file.ReadData(bias), bias.UserData0);
        return new XmdModel([.. levels], distances);
    }

    private static XmdMesh ReadMesh(DataFile file, DataFileEntry directory, IReadOnlyList<Surface>? inherited, ref int budget)
    {
        var version = directory.Find("VERSION")?.UserData0 ?? 0x100;
        if (version > 0x301)
        {
            throw new InvalidDataException($"Unsupported model version 0x{version:X}.");
        }

        var surfacesEntry = directory.Find("SURFACES");
        IReadOnlyList<Surface> surfaces = surfacesEntry is not null
            ? SurfaceBinary.ReadAll(file.ReadData(surfacesEntry), surfacesEntry.UserData0)
            : inherited ?? [];
        var clusters = new List<XmdCluster>();
        if (directory.Find("COMPRESSEDCLUSTERS") is { } packed)
        {
            // The shared file budget (above) pays for this level's clusters too.
            var packedData = file.ReadData(packed);
            using var inner = DataFile.Read(new MemoryStream(DiskCompression.Decompress(packedData, ref budget)));
            clusters.AddRange(inner.Root.Where(entry => entry.Name == "CLUSTER").Select(cluster => ReadCluster(inner, cluster)));
            if (clusters.Count != packed.UserData0)
            {
                throw new InvalidDataException($"COMPRESSEDCLUSTERS says {packed.UserData0} clusters, holds {clusters.Count}.");
            }
        }
        else if (directory.Find("CLUSTERS") is { } plain)
        {
            clusters.AddRange(plain.FindAll("CLUSTER").Select(cluster => ReadCluster(file, cluster)));
        }
        else
        {
            throw new InvalidDataException("The model has no clusters.");
        }

        foreach (var cluster in clusters)
        {
            if (cluster.Surface >= surfaces.Count)
            {
                throw new InvalidDataException("Cluster surface out of range.");
            }
        }

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var position in clusters.SelectMany(cluster => cluster.Positions))
        {
            min = Vector3.Min(min, position);
            max = Vector3.Max(max, position);
        }

        // A mesh without vertices is a point at its origin, not a box turned inside out (review V9, swe-5).
        if (min.X > max.X) { min = max = Vector3.Zero; }

        var skeleton = directory.Find("SKELETON") is { IsDirectory: true } skeletonDirectory ? Skeleton.Read(file, skeletonDirectory) : null;
        var solids = directory.Find("SOLIDS") is { } solidsEntry ? ReadSolids(file.ReadData(solidsEntry), solidsEntry.UserData0) : [];
        return new XmdMesh(surfaces, [.. clusters], min, max) { Skeleton = skeleton, Solids = solids };
    }

    private static XmdSolid[] ReadSolids(ReadOnlySpan<byte> data, int count)
    {
        // A solid is its 8-byte header with no planes.
        Counts.CheckCount(count, 8, data.Length, "SOLIDS bodies");

        var solids = new XmdSolid[count];
        var offset = 0;
        for (var i = 0; i < solids.Length; i++)
        {
            if (data.Length - offset < 8)
            {
                throw new InvalidDataException("Short CXR_ThinSolid header.");
            }

            var version = BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
            var planeCount = BinaryPrimitives.ReadInt16LittleEndian(data[(offset + 2)..]);
            if (version != 0x100 || planeCount < 0)
            {
                throw new InvalidDataException($"Invalid CXR_ThinSolid version/count 0x{version:X}/{planeCount}.");
            }

            var size = 8 + (planeCount * 16);
            if (data.Length - offset < size)
            {
                throw new InvalidDataException("Short CXR_ThinSolid planes.");
            }

            var planes = new Plane[planeCount];
            for (var p = 0; p < planes.Length; p++)
            {
                var at = offset + 8 + (p * 16);
                planes[p] = new Plane(Vector(data, at), Single(data, at + 12));
            }

            solids[i] = new XmdSolid(
                BinaryPrimitives.ReadUInt16LittleEndian(data[(offset + 4)..]),
                BinaryPrimitives.ReadUInt16LittleEndian(data[(offset + 6)..]),
                planes);
            offset += size;
        }

        if (offset != data.Length)
        {
            throw new InvalidDataException($"SOLIDS says {count} bodies but has {data.Length - offset} trailing bytes.");
        }

        return solids;
    }

    private static XmdCluster ReadCluster(DataFile file, DataFileEntry cluster)
    {
        var misc = file.ReadData(Entry(cluster, "MISCELLANEOUS"));
        var surface = misc.Length >= 4 ? BinaryPrimitives.ReadUInt16LittleEndian(misc.AsSpan(2)) : throw new InvalidDataException("Short MISCELLANEOUS.");

        var framesEntry = Entry(cluster, "VERTEXFRAMES");
        var frames = file.ReadData(framesEntry);
        var (positions, normals) = framesEntry.UserData0 > 0 ? ReadVertexFrame(frames) : ([], []);

        var uvEntry = Entry(cluster, "TVERTEXFRAMES");
        var uv = ReadTextureFrame(file.ReadData(uvEntry), uvEntry.UserData1);
        if (uv.Length != positions.Length)
        {
            throw new InvalidDataException("Texture coordinates do not match the vertices.");
        }

        var trianglesEntry = Entry(cluster, "TRIANGLES");
        var data = file.ReadData(trianglesEntry);
        // In long: a negative count wraps to a small size in 32 bits and then overflows the index array.
        if ((long)trianglesEntry.UserData0 * 6 != data.Length)
        {
            throw new InvalidDataException("TRIANGLES size does not match its count.");
        }

        var indices = new int[trianglesEntry.UserData0 * 3];
        for (var i = 0; i < indices.Length; i++)
        {
            indices[i] = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i * 2));
            if (indices[i] >= positions.Length)
            {
                throw new InvalidDataException("Triangle index out of range.");
            }
        }

        return new XmdCluster(surface, positions, normals, uv, indices) { BoneWeights = ReadBoneWeights(file, cluster, positions.Length) };
    }

    // BONEVERTEXINFO: uint32 per vertex, bits 8-15 the influence count, bits 16-31 the first one.
    // BONEINFLUENCE version (user1) 0x200: uint8 node, uint8 weight/255 (10087D70); version 0:
    // uint16 node, float weight (10087C10). Then the weights are normalized as 1008BF20 does.
    private static XmdBoneWeights? ReadBoneWeights(DataFile file, DataFileEntry cluster, int vertices)
    {
        var infoEntry = cluster.Find("BONEVERTEXINFO");
        if (infoEntry is null || infoEntry.UserData0 <= 0)
        {
            return null;
        }

        var influenceEntry = cluster.Find("BONEINFLUENCE") ?? throw new InvalidDataException("BONEVERTEXINFO without BONEINFLUENCE.");
        var info = file.ReadData(infoEntry);
        if (infoEntry.UserData0 != vertices || info.Length < vertices * 4)
        {
            throw new InvalidDataException("BONEVERTEXINFO does not match the vertices.");
        }

        var count = influenceEntry.UserData0;
        var packed = influenceEntry.UserData1 switch
        {
            0x200 => true,
            0 => false,
            _ => throw new InvalidDataException($"Unsupported BONEINFLUENCE version 0x{influenceEntry.UserData1:X}."),
        };
        var data = file.ReadData(influenceEntry);
        if (count < 0 || (long)count * (packed ? 2 : 6) > data.Length)
        {
            throw new InvalidDataException("BONEINFLUENCE is shorter than its count.");
        }

        var nodes = new int[count];
        var weights = new float[count];
        for (var i = 0; i < count; i++)
        {
            nodes[i] = packed ? data[i * 2] : BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i * 6));
            weights[i] = packed ? data[(i * 2) + 1] * 0.0039215689f : Single(data, (i * 6) + 2);
        }

        var first = new int[vertices];
        var counts = new int[vertices];
        for (var v = 0; v < vertices; v++)
        {
            var word = BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(v * 4));
            first[v] = (int)(word >> 16);
            counts[v] = (int)((word >> 8) & 0xFF);
            if (first[v] + Math.Max(counts[v], 1) > count)
            {
                throw new InvalidDataException("A vertex names influences past the end of BONEINFLUENCE.");
            }

            var sum = 0f;
            var k = first[v];
            for (var end = first[v] + counts[v] - 1; k < end; k++)
            {
                weights[k] = sum + weights[k] > 1 ? 1 - sum : weights[k];
                sum += weights[k];
            }

            // The engine writes the last weight even for a vertex without influences.
            weights[k] = 1 - sum;
        }

        return new XmdBoneWeights(first, counts, nodes, weights);
    }

    // CTM_VertexFrame::Read 10087F10: uint32 version, float radius, float3 min, float3 max, uint32,
    // float3 centre, [uint32 for 0x201 and 0x202], int32 n; 0x202 stores positions as uint16 steps
    // between min and max and normals as sbyte/127, older versions store floats.
    private static (Vector3[] Positions, Vector3[] Normals) ReadVertexFrame(byte[] data)
    {
        var span = data.AsSpan();
        var version = data.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(span) : throw new InvalidDataException("Short vertex frame.");
        if (version is not (0x200 or 0x201 or 0x202))
        {
            throw new InvalidDataException($"Unsupported vertex frame version 0x{version:X}.");
        }

        var position = 48 + (version >= 0x201 ? 4 : 0);
        if (data.Length < position + 4)
        {
            throw new InvalidDataException("Short vertex frame header.");
        }

        var min = Vector(span, 8);
        var max = Vector(span, 20);
        var count = BinaryPrimitives.ReadInt32LittleEndian(span[position..]);
        position += 4;
        // 0x202: three uint16 and three sbyte per vertex; older: two float3.
        Counts.CheckCount(count, version == 0x202 ? 9 : 24, data.Length - position, "VERTEXFRAMES vertices");
        var positions = new Vector3[count];
        var normals = new Vector3[count];
        if (version == 0x202)
        {
            var step = (max - min) * Quantum16;
            for (var i = 0; i < count; i++, position += 6)
            {
                var q = new Vector3(
                    BinaryPrimitives.ReadUInt16LittleEndian(span[position..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(span[(position + 2)..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(span[(position + 4)..]));
                positions[i] = min + (q * step);
            }

            for (var i = 0; i < count; i++, position += 3)
            {
                normals[i] = new Vector3((sbyte)span[position], (sbyte)span[position + 1], (sbyte)span[position + 2]) / 127f;
            }
        }
        else
        {
            for (var i = 0; i < count; i++, position += 12)
            {
                positions[i] = Vector(span, position);
            }

            for (var i = 0; i < count; i++, position += 12)
            {
                normals[i] = Vector(span, position);
            }
        }

        return (positions, normals);
    }

    // CTM_TVertexFrame::Read 10088F00: version 0x200 = int32 n, float2 min, float2 max, n x uint16x2
    // steps between them; version 0 = int32 n, n x float2. V = 0 is the texture's first row.
    private static Vector2[] ReadTextureFrame(byte[] data, int version)
    {
        var span = data.AsSpan();
        var (header, size) = version switch
        {
            0x200 => (20, 4),
            0 => (4, 8),
            _ => throw new InvalidDataException($"Unsupported texture frame version 0x{version:X}."),
        };
        if (data.Length < header)
        {
            throw new InvalidDataException("Short texture frame header.");
        }

        var count = BinaryPrimitives.ReadInt32LittleEndian(span);
        Counts.CheckCount(count, size, data.Length - header, "TVERTEXFRAMES vertices");
        var uv = new Vector2[count];
        if (version == 0x200)
        {
            var min = new Vector2(Single(span, 4), Single(span, 8));
            var max = new Vector2(Single(span, 12), Single(span, 16));
            var step = (max - min) * Quantum16;
            for (var i = 0; i < count; i++)
            {
                var q = new Vector2(BinaryPrimitives.ReadUInt16LittleEndian(span[(20 + (i * 4))..]), BinaryPrimitives.ReadUInt16LittleEndian(span[(22 + (i * 4))..]));
                uv[i] = min + (q * step);
            }
        }
        else
        {
            for (var i = 0; i < count; i++)
            {
                uv[i] = new Vector2(Single(span, 4 + (i * 8)), Single(span, 8 + (i * 8)));
            }
        }

        return uv;
    }

    private static float[] Floats(byte[] data, int count)
    {
        // ReviewV9 F9-7: a negative count (LODBIAS user0) is no values, not an OverflowException past TryRead.
        var values = new float[Math.Clamp(count, 0, data.Length / 4)];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = Single(data, i * 4);
        }

        return values;
    }

    private static DataFileEntry Entry(DataFileEntry directory, string name) =>
        directory.Find(name) ?? throw new InvalidDataException($"CLUSTER has no {name} entry.");

    private static Vector3 Vector(ReadOnlySpan<byte> span, int offset) =>
        new(Single(span, offset), Single(span, offset + 4), Single(span, offset + 8));

    private static float Single(ReadOnlySpan<byte> span, int offset) =>
        BinaryPrimitives.ReadSingleLittleEndian(span[offset..]);
}
