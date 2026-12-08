using System.Buffers.Binary;
using Reclave.Formats.DataFiles;

namespace Reclave.Formats.Worlds;

/// <summary>
/// A fog portal (FOGPORTALS, 16 bytes; analysis/formats/pvs.md §FOGPORTALS): the portal polygon cut
/// into <see cref="FaceCount"/> faces of FOGPORTALFACES from <see cref="FirstFace"/>, over its own
/// vertices [<see cref="FirstVertex"/>, <see cref="FirstVertex"/> + <see cref="VertexCount"/>) of
/// VERTICES. Record 0 is empty: a portal with fog portal 0 has none.
/// </summary>
public readonly record struct BspFogPortal(int FirstVertex, int VertexCount, int FirstFace, int FaceCount);

/// <summary>
/// A face of a fog portal (FOGPORTALFACES, 8 bytes): a convex polygon of <see cref="VertexCount"/>
/// entries of VERTEXINDICES from <see cref="FirstIndex"/>, all inside its portal's vertex range.
/// </summary>
public readonly record struct BspFogPortalFace(int FirstIndex, int VertexCount);

/// <summary>
/// FOGPORTALS and FOGPORTALFACES of a world's model 0, read as CXR_Model_BSP reads them (MXR.dll
/// 100ACC90: records 100D1150, faces 100D10E0) inside the branch that reads PORTALS. Only the BSP
/// fog draws them (WBSPFog.cpp, analysis/engine/fog-volumes.md); a portal names its fog portal in
/// <see cref="BspPortal.FogPortal"/>.
/// </summary>
public sealed class BspFogPortals
{
    private const int PortalSize = 16;
    private const int FaceSize = 8;

    private BspFogPortals(BspFogPortal[] portals, BspFogPortalFace[] faces)
    {
        Portals = portals;
        Faces = faces;
    }

    /// <summary>No fog portals: worlds without FOGPORTALS.</summary>
    internal static BspFogPortals None() => new([], []);

    /// <summary>FOGPORTALS; record 0 is the empty one.</summary>
    public IReadOnlyList<BspFogPortal> Portals { get; }

    /// <summary>FOGPORTALFACES.</summary>
    public IReadOnlyList<BspFogPortalFace> Faces { get; }

