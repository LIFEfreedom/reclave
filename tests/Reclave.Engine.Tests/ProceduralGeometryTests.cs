using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Models;
using Reclave.Formats.Surfaces;
using Reclave.Rendering;
using Xunit;
using PrimitiveType = Microsoft.Xna.Framework.Graphics.PrimitiveType;
using Xna = Microsoft.Xna.Framework;

namespace Reclave.Engine.Tests;

/// <summary>
/// The CPU side of procedural models (stage 5.7, step 4), without a device: the frame's dynamic
/// geometry and its batches, the original's ribbon (GameClasses.dll 10171B80) and sprites (10170550),
/// the draw priority, the camera space, the helpers of CXR_Model_Custom and the class registry.
/// </summary>
public sealed class ProceduralGeometryTests
{
    // The camera at the origin looking down +X with Z up, as the engine's objects look: right is −Y.
    private static readonly GeometryView Camera = new(Vector3.Zero, -Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX, 1000, default);

    [Fact]
    public void BatchesNumberTheirIndicesFromTheirFirstVertexAndEmptyOnesAreDropped()
    {
        var geometry = new DynamicGeometry { View = Camera };
        geometry.Begin(null, DrawPriority.TransparentAt(Vector3.Zero), 1.5f);
        geometry.End();
        geometry.Begin(null, new DrawPriority(false, 0.25f, Vector3.Zero), 2);
        geometry.Quad(Vector3.Zero, Vector3.UnitX, Vector3.One, Vector3.UnitY, 0xFF102030);
        geometry.Begin(null, DrawPriority.TransparentAt(Vector3.Zero), 3);
        geometry.Quad(Vector3.Zero, Vector3.UnitX, Vector3.One, Vector3.UnitY, 0x80FFFFFF);
        geometry.End();

        Assert.Equal(2, geometry.Batches.Count);
        Assert.Equal(8, geometry.VertexCount);
        Assert.Equal(12, geometry.IndexCount);
        var second = geometry.Batches[1];
        Assert.Equal((4, 4, 6, 6, 2, 3f), (second.FirstVertex, second.VertexCount, second.FirstIndex, second.IndexCount, second.Primitives, second.Time));
        Assert.Equal([0, 1, 3, 3, 1, 2], geometry.Indices[6..].ToArray().Select(index => (int)index));

        // ARGB to the vertex colour; the quad's UVs.
        Assert.Equal(new Xna.Color(0x10, 0x20, 0x30, 0xFF), geometry.Vertices[0].Color);
        Assert.Equal(new Xna.Vector2(1, 1), geometry.Vertices[2].Texel);

        geometry.Clear();
        Assert.Equal((0, 0, 0), (geometry.Batches.Count, geometry.VertexCount, geometry.IndexCount));
    }

    [Fact]
    public void ABatchGoesOnInANewOneBeforeItsIndicesPassSixteenBits()
    {
        var geometry = new DynamicGeometry { View = Camera, Tint = new Xna.Vector4(1, 1, 1, 0.5f) };
        geometry.Begin(null, DrawPriority.TransparentAt(Vector3.Zero), 0, PrimitiveType.LineList);
        for (var i = 0; i < 40_000; i++)
        {
            geometry.LineSegment(Vector3.Zero, 0xFFFFFFFF, Vector3.UnitX, 0xFFFFFFFF);
        }

        geometry.End();

        Assert.Equal(2, geometry.Batches.Count);
        Assert.Equal(DynamicGeometry.BatchVertices, geometry.Batches[0].VertexCount);
        Assert.Equal(80_000 - DynamicGeometry.BatchVertices, geometry.Batches[1].VertexCount);
        Assert.Equal(DynamicGeometry.BatchVertices, geometry.Batches[1].FirstVertex);
        Assert.All(geometry.Batches, batch => Assert.Equal((PrimitiveType.LineList, 0.5f), (batch.Primitive, batch.Tint.W)));
        Assert.Equal(40_000, geometry.Batches.Sum(batch => batch.Primitives));

        // The continued batch numbers its indices from 0 again.
        var tail = geometry.Batches[1];
        Assert.Equal(0, geometry.Indices[tail.FirstIndex]);
        Assert.Equal(tail.VertexCount - 1, geometry.Indices[tail.FirstIndex + tail.IndexCount - 1]);
    }

