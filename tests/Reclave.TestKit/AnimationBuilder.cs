using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Reclave.Formats.Tests;

/// <summary>A key of a synthetic sequence: rotations as quaternions (format 0) or packed words.</summary>
internal sealed record TestKey(float Duration, Quaternion[] Rotations, Vector3[] Moves, string Label = "", int Type = 0, int C = 0, int Sound = 0);

/// <summary>Writes .xsa sets (analysis/formats/xsa.md) with stored, unpacked sequence blocks.</summary>
internal static class AnimationBuilder
{
    public static byte[] Set(params byte[][] sequences)
    {
        var data = new List<byte>();
        foreach (var sequence in sequences)
        {
            // A CDiskUtil block kept as it is: uint32 size, byte 0, the bytes.
            byte[] block = [.. Int32(sequence.Length), 0, .. sequence];
            data.AddRange(Int32(block.Length));
            data.AddRange(block);
        }

        return DataFileBuilder.Build(true, TestNode.Leaf("COMPRESSEDANIMATIONSET", [.. data], userData0: sequences.Length));
    }

    /// <summary>
    /// A sequence of version 0x101 with keys of version 0x101: rotations as quaternions (format 1)
    /// and moves with the fourth float of the old key versions.
    /// </summary>
    public static byte[] Sequence(int flags, int loopStart, int loopEnd, params TestKey[] keys)
    {
        var bytes = new List<byte>();
        bytes.AddRange(Int16(0x101));
        bytes.AddRange(Int16(flags));
        bytes.AddRange(Int16(loopStart));
        bytes.AddRange(Int16(loopEnd));
        bytes.AddRange(Int32(keys.Length));
        foreach (var key in keys)
        {
            bytes.AddRange(KeyHeader(0x101, key));
            bytes.AddRange(Int32(key.Rotations.Length));
            foreach (var q in key.Rotations)
            {
                bytes.AddRange(Single(q.X, q.Y, q.Z, q.W));
            }

            bytes.AddRange(Moves(key.Moves));
        }

        return [.. bytes];
    }

    /// <summary>One key of the given version with packed rotation words (formats 2 and 3) or triples (4).</summary>
    public static byte[] SequenceWithPackedKey(int keyVersion, byte[] packedRotations, int rotationCount, float duration)
    {
        var bytes = new List<byte>();
        bytes.AddRange(Int16(0x100));
        bytes.AddRange(Int16(0));
        bytes.AddRange(Int16(0));
        bytes.AddRange(Int16(0));
        bytes.AddRange(Int32(1));
        bytes.AddRange(Int32(keyVersion));
        bytes.AddRange(Int32(0x100));
        bytes.AddRange(Single(duration));
        bytes.AddRange(Int32(0));
        bytes.AddRange(new byte[12]);
        bytes.AddRange(Int32(rotationCount));
        bytes.AddRange(packedRotations);
        bytes.AddRange(Int32(0));
        return [.. bytes];
    }

    public static byte[] Int32(params int[] values) => [.. values.SelectMany(BitConverter.GetBytes)];

    public static byte[] Int16(params int[] values) => [.. values.SelectMany(value => BitConverter.GetBytes((ushort)value))];

    public static byte[] Single(params float[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), values[i]);
        }

        return bytes;
    }

    // uint32 key version, the event: uint32 0x100, float duration, the label padded to 4 bytes,
    // uint16 a, b, c, d, e and one more.
    private static byte[] KeyHeader(int version, TestKey key)
    {
        var label = Encoding.Latin1.GetBytes(key.Label);
        var padded = (label.Length + 3) & ~3;
        return
        [
            .. Int32(version), .. Int32(0x100), .. Single(key.Duration), .. Int32(label.Length), .. label, .. new byte[padded - label.Length],
            .. Int16(0, key.Type, key.C, 0, key.Sound, 0x100),
        ];
    }

    private static byte[] Moves(Vector3[] moves)
    {
        var bytes = new List<byte>(Int32(moves.Length));
        foreach (var move in moves)
        {
            bytes.AddRange(Single(move.X, move.Y, move.Z, 0));
        }

        return [.. bytes];
    }
}
