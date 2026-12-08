using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Reclave.Protocol;

/// <summary>
/// Writes protocol data into a growing buffer: numbers little-endian, variable-length integers
/// in 7-bit groups, strings as a length and UTF-8 (docs/architecture.md §Протокол). Pass it by
/// <c>ref</c>, so growth reaches the caller.
/// </summary>
[WireFormat]
public ref struct NetWriter
{
    private byte[] _buffer;
    private int _length;

    public NetWriter(int capacity)
    {
        _buffer = new byte[Math.Max(capacity, 16)];
    }

    /// <summary>Writes into <paramref name="buffer"/> from its start, growing a copy if needed (lets a caller reuse one array).</summary>
    public NetWriter(byte[] buffer)
    {
        _buffer = buffer.Length > 0 ? buffer : new byte[16];
    }

    public readonly int Length => _length;

    public readonly ReadOnlySpan<byte> Written => _buffer.AsSpan(0, _length);

    /// <summary>The array the data lives in; after growth it is not the one given to the constructor.</summary>
    public readonly byte[] Buffer => _buffer;

    /// <summary>Drops everything written after <paramref name="length"/> bytes.</summary>
    public void Truncate(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, _length);
        _length = length;
    }

    public void Clear() => _length = 0;

    public void WriteByte(byte value) => Take(1)[0] = value;

    public void WriteSByte(sbyte value) => Take(1)[0] = (byte)value;

    public void WriteBoolean(bool value) => Take(1)[0] = value ? (byte)1 : (byte)0;

    public void WriteInt16(short value) => BinaryPrimitives.WriteInt16LittleEndian(Take(2), value);

    public void WriteUInt16(ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(Take(2), value);

    public void WriteInt32(int value) => BinaryPrimitives.WriteInt32LittleEndian(Take(4), value);

    public void WriteUInt32(uint value) => BinaryPrimitives.WriteUInt32LittleEndian(Take(4), value);

    public void WriteInt64(long value) => BinaryPrimitives.WriteInt64LittleEndian(Take(8), value);

    public void WriteUInt64(ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(Take(8), value);

    public void WriteSingle(float value) => BinaryPrimitives.WriteSingleLittleEndian(Take(4), value);

    public void WriteDouble(double value) => BinaryPrimitives.WriteDoubleLittleEndian(Take(8), value);

    public void WriteVector2(Vector2 value)
    {
        WriteSingle(value.X);
        WriteSingle(value.Y);
    }

    public void WriteVector3(Vector3 value)
    {
        WriteSingle(value.X);
        WriteSingle(value.Y);
        WriteSingle(value.Z);
    }

    public void WriteVector4(Vector4 value)
    {
        WriteSingle(value.X);
        WriteSingle(value.Y);
        WriteSingle(value.Z);
        WriteSingle(value.W);
    }

    public void WriteQuaternion(Quaternion value)
    {
        WriteSingle(value.X);
        WriteSingle(value.Y);
        WriteSingle(value.Z);
        WriteSingle(value.W);
    }

    /// <summary>An unsigned integer in 7-bit groups, low first; the high bit says another group follows.</summary>
    public void WriteVarUInt64(ulong value)
    {
        while (value >= 0x80)
        {
            WriteByte((byte)(value | 0x80));
            value >>= 7;
        }

        WriteByte((byte)value);
    }

    public void WriteVarUInt32(uint value) => WriteVarUInt64(value);

    /// <summary>A signed integer zigzag-encoded, so small negative numbers stay short.</summary>
    public void WriteVarInt32(int value) => WriteVarUInt64((uint)((value << 1) ^ (value >> 31)));

    /// <summary>Byte length, then the UTF-8 bytes.</summary>
    public void WriteString(string value)
    {
        var count = Encoding.UTF8.GetByteCount(value);
        WriteVarUInt32((uint)count);
        Encoding.UTF8.GetBytes(value, Take(count));
    }

    public void WriteBytes(ReadOnlySpan<byte> value) => value.CopyTo(Take(value.Length));

    /// <summary>Skips <paramref name="count"/> bytes to fill in later; returns where they start.</summary>
    public int Reserve(int count)
    {
        var at = _length;
        Take(count).Clear();
        return at;
    }

    public readonly void PatchUInt16(int at, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(_buffer.AsSpan(at, 2), value);

    public readonly void PatchUInt32(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(_buffer.AsSpan(at, 4), value);

    private Span<byte> Take(int count)
    {
        if (_length + count > _buffer.Length)
        {
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _length + count));
        }

        var span = _buffer.AsSpan(_length, count);
        _length += count;
        return span;
    }
}
