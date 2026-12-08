using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// Slot 14 of the procedural models (stage 5.7, step 2): what Model_Set joins to the visibility box
/// in place of the ±8 round the origin, class by class, and the real extent where Р15 row 10 took it.
/// </summary>
public class ProceduralModelBoundsTests
{
    private static readonly float HalfDiagonal = MathF.Sqrt(2) * 0.5f;

    [Theory]
    [InlineData("Fire", 128)]
    [InlineData("FireTorch:100,2,1", 128)]
    [InlineData("FlameTounge", 128)]
    [InlineData("IceTounge", 128)]
    [InlineData("Blizzard", 128)]
    [InlineData("Smoke", 256)]
    [InlineData("Rail", 512)]
    [InlineData("DoubleTrail:Trail_Sword02,2,3", 96)]
    [InlineData("FLARE", 32)]
    [InlineData("Flare:Effects_Flare01", 32)]
    [InlineData("FuseSparks", 100)]
    [InlineData("Butterfly:butterfly03", 16)]
    [InlineData("DustCloud", 16)]
    [InlineData("DynLight:LO=0 0 50,R0=200,R1=300", 16)]
    [InlineData("LightningSphere", 16)]
    [InlineData("Particles_TorchFire", 0)]
    [InlineData("Particles_Explosion2b", 0)]
    [InlineData("Fuse", 0)]
    public void ClassesWithARadiusOfTheirOwnGiveItsCube(string model, float radius) =>
        AssertBox(Cube(radius), Box(model));

    [Theory]
    [InlineData("Disc")]
    [InlineData("Trail")]
    [InlineData("ParticlesOpt")]
    [InlineData("NoSuchClass:x")]
    public void ClassesWithoutABoxHereGiveNone(string model) => Assert.Null(ProceduralModelBounds.Of(model));

    [Theory]
    [InlineData("WaterTile:2048,8,Elm6lava,3,6", 1024, 1024)]
    [InlineData("WaterTile:48,1", 24, 24)]
    [InlineData("WaterTile", 256, 256)]
    [InlineData("WaterTile:,5", 256, 256)]
    [InlineData("WaterTile2:gwdarkpass,2,82,70,0.7,0.7,1,1,1,1,3,3", 41, 35)]
    [InlineData("WaterTile2:zurlake,2,480,,3,3", 240, 256)]
    public void WaterTilesAreTheirSizeAcrossAnd48UpAndDown(string model, float x, float y) =>
        AssertBox(new Box3(new Vector3(-x, -y, -48), new Vector3(x, y, 48)), Box(model));

    [Fact]
    public void ASpriteBoxHoldsItsTurnedQuadAtItsLargestSize()
    {
        // Without anim0 the size of the string (128 by default), half its diagonal on every side.
        AssertBox(Cube(128 * HalfDiagonal), Box("Sprite:S_Rocket"));
        AssertBox(Cube(64 * HalfDiagonal), Box("Sprite:S_Rocket,64"));

        // anim0 0x10 draws a quad of 32 that grows by anim1 0x50 a second over DURATION 1.5 s: 152.
        // The original's box, ±anim0/2 = ±8, would cut it.
        var state = new ModelBoundsState(0x10, 0x50, uint.MaxValue, 1.5f);
        AssertBox(Cube(152 * HalfDiagonal), ProceduralModelBounds.Of("Sprite:S_RocketSmoke")!.Box(state));
    }

    [Fact]
    public void SpheresHoldTheirLargestRadiusWithOffsetsAndScale()
    {
        AssertBox(Cube(100), Box("Sphere:SU=spheremap01"));
        AssertBox(Cube(32 * 1.5f), Box("Sphere:SU=spheremap01,SEG=8,SID=8,RA0=32,RA1=32,SCL=1.5 1.5 1"));
        AssertBox(Cube(((40 + 5) * 2) + 3), Box("Sphere:RA0=40,RA1=20,LOF=0 0 5,WOF=3 0 0,SCL=2"));
        AssertBox(Cube(100), Box("ExpandSphere:SU=SphereMap01,DU=3"));
        AssertBox(Cube(200 * 1.5f), Box("ExpandSphere:RA0=10,RA1=200,SCL=1.5 1.5 1.5"));
    }

