using Reclave.Formats.Animations;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Images;
using Reclave.Formats.Models;
using Reclave.Formats.Registry;
using Reclave.Formats.Worlds;
using Xunit;

namespace Reclave.Formats.Tests;

// A node with UserData0 = int.MaxValue and a short body must fail with InvalidDataException
// in every reader, before any allocation by the count.
public sealed class CountChecksTests
{
    [Fact]
    public void ReadTrees_RejectsAHugeCount()
    {
        Assert.Throws<InvalidDataException>(() => RegistryBinary.ReadTrees(new byte[16], int.MaxValue));
    }

    [Fact]
    public void AnimationSet_RejectsAHugeCount()
    {
        var image = DataFileBuilder.Build(true, TestNode.Leaf("COMPRESSEDANIMATIONSET", new byte[16], userData0: int.MaxValue));
        using var file = DataFile.Read(new MemoryStream(image));

        Assert.Throws<InvalidDataException>(() => AnimationSet.Read(file));
    }

    [Fact]
    public void TextureContainer_RejectsAHugeCount()
    {
        var image = DataFileBuilder.Build(
            true,
            TestNode.Leaf("TEXTURES", []),
            TestNode.Leaf("IMAGEDIRECTORY5", new byte[16], userData0: int.MaxValue));
        var file = DataFile.Read(new MemoryStream(image));

        Assert.Throws<InvalidDataException>(() => TextureContainer.Read(file));
    }

    [Fact]
    public void XmdModel_RejectsAHugeSolidsCount()
    {
        var image = DataFileBuilder.Build(
            true,
            TestNode.Dir(
                "EXTENDEDMODEL",
                0,
                TestNode.Leaf("VERSION", [], userData0: 0x301),
                TestNode.Dir("CLUSTERS", 0),
                TestNode.Leaf("SOLIDS", new byte[16], userData0: int.MaxValue)));
        using var file = DataFile.Read(new MemoryStream(image));

        Assert.Throws<InvalidDataException>(() => XmdModel.Read(file));
    }

