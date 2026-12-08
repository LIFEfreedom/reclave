using System.Buffers.Binary;
using System.Text;
using Reclave.Formats.DataFiles;

namespace Reclave.Formats.Tests;

internal sealed class TestNode(string name, byte[] data, int userData0, int userData1, TestNode[] children)
{
    public string Name { get; } = name;

    public byte[] Data { get; } = data;

    public int UserData0 { get; } = userData0;

    public int UserData1 { get; } = userData1;

    public TestNode[] Children { get; } = children;

    public static TestNode Leaf(string name, byte[] data, int userData0 = 0, int userData1 = 0) =>
        new(name, data, userData0, userData1, []);

    // Real files always open a sub-directory with an empty DIRECTORYHEADER node.
    public static TestNode Dir(string name, int userData0, params TestNode[] children) =>
        new(name, [], userData0, 0, [Leaf("DIRECTORYHEADER", []), .. children]);
}

/// <summary>Writes synthetic MOS DATAFILE2.0 images in either layout seen in the game files.</summary>
internal static class DataFileBuilder
{
    public static byte[] Build(bool directoryFirst, params TestNode[] root)
    {
        var order = new List<TestNode>();
        Flatten(root, order);
        var nodesSize = order.Count * DataFile.NodeSize;
        var dataSize = order.Sum(node => node.Data.Length);
        var nodeBase = directoryFirst ? DataFile.NodeSize : DataFile.NodeSize + dataSize;
        var dataBase = directoryFirst ? DataFile.NodeSize + nodesSize : DataFile.NodeSize;

        var nodeOffsets = new Dictionary<TestNode, int>(ReferenceEqualityComparer.Instance);
        var dataOffsets = new Dictionary<TestNode, int>(ReferenceEqualityComparer.Instance);
        var nextData = dataBase;
        for (var i = 0; i < order.Count; i++)
        {
            nodeOffsets[order[i]] = nodeBase + (i * DataFile.NodeSize);
            dataOffsets[order[i]] = nextData;
            nextData += order[i].Data.Length;
        }

        var image = new byte[DataFile.NodeSize + nodesSize + dataSize];
        DataFile.Signature.CopyTo(image);
        WriteInt32(image, 0x18, root.Length > 0 ? nodeOffsets[root[0]] : 0);
        WriteInt32(image, 0x20, directoryFirst ? dataBase : 0);
        WriteList(image, root, nodeOffsets, dataOffsets);
        return image;
    }

    public static void WriteInt32(byte[] image, int offset, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(offset), value);

    private static void Flatten(TestNode[] list, List<TestNode> order)
    {
        foreach (var node in list)
        {
            order.Add(node);
            Flatten(node.Children, order);
        }
    }

    private static void WriteList(byte[] image, TestNode[] list, Dictionary<TestNode, int> nodeOffsets, Dictionary<TestNode, int> dataOffsets)
    {
        for (var i = 0; i < list.Length; i++)
        {
            var node = list[i];
            var at = nodeOffsets[node];
            Encoding.ASCII.GetBytes(node.Name).CopyTo(image, at);
            WriteInt32(image, at + 0x18, i + 1 < list.Length ? nodeOffsets[list[i + 1]] : 0);
            WriteInt32(image, at + 0x1C, node.Children.Length > 0 ? nodeOffsets[node.Children[0]] : 0);
            WriteInt32(image, at + 0x20, dataOffsets[node]);
            WriteInt32(image, at + 0x24, node.Data.Length);
            WriteInt32(image, at + 0x28, node.UserData0);
            WriteInt32(image, at + 0x2C, node.UserData1);
            node.Data.CopyTo(image, dataOffsets[node]);
            WriteList(image, node.Children, nodeOffsets, dataOffsets);
        }
    }
}
