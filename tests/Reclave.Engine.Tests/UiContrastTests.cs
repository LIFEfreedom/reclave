using System.Numerics;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class UiContrastTests
{
    [Fact]
    public void BoostContrastKeepsBlackWhiteAndMidGray()
    {
        Assert.Equal(0xFF000000u, OverlayRenderer.BoostContrast(0xFF000000));
        Assert.Equal(0xFFFFFFFFu, OverlayRenderer.BoostContrast(0xFFFFFFFF));
        Assert.Equal(0xFF808080u, OverlayRenderer.BoostContrast(0xFF808080));
    }

    [Fact]
    public void BoostContrastSpreadsChannelsByFiftyPercent()
    {
        // 0xC0 (192) -> 224, 0x40 (64) -> 32, 0x00 -> 0.
        Assert.Equal(0xFFE02000u, OverlayRenderer.BoostContrast(0xFFC04000));
    }

    [Theory]
    [InlineData(0xC0000000u)]
    [InlineData(0x80000000u)]
    [InlineData(0x40000000u)]
    [InlineData(0xFF10100Du)]
    public void AWholeScreenRectangleKeepsItsColor(uint color)
    {
        // Review V8 R8-1, R8-2: the pause dim 0xC0 must not turn opaque, and a fade must
        // reach black with the sound, not a third of the way sooner.
        Assert.Equal(color, OverlayRenderer.RectangleColor(new Vector4(0, 0, 640, 480), color));
    }

    [Theory]
    [InlineData(40, 56, 270, 194)]
    [InlineData(0, 0, 640, 479)]
    [InlineData(0, 1, 640, 479)]
    [InlineData(1, 0, 639, 480)]
    [InlineData(0, 0, 639, 480)]
    public void AnyOtherRectangleIsBoosted(float x, float y, float width, float height)
    {
        Assert.Equal(0xA8000000u, OverlayRenderer.RectangleColor(new Vector4(x, y, width, height), 0x70000000));
    }

    [Fact]
    public void BoostContrastMakesTranslucentUiDenserButKeepsZeroAlpha()
    {
        Assert.Equal(0xC0FFFFFFu, OverlayRenderer.BoostContrast(0x80FFFFFF));
        Assert.Equal(0x00FFFFFFu, OverlayRenderer.BoostContrast(0x00FFFFFF));
        Assert.Equal(0xFFFFFFFFu, OverlayRenderer.BoostContrast(0xFEFFFFFF));
    }
}
