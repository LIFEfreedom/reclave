using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Formats.Models;
using Reclave.Formats.Surfaces;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>Queries of the BSP model (analysis/engine/collision.md) on a synthetic room.</summary>
public class CollisionTests
{
    private const MediumFlags Solid = MediumFlags.Solid | MediumFlags.PhysSolid | MediumFlags.Glass;

    private static readonly OrientedBox UnitBox = new(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(10));

    [Fact]
    public void MediaAreAirInsideAndSolidBehindTheWalls()
    {
        var room = new BspCollision(TestBsp.Room());
        var at = ModelTransform.Identity;
        Assert.Equal(MediumFlags.Air | MediumFlags.Visible | MediumFlags.Navigation, room.GetMediumFlags(at, new Vector3(0, 0, 50)));
        Assert.Equal(MediumFlags.Solid, room.GetMediumFlags(at, new Vector3(0, 0, -50)));
        Assert.Equal(0.001f, room.GetMedium(at, new Vector3(0, 0, 50)).Density);
        Assert.Equal(MediumDescription.SolidSpace, room.GetMedium(at, new Vector3(500, 0, 50)));
        Assert.Equal(MediumFlags.Solid | MediumFlags.Air | MediumFlags.Visible | MediumFlags.Navigation, room.GetCombinedMediumFlags(at, new Box3(new Vector3(-5, -5, -5), new Vector3(5, 5, 5))));

        // The engine truncates distances: 0.5 below the floor is not yet "a unit behind".
        Assert.Equal(MediumFlags.Air | MediumFlags.Visible | MediumFlags.Navigation, room.GetCombinedMediumFlags(at, new Box3(new Vector3(-5, -5, -0.5f), new Vector3(5, 5, 5))));
    }

    [Fact]
    public void LineHitsAFaceFromItsFrontOnly()
    {
        var room = new BspCollision(TestBsp.Room());
        var info = CollisionInfo.Create();
        Assert.True(room.IntersectLine(ModelTransform.Identity, new Vector3(10, 20, 50), new Vector3(10, 20, -50), Solid, ref info));
        Assert.True(info.IsHit);
        Assert.Equal(0.5f, info.Time, 5);
        Assert.Equal(-50, info.Distance, 3);
        Assert.Equal(0, info.Point.Z, 4);
        Assert.Equal(Vector3.UnitZ, info.Plane.Normal);
        Assert.Equal("WALL", info.Surface?.Name);

        // From behind (out of the solid) the floor is not there, and the ceiling is out of reach.
        var back = CollisionInfo.Create();
        Assert.False(room.IntersectLine(ModelTransform.Identity, new Vector3(10, 20, -50), new Vector3(10, 20, 50), Solid, ref back));

        // Two walls in the way: the nearer one.
        var through = CollisionInfo.Create();
        Assert.True(room.IntersectLine(ModelTransform.Identity, new Vector3(0, 0, 100), new Vector3(0, 400, 100), Solid, ref through));
        Assert.Equal(100, through.Point.Y, 3);

        // A mask without solid passes through.
        var air = CollisionInfo.Create();
        Assert.False(room.IntersectLine(ModelTransform.Identity, new Vector3(10, 20, 50), new Vector3(10, 20, -50), MediumFlags.Liquid, ref air));
    }

    [Fact]
    public void LineWithoutInfoSeesLeavesNotWalls()
    {
        var room = new BspCollision(TestBsp.Room());
        Assert.False(room.IntersectLine(ModelTransform.Identity, new Vector3(0, 0, 50), new Vector3(0, 0, -50), Solid));

        var glass = new BspCollision(TestBsp.RoomWithGlass(50));
        Assert.True(glass.IntersectLine(ModelTransform.Identity, new Vector3(0, 0, 50), new Vector3(0, 90, 50), Solid));
        Assert.False(glass.IntersectLine(ModelTransform.Identity, new Vector3(0, 0, 50), new Vector3(0, 40, 50), Solid));
    }

