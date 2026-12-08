using System.Buffers.Binary;
using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Tests;
using Reclave.Formats.Worlds;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// Test blind spot С12 (docs/plans/test-blind-spots.md): collision with curved brushes on synthetic
/// patches, as analysis/engine/collision.md §Кривые браши describes the engine (MXR.dll 10054B70 grid,
/// 1005E150 line, 100CE2E0 sphere, 100CFF10 box).
/// </summary>
/// <remarks>
/// The arch is a parabolic vault over x 0…64, y 0…16: its two long edges bulge 64 up in their quadratic
/// term, so the patch, which runs halfway between a bent edge and its chord, rises to z = 32(u − u²),
/// 8 at the crest. Its edges are about 73 long: four columns of one row, corners at z 0, 6, 8, 6, 0.
/// The dome over y 100…132 bends both ways (z = 32(u − u²) + 8(v − v²)): four columns of two rows.
/// </remarks>
public sealed class SplineCollisionTests
{
    private const float Tolerance = 1e-4f;
    private static readonly Vector3 Up = Vector3.UnitZ;

    // Cell 0 of the arch rises 6 over 16 along x: its normal is (−6, 0, 16) made unit.
    private static readonly Vector3 RisingNormal = Vector3.Normalize(new Vector3(-3, 0, 8));

    [Fact]
    public void ThePhysicsGridOfAnArchIsFourColumnsOfOneRowOverThePatch()
    {
        var collision = Build(Arch(), Solid);
        var face = Assert.Single(collision.Faces);
        Assert.Equal((4, 1), (face.Columns, face.Rows));
        Assert.Equal(10, face.Points.Length);
        float[] heights = [0, 6, 8, 6, 0];
        for (var i = 0; i <= 4; i++)
        {
            for (var j = 0; j <= 1; j++)
            {
                AssertNear(new Vector3(16 * i, 16 * j, heights[i]), face.Point(i, j));
            }
        }

        for (var i = 0; i < 4; i++)
        {
            var cell = face.Cells[i];
            AssertNear(new Vector3(16 * i, 0, MathF.Min(heights[i], heights[i + 1])), cell.Min);
            AssertNear(new Vector3(16 * (i + 1), 16, MathF.Max(heights[i], heights[i + 1])), cell.Max);
        }

        AssertNear(Vector3.Zero, collision.Bounds.Min);
        AssertNear(new Vector3(64, 16, 8), collision.Bounds.Max);
        Assert.Same(Solid, face.Surface);
        Assert.Equal(MediumFlags.Solid, face.Medium);
    }

