using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class VideoLayoutTests
{
    [Theory]
    [InlineData(640, 360, 1280, 720, 0, 0, 0, 640, 480)]
    [InlineData(640, 360, 640, 480, 0, 0, 48, 640, 360)]
    [InlineData(640, 480, 1280, 720, 0, 80, 0, 480, 480)]
    [InlineData(320, 640, 1280, 720, 0, 230, 0, 180, 480)]
    [InlineData(640, 360, 1280, 720, 0.2f, 32, 24, 576, 432)]
    [InlineData(640, 360, 640, 480, 0.2f, 64, 76.8f, 512, 288)]
    public void ActualPixelsKeepMovieAspectAndOriginalBorderPlacement(int width, int height, int viewportWidth, int viewportHeight,
        float border, float x, float y, float w, float h)
    {
        var box = VideoLayout.Fit(width, height, viewportWidth, viewportHeight, border);
        Assert.Equal(x, box.X, 3); Assert.Equal(y, box.Y, 3);
        Assert.Equal(w, box.Z, 3); Assert.Equal(h, box.W, 3);
        var physicalWidth = box.Z * viewportWidth / 640;
        var physicalHeight = box.W * viewportHeight / 480;
        Assert.Equal((float)width / height, physicalWidth / physicalHeight, 5);
    }
}
