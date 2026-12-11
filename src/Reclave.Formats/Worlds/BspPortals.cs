using System.Buffers.Binary;
using System.Numerics;
using Reclave.Formats.DataFiles;

namespace Reclave.Formats.Worlds;

/// <summary>
/// A leaf of the portal tree (PORTALLEAVES2, 66 bytes; analysis/formats/pvs.md): a cell of open space
/// bounded by solid and by portals. Structural leaves of the BSP tree point to it
/// (<see cref="BspNode.PortalLeaf"/>). Its portals are <see cref="PortalCount"/> entries of
/// PORTALINDICES from <see cref="FirstPortal"/>; <see cref="Medium"/> is the medium of the cell and
/// <see cref="MediumFlags"/> a copy of that medium's flags; its row of the PVS is
/// <see cref="PvsBitCount"/> bits from byte <see cref="PvsOffset"/>. <see cref="Set"/> is 1 for the leaves
/// the tree uses and 2 for an unreferenced second copy that older compiles carry (leaf 0 has 0); the
/// engine never reads it.
/// </summary>
public readonly record struct BspPortalLeaf(int PortalCount, int FirstPortal, Vector3 BoundsMin, Vector3 BoundsMax, int MediumFlags, int Medium, int PvsOffset, int PvsBitCount, int Set);

/// <summary>
/// A portal (PORTALS, 18 bytes): a convex polygon of <see cref="VertexCount"/> entries of VERTEXINDICES
/// from <see cref="FirstIndex"/> on plane <see cref="Plane"/>, between the structural leaves
/// <see cref="FrontNode"/> (in front of the plane) and <see cref="BackNode"/>. Both are BSP node numbers,
/// not portal leaves. A non-zero <see cref="UserPortal"/> is the number a <c>func_userportal</c> opens
/// and closes; the portal is passable only while it is open. A non-zero <see cref="FogPortal"/> is the
/// record of <see cref="BspPortals.FogPortals"/> the BSP fog draws over the portal (MXR.dll 100B9670).
/// </summary>
public readonly record struct BspPortal(int FirstIndex, int VertexCount, int UserPortal, int Plane, int FrontNode, int BackNode, int FogPortal = 0);

/// <summary>
/// Portals and the potentially visible set of a world's model 0, read as CXR_Model_BSP reads them
/// (MXR.dll 100ACC90: leaves 100D29A0, portals 100D0FD0) and decoded as SceneGraph_PVSGet decodes
/// them (100D8230). Only model 0 of a world has portal leaves; worlds without PORTALS (the prefabs)
/// have leaves but no portals and no PVS. Layout: analysis/formats/pvs.md.
/// </summary>
public sealed class BspPortals
{
    private const int LeafVersion = 0x200;
    private const int LeafSize = 66;
    private const int PortalSize = 18;

    private readonly byte[] _pvs;

    private BspPortals(BspPortalLeaf[] leaves, BspPortal[] portals, int[] leafPortals, byte[] pvs, int leafCount, BspFogPortals fogPortals)
    {
        Leaves = leaves;
        Portals = portals;
        LeafPortals = leafPortals;
        _pvs = pvs;
        LeafCount = leafCount;
        FogPortals = fogPortals;
    }

    /// <summary>FOGPORTALS and FOGPORTALFACES; empty in the worlds without fog portals.</summary>
    public BspFogPortals FogPortals { get; }

    /// <summary>Every record of PORTALLEAVES2, the unreferenced ones included; leaf 0 is empty.</summary>
    public IReadOnlyList<BspPortalLeaf> Leaves { get; }

    public IReadOnlyList<BspPortal> Portals { get; }

    /// <summary>PORTALINDICES: portal numbers of the leaves, each portal listed by both of its leaves.</summary>
    public IReadOnlyList<int> LeafPortals { get; }

    /// <summary>
    /// The leaves the BSP tree uses: 1 + the largest number a structural leaf points to (MXR.dll
    /// 100A9690). PVS rows and the scene graph cover leaves [0, LeafCount); leaves past it are the
    /// unreferenced copy.
    /// </summary>
    public int LeafCount { get; }

