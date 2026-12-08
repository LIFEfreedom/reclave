using System.Numerics;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Navigation;
using Reclave.Formats.Worlds;

namespace Reclave.Formats.Tests;

/// <summary>Независимый писатель маленьких сеток с октодеревьями в исходном формате.</summary>
internal static class NavigationBuilder
{
    public static TestNode Grid(Func<NavCell, byte> value, int blocksX = 1, Vector3 origin = default)
    {
        static byte[] Bytes(Action<BinaryWriter> write)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            write(writer); return stream.ToArray();
        }
        var desc = Bytes(w =>
        {
            w.Write((ushort)0x200);
            foreach (var n in new[] { blocksX, 1, 1, blocksX * 64, 64, 64 }) { w.Write(n); }
            w.Write(origin.X); w.Write(origin.Y); w.Write(origin.Z);
            foreach (var n in new[] { 8f, 128f, 512f, 0.125f, 1f / 128, 1f / 512 }) { w.Write(n); }
        });
        var tiles = new List<byte>(); var indices = new List<ushort>();
        var offsets = new List<int>(); var planes = new List<byte>(); var tileTiles = new List<ushort>();
        for (var block = 0; block < blocksX; block++)
        for (var z = 0; z < 4; z++)
        for (var y = 0; y < 4; y++)
        for (var x = 0; x < 4; x++)
        {
            tileTiles.Add((ushort)(tiles.Count / 3));
            tiles.Add(4); tiles.Add((byte)indices.Count); tiles.Add((byte)(indices.Count >> 8));
            for (var bit = 0; bit < 4; bit++)
            {
                indices.Add((ushort)offsets.Count); offsets.Add(planes.Count);
                var bits = new List<int>();
                Cube((block * 4 + x) * 16, y * 16, z * 16, 16);
                for (var at = 0; at < bits.Count; at += 8)
                {
                    var b = 0;
                    for (var i = 0; i < 8 && at + i < bits.Count; i++) { b |= bits[at + i] << i; }
                    planes.Add((byte)b);
                }
                void Cube(int cx, int cy, int cz, int side)
                {
                    var v = (value(new(cx, cy, cz)) >> bit) & 1;
                    var uniform = true;
                    for (var iz = cz; iz < cz + side && uniform; iz++)
                    for (var iy = cy; iy < cy + side && uniform; iy++)
                    for (var ix = cx; ix < cx + side && uniform; ix++)
                    { uniform = ((value(new(ix, iy, iz)) >> bit) & 1) == v; }
                    if (side == 1) { bits.Add(v); return; }
                    bits.Add(uniform ? 0 : 1);
                    if (uniform) { bits.Add(v); return; }
                    var h = side / 2;
                    for (var dz = 0; dz <= h; dz += h)
                    for (var dy = 0; dy <= h; dy += h)
                    for (var dx = 0; dx <= h; dx += h) { Cube(cx + dx, cy + dy, cz + dz, h); }
                }
            }
        }
        byte[] Words(IEnumerable<ushort> values) => Bytes(w => { foreach (var v in values) { w.Write(v); } });
        var compressed = Bytes(w =>
        { w.Write(planes.Count); w.Write(offsets.Count); w.Write(planes.ToArray()); foreach (var o in offsets) { w.Write(o); } });
        return TestNode.Dir("NAVIGATIONGRID", 0,
            TestNode.Leaf("GRIDDESC", desc),
            TestNode.Leaf("CODEBOOK", Words(Enumerable.Range(0, blocksX).Select(i => (ushort)i)), blocksX, 0x200),
            TestNode.Leaf("TILETILES", Words(tileTiles), blocksX, 0x200),
            TestNode.Leaf("TILES", tiles.ToArray(), tiles.Count / 3, 0x200),
            TestNode.Leaf("BITPLANEINDICES", Words(indices), indices.Count, 0x200),
            TestNode.Leaf("COMPRESSEDBITPLANES", compressed, offsets.Count, 0x200));
    }

    public static World World(TestNode grid, params TestNode[] extra)
    {
        using var file = DataFile.Read(new MemoryStream(DataFileBuilder.Build(false, [grid, .. extra])));
        return Formats.Worlds.World.Read(file);
    }

    public static TestNode Replace(TestNode directory, string name, byte[] data, int? count = null, int? version = null) =>
        new(directory.Name, directory.Data, directory.UserData0, directory.UserData1,
            [.. directory.Children.Select(n => n.Name == name
                ? TestNode.Leaf(name, data, count ?? n.UserData0, version ?? n.UserData1) : n)]);
}
