using System.Buffers.Binary;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Models;
using Reclave.Formats.Surfaces;
using Xunit;


namespace Reclave.Formats.Tests;

/// <summary>
/// #102: a cluster's vertex and texture frames are checked against their data before any
/// allocation or read - a bad count or a short frame is InvalidDataException, never
/// ArgumentOutOfRange, Overflow or a multi-gigabyte array.
/// </summary>
public sealed class XmdBoundsTests
{
    [Fact]
    public void Read_DecodesTheBaseModel()
    {
        // The model every negative test below spoils in one place.
        var cluster = Assert.Single(Read(VertexFrame(0x202, 3), TextureFrame(0x200, 3), 0x200).Levels[0].Clusters);

        Assert.Equal(3, cluster.Positions.Length);
        Assert.Equal(3, cluster.TextureCoordinates.Length);
        Assert.Equal(3, Assert.Single(Read(VertexFrame(0x200, 3), TextureFrame(0, 3), 0).Levels[0].Clusters).Positions.Length);
    }

    [Fact]
    public void Read_GivesAMeshWithoutVerticesThePointAtItsOrigin()
    {
        // ReviewV9 swe-5: float.MaxValue to float.MinValue was a box every test of overlap missed.
        using var file = DataFile.Read(new MemoryStream(Image(VertexFrame(0x200, 0), TextureFrame(0x200, 0), 0x200, [], Misc(), triangleCount: 0)));
        var mesh = XmdModel.Read(file).Levels[0];

        Assert.Equal(System.Numerics.Vector3.Zero, mesh.BoundsMin);
        Assert.Equal(System.Numerics.Vector3.Zero, mesh.BoundsMax);
    }

    [Theory]
    [InlineData(0x202, int.MaxValue)]
    [InlineData(0x202, -1)]
    [InlineData(0x202, 4)]
    [InlineData(0x201, int.MaxValue)]
    [InlineData(0x200, int.MinValue)]
    [InlineData(0x200, 4)]
    public void Read_RejectsAVertexCountPastTheFrame(int version, int count)
    {
        var frame = VertexFrame(version, 3);
        WriteInt32(frame, version >= 0x201 ? 52 : 48, count);

        Assert.Throws<InvalidDataException>(() => Read(frame, TextureFrame(0x200, 3), 0x200));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(40)]
    [InlineData(55)]
    public void Read_RejectsAShortVertexFrameHeader(int length)
    {
        Assert.Throws<InvalidDataException>(() => Read(VertexFrame(0x202, 3)[..length], TextureFrame(0x200, 3), 0x200));
    }

    [Theory]
    [InlineData(0x200, int.MaxValue)]
    [InlineData(0x200, -1)]
    [InlineData(0x200, 4)]
    [InlineData(0, int.MaxValue)]
    [InlineData(0, int.MinValue)]
    [InlineData(0, 4)]
    public void Read_RejectsATextureCountPastTheFrame(int version, int count)
    {
        var frame = TextureFrame(version, 3);
        WriteInt32(frame, 0, count);

        Assert.Throws<InvalidDataException>(() => Read(VertexFrame(0x202, 3), frame, version));
    }

    [Theory]
    [InlineData(0x200, 0)]
    [InlineData(0x200, 19)]
    [InlineData(0, 3)]
    public void Read_RejectsAShortTextureFrameHeader(int version, int length)
    {
        Assert.Throws<InvalidDataException>(() => Read(VertexFrame(0x202, 3), TextureFrame(version, 3)[..length], version));
    }

    [Fact]
    public void Read_RejectsAnUnknownTextureVersionBeforeItsCount()
    {
        var frame = TextureFrame(0x200, 3);
        WriteInt32(frame, 0, int.MaxValue);

        var error = Assert.Throws<InvalidDataException>(() => Read(VertexFrame(0x202, 3), frame, 0x100));
        Assert.Contains("texture frame version", error.Message, StringComparison.Ordinal);
    }

