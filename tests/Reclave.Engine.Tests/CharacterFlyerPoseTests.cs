using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Animations;
using Reclave.Formats.Models;
using Reclave.Formats.Surfaces;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>Исходные GC10137F80/1013AA30: наклоны, репликация, взгляд, крепления и попадания.</summary>
public sealed class CharacterFlyerPoseTests
{
    private static readonly EmptySource Source = new();

    [Fact]
    public void TiltMatchesOriginalX86Block()
    {
        using var fixture = JsonDocument.Parse(typeof(CharacterFlyerPoseTests).Assembly.GetManifestResourceStream("OriginalFlyerPose.json")!);
        var count = 0;
        foreach (var row in Fixture.Rows(fixture.RootElement, "Rows"))
        {
            var core = default(ObjectCore);
            var state = CharacterState.Default with { Options = CharacterOptions.Flyer, BodyPitch = Value("Pitch"), BodyRoll = Value("Roll") };
            var animator = new CharacterAnimator();
            animator.Tick(Source, ref core, ref state, new(0, default, new(0, 0, Value("PreviousYaw")), true), false);
            core.Flags = CharacterFlags.NoGravity;
            animator.Tick(Source, ref core, ref state, new(1, Vector3.UnitX, new(0, Value("LookPitch"), Value("LookYaw")), true), true);
            AssertNear(Value("ExpectedPitch"), state.BodyPitch, 3e-7f);
            AssertNear(Value("ExpectedRoll"), state.BodyRoll, 3e-7f);
            Assert.Equal(state.BodyPitch, animator.BodyPitch);
            Assert.Equal(state.BodyRoll, animator.BodyRoll);
            count++;
            float Value(string name) => row.GetProperty(name).GetSingle();
        }
        Assert.Equal(45, count);
    }