    /// <summary>Whether the world has a PVS; without one the engine cannot answer a visibility query.</summary>
    public bool HasVisibility => _pvs.Length > 0;

    /// <summary>Bytes of the engine's row buffer, (LeafCount >> 3) + 2 (MXR.dll 100CB380).</summary>
    public int RowBytes => (LeafCount >> 3) + 2;

    /// <summary>
    /// Decodes the PVS row of <paramref name="leaf"/> into <paramref name="visible"/>: bit i (byte
    /// i >> 3, bit i &amp; 7) is set when leaf i may be seen from it. Returns the number of bits the row
    /// decodes to, which may exceed the leaf count (runs come in even lengths) and, in four rows of the
    /// game, falls short of it: the engine then leaves the previous row's bits behind; here they stay 0.
    /// Bits past the span are dropped.
    /// </summary>
    /// <remarks>
    /// A row is a bit stream, least significant bit first. A 1 is followed by three literal bits; a 0
    /// by a 3-bit count c and a value bit, giving 2c + 2 copies of the value.
    /// </remarks>
    public int DecodeRow(int leaf, Span<byte> visible)
    {
        visible.Clear();
        var record = Leaves[leaf];
        if (!HasVisibility)
        {
            return 0;
        }

        var source = _pvs.AsSpan(record.PvsOffset);
        var length = record.PvsBitCount;
        int read = 0, written = 0;
        while (read < length)
        {
            if (Bit(source, read++))
            {
                for (var k = 0; k < 3; k++)
                {
                    Put(visible, written++, Bit(source, read++));
                }
            }
            else
            {
                var run = (2 * ((Bit(source, read) ? 1 : 0) + (Bit(source, read + 1) ? 2 : 0) + (Bit(source, read + 2) ? 4 : 0))) + 2;
                var value = Bit(source, read + 3);
                read += 4;
                for (var k = 0; k < run; k++)
                {
                    Put(visible, written++, value);
                }
            }
        }

        return written;
    }

