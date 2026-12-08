using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Models;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>Шаг 7: эталонные расчёты GC, независимые истории, безопасные границы и жизненный цикл.</summary>
public sealed class TrailModelTests
{
    private static readonly GeometryView Camera = new(new Vector3(0, -300, 120), Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, 4000, default);
    private static T Model<T>(string name, string parameters = "") where T : ProceduralModel =>
        Assert.IsType<T>(ProceduralModelClasses.CreateDefault().Create(name, parameters));
    private static ProceduralFrame Frame() => new(new DynamicGeometry { View = Camera }, new Materials());
    private static float F(uint bits) => BitConverter.UInt32BitsToSingle(bits);

    [Fact]
    public void SpeedHistoryOverwritesTheHeadAndSamplesTheShortRotationArc()
    {
        var history = new TrailHistory(0.2f);
        history.Push(Matrix4x4.Identity, 0, 1);
        history.Push(Matrix4x4.CreateRotationZ(MathF.PI * 0.5f) * Matrix4x4.CreateTranslation(10, 0, 0), 0.1f, 2);
        history.Push(Matrix4x4.CreateRotationZ(MathF.PI * 0.5f) * Matrix4x4.CreateTranslation(20, 0, 0), 0.15f, 3);
        Assert.Equal(2, history.Count);
        Assert.True(history.TrySample(0.075f, out var matrix, out var distance, out var state));
        Assert.Equal(10, matrix.M41, 5);
        Assert.Equal(MathF.Sqrt(0.5f), matrix.M11, 5);
        Assert.Equal(10, distance, 5);
        Assert.Equal(1u, state);
        Assert.False(history.TrySample(0.16f, out _, out _, out _));
    }

    [Fact]
    public void SpeedHistoryWrapsResetsTimeAndIncludesOldPositionsInItsBox()
    {
        var history = new TrailHistory(0.01f);
        for (var i = 0; i < 40; i++) history.Push(Matrix4x4.CreateTranslation(i * 10, 0, 0), i * 0.05f, 3);
        Assert.Equal(TrailHistory.Capacity, history.Count);
        var box = history.Box(Matrix4x4.CreateTranslation(390, 0, 0), 2);
        Assert.True(box.Min.X < -180);
        history.Push(Matrix4x4.CreateTranslation(900, 0, 0), 0.1f, 1);
        Assert.Equal(2, history.Count);
        Assert.Equal(900, history[history.Head].Position.X);
        Assert.Equal(900, history[history.Tail].Position.X);
        history.Dispose();
        Assert.Equal(0, history.Count);
        Assert.False(history.TrySample(0, out _, out _, out _));
    }

    [Fact]
    public void SpeedTrailNeedsItsOwnInstanceAndRepeatedFramesDoNotGrowTheRing()
    {
        var model = Model<SpeedTrailModel>("SpeedTrail");
        var frame = Frame();
        model.Render(frame, new ModelAnimation { Time0 = 0.1f }, Matrix4x4.Identity);
        Assert.Equal(0, frame.Geometry.VertexCount);
        var first = Assert.IsType<TrailHistory>(model.CreateInstance(default));
        var second = Assert.IsType<TrailHistory>(model.CreateInstance(default));
        var state = new ModelAnimation { Time0 = 0.1f, Instance = first };
        model.Render(frame, state, Matrix4x4.Identity);
        var count = first.Count;
        model.Render(frame, state, Matrix4x4.CreateTranslation(3, 0, 0));
        Assert.Equal(count, first.Count);
        Assert.Equal(0, second.Count);
        Assert.Equal(3, first[first.Head].Position.X);
    }

    [Fact]
    public void DoubleHistoryKeepsTenTicksAndDropsAGapOrRewind()
    {
        var history = new DoubleTrailHistory();
        for (var i = 1; i <= 14; i++) history.Push(i, Matrix4x4.CreateTranslation(i, 0, 0), (uint)i);
        Assert.Equal(10, history.Count);
        Assert.Equal(14u, history.State(0));
        Assert.Equal(5u, history.State(9));
        history.Push(18, Matrix4x4.Identity, 1);
        Assert.Equal(1, history.Count);
        history.Push(4, Matrix4x4.Identity, 2);
        Assert.Equal(1, history.Count);
        history.Dispose();
        Assert.Equal(-1, history.LastTick);
    }

