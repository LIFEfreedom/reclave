using System.Buffers.Binary;
using System.Numerics;
using Reclave.Formats.Compression;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Models;
using Reclave.Formats.Surfaces;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class ModelTests
{
    [Fact]
    public void AFarLevelWhoseTexturesAreMissingIsDrawnWithTheFullLevelsSurface()
    {
        // cubelantern1_0: both levels list CUBELANTERN1 and CUBELANTERN11; the far one draws CUBELANTERN11, which no container has.
        var lantern = Textured("CUBELANTERN1", "CUBELANTERN1");
        var missing = Textured("CUBELANTERN11", "CUBELANTERN11");
        XmdMesh Level(int surface) => new([lantern, missing], [new XmdCluster(surface, [], [], [], [])], default, default);
        var levels = new[] { Level(0), Level(1) };
        bool Exists(string name) => name.Equals("CUBELANTERN1", StringComparison.OrdinalIgnoreCase);

        Assert.Same(lantern, XmdModel.DrawnSurface(levels, 1, 1, Exists));
        // The full level and a surface whose texture exists keep their own.
        Assert.Same(missing, XmdModel.DrawnSurface(levels, 0, 1, Exists));
        Assert.Same(lantern, XmdModel.DrawnSurface(levels, 1, 0, Exists));
        // When the full level draws more than one surface, there is no single surface to take.
        var mixed = new[] { new XmdMesh([lantern, missing], [new XmdCluster(0, [], [], [], []), new XmdCluster(1, [], [], [], [])], default, default), Level(1) };
        Assert.Same(missing, XmdModel.DrawnSurface(mixed, 1, 1, Exists));
        // A surface with no texture names ($LIGHTMAP only) is not missing anything.
        var bare = Textured("BARE", "$LIGHTMAP");
        Assert.Same(bare, XmdModel.DrawnSurface([Level(0), new XmdMesh([lantern, bare], [new XmdCluster(1, [], [], [], [])], default, default)], 1, 1, Exists));
    }

    private static Surface Textured(string name, string texture) => new(name, SurfaceFlags.None, "", 0, 0, 0, 0, 0, 0, 0,
        [new SurfaceSequence(0, 0, 0, 0, [new SurfaceKeyFrame(1, default, "", 0, 0, 0, [], [], MediumDescription.DefaultAir,
            [new SurfaceLayer(texture, LayerFlags.None, LayerMapping.TexCoord, RasterMode.Replace, 0xFFFFFFFF, 0, 0, TextureEnvironment.Mul,
                CompareFunction.LessEqual, CompareFunction.None, 0, [])])])],
        new Dictionary<string, string>(), null);

    [Fact]
    public void LevelSelectionUsesStrictThresholdsAndKeepsFullDetailForNaN()
    {
        var model = Levels(3, 10, 20);
        Assert.Equal(0, model.SelectLevel(-1));
        Assert.Equal(0, model.SelectLevel(10));
        Assert.Equal(1, model.SelectLevel(MathF.BitIncrement(10)));
        Assert.Equal(1, model.SelectLevel(20));
        Assert.Equal(2, model.SelectLevel(MathF.BitIncrement(20)));
        Assert.Equal(2, model.SelectLevel(float.PositiveInfinity));
        Assert.Equal(0, model.SelectLevel(float.NaN));
    }

    [Fact]
    public void LevelSelectionSearchesBackwardWithinAvailableMeshes()
    {
        Assert.Equal(2, Levels(3, 20, 10).SelectLevel(15));
        Assert.Equal(1, Levels(2, 10, 20, 30).SelectLevel(40));
        Assert.Equal(0, Levels(3).SelectLevel(1000));
        Assert.Equal(0, Levels(1, 10).SelectLevel(1000));
    }

    private static XmdModel Levels(int count, params float[] distances)
    {
        var directories = Enumerable.Range(0, count).Select(index => TestNode.Dir(
            "EXTENDEDMODEL", 0,
            TestNode.Leaf("VERSION", [], userData0: 0x301),
            TestNode.Dir("CLUSTERS", 0),
            TestNode.Leaf("LODBIAS", Floats(distances), userData0: distances.Length))).ToArray();
        using var file = DataFile.Read(new MemoryStream(DataFileBuilder.Build(true, directories)));
        return XmdModel.Read(file, allLevels: true);
    }

    [Fact]
    public void ANegativeLodBiasCountIsNoDistances()
    {
        // ReviewV9 F9-7: user0 -1 sized the distances at -1, an OverflowException past ResourceManager.TryRead.
        var directory = TestNode.Dir(
            "EXTENDEDMODEL", 0,
            TestNode.Leaf("VERSION", [], userData0: 0x301),
            TestNode.Dir("CLUSTERS", 0),
            TestNode.Leaf("LODBIAS", Floats([10, 20]), userData0: -1));
        using var file = DataFile.Read(new MemoryStream(DataFileBuilder.Build(true, [directory])));

        var model = XmdModel.Read(file, allLevels: true);

        Assert.Equal(0, model.SelectLevel(1000));
    }

    [Fact]
    public void Decompress_ReturnsStoredBlocksAsTheyAre()
    {
        byte[] block = [.. Ints(3), 0, 7, 8, 9];

        Assert.Equal([7, 8, 9], DiskCompression.Decompress(block));
    }

    [Fact]
    public void Decompress_ExpandsLiteralsAndMatchesFromHuffmanStreams()
    {
        // "abcabcab": three literals, then a match of 5 copying from position 0 of the window.
        // Flags 0,0,0,1 and position 0 split into 6 low and 6 high bits; the length field holds 5 - 3.
        var block = PackedBlock(
            output: 8,
            flags: [0b1000],
            low: [0],
            high: [0],
            lengths: [2],
            literals: "abc"u8.ToArray());

        Assert.Equal("abcabcab"u8.ToArray(), DiskCompression.Decompress(block));
    }

    [Fact]
    public void Decompress_CopiesOverlappingMatchesForward()
    {
        // "AAAAAA": one literal, then a match of 5 from position 0, extending past what is written.
        var block = PackedBlock(
            output: 6,
            flags: [0b10],
            low: [0],
            high: [0],
            lengths: [2],
            literals: "A"u8.ToArray());

        Assert.Equal("AAAAAA"u8.ToArray(), DiskCompression.Decompress(block));
    }

    [Fact]
    public void Decompress_RejectsMatchAheadOfOutput()
    {
        // A match for 5 bytes with nothing written yet copies only zeros on a naive decoder.
        var block = PackedBlock(
            output: 8,
            flags: [0b1],
            low: [0],
            high: [0],
            lengths: [2],
            literals: [0, 0, 0, 0, 0, 0, 0, 0]);

        Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(block));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(255)]
    public void Decompress_RejectsMinimumMatchOverFour(int minimumMatch)
    {
        // ReviewV6 #288 (#259 rest): without the minimumMatch cap these blocks sail
        // past the parameter check and die later on the match - the message pins it.
        var block = PackedBlock(output: 8, flags: [0b1000], low: [0], high: [0], lengths: [2], literals: "abc"u8.ToArray());
        block[0x1C] = (byte)minimumMatch;

        Assert.Equal("Bad LZSS parameters.",
            Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(block)).Message);
    }

    [Theory]
    [InlineData(8 + 65, "Stream of 73 bytes for an unpacked block of 8.")]
    [InlineData(8 + 64, "Huffman codes run past the block.")]
    public void Decompress_DecodesAStreamOnlyAsFarAsItsOutputAndBlockReach(int count, string message)
    {
        // ReviewV9 F9-2: a stream's count was held only to 16x the block, and its codes read on as
        // zeros past the block's end - a block of 1 MB unpacking to 16 bytes cost 36 s. The literals
        // stream is the last one: 72 symbols of 2-bit codes read far past the block, 73 is too many.
        var block = PackedBlock(output: 8, flags: [0b1000], low: [0], high: [0], lengths: [2], literals: "abc"u8.ToArray());
        var literals = BitConverter.ToInt32(block, 6 + (4 * 4));
        BitConverter.GetBytes(count).CopyTo(block, literals);

        Assert.Equal(message, Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(block)).Message);
    }

    [Fact]
    public void Decompress_RejectsNegativeStreamCount()
    {
        var block = PackedBlock(output: 8, flags: [0b1000], low: [0], high: [0], lengths: [2], literals: "abc"u8.ToArray());
        BitConverter.GetBytes(-1).CopyTo(block, 0x1E);

        Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(block));
    }

    [Fact]
    public void Decompress_RejectsHugeStreamCount()
    {
        var block = PackedBlock(output: 8, flags: [0b1000], low: [0], high: [0], lengths: [2], literals: "abc"u8.ToArray());
        BitConverter.GetBytes(200_000).CopyTo(block, 0x1E);

        Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(block));
    }

    [Fact]
    public void Decompress_RejectsZeroSymbolBits()
    {
        var block = PackedBlock(output: 8, flags: [0b1000], low: [0], high: [0], lengths: [2], literals: "abc"u8.ToArray());
        block[0x1E + 5] = 0;

        Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(block));
    }

    [Fact]
    public void Decompress_RejectsStreamOffsetOutsideBlock()
    {
        var block = PackedBlock(output: 8, flags: [0b1000], low: [0], high: [0], lengths: [2], literals: "abc"u8.ToArray());
        BitConverter.GetBytes(int.MaxValue).CopyTo(block, 6);

        Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(block));
    }

    [Fact]
    public void Decompress_ReportsNegativeSizeApartFromOverLimit()
    {
        // ReviewV5 #265 (F5-4): -1 is corrupt input, not an over-limit request.
        var negative = new byte[8]; BitConverter.GetBytes(-1).CopyTo(negative, 0);
        var over = new byte[8]; BitConverter.GetBytes(2 * 1024 * 1024).CopyTo(over, 0);
        Assert.Equal("Unpacked size of -1 bytes is negative.",
            Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(negative)).Message);
        Assert.Equal("Unpacked size of 2097152 bytes over the limit.",
            Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(over)).Message);
    }

    [Fact]
    public void Decompress_RejectsWrappedWindowBits()
    {
        // 1 << 33 would wrap the shift and silently reframe the streams.
        var block = PackedBlock(output: 8, flags: [0b1000], low: [0], high: [0], lengths: [2], literals: "abc"u8.ToArray());
        block[0x1A] = 33;

        Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(block));
    }

    [Fact]
    public void Decompress_RejectsWrappedLengthBits()
    {
        var block = PackedBlock(output: 8, flags: [0b1000], low: [0], high: [0], lengths: [2], literals: "abc"u8.ToArray());
        block[0x1B] = 255;

        Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(block));
    }

    [Theory]
    [InlineData(17, 7, 3)]
    [InlineData(14, 7, 3)]
    [InlineData(12, 9, 3)]
    [InlineData(12, 17, 3)]
    [InlineData(12, 8, 5)]
    [InlineData(12, 7, 255)]
    public void Decompress_RejectsParametersAboveTheGameRange(int windowBits, int lengthBits, int minimumMatch)
    {
        // ReviewV5 #259 (F5-2): the game ships 12/7/3 in all its blocks; one step of
        // headroom each (13/8/4) still rejects the 17-30 and 255 values whose mutants
        // survived #224.
        var over = PackedBlock(output: 8, flags: [0b1000], low: [0], high: [0], lengths: [2], literals: "abc"u8.ToArray());
        over[0x1A] = (byte)windowBits;
        over[0x1B] = (byte)lengthBits;
        over[0x1C] = (byte)minimumMatch;

        Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(over));
    }

    [Fact]
    public void Decompress_TakesEveryBlockFromTheFileBudget()
    {
        // ReviewV5 #259 (F5-2): stored blocks count too - many small blocks cannot add up
        // past the file budget of MaxFileExpansion times the packed size.
        byte[] Stored(int size) => [.. BitConverter.GetBytes(size), (byte)0, .. new byte[size]];
        var budget = 150;
        Assert.Equal(100, DiskCompression.Decompress(Stored(100), ref budget).Length);
        Assert.Equal(50, budget);
        var error = Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(Stored(100), ref budget));
        Assert.Contains("file budget", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Decompress_ExpandsLongMatchesBeyondEightBitsPerByte()
    {
        // 250 matches of 130 bytes from a few-hundred-byte block: ~100x out of flag bits.
        // The old every-byte-costs-a-bit heuristic rejected this; the stream-derived bound
        // allows it (250 flags of at most 130 bytes each).
        const int matches = 250;
        var block = PackedBlock(
            output: 1 + (matches * 130),
            flags: LongMatchesFlags(matches),
            low: new byte[matches],
            high: new byte[matches],
            lengths: Enumerable.Repeat((byte)127, matches).ToArray(),
            literals: [0]);
        var output = DiskCompression.Decompress(block);

        Assert.Equal(1 + (matches * 130), output.Length);
        Assert.True(output.Length > (block.Length * 50));
        Assert.All(output, value => Assert.Equal(0, value));
    }

    [Fact]
    public void Decompress_RejectsAnUnpackedSizeNoFlagStreamCouldProduce()
    {
        // Same streams as a ~100x block, but a million output bytes: no flag stream this
        // short could produce them, so the size is impossible for the format.
        var block = PackedBlock(
            output: 1_000_000,
            flags: LongMatchesFlags(77),
            low: new byte[77],
            high: new byte[77],
            lengths: Enumerable.Repeat((byte)127, 77).ToArray(),
            literals: [0]);

        var error = Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(block));
        Assert.Contains("out of proportion", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Decompress_RejectsOneBytePastTheStreamDerivedBound()
    {
        // Boundary of the #207 bound: 77 long matches (130 bytes each) from a 10-byte
        // flag stream allow at most 80 * 130 matched bytes plus the literal. One byte
        // more is impossible for the format; `>` instead of `>=` would let it through
        // to a later, confusing decode failure.
        const int matches = 77;
        var flags = LongMatchesFlags(matches);
        var block = PackedBlock(
            output: 1 + ((flags.Length * 8 * 130) + 1),
            flags: flags,
            low: new byte[matches],
            high: new byte[matches],
            lengths: Enumerable.Repeat((byte)127, matches).ToArray(),
            literals: [0]);

        var error = Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(block));
        Assert.Contains("out of proportion", error.Message, StringComparison.Ordinal);
    }

    // ReviewV4 #224 (F4-1): size = int.MaxValue with lengthBits = 31 used to allocate
    // 2 GB and crash the process with OutOfMemoryException; the cap rejects it first.
    [Fact]
    public void Decompress_RejectsAnUnpackedSizeOverTheLimit()
    {
        var block = new byte[36];
        BitConverter.GetBytes(int.MaxValue).CopyTo(block, 0);
        block[4] = 1;
        block[5] = 1;
        for (var i = 0; i < 5; i++)
        {
            BitConverter.GetBytes(30).CopyTo(block, 6 + (i * 4));
        }

        block[0x1A] = 12;
        block[0x1B] = 31;
        block[0x1C] = 3;
        BitConverter.GetBytes(1).CopyTo(block, 30);

        var error = Assert.Throws<InvalidDataException>(() => DiskCompression.Decompress(block));
        Assert.Contains("over the limit", error.Message, StringComparison.Ordinal);
    }

    private static byte[] LongMatchesFlags(int matches)
    {
        // One literal flag, then match flags: a 0 bit, then 1 bits, padded with unread zeros.
        var flags = new byte[((1 + matches) + 7) / 8];
        for (var i = 1; i <= matches; i++)
        {
            flags[i >> 3] |= (byte)(1 << (i & 7));
        }

        return flags;
    }



    [Fact]
    public void Read_DecodesQuantizedClusters()
    {
        var clusterNodes = new[]
        {
            TestNode.Leaf("MISCELLANEOUS", [.. Shorts(0, 1), .. Ints(0, 0), .. Floats(0, 0, 0, 10, 10, 10)], userData0: 0),
            TestNode.Leaf("VERTEXFRAMES", VertexFrame(), userData0: 1),
            TestNode.Leaf("TVERTEXFRAMES", [.. Ints(3), .. Floats(0, 0, 1, 2), .. Shorts(0, 0, 65535, 0, 0, 65535)], userData0: 1, userData1: 0x200),
            TestNode.Leaf("TRIANGLES", Shorts(0, 1, 2), userData0: 1),
        };
        var inner = DataFileBuilder.Build(true, TestNode.Dir("CLUSTER", 0, clusterNodes));
        byte[] surfaces =
        [
            .. SurfaceBuilder.Surface("BARK", SurfaceFlags.None, [[new TestLayer("TREE01")]]),
            .. SurfaceBuilder.Surface("LEAVES", SurfaceFlags.Transparent, [[new TestLayer("TREE01_2")]]),
        ];
        var model = TestNode.Dir(
            "EXTENDEDMODEL",
            0,
            TestNode.Leaf("VERSION", [], userData0: 0x301),
            TestNode.Leaf("SURFACES", surfaces, userData0: 2),
            TestNode.Leaf("COMPRESSEDCLUSTERS", [.. Ints(inner.Length), 0, .. inner], userData0: 1),
            TestNode.Leaf("SOLIDS", Solid(), userData0: 1),
            TestNode.Leaf("LODBIAS", [], userData0: 0));
        using var file = DataFile.Read(new MemoryStream(DataFileBuilder.Build(true, model)));

        var xmd = XmdModel.Read(file);

        var mesh = Assert.Single(xmd.Levels);
        Assert.Equal(["BARK", "LEAVES"], mesh.Surfaces.Select(surface => surface.Name));
        var cluster = Assert.Single(mesh.Clusters);
        Assert.Equal(1, cluster.Surface);
        Near([new Vector3(0, 0, 0), new Vector3(10, 0, 0), new Vector3(0, 0, 10)], cluster.Positions);
        Near([Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ], cluster.Normals);
        Assert.True(Vector2.Distance(new Vector2(1, 0), cluster.TextureCoordinates[1]) < 1e-4f);
        Assert.True(Vector2.Distance(new Vector2(0, 2), cluster.TextureCoordinates[2]) < 1e-4f);
        Assert.Equal([0, 1, 2], cluster.Indices);
        Near([Vector3.Zero, new Vector3(10, 0, 10)], [mesh.BoundsMin, mesh.BoundsMax]);
        var solid = Assert.Single(xmd.Solids);
        Assert.Equal(3, solid.Node);
        Assert.Equal(72, solid.HitCode);
        Assert.Equal(new Plane(Vector3.UnitX, -10), Assert.Single(solid.Planes));
    }

    [Fact]
    public void Read_RejectsTriangleCountOverflowingInt32()
    {
        // -2147483647 * 6 wraps to 6 in 32 bits, then * 3 asks for 8 GB: the long check rejects it first.
        var clusterNodes = new[]
        {
            TestNode.Leaf("MISCELLANEOUS", [.. Shorts(0, 1), .. Ints(0, 0), .. Floats(0, 0, 0, 10, 10, 10)], userData0: 0),
            TestNode.Leaf("VERTEXFRAMES", VertexFrame(), userData0: 1),
            TestNode.Leaf("TVERTEXFRAMES", [.. Ints(3), .. Floats(0, 0, 1, 2), .. Shorts(0, 0, 65535, 0, 0, 65535)], userData0: 1, userData1: 0x200),
            TestNode.Leaf("TRIANGLES", Shorts(0, 1, 2), userData0: -2147483647),
        };
        var inner = DataFileBuilder.Build(true, TestNode.Dir("CLUSTER", 0, clusterNodes));
        byte[] surfaces =
        [
            .. SurfaceBuilder.Surface("BARK", SurfaceFlags.None, [[new TestLayer("TREE01")]]),
            .. SurfaceBuilder.Surface("LEAVES", SurfaceFlags.Transparent, [[new TestLayer("TREE01_2")]]),
        ];
        var model = TestNode.Dir(
            "EXTENDEDMODEL",
            0,
            TestNode.Leaf("VERSION", [], userData0: 0x301),
            TestNode.Leaf("SURFACES", surfaces, userData0: 2),
            TestNode.Leaf("COMPRESSEDCLUSTERS", [.. Ints(inner.Length), 0, .. inner], userData0: 1),
            TestNode.Leaf("SOLIDS", Solid(), userData0: 1),
            TestNode.Leaf("LODBIAS", [], userData0: 0));
        using var file = DataFile.Read(new MemoryStream(DataFileBuilder.Build(true, model)));

        Assert.Throws<InvalidDataException>(() => XmdModel.Read(file));
    }

    [Fact]
    public void Read_RejectsLevelsSharingOnePackedBlock()
    {
        // ReviewV6 #277 (F6-1): N levels pointing at one COMPRESSEDCLUSTERS block
        // unpacked it N times, each with a fresh per-level budget.
        var clusterNodes = new[]
        {
            TestNode.Leaf("MISCELLANEOUS", [.. Shorts(0, 1), .. Ints(0, 0), .. Floats(0, 0, 0, 10, 10, 10)], userData0: 0),
            TestNode.Leaf("VERTEXFRAMES", VertexFrame(), userData0: 1),
            TestNode.Leaf("TVERTEXFRAMES", [.. Ints(3), .. Floats(0, 0, 1, 2), .. Shorts(0, 0, 65535, 0, 0, 65535)], userData0: 1, userData1: 0x200),
            TestNode.Leaf("TRIANGLES", Shorts(0, 1, 2), userData0: 1),
        };
        var inner = DataFileBuilder.Build(true, TestNode.Dir("CLUSTER", 0, clusterNodes));
        byte[] surfaces =
        [
            .. SurfaceBuilder.Surface("BARK", SurfaceFlags.None, [[new TestLayer("TREE01")]]),
            .. SurfaceBuilder.Surface("LEAVES", SurfaceFlags.Transparent, [[new TestLayer("TREE01_2")]]),
        ];
        TestNode Level() => TestNode.Dir(
            "EXTENDEDMODEL",
            0,
            TestNode.Leaf("VERSION", [], userData0: 0x301),
            TestNode.Leaf("SURFACES", surfaces, userData0: 2),
            TestNode.Leaf("COMPRESSEDCLUSTERS", [.. Ints(inner.Length), 0, .. inner], userData0: 1),
            TestNode.Leaf("SOLIDS", Solid(), userData0: 1),
            TestNode.Leaf("LODBIAS", [], userData0: 0));
        var image = DataFileBuilder.Build(true, Level(), Level());
        using (var file = DataFile.Read(new MemoryStream(image)))
        {
            Assert.Equal(2, XmdModel.Read(file, allLevels: true).Levels.Count);
            var first = file.Root[0].Find("COMPRESSEDCLUSTERS")!;
            var second = file.Root[1].Find("COMPRESSEDCLUSTERS")!;
            DataFileBuilder.WriteInt32(image, second.NodeOffset + 0x20, first.DataOffset);
        }
        Assert.Throws<InvalidDataException>(() => DataFile.Read(new MemoryStream(image)));
    }
    [Fact]
    public void Read_SharesOneUnpackBudgetAcrossLevels()
    {
        // ReviewV7 F7-2: no test watched the XmdModel file budget at all - the
        // no-ref, int.MaxValue and fresh-copy mutants all survived. Level 0 is a
        // stored cluster; level 1 is a packed block that fits a fresh budget
        // (16x the file) but not what level 0 left of the shared one.
        var clusterNodes = new[]
        {
            TestNode.Leaf("MISCELLANEOUS", [.. Shorts(0, 1), .. Ints(0, 0), .. Floats(0, 0, 0, 10, 10, 10)], userData0: 0),
            TestNode.Leaf("VERTEXFRAMES", VertexFrame(), userData0: 1),
            TestNode.Leaf("TVERTEXFRAMES", [.. Ints(3), .. Floats(0, 0, 1, 2), .. Shorts(0, 0, 65535, 0, 0, 65535)], userData0: 1, userData1: 0x200),
            TestNode.Leaf("TRIANGLES", Shorts(0, 1, 2), userData0: 1),
        };
        var inner = DataFileBuilder.Build(true, TestNode.Dir("CLUSTER", 0, clusterNodes));
        byte[] surfaces =
        [
            .. SurfaceBuilder.Surface("BARK", SurfaceFlags.None, [[new TestLayer("TREE01")]]),
            .. SurfaceBuilder.Surface("LEAVES", SurfaceFlags.Transparent, [[new TestLayer("TREE01_2")]]),
        ];
        TestNode Level(byte[] clusters) => TestNode.Dir(
            "EXTENDEDMODEL",
            0,
            TestNode.Leaf("VERSION", [], userData0: 0x301),
            TestNode.Leaf("SURFACES", surfaces, userData0: 2),
            TestNode.Leaf("COMPRESSEDCLUSTERS", clusters, userData0: 1),
            TestNode.Leaf("SOLIDS", Solid(), userData0: 1),
            TestNode.Leaf("LODBIAS", [], userData0: 0));
        byte[] Stored() => [.. Ints(inner.Length), 0, .. inner];
        var flags = new byte[42];
        flags[0] = 0xFE;
        for (var i = 1; i < 41; i++) { flags[i] = 0xFF; }
        flags[41] = 0x7F;
        var packed = PackedBlock(output: 42_300, flags: flags,
            low: new byte[240], high: new byte[240], lengths: [.. Enumerable.Repeat((byte)0xFF, 330)], literals: [(byte)'A']);
        var image = DataFileBuilder.Build(true, Level(Stored()), Level(packed));
        var budget = 16L * image.Length;
        Assert.True(inner.Length < budget && 42_300 <= budget && 42_300 > budget - inner.Length,
            $"setup: budget {budget}, first level {inner.Length}, file {image.Length}");
        using var file = DataFile.Read(new MemoryStream(image));

        var error = Assert.Throws<InvalidDataException>(() => XmdModel.Read(file, allLevels: true));
        Assert.Contains("file budget", error.Message);
    }

    private static byte[] Solid() => [.. Shorts(0x100, 1, 3, 72), .. Floats(1, 0, 0, -10)];

    private static void Near(Vector3[] expected, Vector3[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.True(Vector3.Distance(expected[i], actual[i]) < 1e-3f, $"{i}: {expected[i]} != {actual[i]}");
        }
    }

    // Version 0x202: positions as uint16 steps between min (0) and max (10), normals as sbyte/127.
    private static byte[] VertexFrame() =>
    [
        .. Ints(0x202), .. Floats(10, 0, 0, 0, 10, 10, 10), .. Ints(0), .. Floats(5, 5, 5), .. Ints(0), .. Ints(3),
        .. Shorts(0, 0, 0, 65535, 0, 0, 0, 0, 65535),
        0, 0, 127, 0, 0, 127, 0, 0, 127,
    ];

    // A packed block (CDiskUtil) with five Huffman streams, each coded with a complete tree over
    // the symbols it uses. Streams of symbol size 8 hold bytes, the others B-bit fields.
    internal static byte[] PackedBlock(int output, byte[] flags, byte[] low, byte[] high, byte[] lengths, byte[] literals)
    {
        byte[][] streams =
        [
            Stream(flags.Length, 1, [0, 1], flags.SelectMany(value => Enumerable.Range(0, 8).Select(bit => (value >> bit) & 1)).ToArray()),
            Stream(low.Length, 6, [0], [.. low]),
            Stream(high.Length, 6, [0], [.. high]),
            Stream(lengths.Length, 7, [.. lengths.Distinct().Select(value => (int)value)], [.. lengths]),
            Stream(literals.Length, 8, [.. literals.Distinct().Select(value => (int)value)], [.. literals]),
        ];
        var header = new List<byte>();
        header.AddRange(Ints(output));
        header.Add(1);
        header.Add(1);
        var offset = 0x1E;
        foreach (var stream in streams)
        {
            header.AddRange(Ints(offset));
            offset += stream.Length;
        }

        header.AddRange(new byte[] { 12, 7, 3, 96 });
        return [.. header, .. streams.SelectMany(stream => stream)];
    }

    // uint32 count, uint8 1, then bits: symbol size, "map" bit and presence bits, per present symbol a
    // short code length and its code, then the data. Codes: one or two symbols get 1-bit codes, more
    // get fixed 2-bit codes (at most four here). A stream of B-bit fields must hold all
    // round(8·count/B + 0.5) of them, as the decoder reads on through the block: the data is padded.
    private static byte[] Stream(int count, int symbolBits, int[] used, int[] data)
    {
        var bits = new List<int>();
        void Put(int value, int width)
        {
            for (var i = 0; i < width; i++)
            {
                bits.Add((value >> i) & 1);
            }
        }

        Put(symbolBits, 8);
        Put(1, 1);
        var codes = new Dictionary<int, (int Code, int Length)>();
        var width = used.Length <= 2 ? 1 : 2;
        for (var s = 0; s < 1 << symbolBits; s++)
        {
            var index = Array.IndexOf(used, s);
            Put(index >= 0 ? 1 : 0, 1);
        }

        foreach (var s in used.Order())
        {
            var code = Array.IndexOf(used.Order().ToArray(), s);
            codes[s] = (code, width);
            Put(0, 1);
            Put(width - 1, 4);
            for (var i = width - 1; i >= 0; i--)
            {
                bits.Add((code >> i) & 1);
            }
        }

        var fields = symbolBits == 8 ? count : (int)Math.Round((count * 8.0 / symbolBits) + 0.5, MidpointRounding.ToEven);
        foreach (var value in data.Concat(Enumerable.Repeat(data[0], Math.Max(0, fields - data.Length))))
        {
            var (code, length) = codes[value];
            for (var i = length - 1; i >= 0; i--)
            {
                bits.Add((code >> i) & 1);
            }
        }

        var packed = new byte[(bits.Count + 7) / 8];
        for (var i = 0; i < bits.Count; i++)
        {
            packed[i >> 3] |= (byte)(bits[i] << (i & 7));
        }

        return [.. Ints(count), 1, .. packed];
    }

    private static byte[] Ints(params int[] values) => [.. values.SelectMany(BitConverter.GetBytes)];

    private static byte[] Shorts(params int[] values) => [.. values.SelectMany(value => BitConverter.GetBytes((ushort)value))];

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
