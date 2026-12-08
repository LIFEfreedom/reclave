using System.Buffers.Binary;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Worlds;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class LightOctreeTests
{
    [Fact]
    public void Read_RejectsASharedChildRange()
    {
        // Nodes 1 and 2 both branch into the range at 9: without a visited set the subtree
        // at 9 is validated once per parent, growing as 8^depth on deeper sharing.
        var nodes = new List<byte>(Node(0x03, 1));
        nodes.AddRange(Node(0x01, 9));
        nodes.AddRange(Node(0x01, 9));
        for (var i = 3; i < 17; i++)
        {
            nodes.AddRange(Node(0x00, 0));
        }

        using var file = DataFile.Read(new MemoryStream(OctreeImage([.. nodes], 17)));

        var model = file.Find("BSPMODELS")!.FindAll("BSPMODEL").First();
        Assert.Throws<InvalidDataException>(() => BspLightOctree.Read(file, model));
    }

    [Fact]
    public void Read_DecodesARootWithPointLeaves()
    {
        var nodes = new List<byte>();
        for (var i = 0; i < 8; i++)
        {
            nodes.AddRange(Node(0x00, 0));
        }

        using var file = DataFile.Read(new MemoryStream(OctreeImage([.. nodes], 8)));

        var model = file.Find("BSPMODELS")!.FindAll("BSPMODEL").First();
        Assert.NotNull(BspLightOctree.Read(file, model));
    }

    private static byte[] OctreeImage(byte[] nodes, int count) =>
        DataFileBuilder.Build(
            true,
            TestNode.Dir(
                "BSPMODELS",
                1,
                TestNode.Dir(
                    "BSPMODEL",
                    0,
                    TestNode.Dir(
                        "LIGHTOCTTREE",
                        0,
                        TestNode.Leaf("TREEINFO", [.. Ints(64), .. Floats(0, 0, 0)], userData0: 0x100),
                        TestNode.Leaf("NODES", nodes, userData0: count, userData1: 0x100),
                        TestNode.Leaf("POINTS", new byte[256], userData0: 32, userData1: 0x100)))));

    private static byte[] Node(int mask, int first) => [(byte)mask, (byte)first, (byte)(first >> 8)];

    private static byte[] Ints(params int[] values) => [.. values.SelectMany(BitConverter.GetBytes)];

    private static byte[] Floats(params float[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), values[i]);
        }

        return bytes;
    }
}