    [Fact]
    public void ADoubleCurvedFaceGetsRowsAndTheBrushBoundsCoverEveryFace()
    {
        var brush = ArchAndDome();
        var collision = SplineCollision.Build(brush, [Solid, Glass]);
        var dome = collision.Faces[1];
        Assert.Equal((4, 2), (dome.Columns, dome.Rows));
        Assert.Equal(8, dome.Cells.Length);
        for (var i = 0; i <= 4; i++)
        {
            for (var j = 0; j <= 2; j++)
            {
                Assert.Equal(brush.Evaluate(1, i / 4f, j / 2f), dome.Point(i, j));
            }
        }

        Assert.Equal(new Box3(brush.SampledBounds(1).Min, brush.SampledBounds(1).Max), dome.Bounds);
        AssertNear(new Vector3(0, 100, 0), dome.Bounds.Min);
        AssertNear(new Vector3(64, 132, 10), dome.Bounds.Max);
        AssertNear(Vector3.Zero, collision.Bounds.Min);
        AssertNear(new Vector3(64, 132, 10), collision.Bounds.Max);
        Assert.Equal(MediumFlags.Glass, dome.Medium);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void AFaceWithoutASurfaceHasNoMedium(int surface)
    {
        var face = Assert.Single(SplineCollision.Build(Arch(surface), [Solid, Glass]).Faces);
        Assert.Null(face.Surface);
        Assert.Equal(MediumFlags.None, face.Medium);
    }

    [Fact]
    public void ASurfaceWithoutFramesHasNoMedium()
    {
        var bare = new Surface("BARE", SurfaceFlags.None, "", 0, 0, 0, 0, 0, 0, 0, [], new Dictionary<string, string>(), null);
        var face = Assert.Single(Build(Arch(), bare).Faces);
        Assert.Same(bare, face.Surface);
        Assert.Equal(MediumFlags.None, face.Medium);
    }

    [Fact]
    public void ALineDownHitsTheCellsChordWithItsUpwardNormal()
    {
        var collision = Build(Arch(), Solid);
        var info = CollisionInfo.Create();
        Vector3 p0 = new(8, 4, 20), p1 = new(8, 4, -5);
        Assert.True(collision.IntersectLine(p0, p1, MediumFlags.Solid, true, ref info));
        Assert.True(info.IsHit);

        // The chord of cell 0 is at z = 3 over x = 8, not the patch's 32(u − u²) = 3.5.
        AssertNear(new Vector3(8, 4, 3), info.LocalPoint);
        AssertNear(RisingNormal, info.Plane.Normal);
        Assert.Equal(0, info.Plane.D, Tolerance);
        Assert.Equal(17 / 25f, info.Time, Tolerance);
        Assert.Equal(Vector3.Dot(RisingNormal, p1), info.Distance, Tolerance);

        // The line test leaves the surface of the contact as it was.
        Assert.Null(info.Surface);
    }

    [Fact]
    public void ALineFromBelowHitsTheSameTriangleWithTheSameNormal()
    {
        var collision = Build(Arch(), Solid);
        var info = CollisionInfo.Create();
        Assert.True(collision.IntersectLine(new(8, 4, -5), new(8, 4, 20), MediumFlags.Solid, true, ref info));
        AssertNear(new Vector3(8, 4, 3), info.LocalPoint);
        AssertNear(RisingNormal, info.Plane.Normal);
        Assert.Equal(8 / 25f, info.Time, Tolerance);
    }

    [Fact]
    public void ALineAcrossTheLastColumnHitsIt()
    {
        var collision = Build(Arch(), Solid);
        var info = CollisionInfo.Create();
        Assert.True(collision.IntersectLine(new(60, 12, 20), new(60, 12, -5), MediumFlags.Solid, true, ref info));

        // Cell 3 falls from 6 to 0 over x 48…64.
        AssertNear(new Vector3(60, 12, 1.5f), info.LocalPoint);
        AssertNear(Vector3.Normalize(new Vector3(3, 0, 8)), info.Plane.Normal);
    }

    [Theory]
    [InlineData(8, 4, 2.99f, true)]
    [InlineData(8, 4, 3.01f, false)]
    [InlineData(8, 16.01f, -5, false)]
    [InlineData(8, -.01f, -5, false)]
    [InlineData(64.01f, 4, -5, false)]
    [InlineData(-.01f, 4, -5, false)]
    [InlineData(32, 4, 7.99f, true)]
    [InlineData(32, 4, 8.01f, false)]
    public void ALineStoppingShortOrPassingBesideMisses(float x, float y, float endZ, bool hit)
    {
        var collision = Build(Arch(), Solid);
        var info = CollisionInfo.Create();
        Assert.Equal(hit, collision.IntersectLine(new(x, y, 20), new(x, y, endZ), MediumFlags.Solid, true, ref info));
        Assert.Equal(hit, info.IsHit);
        Assert.Equal(hit, collision.IntersectLine(new(x, y, 20), new(x, y, endZ), MediumFlags.Solid, false, ref info));
    }

    [Theory]
    [InlineData(false, 8)]
    [InlineData(true, 56)]
    public void AHorizontalLineThroughTheVaultStopsAtTheEarliestCrossing(bool backwards, float x)
    {
        var collision = Build(Arch(), Solid);
        Vector3 west = new(-10, 4, 3), east = new(74, 4, 3);
        var (p0, p1) = backwards ? (east, west) : (west, east);
        var info = CollisionInfo.Create();
        Assert.True(collision.IntersectLine(p0, p1, MediumFlags.Solid, true, ref info));
        AssertNear(new Vector3(x, 4, 3), info.LocalPoint);
        Assert.Equal(18 / 84f, info.Time, Tolerance);
        AssertNear(backwards ? Vector3.Normalize(new Vector3(3, 0, 8)) : RisingNormal, info.Plane.Normal);
    }

    [Fact]
    public void ALineWithoutInfoAnswersOnTheFirstContactAndFillsNothing()
    {
        var collision = Build(Arch(), Solid);
        var info = CollisionInfo.Create();
        Assert.True(collision.IntersectLine(new(-10, 4, 3), new(74, 4, 3), MediumFlags.Solid, false, ref info));
        Assert.False(info.IsHit);
        Assert.Equal(default, info.LocalPoint);
    }

    [Fact]
    public void ALineSeesOnlyFacesWhoseMediumMeetsTheMask()
    {
        var collision = Build(Arch(), Liquid);
        var info = CollisionInfo.Create();
        Vector3 p0 = new(8, 4, 20), p1 = new(8, 4, -5);
        Assert.False(collision.IntersectLine(p0, p1, MediumFlags.Solid | MediumFlags.Glass, true, ref info));
        Assert.False(collision.IntersectLine(p0, p1, MediumFlags.Solid, false, ref info));
        Assert.False(info.IsHit);
        Assert.True(collision.IntersectLine(p0, p1, MediumFlags.Liquid | MediumFlags.Solid, true, ref info));
    }

    [Fact]
    public void ALineNeverHitsAFaceWithoutASurface()
    {
        var collision = SplineCollision.Build(Arch(surface: 7), [Solid]);
        var info = CollisionInfo.Create();
        Assert.False(collision.IntersectLine(new(8, 4, 20), new(8, 4, -5), (MediumFlags)uint.MaxValue, true, ref info));
    }

    [Fact]
    public void ALineFindsALaterCellOfADoubleCurvedFace()
    {
        // Cell (1, 1) of the dome: corners (16, 116, 8), (32, 116, 10), (16, 132, 6), (32, 132, 8);
        // over (20, 120) the line meets its triangle (0, 0)–(1, 0)–(0, 1) at z = 8.
        var collision = SplineCollision.Build(ArchAndDome(), [Solid, Glass]);
        var info = CollisionInfo.Create();
        Assert.True(collision.IntersectLine(new(20, 120, 30), new(20, 120, -5), MediumFlags.Glass, true, ref info));
        AssertNear(new Vector3(20, 120, 8), info.LocalPoint);
        AssertNear(Vector3.Normalize(new Vector3(-1, 1, 8)), info.Plane.Normal);

        // Below the cell's other triangle, over (28, 128): z = 8 + (x − 16)/8 − (y − 116)/8 on the
        // (1, 0)–(1, 1)–(0, 1) half, which tilts the other way.
        info = CollisionInfo.Create();
        Assert.True(collision.IntersectLine(new(28, 128, 30), new(28, 128, -5), MediumFlags.Glass, true, ref info));
        Assert.Equal(new Vector2(28, 128), new Vector2(info.LocalPoint.X, info.LocalPoint.Y));
        var expected = CollisionMath.PlaneOf(new(32, 116, 10), new(32, 132, 8), new(16, 132, 6));
        AssertNear(expected.Normal, info.Plane.Normal);
        Assert.Equal(0, CollisionMath.Distance(expected, info.LocalPoint), 1e-3f);
    }

    [Fact]
    public void ACellsBoundsTakeAllFourCorners()
    {
        // Cell (2, 0) of the dome: corners (32, 100, 8), (48, 100, 6), (32, 116, 10), (48, 116, 8) -
        // its diagonal corners alone span no height. A level line at z = 9 crosses it at y = 110 before
        // it crosses cell (2, 1).
        var collision = SplineCollision.Build(ArchAndDome(), [Solid, Glass]);
        var cell = collision.Faces[1].Cells[(2 * 2) + 0];
        AssertNear(new Vector3(32, 100, 6), cell.Min);
        AssertNear(new Vector3(48, 116, 10), cell.Max);
        var info = CollisionInfo.Create();
        Assert.True(collision.IntersectLine(new(34, 90, 9), new(34, 140, 9), MediumFlags.Glass, true, ref info));
        AssertNear(new Vector3(34, 110, 9), info.LocalPoint);
        AssertNear(Vector3.Normalize(new Vector3(1, -1, 8)), info.Plane.Normal);
    }

    [Fact]
    public void ALineHitsTheFirstFaceOfABrushOfTwo()
    {
        // The brush bounds are the union of both faces: a test of the first face goes past them.
        var collision = SplineCollision.Build(ArchAndDome(), [Solid, Glass]);
        var info = CollisionInfo.Create();
        Assert.True(collision.IntersectLine(new(8, 4, 20), new(8, 4, -5), MediumFlags.Solid, true, ref info));
        AssertNear(new Vector3(8, 4, 3), info.LocalPoint);
        info = CollisionInfo.Create();
        Assert.False(collision.IntersectLine(new(8, 4, 20), new(8, 4, -5), MediumFlags.Glass, true, ref info));
    }

    [Fact]
    public void ALineInThePlaneOfAFlatFaceHitsAtItsStart()
    {
        // 10059790: an end on the plane counts, and a segment along the plane meets it at its start
        // (10062C80) - even running past the triangle, every edge plane is the face's own.
        var collision = Build(Flat(), Solid);
        var face = Assert.Single(collision.Faces);
        Assert.Equal((1, 1), (face.Columns, face.Rows));
        var info = CollisionInfo.Create();
        Assert.True(collision.IntersectLine(new(102, 2, 0), new(130, 2, 0), MediumFlags.Solid, true, ref info));
        AssertNear(new Vector3(102, 2, 0), info.LocalPoint);
        Assert.Equal(0, info.Time);
        AssertNear(Up, info.Plane.Normal);
    }

    [Theory]
    [InlineData(.001f, false)]
    [InlineData(-.001f, false)]
    public void ALineAlongAFlatFaceJustOffItMisses(float z, bool hit)
    {
        var collision = Build(Flat(), Solid);
        var info = CollisionInfo.Create();
        Assert.Equal(hit, collision.IntersectLine(new(102, 2, z), new(114, 14, z), MediumFlags.Solid, true, ref info));
    }

    [Fact]
    public void ALineEndingOnAFlatFaceCounts()
    {
        var collision = Build(Flat(), Solid);
        var info = CollisionInfo.Create();
        Assert.True(collision.IntersectLine(new(104, 4, 5), new(104, 4, 0), MediumFlags.Solid, true, ref info));
        AssertNear(new Vector3(104, 4, 0), info.LocalPoint);
        Assert.Equal(1, info.Time, Tolerance);
        Assert.Equal(0, info.Distance);
    }

    [Fact]
    public void ASphereOverATriangleTouchesItsPlane()
    {
        // Over (10, 4) on cell 0, half (0, 0)–(1, 0)–(1, 1), half a unit off the chord.
        var collision = Build(Arch(), Solid);
        var surface = new Vector3(10, 4, 3.75f);
        var center = surface + (RisingNormal * .5f);
        var info = CollisionInfo.Create();
        Assert.True(collision.IntersectSphere(center, 1, true, ref info));
        Assert.True(info.IsHit);
        Assert.Equal(-.5f, info.Distance, Tolerance);
        AssertNear(RisingNormal, info.Plane.Normal);
        AssertNear(surface, info.LocalPoint);
        Assert.Same(Solid, info.Surface);
        Assert.True(collision.IntersectSphere(center, 1, false, ref info));
    }

    [Fact]
    public void ASphereUnderTheVaultTouchesItFromInside()
    {
        var collision = Build(Arch(), Solid);
        var center = new Vector3(10, 4, 3.75f) - (RisingNormal * .5f);
        var info = CollisionInfo.Create();
        Assert.True(collision.IntersectSphere(center, 1, true, ref info));
        Assert.Equal(-.5f, info.Distance, Tolerance);
        AssertNear(RisingNormal, info.Plane.Normal);
    }

    [Theory]
    [InlineData(.99f, true)]
    [InlineData(1.01f, false)]
    public void ASphereJustOffTheSurfaceMisses(float offset, bool hit)
    {
        var collision = Build(Arch(), Solid);
        var center = new Vector3(10, 4, 3.75f) + (RisingNormal * offset);
        var info = CollisionInfo.Create();
        Assert.Equal(hit, collision.IntersectSphere(center, 1, true, ref info));
        Assert.Equal(hit, collision.IntersectSphere(center, 1, false, ref info));
    }

    [Theory]
    [InlineData(-1.01f, 8, 0)]
    [InlineData(32, 8, 9.01f)]
    [InlineData(32, 17.01f, 7)]
    public void ASphereOutsideTheBrushBoundsMisses(float x, float y, float z)
    {
        var collision = Build(Arch(), Solid);
        var info = CollisionInfo.Create();
        Assert.False(collision.IntersectSphere(new(x, y, z), 1, true, ref info));
        Assert.False(info.IsHit);
    }

    [Fact]
    public void ASphereAtTheCrestTakesTheDeepestContact()
    {
        // Over the falling cell 2 just past the crest: its plane is 0.26 away, while the crest edge of
        // cell 1 is 0.54 away - the deeper contact wins.
        var collision = Build(Arch(), Solid);
        var center = new Vector3(32.5f, 8, 8.2f);
        var falling = Vector3.Normalize(new Vector3(1, 0, 8));
        var info = CollisionInfo.Create();
        Assert.True(collision.IntersectSphere(center, 1, true, ref info));
        var depth = Vector3.Dot(falling, center - new Vector3(32, 8, 8));
        Assert.Equal(depth - 1, info.Distance, Tolerance);
        AssertNear(falling, info.Plane.Normal);
        AssertNear(center - (falling * depth), info.LocalPoint);
    }

    [Fact]
    public void ASphereIgnoresMediaAndSurfaces()
    {
        // 100CE2E0 checks no mask: a liquid face and a face without a surface stop it alike.
        var center = new Vector3(10, 4, 3.75f) + (RisingNormal * .5f);
        var info = CollisionInfo.Create();
        Assert.True(Build(Arch(), Liquid).IntersectSphere(center, 1, true, ref info));
        Assert.Same(Liquid, info.Surface);
        info = CollisionInfo.Create();
        Assert.True(SplineCollision.Build(Arch(surface: 3), [Solid]).IntersectSphere(center, 1, true, ref info));
        Assert.Null(info.Surface);
    }

    [Fact]
    public void ASphereFindsTheDomeOfABrushOfTwo()
    {
        var collision = SplineCollision.Build(ArchAndDome(), [Solid, Glass]);
        var info = CollisionInfo.Create();
        Assert.True(collision.IntersectSphere(new(20, 120, 8.5f), 1, true, ref info));
        Assert.Same(Glass, info.Surface);
        Assert.True(info.Distance < 0);
    }

    [Fact]
    public void ABoxDroppingOnTheCrestStopsOnIt()
    {
        var collision = Build(Arch(), Solid);
        var start = Box(new(32, 8, 12));
        var end = Box(new(32, 8, 8.5f));
        var info = CollisionInfo.Create();
        Assert.True(collision.IntersectBox(start, end, Query(start, end), MediumFlags.Solid, true, ref info));
        Assert.True(info.IsHit);
        AssertNear(Up, info.Plane.Normal);
        Assert.Equal(-8, info.Plane.D, Tolerance);
        Assert.Equal(-.501f, info.Distance, Tolerance);
        AssertNear(new Vector3(32, 8, 8), info.LocalPoint);
        Assert.Equal(1 - (.501f / 3.5f), info.Time, Tolerance);
        Assert.Same(Solid, info.Surface);
        Assert.True(collision.IntersectBox(start, end, Query(start, end), MediumFlags.Solid, false, ref info));
    }

    [Theory]
    [InlineData(9.01f, false)]
    [InlineData(8.99f, true)]
    public void ABoxJustAboveTheCrestMisses(float endZ, bool hit)
    {
        var collision = Build(Arch(), Solid);
        var start = Box(new(32, 8, 12));
        var end = Box(new(32, 8, endZ));
        var info = CollisionInfo.Create();
        Assert.Equal(hit, collision.IntersectBox(start, end, Query(start, end), MediumFlags.Solid, true, ref info));
        Assert.Equal(hit, collision.IntersectBox(start, end, Query(start, end), MediumFlags.Solid, false, ref info));
    }

    [Fact]
    public void ABoxTakesTheEarliestContactOverTheCells()
    {
        // A wide box coming down the falling slope ends over the crest in both slopes; each triangle
        // gives its own time.
        var collision = Build(Arch(), Solid);
        var size = new Vector3(2, 6, 1);
        var start = Box(new(44, 8, 14), size);
        var end = Box(new(32.5f, 8, 8.5f), size);
        var info = CollisionInfo.Create();
        Assert.True(collision.IntersectBox(start, end, Query(start, end), MediumFlags.Solid, true, ref info));
        var face = collision.Faces[0];
        var times = new List<float>();
        for (var i = 0; i < face.Columns; i++)
        {
            foreach (var (a, b, c) in new[] { (face.Point(i, 0), face.Point(i + 1, 0), face.Point(i + 1, 1)), (face.Point(i, 0), face.Point(i + 1, 1), face.Point(i, 1)) })
            {
                var local = CollisionInfo.Create();
                if (CollisionMath.TriangleBox(a, b, c, start, end, true, ref local)) { times.Add(local.Time); }
            }
        }

        Assert.True(times.Distinct().Count() > 1, string.Join(", ", times));
        Assert.Equal(times.Min(), info.Time);
    }

    [Fact]
    public void ABoxQueryTouchingTheBrushMinimumIsOutsideAndItsMaximumInside()
    {
        // 100CFF10: the query's max must be strictly above the bounds' min, its min at most their max.
        // The query, not the boxes, decides which cells are tested.
        var collision = Build(Arch(), Solid);
        var bounds = collision.Bounds;
        var west = Box(new(8, 8, 3));
        var info = CollisionInfo.Create();
        var below = new Box3(new Vector3(-50), new Vector3(bounds.Min.X, 50, 50));
        Assert.False(collision.IntersectBox(west, west, below, MediumFlags.Solid, true, ref info));
        Assert.False(collision.IntersectBox(west, west, below, MediumFlags.Solid, false, ref info));
        var into = below with { Max = new Vector3(bounds.Min.X + .001f, 50, 50) };
        Assert.True(collision.IntersectBox(west, west, into, MediumFlags.Solid, false, ref info));

        var east = Box(new(56, 8, 3));
        var above = new Box3(new Vector3(bounds.Max.X, -50, -50), new Vector3(100));
        Assert.True(collision.IntersectBox(east, east, above, MediumFlags.Solid, true, ref info));
        Assert.True(collision.IntersectBox(east, east, above, MediumFlags.Solid, false, ref info));
        var past = above with { Min = new Vector3(bounds.Max.X + .001f, -50, -50) };
        Assert.False(collision.IntersectBox(east, east, past, MediumFlags.Solid, false, ref info));

        // A query over cell 3 alone does not see a box sunk in cell 0.
        Assert.False(collision.IntersectBox(west, west, above, MediumFlags.Solid, false, ref info));
    }

    [Fact]
    public void ABoxSeesOnlyFacesWhoseMediumMeetsTheMask()
    {
        var start = Box(new(32, 8, 12));
        var end = Box(new(32, 8, 8.5f));
        var info = CollisionInfo.Create();
        Assert.False(Build(Arch(), Liquid).IntersectBox(start, end, Query(start, end), MediumFlags.Solid, true, ref info));
        Assert.False(SplineCollision.Build(Arch(surface: 4), [Solid]).IntersectBox(start, end, Query(start, end), (MediumFlags)uint.MaxValue, true, ref info));
        Assert.False(info.IsHit);
        Assert.True(Build(Arch(), Liquid).IntersectBox(start, end, Query(start, end), MediumFlags.Liquid, true, ref info));
        Assert.Same(Liquid, info.Surface);
    }

    [Fact]
    public void ABoxFindsTheDomeOfABrushOfTwo()
    {
        var collision = SplineCollision.Build(ArchAndDome(), [Solid, Glass]);
        var start = Box(new(20, 120, 14));
        var end = Box(new(20, 120, 8.5f));
        var info = CollisionInfo.Create();
        Assert.False(collision.IntersectBox(start, end, Query(start, end), MediumFlags.Solid, true, ref info));
        Assert.True(collision.IntersectBox(start, end, Query(start, end), MediumFlags.Glass, true, ref info));
        Assert.Same(Glass, info.Surface);
        Assert.True(info.Plane.Normal.Z > .9f);
    }

    private static readonly Surface Solid = SurfaceOf("SOLID", MediumFlags.Solid);
    private static readonly Surface Glass = SurfaceOf("GLASS", MediumFlags.Glass);
    private static readonly Surface Liquid = SurfaceOf("LIQUID", MediumFlags.Liquid);

    private static SplineCollision Build(SplineBrush brush, Surface surface) => SplineCollision.Build(brush, [surface]);

    private static OrientedBox Box(Vector3 center, Vector3? extents = null) =>
        new(center, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, extents ?? Vector3.One);

    // The query BspCollision builds for a moving box: both boxes' bounds grown by 1.
    private static Box3 Query(in OrientedBox start, in OrientedBox end) => Box3.Union(start.Bounds(), end.Bounds()).Grow(1);

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < Tolerance, $"expected {expected}, got {actual}");

