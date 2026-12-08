using System.Buffers.Binary;
using System.Numerics;
using Reclave.Formats.DataFiles;

namespace Reclave.Formats.Worlds;

/// <summary>LIGHTOCTTREE: цвет, направление и интенсивность света (MXR100D3930).</summary>
public sealed class BspLightOctree
{
    private readonly byte[] _nodes;
    private readonly byte[] _points;
    private readonly int _size;
    private readonly Vector3 _origin;

    private BspLightOctree(int size, Vector3 origin, byte[] nodes, byte[] points)
    { _size = size; _origin = origin; _nodes = nodes; _points = points; }

    public static BspLightOctree? Read(DataFile file, DataFileEntry model)
    {
        if (model.Find("LIGHTOCTTREE") is not { } tree) { return null; }
        var info = tree.Find("TREEINFO") ?? throw new InvalidDataException("LIGHTOCTTREE без TREEINFO.");
        var data = file.ReadData(info);
        var originOffset = info.UserData0 switch { 0x100 => 4, 0x101 => 8, _ => -1 };
        if (originOffset < 0 || data.Length != originOffset + 12) { throw new InvalidDataException("Неподдерживаемый TREEINFO."); }
        var size = BinaryPrimitives.ReadInt32LittleEndian(data);
        var origin = new Vector3(BitConverter.ToSingle(data, originOffset), BitConverter.ToSingle(data, originOffset + 4), BitConverter.ToSingle(data, originOffset + 8));
        var nodesEntry = tree.Find("NODES") ?? throw new InvalidDataException("LIGHTOCTTREE без NODES.");
        var pointsEntry = tree.Find("POINTS") ?? throw new InvalidDataException("LIGHTOCTTREE без POINTS.");
        var nodes = file.ReadData(nodesEntry);
        var points = file.ReadData(pointsEntry);
        if (size < 64 || (size & (size - 1)) != 0 || !float.IsFinite(origin.LengthSquared())
            || nodesEntry.UserData1 != 0x100 || pointsEntry.UserData1 != 0x100
            || nodes.Length == 0 || (long)nodesEntry.UserData0 * 3 != nodes.Length
            || points.Length == 0 || (long)pointsEntry.UserData0 * 8 != points.Length)
        { throw new InvalidDataException("Некорректный LIGHTOCTTREE."); }
        var result = new BspLightOctree(size, origin, nodes, points);
        result.Validate(0, size, 0, new HashSet<int>());
        return result;
    }

    private const int MaxDepth = 30;

    private void Validate(int node, int size, int depth, HashSet<int> seen)
    {
        // Размер куба делится пополам на каждом уровне, а int32 вмещает не больше 30 делений:
        // глубже бывает только на закольцованных или общих диапазонах, которых формат не допускает.
        if (depth > MaxDepth || node < 0 || node >= _nodes.Length / 3) { throw new InvalidDataException("Ссылка NODES вне LIGHTOCTTREE."); }
        if (!seen.Add(node)) { throw new InvalidDataException("NODES повторно использует узел."); }
        var mask = _nodes[node * 3];
        var first = BinaryPrimitives.ReadUInt16LittleEndian(_nodes.AsSpan(node * 3 + 1));
        if (size <= 1 || first + 8 > _nodes.Length / 3) { throw new InvalidDataException("Ветвь NODES вне LIGHTOCTTREE."); }
        for (var child = 0; child < 8; child++)
        {
            if ((mask & (1 << child)) != 0) { Validate(first + child, size / 2, depth + 1, seen); }
            else if (BinaryPrimitives.ReadUInt16LittleEndian(_nodes.AsSpan((first + child) * 3 + 1)) >= _points.Length / 8)
            { throw new InvalidDataException("Ссылка POINTS вне LIGHTOCTTREE."); }
        }
    }

    /// <summary>Исходная сетка64, смещение32, строгий выбор child&gt;half и знаковая целочисленная интерполяция XYZ.</summary>
    public Vector3 Direction(Vector3 position) => Sample(position).Direction;

    /// <summary>Восемь точек сетки64; BGR/256, знаковые XYZ/127 и интенсивность/256.
    /// Вне дерева сохраняется исходный обход с выбором крайней ветви, без clamp координат.</summary>
    public BspLightSample Sample(Vector3 position)
    {
        if (!float.IsFinite(position.LengthSquared())) { return default; }
        var local = position - _origin;
        // ASM100D3930: fistp с штатным round-to-nearest, а не C-декомпиляторский cast к int.
        var x = (int)MathF.Round(local.X) + 32; var y = (int)MathF.Round(local.Y) + 32; var z = (int)MathF.Round(local.Z) + 32;
        Span<int> samples = stackalloc int[8];
        for (var i = 0; i < 8; i++)
        { samples[i] = Point((x & ~63) + ((i & 1) != 0 ? 64 : 0), (y & ~63) + ((i & 2) != 0 ? 64 : 0), (z & ~63) + ((i & 4) != 0 ? 64 : 0)); }
        var fx = (x & 63) * 4; var fy = (y & 63) * 4; var fz = (z & 63) * 4;
        return new BspLightSample(
            new Vector3(Interpolate(samples, 2, fx, fy, fz), Interpolate(samples, 1, fx, fy, fz), Interpolate(samples, 0, fx, fy, fz)) / 256f,
            new Vector3(Interpolate(samples, 4, fx, fy, fz), Interpolate(samples, 5, fx, fy, fz), Interpolate(samples, 6, fx, fy, fz)) * 0.0078740157f,
            Interpolate(samples, 7, fx, fy, fz) / 256f);
    }

    private float Interpolate(ReadOnlySpan<int> samples, int channel, int x, int y, int z)
    {
        int Value(int i) => channel is >= 4 and <= 6 ? unchecked((sbyte)_points[i * 8 + channel]) : _points[i * 8 + channel];
        static int Lerp(int a, int b, int f) => a + ((f * (b - a)) >> 8);
        var low = Lerp(Lerp(Value(samples[0]), Value(samples[1]), x), Lerp(Value(samples[2]), Value(samples[3]), x), y);
        var high = Lerp(Lerp(Value(samples[4]), Value(samples[5]), x), Lerp(Value(samples[6]), Value(samples[7]), x), y);
        return Lerp(low, high, z);
    }

    private int Point(int x, int y, int z)
    {
        var node = 0;
        for (var half = _size / 2; half > 0; half /= 2)
        {
            var child = 0;
            if (x > half) { child |= 1; x -= half; }
            if (y > half) { child |= 2; y -= half; }
            if (z > half) { child |= 4; z -= half; }
            var first = BinaryPrimitives.ReadUInt16LittleEndian(_nodes.AsSpan(node * 3 + 1));
            var branch = (_nodes[node * 3] & (1 << child)) != 0;
            node = first + child;
            if (!branch) { return BinaryPrimitives.ReadUInt16LittleEndian(_nodes.AsSpan(node * 3 + 1)); }
        }
        throw new InvalidDataException("LIGHTOCTTREE без конечной точки.");
    }
}

/// <summary>Запечённый свет в точке мира; направление не нормализуется после интерполяции.</summary>
public readonly record struct BspLightSample(Vector3 Color, Vector3 Direction, float Intensity);
