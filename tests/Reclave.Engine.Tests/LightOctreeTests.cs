using System.Buffers.Binary;
using System.Numerics;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Tests;
using Reclave.Formats.Worlds;
using Xunit;
using Reclave.Rendering;

namespace Reclave.Engine.Tests;

public sealed class LightOctreeTests
{
    [Theory]
    [InlineData(1, 1.5f)]
    [InlineData(0, 0.5f)]
    [InlineData(-1, 0)]
    public void DiffuseKeepsDirectionLengthAndAmbientInsideTheClamp(float nz, float factor)
    {
        var light = new BspLightSample(new Vector3(0.25f), new Vector3(0, 0, 0.5f), 0.25f);
        var expected = new Vector3(0.25f * factor * 256f / 255);
        Assert.InRange(Vector3.Distance(expected, LightProbe.Diffuse(light, new Vector3(0, 0, nz))), 0, 0.0000001f);
    }

    [Fact]
    public void MissingTreePreservesNeutralModelAndPointFallback()
    {
        var probe = new LightProbe(null);
        var point = new Microsoft.Xna.Framework.Vector3(10, 20, 30);
        Assert.Equal(new Microsoft.Xna.Framework.Vector3(0.5f), probe.Sample(point));
        Assert.Equal(new Vector3(0.5f), LightProbe.Diffuse(probe.SampleLight(point), Vector3.UnitZ));
    }

    [Theory]
    [InlineData(-96, 0)]
    [InlineData(-32, 0)]
    [InlineData(0, 127)]
    [InlineData(0.5f, 127)]
    [InlineData(0.6f, 131)]
    [InlineData(16, 191)]
    [InlineData(32, 255)]
    [InlineData(5000, 255)]
    public void ColorUsesUnsignedBgrAndOriginalFixedPointRounding(float x, int expected)
    {
        using var stream = new MemoryStream(Tree());
        using var file = DataFile.Read(stream);
        var tree = BspLightOctree.Read(file, file.Find("BSPMODEL")!)!;
        var sample = tree.Sample(new Vector3(x, -32, -32));
        Assert.Equal(new Vector3(expected, 129, 251) / 256f, sample.Color);
        Assert.Equal(expected / 256f, sample.Intensity);
        Assert.Equal(tree.Direction(new Vector3(x, -32, -32)), sample.Direction);
    }

    [Fact]
    public void AllAxesAreInterpolatedInXThenYThenZOrder()
    {
        using var stream = new MemoryStream(Tree());
        using var file = DataFile.Read(stream);
        var tree = BspLightOctree.Read(file, file.Find("BSPMODEL")!)!;
        Assert.Equal(new Vector3(127, 164, 176) / 256f, tree.Sample(Vector3.Zero).Color);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void NonFinitePositionDoesNotTraverseTheTree(float x)
    {
        using var stream = new MemoryStream(Tree());
        using var file = DataFile.Read(stream);
        Assert.Equal(default, BspLightOctree.Read(file, file.Find("BSPMODEL")!)!.Sample(new Vector3(x)));
    }

    private static byte[] Tree()
    {
        var info = new byte[20]; BinaryPrimitives.WriteInt32LittleEndian(info, 64);
        var nodes = new byte[27]; BinaryPrimitives.WriteUInt16LittleEndian(nodes.AsSpan(1), 1);
        var points = new byte[64];
        for (var i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(nodes.AsSpan((i + 1) * 3 + 1), (ushort)i);
            points[i * 8] = (byte)((i & 4) == 0 ? 251 : 101);
            points[i * 8 + 1] = (byte)((i & 2) == 0 ? 129 : 200);
            points[i * 8 + 2] = (byte)((i & 1) == 0 ? 0 : 255);
            points[i * 8 + 3] = 255; // Альфа packed color не становится интенсивностью.
            points[i * 8 + 4] = 129;
            points[i * 8 + 6] = 127;
            points[i * 8 + 7] = (byte)((i & 1) == 0 ? 0 : 255);
        }
        return DataFileBuilder.Build(true, TestNode.Dir("BSPMODEL", 0, TestNode.Dir("LIGHTOCTTREE", 0,
            TestNode.Leaf("TREEINFO", info, 0x101), TestNode.Leaf("NODES", nodes, 9, 0x100), TestNode.Leaf("POINTS", points, 8, 0x100))));
    }
}
