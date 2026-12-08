using System.Numerics;
using Reclave.Engine.Physics;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The visibility box of an object (GW:100DAD90): its model's box in units of 8, the minimum down and
/// the maximum up, as the scene graph and the view link the object.
/// </summary>
public sealed class VisibilityBoxTests
{
    [Fact]
    public void BoundsGoOutToMultiplesOfEightAndBoundsOnThemStay()
    {
        // The magic barrier of The_Guardian (BSP 218): a quad 17.25 in front of its origin.
        var barrier = VisibilityBox.Of(new Box3(new Vector3(-64, -17.25f, -112), new Vector3(64, -17.25f, 112)));
        Assert.Equal(new Box3(new Vector3(-64, -24, -112), new Vector3(64, -16, 112)), barrier);

        var odd = VisibilityBox.Of(new Box3(new Vector3(0.5f, 7.9f, -0.1f), new Vector3(8.1f, 15.5f, 0)));
        Assert.Equal(new Box3(new Vector3(0, 0, -8), new Vector3(16, 16, 0)), odd);

        // fistp rounds half to even: −2.5 and 2.5 stay −2 and 2, so −16 and 16 are kept as they are.
        var exact = VisibilityBox.Of(new Box3(new Vector3(-16, -16, -1024), new Vector3(16, 16, 2048)));
        Assert.Equal(new Box3(new Vector3(-16, -16, -1024), new Vector3(16, 16, 2048)), exact);
    }

    [Fact]
    public void AnObjectHalfAUnitInFrontOfAClosedPortalIsSeen()
    {
        // Corridor: user portal 1 is the plane x = −100 between A (behind) and B, where the camera is.
        // Like fps_saver_gfx at user portal 1: the origin 17.25 behind the portal, the quad 0.5 in front.
        var model = TestBsp.Corridor(1).Models[0];
        var view = new PortalView(model);
        var eye = new Vector3(0, 0, 50);
        var camera = Matrix4x4.CreateLookAt(eye, eye - Vector3.UnitX, Vector3.UnitZ) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1, 1, 1000);
        view.SetState(1, false);
        view.Update(eye, camera);

        var origin = new Vector3(-117.25f, 0, 50);
        var physics = new Box3(origin - new Vector3(8), origin + new Vector3(8));
        var quad = new Box3(new Vector3(17.75f, -40, -40), new Vector3(17.75f, 40, 40));

        // The exact box reaches 0.5 past the plane, which the graph truncates to 0: only A, culled.
        Assert.False(view.Sees(Box3.Union(physics, new Box3(quad.Min + origin, quad.Max + origin))));

        var visibility = VisibilityBox.Of(quad);
        Assert.True(view.Sees(Box3.Union(physics, new Box3(visibility.Min + origin, visibility.Max + origin))));
    }
}
