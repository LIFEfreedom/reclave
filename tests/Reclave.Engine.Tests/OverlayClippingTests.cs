using System.Numerics;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class OverlayClippingTests
{
    [Fact]
    public void CroppingGlyphPreservesItsTextureCoordinatesInsteadOfStretchingTheRemainder()
    {
        var rectangle = new Vector4(10, 20, 100, 80); var uv = new Vector4(0.1f, 0.2f, 0.9f, 1);
        Assert.True(OverlayRenderer.ClipQuad(ref rectangle, ref uv, new Vector4(35, 40, 50, 40)));
        Assert.Equal(new Vector4(35, 40, 50, 40), rectangle);
        Assert.Equal(0.3f, uv.X, 6); Assert.Equal(0.4f, uv.Y, 6); Assert.Equal(0.7f, uv.Z, 6); Assert.Equal(0.8f, uv.W, 6);
    }

    [Fact]
    public void ImageSourceUsesPixelCoordinatesAndCanBeCroppedOnEachSide()
    {
        var rectangle = new Vector4(0, 0, 640, 480); var source = new Vector4(0, 0, 1024, 512);
        Assert.True(OverlayRenderer.ClipQuad(ref rectangle, ref source, new Vector4(160, 120, 320, 240)));
        Assert.Equal(new Vector4(256, 128, 768, 384), source);
        Assert.Equal(new Vector4(160, 120, 320, 240), rectangle);
    }

    [Fact]
    public void ReversedTextureCoordinatesStayReversedAfterClipping()
    {
        var rectangle = new Vector4(0, 0, 100, 100); var source = new Vector4(1, 1, 0, 0);
        Assert.True(OverlayRenderer.ClipQuad(ref rectangle, ref source, new Vector4(25, 25, 50, 50)));
        Assert.Equal(new Vector4(0.75f, 0.75f, 0.25f, 0.25f), source);
    }

    [Fact]
    public void FullyClippedQuadDoesNotLeavePreviousGeometryForTheNextDraw()
    {
        var rectangle = new Vector4(30, 20, 10, 10); var source = new Vector4(0, 0, 1, 1);
        Assert.False(OverlayRenderer.ClipQuad(ref rectangle, ref source, new Vector4(0, 0, 30, 20)));
        Assert.True(OverlayRenderer.ClipQuad(ref rectangle, ref source, null));
        rectangle.Z = 0; Assert.False(OverlayRenderer.ClipQuad(ref rectangle, ref source, null));
    }
}