    [Fact]
    public void GlassStopsOnlyMasksWithGlass()
    {
        var room = new BspCollision(TestBsp.RoomWithGlass(50));
        var info = CollisionInfo.Create();
        Assert.True(room.IntersectLine(ModelTransform.Identity, new Vector3(0, 0, 50), new Vector3(0, 90, 50), MediumFlags.Glass, ref info));
        Assert.Equal(50, info.Point.Y, 3);
        Assert.Equal(-Vector3.UnitY, info.Plane.Normal);
        var solidOnly = CollisionInfo.Create();
        Assert.False(room.IntersectLine(ModelTransform.Identity, new Vector3(0, 0, 50), new Vector3(0, 90, 50), MediumFlags.Solid, ref solidOnly));
    }

    [Fact]
    public void SphereTouchesTheFloorFromEitherSide()
    {
        var room = new BspCollision(TestBsp.Room());
        var info = CollisionInfo.Create();
        Assert.True(room.IntersectSphere(ModelTransform.Identity, new Vector3(0, 0, 5), 10, Solid, ref info));
        Assert.Equal(-5, info.Distance, 4);
        Assert.Equal(Vector3.UnitZ, info.Plane.Normal);
        Assert.Equal(Vector3.Zero, info.Point);
        Assert.False(room.IntersectSphere(ModelTransform.Identity, new Vector3(0, 0, 20), 10, Solid));

        // The centre inside solid space is a hit without a contact, as in the engine.
        Assert.True(room.IntersectSphere(ModelTransform.Identity, new Vector3(0, 0, -30), 10, Solid));

        // Near a corner the nearest edge gives the plane.
        var corner = CollisionInfo.Create();
        Assert.True(room.IntersectSphere(ModelTransform.Identity, new Vector3(95, 0, 5), 8, Solid, ref corner));
        Assert.True(corner.Distance < 0);
    }

    [Fact]
    public void MovingBoxStopsAtTheFloor()
    {
        var room = new BspCollision(TestBsp.Room());
        var at = ModelTransform.Identity;
        var above = UnitBox with { Center = new Vector3(0, 0, 10.5f) };
        Assert.False(room.IntersectBox(at, above, above, Solid));

        var start = UnitBox with { Center = new Vector3(0, 0, 20) };
        var end = UnitBox with { Center = new Vector3(0, 0, 5) };
        var info = CollisionInfo.Create();
        Assert.True(room.IntersectBox(at, start, end, Solid, ref info));
        Assert.Equal(Vector3.UnitZ, info.Plane.Normal);
        Assert.Equal(-5.001f, info.Distance, 4);
        Assert.Equal(1 - (5.001f / 15), info.Time, 4);
        Assert.Equal(Vector3.Zero, info.Point);

        // Sliding just above the floor touches nothing. Sliding in it, the box meets the inner edge of
        // the floor's triangle fan first: axes come from the triangles, as in the engine.
        Assert.False(room.IntersectBox(at, UnitBox with { Center = new Vector3(-20, 0, 10.5f) }, UnitBox with { Center = new Vector3(20, 0, 10.5f) }, Solid));
        var slide = CollisionInfo.Create();
        Assert.True(room.IntersectBox(at, UnitBox with { Center = new Vector3(-20, 0, 9) }, UnitBox with { Center = new Vector3(20, 0, 9) }, Solid, ref slide));
        Assert.Equal(0, slide.Plane.Normal.Z, 5);
    }

    [Fact]
    public void QueriesFollowTheModelsMatrix()
    {
        var room = new BspCollision(TestBsp.Room());
        var matrix = Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(1000, 0, 0);
        var placed = new ModelTransform(matrix);
        var info = CollisionInfo.Create();
        Assert.True(placed.Inverse.Translation != Vector3.Zero);
        Assert.True(room.IntersectLine(placed, new Vector3(1000, 0, 50), new Vector3(1000, 400, 50), Solid, ref info));
        Assert.Equal(100, info.Point.Y, 3);
        Assert.Equal(-1, info.Plane.Normal.Y, 5);
        Assert.Equal(100, info.Plane.D, 3);
        var bounds = room.Bounds(matrix);
        Assert.Equal(900, bounds.Min.X, 2);
        Assert.Equal(200, bounds.Max.Z, 2);
    }