    [Fact]
    public void DoubleTrailUsesFullSplineTangentsFromTheOriginal()
    {
        // Unicorn, GC:10126600: единичные интервалы, t=0.5.
        var point = DoubleTrailModel.Curve(new(2, 3, -4), new(5, 8, 1), new(12, -1, 6), new(20, 4, 9), 0.5f);
        Assert.Equal(new Vector3(F(1090256896), F(1080033280), F(1081081856)), point);
    }

    [Fact]
    public void DoubleTrailReadsTheItemsSkeletonAndExpiresWithoutAnAttack()
    {
        var model = Model<DoubleTrailModel>("DoubleTrail", "test,0,1");
        var history = new DoubleTrailHistory();
        for (var tick = 10; tick <= 13; tick++) history.Push(tick, Matrix4x4.CreateTranslation(tick * 2, 0, 0), 2);
        var skeleton = new Skeleton([new SkeletonNode(Vector3.Zero, 0, 0, -1, -1, -1)], [], [Vector3.Zero, Vector3.UnitZ * 20]);
        var state = new ModelAnimation { Time0 = 0.675f, Instance = history, Skeleton = skeleton };
        var points = new DoubleTrailPoint[44];
        var count = model.Points(state, Matrix4x4.CreateTranslation(27, 0, 0), points);
        Assert.True(count > 2);
        Assert.All(points.Take(count), p => Assert.Equal(0xA0FFFFFFu, p.ColorA));
        Assert.Equal(20, Vector3.Distance(points[0].A, points[0].B), 5);
        Assert.Equal(0, model.Points(state with { Time0 = 2 }, Matrix4x4.Identity, points));
        Assert.Equal(0, model.Points(state with { Skeleton = null }, Matrix4x4.Identity, points));
    }

    [Fact]
    public void DoubleTrailRetainsEnoughSpaceWhileTheLastAttackFades()
    {
        var model = Model<DoubleTrailModel>("DoubleTrail", "test,0,1");
        var history = new DoubleTrailHistory();
        for (var tick = 10; tick <= 19; tick++) history.Push(tick, Matrix4x4.CreateTranslation(tick, 0, 0), 3);
        var skeleton = new Skeleton([new SkeletonNode(Vector3.Zero, 0, 0, -1, -1, -1)], [], [Vector3.Zero, Vector3.UnitZ * 20]);
        var state = new ModelAnimation { Instance = history, Skeleton = skeleton };
        var frame = Frame();
        for (var i = 0; i < 60; i++)
        {
            frame.Geometry.Clear();
            model.Render(frame, state with { Time0 = 1 + i * 0.01f }, Matrix4x4.Identity);
            Assert.True(frame.Geometry.VertexCount <= 256 * 5);
        }
    }

    [Fact]
    public void DoubleRibbonHasFiveVerticesAcrossAndFourQuadsPerSegment()
    {
        var g = new DynamicGeometry(); g.Begin(null, default, 0);
        g.DoubleTrail([new(Vector3.Zero, Vector3.UnitZ * 4, uint.MaxValue, uint.MaxValue, 0),
            new(Vector3.UnitX, Vector3.UnitX + Vector3.UnitZ * 4, uint.MaxValue, uint.MaxValue, 0.1f),
            new(Vector3.UnitX * 2, Vector3.UnitX * 2 + Vector3.UnitZ * 4, uint.MaxValue, uint.MaxValue, 0.2f)]);
        Assert.Equal(15, g.VertexCount);
        Assert.Equal(48, g.IndexCount);
        Assert.Equal(new Microsoft.Xna.Framework.Vector3(0, 0, 2), g.Vertices[2].Position);
        Assert.Equal((ushort)0, g.Indices[0]);
        Assert.Equal((ushort)1, g.Indices[1]);
        Assert.Equal((ushort)5, g.Indices[2]);
    }