    private static Surface SurfaceOf(string name, MediumFlags medium) =>
        new(name, SurfaceFlags.None, "", 0, 0, 0, 0, 0, 0, 0,
            [new SurfaceSequence(0, 0, 0, 0, [new SurfaceKeyFrame(1, default, "", 0, 0, 0, [], [], MediumDescription.SolidSpace with { Flags = (uint)medium }, [])])],
            new Dictionary<string, string>(), null);

    private static readonly Vector3 Vault = new(0, 0, 64);

    internal static SplineBrush Arch(int surface = 0) =>
        Read(new Patch(new(0, 0, 0), new(64, 0, 0), new(64, 16, 0), new(0, 16, 0), Vault, default, Vault, default, surface));

    private static SplineBrush ArchAndDome() => Read(
        new Patch(new(0, 0, 0), new(64, 0, 0), new(64, 16, 0), new(0, 16, 0), Vault, default, Vault, default, 0),
        new Patch(new(0, 100, 0), new(64, 100, 0), new(64, 132, 0), new(0, 132, 0), Vault, new(0, 0, 16), Vault, new(0, 0, 16), 1));

    private static SplineBrush Flat() =>
        Read(new Patch(new(100, 0, 0), new(116, 0, 0), new(116, 16, 0), new(100, 16, 0), default, default, default, default, 0));