    [Fact]
    public void TrailsTakeTheirWidthAndAnInstantTrailItsLength()
    {
        AssertBox(Cube(20), Box("SpeedTrail:surface=IceBoltTrail, duration=2.0, width=20.0, flags=alignfade+tailfade+texfit"));
        AssertBox(Cube(5), Box("SpeedTrail:surface=arrowtrail01"));
        AssertBox(Cube(7), Box("SpeedTrail:=a,=2,=7"));

        var instant = ProceduralModelBounds.Of("InstantTrail:SURFACE=SniperArrowTrail,WIDTH=10,DURATION=2.0")!;
        AssertBox(new Box3(new Vector3(-10 - 50, -10, -10), new Vector3(10)), instant.Box(ModelBoundsState.None with { Anim1 = 500 }));
    }

    [Fact]
    public void BoxesThatReadTheAnimationState()
    {
        // LeafDripper: max(X, Y) + Z of COLORS3 (X 31…21, Y 20…10, Z 9…0) — 0x20040100 is 256, 256, 256.
        AssertBox(Cube(512), ProceduralModelBounds.Of("LeafDripper")!.Box(ModelBoundsState.None with { Colors3 = 0x20040100 }));

        // Electric: the bolt's length anim1 · 0.1; Explosion: anim1 · 0.5 / 1.1.
        AssertBox(Cube(100), ProceduralModelBounds.Of("Electric:electric1,100.0,1.0")!.Box(ModelBoundsState.None with { Anim1 = 1000 }));
        AssertBox(Cube(100 * 0.90909088f), ProceduralModelBounds.Of("Explosion")!.Box(ModelBoundsState.None with { Anim1 = 200 }));
    }

    [Fact]
    public void TheStateOfACoreIsItsAnimationWordsColors3AndDuration()
    {
        var core = new ObjectCore { Anim0 = 7, Anim1 = -3, Anim2 = 30, Data3 = ~0x20040100 };
        Assert.Equal(new ModelBoundsState(7, -3, 0x20040100, 1.5f), ModelBoundsState.Of(core));
        Assert.Equal(uint.MaxValue, ModelBoundsState.Of(default).Colors3);
    }

    [Fact]
    public void AnExpandRingAddsItsRingToTheOriginalsReach()
    {
        // 1.5·|AX|·L² + (VE + VEN/2)·L + max(SZ1, SZ3) + max(MV1, MV3) + OF + OFN/2 + max(RI1, RI2).
        AssertBox(Cube(10 + 100), Box("ExpandRing"));
        AssertBox(Cube((1.5f * 2 * 4) + ((10 + 1) * 2) + 30 + 5 + 3 + 1 + 80),
            Box("ExpandRing:DU=2,AX=0 0 2,VE=10,VEN=2,SZ1=20,SZ3=30,MV1=5,OF=3,OFN=2,RI1=80,RI2=40"));
    }

    [Fact]
    public void ParticlesWithTheDefaultsReachTheCornerOfTheirTriangleEverySide()
    {
        // SZ 10, no speed: the triangle c − u − v, c + 3u − v, c − u + 3v of half size 5.
        AssertBox(Cube(5 * MathF.Sqrt(10)), Box("Particles:"));

        // Sizes over 15 are quads: their corner is half the diagonal.
        AssertBox(Cube(10 * MathF.Sqrt(2)), Box("Particles:SZ0=20,SZ1=20,SZ2=20,SZ3=20"));
    }

    [Fact]
    public void AParticlesAccelerationMovesItByAAgeSquaredNotHalfOfIt()
    {
        // Р15 row 10: a·age² over the life DU 2 — 5 · 4 = 20; the original's box took 10.
        var box = Box("Particles:DU=2,AX=0 0 -5,SZ0=0,SZ1=0,SZ2=0,SZ3=0");
        AssertBox(Cube(20), box);

        // In the model's axes with la, on its own side only.
        AssertBox(new Box3(new Vector3(0, 0, 0), new Vector3(0, 0, 40)),
            Box("Particles:DU=2,AX=0 0 10,FL=la,SPA=0,SPB=0,SZ0=0,SZ1=0,SZ2=0,SZ3=0"));
    }

    [Fact]
    public void AParticlesPathFollowsItsDirectionSpeedAndStop()
    {
        // No spread: along +X only, from OF ± OFN/2 to that plus VE·L.
        AssertBox(new Box3(new Vector3(3 - 5, 0, 0), new Vector3(3 + 5 + 20, 0, 0)),
            Box("Particles:DU=2,VE=10,OF=3,OFN=10,SPA=0,SPB=0,SZ0=0,SZ1=0,SZ2=0,SZ3=0"));

        // The full sphere of directions; sd stops at (1 − 1/k) of the speed, k = 1/SD + 1.
        AssertBox(Cube(10), Box("Particles:VE=10,VEN=10,FL=sd,SD=0.5,SZ0=0,SZ1=0,SZ2=0,SZ3=0"));

        // sm stops at SMT/2 seconds' worth.
        AssertBox(Cube(10 * 0.5f), Box("Particles:DU=10,VE=10,SMT=1,FL=sm,SZ0=0,SZ1=0,SZ2=0,SZ3=0"));
    }

