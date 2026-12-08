using System.Numerics;
using System.Text.Json;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Engine.Client;
using Reclave.Formats.Animations;
using Reclave.Formats.Models;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

public class CharacterBlinkTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ClientRenderingUsesTheRemoteOrPredictedClockAndNoBlink(bool predicted, bool noBlink)
    {
        using var play = GamePlay.With([("MODEL", "blinkface"), ("FLAGS", noBlink ? "noblink" : ""), ("CAMERA_FADE_OFFSET", "0")],
            files => files.AddXmd("XMD:blinkface", CombatTests.Model([], [], skeletonNodes: 25)));
        var index = predicted ? play.Client.PlayerObject : play.Server.Create(TestWorld.Node("blinknpc", ("CLASSNAME", "Character"), ("MODEL", "blinkface"),
            ("FLAGS", noBlink ? "noblink" : ""), ("AI_ACTIVATED", "1"), ("PHYS_WIDTH", "13"), ("ORIGIN", "30,0,1")));
        play.Frame();
        var frames = 0;
        var turned = 0;
        for (var i = 0; i < 500; i++)
        {
            play.Frame();
            play.Client.Fraction = 0.5f;
            var obj = play.Client[index]!;
            if (!predicted) { Assert.Equal(0, System.Runtime.InteropServices.MemoryMarshal.Read<CharacterState>(obj.State).Clock); }
            var sink = new FaceSink();
            obj.Class.OnRender(obj, play.Client, sink);
            Assert.NotNull(sink.Nodes);
            frames++;
            if (MathF.Abs(sink.Nodes[22].M13) > 0.01f) { turned++; }
        }
        Assert.Equal(500, frames);
        if (noBlink) { Assert.Equal(0, turned); }
        else { Assert.InRange(turned, 4, 40); }
    }

    [Fact]
    public void TimersAndEyelidsMatchTheOriginalX86Block()
    {
        using var stream = typeof(CharacterBlinkTests).Assembly.GetManifestResourceStream("OriginalBlink.json")!;
        using var data = JsonDocument.Parse(stream);
        var count = 0;
        foreach (var row in Fixture.Rows(data.RootElement, "Rows"))
        {
            var nodes = row.GetProperty("Nodes").GetInt32();
            var pose = new CharacterPose(Face(nodes), row.GetProperty("Seed").GetUInt32());
            if (row.GetProperty("Prepare").GetBoolean()) { Evaluate(pose, 0); }
            var source = new EmptySource();
            var animator = new CharacterAnimator();
            var core = new ObjectCore { Flags = row.GetProperty("Dead").GetBoolean() ? CharacterFlags.Dead : 0 };
            var state = CharacterState.Default with { Options = row.GetProperty("NoBlink").GetBoolean() ? CharacterOptions.NoBlink : 0 };
            animator.Tick(source, ref core, ref state, new AnimationInput(row.GetProperty("Clock").GetInt32(), default, default, false), false);
            pose.Evaluate(source, animator, core, state, Matrix4x4.Identity, row.GetProperty("Fraction").GetSingle());
            Assert.Equal(row.GetProperty("NextBlinkTime").GetDouble(), pose.BlinkTime);
            foreach (var (node, name) in new[] { (22, "LeftBits"), (23, "RightBits") })
            {
                if (node >= nodes) { continue; }
                var matrix = pose.Pose.Matrices[node];
                float[] actual = [matrix.M11,matrix.M12,matrix.M13,matrix.M14,matrix.M21,matrix.M22,matrix.M23,matrix.M24,matrix.M31,matrix.M32,matrix.M33,matrix.M34,matrix.M41,matrix.M42,matrix.M43,matrix.M44];
                var expected = row.GetProperty(name).EnumerateArray().Select(value => BitConverter.UInt32BitsToSingle(value.GetUInt32())).ToArray();
                Assert.Equal(expected, actual); // Равенство float игнорирует только знак нуля.
            }
            count++;
        }
        Assert.Equal(69, count);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.025, 0.075)]
    [InlineData(0.05, 0.15)]
    [InlineData(0.1, 0.3)]
    [InlineData(0.15, 0.15)]
    [InlineData(0.175, 0.075)]
    [InlineData(0.2, 0)]
    public void EyelidsFollowTheOriginalTriangle(double elapsed, double turns)
    {
        var pose = new CharacterPose(Face());
        Evaluate(pose, 0);
        var start = pose.BlinkTime;
        Evaluate(pose, start + elapsed);
        Rotation(pose, 22, turns);
        Rotation(pose, 23, turns);
        Assert.Equal(start, pose.BlinkTime);
        Rotation(pose, 24, 0);
        Rotation(pose, 11, 0);
    }

    [Fact]
    public void TimerStartsAtMinusOneAndReschedulesFromTheWholeTick()
    {
        var pose = new CharacterPose(Face());
        Assert.Equal(-1, pose.BlinkTime);
        Evaluate(pose, 0.025);
        var expected = 4 + (41 * (double)BitConverter.Int32BitsToSingle(0x38000100) * 6);
        Assert.Equal(expected, pose.BlinkTime);
        Rotation(pose, 22, 0);
        Evaluate(pose, expected + 0.1);
        Rotation(pose, 22, 0.3);
        Evaluate(pose, expected + 0.20001);
        var whole = Math.Floor((expected + 0.20001) / 0.05) * 0.05;
        Assert.Equal(whole + 4 + (18467 * (double)BitConverter.Int32BitsToSingle(0x38000100) * 6), pose.BlinkTime);
        Rotation(pose, 22, 0);
    }

    [Fact]
    public void RepeatedFramesDoNotAdvanceRandomAndLongGapsDoNotCatchUpBlinks()
    {
        var pose = new CharacterPose(Face());
        Evaluate(pose, 0);
        var first = pose.BlinkTime;
        Evaluate(pose, 0);
        Assert.Equal(first, pose.BlinkTime);
        Evaluate(pose, 1000);
        var second = pose.BlinkTime;
        Assert.InRange(second, 1004, 1010);
        Evaluate(pose, 1000);
        Assert.Equal(second, pose.BlinkTime);
        Evaluate(pose, second + 0.05);
        var matrix = pose.Pose.Matrices[22];
        Evaluate(pose, second + 0.05);
        Assert.Equal(matrix, pose.Pose.Matrices[22]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoBlinkSuppressesBothEyelidsAndTheExistingJaw(bool dead)
    {
        var pose = new CharacterPose(Face());
        Evaluate(pose, 10, dead: dead, options: CharacterOptions.NoBlink, amplitude: 1);
        Rotation(pose, 22, 0);
        Rotation(pose, 23, 0);
        Rotation(pose, 24, 0);
        Assert.Equal(-1, pose.BlinkTime);
        Evaluate(pose, 10, dead: dead, amplitude: 1);
        Rotation(pose, 22, dead ? 0.3 : 0);
        Rotation(pose, 24, 20 / 360.0);
    }

    [Fact]
    public void ADeadCharacterKeepsBothEyelidsClosedWithoutAdvancingTheTimer()
    {
        var pose = new CharacterPose(Face());
        Evaluate(pose, 0);
        var start = pose.BlinkTime;
        Evaluate(pose, start - 2, dead: true);
        Rotation(pose, 22, 0.3);
        Rotation(pose, 23, 0.3);
        Assert.Equal(start, pose.BlinkTime);
        Evaluate(pose, start + 100, dead: true);
        Assert.Equal(start, pose.BlinkTime);
        Rotation(pose, 22, 0.3);
        Evaluate(pose, start + 100);
        Rotation(pose, 22, 0);
        Assert.True(pose.BlinkTime > start + 100);
    }

    [Fact]
    public void ClearingNoBlinkReturnsToTheCurrentCycleAndClearsOldTurns()
    {
        var pose = new CharacterPose(Face());
        Evaluate(pose, 0);
        var start = pose.BlinkTime;
        Evaluate(pose, start + 0.1, amplitude: 1);
        Rotation(pose, 22, 0.3);
        Rotation(pose, 24, 20 / 360.0);
        Evaluate(pose, start + 0.1, options: CharacterOptions.NoBlink, amplitude: 1);
        Rotation(pose, 22, 0);
        Rotation(pose, 24, 0);
        Assert.Equal(start, pose.BlinkTime);
        Evaluate(pose, start + 0.1);
        Rotation(pose, 22, 0.3);
        Rotation(pose, 24, 0);
    }

    [Fact]
    public void SmallSkeletonsHaveNoEyelidTurnsButKeepTheTimer()
    {
        var pose = new CharacterPose(Face(23));
        Evaluate(pose, 0);
        Evaluate(pose, pose.BlinkTime + 0.1);
        Rotation(pose, 22, 0);
        Assert.True(pose.BlinkTime > 0);
    }

    [Fact]
    public void ModelReplacementPreservesTheBlinkAndItsNextRandomValue()
    {
        var old = new CharacterPose(Face(), 27);
        var replacement = new CharacterPose(Face(), 99);
        Evaluate(old, 1);
        replacement.CopyBlinkFrom(old);
        Assert.Equal(old.BlinkTime, replacement.BlinkTime);
        var time = old.BlinkTime + 0.1;
        Evaluate(old, time);
        Evaluate(replacement, time);
        Assert.Equal(old.Pose.Matrices, replacement.Pose.Matrices);
        Evaluate(old, time + 1);
        Evaluate(replacement, time + 1);
        Assert.Equal(old.BlinkTime, replacement.BlinkTime);
    }

    [Fact]
    public void AnimationPredictionCopiesTheCharactersOwnClock()
    {
        var source = new EmptySource();
        var animator = new CharacterAnimator();
        var core = default(ObjectCore);
        var state = CharacterState.Default;
        animator.Tick(source, ref core, ref state, new AnimationInput(123, default, default, false), false);
        var prediction = new CharacterAnimator();
        prediction.CopyFrom(animator);
        Assert.Equal(123, prediction.Clock);
        var pose = new CharacterPose(Face());
        pose.Evaluate(source, prediction, core, state, Matrix4x4.Identity, 0.5f);
        Assert.InRange(pose.BlinkTime, 123 * 0.05 + 4, 123 * 0.05 + 10);
    }

    [Fact]
    public void NoBlinkFlagIsMappedFromTheOriginalCharacterKey()
    {
        var world = PhysicsTests.Level([]);
        var actor = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("noblink", ("CLASSNAME", "Character"), ("FLAGS", "noblink")))]);
        Assert.NotEqual((CharacterOptions)0, actor.State.Options & CharacterOptions.NoBlink);
    }

    private static void Evaluate(CharacterPose pose, double time, bool dead = false, CharacterOptions options = 0, float? amplitude = null)
    {
        var source = new EmptySource();
        var animator = new CharacterAnimator();
        var core = new ObjectCore { Flags = dead ? CharacterFlags.Dead : 0 };
        var state = CharacterState.Default with { Options = options, JawBase = -5, JawScale = 25 };
        var tick = (int)Math.Floor(time / 0.05);
        animator.Tick(source, ref core, ref state, new AnimationInput(tick, default, default, false), false);
        pose.Evaluate(source, animator, core, state, Matrix4x4.Identity, (float)((time - (tick * 0.05)) / 0.05), speechAmplitude: amplitude);
    }

    private static void Rotation(CharacterPose pose, int node, double turns)
    {
        var matrix = pose.Pose.Matrices[node];
        Assert.Equal((float)Math.Cos(turns * 2 * Math.PI), matrix.M11, 5);
        Assert.Equal(-(float)Math.Sin(turns * 2 * Math.PI), matrix.M13, 5);
        Assert.Equal((float)Math.Sin(turns * 2 * Math.PI), matrix.M31, 5);
        Assert.Equal((float)Math.Cos(turns * 2 * Math.PI), matrix.M33, 5);
    }

    private static Skeleton Face(int count = 25)
    {
        var nodes = new SkeletonNode[count];
        nodes[0] = new SkeletonNode(Vector3.Zero, 0, count - 1, -1, 0, 0);
        for (var i = 1; i < count; i++) { nodes[i] = new SkeletonNode(Vector3.Zero, 0, 0, 0, -1, -1); }
        return new Skeleton(nodes, Enumerable.Range(1, count - 1).ToArray(), []);
    }

    private sealed class EmptySource : IAnimationSource
    {
        public AnimationSequence? Find(int animation) => null;
    }

    private sealed class FaceSink : IRenderSink
    {
        public Matrix4x4[]? Nodes;
        public void AddWorld(int model) { }
        public void AddSky(int model, int flags) { }
        public void SetFog(in ViewFog fog) { }
        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) { }
        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) => Nodes = nodes.ToArray();
    }
}