    internal static BspFogPortals Read(DataFile file, DataFileEntry directory, int vertexCount, IReadOnlyList<int> vertexIndices)
    {
        if (directory.Find("FOGPORTALS") is not { } portalsEntry)
        {
            return None();
        }

        // Four uint32 (100D1150), two uint32 (100D10E0); the loader reads FOGPORTALFACES only after FOGPORTALS.
        var portals = ReadArray(portalsEntry, PortalSize, file, span => new BspFogPortal(
            BinaryPrimitives.ReadInt32LittleEndian(span),
            BinaryPrimitives.ReadInt32LittleEndian(span[4..]),
            BinaryPrimitives.ReadInt32LittleEndian(span[8..]),
            BinaryPrimitives.ReadInt32LittleEndian(span[12..])));
        var faces = directory.Find("FOGPORTALFACES") is { } facesEntry
            ? ReadArray(facesEntry, FaceSize, file, span => new BspFogPortalFace(
                BinaryPrimitives.ReadInt32LittleEndian(span),
                BinaryPrimitives.ReadInt32LittleEndian(span[4..])))
            : [];

        // The engine numbers a face's vertices from its portal's first one (100B9180, 100B9460):
        // an index outside the portal's range would draw another portal's vertex or none.
        // ReviewV9 F9-3: portals and faces may share ranges, so walking every portal's faces and
        // every face's indices was portals x faces x vertices (a world of 4.8 MB, 50 s). Each face's
        // lowest and highest vertex come from one range query, each portal's from another.
        // A face some portal names is checked once: the portals' ranges marked by a difference array.
        var named = new int[faces.Length + 1];
        foreach (var portal in portals)
        {
            if (portal.FirstVertex < 0 || portal.VertexCount < 0 || (long)portal.FirstVertex + portal.VertexCount > vertexCount ||
                portal.FirstFace < 0 || portal.FaceCount < 0 || (long)portal.FirstFace + portal.FaceCount > faces.Length)
            {
                throw new InvalidDataException("Fog portal references out of range.");
            }

            named[portal.FirstFace]++;
            named[portal.FirstFace + portal.FaceCount]--;
        }

        var indexBounds = new RangeBounds(vertexIndices);
        var faceLow = new int[faces.Length];
        var faceHigh = new int[faces.Length];
        var portalsOver = 0;
        for (var f = 0; f < faces.Length; f++)
        {
            portalsOver += named[f];
            if (portalsOver == 0)
            {
                continue;
            }

            var face = faces[f];
            if (face.FirstIndex < 0 || face.VertexCount < 3 || (long)face.FirstIndex + face.VertexCount > vertexIndices.Count)
            {
                throw new InvalidDataException("Fog portal face references out of range.");
            }

            (faceLow[f], faceHigh[f]) = indexBounds.Query(face.FirstIndex, face.VertexCount);
        }

        var lowBounds = new RangeBounds(faceLow);
        var highBounds = new RangeBounds(faceHigh);
        foreach (var portal in portals)
        {
            if (portal.FaceCount == 0)
            {
                continue;
            }

            var low = lowBounds.Query(portal.FirstFace, portal.FaceCount).Min;
            var high = highBounds.Query(portal.FirstFace, portal.FaceCount).Max;
            if (low < portal.FirstVertex || high >= portal.FirstVertex + portal.VertexCount)
            {
                var vertex = low < portal.FirstVertex ? low : high;
                throw new InvalidDataException($"Fog portal face vertex {vertex} outside its portal.");
            }
        }

        return new BspFogPortals(portals, faces);
    }

    // The lowest and highest value of any range of a list in O(log n): a tree over pairs.
    private sealed class RangeBounds
    {
        private readonly int _leaves;
        private readonly int[] _min;
        private readonly int[] _max;

        public RangeBounds(IReadOnlyList<int> values)
        {
            _leaves = Math.Max(1, values.Count);
            _min = new int[2 * _leaves];
            _max = new int[2 * _leaves];
            Array.Fill(_min, int.MaxValue);
            Array.Fill(_max, int.MinValue);
            for (var i = 0; i < values.Count; i++)
            {
                _min[_leaves + i] = _max[_leaves + i] = values[i];
            }

            for (var i = _leaves - 1; i > 0; i--)
            {
                _min[i] = Math.Min(_min[2 * i], _min[(2 * i) + 1]);
                _max[i] = Math.Max(_max[2 * i], _max[(2 * i) + 1]);
            }
        }

        public (int Min, int Max) Query(int first, int count)
        {
            int min = int.MaxValue, max = int.MinValue;
            for (int left = first + _leaves, right = first + count + _leaves; left < right; left >>= 1, right >>= 1)
            {
                if ((left & 1) != 0)
                {
                    min = Math.Min(min, _min[left]);
                    max = Math.Max(max, _max[left]);
                    left++;
                }

                if ((right & 1) != 0)
                {
                    right--;
                    min = Math.Min(min, _min[right]);
                    max = Math.Max(max, _max[right]);
                }
            }

            return (min, max);
        }
    }

    private static T[] ReadArray<T>(DataFileEntry entry, int elementSize, DataFile file, Func<ReadOnlySpan<byte>, T> read)
    {
        var count = entry.UserData0;
        if (count < 0 || (long)count * elementSize != entry.DataSize)
        {
            throw new InvalidDataException($"{entry.Name}: {entry.DataSize} bytes do not hold {count} elements of {elementSize}.");
        }

        var data = file.ReadData(entry);
        var items = new T[count];
        for (var i = 0; i < count; i++)
        {
            items[i] = read(data.AsSpan(i * elementSize, elementSize));
        }

        return items;
    }
}