    [Fact]
    public void AParticlesShapeMoveAndLocalOffsetWidenAndShiftItsBox()
    {
        // DIS · 10 / 2 of the shape, |MV| at most, then shifted by LO.
        AssertBox(new Box3(new Vector3(-10 - 4 + 1, -10 - 4 + 2, -10 - 4 + 3), new Vector3(10 + 4 + 1, 10 + 4 + 2, 10 + 4 + 3)),
            Box("Particles:DI=sphere,DIS=2 1 0,MV0=-4,MV1=3,LO=1 2 3,SPA=0,SPB=0,SZ0=0,SZ1=0,SZ2=0,SZ3=0"));
    }

    [Fact]
    public void FlagsIgnoreCaseAndNumbersOrIn()
    {
        // "LA" is la (sub_1000936A compares names by 10002AFA, ignoring case): the acceleration in the
        // model's axes; an unknown name counts for nothing, and it is a sphere.
        AssertBox(new Box3(Vector3.Zero, new Vector3(0, 0, 40)), Box("Particles:DU=2,AX=0 0 10,FL=LA,SPA=0,SPB=0,SZ0=0,SZ1=0,SZ2=0,SZ3=0"));
        AssertBox(Cube(40), Box("Particles:DU=2,AX=0 0 10,FL=lax,SPA=0,SPB=0,SZ0=0,SZ1=0,SZ2=0,SZ3=0"));
        AssertBox(new Box3(Vector3.Zero, new Vector3(0, 0, 40)), Box("Particles:DU=2,AX=0 0 10,FL=8192,SPA=0,SPB=0,SZ0=0,SZ1=0,SZ2=0,SZ3=0"));
    }

    [Fact]
    public void TheResourceManagerGivesAProceduralBoxWithoutState()
    {
        var files = TestWorld.Files();
        AssertBox(Cube(128), files.ModelBounds("CTM:Fire")!.Value);
        Assert.Same(files.ProceduralBounds("CTM:Fire"), files.ProceduralBounds("CTM:Fire"));
        Assert.Null(files.ProceduralBounds(@"XMD:effects\spark1"));
        Assert.Null(files.ModelBounds("CTM:Disc"));
    }

    [Fact]
    public void AFiresBoxBringsItToAClientThatSeesOnlyItsEdge()
    {
        // The corridor: the eye in A sees A and B, not C. A fire at x = 190 is in C, its ±8 too; its
        // ±128 reaches back into B.
        var files = TestWorld.Files();
        files.AddWorld("Corridor.xw", TestBsp.Corridor());
        List<RegistryNode> level =
        [
            TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0")),
            TestWorld.Node("start", ("CLASSNAME", "info_player_start"), ("ORIGIN", "-200,0,50")),
            TestWorld.Node("fire", ("CLASSNAME", "Ext_Model"), ("MODEL", "fire"), ("ORIGIN", "190,0,50"), ("TARGETNAME", "fire")),
            TestWorld.Node("spark", ("CLASSNAME", "Ext_Model"), ("MODEL", @"effects\spark"), ("ORIGIN", "190,0,50"), ("TARGETNAME", "spark")),
        ];
        using var harness = new Harness(0, null, level, files: files, world: "Corridor");
        var session = harness.Connect("eye", new ClientSessionOptions { Variables = [new("NAME", "eye"), new("MODEL", "Player_Test")], Build = "tests" });
        harness.Load();
        for (var tick = 0; tick < SessionInterest.Delay + 2; tick++) harness.Frame();

        Assert.NotNull(session.World[harness.World.FindAll("fire").Single().Index]);
        Assert.Null(session.World[harness.World.FindAll("spark").Single().Index]);
    }

    private static Box3 Box(string model) => ProceduralModelBounds.Of(model)!.Box(ModelBoundsState.None);

    private static Box3 Cube(float radius) => new(new Vector3(-radius), new Vector3(radius));

    private static void AssertBox(in Box3 expected, in Box3 actual)
    {
        Assert.InRange(Vector3.Distance(expected.Min, actual.Min), 0, 1e-3f);
        Assert.InRange(Vector3.Distance(expected.Max, actual.Max), 0, 1e-3f);
    }
}
