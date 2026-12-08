using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Reclave.Formats.Surfaces;
using Reclave.Rendering;
using Xunit;
using Compare = Reclave.Formats.Surfaces.CompareFunction;

namespace Reclave.Engine.Tests;

public sealed class SurfaceStateTests
{
    [Theory]
    [InlineData(Compare.None)]
    [InlineData(Compare.Never)]
    [InlineData(Compare.Less)]
    [InlineData(Compare.Equal)]
    [InlineData(Compare.LessEqual)]
    [InlineData(Compare.Greater)]
    [InlineData(Compare.NotEqual)]
    [InlineData(Compare.GreaterEqual)]
    [InlineData(Compare.Always)]
    public void AlphaComparisonKeepsItsFunctionAndZeroThreshold(Compare function)
    {
        var layer = Layer(LayerFlags.AlphaCompare) with { AlphaFunction = function };
        var pass = Material(layer).Passes(0, Vector2.One)[0];
        Assert.Equal(function, pass.AlphaFunction);
        Assert.Equal(0, pass.AlphaReference);
    }

    [Fact]
    public void DisabledAlphaComparisonAcceptsEveryAlpha()
    {
        var layer = Layer(LayerFlags.None) with { AlphaFunction = Compare.Never, AlphaReference = 255 };
        Assert.Equal(Compare.Always, Material(layer).Passes(0, Vector2.One)[0].AlphaFunction);
    }

    [Fact]
    public void AlphaThresholdUsesAByteWhileItsComparisonChangesAtTheKeyframe()
    {
        var layer = Layer(LayerFlags.AlphaCompare) with { AlphaFunction = Compare.Equal, AlphaReference = 128 };
        var material = Material(layer, layer with { AlphaFunction = Compare.Greater, AlphaReference = 255 });
        var before = material.Passes(0.5f, Vector2.One)[0];
        Assert.Equal(191 / 255f, before.AlphaReference);
        Assert.Equal(Compare.Equal, before.AlphaFunction);
        var after = material.Passes(1.1f, Vector2.One)[0];
        Assert.Equal(1, after.AlphaReference);
        Assert.Equal(Compare.Greater, after.AlphaFunction);
    }

    [Theory]
    [InlineData(0, 255, 0.5f, 127)]
    [InlineData(255, 0, 0.5f, 127)]
    [InlineData(128, 255, 0.5f, 191)]
    [InlineData(255, 128, 0.5f, 191)]
    [InlineData(0, 255, 1f, 254)]
    [InlineData(255, 0, 1f, 0)]
    [InlineData(128, 128, 0.137f, 128)]
    public void AlphaThresholdInterpolationKeepsOriginalByteRounding(int from, int to, float blend, int expected)
    {
        Assert.Equal(expected, SurfaceMaterial.InterpolateAlphaReference(from, to, blend));
    }

    [Theory]
    [InlineData(LayerFlags.None, ColorWriteChannels.All)]
    [InlineData(LayerFlags.NoColorWrite, ColorWriteChannels.Alpha)]
    [InlineData(LayerFlags.NoAlphaWrite, ColorWriteChannels.Red | ColorWriteChannels.Green | ColorWriteChannels.Blue)]
    [InlineData(LayerFlags.NoColorWrite | LayerFlags.NoAlphaWrite, ColorWriteChannels.None)]
    public void ColorAndAlphaWriteMasksAreIndependentIncludingFading(LayerFlags flags, ColorWriteChannels channels)
    {
        var pass = Material(Layer(flags)).Passes(0, Vector2.One)[0];
        Assert.Equal(channels, pass.Blend.ColorWriteChannels);
        Assert.Equal(channels, pass.FadeBlend!.ColorWriteChannels);
    }

    private static SurfaceLayer Layer(LayerFlags flags) => new("$LIGHTMAP", flags, LayerMapping.TexCoord,
        RasterMode.Replace, uint.MaxValue, 0, 0, TextureEnvironment.Mul, Compare.LessEqual, Compare.None, 0, []);

    private static SurfaceMaterial Material(params SurfaceLayer[] layers) => new(new Surface("states", SurfaceFlags.None,
        "", 0, 0, 0, 16, 0, 0, 0,
        [new SurfaceSequence(0, 0, 0, 0, layers.Select(layer => new SurfaceKeyFrame(1, default, "", 0, 0, 0,
            [], [], MediumDescription.DefaultAir, [layer])).ToArray())], new Dictionary<string, string>(), null), null!, null!, new MaterialStateCache());

    [Fact]
    public void SameStatesAreSharedAndDisposedWithTheirCache()
    {
        using var states = new MaterialStateCache();
        var layer = Layer(LayerFlags.AlphaCompare);
        Assert.Same(states.GetBlendState(layer), states.GetBlendState(layer));
        Assert.Same(states.GetBlendState(layer), states.GetBlendState(Layer(LayerFlags.AlphaCompare)));
        Assert.Same(states.DepthState(layer), states.DepthState(layer));

        var masked = Layer(LayerFlags.NoColorWrite);
        Assert.Same(states.GetBlendState(masked), states.GetBlendState(masked));
        Assert.NotSame(states.GetBlendState(layer), states.GetBlendState(masked));

        var blend = states.GetBlendState(masked);
        var depth = states.DepthState(layer);
        states.Dispose();
        Assert.True(blend.IsDisposed);
        Assert.True(depth.IsDisposed);
        Assert.False(BlendState.Opaque.IsDisposed);
        states.Dispose();
        Assert.Throws<ObjectDisposedException>(() => states.GetBlendState(layer));
        Assert.Throws<ObjectDisposedException>(() => states.DepthState(layer));
    }
}