    [Fact]
    public void ASplitBatchKeepsItsRenderState()
    {
        var geometry = new DynamicGeometry { View = Camera, Tint = new Xna.Vector4(1, 1, 1, 0.5f) };
        var priority = new DrawPriority(false, 0.25f, Vector3.Zero);
        const float bias = 0.0075f;
        geometry.Begin(null, priority, 2.5f, PrimitiveType.LineList, depthBias: bias);
        for (var i = 0; i < 35_000; i++)
        {
            geometry.LineSegment(Vector3.Zero, 0xFFFFFFFF, Vector3.UnitX, 0xFFFFFFFF);
        }

        geometry.End();

        Assert.Equal(2, geometry.Batches.Count);
        Assert.All(geometry.Batches, batch => Assert.Equal(bias, batch.DepthBias));
        Assert.All(geometry.Batches, batch => Assert.Equal((PrimitiveType.LineList, 2.5f, 0.5f, 0.25f), (batch.Primitive, batch.Time, batch.Tint.W, batch.Priority.Offset)));
        Assert.All(geometry.Batches, batch => Assert.Null(batch.Material));
        Assert.Equal(0.5f, geometry.Tint.W);
    }

    [Fact]
    public void TheRibbonFacesTheCameraAndJoinsOnlySegmentsWithAlpha()
    {
        var geometry = new DynamicGeometry { View = Camera };
        geometry.Begin(null, DrawPriority.TransparentAt(Vector3.Zero), 0);

        // Up the Z axis 100 in front of the eye: alpha 0, full, full, 0 — then a second tongue after the 0.
        RibbonPoint[] points =
        [
            new(new Vector3(0, 0, 0), 0x00FFFFFF, 4, 0.5f),
            new(new Vector3(0, 0, 10), 0xFFFFFFFF, 2, 0.5f),
            new(new Vector3(0, 0, 20), 0xFFFFFFFF, 1, 0.5f),
            new(new Vector3(0, 0, 30), 0x00FFFFFF, 1, 0.5f),
            new(new Vector3(0, 0, 40), 0x00FFFFFF, 1, 0.5f),
        ];
        Assert.True(geometry.Ribbon(points, Matrix4x4.CreateTranslation(100, 0, 0), fadeAlongView: false));
        geometry.End();

        // Segments 0→1, 1→2, 2→3 (3 has no alpha but 2 has); 3→4 has none on either end.
        Assert.Equal(10, geometry.VertexCount);
        Assert.Equal(18, geometry.IndexCount);
        Assert.Equal([0, 1, 2, 1, 2, 3], geometry.Indices[..6].ToArray().Select(index => (int)index));

        // P ± w·normalize(dir × (P − eye)): dir +Z, P − eye +X, so +Y — the camera's left.
        var p1 = geometry.Vertices[2];
        var p1b = geometry.Vertices[3];
        Assert.Equal(new Xna.Vector3(100, 2, 10), p1.Position);
        Assert.Equal(new Xna.Vector3(100, -2, 10), p1b.Position);
        Assert.Equal((new Xna.Vector2(1, 1.5f), new Xna.Vector2(0, 1.5f)), (p1.Texel, p1b.Texel));
        Assert.Equal(new Xna.Vector2(1, 3.5f), geometry.Vertices[6].Texel);
    }