    [Fact]
    public void InstantTrailFadesEdgesAndUsesItsOwnDuration()
    {
        var model = Model<InstantTrailModel>("InstantTrail", "WIDTH=3,SEGMENTS=1,FLAGS=FADEEDGES,DURATION=1,FADEINTIME=.2,FADEOUTTIME=.2");
        var points = new StripPoint[255];
        var state = new ModelAnimation { Time0 = 0.5f, Time1 = 0.1f, Anim1 = 1000 };
        Assert.Equal(5, model.Points(state, Matrix4x4.CreateTranslation(12, 0, 0), points));
        Assert.Equal(-88, points[0].Position.X);
        Assert.Equal(0x00FFFFFFu, points[0].Color);
        Assert.Equal(uint.MaxValue, points[1].Color);
        Assert.Equal(0x00FFFFFFu, points[4].Color);
        Assert.Equal(0, model.Points(state with { Time0 = 1 }, Matrix4x4.Identity, points));
        Assert.Equal(0, model.Points(state with { Anim1 = 0 }, Matrix4x4.Identity, points));
        Assert.Equal(0, Model<InstantTrailModel>("InstantTrail", "SEGMENTS=255").Points(state, Matrix4x4.Identity, points));
    }

    [Fact]
    public void InstantTrailDefaultTextureRepeatBelongsToEachCarrierLength()
    {
        var model = Model<InstantTrailModel>("InstantTrail", "WIDTH=3,SEGMENTS=1");
        var points = new StripPoint[255];
        var state = new ModelAnimation { Time0 = 0.5f, Anim1 = 1000 };
        Assert.Equal(2, model.Points(state, Matrix4x4.Identity, points));
        Assert.Equal(0.5f, points[1].V);
        Assert.Equal(2, model.Points(state with { Anim1 = 2000 }, Matrix4x4.Identity, points));
        Assert.Equal(0.5f, points[1].V);
        Assert.Equal(2, model.Points(state, Matrix4x4.Identity, points));
        Assert.Equal(0.5f, points[1].V);
    }

    [Fact]
    public void RailMatchesTheOriginalNearestEvenSineTableIndex()
    {
        var points = new RibbonPoint[255];
        var n = RailModel.Points(new ModelAnimation { Time0 = 0.05f, Anim0 = 64, Colors0 = 0xCC12A7EF }, 0, points);
        Assert.Equal(8, n);
        Assert.Equal(new Vector3(8, F(1077661158), F(1066568604)), points[1].Position);
        Assert.Equal(2098374639u, points[1].Color);
        Assert.Equal(0x0012A7EFu, points[0].Color);
        Assert.Equal(0x0012A7EFu, points[n - 1].Color);
    }

    [Fact]
    public void ExpandSphereGrowsExpiresAndMatchesTheOriginalMeshVertex()
    {
        var sphere = Model<ExpandSphereModel>("ExpandSphere", "DU=3,RA0=10,RA1=100,TX0=.2 -.1,TX1=2 3,TX2=4 5,TX3=1.3 2.7,CO0=150 170 200 220,CO1=100 70 30 20,CO2=3,CO3=2.4,FLG=CLAMPCOLORS");
        var frame = Frame(); var state = new ModelAnimation { Time0 = 0.7f, Anim0 = 17 };
        Assert.Equal(31, sphere.BoundRadius(state), 5);
        sphere.Render(frame, state, Matrix4x4.CreateTranslation(12, -30, 7));
        Assert.Equal(119, frame.Geometry.VertexCount);
        Assert.Equal(540, frame.Geometry.IndexCount);
        var vertex = frame.Geometry.Vertices[20];
        Assert.Equal(F(1101832927), vertex.Position.X, 4);
        Assert.Equal(F(1108471382), vertex.Position.Z, 4);
        Assert.Equal(F(1077638780), vertex.Texel.X, 4);
        Assert.Equal(F(1067604257), vertex.Texel.Y, 4);
        Assert.Equal(2776669121u, ((uint)vertex.Color.A << 24) | ((uint)vertex.Color.R << 16) | ((uint)vertex.Color.G << 8) | vertex.Color.B);
        frame.Geometry.Clear(); sphere.Render(frame, state with { Time0 = 3.1f }, Matrix4x4.Identity);
        Assert.Equal(0, frame.Geometry.VertexCount);
    }

    [Fact]
    public void ExpandSphereShadesAndBuildsFiniteBentNormals()
    {
        var sphere = Model<ExpandSphereModel>("ExpandSphere", "SCL=2 3 1,FLG=CLAMPCOLORS+SHADE+BENDNORMALS");
        var g = new DynamicGeometry { View = Camera };
        var frame = new ProceduralFrame(g, new Materials()) { Light = _ => new Vector3(0.5f) };
        sphere.Render(frame, new ModelAnimation { Time0 = 1 }, Matrix4x4.Identity);
        Assert.All(g.Vertices.ToArray(), v =>
        {
            Assert.True(float.IsFinite(v.Normal.LengthSquared()));
            Assert.Equal((byte)126, v.Color.R);
        });
        Assert.True(g.Vertices[20].Normal.LengthSquared() > 0.99f);
    }

