using System.Numerics;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class PortalClippingTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1e-8f)]
    [InlineData(1e-7f)]
    public void RoundedDuplicateVerticesDoNotHideTheNextPortal(float roundoff)
    {
        // При пересечении с нижней границей экрана возникает крошечное обратное ребро.
        List<Vector2> window = [new(-1, -1), new(0, -1), new(-roundoff, -1), new(1, -1), new(1, 1), new(-1, 1)];
        List<Vector2> portal = [new(-.5f, -.5f), new(.5f, -.5f), new(.5f, .5f), new(-.5f, .5f)];

        Assert.Equal(portal, PortalView.Intersect(portal, window));
    }

    [Fact]
    public void RealWindowEdgeStillClipsTheNextPortal()
    {
        List<Vector2> window = [new(0, -1), new(1, -1), new(1, 1), new(0, 1)];
        List<Vector2> portal = [new(-.5f, -.5f), new(.5f, -.5f), new(.5f, .5f), new(-.5f, .5f)];

        var clipped = PortalView.Intersect(portal, window);

        Assert.Equal(4, clipped.Count);
        Assert.All(clipped, point => Assert.InRange(point.X, 0, .5f));
        Assert.Equal(2, clipped.Count(point => point.X == 0));
    }
}
