using System.Buffers.Binary;
using System.Numerics;
using Reclave.Formats.DataFiles;

namespace Reclave.Formats.Navigation;

/// <summary>Координаты ячейки; x меняется первым в таблицах навигации.</summary>
public readonly record struct NavCell(int X, int Y, int Z)
{
    public long DistanceSquared(NavCell other) =>
        ((long)X - other.X) * (X - (long)other.X)
        + ((long)Y - other.Y) * (Y - (long)other.Y)
        + ((long)Z - other.Z) * (Z - (long)other.Z);
}

/// <summary>Неизменяемые таблицы BlockNav 0x200. Распакованные тайлы хранит серверный мир.</summary>
public sealed class NavigationGrid
{
    public const int TileSide = 16;
    public const int TileVolume = 4096;
    public const int CellSize = 8;

    private readonly ushort[] _codebook;
    private readonly ushort[] _tileTiles;
    private readonly ushort[] _planeIndices;
    private readonly (byte Count, ushort First)[] _tiles;
    private readonly byte[] _stream;
    private readonly int[] _offsets;

    private NavigationGrid(NavCell blocks, NavCell size, Vector3 origin, ushort[] codebook,
        ushort[] tileTiles, ushort[] indices, (byte Count, ushort First)[] tiles, byte[] stream, int[] offsets)
    {
        Blocks = blocks;
        Size = size;
        Origin = origin;
        _codebook = codebook;
        _tileTiles = tileTiles;
        _planeIndices = indices;
        _tiles = tiles;
        _stream = stream;
        _offsets = offsets;
    }

    public NavCell Blocks { get; }
    public NavCell Size { get; }
    public Vector3 Origin { get; }
    public int TileCount => _tiles.Length;
    public int PlaneCount => _offsets.Length;

    public static ushort Version(DataFile file, DataFileEntry directory)
    {
        var desc = Required(file, directory, "GRIDDESC");
        if (desc.Length < 2) { throw new InvalidDataException("Короткий GRIDDESC."); }
        return BinaryPrimitives.ReadUInt16LittleEndian(desc);
    }

    public static NavigationGrid Read(DataFile file, DataFileEntry directory)
    {
        var desc = Required(file, directory, "GRIDDESC");
        if (desc.Length != 62 || BinaryPrimitives.ReadUInt16LittleEndian(desc) != 0x200)
        {
            throw new InvalidDataException("Нужен GRIDDESC версии 0x200, 62 байта.");
        }

        var blocks = new NavCell(I32(desc, 2), I32(desc, 6), I32(desc, 10));
        var size = new NavCell(I32(desc, 14), I32(desc, 18), I32(desc, 22));
        if (blocks.X <= 0 || blocks.Y <= 0 || blocks.Z <= 0
            || size.X != (long)blocks.X * 64 || size.Y != (long)blocks.Y * 64 || size.Z != (long)blocks.Z * 64
            || size.X > short.MaxValue || size.Y > short.MaxValue || size.Z > short.MaxValue)
        {
            throw new InvalidDataException("Некорректный размер навигационной сетки.");
        }

        var origin = new Vector3(F32(desc, 26), F32(desc, 30), F32(desc, 34));
        if (!float.IsFinite(origin.X) || !float.IsFinite(origin.Y) || !float.IsFinite(origin.Z)
            || F32(desc, 38) != 8 || F32(desc, 42) != 128 || F32(desc, 46) != 512
            || F32(desc, 50) != 0.125f || F32(desc, 54) != 1f / 128 || F32(desc, 58) != 1f / 512)
        {
            throw new InvalidDataException("Некорректные единицы навигационной сетки.");
        }

        var codebook = Words(ArrayData(file, directory, "CODEBOOK", 2));
        if (codebook.Length != (long)blocks.X * blocks.Y * blocks.Z)
        {
            throw new InvalidDataException("CODEBOOK не соответствует размеру сетки.");
        }
        var tileTiles = Words(ArrayData(file, directory, "TILETILES", 128));
        var indices = Words(ArrayData(file, directory, "BITPLANEINDICES", 2));
        var tileData = ArrayData(file, directory, "TILES", 3);
        var tiles = new (byte Count, ushort First)[tileData.Length / 3];
        for (var i = 0; i < tiles.Length; i++)
        {
            tiles[i] = (tileData[i * 3], BinaryPrimitives.ReadUInt16LittleEndian(tileData.AsSpan(i * 3 + 1)));
            if (tiles[i].Count is < 1 or > 8 || tiles[i].First + tiles[i].Count > indices.Length)
            {
                throw new InvalidDataException("TILES ссылается за пределы BITPLANEINDICES.");
            }
        }

        var entry = directory.Find("COMPRESSEDBITPLANES")
            ?? throw new InvalidDataException("Нет COMPRESSEDBITPLANES.");
        var compressed = file.ReadData(entry);
        if (entry.UserData1 != 0x200 || compressed.Length < 8)
        {
            throw new InvalidDataException("Некорректный COMPRESSEDBITPLANES.");
        }
        var bytes = I32(compressed, 0);
        var count = I32(compressed, 4);
        if (bytes <= 0 || count <= 0 || count != entry.UserData0 || 8L + bytes + 4L * count != compressed.Length)
        {
            throw new InvalidDataException("Некорректные размеры COMPRESSEDBITPLANES.");
        }
        var offsets = new int[count];
        for (var i = 0; i < count; i++)
        {
            offsets[i] = I32(compressed, 8 + bytes + 4 * i);
            if (offsets[i] < 0 || offsets[i] >= bytes || (i > 0 && offsets[i] <= offsets[i - 1]))
            {
                throw new InvalidDataException("Некорректное смещение битовой плоскости.");
            }
        }
        if (codebook.Any(value => value >= tileTiles.Length / 64)
            || tileTiles.Any(value => value >= tiles.Length) || indices.Any(value => value >= count))
        {
            throw new InvalidDataException("Индекс навигации за пределами таблицы.");
        }
        // ReviewV12 F12-2: плоскости распаковываются по требованию, посреди такта; оборванная должна
        // отказать при загрузке.
        for (var i = 0; i < count; i++)
        {
            var bit = offsets[i] * 8;
            SkipOctree(compressed.AsSpan(8, bytes), ref bit, (i + 1 < count ? offsets[i + 1] : bytes) * 8, 16);
        }
        return new NavigationGrid(blocks, size, origin, codebook, tileTiles, indices, tiles,
            compressed.AsSpan(8, bytes).ToArray(), offsets);
    }