    // Every cut of a cluster entry short of what the reader needs is bad data (MISCELLANEOUS: its
    // first four bytes, the reader ignores the rest).
    [Theory]
    [InlineData("VERTEXFRAMES")]
    [InlineData("TVERTEXFRAMES")]
    [InlineData("TRIANGLES")]
    [InlineData("MISCELLANEOUS")]
    public void Read_TruncatedClusterEntryIsInvalidData(string entry)
    {
        var vertices = VertexFrame(0x202, 3);
        var uv = TextureFrame(0x200, 3);
        var triangles = Shorts(0, 1, 2);
        var misc = Misc();
        var full = entry switch { "VERTEXFRAMES" => vertices, "TVERTEXFRAMES" => uv, "TRIANGLES" => triangles, _ => misc[..4] };
        for (var length = 0; length < full.Length; length++)
        {
            var cut = full[..length];
            var image = Image(
                entry == "VERTEXFRAMES" ? cut : vertices,
                entry == "TVERTEXFRAMES" ? cut : uv,
                0x200,
                entry == "TRIANGLES" ? cut : triangles,
                entry == "MISCELLANEOUS" ? cut : misc);
            using var file = DataFile.Read(new MemoryStream(image));
            Assert.Throws<InvalidDataException>(() => XmdModel.Read(file));
        }
    }

    private static XmdModel Read(byte[] vertices, byte[] uv, int uvVersion)
    {
        using var file = DataFile.Read(new MemoryStream(Image(vertices, uv, uvVersion, Shorts(0, 1, 2), Misc())));
        return XmdModel.Read(file);
    }

    private static byte[] Image(byte[] vertices, byte[] uv, int uvVersion, byte[] triangles, byte[] misc, int triangleCount = 1)
    {
        var cluster = TestNode.Dir(
            "CLUSTER",
            0,
            TestNode.Leaf("MISCELLANEOUS", misc),
            TestNode.Leaf("VERTEXFRAMES", vertices, userData0: 1),
            TestNode.Leaf("TVERTEXFRAMES", uv, userData0: 1, userData1: uvVersion),
            TestNode.Leaf("TRIANGLES", triangles, userData0: triangleCount));
        return DataFileBuilder.Build(
            true,
            TestNode.Dir(
                "EXTENDEDMODEL",
                0,
                TestNode.Leaf("VERSION", [], userData0: 0x301),
                TestNode.Leaf("SURFACES", SurfaceBuilder.Surface("BARK", SurfaceFlags.None, [[new TestLayer("TREE01")]]), userData0: 1),
                TestNode.Dir("CLUSTERS", 0, cluster)));
    }

    private static byte[] Misc() => [.. Shorts(0, 0), .. Ints(0, 0), .. Floats(0, 0, 0, 10, 10, 10)];

    // CTM_VertexFrame: version, radius, min, max, uint32, centre, [uint32 for 0x201+], n, then the vertices.
    private static byte[] VertexFrame(int version, int count)
    {
        byte[] header = [.. Ints(version), .. Floats(10, 0, 0, 0, 10, 10, 10), .. Ints(0), .. Floats(5, 5, 5), .. (version >= 0x201 ? Ints(0) : []), .. Ints(count)];
        return version == 0x202
            ? [.. header, .. new byte[count * 6], .. new byte[count * 3]]
            : [.. header, .. Floats(new float[count * 6])];
    }

    // CTM_TVertexFrame: 0x200 = n, min, max, n x uint16x2; 0 = n, n x float2.
    private static byte[] TextureFrame(int version, int count) => version == 0x200
        ? [.. Ints(count), .. Floats(0, 0, 1, 1), .. new byte[count * 4]]
        : [.. Ints(count), .. Floats(new float[count * 2])];

    private static void WriteInt32(byte[] data, int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset), value);

    private static byte[] Ints(params int[] values) => [.. values.SelectMany(BitConverter.GetBytes)];

    private static byte[] Shorts(params int[] values) => [.. values.SelectMany(value => BitConverter.GetBytes((ushort)value))];

    private static byte[] Floats(params float[] values) => [.. values.SelectMany(BitConverter.GetBytes)];
}
