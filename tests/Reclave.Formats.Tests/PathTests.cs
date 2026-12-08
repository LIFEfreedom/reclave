using System.Buffers.Binary;
using System.Numerics;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Worlds;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class PathTests
{
    [Fact]
    public void Read_DecodesAValidElement()
    {
        var library = PathLibrary.Read(Record(Element(sequences: 1, keys: 2)));

        var element = Assert.Single(library.Elements);
        var keys = Assert.Single(element!.Sequences);
        Assert.Equal(2, keys.Count);
        Assert.Equal(1.5f, keys[1].Time);
    }

    [Fact]
    public void Read_RejectsATruncatedElement()
    {
        var record = Record(Element(sequences: 1, keys: 2));
        Assert.Throws<InvalidDataException>(() => PathLibrary.Read(record.AsSpan(..^7).ToArray()));
    }

    [Fact]
    public void Read_RejectsANegativeSize()
    {
        var body = ElementBody(sequences: 1, keys: 1);
        var record = Record(ElementWithSize(-8, body));
        Assert.Throws<InvalidDataException>(() => PathLibrary.Read(record));
    }

    [Fact]
    public void Read_RejectsASmallSize()
    {
        var body = ElementBody(sequences: 1, keys: 1);
        var record = Record(ElementWithSize(4, body));
        Assert.Throws<InvalidDataException>(() => PathLibrary.Read(record));
    }

    [Fact]
    public void Read_RejectsAHugeSequenceCount()
    {
        // 100 000 sequences in an 8-byte body: the old code reserved the capacity and read past
        // the body; the new code rejects the count against what fits in the remainder.
        var record = Record(ElementWithSize(8, [.. Ints(PathLibrary.Version, 100_000)]));
        Assert.Throws<InvalidDataException>(() => PathLibrary.Read(record));
    }

    [Fact]
    public void Read_RejectsASequencePastTheRemainder()
    {
        // Two sequences where only one key block fits: the second keyCount read is past the body.
        var body = new List<byte>(Ints(PathLibrary.Version, 2));
        body.AddRange(Ints(1));
        body.AddRange(Floats(0, 1, 2, 3, 0, 0, 0, 1));
        var bytes = (byte[])[.. body];
        var record = Record(ElementWithSize(bytes.Length, bytes));
        Assert.Throws<InvalidDataException>(() => PathLibrary.Read(record));
    }

    [Fact]
    public void Read_RejectsSharedOffsetsWithoutParsingThemAll()
    {
        // count = L/8 offsets at one element with ~L/2 key bytes: the old code parsed the
        // element per offset (L²/16 held memory, OOM past the catch in World.Paths); the new
        // code throws on the second offset without touching the keys.
        var element = Element(sequences: 1, keys: 64);
        var count = (8 + element.Length) / 4;
        var record = new List<byte>(Ints(PathLibrary.Version, count));
        var shared = 8 + (4 * count);
        for (var e = 0; e < count; e++)
        {
            record.AddRange(Ints(shared));
        }

        record.AddRange(element);
        Assert.Equal(record.Count / 8, count);

        Assert.Throws<InvalidDataException>(() => PathLibrary.Read([.. record]));
    }

    [Fact]
    public void Read_RejectsAnOffsetNearIntMaxValue()
    {
        // offset + 12 overflows int and used to slip past the bounds check into a Slice throw.
        var record = Record(Element(sequences: 1, keys: 1));
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(8), int.MaxValue);
        Assert.Throws<InvalidDataException>(() => PathLibrary.Read(record));
    }

    [Fact]
    public void Paths_ReturnsNullForATruncatedRecord()
    {
        var record = Record(Element(sequences: 1, keys: 1));
        using var file = DataFile.Read(new MemoryStream(WorldWithPaths(record.AsSpan(..^3).ToArray())));
        var world = World.Read(file);

        Assert.Null(world.Paths());
    }

    [Fact]
    public void Paths_DecodesAValidRecord()
    {
        using var file = DataFile.Read(new MemoryStream(WorldWithPaths(Record(Element(sequences: 1, keys: 2)))));
        var world = World.Read(file);

        Assert.Equal(1.5f, world.Paths()![0]!.Sequences[0][1].Time);
    }

    [Fact]
    public void Paths_CachesAFailedParse()
    {
        using var file = DataFile.Read(new MemoryStream(WorldWithPaths(Record(Element(sequences: 1, keys: 1)))));
        var world = World.Read(file);
        var bytes = world.Resources[0];
        var saved = (byte[])bytes.Clone();

        BinaryPrimitives.WriteInt32LittleEndian(bytes, 999); // not a path record
        Assert.Null(world.Paths());
        saved.CopyTo(bytes, 0); // a re-parse would now succeed

        Assert.Null(world.Paths());
    }

    [Fact]
    public void Paths_KeepsASuccessfulParse()
    {
        using var file = DataFile.Read(new MemoryStream(WorldWithPaths(Record(Element(sequences: 1, keys: 1)))));
        var world = World.Read(file);
        var bytes = world.Resources[0];

        Assert.NotNull(world.Paths());
        BinaryPrimitives.WriteInt32LittleEndian(bytes, 999); // the cached library survives

        Assert.NotNull(world.Paths());
    }

    private static byte[] WorldWithPaths(byte[] record) =>
        DataFileBuilder.Build(
            true,
            TestNode.Dir("BSPMODELS", 0),
            TestNode.Dir("RESOURCES", 1, TestNode.Leaf("RESOURCE", record)),
            TestNode.Leaf("OBJECTATTRIBS", []));

    private static byte[] Record(params byte[][] elements)
    {
        var record = new List<byte>(Ints(PathLibrary.Version, elements.Length));
        var offset = 8 + (4 * elements.Length);
        foreach (var body in elements)
        {
            record.AddRange(Ints(offset));
            offset += body.Length;
        }

        foreach (var body in elements)
        {
            record.AddRange(body);
        }

        return [.. record];
    }

    private static byte[] Element(int sequences, int keys)
    {
        var body = ElementBody(sequences, keys);
        return ElementWithSize(body.Length, body);
    }

    private static byte[] ElementWithSize(int size, byte[] body) => [.. Ints(size), .. body];

    private static byte[] ElementBody(int sequences, int keys)
    {
        var body = new List<byte>(Ints(PathLibrary.Version, sequences));
        for (var s = 0; s < sequences; s++)
        {
            body.AddRange(Ints(keys));
            for (var k = 0; k < keys; k++)
            {
                body.AddRange(Floats(1.5f * k + s, 1, 2, 3, 0, 0, 0, 1));
            }
        }

        return [.. body];
    }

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

    [Fact]
    public void ALoopOfTwoKeysPlaysBeforeItsFirstKey()
    {
        // ReviewV9 F9-9: a time before the first key (i = -1) of a two-key Hermite loop read keys[-1]
        // on the server's tick. Wrapped twice, the neighbours are those of the same path without the loop.
        var element = new PathElement([[
            new PathKey(0.5f, new Vector3(0, 0, 0), Quaternion.Identity),
            new PathKey(1.5f, new Vector3(8, 0, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1))]]);

        Assert.True(element.Evaluate(0, 0.2f, loop: true, type: 1, out var looped));
        Assert.True(element.Evaluate(0, 0.2f, loop: false, type: 1, out var once));

        Assert.Equal(once, looped);
        Assert.True(float.IsFinite(looped.Translation.X));
    }
}
