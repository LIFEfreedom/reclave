using System.Buffers.Binary;
using System.Text;

namespace Reclave.Formats.Registry;

/// <summary>
/// Binary registry trees as stored in OBJECTATTRIBS of .xw worlds (one tree per object). Node:
/// uint16 flags (0x80 or 0), uint16 type (always 1), key and value as int32 length + Latin-1
/// characters padded to 4 bytes, uint16 child count, then the children.
/// </summary>
public static class RegistryBinary
{
    private const int MaxDepth = 64;

    /// <exception cref="InvalidDataException">The data is malformed or holds more than <paramref name="count"/> trees.</exception>
    public static RegistryNode[] ReadTrees(ReadOnlySpan<byte> data, int count)
    {
        // A node is flags, type, an empty key and value with their lengths, and a child count.
        Counts.CheckCount(count, 14, data.Length, "Registry trees");

        var trees = new RegistryNode[count];
        var position = 0;
        for (var i = 0; i < count; i++)
        {
            trees[i] = ReadNode(data, ref position, 0);
        }

        if (position != data.Length)
        {
            throw new InvalidDataException($"{data.Length - position} bytes left after {count} registry trees.");
        }

        return trees;
    }

    private static RegistryNode ReadNode(ReadOnlySpan<byte> data, ref int position, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new InvalidDataException("Registry tree is nested too deep.");
        }

        Require(data, position, 4);
        var type = BinaryPrimitives.ReadUInt16LittleEndian(data[(position + 2)..]);
        if (type != 1)
        {
            throw new InvalidDataException($"Unknown registry node type {type} at 0x{position:X}.");
        }

        position += 4;
        var key = ReadString(data, ref position);
        var value = ReadString(data, ref position);
        Require(data, position, 2);
        var children = BinaryPrimitives.ReadUInt16LittleEndian(data[position..]);
        position += 2;
        var node = new RegistryNode(key, value);
        for (var i = 0; i < children; i++)
        {
            node.Add(ReadNode(data, ref position, depth + 1));
        }

        return node;
    }

    private static string ReadString(ReadOnlySpan<byte> data, ref int position)
    {
        Require(data, position, 4);
        var length = BinaryPrimitives.ReadInt32LittleEndian(data[position..]);
        if (length < 0 || length > data.Length)
        {
            throw new InvalidDataException($"Bad string length {length} at 0x{position:X}.");
        }

        var padded = (length + 3) & ~3;
        Require(data, position + 4, padded);
        var text = Encoding.Latin1.GetString(data.Slice(position + 4, length));
        position += 4 + padded;
        return text;
    }

    private static void Require(ReadOnlySpan<byte> data, int position, int length)
    {
        if ((long)position + length > data.Length)
        {
            throw new InvalidDataException($"Registry data ends inside a node at 0x{position:X}.");
        }
    }
}