    // A face over corners (0,0), (1,0), (1,1), (0,1) of the patch; each edge bulges by its quadratic
    // term (a bulge b peaks at b/4 halfway), E0 from c00 to c10, E1 from c10 to c11, E2 stored from
    // c01 to c11 and walked reversed, E3 from c01 to c00.
    private sealed record Patch(Vector3 C00, Vector3 C10, Vector3 C11, Vector3 C01, Vector3 Bulge0, Vector3 Bulge1, Vector3 Bulge2, Vector3 Bulge3, int Surface);

    private static SplineBrush Read(params Patch[] patches)
    {
        var vertices = new List<byte>();
        var edges = new List<byte>();
        var edgeIndices = new List<byte>();
        var faces = new List<byte>();
        for (var f = 0; f < patches.Length; f++)
        {
            var p = patches[f];
            var v = f * 4;
            foreach (var corner in new[] { p.C00, p.C10, p.C11, p.C01 })
            {
                vertices.AddRange(Floats(corner.X, corner.Y, corner.Z));
            }

            edges.AddRange(Edge(p.C00, p.C10, p.Bulge0, v, v + 1, f));
            edges.AddRange(Edge(p.C10, p.C11, p.Bulge1, v + 1, v + 2, f));
            edges.AddRange(Edge(p.C01, p.C11, p.Bulge2, v + 3, v + 2, f));
            edges.AddRange(Edge(p.C01, p.C00, p.Bulge3, v + 3, v, f));
            edgeIndices.AddRange(Ints(v, v + 1, (v + 2) | 0x8000, v + 3));
            faces.AddRange([.. Shorts(0, 4), .. Ints(v, p.Surface), .. Shorts(0, 0), .. new byte[SplineBrush.FaceSize - 16]]);
        }

        var directory = TestNode.Dir(
            "SPLINEBRUSH",
            0x65,
            TestNode.Leaf("PARAMETERS", Ints(0), userData0: 4),
            TestNode.Leaf("VERTICES", [.. vertices], userData0: vertices.Count / 12),
            TestNode.Leaf("EDGES", [.. edges], userData0: edges.Count / SplineBrush.EdgeSize),
            TestNode.Leaf("EDGEINDICES", [.. edgeIndices], userData0: edgeIndices.Count / 4),
            TestNode.Leaf("FACES", [.. faces], userData0: faces.Count / SplineBrush.FaceSize));
        using var file = DataFile.Read(new MemoryStream(DataFileBuilder.Build(true, directory)));
        return SplineBrush.Read(file, file.Find("SPLINEBRUSH")!);
    }

    // E(t) = start + t·(end − start + bulge) − t²·bulge.
    private static byte[] Edge(Vector3 start, Vector3 end, Vector3 bulge, int from, int to, int face)
    {
        var b = end - start + bulge;
        return [.. Floats(start.X, start.Y, start.Z, b.X, b.Y, b.Z, -bulge.X, -bulge.Y, -bulge.Z, 0, 0, 0), .. Shorts(1, 0, from, to, face, -1), .. Floats(Vector3.Distance(start, end), 0)];
    }

    private static byte[] Ints(params int[] values) => [.. values.SelectMany(BitConverter.GetBytes)];

    private static byte[] Shorts(params int[] values) => [.. values.SelectMany(value => BitConverter.GetBytes((ushort)value))];

    private static byte[] Floats(params float[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), values[i]);
        }

        return bytes;
    }
}