    [Fact]
    public void TheRibbonSkipsShortSegmentsFadesAlongTheViewAndRefusesTooManyPoints()
    {
        var geometry = new DynamicGeometry { View = Camera };
        geometry.Begin(null, DrawPriority.TransparentAt(Vector3.Zero), 0);

        // |dir|² ≤ 0.1: no segment, and nothing is kept.
        RibbonPoint[] close = [new(Vector3.Zero, 0xFFFFFFFF, 1, 0), new(new Vector3(0, 0, 0.3f), 0xFFFFFFFF, 1, 0)];
        Assert.False(geometry.Ribbon(close, Matrix4x4.CreateTranslation(100, 0, 0), false));
        Assert.Equal(0, geometry.VertexCount);

        // Flag 1: alpha · (255 − |cos(view, dir)| · 255) / 256 — at 60° from the view, cos 0.5.
        var dir = new Vector3(MathF.Cos(MathF.PI / 3), 0, MathF.Sin(MathF.PI / 3)) * 10;
        RibbonPoint[] slanted = [new(Vector3.Zero, 0xC8112233, 1, 0), new(dir, 0xC8112233, 1, 0)];
        Assert.True(geometry.Ribbon(slanted, Matrix4x4.CreateTranslation(100, 0, 0), true));
        var fade = (ulong)(255.0 - (Math.Abs(Vector3.Dot(Vector3.UnitX, Vector3.Normalize(dir))) * 255.0));
        Assert.Equal((byte)((fade * 0xC8) >> 8), geometry.Vertices[0].Color.A);
        Assert.Equal((0x11, 0x22, 0x33), (geometry.Vertices[0].Color.R, geometry.Vertices[0].Color.G, geometry.Vertices[0].Color.B));

        Assert.False(geometry.Ribbon(new RibbonPoint[256], Matrix4x4.Identity, false));
        Assert.False(geometry.Ribbon([], Matrix4x4.Identity, false));
    }

    [Fact]
    public void SpritesLieInTheScreenAsTheOriginalLaysTheirCorners()
    {
        var geometry = new DynamicGeometry { View = Camera };
        geometry.Begin(null, DrawPriority.TransparentAt(Vector3.Zero), 0);
        SpritePoint[] sprite = [new(new Vector3(100, 0, 0), 0, 8, 0xFFFFFFFF)];

        // A quad of side 8: camera (−4, −4) first — left (+Y in the world) and up (Y down in camera space).
        Assert.True(geometry.Sprites(sprite, Matrix4x4.Identity, SpriteFlags.None));
        Assert.Equal(new Xna.Vector3(100, 4, 4), geometry.Vertices[0].Position);
        Assert.Equal(new Xna.Vector3(100, -4, 4), geometry.Vertices[1].Position);
        Assert.Equal(new Xna.Vector3(100, -4, -4), geometry.Vertices[2].Position);
        Assert.Equal(new Xna.Vector3(100, 4, -4), geometry.Vertices[3].Position);

        // One triangle holding the quad: (−h, −h), (3h, −h), (−h, 3h) with UVs (0,0) (2,0) (0,2).
        Assert.True(geometry.Sprites(sprite, Matrix4x4.Identity, SpriteFlags.Triangles));
        Assert.Equal(new Xna.Vector3(100, 4, 4), geometry.Vertices[4].Position);
        Assert.Equal(new Xna.Vector3(100, -12, 4), geometry.Vertices[5].Position);
        Assert.Equal(new Xna.Vector3(100, 4, -12), geometry.Vertices[6].Position);
        Assert.Equal(new Xna.Vector2(0, 2), geometry.Vertices[6].Texel);

        // Rotation 1/8 turn: quads turn by (r − 1/8) = 0, corners on the axes at half the diagonal.
        SpritePoint[] turned = [new(new Vector3(100, 0, 0), 0.125f, 8, 0xFFFFFFFF)];
        Assert.True(geometry.Sprites(turned, Matrix4x4.Identity, SpriteFlags.Rotate));
        var half = 4 * 1.4142135f;
        AssertNear(new Vector3(100, 0, half), geometry.Vertices[7].Position);
        AssertNear(new Vector3(100, -half, 0), geometry.Vertices[8].Position);
        Assert.Equal(15, geometry.IndexCount);

        Assert.False(geometry.Sprites(new SpritePoint[513], Matrix4x4.Identity, SpriteFlags.None));
    }