    internal static BspPortals? Read(DataFile file, DataFileEntry directory, IReadOnlyList<BspNode> nodes, int planeCount, int vertexCount, IReadOnlyList<int> vertexIndices)
    {
        var vertexIndexCount = vertexIndices.Count;
        if (directory.Find("PORTALLEAVES2") is not { } leavesEntry)
        {
            return null;
        }

        // uint16 version, uint16 ×2 (fog fields, version 0x200 only), uint32 set, uint16 portal count,
        // uint16 first portal, float3 min, float3 max, uint32 medium flags, uint32 medium,
        // uint32 PVS offset, uint32 0, uint16 PVS bits, uint16 0, 8 bytes 0 (100D29A0).
        var leaves = ReadArray(file, leavesEntry, LeafSize, span =>
        {
            var version = BinaryPrimitives.ReadUInt16LittleEndian(span);
            if (version != LeafVersion)
            {
                throw new InvalidDataException($"Unsupported portal leaf version 0x{version:X}.");
            }

            return new BspPortalLeaf(
                BinaryPrimitives.ReadUInt16LittleEndian(span[10..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[12..]),
                new Vector3(Single(span, 14), Single(span, 18), Single(span, 22)),
                new Vector3(Single(span, 26), Single(span, 30), Single(span, 34)),
                BinaryPrimitives.ReadInt32LittleEndian(span[38..]),
                BinaryPrimitives.ReadInt32LittleEndian(span[42..]),
                BinaryPrimitives.ReadInt32LittleEndian(span[46..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[54..]),
                BinaryPrimitives.ReadInt32LittleEndian(span[6..]));
        });

        // uint32 first vertex index, uint8 count, uint8 (unread), uint16 user portal, uint16 plane,
        // uint16 front node, uint16 back node, uint16 (unread), uint16 fog portal (100D0FD0; the fog
        // reads +16 in 100B86A0 and 100B9670).
        BspPortal[] portals = [];
        int[] leafPortals = [];
        byte[] pvs = [];
        var fogPortals = BspFogPortals.None();
        if (directory.Find("PORTALS") is { } portalsEntry)
        {
            portals = ReadArray(file, portalsEntry, PortalSize, span => new BspPortal(
                BinaryPrimitives.ReadInt32LittleEndian(span),
                span[4],
                BinaryPrimitives.ReadUInt16LittleEndian(span[6..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[8..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[10..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[12..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[16..])));
            fogPortals = BspFogPortals.Read(file, directory, vertexCount, vertexIndices);
            var indicesEntry = directory.Find("PORTALINDICES") ?? throw new InvalidDataException("No PORTALINDICES entry.");
            leafPortals = ReadArray(file, indicesEntry, 2, span => (int)BinaryPrimitives.ReadUInt16LittleEndian(span));
            if (directory.Find("PVS") is { } pvsEntry)
            {
                pvs = file.ReadData(pvsEntry);
                if (pvs.Length != pvsEntry.UserData0)
                {
                    throw new InvalidDataException($"PVS: {pvs.Length} bytes, {pvsEntry.UserData0} expected.");
                }
            }
        }

        var leafCount = 0;
        foreach (var node in nodes)
        {
            if (node.IsStructuralLeaf)
            {
                if (node.PortalLeaf >= leaves.Length)
                {
                    throw new InvalidDataException($"Structural leaf points to portal leaf {node.PortalLeaf} of {leaves.Length}.");
                }

                leafCount = Math.Max(leafCount, node.PortalLeaf + 1);
            }
        }

        foreach (var leaf in leaves)
        {
            // Without a PVS the engine never walks a row, and the row fields may hold anything.
            if ((long)leaf.FirstPortal + leaf.PortalCount > leafPortals.Length ||
                (pvs.Length > 0 && (leaf.PvsOffset < 0 || (long)leaf.PvsOffset + ((leaf.PvsBitCount + 7) >> 3) > pvs.Length)))
            {
                throw new InvalidDataException("Portal leaf references out of range.");
            }
        }

        foreach (var index in leafPortals)
        {
            if (index >= portals.Length)
            {
                throw new InvalidDataException($"Leaf portal {index} out of range.");
            }
        }

        // Like the faces (ReviewV11 F11-1): the portals' polygons do not multiply VERTEXINDICES.
        if (portals.Sum(portal => (long)portal.VertexCount) > vertexIndexCount)
        {
            throw new InvalidDataException($"The portals have more corners than the {vertexIndexCount} VERTEXINDICES.");
        }

        foreach (var portal in portals)
        {
            if (portal.FirstIndex < 0 || portal.VertexCount < 3 || (long)portal.FirstIndex + portal.VertexCount > vertexIndexCount ||
                portal.Plane >= planeCount || portal.FrontNode >= nodes.Count || portal.BackNode >= nodes.Count ||
                (portal.FogPortal != 0 && portal.FogPortal >= fogPortals.Portals.Count))
            {
                throw new InvalidDataException("Portal references out of range.");
            }
        }

        return new BspPortals(leaves, portals, leafPortals, pvs, leafCount, fogPortals);
    }

    private static T[] ReadArray<T>(DataFile file, DataFileEntry entry, int elementSize, Func<ReadOnlySpan<byte>, T> read) where T : struct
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

    private static bool Bit(ReadOnlySpan<byte> data, int index) =>
        (index >> 3) < data.Length && (data[index >> 3] & (1 << (index & 7))) != 0;

    private static void Put(Span<byte> bits, int index, bool value)
    {
        if (value && (index >> 3) < bits.Length)
        {
            bits[index >> 3] |= (byte)(1 << (index & 7));
        }
    }

    private static float Single(ReadOnlySpan<byte> span, int offset) =>
        BinaryPrimitives.ReadSingleLittleEndian(span[offset..]);
}
