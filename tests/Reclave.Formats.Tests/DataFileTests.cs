using Reclave.Formats.DataFiles;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class DataFileTests
{
    private static readonly byte[] FaceBytes = [1, 2, 3, 4, 5, 6];

    // Shape of a real .xmd: a VERSION marker, then a directory with array entries and repeated names.
    private static TestNode[] Sample() =>
    [
        TestNode.Leaf("VERSION", [], userData0: 0x122),
        TestNode.Dir(
            "EXTENDEDMODEL",
            0,
            TestNode.Leaf("FACES", FaceBytes, userData0: 3, userData1: 0x200),
            TestNode.Leaf("MIPMAP", [9, 9], userData0: 0x10002, userData1: 0x800),
            TestNode.Leaf("MIPMAP", [7], userData0: 0x10001, userData1: 0x800)),
    ];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Read_ParsesTheTreeInBothLayouts(bool directoryFirst)
    {
        var image = DataFileBuilder.Build(directoryFirst, Sample());

        using var file = DataFile.Read(new MemoryStream(image));

        Assert.Equal(image.Length, file.Length);
        Assert.Equal(6, file.NodeCount);
        Assert.Equal(["VERSION", "EXTENDEDMODEL"], file.Root.Select(entry => entry.Name));
        Assert.Equal(0x122, file.Root[0].UserData0);
        Assert.Equal(0, file.Root[0].DataSize);
        var model = file.Root[1];
        Assert.True(model.IsDirectory);
        Assert.Equal(["DIRECTORYHEADER", "FACES", "MIPMAP", "MIPMAP"], model.Children.Select(entry => entry.Name));
        var faces = file.Find("EXTENDEDMODEL/FACES");
        Assert.NotNull(faces);
        Assert.Same(model.Find("FACES"), faces);
        Assert.Equal((3, 0x200), (faces.UserData0, faces.UserData1));
        Assert.Equal(FaceBytes, file.ReadData(faces));
        Assert.Equal([0x10002, 0x10001], model.FindAll("MIPMAP").Select(entry => entry.UserData0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(32)]
    [InlineData(63)]
    public void Read_RejectsOverlappingDataRanges(int shift)
    {
        // ReviewV6 #277 (F6-1) + ReviewV7 F7-5: two entries pointing at the same
        // bytes would read (and, for packed model data, unpack) one block many
        // times - same start, one byte in, half in, and one byte short of adjacent.
        var image = DataFileBuilder.Build(true,
            TestNode.Leaf("A", new byte[64]), TestNode.Leaf("B", new byte[64]));
        using (var file = DataFile.Read(new MemoryStream(image)))
        {
            var b = file.Root[1];
            DataFileBuilder.WriteInt32(image, b.NodeOffset + 0x20, file.Root[0].DataOffset + shift);
        }
        Assert.Throws<InvalidDataException>(() => DataFile.Read(new MemoryStream(image)));
    }

    [Fact]
    public void Read_AllowsAdjacentAndZeroDataRanges()
    {
        // ReviewV7 F7-5: the builder already lays B adjacent to A, and a zero-size
        // range inside another is no overlap either.
        var image = DataFileBuilder.Build(true,
            TestNode.Leaf("A", new byte[64]), TestNode.Leaf("B", new byte[64]), TestNode.Leaf("C", []));
        using (var file = DataFile.Read(new MemoryStream(image)))
        {
            var c = file.Root[2];
            DataFileBuilder.WriteInt32(image, c.NodeOffset + 0x20, file.Root[0].DataOffset);
        }
        using var read = DataFile.Read(new MemoryStream(image));
        Assert.Equal(3, read.Root.Count);
    }
    [Fact]
    public void Find_ReturnsNullForAMissingPath()
    {
        using var file = DataFile.Read(new MemoryStream(DataFileBuilder.Build(true, Sample())));

        Assert.Null(file.Find("EXTENDEDMODEL/KEYS"));
        Assert.Null(file.Find("BSPMODELS"));
    }

    [Fact]
    public void EnumerateEntries_WalksDepthFirstInFileOrder()
    {
        using var file = DataFile.Read(new MemoryStream(DataFileBuilder.Build(false, Sample())));

        var walk = file.EnumerateEntries().Select(item => $"{item.Depth}:{item.Entry.Name}");

        Assert.Equal(["0:VERSION", "0:EXTENDEDMODEL", "1:DIRECTORYHEADER", "1:FACES", "1:MIPMAP", "1:MIPMAP"], walk);
    }

    [Fact]
    public void ReadData_ReadsARangeInsideTheEntry()
    {
        using var file = DataFile.Read(new MemoryStream(DataFileBuilder.Build(true, Sample())));
        var faces = file.Find("EXTENDEDMODEL/FACES")!;
        var part = new byte[3];

        file.ReadData(faces, 2, part);

        Assert.Equal([3, 4, 5], part);
        Assert.Throws<ArgumentOutOfRangeException>(() => file.ReadData(faces, 4, new byte[3]));
        Assert.Throws<ArgumentOutOfRangeException>(() => file.ReadData(faces, -1, new byte[1]));
    }

    [Fact]
    public void Read_RejectsAMissingSignature()
    {
        var image = DataFileBuilder.Build(true, Sample());
        image[0] = (byte)'X';

        Assert.Throws<InvalidDataException>(() => DataFile.Read(new MemoryStream(image)));
    }

    [Fact]
    public void Read_RejectsAFileShorterThanTheHeader()
    {
        Assert.Throws<InvalidDataException>(() => DataFile.Read(new MemoryStream(new byte[0x20])));
    }

    [Fact]
    public void Read_RejectsANodeLinkedTwice()
    {
        var image = DataFileBuilder.Build(true, Sample());
        DataFileBuilder.WriteInt32(image, DataFile.NodeSize + 0x18, DataFile.NodeSize);

        var error = Assert.Throws<InvalidDataException>(() => DataFile.Read(new MemoryStream(image)));
        Assert.Contains("linked more than once", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_RejectsANodeOutsideTheFile()
    {
        var image = DataFileBuilder.Build(true, Sample());
        DataFileBuilder.WriteInt32(image, 0x18, image.Length - 0x10);

        Assert.Throws<InvalidDataException>(() => DataFile.Read(new MemoryStream(image)));
    }

    [Fact]
    public void Read_RejectsDataOutsideTheFile()
    {
        var image = DataFileBuilder.Build(true, Sample());
        DataFileBuilder.WriteInt32(image, DataFile.NodeSize + 0x24, image.Length);

        var error = Assert.Throws<InvalidDataException>(() => DataFile.Read(new MemoryStream(image)));
        Assert.Contains("VERSION", error.Message, StringComparison.Ordinal);
    }
}
