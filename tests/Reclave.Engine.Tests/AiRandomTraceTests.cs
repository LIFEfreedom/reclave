using Reclave.Engine.Server;
using Reclave.Formats.Tests;
using Reclave.Game.Server;
using Reclave.Diagnostics;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AiRandomTraceTests
{
    private static (ServerWorld World, CharacterObject Npc) Scene()
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var index = world.Create(TestWorld.Node("npc", ("CLASSNAME", "Character"), ("ORIGIN", "0,0,80"),
            ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Survive")));
        return (world, Assert.IsType<CharacterObject>(world[index]));
    }
    [Fact]
    public void TagsAndIdentityObserverPreserveNormalWorldAndRandomState()
    {
        var a = Scene(); var b = Scene(); var seen = 0;
        b.World.DiagnosticRandomFraction = (owner, rule, normal) =>
        { Assert.True(owner >= 0); Assert.StartsWith("Ai", rule); seen++; return normal; };
        for (var tick = 0; tick < 130; tick++)
        {
            a.World.Simulate(); b.World.Simulate();
            Assert.Equal(ServerSnapshot.Capture(a.World), ServerSnapshot.Capture(b.World));
        }
        Assert.True(seen > 0);
        b.World.DiagnosticRandomFraction = null;
        for (var i = 0; i < 100; i++)
        { Assert.Equal(a.World.RandomFraction(), b.World.RandomFraction("unused", b.Npc.Index)); Assert.Equal(a.World.Random(17), b.World.Random(17)); }
        Assert.Equal(a.World.RandomCalls, b.World.RandomCalls);
    }
    [Fact]
    public void PairIgnoresOtherRulesAndNpcButTracksBothNumbers()
    {
        var trace = new AiRandomTrace(17, "synthetic"); trace.BeginTick(50);
        var first = trace.Original(3, "100800B0");
        trace.Remake(3, "unmatched-perception", .5); trace.Remake(4, "AiCore.Survive.9", .5);
        Assert.Equal(AiRandomTrace.Fraction(first), trace.Remake(3, "AiCore.Survive.9", .5));
        Assert.Equal(1, trace.Draws[0].Number); Assert.Equal(2, trace.Draws[^1].Number);
        Assert.Equal(1, trace.Draws[^1].Occurrence);
        var second = trace.Original(3, "100800B0");
        Assert.Equal(AiRandomTrace.Fraction(second), trace.Remake(3, "AiCore.Survive.9", .5));
        Assert.Equal(2, trace.Draws[^1].Occurrence);
        trace.BeginTick(50); Assert.Equal(first, trace.Original(3, "100800B0"));
        Assert.Equal(0x38000100, BitConverter.SingleToInt32Bits((float)(1d / 32767)));
        Assert.InRange(AiRandomTrace.Fraction(32767), .99999, 1d);
        Assert.NotEqual(1d, AiRandomTrace.Fraction(32767));
    }
    [Fact]
    public void PhaseAlignmentIsExplicitAndOnlyBeforeFirstRefresh()
    {
        var (world, npc) = Scene();
        Assert.Throws<InvalidOperationException>(() => npc.Brain.AlignDiagnosticTick(99));
        world.DiagnosticRandomFraction = (_, _, normal) => normal;
        Assert.Throws<ArgumentOutOfRangeException>(() => npc.Brain.AlignDiagnosticTick(100));
        npc.Brain.AlignDiagnosticTick(99); Assert.Equal(99, npc.Brain.Tick);
        world.Simulate(); Assert.Equal(100, npc.Brain.Tick);
        Assert.Throws<InvalidOperationException>(() => npc.Brain.AlignDiagnosticTick(0));
    }
    [Theory]
    [InlineData(-.01)] [InlineData(1.01)] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)]
    public void InvalidProviderValuesFailInsteadOfChangingGameDecisions(double invalid)
    {
        var (world, _) = Scene(); world.DiagnosticRandomFraction = (_, _, _) => invalid;
        Assert.Throws<InvalidDataException>(() => world.RandomFraction("bad", 3));
    }
}
