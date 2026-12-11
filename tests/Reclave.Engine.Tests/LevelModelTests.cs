using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;
using Reclave.Rendering;
using Xunit;
using Xna = Microsoft.Xna.Framework;

namespace Reclave.Engine.Tests;

/// <summary>
/// The level models of stage 5.7, step 6 (GameClasses.dll Fire, FireTorch, Smoke, WaterTile, Sphere)
/// on the CPU, without a device. The values marked "emulator" are the original's, taken by executing
/// its code (analysis/work/stage57/step6/emu, golden/fire.json and smoke.json).
/// </summary>
public sealed class LevelModelTests
{
    private static readonly GeometryView Camera = new(new Vector3(0, -300, 120), Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, 4000, default);

    private static readonly ProceduralModelClasses Classes = ProceduralModelClasses.CreateDefault();

    private static T Create<T>(string className, string parameters = "")
        where T : ProceduralModel => Assert.IsType<T>(Classes.Create(className, parameters));

    private static float F(uint bits) => BitConverter.UInt32BitsToSingle(bits);

    private static void AssertNear(Vector3 expected, Xna.Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, new Vector3(actual.X, actual.Y, actual.Z)) < 1e-3f, $"expected {expected}, got {actual}");

    private static ModelAnimation LevelFire(float time, short anim1 = 0x0810, float tongues = 8, float seed = 0, uint colors3 = uint.MaxValue) => new()
    {
        Time0 = time,
        Anim1 = anim1,
        Attribute0 = tongues,
        Attribute1 = seed,
        Colors0 = 0xFFAFAFFF,
        Colors3 = colors3,
    };

    [Fact]
    public void FireTonguesAreTheOriginalsBitForBit()
    {
        var fire = Create<FireModel>("Fire");
        var points = new RibbonPoint[256];

        // emulator: level_a1_0810_t0.05 — 8 tongues, three points each, the middle one 0x19 of alpha.
        Assert.Equal(24, fire.Tongues(Camera, LevelFire(0.05f), Matrix4x4.Identity, points));
        Assert.Equal(new RibbonPoint(Vector3.Zero, 0x00AFAFFF, 8, F(0x3DCFA66C)), points[0]);
        Assert.Equal(new RibbonPoint(new Vector3(F(0x3FD0E331), F(0xBF090857), F(0x4178BB04)), 0x19FFFFFF, F(0x40B0A3D7), F(0x3DCFA66C)), points[1]);
        Assert.Equal(new RibbonPoint(new Vector3(F(0x4026C846), F(0xC041EAC6), F(0x41FA816E)), 0x00FFFFFF, F(0x40428F5C), F(0x3E7D2F56)), points[23]);

        // emulator: attr1_142.0 at 0.8 s — another seed; the fade is 1, so the middle alpha is 0x80
        // (A · fade ≥ 128 converts to the integer indefinite).
        Assert.Equal(24, fire.Tongues(Camera, LevelFire(0.8f, seed: 142), Matrix4x4.Identity, points));
        Assert.Equal(new Vector3(F(0xBF9CCF4F), F(0x3EA05BF4), F(0x419DB145)), points[1].Position);
        Assert.Equal(0x80FFFFFFu, points[1].Color);
        Assert.Equal(F(0xBF2BD6B4), points[23].V);
    }

    [Fact]
    public void FireWithHeightsInColors3FillsTheEllipseAndSkipsTheCorners()
    {
        var fire = Create<FireModel>("Fire");
        var points = new RibbonPoint[256];

        // emulator: colors3_1200A_a0_4040 — a 64 × 64 rectangle, heights 10…32: 6 of 8 tongues inside the ellipse.
        var animation = LevelFire(2.2f, colors3: 0x0001200A) with { Anim0 = 0x4040 };
        Assert.Equal(18, fire.Tongues(Camera, animation, Matrix4x4.Identity, points));
        Assert.Equal(new Vector3(F(0xC19D073A), F(0x419E133C), 0), points[0].Position);
        Assert.Equal(new Vector3(F(0x413CEAD1), F(0x41B75FEB), F(0x42053031)), points[17].Position);
    }

    [Fact]
    public void FireFadesInAndOutAndDrawsNothingOutOfRange()
    {
        var fire = Create<FireModel>("Fire");
        var points = new RibbonPoint[256];
        Assert.Equal(0, fire.Tongues(Camera, LevelFire(0), Matrix4x4.Identity, points));

        // emulator: duration3_t2.8 — 0.2 s before the end the middle alpha is 0x66 (0xFF · 0.4).
        var ending = new ModelAnimation { Time0 = 2.8f, Time1 = 3, Anim1 = 0x0810, Attribute0 = 8, Colors0 = 0xFFF0790D, Colors1 = 0xFFFD9800, Colors2 = 0xFFFAC767 };
        Assert.Equal(24, fire.Tongues(Camera, ending, Matrix4x4.Identity, points));
        Assert.Equal(0x66FD9800u, points[1].Color);
        Assert.Equal(0x00FAC767u, points[2].Color);
        Assert.Equal(0, fire.Tongues(Camera, ending with { Time0 = 3 }, Matrix4x4.Identity, points));

        // ANIMATTR0 0 is 15 tongues; above 85 nothing.
        Assert.Equal(45, fire.Tongues(Camera, LevelFire(1, tongues: 0), Matrix4x4.Identity, points));
        Assert.Equal(255, fire.Tongues(Camera, LevelFire(1, tongues: 85), Matrix4x4.Identity, points));
        Assert.Equal(0, fire.Tongues(Camera, LevelFire(1, tongues: 86), Matrix4x4.Identity, points));
        Assert.Equal(0, fire.Tongues(Camera, LevelFire(1, tongues: 1431655808), Matrix4x4.Identity, points)); // · 3 is 128 in 32 bits.
    }

    [Fact]
    public void FireIsARibbonOfInferno0AddedByAlpha()
    {
        var fire = Create<FireModel>("Fire");
        Assert.Equal(["INFERNO0"], fire.PrecacheTextures);
        var materials = new RecordingMaterials();
        var frame = new ProceduralFrame(new DynamicGeometry { View = Camera }, materials);
        fire.Render(frame, LevelFire(1), Matrix4x4.CreateTranslation(10, 20, 30));
        frame.Geometry.End();
        Assert.Equal(("INFERNO0", (RasterMode)5, false), materials.Textures.Single());
        Assert.Equal(48, frame.Geometry.VertexCount);
        Assert.True(frame.Geometry.Batches.Single().Priority.Transparent);
    }

    [Fact]
    public void FireTorchBurnsAtTheCarriersAttachPointWithItsOwnColours()
    {
        var torch = Create<FireTorchModel>("FireTorch", "100,2,1");
        Assert.Equal((2, 100f, 1f), (torch.Point, torch.LightRadius, torch.LightIntensity));
        var plain = Create<FireTorchModel>("FireTorch");
        Assert.Equal((1, 256f, 0f), (plain.Point, plain.LightRadius, plain.LightIntensity));
        Assert.Equal(1f, Create<FireTorchModel>("FireTorch", "50,1,-3").LightIntensity);

        var materials = new RecordingMaterials();
        var frame = new ProceduralFrame(new DynamicGeometry { View = Camera }, materials);
        torch.Render(frame, new ModelAnimation { Time0 = 1 }, Matrix4x4.Identity);
        frame.Geometry.End();
        Assert.Equal(0, frame.Geometry.VertexCount);

        var skeleton = new Formats.Models.Skeleton([new Formats.Models.SkeletonNode(Vector3.Zero, 0, 0, -1, -1, -1)], [], [Vector3.Zero, Vector3.Zero, new Vector3(0, 0, 40)]);
        torch.Render(frame, new ModelAnimation { Time0 = 1, Skeleton = skeleton }, Matrix4x4.CreateTranslation(100, 0, 0));
        frame.Geometry.End();
        var vertices = frame.Geometry.Vertices;
        Assert.NotEqual(0, vertices.Length);
        Assert.All(vertices.ToArray(), v => Assert.InRange(Vector3.Distance(new Vector3(v.Position.X, v.Position.Y, v.Position.Z), new Vector3(100, 0, 40)), 0, 16));
    }

    [Fact]
    public void SmokePuffsAreTheOriginalsBitForBit()
    {
        var puffs = new SpritePoint[128];
        var kamzara = new ModelAnimation { Time0 = 12.5f, Anim0 = 10260, Anim1 = unchecked((short)0x8040), Colors0 = 0xFF773800, Colors1 = 0x01000028, Colors2 = 0x00040000, Colors3 = 16 };
        var view = Camera with { Forward = new Vector3(6.030208312509488e-17f, 0.984807753012208f, -0.17364817766693033f) };

        // emulator: kamzara_t12.5 — 316 away: 4096 / 316 = 12, below the least 20.
        Assert.Equal(20, SmokeModel.Puffs(view, kamzara, Matrix4x4.Identity, puffs));
        Assert.Equal(new SpritePoint(new Vector3(F(0xC1B8FD93), F(0xC2005686), F(0x4376C64B)), F(0xBD566D9C), F(0xC3BDAC28), 0x00773800), puffs[0]);
        Assert.Equal(new SpritePoint(new Vector3(F(0x40D56188), F(0xBEA809E3), F(0x4275C3F9)), F(0xBDD688AB), F(0xC37D6A50), 0xD3773800), puffs[19]);

        // emulator: depth_150.0 — 4096 / 150 = 27.3: 27 puffs, the last one faded by 0.3.
        var near = new GeometryView(new Vector3(0, -150, 0), Vector3.UnitX, Vector3.UnitZ, new Vector3(6.123233995736766e-17f, 1, 0), 4000, default);
        Assert.Equal(27, SmokeModel.Puffs(near, kamzara with { Time0 = 3.3f, Anim1 = 0 }, Matrix4x4.Identity, puffs));
        Assert.Equal(new Vector3(F(0x402D7BA4), F(0x3DE0A3C2), F(0x433DC3E2)), puffs[26].Position);
        Assert.Equal(0x08773800u, puffs[26].Color);
    }

    [Fact]
    public void SmokeDefaultsAndItsTexture()
    {
        var smoke = Create<SmokeModel>("Smoke");
        Assert.Equal(["SMOKE01"], smoke.PrecacheTextures);
        Assert.Equal(new Box3(new Vector3(-256), new Vector3(256)), smoke.Box(new ModelAnimation()));
        var puffs = new SpritePoint[128];

        // All defaults: 30 puffs at most, 10 at least; far away the least, all of size 40 to 120.
        var far = Camera with { Eye = new Vector3(0, -5000, 0), Forward = Vector3.UnitY };
        Assert.Equal(10, SmokeModel.Puffs(far, new ModelAnimation { Time0 = 1 }, Matrix4x4.Identity, puffs));
        Assert.All(puffs[..10], p => Assert.InRange(p.Size, 40, 120));
        Assert.Equal(30, SmokeModel.Puffs(Camera with { Eye = new Vector3(0, -50, 0), Forward = Vector3.UnitY }, new ModelAnimation { Time0 = 1 }, Matrix4x4.Identity, puffs));
    }

    [Fact]
    public void WaterTileParsesBothFormsAndMakesItsGrid()
    {
        var lava = Create<WaterTileModel>("WaterTile", "2048,8,Elm6lava,3,6");
        Assert.Equal("Elm6lava", lava.SurfaceName);
        Assert.Equal(["Elm6lava"], lava.PrecacheSurfaces);
        Assert.Equal(new Box3(new Vector3(-1024, -1024, -48), new Vector3(1024, 1024, 48)), lava.Box(new ModelAnimation()));
        Assert.Equal(WaterTileModel.DefaultSurface, Create<WaterTileModel>("WaterTile", "250,2").SurfaceName);
        Assert.Equal("zurlake", Create<WaterTileModel>("WaterTile2", "zurlake,2,480,480,3,3,,,6,6,8,8").SurfaceName);

        // Far away each edge has the least density, 3: four columns and rows of vertices.
        var geometry = new DynamicGeometry { View = Camera with { Eye = new Vector3(0, 0, 50_000) } };
        geometry.Begin(null, default, 0);
        lava.Build(geometry, geometry.View, 1, Matrix4x4.Identity);
        geometry.End();
        Assert.Equal((4, 4), lava.LastGrid);
        Assert.Equal(16, geometry.VertexCount);
        Assert.Equal(2 * 3 * 3 * 3, geometry.IndexCount);

        // Near, the most, 6, less 1: five steps, six of each; the waves stay within 1.53 · amplitude.
        geometry.Clear();
        geometry.View = Camera with { Eye = new Vector3(0, 0, 200) };
        geometry.Begin(null, default, 0);
        lava.Build(geometry, geometry.View, 1, Matrix4x4.Identity);
        geometry.End();
        Assert.Equal((6, 6), lava.LastGrid);
        Assert.All(geometry.Vertices.ToArray(), v => Assert.InRange(v.Position.Z, -8 * 1.531f, 8 * 1.531f));
        Assert.All(geometry.Vertices.ToArray(), v => Assert.InRange(v.Position.X, -1024, 1024));
    }

    [Fact]
    public void LitWaterTileSamplesTheBakedLightAtEveryVertex()
    {
        // A probe dark at the centre and lit elsewhere: the lava of Outland_Wastes at (768, 3584)
        // went black whole with one sample in the middle; each vertex now takes its own.
        var lava = Create<WaterTileModel>("WaterTile", "2048,0,Elm6lava,3,6");
        var lit = new Reclave.Formats.Worlds.BspLightSample(new Vector3(0.5f), Vector3.Zero, 255f / 512);
        Reclave.Formats.Worlds.BspLightSample Probe(Vector3 at) => at.Length() < 100 ? default : lit;
        var geometry = new DynamicGeometry { View = Camera with { Eye = new Vector3(0, 0, 50_000) } };
        geometry.Begin(null, default, 0);
        lava.Build(geometry, geometry.View, 1, Matrix4x4.Identity, lighting: true, modelLight: Probe);
        geometry.End();
        Assert.Equal(16, geometry.VertexCount);
        Assert.All(geometry.Vertices.ToArray(), v => Assert.InRange(v.Color.R, 126, 128));
    }

    [Fact]
    public void WaterTileWavesJoinBetweenNeighbours()
    {
        var tile = Create<WaterTileModel>("WaterTile", "512,8");
        var view = Camera with { Eye = new Vector3(0, 0, 100_000) };
        float EdgeHeight(Vector3 origin, float x)
        {
            var geometry = new DynamicGeometry { View = view };
            geometry.Begin(null, default, 0);
            tile.Build(geometry, view, 2.5f, Matrix4x4.CreateTranslation(origin));
            geometry.End();
            return geometry.Vertices.ToArray().Where(v => Math.Abs(v.Position.X - x) < 0.01f && Math.Abs(v.Position.Y - origin.Y) < 0.01f).Single().Position.Z;
        }

        // The right edge of the tile at 0 and the left edge of its neighbour at 512 lie at x = 256.
        Assert.Equal(EdgeHeight(Vector3.Zero, 256), EdgeHeight(new Vector3(512, 0, 0), 256), 2);
    }

    [Fact]
    public void FlatWaterCarriesBothTextureDirectionsThroughModelRotation()
    {
        var tile = Create<WaterTileModel>("WaterTile", "64,0");
        var geometry = new DynamicGeometry { View = Camera };
        geometry.Begin(null, default, 0);
        tile.Build(geometry, Camera, 0, Matrix4x4.CreateRotationZ(MathF.PI / 2));
        geometry.End();
        Assert.NotEmpty(geometry.Vertices.ToArray());
        Assert.All(geometry.Vertices.ToArray(), vertex =>
        {
            Assert.InRange(Microsoft.Xna.Framework.Vector3.Distance(vertex.Tangent, -Microsoft.Xna.Framework.Vector3.UnitX), 0, 1e-6f);
            Assert.InRange(Microsoft.Xna.Framework.Vector3.Distance(vertex.Binormal, Microsoft.Xna.Framework.Vector3.UnitY), 0, 1e-6f);
            Assert.Equal(Microsoft.Xna.Framework.Vector3.UnitZ, vertex.Normal);
        });
    }

    [Fact]
    public void SphereMeshHasTheOriginalsVerticesAndTriangles()
    {
        var sphere = Create<SphereModel>("Sphere", "SU=spheremap01,SEG=8,SID=18,RA0=60,RA1=70,RA2=0.4,RA3=0.2,RO0=0 0 1,SCL=1 1 0.5,TX1=2,CO0=0xddAE4B2B,CO1=0x00505050,CO2=1,CO3=5");
        Assert.Equal((8, 18, "spheremap01"), (sphere.Segments, sphere.Sides, sphere.Surface));
        var frame = new ProceduralFrame(new DynamicGeometry { View = Camera }, new RecordingMaterials());
        sphere.Render(frame, new ModelAnimation { Time0 = 1 }, Matrix4x4.Identity);
        frame.Geometry.End();

        // 18 + 7 · 19 + 18 vertices; 18 · (2 · 8 − 2) triangles.
        Assert.Equal(169, frame.Geometry.VertexCount);
        Assert.Equal(3 * 18 * 14, frame.Geometry.IndexCount);

        // Radius 60…70 squashed to half along Z by SCL; colour around 0xAE4B2B with alpha 0xDD.
        foreach (var v in frame.Geometry.Vertices)
        {
            var p = new Vector3(v.Position.X, v.Position.Y, v.Position.Z);
            Assert.InRange(new Vector2(p.X, p.Y).Length(), 0, 70.01f);
            Assert.InRange(Math.Abs(p.Z), 0, 35.01f);
            Assert.InRange(v.Color.R, 0xAE - 0x29, 0xAE + 0x29);
        }

        // Turning by RO0 moves the vertices; the same time gives the same mesh.
        var again = new ProceduralFrame(new DynamicGeometry { View = Camera }, new RecordingMaterials());
        sphere.Render(again, new ModelAnimation { Time0 = 1 }, Matrix4x4.Identity);
        again.Geometry.End();
        Assert.Equal(frame.Geometry.Vertices.ToArray(), again.Geometry.Vertices.ToArray());
    }

    [Fact]
    public void SphereCullsortDrawsATurnedOverCopyAfterwards()
    {
        var sphere = Create<SphereModel>("Sphere", "SU=MindEnv,SEG=4,SID=4,FLG=cullsort+postscale");
        var frame = new ProceduralFrame(new DynamicGeometry { View = Camera }, new RecordingMaterials());
        sphere.Render(frame, new ModelAnimation { Time0 = 1 }, Matrix4x4.Identity);
        frame.Geometry.End();
        var batches = frame.Geometry.Batches;
        Assert.Equal(2, batches.Count);
        Assert.Equal(0.02f, batches[1].Priority.Offset - batches[0].Priority.Offset, 5);
        var indices = frame.Geometry.Indices.ToArray();
        var first = batches[0];
        var second = batches[1];
        Assert.Equal(indices[first.FirstIndex], indices[second.FirstIndex]);
        Assert.Equal(indices[first.FirstIndex + 1], indices[second.FirstIndex + 2]);

        // FT 0: invisible at time 0.
        var zero = new ProceduralFrame(new DynamicGeometry { View = Camera }, new RecordingMaterials());
        sphere.Render(zero, new ModelAnimation { Time0 = 0 }, Matrix4x4.Identity);
        zero.Geometry.End();
        Assert.All(zero.Geometry.Vertices.ToArray(), v => Assert.Equal(0, v.Color.A));
    }

    [Fact]
    public void TheRegistryKnowsTheLevelModels()
    {
        Assert.Contains("Fire", Classes.Names);
        Assert.Contains("firetorch", Classes.Names, StringComparer.OrdinalIgnoreCase);
        Assert.IsType<WaterTileModel>(Classes.Create("WATERTILE2", "x"));
        Assert.IsType<SmokeModel>(Classes.Create("smoke", ""));
        Assert.IsType<SphereModel>(Classes.Create("Sphere", ""));
    }

    [Fact]
    public void LeafDripperLeavesAreTheOriginals()
    {
        // emulator: c3_20040100_p128_t4.75 — 256 × 256, 16 slots, leaves of 256 / 35 + 7 s, chance 128/255.
        var leaves = Create<LeafDripperModel>("LeafDripper");
        Assert.Equal(["Leaf01"], leaves.PrecacheSurfaces);
        var geometry = new DynamicGeometry { View = Camera };
        geometry.Begin(null, default, 0);
        leaves.Build(geometry, new ModelAnimation { Time0 = 4.75f, Attribute0 = 128, Colors3 = 0x20040100 }, Matrix4x4.Identity);
        geometry.End();
        Assert.Equal(228, leaves.LastLeaves);
        Assert.Equal(912, geometry.VertexCount);
        var v = geometry.Vertices;
        AssertNear(new Vector3(F(0xC2EDDC87), F(0x4144A5C6), F(0x3E9AC9AA)), v[0].Position);
        AssertNear(new Vector3(F(0x42E2845E), F(0xC18B3A21), F(0xC37FB17A)), v[911].Position);
        Assert.Equal((byte)0x60, v[0].Color.A);
        Assert.Equal(512, Create<LeafDripperModel>("LeafDripper", "Leaf02").BoundRadius(new ModelAnimation { Colors3 = 0x20040100 }));
    }

    // ReviewV10 R-3.
    [Fact]
    public void AFrameOfLeavesAllocatesNothing()
    {
        var leaves = Create<LeafDripperModel>("LeafDripper");
        var geometry = new DynamicGeometry { View = Camera };
        var (silent, report) = FrameAllocationTests.Measure(() =>
        {
            geometry.Clear();
            geometry.Begin(null, default, 0);
            leaves.Build(geometry, new ModelAnimation { Time0 = 4.75f, Attribute0 = 128, Colors3 = 0x20040100 }, Matrix4x4.Identity);
            geometry.End();
        });
        Assert.True(silent, report);
    }

    [Fact]
    public void DustCloudPuffsAreTheOriginalsBitForBit()
    {
        // emulator: t0.7_a17 — ten puffs of size 64 from anim0 17 on, 0.7 s into a duration of 2.
        var view = new GeometryView(new Vector3(0, -150, 40), new Vector3(1, -6.123233995736766e-17f, 0), Vector3.UnitZ,
            new Vector3(6.030208312509488e-17f, 0.984807753012208f, -0.17364817766693033f), 4000, default);
        var puffs = new SpritePoint[10];
        var animation = new ModelAnimation { Time0 = 0.7f, Time1 = 2, Anim0 = 17, Anim1 = 64, Colors0 = 0xC0A08060 };
        Assert.Equal(10, DustCloudModel.Puffs(view, animation, Matrix4x4.Identity, puffs));
        Assert.Equal(new SpritePoint(new Vector3(F(0xBFC4A7A2), F(0xC04C1519), F(0x404B2F82)), F(0x3F00FAE2), F(0x41FDFB63), 0x32A08060), puffs[0]);
        Assert.Equal(new SpritePoint(new Vector3(F(0xC1301EA2), F(0x3FCBAB6C), F(0x40921A04)), F(0x3EFEB95E), F(0x4236A085), 0x33A08060), puffs[9]);

        // After the duration nothing; beyond 300 of depth every puff is gone.
        Assert.Equal(0, DustCloudModel.Puffs(view, animation with { Time0 = 2.5f }, Matrix4x4.Identity, puffs));
        Assert.Equal(0, DustCloudModel.Puffs(view with { Eye = new Vector3(0, -400, 0) }, animation, Matrix4x4.Identity, puffs));
    }

    [Fact]
    public void ElectricBoltIsTheOriginalsAndDrawsOneStrip()
    {
        // emulator: t1.7_a77 — 33 points along −X, 100 long, the ends without alpha.
        var bolt = Create<ElectricModel>("Electric", "Electric1,100,1");
        var points = new StripPoint[50];
        var animation = new ModelAnimation { Time0 = 1.7f, Anim0 = 77, Anim1 = 1000 };
        Assert.Equal(33, bolt.Points(animation, points));
        Assert.Equal(new StripPoint(Vector3.Zero, 0x00FFFFFF, F(0x412CCCCD), 0, 0), points[0]);
        Assert.Equal(new StripPoint(new Vector3(F(0xC2480000), F(0x3C23BB41), F(0xBCA76323)), 0xFFFFFFFF, F(0x42070001), 0.5f, 0), points[16]);
        Assert.Equal(new Vector3(-100, 0, 0), points[32].Position);

        // One strip of 33 points: 66 vertices, 64 triangles.
        var geometry = new DynamicGeometry { View = Camera };
        geometry.Begin(null, default, 0);
        Assert.True(geometry.Strips(points.AsSpan(0, 33), Matrix4x4.Identity, StripFlags.None));
        geometry.End();
        Assert.Equal((66, 64 * 3), (geometry.VertexCount, geometry.IndexCount));

        // A break starts another strip at point 10: no triangles between points 9 and 10.
        points[10] = points[10] with { Flags = StripPoint.Break };
        geometry.Clear();
        geometry.Begin(null, default, 0);
        geometry.Strips(points.AsSpan(0, 33), Matrix4x4.Identity, StripFlags.None);
        geometry.End();
        Assert.Equal(66, geometry.VertexCount);
        Assert.Equal(62 * 3, geometry.IndexCount);
    }

    [Fact]
    public void ButterflyWingsRiseWithTimeAndTakeTheLight()
    {
        var butterfly = Create<ButterflyModel>("Butterfly", "butterfly03");
        Assert.Equal("butterfly03", butterfly.Surface);
        Assert.Equal(ButterflyModel.DefaultSurface, Create<ButterflyModel>("Butterfly").Surface);
        Assert.Equal(0.6123724f, butterfly.BoundRadius(new ModelAnimation { Anim0 = 1 }), 5);

        var frame = new ProceduralFrame(new DynamicGeometry { View = Camera }, new RecordingMaterials()) { Light = _ => new Vector3(0.5f) };
        butterfly.Render(frame, new ModelAnimation { Anim0 = 10, Time0 = 0 }, Matrix4x4.Identity);
        frame.Geometry.End();
        var flat = frame.Geometry.Vertices.ToArray();
        Assert.Equal(6, flat.Length);
        Assert.All(flat, v => Assert.Equal(0, v.Position.Z, 5));
        Assert.Equal(new Xna.Vector3(2.5f, 5, 0), flat[1].Position);

        // Light 0.5 × 1.7 = 216 of 255.
        Assert.Equal((byte)216, flat[0].Color.R);
        Assert.Equal((byte)255, flat[0].Color.A);

        frame.Geometry.Clear();
        butterfly.Render(frame, new ModelAnimation { Anim0 = 10, Time0 = 1 }, Matrix4x4.Identity);
        frame.Geometry.End();
        Assert.True(frame.Geometry.Vertices[1].Position.Z > 4.9f);
    }

    [Fact]
    public void SpriteIsOneTurningQuadOfTwiceAnim0()
    {
        var sprite = Create<SpriteModel>("Sprite", "S_Rocket,64");
        Assert.Equal(("S_Rocket", 64f), (sprite.Surface, sprite.Size));
        Assert.Equal(128f, Create<SpriteModel>("Sprite", "S_Spark01").Size);
        var record = SpriteModel.Sprite(new ModelAnimation { Time0 = 2, Anim0 = 5, Anim1 = 3, Attribute0 = 0.25f, Attribute1 = 0.5f, Colors0 = 0x80FF0000 }, sprite.Size);
        Assert.Equal(new SpritePoint(Vector3.Zero, 1.25f, 16, 0x80FF0000), record);
        Assert.Equal(64, SpriteModel.Sprite(new ModelAnimation(), sprite.Size).Size);
    }

    [Fact]
    public void WallmarksCutTheMarkToTheFaceAndFadeWithDistance()
    {
        // A floor 100 × 100 at z 0 facing up (clockwise seen from above), and a mark 10 above it at x 40
        // whose Z points up out of it.
        Vector3[] floor = [new(-50, -50, 0), new(-50, 50, 0), new(50, 50, 0), new(50, -50, 0)];
        var mark = new Matrix4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 40, 0, 10, 1);
        var request = new WallmarkRequest("S_BLOODSTAIN1", mark, 40, 40, 0, 0);
        var polygon = Wallmarks.CutFace(floor, request);
        Assert.NotNull(polygon);

        // The square 20…60 × −20…20 cut at the floor's edge x = 50, lying on the plane z = 0.
        Assert.Equal(4, polygon.Points.Length);
        Assert.All(polygon.Points, p => Assert.Equal(0, p.Position.Z, 4));
        Assert.Equal(Vector3.UnitZ, polygon.Normal);
        Assert.Equal(50, polygon.Points.Max(p => p.Position.X), 4);
        Assert.Equal(20, polygon.Points.Min(p => p.Position.X), 4);

        // 10 of 40 from the mark's plane: alpha (1 − 0.25) · 255, flat on: no slant fade.
        Assert.All(polygon.Points, p => Assert.Equal(191u, p.Color >> 24));

        // White with flag 1; facing away or beyond the tolerance, nothing.
        Assert.All(Wallmarks.CutFace(floor, request with { Flags = 1 })!.Points, p => Assert.Equal(0xFFFFFFFF, p.Color));
        Assert.Null(Wallmarks.CutFace([.. floor.Reverse()], request));
        Assert.Null(Wallmarks.CutFace(floor, request with { Matrix = mark with { M43 = 50 } }));
    }

    [Fact]
    public void WallmarkTouchingCurvedTriangleAtOneCornerDoesNotCreateSliver()
    {
        // Iellon_Dungeon, bloodpool02 объекта 470: след касается угла
        // физического треугольника, но не покрывает его площадь.
        Vector3[] triangle = [new(-399.5f, -1628.5f, -608), new(-382, -1602, -608), new(-354, -1630, -608)];
        var matrix = new Matrix4x4(0, 1, 0, 0, -1, 0, 1.19209275e-7f, 0,
            1.19209275e-7f, 0, 1, 0, -388, -1572, -604, 1);
        var request = new WallmarkRequest("bloodpool02", matrix, 60, 60, 0, 0);
        Assert.Null(Wallmarks.CutFace(triangle, request));
    }

    [Fact]
    public void DisablingWallmarksHidesGeometryAndRetainsOriginalLevelProjection()
    {
        var marks = new Wallmarks();
        var geometry = new DynamicGeometry { View = Camera };
        var model = TestBsp.Room();
        var request = new WallmarkRequest("S_BLOODSTAIN1", Matrix4x4.CreateTranslation(0, 0, 1), 40, 4, 0, 0);
        marks.Add(model, request, null);
        Assert.True(marks.Count > 0);
        marks.Emit(geometry); geometry.End();
        Assert.True(geometry.VertexCount > 0); Assert.True(geometry.IndexCount > 0);
        var firstCount = marks.Count;
        var firstVertices = geometry.VertexCount;
        geometry.Clear();
        marks.Emit(geometry, enabled: false); geometry.End();
        Assert.Equal(firstCount, marks.Count); Assert.Equal(0, geometry.VertexCount); Assert.Equal(0, geometry.IndexCount); Assert.Empty(geometry.Batches);
        marks.Add(model, request with { Matrix = Matrix4x4.CreateTranslation(50, 0, 1) }, null);
        Assert.Equal(firstCount * 2, marks.Count);
        marks.Emit(geometry, enabled: false); geometry.End();
        Assert.Equal(0, geometry.VertexCount);
        marks.Emit(geometry); geometry.End();
        Assert.Equal(firstVertices * 2, geometry.VertexCount); Assert.True(geometry.IndexCount > 0);
        marks.Clear(); geometry.Clear(); marks.Emit(geometry); geometry.End();
        Assert.Equal(0, marks.Count); Assert.Equal(0, geometry.VertexCount); Assert.Empty(geometry.Batches);
    }

    [Fact]
    public void PortalViewHidesWallmarkGeometryWithoutDeletingItsRecords()
    {
        var marks = new Wallmarks(); var geometry = new DynamicGeometry { View = Camera };
        marks.Add(TestBsp.Room(), new WallmarkRequest("S_BLOODSTAIN1", Matrix4x4.CreateTranslation(0, 0, 1), 40, 4, 0, 0), null);
        Assert.True(marks.Count > 0); var count = marks.Count;
        marks.Emit(geometry, visible: box => box.Min.Z > 100); geometry.End();
        Assert.Equal(0, geometry.VertexCount); Assert.Equal(count, marks.Count);
        marks.Emit(geometry, visible: _ => true); geometry.End();
        Assert.True(geometry.VertexCount > 0); Assert.Equal(count, marks.Count);
    }

    [Fact]
    public void WallmarksPlaneOfThreePointsFollowsTheOriginalsWinding()
    {
        // 10063D20 with the points 0, 2, 1 of a polygon: (p2 − p0) × (p1 − p0), so clockwise from above faces up.
        var (normal, d) = Wallmarks.PlaneOf(new Vector3(0, 0, 5), new Vector3(10, 10, 5), new Vector3(0, 10, 5));
        Assert.Equal(Vector3.UnitZ, normal);
        Assert.Equal(-5, d);
        Assert.Equal((Vector3.Zero, 0f), Wallmarks.PlaneOf(Vector3.One, Vector3.One, Vector3.One));
    }

    [Fact]
    public void WallmarksCutCurvedCellsAsTwoTrianglesWhenTheirCentreIsInALeaf()
    {
        // A flat grid of 2 × 1 cells, 10 units each, in z = 0 with u along X and v along Y; a mark 5
        // above at (10, 5), 8 across: it covers 6…14 × 1…9 over both cells.
        Vector3[] points = [new(0, 0, 0), new(0, 10, 0), new(10, 0, 0), new(10, 10, 0), new(20, 0, 0), new(20, 10, 0)];
        var face = new Wallmarks.CurvedFace(2, 1, points, Vector3.Zero, new Vector3(20, 10, 0), 0);
        var mark = new Matrix4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 10, 5, 5, 1);
        var request = new WallmarkRequest("S_BLOODSTAIN1", mark, 8, 10, 1, 0);
        var asked = new List<Vector3>();
        var result = new List<Wallmarks.Polygon>();
        Wallmarks.CutCurved(face, new Vector3(6, 1, -5), new Vector3(14, 9, 15), request, point => { asked.Add(point); return true; }, result);

        // The leaf is asked one unit out of each cell's centre along Z; each triangle of each cell takes a piece.
        Assert.Equal([new Vector3(5, 5, 1), new Vector3(15, 5, 1)], asked);
        Assert.Equal(4, result.Count);
        Assert.All(result, polygon => Assert.Equal(Vector3.UnitZ, polygon.Normal));
        Assert.Equal(64, result.Sum(polygon => Area(polygon.Points)), 3);

        // A cell whose centre is in no leaf takes nothing.
        result.Clear();
        Wallmarks.CutCurved(face, new Vector3(6, 1, -5), new Vector3(14, 9, 15), request, point => point.X > 10, result);
        Assert.Equal(2, result.Count);
        Assert.All(result, polygon => Assert.All(polygon.Points, p => Assert.True(p.Position.X >= 10 - 1e-4f)));

        static float Area(Wallmarks.MarkPoint[] polygon)
        {
            var twice = 0f;
            for (var i = 0; i < polygon.Length; i++)
            {
                var (a, b) = (polygon[i].Position, polygon[(i + 1) % polygon.Length].Position);
                twice += (a.X * b.Y) - (b.X * a.Y);
            }

            return Math.Abs(twice) * 0.5f;
        }
    }

    [Fact]
    public void WallmarkRingKeepsTheNewest384Vertices()
    {
        // AddVertices 100C5110: the oldest records leave until the new one fits in 384
        // vertices and 95 records. ReviewV4 #242 (#151): the ring stores the vertices
        // itself, so the frame's marks wrap around it many times here - what it draws
        // must still be exactly the newest polygons in the order they came.
        Assert.Equal(95, Wallmarks.RingRecords);
        var ring = new Wallmarks();
        Assert.Equal(0, ring.Count);
        var model = TestBsp.Room();
        var expected = new List<Wallmarks.Polygon>();
        for (var i = 0; i < 300; i++)
        {
            // Some marks reach a wall and are cut there: the polygons differ in size.
            var request = new WallmarkRequest("S_BLOODSTAIN1", Matrix4x4.CreateTranslation(-95 + (i * 37 % 190), -95 + (i * 53 % 190), 1), 40, 4, 0, 0);
            ring.Add(model, request, null);
            var polygons = new List<Wallmarks.Polygon>();
            Wallmarks.Project(model, request, polygons);
            foreach (var polygon in polygons)
            {
                expected.Add(polygon);
                while (expected.Sum(p => p.Points.Length) > Wallmarks.RingVertices || expected.Count > Wallmarks.RingRecords) { expected.RemoveAt(0); }
            }
        }

        Assert.Equal(expected.Count, ring.Count);
        var geometry = new DynamicGeometry { View = Camera };
        ring.Emit(geometry);
        geometry.End();
        var points = expected.SelectMany(polygon => polygon.Points).ToArray();
        Assert.Equal(points.Length, geometry.VertexCount);
        for (var i = 0; i < points.Length; i++)
        {
            var vertex = geometry.Vertices[i];
            Assert.Equal(points[i].Position, new Vector3(vertex.Position.X, vertex.Position.Y, vertex.Position.Z));
            Assert.Equal(points[i].Uv, new Vector2(vertex.Texel.X, vertex.Texel.Y));
        }
    }

    private sealed class RecordingMaterials : IProceduralMaterials
    {
        public List<(string Name, RasterMode Mode, bool DepthWrite)> Textures { get; } = [];

        public SurfaceMaterial? Surface(string name) => null;

        public SurfaceMaterial? Texture(string name, RasterMode mode, bool depthWrite = false)
        {
            Textures.Add((name, mode, depthWrite));
            return null;
        }

        public void PrecacheTexture(string name)
        {
        }
    }
}