    // Проходит дерево плоскости, не распаковывая её.
    private static void SkipOctree(ReadOnlySpan<byte> stream, ref int bit, int end, int side)
    {
        var bits = side == 1 ? 1 : 2; // узел целиком — признак деления и значение, ячейка — только значение
        if (bit < end && side > 1 && ((stream[bit >> 3] >> (bit & 7)) & 1) != 0)
        {
            bit++;
            for (var child = 0; child < 8; child++) { SkipOctree(stream, ref bit, end, side / 2); }
            return;
        }
        bit += bits;
        if (bit > end) { throw new InvalidDataException("Оборвано октодерево битовой плоскости."); }
    }

    /// <summary>Номер шаблона тайла для координат тайла в мире.</summary>
    public int TileIndex(NavCell tile)
    {
        if (tile.X < 0 || tile.Y < 0 || tile.Z < 0
            || tile.X >= Size.X / 16 || tile.Y >= Size.Y / 16 || tile.Z >= Size.Z / 16)
        {
            throw new ArgumentOutOfRangeException(nameof(tile));
        }
        var block = _codebook[(tile.X >> 2) + Blocks.X * ((tile.Y >> 2) + Blocks.Y * (tile.Z >> 2))];
        return _tileTiles[block * 64 + (tile.X & 3) + 4 * (tile.Y & 3) + 16 * (tile.Z & 3)];
    }

    /// <summary>Новый массив значений ячеек шаблона; динамическая правка допустима только в этой копии.</summary>
    public byte[] DecodeTile(int index)
    {
        if ((uint)index >= _tiles.Length) { throw new ArgumentOutOfRangeException(nameof(index)); }
        var result = new byte[TileVolume];
        var tile = _tiles[index];
        for (var k = 0; k < tile.Count; k++)
        {
            var plane = DecodePlane(_planeIndices[tile.First + k]);
            for (var i = 0; i < TileVolume; i++)
            {
                result[i] |= (byte)(((plane[i >> 3] >> (i & 7)) & 1) << k);
            }
        }
        return result;
    }

    public byte[] DecodePlane(int index)
    {
        if ((uint)index >= _offsets.Length) { throw new ArgumentOutOfRangeException(nameof(index)); }
        var end = index + 1 < _offsets.Length ? _offsets[index + 1] : _stream.Length;
        var decoder = new Octree(_stream, _offsets[index], end);
        return decoder.Decode();
    }

    private sealed class Octree(byte[] stream, int start, int end)
    {
        private int _bit = start * 8;
        private readonly byte[] _plane = new byte[512];
        private int Bit()
        {
            if (_bit >= end * 8) { throw new InvalidDataException("Оборвано октодерево битовой плоскости."); }
            return (stream[_bit >> 3] >> (_bit++ & 7)) & 1;
        }
        public byte[] Decode() { Cube(0, 0, 0, 16); return _plane; }
        private void Cube(int x, int y, int z, int side)
        {
            var split = Bit();
            if (side > 1 && split != 0)
            {
                var half = side / 2;
                for (var dz = 0; dz <= half; dz += half)
                for (var dy = 0; dy <= half; dy += half)
                for (var dx = 0; dx <= half; dx += half)
                { Cube(x + dx, y + dy, z + dz, half); }
                return;
            }
            var value = side == 1 ? split : Bit();
            if (value == 0) { return; }
            for (var iz = z; iz < z + side; iz++)
            for (var iy = y; iy < y + side; iy++)
            for (var ix = x; ix < x + side; ix++)
            {
                var i = ix + 16 * (iy + 16 * iz);
                _plane[i >> 3] |= (byte)(1 << (i & 7));
            }
        }
    }

    internal static byte[] Required(DataFile file, DataFileEntry directory, string name) =>
        file.ReadData(directory.Find(name) ?? throw new InvalidDataException($"Нет {name}."));
    internal static byte[] ArrayData(DataFile file, DataFileEntry directory, string name, int stride, int version = 0x200)
    {
        var entry = directory.Find(name) ?? throw new InvalidDataException($"Нет {name}.");
        if (entry.UserData0 < 0 || entry.UserData1 != version || (long)entry.UserData0 * stride != entry.DataSize)
        { throw new InvalidDataException($"Некорректная таблица {name}."); }
        return file.ReadData(entry);
    }
    private static ushort[] Words(byte[] bytes)
    {
        var words = new ushort[bytes.Length / 2];
        for (var i = 0; i < words.Length; i++) { words[i] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i * 2)); }
        return words;
    }
    internal static int I32(byte[] data, int offset) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset));
    private static float F32(byte[] data, int offset) => BitConverter.Int32BitsToSingle(I32(data, offset));
}