    [Fact]
    public void BoxTestFindsEverySeparatingAxis()
    {
        var box = UnitBox;
        Assert.Equal(0, CollisionMath.TriangleBoxSeparation(new Vector3(-20, -20, 5), new Vector3(20, -20, 5), new Vector3(0, 20, 5), box));
        Assert.Equal(1, CollisionMath.TriangleBoxSeparation(new Vector3(-20, -20, 15), new Vector3(20, -20, 15), new Vector3(0, 20, 15), box));
        Assert.Equal(2, CollisionMath.TriangleBoxSeparation(new Vector3(11, 0, 0), new Vector3(20, 0, 0), new Vector3(15, 0, 5), box));

        // A triangle leaning away past the box's vertical edge is parted only by box z × its edge V1 − V0.
        Assert.Equal(11, CollisionMath.TriangleBoxSeparation(new Vector3(26, -5, 0), new Vector3(-5, 26, 0), new Vector3(30, 30, 30), box));
    }

    [Fact]
    public void SpherePolygonOfThirtyTwoVerticesIsNeverInside()
    {
        // The engine's 1 << 32 wraps to 1, so the "centre over the polygon" case never fires.
        var polygon = new Vector3[32];
        for (var i = 0; i < 32; i++)
        {
            var angle = -i * MathF.Tau / 32;
            polygon[i] = new Vector3(100 * MathF.Cos(angle), 100 * MathF.Sin(angle), 0);
        }

        var info = CollisionInfo.Create();
        Assert.False(CollisionMath.SpherePolygon(polygon, new Plane(Vector3.UnitZ, 0), new Vector3(0, 0, 5), 10, true, ref info));
        polygon = new Vector3[16];
        for (var i = 0; i < 16; i++)
        {
            var angle = -i * MathF.Tau / 16;
            polygon[i] = new Vector3(100 * MathF.Cos(angle), 100 * MathF.Sin(angle), 0);
        }

        Assert.True(CollisionMath.SpherePolygon(polygon, new Plane(Vector3.UnitZ, 0), new Vector3(0, 0, 5), 10, true, ref info));
    }

    [Fact]
    public void SegmentIntersectsConvexSolid()
    {
        var solid = new XmdSolid(4, 73,
        [
            new Plane(Vector3.UnitX, -1), new Plane(-Vector3.UnitX, -1),
            new Plane(Vector3.UnitY, -1), new Plane(-Vector3.UnitY, -1),
            new Plane(Vector3.UnitZ, -1), new Plane(-Vector3.UnitZ, -1),
        ]);

        Assert.False(CollisionMath.SegmentSolid(solid, new Vector3(-2, 2, 0), new Vector3(2, 2, 0), out _));

        Assert.True(CollisionMath.SegmentSolid(solid, new Vector3(-2, 0, 0), new Vector3(2, 0, 0), out var through));
        Assert.Equal(0.25f, through.Fraction, 5);
        Assert.Equal(new Vector3(-1, 0, 0), through.Point);
        Assert.Equal(-Vector3.UnitX, through.Plane.Normal);
        Assert.Equal(4, through.Node);
        Assert.Equal(73, through.HitCode);

        Assert.True(CollisionMath.SegmentSolid(solid, Vector3.Zero, new Vector3(2, 0, 0), out var fromInside));
        Assert.Equal(0, fromInside.Fraction);
        Assert.True(CollisionMath.Distance(fromInside.Plane, fromInside.Point) < 0);

        Assert.True(CollisionMath.SegmentSolid(solid, new Vector3(-2, 1, 0), new Vector3(2, 1, 0), out var edge));
        Assert.Equal(new Vector3(-1, 1, 0), edge.Point);
    }
}
