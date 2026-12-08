using Reclave.Formats.Surfaces;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class SurfaceTests
{
    [Fact]
    public void ReadAll_DecodesLayersOperationsKeysAndVersions()
    {
        var fallback = SurfaceBuilder.Surface("WATER", SurfaceFlags.Transparent, [[new TestLayer("WATER_SIMPLE", RasterMode: RasterMode.AlphaBlend)]]);
        byte[] data =
        [
            .. SurfaceBuilder.Surface(
                "WALL",
                SurfaceFlags.Lighting,
                [[new TestLayer("WALL_TEX"), new TestLayer("WALL_DETAIL", LayerFlags.NoZWrite, RasterMode.Mul2, 0x80FFFFFF, ("Scale", [4, 4]))]],
                new Dictionary<string, string> { ["OGR_NAME"] = "Test" }),
            .. SurfaceBuilder.Surface("WATER", SurfaceFlags.Transparent | SurfaceFlags.Sky, [[new TestLayer("Z_WHITE")], [new TestLayer("WATERBUMP")]], next: fallback),
        ];

        var surfaces = SurfaceBinary.ReadAll(data, 2);

        var wall = surfaces[0];
        Assert.Equal(("WALL", SurfaceFlags.Lighting | SurfaceFlags.Keys), (wall.Name, wall.Flags));
        Assert.Equal("Test", wall.Keys["ogr_name"]);
        var layers = Assert.Single(Assert.Single(wall.Sequences).KeyFrames).Layers;
        Assert.Equal(["WALL_TEX", "WALL_DETAIL"], layers.Select(layer => layer.Texture));
        var detail = layers[1];
        Assert.Equal((LayerFlags.NoZWrite, RasterMode.Mul2, 0x80FFFFFFu), (detail.Flags, detail.RasterMode, detail.Color));
        Assert.Equal((CompareFunction.LessEqual, CompareFunction.GreaterEqual, 128), (detail.DepthFunction, detail.AlphaFunction, detail.AlphaReference));
        var scale = Assert.Single(detail.Operations);
        Assert.Equal("Scale", scale.Name);
        Assert.Equal([4f, 4f], scale.Parameters);

        var water = surfaces[1];
        Assert.Equal(2, water.Sequences[0].KeyFrames.Count);
        Assert.Equal(["WATER", "WATER"], water.Versions().Select(version => version.Name));
        Assert.Equal(RasterMode.AlphaBlend, water.Next!.Sequences[0].KeyFrames[0].Layers[0].RasterMode);
    }

    [Fact]
    public void VersionSelectionHonoursCapabilitiesAndExactOptions()
    {
        var bloodOff = Version(24, 1);
        var bloodOn = Version(16, 1, bloodOff);
        Assert.Same(bloodOn, bloodOn.SelectVersion(16, 1));
        Assert.Same(bloodOff, bloodOn.SelectVersion(24, 1));
        Assert.Same(bloodOn, bloodOn.SelectVersion(24, 0));
    }

    [Fact]
    public void VersionSelectionCountsOnlyEightBitsAndKeepsFirstTie()
    {
        var high = Version(256, 0);
        var first = Version(1, 0, high);
        Assert.Same(high, first.SelectVersion(0, 0));
        var tie = Version(1, 0, Version(2, 0));
        Assert.Same(tie, tie.SelectVersion(16, 0));
    }

    private static Surface Version(int options, int requirements, Surface? next = null) =>
        new("VERSION", SurfaceFlags.None, "", 0, 0, 0, options, requirements, 0, 0, [], new Dictionary<string, string>(), next);

    [Fact]
    public void MissingResourceKeepsTheNextCompatibleMaterialVersion()
    {
        var fallback = Version(16, 1);
        var cube = Version(16, 17, fallback);
        var water = Version(16, 33, cube);
        Assert.Same(water, water.SelectVersion(16, 49));
        Assert.Same(cube, water.SelectVersion(16, 49, version => version != water));
        Assert.Same(fallback, water.SelectVersion(16, 49, version => version == fallback));
        Assert.Same(fallback, water.SelectVersion(16, 1));
    }

    [Fact]
    public void ReadAll_RejectsLeftoverBytes()
    {
        byte[] data = [.. SurfaceBuilder.Surface("WALL", SurfaceFlags.None, [[new TestLayer("WALL_TEX")]]), 0];

        Assert.Throws<InvalidDataException>(() => SurfaceBinary.ReadAll(data, 1));
    }

    [Fact]
    public void ReadAll_RejectsAnUnknownVersion()
    {
        var data = SurfaceBuilder.Surface("WALL", SurfaceFlags.None, [[new TestLayer("WALL_TEX")]]);
        data[0] = 0x03;

        Assert.Throws<InvalidDataException>(() => SurfaceBinary.ReadAll(data, 1));
    }

    [Fact]
    public void ReadAll_RejectsAChainPast64()
    {
        var chained = SurfaceBuilder.Surface("CHAIN", SurfaceFlags.Chain, [[new TestLayer("WALL_TEX")]]);
        var terminal = SurfaceBuilder.Surface("END", SurfaceFlags.None, [[new TestLayer("WALL_TEX")]]);
        var data = new List<byte>(chained.Length * 10_000);
        for (var i = 0; i < 9_999; i++)
        {
            data.AddRange(chained);
        }

        data.AddRange(terminal);

        Assert.Throws<InvalidDataException>(() => SurfaceBinary.ReadAll([.. data], 1));
    }
}