    [Fact]
    public void TheSineTableIsReadInSixteenBitStepsOfATurn()
    {
        Assert.Equal((0f, 1f), DynamicGeometry.SineTable(0));
        // π/2 · 65536/2π is 16 383.99…, truncated: entry 63 blended 255/256 toward 64, as the original reads it.
        var (sin, cos) = DynamicGeometry.SineTable(Math.PI / 2);
        Assert.Equal(MFloatRandom.Sine[63] + ((MFloatRandom.Sine[64] - MFloatRandom.Sine[63]) * 255 / 256f), sin, 6);
        Assert.Equal(1f, sin, 5);
        Assert.Equal(0f, cos, 3);

        // Between two entries the low byte blends linearly: index 10 · 256 + 128 (half a 16-bit step
        // more, so the truncation keeps it).
        var (between, _) = DynamicGeometry.SineTable((2688.5 / 65536) * 2 * Math.PI);
        Assert.Equal((MFloatRandom.Sine[10] + MFloatRandom.Sine[11]) / 2, between, 5);

        // A negative angle wraps through the 16-bit index.
        var (negative, _) = DynamicGeometry.SineTable(-Math.PI / 2);
        Assert.Equal(-1f, negative, 5);
    }

    [Fact]
    public void TransparentBatchesSortFarthestFirstAndAddTheirOffset()
    {
        var near = DrawPriority.TransparentAt(new Vector3(100, 0, 0));
        var far = DrawPriority.TransparentAt(new Vector3(900, 0, 0));
        Assert.Equal(16 - 0.1f, near.Key(Camera), 5);
        Assert.Equal(16 - 0.9f, far.Key(Camera), 5);
        Assert.True(far.Key(Camera) < near.Key(Camera));

        // SU#1 · 0.01 moves a batch after one 10 units farther away… not after one 20 units nearer.
        var shifted = near with { Offset = 0.01f };
        Assert.True(shifted.Key(Camera) > DrawPriority.TransparentAt(new Vector3(95, 0, 0)).Key(Camera));
        Assert.True(shifted.Key(Camera) < DrawPriority.TransparentAt(new Vector3(85, 0, 0)).Key(Camera) + 0.0001f);

        // Opaque batches keep their offset, below every transparent one.
        Assert.Equal(0.25f, new DrawPriority(false, 0.25f, new Vector3(900, 0, 0)).Key(Camera));
    }

    [Fact]
    public void TheCameraSpaceHasXRightYDownZForward()
    {
        var view = GeometryView.Of(Xna.Matrix.CreateLookAt(new Xna.Vector3(10, 20, 30), new Xna.Vector3(110, 20, 30), Xna.Vector3.UnitZ), 500, default);
        AssertNear(new Vector3(10, 20, 30), view.Eye);
        AssertNear(Vector3.UnitX, view.Forward);
        AssertNear(-Vector3.UnitY, view.Right);
        AssertNear(Vector3.UnitZ, view.Up);

        var point = new Vector3(60, 15, 40);
        AssertNear(new Vector3(5, -10, 50), view.ToCamera(point));
        AssertNear(point, view.FromCamera(view.ToCamera(point)));
        Assert.Equal(50, view.Depth(point));
    }

    [Fact]
    public void TheTimeFadeComesInAndGoesOutOverTheFadeTime()
    {
        var model = new TestModel { FadeSeconds = 0.5f };
        Assert.Equal(1, new TestModel().FadeAt(0.1f, 0));
        Assert.Equal(0, model.FadeAt(0, 0));
        Assert.Equal(0.5f, model.FadeAt(0.25f, 0));
        Assert.Equal(1, model.FadeAt(10, 0));
        Assert.Equal(0.2f, model.FadeAt(1.9f, 2), 5);
        Assert.Equal(0, model.FadeAt(2, 2));
        Assert.Equal(0.5f, model.FadeAt(0.125f, 0, timeScale: 2));
    }

