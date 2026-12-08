using Microsoft.Xna.Framework;
using Reclave.Engine.Client;
using Reclave.Formats.Surfaces;
using Reclave.Rendering;
using Xunit;
using Compare = Reclave.Formats.Surfaces.CompareFunction;

namespace Reclave.Engine.Tests;

/// <summary>
/// #31: a model's surfaces run by its animation state (MXR.dll 10069C60, 10031860): CONTROLLER 0 takes
/// time0 and anim0, any other time1 and anim1; anim picks the sequence, clamped to the ones there are.
/// </summary>
public sealed class SurfaceClockTests
{
    private const uint Red = 0xFFFF0000, Green = 0xFF00FF00, Blue = 0xFF0000FF, White = 0xFFFFFFFF;

    [Fact]
    public void ControllerZeroRunsTimeZeroAndAnimZero()
    {
        var material = Material(controller: 0);
        // Sequence 1 at 0 s: its first frame.
        Assert.Equal(Blue, Color(material, new SurfaceClock(0, 5, 1, 0)));
        // Sequence 0 past its end: the last frame holds.
        Assert.Equal(Green, Color(material, new SurfaceClock(5, 0, 0, 1)));
        Assert.Equal(Red, Color(material, new SurfaceClock(0, 5, 0, 1)));
    }

    [Fact]
    public void AnotherControllerRunsTimeOneAndAnimOne()
    {
        var material = Material(controller: 1);
        Assert.Equal(White, Color(material, new SurfaceClock(0, 5, 0, 1)));
        Assert.Equal(Red, Color(material, new SurfaceClock(5, 0, 1, 0)));
    }

    [Fact]
    public void AnimPastTheSequencesIsTheLastOneAndANegativeOneTheFirst()
    {
        var material = Material(controller: 0);
        Assert.Equal(Blue, Color(material, new SurfaceClock(0, 0, 7, 0)));
        Assert.Equal(Red, Color(material, new SurfaceClock(0, 0, -3, 0)));
    }

    [Fact]
    public void TheViewClockIsSequenceZeroAtTheViewTime()
    {
        var material = Material(controller: 1);
        Assert.Equal(Green, Color(material, SurfaceClock.Of(1.5f)));
        Assert.Equal(Color(material, SurfaceClock.Of(0.25f)), ToArgb(material.Passes(0.25f, Vector2.One)[0].Color));
        var state = new ModelAnimation { Time0 = 1, Time1 = 2, Anim0 = 3, Anim1 = 4 };
        Assert.Equal(new SurfaceClock(1, 2, 3, 4), SurfaceClock.Of(state));
    }

    [Fact]
    public void TheWorldRunsByTheGameTimeWithItsWordsAndNoTimeOne()
    {
        var core = default(ObjectCore);
        core.Anim0 = 2;
        core.Anim1 = 5;
        var state = Reclave.Game.Client.WorldSpawnClient.State(core, 12.5f);
        Assert.Equal(new SurfaceClock(12.5f, 0, 2, 5), SurfaceClock.Of(state));
        // A CONTROLLER surface of the world holds its first frame: time1 is 0.
        Assert.Equal(Red, Color(Material(controller: 1), SurfaceClock.Of(state) with { Anim1 = 0 }));
    }

    [Fact]
    public void TheSkyRunsByTheWorldskysAgeWithItsBitsAsAnimZero()
    {
        var core = default(ObjectCore);
        core.Anim0 = 3;
        core.Anim1 = 9;
        var state = Reclave.Game.Client.WorldSkyClient.SkyState(core, 7.25f);
        Assert.Equal(new SurfaceClock(7.25f, 0, 3, 0), SurfaceClock.Of(state));
    }

    [Fact]
    public void ACharactersFirstModelHoldsTheFirstFrameAndTheOthersRunByItsOwnTick()
    {
        // 1015BB40: MODEL0 takes cd+1820 (0 but for Durzu), MODEL1/2 the own tick · 0.05, no fraction.
        Assert.Equal(new SurfaceClock(0, 0, 0, 0), SurfaceClock.Of(Reclave.Game.Client.CharacterClient.SurfaceState(0, 400, default)));
        Assert.Equal(new SurfaceClock(20, 0, 0, 0), SurfaceClock.Of(Reclave.Game.Client.CharacterClient.SurfaceState(1, 400, default)));
        Assert.Equal(new SurfaceClock(20, 0, 0, 0), SurfaceClock.Of(Reclave.Game.Client.CharacterClient.SurfaceState(2, 400, default)));
        Assert.Equal(Red, Color(Material(controller: 0), SurfaceClock.Of(Reclave.Game.Client.CharacterClient.SurfaceState(0, 400, default))));
    }

    private static uint Color(SurfaceMaterial material, SurfaceClock clock) => ToArgb(material.Passes(clock, Vector2.One)[0].Color);

    private static uint ToArgb(Vector4 color) =>
        ((uint)MathF.Round(color.W * 255) << 24) | ((uint)MathF.Round(color.X * 255) << 16) | ((uint)MathF.Round(color.Y * 255) << 8) | (uint)MathF.Round(color.Z * 255);

    // Two sequences of two one-second frames: red → green and blue → white; no repeat, the last frame holds.
    private static SurfaceMaterial Material(uint controller) => new(new Surface("clock", SurfaceFlags.None, "", controller, 0, 0, 16, 0, 0, 0,
        [Sequence(Red, Green), Sequence(Blue, White)], new Dictionary<string, string>(), null), null!, null!, new MaterialStateCache());

    private static SurfaceSequence Sequence(uint first, uint second) => new(0, 0, 0, 0, [Frame(first), Frame(second)]);

    private static SurfaceKeyFrame Frame(uint color) => new(1, default, "", 0, 0, 0, [], [], MediumDescription.DefaultAir,
        [new SurfaceLayer("$LIGHTMAP", LayerFlags.None, LayerMapping.TexCoord, RasterMode.Replace, color, 0, 0, TextureEnvironment.Mul,
            Compare.LessEqual, Compare.None, 0, [])]);
}