    [Fact]
    public void InterpolationAndYXZOrderMatchOriginalX86Block()
    {
        using var fixture = JsonDocument.Parse(typeof(CharacterFlyerPoseTests).Assembly.GetManifestResourceStream("OriginalFlyerPose.json")!);
        var count = 0;
        foreach (var row in Fixture.Rows(fixture.RootElement, "Matrices"))
        {
            var previous = Fixture.Rows(row, "Previous").Select(x => x.GetSingle()).ToArray();
            var current = Fixture.Rows(row, "Current").Select(x => x.GetSingle()).ToArray();
            var expected = Fixture.Rows(row, "Expected").Select(x => x.GetSingle()).ToArray();
            var core = default(ObjectCore);
            var state = CharacterState.Default with { Options = CharacterOptions.Flyer, BodyRoll = previous[0], BodyPitch = previous[1] };
            var animator = new CharacterAnimator();
            animator.Receive(previous[2]);
            animator.Tick(Source, ref core, ref state, new(0, default, default, false), false);
            state.BodyRoll = current[0]; state.BodyPitch = current[1];
            animator.Receive(current[2]);
            animator.Tick(Source, ref core, ref state, new(1, default, default, false), false);
            var pose = new CharacterPose(Skeleton());
            pose.Evaluate(Source, animator, core, state, Matrix4x4.CreateTranslation(1, 2, 3), row.GetProperty("Fraction").GetSingle());
            var body = pose.Body; body.Translation = Vector3.Zero;
            var cells = MemoryMarshal.Cast<Matrix4x4, float>(MemoryMarshal.CreateReadOnlySpan(ref body, 1));
            for (var cell = 0; cell < 16; cell++) { AssertNear(expected[cell], cells[cell], 1e-6f); }
            Assert.Equal(new Vector3(1, 2, 3), pose.Body.Translation);
            count++;
        }
        Assert.Equal(25, count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void TiltIsRetainedWhenFlightIsInactive(bool flyer, bool noGravity)
    {
        var core = default(ObjectCore); core.Flags = noGravity ? CharacterFlags.NoGravity : 0;
        var state = CharacterState.Default with { Options = flyer ? CharacterOptions.Flyer : 0, BodyPitch = .17f, BodyRoll = -.12f };
        var animator = new CharacterAnimator();
        animator.Tick(Source, ref core, ref state, new(1, Vector3.UnitX, new(0, -.2f, .2f), true), true);
        Assert.Equal(.17f, state.BodyPitch); Assert.Equal(-.12f, state.BodyRoll);
        var pose = new CharacterPose(Skeleton());
        pose.Evaluate(Source, animator, core, state, Matrix4x4.Identity, 1);
        Assert.Equal(flyer, MathF.Abs(pose.Body.M13) > .1f);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeathAndLadderBypassFlyerTilt(bool dead)
    {
        var core = default(ObjectCore);
        if (dead) { CharacterStep.SetAnimationState(ref core, 6); }
        else { CharacterStep.SetControlMode(ref core, ControlMode.Ladder); }
        var state = CharacterState.Default with { Options = CharacterOptions.Flyer, BodyPitch = .17f, BodyRoll = -.12f, LadderPlane = new(-1, 0, 0, 0) };
        var animator = new CharacterAnimator();
        animator.Tick(Source, ref core, ref state, new(1, default, default, true), false);
        var pose = new CharacterPose(Skeleton());
        pose.Evaluate(Source, animator, core, state, Matrix4x4.Identity, 1);
        Assert.Equal(Matrix4x4.Identity, pose.Body);
    }

    [Fact]
    public void PredictionCopyKeepsBothTiltTicksAndLook()
    {
        var core = default(ObjectCore);
        var state = CharacterState.Default with { Options = CharacterOptions.Flyer, BodyPitch = .12f, BodyRoll = -.17f };
        var animator = new CharacterAnimator();
        animator.Tick(Source, ref core, ref state, new(1, default, default, true), false);
        state.BodyPitch = -.08f; state.BodyRoll = .13f;
        animator.Tick(Source, ref core, ref state, new(2, default, new(0, .1f, -.2f), true), false);
        var copy = new CharacterAnimator(); copy.CopyFrom(animator);
        var first = new CharacterPose(Skeleton()); var second = new CharacterPose(Skeleton());
        first.Evaluate(Source, animator, core, state, Matrix4x4.Identity, .5f);
        second.Evaluate(Source, copy, core, state, Matrix4x4.Identity, .5f);
        Assert.Equal(first.Body, second.Body); Assert.Equal(first.Pose.Matrices, second.Pose.Matrices);
    }

    [Fact]
    public void ReplicatedTiltReachesOtherClientsAndPrediction()
    {
        using var play = GamePlay.With([("PHYS_FLYER", "1"), ("PHYS_NOGRAVITY", "1"), ("PHYS_HOVER", "1")], _ => { });
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        actor.State.BodyPitch = .2f; actor.State.BodyRoll = .12f;
        for (var tick = 0; tick < 8; tick++) { play.Frame(); }
        var received = MemoryMarshal.Read<CharacterState>(play.Client[actor.Index]!.State);
        Assert.Equal(actor.State.BodyPitch, received.BodyPitch); Assert.Equal(actor.State.BodyRoll, received.BodyRoll);
        Assert.Equal(received.BodyPitch, received.ForOthers().BodyPitch); Assert.Equal(received.BodyRoll, received.ForOthers().BodyRoll);
        Assert.NotEqual(0, received.BodyPitch);
    }

    [Fact]
    public void TiltedHeadKeepsLookAndItemsKeepTheirGrip()
    {
        var nodes = new SkeletonNode[12];
        nodes[0] = new(Vector3.Zero, 0, 8, -1, 0, 0);
        for (var node = 1; node <= 7; node++) { nodes[node] = new(Vector3.Zero, 0, 0, 0, -1, -1); }
        nodes[9] = new(new(0, 0, 40), 8, 1, 0, -1, -1);
        nodes[8] = new(new(0, 0, 50), 9, 1, 9, -1, -1);
        nodes[10] = new(new(0, 0, 60), 10, 1, 8, -1, -1);
        nodes[11] = new(new(0, 0, 65), 0, 0, 10, -1, -1);
        var skeleton = new Skeleton(nodes, [1,2,3,4,5,6,7,9,8,10,11], [new(10, 0, 50)]);
        var core = default(ObjectCore);
        var state = CharacterState.Default with { Options = CharacterOptions.Flyer, BodyPitch = .17f, BodyRoll = -.12f };
        var animator = new CharacterAnimator();
        animator.Receive(.05f);
        animator.Tick(Source, ref core, ref state, new(1, default, default, false), false);
        var pose = new CharacterPose(skeleton);
        var look = EngineAngles.Matrix(new(0, .1f, .2f));
        pose.Evaluate(Source, animator, core, state, look, 1);
        var head = pose.Pose.Matrices[11];
        Assert.True(Vector3.Distance(Vector3.TransformNormal(Vector3.UnitX, look), Vector3.TransformNormal(Vector3.UnitX, head)) < 1e-5f);
        var grip = new Vector3(1, 2, 3);
        var item = pose.ItemMatrix(8, 0, grip, .25f, .5f)!.Value;
        Assert.True(Vector3.Distance(Vector3.Transform(grip, item), Vector3.Transform(skeleton.AttachPoints[0], pose.Pose.Matrices[8])) < 1e-4f);
    }

    [Fact]
    public void PackedAnimationBytesStayIndependent()
    {
        var state = CharacterState.Default;
        for (var direction = 0; direction < 256; direction++)
        {
            state.MoveDirection = (byte)direction;
            state.WalkPhase = (byte)(255 - direction);
            Assert.Equal((byte)direction, state.MoveDirection);
            Assert.Equal((byte)(255 - direction), state.WalkPhase);
            state.MoveDirection = (byte)(direction ^ 0xFF);
            Assert.Equal((byte)(255 - direction), state.WalkPhase);
        }
    }

    [Theory]
    [InlineData(.12f, .17f)]
    [InlineData(-.12f, -.17f)]
    public void ServerTraceUsesTiltedSkeleton(float roll, float pitch)
    {
        var files = TestWorld.Files();
        files.AddWorld("Flyer", TestBsp.Level(100, 200, []));
        var center = new Vector3(0, 0, 40);
        files.AddXmd("XMD:flyer", CombatTests.Model([CombatTests.Box(center, new(2, 2, 2), 73)], []));
        var world = new Reclave.Engine.Server.ServerWorld(TestWorld.ServerClasses(), files,
            new Reclave.Engine.Server.ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld("Flyer");
        var keys = TestWorld.Node("flyer", ("CLASSNAME", "Character"), ("ORIGIN", "0,0,1"), ("MODEL", "flyer"), ("PHYS_FLYER", "1"), ("PHYS_WIDTH", "80"), ("PHYS_HEIGHT", "80"));
        var actor = Assert.IsType<CharacterObject>(world[world.Create(keys)]);
        actor.State.BodyPitch = pitch; actor.State.BodyRoll = roll;
        actor.Animator.Tick(Source, ref actor.Core, ref actor.State, new(0, default, default, false), false);
        var pose = new CharacterPose(files.GetXmd("XMD:flyer")!.Skeleton!);
        pose.Evaluate(Source, actor.Animator, actor.Core, actor.State, world.WorldMatrix(actor.Index), 1);
        var from = Vector3.Transform(center - new Vector3(5, 0, 0), pose.Body);
        var to = Vector3.Transform(center + new Vector3(5, 0, 0), pose.Body);
        var hit = CollisionInfo.Create() with { TraceMode = 1 };
        Assert.True(world.Physics.IntersectLine(from, to, CollisionFlags.None, CollisionFlags.Character, MediumFlags.Solid, -1, true, ref hit));
        Assert.Equal(73, hit.HitCode);
        var upright = world.WorldMatrix(actor.Index).Translation + center;
        hit = CollisionInfo.Create() with { TraceMode = 1 };
        Assert.False(world.Physics.IntersectLine(upright - Vector3.UnitX * 5, upright + Vector3.UnitX * 5,
            CollisionFlags.None, CollisionFlags.Character, MediumFlags.Solid, -1, true, ref hit));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrdinaryClientRenderUsesRemoteOrPredictedTilt(bool predicted)
    {
        using var play = GamePlay.With([("MODEL", "flyerpose"), ("PHYS_FLYER", "1"), ("PHYS_NOGRAVITY", "1"), ("CAMERA_FADE_OFFSET", "0")],
            files => files.AddXmd("XMD:flyerpose", CombatTests.Model([], [])));
        var index = predicted ? play.Client.PlayerObject : play.Server.Create(TestWorld.Node("flyernpc", ("CLASSNAME", "Character"),
            ("MODEL", "flyerpose"), ("PHYS_FLYER", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1"), ("PHYS_WIDTH", "13"), ("ORIGIN", "30,0,1")));
        var actor = Assert.IsType<CharacterObject>(play.Server[index]);
        actor.State.BodyPitch = .2f; actor.State.BodyRoll = -.12f;
        var turned = 0;
        for (var tick = 0; tick < 8; tick++)
        {
            play.Frame(); play.Client.Fraction = .5f;
            var obj = play.Client[index]!;
            var sink = new PoseSink(); obj.Class.OnRender(obj, play.Client, sink);
            Assert.NotNull(sink.Nodes);
            if (MathF.Abs(sink.Nodes[0].M13) > .01f) { turned++; }
        }
        Assert.True(turned > 0);
    }

    private sealed class PoseSink : IRenderSink
    {
        public Matrix4x4[]? Nodes;
        public void AddWorld(int model) { }
        public void AddSky(int model, int flags) { }
        public void SetFog(in ViewFog fog) { }
        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) { }
        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) => Nodes = nodes.ToArray();
    }

    private static Skeleton Skeleton() => new([new SkeletonNode(Vector3.Zero, 0, 0, -1, 0, 0)], [], []);
    private static void AssertNear(float expected, float actual, float tolerance) => Assert.True(MathF.Abs(expected - actual) <= tolerance, $"{expected:R} != {actual:R}");
    private sealed class EmptySource : IAnimationSource { public AnimationSequence? Find(int animation) => null; }
}