    [Fact]
    public void TheFogFadeFollowsTheDepthFog()
    {
        Assert.Equal(1, ProceduralModel.FogFade(Camera, new Vector3(5000, 0, 0)));
        var fogged = Camera with { Fog = new DepthFog(true, 100, 300, 0.8f, Xna.Vector3.Zero) };
        Assert.Equal(0, ProceduralModel.FogFade(fogged, new Vector3(-1, 0, 0)));
        Assert.Equal(0.8f, ProceduralModel.FogFade(fogged, new Vector3(50, 0, 0)), 5);
        Assert.Equal(0.4f, ProceduralModel.FogFade(fogged, new Vector3(200, 0, 0)), 5);
        Assert.Equal(0, ProceduralModel.FogFade(fogged, new Vector3(400, 0, 0)));
    }

    [Fact]
    public void HelpersGiveCatmullRomWeightsFlickerAndAttachPoints()
    {
        Assert.Equal(new Vector4(0, 1, 0, 0), ProceduralModel.CatmullRom(0));
        Assert.Equal(new Vector4(0, 0, 1, 0), ProceduralModel.CatmullRom(1));
        var w = ProceduralModel.CatmullRom(0.3f);
        Assert.Equal(1, w.X + w.Y + w.Z + w.W, 5);

        var model = new TestModel { FadeSeconds = 0 };
        var light = model.FlickerAt(0.5f, new Vector3(1, 0.6f, 0), new Vector3(0.2f, 0.2f, 0), 128, 10);
        var r = MFloatRandom.GetRand(256);
        Assert.Equal(new Vector3(1 + (0.2f * r), 0.6f + (0.2f * r), 0), light.Color);
        Assert.Equal(128 + (r * 10), light.Radius);

        var skeleton = new Skeleton([new SkeletonNode(Vector3.Zero, 0, 0, -1, -1, -1)], [], [new Vector3(1, 2, 3), new Vector3(0, 0, 9)]);
        var at = Matrix4x4.CreateTranslation(10, 0, 0);
        Assert.True(ProceduralModel.AttachPoint(skeleton, 1, at, out var point));
        Assert.Equal(new Vector3(10, 0, 9), point);
        Assert.False(ProceduralModel.AttachPoint(skeleton, 2, at, out _));
        Assert.False(ProceduralModel.AttachPoint(null, 0, at, out _));

        var a = new Vector3(-1);
        var b = new Vector3(-2);
        ProceduralModel.AttachPoints(skeleton, at, 0, 5, ref a, ref b);
        Assert.Equal((new Vector3(11, 2, 3), new Vector3(-2)), (a, b));
    }

    [Fact]
    public void TheRegistryMakesEachModelOnceWithItsParametersAndKnowsNoOtherClass()
    {
        var classes = new ProceduralModelClasses();
        var made = 0;
        classes.Add("Fire", () =>
        {
            made++;
            return new TestModel();
        });
        var registry = new ClientModelRegistry();
        classes.RegisterWith(registry);

        var fire = Assert.IsType<TestModel>(registry.Find("CTM:fire:A=1, b = two ,=3"));
        Assert.Same(fire, registry.Find("CTM:fire:A=1, b = two ,=3"));
        Assert.Equal(1, made);
        Assert.Equal(("fire", "fire:A=1, b = two ,=3"), (fire.ClassName, fire.Name));
        Assert.Equal([("A", "1"), ("B", "two"), ("2", "3")], fire.Keys);
        Assert.False(fire.TakesCarrierTime);
        Assert.Null(fire.CreateInstance(default));

        Assert.Null(registry.Find("CTM:Particles:LT=1"));
        Assert.Null(classes.Create("Smoke", ""));
    }

