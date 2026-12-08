using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Models;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// What the server gives the client of its effects (stage 5.7, step 2): the data words of an
/// Ext_Model as the original lays them out (GC:100DD0B0), its keys RANDANIM0, RANDPERMODEL,
/// DURATION and RENDERFLAGS, attach models and stuck projectiles on a skeleton node, and the flare
/// of a level light.
/// </summary>
public sealed class EffectCarrierTests
{
    [Fact]
    public void ColorsGoToTheFirstFourWordsAsTheirComplementAndAnimationAttributesToTheNextTwo()
    {
        var world = World();
        var effect = Effect(world, ("COLORS0", "0xffafafff"), ("COLORS1", "0x64ff8040"), ("COLORS2", "0"), ("COLORS3", "0x0001200a"),
            ("ANIMATTR0", "8"), ("ANIMATTR1", "2.5"));

        Assert.Equal(~unchecked((int)0xffafafff), effect.Core.Data0);
        Assert.Equal(~0x64ff8040, effect.Core.Data1);
        Assert.Equal(~0, effect.Core.Data2);
        Assert.Equal(~0x0001200a, effect.Core.Data3);
        Assert.Equal(0x0001200au, ExtModelWords.Color(effect.Core, 3));
        Assert.Equal(8f, BitConverter.Int32BitsToSingle(effect.Core.Data4));
        Assert.Equal(2.5f, ExtModelWords.AnimationAttribute(effect.Core, 1));
        Assert.Equal(0, effect.Core.Data6);
        Assert.Equal(0, effect.Core.Data7);

        // A key never set reads 0xFFFFFFFF in the animation state.
        Assert.Equal(uint.MaxValue, ExtModelWords.Color(Effect(world).Core, 0));
    }

    [Fact]
    public void TheModelParameterMessageReplacesColors3()
    {
        var world = World();
        var effect = Effect(world, ("COLORS3", "0x1808"));

        Assert.Equal(1, world.Send(effect.Index, new ObjectMessage(GameMessages.ModelParameter, 0x100A)));
        Assert.Equal(0x100Au, ExtModelWords.Color(effect.Core, 3));
        Assert.Equal(0, effect.Core.Data5);
    }

    [Fact]
    public void APlainModelTakesTheModelParameterInColors3Too()
    {
        var world = World();
        var model = Assert.IsAssignableFrom<ModelObject>(world[world.Create(TestWorld.Node("model", ("CLASSNAME", "model")), Matrix4x4.Identity)]);

        Assert.Equal(1, world.Send(model.Index, new ObjectMessage(GameMessages.ModelParameter, 0x55)));
        Assert.Equal(0x55u, ExtModelWords.Color(model.Core, 3));
    }

    [Theory]
    [InlineData("zrot", false, true)]
    [InlineData("NoRot", true, false)]
    [InlineData("norot+zrot", true, true)]
    [InlineData("", false, false)]
    public void RenderFlagsAreCoreFlagsAndLeaveTheMuzzleWordFree(string value, bool noRotation, bool zRotation)
    {
        var effect = Effect(World(), ("RENDERFLAGS", value));

        Assert.Equal(noRotation, (effect.Core.Flags & ExtModelObjectFlags.NoRotation) != 0);
        Assert.Equal(zRotation, (effect.Core.Flags & ExtModelObjectFlags.ZRotation) != 0);
        Assert.Equal(0, effect.Core.Data6);
    }

    [Fact]
    public void RandomAnimationIsFifteenBitsFromTheWorldsGenerator()
    {
        var world = World();
        var seeds = Enumerable.Range(0, 400).Select(_ =>
        {
            var effect = Effect(world, ("RANDANIM0", ""));
            var seed = effect.Core.Anim0;
            Assert.Equal(ObjectFlags.None, effect.Core.Flags & ExtModelObjectFlags.RandomPerModel);
            world.Destroy(effect.Index);
            return seed;
        }).ToList();

        // rand(): 0 … 32 767, spread over the whole range, never saturated at the top.
        Assert.All(seeds, seed => Assert.InRange(seed, (short)0, short.MaxValue));
        Assert.InRange(seeds.Count(seed => seed >= 16384), 150, 250);
        Assert.True(seeds.Count(seed => seed == short.MaxValue) <= 1);
        Assert.True(seeds.Distinct().Count() > 390);
    }

