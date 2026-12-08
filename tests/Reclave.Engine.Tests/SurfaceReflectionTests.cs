using System.Numerics;
using Reclave.Rendering;
using Reclave.Formats.Surfaces;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class SurfaceReflectionTests
{
    [Theory]
    [InlineData("nv20_rmbm2d")]
    [InlineData("nv20_transform")]
    [InlineData("$REFLECTIONMAP")]
    [InlineData("$REFRACTIONMAP")]
    public void UnavailableMapOrProgramKeepsAnAvailableFallback(string unavailable)
    {
        var layer = new SurfaceLayer("$LIGHTMAP", LayerFlags.None, LayerMapping.TexCoord, RasterMode.Replace,
            uint.MaxValue, 0, 0, TextureEnvironment.Mul, CompareFunction.LessEqual, CompareFunction.None, 0, []);
        Surface Version(SurfaceLayer value, Surface? next = null) => new("fallback", SurfaceFlags.None, "", 0, 0, 0, 16, 0, 0, 0,
            [new SurfaceSequence(0, 0, 0, 0, [new SurfaceKeyFrame(1, default, "", 0, 0, 0, [], [], MediumDescription.DefaultAir, [value])])],
            new Dictionary<string, string>(), next);
        var fallback = Version(layer);
        var advanced = unavailable.StartsWith('$') ? layer with { Texture = unavailable }
            : layer with { Operations = [new LayerOperation(0, 0, 7, unavailable, [])] };
        var material = new SurfaceMaterial(Version(advanced, fallback), null!, null!, new MaterialStateCache());
        Assert.Same(fallback, material.Surface);
    }

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(1f, 127)]
    [InlineData(2f, 254)]
    [InlineData(2.8f, 255)]
    [InlineData(0.5f, 64)]
    [InlineData(0.25f, 32)]
    [InlineData(0.3f, 38)]
    [InlineData(-1f, 129)]
    [InlineData(-0.5f, 192)]
    [InlineData(100f, 255)]
    public void FresnelConstantsMatchOriginalX86RoundingAndBytePacking(float coefficient, int channel)
    {
        Assert.Equal(channel / 255f, SurfaceMaterial.FresnelConstant(coefficient));
    }

    [Theory]
    [InlineData("$REFLECTIONMAP")]
    [InlineData("$REFRACTIONMAP")]
    public void LiveMapAliasWithoutFallbackDrawsNothingInsteadOfSubstituting(string alias)
    {
        // Живые карты сцены не подменяются скриншотом или белой текстурой (#78):
        // версия с одним алиасом недоступна, и рисовать нечего.
        var layer = new SurfaceLayer(alias, LayerFlags.None, LayerMapping.TexCoord, RasterMode.Replace,
            uint.MaxValue, 0, 0, TextureEnvironment.Mul, CompareFunction.LessEqual, CompareFunction.None, 0, []);
        var surface = new Surface("live", SurfaceFlags.None, "", 0, 0, 0, 16, 0, 0, 0,
            [new SurfaceSequence(0, 0, 0, 0, [new SurfaceKeyFrame(1, default, "", 0, 0, 0, [], [], MediumDescription.DefaultAir, [layer])])],
            new Dictionary<string, string>(), null);
        var material = new SurfaceMaterial(surface, null!, null!, new MaterialStateCache());
        Assert.True(material.Passes(0, Vector2.One).IsEmpty);
    }
}
