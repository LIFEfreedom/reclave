using Microsoft.Xna.Framework;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class SkyProjectionTests
{
    [Theory]
    [InlineData(20f, 4f / 3f)]
    [InlineData(35f, 16f / 9f)]
    [InlineData(75f, 4f / 3f)]
    [InlineData(90f, 16f / 9f)]
    [InlineData(120f, 1f)]
    public void SkySharesTheFrameProjectionFov(float fieldOfView, float aspectRatio)
    {
        var projection = Matrix.CreatePerspectiveFieldOfView(
            MathHelper.ToRadians(fieldOfView), aspectRatio, 1f, 1_000_000f);

        Assert.InRange(SkyRenderer.ProjectionFieldOfViewDegrees(projection), fieldOfView - 0.01f, fieldOfView + 0.01f);
    }

    [Fact]
    public void IdentityProjectionFallsBackToNinetyDegrees()
    {
        Assert.InRange(SkyRenderer.ProjectionFieldOfViewDegrees(Matrix.Identity), 89.99f, 90.01f);
    }
}