    [Fact]
    public void RandomPerModelIsAFlagForTheClientAndDrawsTheSeedToo()
    {
        var world = World();
        var effects = Enumerable.Range(0, 8).Select(_ => Effect(world, ("RANDPERMODEL", ""))).ToList();

        Assert.All(effects, effect => Assert.Equal(ExtModelObjectFlags.RandomPerModel, effect.Core.Flags & ExtModelObjectFlags.RandomPerModel));
        Assert.True(effects.Select(effect => effect.Core.Anim0).Distinct().Count() > 1);
    }

    [Fact]
    public void WithoutDurationTheClientsTimeOneIsZeroAndTheEffectLives()
    {
        var world = World();
        var endless = Effect(world);
        Assert.Equal(0, endless.Core.Anim2);
        Assert.Equal(-1, endless.DurationTicks);

        var timed = Effect(world, ("DURATION", "0.1"));
        Assert.Equal(2, timed.Core.Anim2);

        for (var tick = 0; tick < 5; tick++) world.Simulate();
        Assert.Same(endless, world[endless.Index]);
        Assert.Null(world[timed.Index]);
    }

    [Fact]
    public void ExplosionWritesRadiusWallmarkAndLightColourOverTheFirstThreeColours()
    {
        var world = World();
        var index = world.Create(TestWorld.Node("explosion", ("CLASSNAME", "Explosion"), ("COLORS3", "0x1808"),
            ("RADIUS", "50.7"), ("WALLMARK", "2.5"), ("LIGHTCOLOR", "0xff8000")), Matrix4x4.Identity);
        var explosion = Assert.IsType<ExplosionObject>(world[index]);

        Assert.Equal(50, explosion.Core.Data0);
        Assert.Equal(2.5f, BitConverter.Int32BitsToSingle(explosion.Core.Data1));
        Assert.Equal(~0xff8000, explosion.Core.Data2);
        Assert.Equal(0x1808u, ExtModelWords.Color(explosion.Core, 3));
        Assert.Equal(0, explosion.Core.Data4);
    }

    [Fact]
    public void FireWallRandomizesTheSecondAnimationAttributeAsAFloatOfRand()
    {
        var world = World();
        var seeds = new HashSet<float>();
        for (var i = 0; i < 16; i++)
        {
            var wall = Assert.IsType<FireWallObject>(world[world.Create(TestWorld.Node("wall", ("CLASSNAME", "FireWall"),
                ("ANIMATTR0", "4"), ("ANIMATTR1", "1")), Matrix4x4.Identity)]);
            var seed = ExtModelWords.AnimationAttribute(wall.Core, 1);
            Assert.InRange(seed, 0, 32767);
            Assert.Equal(MathF.Floor(seed), seed);
            Assert.Equal(4f, ExtModelWords.AnimationAttribute(wall.Core, 0));
            seeds.Add(seed);
        }

        Assert.True(seeds.Count > 1);
        var kept = Assert.IsType<FireWallObject>(world[world.Create(TestWorld.Node("wall", ("CLASSNAME", "FireWall"),
            ("ANIMATTR1", "2")), Matrix4x4.Identity)]);
        Assert.Equal(2f, ExtModelWords.AnimationAttribute(kept.Core, 1));
    }

    [Fact]
    public void BurstArrowGravityTravelsInTheFrictionWordAndLeavesTheNodeWordFree()
    {
        var world = World();
        var arrow = Assert.IsType<BurstArrowObject>(world[world.Create(TestWorld.Node("arrow", ("CLASSNAME", "BurstArrow"),
            ("VELOCITY", "10"), ("GRAVITY", "2")), Matrix4x4.Identity)]);
        Assert.Equal(2f, arrow.Core.Friction);
        Assert.Equal(0, arrow.Core.Data7);

        var plain = Assert.IsType<BurstArrowObject>(world[world.Create(TestWorld.Node("arrow", ("CLASSNAME", "Arrow"), ("VELOCITY", "10")), Matrix4x4.Identity)]);
        Assert.Equal(4f, plain.Core.Friction);
    }

