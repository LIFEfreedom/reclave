using Microsoft.Xna.Framework;
using Reclave.Formats.Surfaces;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class SurfaceWaveTests
{
    [Fact]
    public void DefaultsInheritPeriodsAndZeroPeriodDisablesOnlyItsDerivative()
    {
        var defaults = SurfaceWave.From(Op(), null, 0, 0);
        Assert.Equal(32, defaults.Amplitude);
        Assert.Equal((float)Math.Tau, defaults.AngularSpeed);
        Assert.Equal(new Vector3(1f / 64), defaults.InversePeriods);
        var inherited = SurfaceWave.From(Op(3, 2, 128), null, 0, 0);
        Assert.Equal(new Vector3(1f / 128), inherited.InversePeriods);
        var zero = SurfaceWave.From(Op(3, 2, 128, 0), null, 0, 0);
        Assert.Equal(new Vector3(1f / 128, 0, 0), zero.InversePeriods);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(7)]
    public void ComponentMaskRestrictsDisplacementAlongInputNormal(int mask)
    {
        var vertex = Vertex(Vector3.Zero, Vector3.Normalize(Vector3.One));
        var wave = SurfaceWave.From(Op(8, 1, 0, 0, 0) with { Components = mask }, null, 0, 0.25f);
        var actual = wave.Apply(vertex);
        Assert.Equal((mask & 1) != 0 ? 8 * vertex.Normal.X : 0, actual.Position.X, 6);
        Assert.Equal((mask & 2) != 0 ? 8 * vertex.Normal.Y : 0, actual.Position.Y, 6);
        Assert.Equal((mask & 4) != 0 ? 8 * vertex.Normal.Z : 0, actual.Position.Z, 6);
    }

    [Fact]
    public void OriginalNormalCorrectionAlsoRunsWhenPositionMaskIsEmpty()
    {
        var vertex = Vertex(Vector3.Zero, Vector3.UnitZ);
        var actual = SurfaceWave.From(Op() with { Components = 0 }, null, 0, 0).Apply(vertex);
        Assert.Equal(vertex.Position, actual.Position);
        var expected = Vector3.Normalize(new Vector3(-1, -1, 1));
        Assert.InRange(Vector3.Distance(expected, actual.Normal), 0, 1e-7f);
    }

    [Fact]
    public void OriginalX86SampleUsesRoundedTableIndexForPositionAndNormal()
    {
        // MXR.dll 10029BC0, FPU 0x027F, исходная вершина (0,0,0), нормаль (0,0,1).
        var actual = SurfaceWave.From(Op(), null, 0, 0.137f).Apply(Vertex(Vector3.Zero, Vector3.UnitZ));
        Assert.Equal(new Vector3(0, 0, 24.2662353515625f), actual.Position);
        Assert.InRange(Vector3.Distance(new Vector3(-0.3991271853f, -0.3991271853f, 0.8254665136f), actual.Normal), 0, 1e-7f);
    }

    [Fact]
    public void ZeroAmplitudePreservesVertexAttributesAndZeroNormalStaysFinite()
    {
        var vertex = new LayerVertex(new Vector3(3, 5, 7), Vector3.UnitY, new Vector2(9, 11), new Vector2(0.2f), Color.Red, Color.Blue);
        var wave = SurfaceWave.From(Op(0), null, 0, 19.75f);
        Assert.Equal(vertex, wave.Apply(vertex));
        var zero = new LayerVertex(vertex.Position, Vector3.Zero, vertex.Texel, vertex.Lightmap, vertex.Color, vertex.Specular);
        Assert.Equal(zero, SurfaceWave.From(Op(), null, 0, 0.137f).Apply(zero));
    }

    [Fact]
    public void TimeWrapIs20000SecondsAndEachDrawStartsFromSource()
    {
        var vertex = Vertex(new Vector3(13.25f, -7.5f, 4.125f), Vector3.UnitZ);
        var wave = SurfaceWave.From(Op(), null, 0, 0.125f);
        Assert.Equal(wave.Apply(vertex), (wave with { Time = 20000.125f }).Apply(vertex));
        Assert.Equal(wave.Apply(vertex), wave.Apply(vertex));
        Assert.NotEqual(wave.Apply(vertex), wave.Apply(wave.Apply(vertex)));
    }

    [Fact]
    public void X87IndexOverflowUsesIntegerIndefiniteInsteadOfSaturation()
    {
        var vertex = Vertex(Vector3.Zero, Vector3.UnitZ);
        var wave = SurfaceWave.From(Op(-12, 2, 0, 0, 0), null, 0, 19999.875f);
        Assert.Equal(vertex, wave.Apply(vertex));
    }

    [Fact]
    public void KeyframeInterpolationAndPassBoundariesKeepTheirOwnWave()
    {
        var surface = Surface([Frame(2, [Layer([Op(2, 0, 32)]), Layer([])]), Frame(2, [Layer([Op(10, 0, 32)]), Layer([])])]);
        var material = new SurfaceMaterial(surface, null!, null!, new MaterialStateCache());
        var passes = material.Passes(1, Vector2.One);
        Assert.Equal(2, passes.Length);
        Assert.Equal(6, passes[0].Waves.Span[0].Amplitude);
        Assert.True(passes[1].Waves.IsEmpty);
        Assert.Equal(2, material.Passes(0, Vector2.One)[0].Waves.Span[0].Amplitude);
    }

    [Fact]
    public void GroupedLayersKeepWaveOrderAndKindsAreRespected()
    {
        var surface = Surface([Frame(1, [Layer([Op(2)], LayerFlags.Group), Layer([Op(3), Op(99) with { Kind = 1 }])])]);
        var material = new SurfaceMaterial(surface, null!, null!, new MaterialStateCache());
        var passes = material.Passes(0, Vector2.One);
        Assert.Equal(1, passes.Length);
        Assert.Equal(2, passes[0].Waves.Length);
        Assert.Equal(2, passes[0].Waves.Span[0].Amplitude);
        Assert.Equal(3, passes[0].Waves.Span[1].Amplitude);
        Assert.Equal(5, material.WavePadding);
    }

    [Fact]
    public void CullingPaddingCoversNegativeAmplitudeAndEveryOptionsVersionAndKeyframe()
    {
        var next = Surface([Frame(1, [Layer([Op(-15)])])]);
        var surface = Surface([Frame(1, [Layer([Op(2)])]), Frame(1, [Layer([Op(9)])])], next);
        Assert.Equal(15, SurfaceWave.Padding(surface));
        Assert.Equal(0, SurfaceWave.Padding(Surface([Frame(1, [Layer([Op(100) with { Components = 0 }])])])));
        Assert.Equal(0, SurfaceWave.Padding(Surface([Frame(1, [Layer([Op(100) with { Kind = 1 }])])])));
    }

    private static LayerVertex Vertex(Vector3 position, Vector3 normal) => new(position, normal, Vector2.Zero, Vector2.Zero, Color.White);
    private static LayerOperation Op(params float[] parameters) => new(0, 0, 7, "Wave", parameters);
    private static SurfaceLayer Layer(LayerOperation[] operations, LayerFlags flags = LayerFlags.None) =>
        new("$LIGHTMAP", flags, LayerMapping.TexCoord, RasterMode.Replace, uint.MaxValue, 0, 0, TextureEnvironment.Mul,
            CompareFunction.LessEqual, CompareFunction.None, 0, operations);
    private static SurfaceKeyFrame Frame(float duration, SurfaceLayer[] layers) => new(duration, default, "", 0, 0, 0, [], [], MediumDescription.DefaultAir, layers);
    private static Surface Surface(SurfaceKeyFrame[] frames, Surface? next = null) =>
        new("wave-test", SurfaceFlags.None, "", 0, 0, 0, 0x10, 0, 0, 0, [new SurfaceSequence(0, 0, 0, 0, frames)], new Dictionary<string, string>(), next);
}