    [Fact]
    public void World_RejectsAHugePageCount()
    {
        using var file = DataFile.Read(new MemoryStream(WorldWithPages(new byte[16], int.MaxValue)));

        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    [Fact]
    public void World_DecodesASingleEmptyPage()
    {
        // The same minimal model with a valid page: the hostile test above really reaches ReadPages.
        byte[] pages = [.. Shorts(0x200, 0x200), .. Ints(2, 1, 0)];
        using var file = DataFile.Read(new MemoryStream(WorldWithPages(pages, 1)));

        var page = Assert.Single(World.Read(file).Models[0].Lightmaps!.Pages);

        Assert.Equal((2, 1), (page.Width, page.Height));
    }

    [Fact]
    public void World_RejectsAPageWithMoreLayersThanItsArea()
    {
        // ReviewV6 #278 (F6-2): one element naming 255 layers of 255x255 over a 4x2
        // page would make BuildPage copy ~16.6M texels from a few bytes of data.
        var records = new List<byte>();
        for (var i = 0; i < 255; i++) { records.AddRange([255, 255, 0, 0, 0, 0]); }
        var placements = new List<byte>();
        for (var i = 0; i < 255; i++) { placements.AddRange([32, 0, 0, 0, 127, 127]); }
        byte[] lightmaps = [.. Ints(0x100, 0x20, 255, 255 * 255 * 3), .. records, .. new byte[255 * 255 * 3]];
        byte[] clusters = [.. Shorts(0x200, 0x200), .. Ints(4, 2, 1), .. Shorts(0), 255];
        var image = DataFileBuilder.Build(
            true,
            TestNode.Dir(
                "BSPMODELS",
                1,
                TestNode.Dir(
                    "BSPMODEL",
                    0,
                    TestNode.Leaf("VERSION", [], userData0: BspModel.Version),
                    TestNode.Leaf("VERTICES", [], userData0: 0),
                    TestNode.Leaf("VERTEXINDICES", [], userData0: 0),
                    TestNode.Leaf("PLANES", [], userData0: 0),
                    TestNode.Leaf("MAPPINGS", [], userData0: 0),
                    TestNode.Leaf("FACES", [], userData0: 0, userData1: 0x200),
                    TestNode.Leaf("SURFACES", [], userData0: 0),
                    TestNode.Leaf("LIGHTMAPS2", lightmaps, userData0: 255),
                    TestNode.Leaf("LIGHTMAPINFO2", [.. placements], userData0: 255),
                    TestNode.Leaf("LIGHTMAPCLUSTERS2", clusters, userData0: 1))),
            TestNode.Leaf("OBJECTATTRIBS", [], userData0: 0));
        using var file = DataFile.Read(new MemoryStream(image));

        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    [Fact]
    public void World_RejectsPagesOverTheTexelBudget()
    {
        // ReviewV6 #288 (#260 rest): 65 pages of 512x512 pass the slack floor only
        // in total. ReviewV7 F7-1: with no luxels this pins the floor alone - the
        // multiplier has its own test (World_RejectsPagesOverTheTexelBudgetBeyondSlack).
        var page = new List<byte>();
        page.AddRange(Shorts(0x200, 0x200));
        page.AddRange(Ints(512, 512, 1));
        page.AddRange(Shorts(0));
        page.Add(0);
        var clusters = new List<byte>();
        for (var i = 0; i < 65; i++) { clusters.AddRange(page); }
        using var file = DataFile.Read(new MemoryStream(WorldWithPages([.. clusters], 65)));

        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    [Fact]
    public void World_RejectsPagesOverTheTexelBudgetBeyondSlack()
    {
        // ReviewV7 F7-1: past ~1M luxels the multiplier, not the 4096^2 slack floor,
        // is the binding budget - the test above has no luxels at all, so the
        // MaxPageTexelsPerLuxel = 1_000_000 mutant read it without complaint.
        var records = new List<byte>();
        var placements = new List<byte>();
        var offset = 0;
        for (var i = 0; i < 17; i++)
        {
            records.AddRange([255, 255, .. BitConverter.GetBytes(offset)]);
            offset += 255 * 255 * 3;
            placements.AddRange([32, 0, 0, 0, 127, 127]);
        }
        byte[] lightmaps = [.. Ints(0x100, 0x20, 17, offset), .. records, .. new byte[offset]];
        var clusters = new List<byte>();
        for (var i = 0; i < 68; i++) { clusters.AddRange([.. Shorts(0x200, 0x200), .. Ints(512, 512, 0)]); }
        var image = DataFileBuilder.Build(
            true,
            TestNode.Dir(
                "BSPMODELS",
                1,
                TestNode.Dir(
                    "BSPMODEL",
                    0,
                    TestNode.Leaf("VERSION", [], userData0: BspModel.Version),
                    TestNode.Leaf("VERTICES", [], userData0: 0),
                    TestNode.Leaf("VERTEXINDICES", [], userData0: 0),
                    TestNode.Leaf("PLANES", [], userData0: 0),
                    TestNode.Leaf("MAPPINGS", [], userData0: 0),
                    TestNode.Leaf("FACES", [], userData0: 0, userData1: 0x200),
                    TestNode.Leaf("SURFACES", [], userData0: 0),
                    TestNode.Leaf("LIGHTMAPS2", lightmaps, userData0: 17),
                    TestNode.Leaf("LIGHTMAPINFO2", [.. placements], userData0: 17),
                    TestNode.Leaf("LIGHTMAPCLUSTERS2", [.. clusters], userData0: 68))),
            TestNode.Leaf("OBJECTATTRIBS", [], userData0: 0));
        using var file = DataFile.Read(new MemoryStream(image));

        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    [Fact]
    public void World_RejectsZeroAreaLayersOverPageWork()
    {
        // ReviewV7 F7-4: 255 layers of a 0x0 lightmap over a 1x1 page - the layers
        // cost their BuildPage walk even though they copy no texels.
        using var file = DataFile.Read(new MemoryStream(WorldWithLightmaps([.. Enumerable.Repeat((0, 0), 255)], 1, 1, [(0, 255)])));

        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    [Fact]
    public void World_AcceptsPageWorkExactlyAtFourTimesArea()
    {
        // ReviewV7 F7-6: exactly 4 * 4 * 2 = 32 texels of work is still a page.
        using var file = DataFile.Read(new MemoryStream(WorldWithLightmaps([(4, 2), (4, 2), (4, 2), (4, 2)], 4, 2, [(0, 4)])));

        var page = Assert.Single(World.Read(file).Models[0].Lightmaps!.Pages);
        Assert.Equal((4, 2), (page.Width, page.Height));
    }

    [Fact]
    public void World_RejectsPageWorkOneOverFourTimesArea()
    {
        // ReviewV7 F7-6: one 1x1 layer more is 33 - over the limit.
        using var file = DataFile.Read(new MemoryStream(WorldWithLightmaps([(4, 2), (4, 2), (4, 2), (4, 2), (1, 1)], 4, 2, [(0, 4), (4, 1)])));

        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    // ReviewV12 F12-1: these passed the load and threw when the scene built its pages.
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 0)]
    public void World_RejectsAnEmptyLightmapRun(int first, int count)
    {
        using var file = DataFile.Read(new MemoryStream(WorldWithLightmaps([(4, 2)], 4, 2, [(first, count)])));

        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    [Theory]
    [InlineData(32, 1)]
    [InlineData(0, 0)]
    public void World_RejectsALightmapWithoutAPageOrASize(byte scale, byte page)
    {
        using var file = DataFile.Read(new MemoryStream(WorldWithLightmaps([(4, 2)], 4, 2, [(0, 1)], scale, page)));

        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    private static byte[] WorldWithLightmaps((int Width, int Height)[] maps, int pageWidth, int pageHeight, (int First, int Count)[] elements, byte scale = 32, byte page = 0)
    {
        var records = new List<byte>();
        var placements = new List<byte>();
        var offset = 0;
        foreach (var (width, height) in maps)
        {
            records.AddRange([(byte)width, (byte)height, .. BitConverter.GetBytes(offset)]);
            offset += width * height * 3;
            placements.AddRange([scale, 0, 0, page, (byte)(width / 2), (byte)(height / 2)]);
        }
        byte[] lightmaps = [.. Ints(0x100, 0x20, maps.Length, offset), .. records, .. new byte[offset]];
        var clusters = new List<byte>();
        clusters.AddRange(Shorts(0x200, 0x200));
        clusters.AddRange(Ints(pageWidth, pageHeight, elements.Length));
        foreach (var (first, count) in elements) { clusters.AddRange([.. Shorts(first), (byte)count]); }
        return DataFileBuilder.Build(
            true,
            TestNode.Dir(
                "BSPMODELS",
                1,
                TestNode.Dir(
                    "BSPMODEL",
                    0,
                    TestNode.Leaf("VERSION", [], userData0: BspModel.Version),
                    TestNode.Leaf("VERTICES", [], userData0: 0),
                    TestNode.Leaf("VERTEXINDICES", [], userData0: 0),
                    TestNode.Leaf("PLANES", [], userData0: 0),
                    TestNode.Leaf("MAPPINGS", [], userData0: 0),
                    TestNode.Leaf("FACES", [], userData0: 0, userData1: 0x200),
                    TestNode.Leaf("SURFACES", [], userData0: 0),
                    TestNode.Leaf("LIGHTMAPS2", lightmaps, userData0: maps.Length),
                    TestNode.Leaf("LIGHTMAPINFO2", [.. placements], userData0: maps.Length),
                    TestNode.Leaf("LIGHTMAPCLUSTERS2", [.. clusters], userData0: 1))),
            TestNode.Leaf("OBJECTATTRIBS", [], userData0: 0));
    }

    private static byte[] WorldWithPages(byte[] clusters, int count) =>
        DataFileBuilder.Build(
            true,
            TestNode.Dir(
                "BSPMODELS",
                1,
                TestNode.Dir(
                    "BSPMODEL",
                    0,
                    TestNode.Leaf("VERSION", [], userData0: BspModel.Version),
                    TestNode.Leaf("VERTICES", [], userData0: 0),
                    TestNode.Leaf("VERTEXINDICES", [], userData0: 0),
                    TestNode.Leaf("PLANES", [], userData0: 0),
                    TestNode.Leaf("MAPPINGS", [], userData0: 0),
                    TestNode.Leaf("FACES", [], userData0: 0, userData1: 0x200),
                    TestNode.Leaf("SURFACES", [], userData0: 0),
                    TestNode.Leaf("LIGHTMAPS2", Ints(0x100, 0x20, 0, 0), userData0: 0),
                    TestNode.Leaf("LIGHTMAPINFO2", [], userData0: 0),
                    TestNode.Leaf("LIGHTMAPCLUSTERS2", clusters, userData0: count))),
            TestNode.Leaf("OBJECTATTRIBS", [], userData0: 0));

    private static byte[] Ints(params int[] values) => [.. values.SelectMany(BitConverter.GetBytes)];

    private static byte[] Shorts(params int[] values) => [.. values.SelectMany(value => BitConverter.GetBytes((ushort)value))];
}