    [Fact]
    public void AnAttachModelOnANodeIsTheCarriersChildWithTheNodeAndTheLocalMatrixRelativeToIt()
    {
        using var scene = new NodeScene();
        var hit = scene.Hit();
        Assert.Equal(1, hit.Node);
        var placed = Matrix4x4.CreateRotationZ(0.3f) * Matrix4x4.CreateRotationY(0.2f);
        placed.Translation = hit.Point;

        var attach = scene.Attach(placed, hit);

        Assert.Equal(scene.Character.Index, attach.Core.Parent);
        Assert.Equal(1, attach.Core.Data7);
        Assert.Equal(ExtModelObjectFlags.Attached, attach.Core.Flags & ExtModelObjectFlags.Attached);
        AssertNear(placed * hit.NodeInverse, attach.Core.LocalMatrix);

        // The copy of the core a client gets gives back where the server put it, by the node of the
        // carrier's pose evaluated as the server evaluates it.
        scene.Harness.Frame();
        var copy = scene.Harness.Clients[0].World[attach.Index]!;
        Assert.Equal(attach.Core.Parent, copy.Core.Parent);
        Assert.Equal(1, NodeAttachment.Node(copy.Core));
        AssertNear(placed, NodeAttachment.WorldMatrix(copy.Core, scene.ServerPose())!.Value);
    }

    [Fact]
    public void TheClientDrawsAnAttachModelOnANodeByTheNodeOfItsCarriersPose()
    {
        using var scene = new NodeScene();
        var hit = scene.Hit();
        var placed = Matrix4x4.CreateRotationX(0.4f);
        placed.Translation = hit.Point;
        var attach = scene.Attach(placed, hit, ("MODEL", @"weapons\arrow"));
        scene.Harness.Frame();
        var client = scene.Harness.Clients[0].World;
        client.Fraction = 1;
        var copy = client[attach.Index]!;
        Assert.IsType<AttachModelClient>(copy.Class);

        Assert.True(NodeAttachClient.TryWorldMatrix(copy, client, out var matrix));
        AssertNear(placed, matrix);
        var sink = new Sink();
        copy.Class.OnRender(copy, client, sink);
        AssertNear(placed, Assert.Single(sink.Matrices));
    }

    [Fact]
    public void ANodeWithoutAPoseMatrixHangsTheModelOnItsCarrierAsAnyChild()
    {
        using var scene = new NodeScene();
        var hit = scene.Hit() with { NodeInverse = default };
        var placed = Matrix4x4.CreateTranslation(hit.Point);

        var attach = scene.Attach(placed, hit);

        Assert.Equal(scene.Character.Index, attach.Core.Parent);
        Assert.Equal(0, attach.Core.Data7);
        AssertNear(placed, scene.Harness.World.WorldMatrix(attach.Index));
    }

    [Fact]
    public void AStuckProjectileHangsOnTheNodeItHit()
    {
        using var scene = new NodeScene();
        var hit = scene.Hit();
        var world = scene.Harness.World;
        var shot = Assert.IsAssignableFrom<ProjectileObject>(world[world.Create(TestWorld.Node("shot", ("CLASSNAME", "Projectile"),
            ("FLAGS", "NODESTROY")), Matrix4x4.CreateTranslation(hit.Point - new Vector3(10, 0, 0)))]);

        Assert.Equal(2, world.Send(shot.Index, new ObjectMessage(PhysicsMessages.Impact, shot.Index, Data: hit)));

        var placed = Matrix4x4.CreateTranslation(hit.Point + hit.Plane.Normal);
        Assert.Equal(scene.Character.Index, shot.Core.Parent);
        Assert.Equal(1, shot.Core.Data7);
        Assert.True(shot.IsStopped);
        AssertNear(placed, NodeAttachment.WorldMatrix(shot.Core, scene.ServerPose())!.Value);
    }

    [Fact]
    public void ANodeAttachmentIsTheLocalMatrixTimesTheNode()
    {
        var core = new ObjectCore { Parent = 3, Data7 = 2 };
        core.SetLocalMatrix(Matrix4x4.CreateRotationZ(0.5f) * Matrix4x4.CreateTranslation(1, 2, 3));
        var node = Matrix4x4.CreateRotationX(1.1f) * Matrix4x4.CreateTranslation(10, 20, 30);

        AssertNear(core.LocalMatrix * node, NodeAttachment.WorldMatrix(core, node));
        Assert.Equal(2, NodeAttachment.Node(core));
        Assert.Equal(0, NodeAttachment.Node(core with { Parent = 0 }));
        Assert.Equal(0, NodeAttachment.Node(core with { Data7 = 0 }));
    }