    [Fact]
    public void FuseDrawsOnlyTheUnburntPathAndItsWorldBoxSurvivesAnOffscreenOrigin()
    {
        var fuse = Model<FuseModel>("Fuse"); var frame = Frame(); var path = new StraightPath();
        Assert.True(fuse.TakesCarrierTime); Assert.True(fuse.WantsCarrierPath);
        var state = new ModelAnimation { Time0 = 0.5f, ClientData = path };
        fuse.Render(frame, state, Matrix4x4.CreateTranslation(-5000, 0, 0));
        Assert.True(frame.Geometry.VertexCount > 0);
        var box = fuse.Box(state, Matrix4x4.CreateTranslation(-5000, 0, 0));
        Assert.True(box.Max.X > 5100);
        frame.Geometry.Clear(); fuse.Render(frame, state with { Time0 = 1.1f }, Matrix4x4.Identity);
        Assert.Equal(0, frame.Geometry.VertexCount);
        fuse.Render(frame, state with { ClientData = null }, Matrix4x4.Identity);
        Assert.Equal(0, frame.Geometry.VertexCount);
    }

    [Fact]
    public void FuseSparksMatchTheOriginalPeriodAndSeed()
    {
        var points = new StripPoint[100];
        Assert.Equal(100, FuseModel.Sparks(new ModelAnimation { Time0 = 0.1f, Anim0 = 17 }, new Vector3(12, -30, 7), points));
        Assert.Equal(3573547007u, points[0].Color);
        Assert.Equal(new Vector3(F(1092646046), F(3254942278), F(1093396942)), points[0].Position);
        Assert.Equal(StripPoint.Break, points[0].Flags);
        Assert.Equal(1, points[2].Width);
        Assert.Equal(0, FuseModel.Sparks(new ModelAnimation(), Vector3.Zero, points));
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public void FuseTubeIsFiniteForCoincidentOrVerticalSegments(int type)
    {
        var g = new DynamicGeometry(); g.Begin(null, default, 0);
        var end = type switch { 1 => Vector3.UnitZ * 5, 2 => Vector3.UnitX * 5, _ => Vector3.Zero };
        FuseModel.Tube(g, [Vector3.Zero, end]);
        Assert.Equal(8, g.VertexCount); Assert.Equal(18, g.IndexCount);
        Assert.All(g.Vertices.ToArray(), v => Assert.True(float.IsFinite(v.Position.LengthSquared())));
    }

    [Fact]
    public void PathBoundsContainHermiteOvershootAndEverySample()
    {
        var path = new PathElement([[new(0, new(0, 0, 0), Quaternion.Identity), new(1, new(100, 0, 0), Quaternion.Identity),
            new(2, new(0, 100, 0), Quaternion.Identity), new(3, new(0, 0, 0), Quaternion.Identity)]]);
        var box = path.PositionBounds(0, false, 1)!.Value;
        Assert.True(box.Min.Y < 0);
        for (var i = 0; i <= 300; i++)
        {
            Assert.True(path.Evaluate(0, i * 0.01f, false, 1, out var matrix));
            var p = matrix.Translation;
            Assert.True(p.X >= box.Min.X - 1e-4f && p.X <= box.Max.X + 1e-4f && p.Y >= box.Min.Y - 1e-4f && p.Y <= box.Max.Y + 1e-4f);
        }
    }

    private sealed class StraightPath : IModelPath
    {
        public float Duration => 1;
        public int KeyCount => 2;
        public Box3 Bounds => new(new(-32), new(132, 32, 32));
        public bool TryMatrix(float time, out Matrix4x4 matrix) { matrix = Matrix4x4.CreateTranslation(time * 100, 0, 0); return true; }
    }
    private sealed class Materials : IProceduralMaterials
    {
        public SurfaceMaterial? Surface(string name) => null;
        public SurfaceMaterial? Texture(string name, RasterMode mode, bool depthWrite = false) => null;
        public void PrecacheTexture(string name) { }
    }
}
