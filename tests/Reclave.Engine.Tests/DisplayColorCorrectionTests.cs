using System.Text.Json;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class DisplayColorCorrectionTests
{
    [Fact]
    public void AFrameIsMadeAgainForAnotherSizeOrAnotherCountAskedFor()
    {
        // ReviewV9 R9-4: the count asked for, 6 here, stands even when the frame got another.
        Assert.False(DisplayColorCorrection.NeedsNewFrame(false, 640, 480, 6, 640, 480, 6));
        Assert.True(DisplayColorCorrection.NeedsNewFrame(true, 0, 0, -1, 640, 480, 0));
        Assert.True(DisplayColorCorrection.NeedsNewFrame(false, 640, 480, 6, 800, 600, 6));
        Assert.True(DisplayColorCorrection.NeedsNewFrame(false, 640, 480, 6, 640, 480, 4));
    }

    [Theory]
    [InlineData(0, 1.375f)]
    [InlineData(1, 1f)]
    [InlineData(2, .625f)]
    public void GammaRampMatchesNativeOriginalX86(int index, float gamma)
    {
        // RndrD3D8 100259B0 исполнен в отдельном настоящем x86-процессе;
        // вызов устройства перехватывает только итоговые 768 RGB значений.
        using var source = typeof(DisplayColorCorrectionTests).Assembly.GetManifestResourceStream("BrightnessRamp.json")!;
        using var document = JsonDocument.Parse(source);
        var expected = Fixture.NonEmpty(document.RootElement[index]).Select(v => v.GetUInt16()).ToArray();
        Assert.Equal(expected, DisplayColorCorrection.GammaRamp(gamma));
    }

    [Theory]
    [InlineData(1.375f)]
    [InlineData(1f)]
    [InlineData(.625f)]
    public void OverbrightDoublesTheRampAndSaturatesAt65280(float gamma)
    {
        // #31: vid_overbright 2 is the gain of all three channels (Enclave.exe 409A70 → global variable 1,
        // RndrD3D8 100259B0): the value before the cut doubles, so the cut one is twice or twice plus one.
        var single = DisplayColorCorrection.GammaRamp(gamma);
        var doubled = DisplayColorCorrection.GammaRamp(gamma, 2);
        for (var i = 0; i < 256; i++)
        {
            Assert.InRange(doubled[i], Math.Min(65280, 2 * single[i]), Math.Min(65280, (2 * single[i]) + 1));
        }

        Assert.Equal(65280, doubled[255]);
        Assert.True(doubled[64] > single[64]);
    }

    [Theory]
    [InlineData(1f, 1f)]
    [InlineData(1f, 2f)]
    [InlineData(1.375f, 2f)]
    public void TheRampTextureIsTheHighByteOfTheRampAndIdentityAtOne(float gamma, float scale)
    {
        // DisplayPS reads the texel of the channel's byte: output byte i = GammaRamp[i] >> 8, the same
        // values the pass drew before it moved to a single-sample target.
        var ramp = DisplayColorCorrection.GammaRamp(gamma, scale);
        var texels = DisplayColorCorrection.RampTexels(gamma, scale);
        Assert.Equal(256, texels.Length);
        for (var i = 0; i < 256; i++)
        {
            Assert.Equal(new Microsoft.Xna.Framework.Color(ramp[i] >> 8, ramp[i] >> 8, ramp[i] >> 8, 255), texels[i]);
            if (gamma == 1 && scale == 1) Assert.Equal(i, texels[i].R);
        }
    }

    [Fact]
    public void LinearOverbrightRampKeepsTheOriginalTruncation()
    {
        var ramp = DisplayColorCorrection.GammaRamp(1, 2);
        // i · float(1/255) · 255 · 2 · 256 (the float is a hair above 1/255), chopped: 64 → 32768,
        // 127 → 65024; from 128 on the cut.
        Assert.Equal((ushort)0, ramp[0]);
        Assert.Equal((ushort)32768, ramp[64]);
        Assert.Equal((ushort)65024, ramp[127]);
        Assert.Equal((ushort)65280, ramp[128]);
        Assert.Throws<ArgumentOutOfRangeException>(() => DisplayColorCorrection.GammaRamp(1, 0));
    }
}