    [Fact]
    public void ALightWithAFlareKeepsWhatTheClientSetsTheFlaresStateFrom()
    {
        var world = World();
        var light = Light(world, ("LIGHT", "255 255 255"), ("LIGHT_COLOR", "0xffffcc80"), ("LIGHT_RANGE", "768"), ("LIGHT_ID", "5"),
            ("LIGHT_FLARE", "120"), ("LIGHT_FLARESIZE", "400"), ("LIGHT_FLAREDEPTHOFFSET", "9"));

        Assert.Equal(unchecked((int)0xFF3F3320), light.Core.Data0);
        Assert.Equal(5 | (768 << 16), light.Core.Data1);
        Assert.Equal(120, light.Core.Data3);
        Assert.Equal(400, light.Core.Data4 & 0xFFFF);
        Assert.Equal(1000, light.Core.Data5);
        Assert.Equal(9, light.Core.Data6);
        Assert.Equal(5, light.Core.Anim0);
        Assert.Equal(768, light.Core.Anim1);
        Assert.Equal(LightFlare.Flare, light.Core.Flags & (LightFlare.Flare | LightFlare.Absolute | LightFlare.Directional));
        Assert.Equal("CTM:FLARE", world.Resources.NameOf(light.Core.Model0));

        var defaults = Light(world, ("LIGHT_FLARE", "100"), ("LIGHT_FLAREABSOLUTE", "1"), ("MODEL", "Flare:Effects_Flare01"));
        Assert.Equal(192, defaults.Core.Data4 & 0xFFFF);
        Assert.Equal(8, defaults.Core.Data6);
        Assert.Equal(LightFlare.Absolute, defaults.Core.Flags & LightFlare.Absolute);
        Assert.Equal("CTM:Flare:Effects_Flare01", world.Resources.NameOf(defaults.Core.Model0), ignoreCase: true);

        var gone = world.Create(TestWorld.Node("light", ("CLASSNAME", "light"), ("LIGHT_FLARESIZE", "400")));
        Assert.Null(world[gone]);
    }

    [Fact]
    public void TheFlaresStateComesFromTheCameraDistance()
    {
        var core = new ObjectCore
        {
            Flags = LightFlare.Flare,
            Data0 = unchecked((int)0xFF3F3320),
            Data3 = 120,
            Data4 = 400,
            Data5 = 1000,
            Data6 = 9,
        };
        var world = Matrix4x4.CreateTranslation(100, 0, 0);

        Assert.True(LightFlare.TryAnimation(core, world, new Vector3(100, 100, 0), out var near));
        Assert.Equal(new FlareAnimation(256, 1000, 0xFF76603C, 9), near);

        // Nearer than a unit counts as one; beyond FLARERANGE nothing.
        Assert.True(LightFlare.TryAnimation(core, world, new Vector3(100, 0, 0.5f), out var close));
        Assert.Equal(25600, close.Anim0);
        Assert.False(LightFlare.TryAnimation(core, world, new Vector3(1200, 0, 0), out _));
        Assert.False(LightFlare.TryAnimation(core with { Flags = 0 }, world, new Vector3(100, 100, 0), out _));

        // Directional: nothing behind its X axis, (1 − (1 − cos)²) of the intensity beside it.
        var directional = core with { Flags = LightFlare.Flare | LightFlare.Directional | LightFlare.Absolute };
        Assert.False(LightFlare.TryAnimation(directional, world, new Vector3(0, 0, 0), out _));
        Assert.True(LightFlare.TryAnimation(directional, world, new Vector3(100 + 50, 50 * MathF.Sqrt(3), 0), out var side));
        Assert.Equal(0xFF5A5A5Au, side.Colors0);
        Assert.True(LightFlare.TryAnimation(directional, world, new Vector3(300, 0, 0), out var ahead));
        Assert.Equal(0xFF787878u, ahead.Colors0);
    }