    [Fact]
    public void TheBoxIsTheServersOrTheCustomCube()
    {
        var classes = new ProceduralModelClasses();
        classes.Add("Fire", () => new TestModel());
        classes.Add("Nothing", () => new TestModel());

        // Fire's radius 128, as the server links it (ProceduralModelBounds); a class without a box there: ±16.
        Assert.Equal(new Box3(new Vector3(-128), new Vector3(128)), classes.Create("Fire", "")!.Box(new ModelAnimation()));
        var other = classes.Create("Nothing", "")!;
        Assert.Equal(new Box3(new Vector3(-16), new Vector3(16)), other.Box(new ModelAnimation()));
        Assert.Equal(16, other.BoundRadius(new ModelAnimation()));
    }

    private static void AssertNear(Vector3 expected, Xna.Vector3 actual) => AssertNear(expected, new Vector3(actual.X, actual.Y, actual.Z));

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"expected {expected}, got {actual}");

    [Fact]
    public void FuseStopsDrawingAndShiningAtItsDuration()
    {
        // The fuse object stays in the world after the burn: at and past the
        // duration neither the wire/sparks nor the flickering light may remain.
        var path = new StubPath();
        var model = new FuseModel();
        var geometry = new DynamicGeometry { View = Camera };
        var frame = new ProceduralFrame(geometry, new EmptyMaterials());
        ModelAnimation At(float time) => new() { Time0 = time, ClientData = path };

        model.Render(frame, At(2), Matrix4x4.Identity);
        model.RenderLights(frame, At(2), Matrix4x4.Identity);
        Assert.True(geometry.VertexCount > 0);
        Assert.Equal(1, frame.Lights.Count);

        geometry.Clear(); frame.Lights.Clear();
        model.Render(frame, At(4), Matrix4x4.Identity);
        model.RenderLights(frame, At(4), Matrix4x4.Identity);
        model.Render(frame, At(9), Matrix4x4.Identity);
        model.RenderLights(frame, At(9), Matrix4x4.Identity);
        Assert.Equal(0, geometry.VertexCount);
        Assert.Equal(0, frame.Lights.Count);
    }

    private sealed class StubPath : IModelPath
    {
        public int KeyCount => 6;
        public float Duration => 4;
        public Box3 Bounds => new(Vector3.Zero, new Vector3(200, 0, 0));

        public bool TryMatrix(float time, out Matrix4x4 matrix)
        {
            matrix = Matrix4x4.CreateTranslation(Math.Clamp(time, 0, Duration) * 50, 0, 0);
            return true;
        }
    }

    private sealed class EmptyMaterials : IProceduralMaterials
    {
        public SurfaceMaterial? Surface(string name) => null;
        public SurfaceMaterial? Texture(string name, RasterMode mode, bool depthWrite = false) => null;
        public void PrecacheTexture(string name) { }
    }

    // A model that records its keys and opens its helpers to the tests.
    private sealed class TestModel : ProceduralModel
    {
        public List<(string Key, string Value)> Keys { get; } = [];

        public float FadeSeconds
        {
            set => FadeTime = value;
        }

        public float FadeAt(float time, float duration, float timeScale = 1) =>
            Fade(new ModelAnimation { Time0 = time, Time1 = duration }, timeScale);

        public FlickerLight FlickerAt(float time, Vector3 color, Vector3 variation, float radius, float radiusVariation) =>
            Flicker(new ModelAnimation { Time0 = time }, Vector3.Zero, color, variation, radius, radiusVariation);

        public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
        {
        }

        protected override void OnCreate(string parameters) => EvaluateKeys(parameters);

        protected override void OnEvaluateKey(in ProceduralModelParameter parameter) => Keys.Add((parameter.Key, parameter.Value));
    }
}