    private static void AssertNear(in Matrix4x4 expected, in Matrix4x4 actual)
    {
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 4; column++)
            {
                Assert.InRange(MathF.Abs(expected[row, column] - actual[row, column]), 0, 1e-3f);
            }
        }
    }

    private static ExtModelObject Effect(ServerWorld world, params (string Key, string Value)[] keys) =>
        Assert.IsAssignableFrom<ExtModelObject>(world[world.Create(TestWorld.Node("effect", [("CLASSNAME", "Ext_Model"), .. keys]), Matrix4x4.Identity)]);

    private static LightObject Light(ServerWorld world, params (string Key, string Value)[] keys) =>
        Assert.IsType<LightObject>(world[world.Create(TestWorld.Node("light", [("CLASSNAME", "light"), ("ORIGIN", "1,2,3"), .. keys]))]);

    private static ServerWorld World()
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(), new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld("Effects", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        return world;
    }

    // A character turned on the spot whose body solid hangs on node 1, and one client.
    private sealed class NodeScene : IDisposable
    {
        private readonly XmdModel _model;

        public NodeScene()
        {
            var files = TestWorld.Files();
            _model = CombatTests.Model([new XmdSolid(1, 0, Box(new Vector3(0, 0, 28), new Vector3(5, 5, 20)))], [Vector3.Zero], articulated: true);
            files.AddXmd(@"XMD:players\node", _model);
            files.AddXmd(@"XMD:weapons\arrow", CombatTests.Model([], [Vector3.Zero]));
            Harness = new Harness(1, files: files, level: []);
            Harness.Load();
            var keys = TestWorld.Node("carrier", ("CLASSNAME", "Character"), ("MODEL", @"players\node"), ("ANGLES", "0,0,30"),
                ("PHYS_WIDTH", "13"), ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1"));
            Character = Assert.IsType<CharacterObject>(Harness.World[Harness.World.Create(keys)]);
            Harness.World.Physics.PlaceAt(Character.Index, new Vector3(40, -20, 0));
            Harness.Frame();
        }

        public Harness Harness { get; }

        public CharacterObject Character { get; }

        // A trace into the body as projectiles trace (TraceMode 2: the skeleton's solids).
        public CollisionInfo Hit()
        {
            var center = Harness.World.WorldMatrix(Character.Index).Translation + new Vector3(0, 0, 28);
            var hit = CollisionInfo.Create() with { TraceMode = 2 };
            Assert.True(Harness.World.Physics.IntersectLine(center - new Vector3(40, 0, 0), center, CollisionFlags.Projectile,
                CollisionFlags.Character, (MediumFlags)0x0B, -1, true, ref hit) && hit.IsHit);
            Assert.Equal(Character.Index, hit.Object);
            return hit;
        }

        public AttachModelObject Attach(in Matrix4x4 placed, in CollisionInfo hit, params (string Key, string Value)[] keys) =>
            Assert.IsType<AttachModelObject>(Harness.World[Harness.World.Create(TestWorld.Node("attach", [("CLASSNAME", "AttachModel"), .. keys]),
                placed, data: new EffectPassport { Collision = hit })]);

        // The carrier's pose at the end of the tick, rebuilt from its skeleton and what the server
        // sends of it: no animation, the body by the heading of Anim1.
        public CharacterPose ServerPose()
        {
            var animator = new CharacterAnimator();
            animator.Receive(CharacterAnimator.HeadingOf(Character.Core.Anim1));
            animator.Receive(CharacterAnimator.HeadingOf(Character.Core.Anim1));
            var pose = new CharacterPose(_model.Skeleton!);
            pose.Evaluate(Character.Animations, animator, Character.Core, Character.State, Harness.World.WorldMatrix(Character.Index), 1);
            return pose;
        }

        public void Dispose() => Harness.Dispose();

        private static Plane[] Box(Vector3 center, Vector3 half) =>
        [
            new Plane(Vector3.UnitX, -center.X - half.X), new Plane(-Vector3.UnitX, center.X - half.X),
            new Plane(Vector3.UnitY, -center.Y - half.Y), new Plane(-Vector3.UnitY, center.Y - half.Y),
            new Plane(Vector3.UnitZ, -center.Z - half.Z), new Plane(-Vector3.UnitZ, center.Z - half.Z),
        ];
    }

    private sealed class Sink : IRenderSink
    {
        public List<Matrix4x4> Matrices { get; } = [];

        public void AddWorld(int model) { }

        public void AddSky(int model, int flags) { }

        public void SetFog(in ViewFog fog) { }

        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) => Matrices.Add(matrix);

        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) { }
    }
}
