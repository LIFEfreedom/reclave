using System.Numerics;
using System.Text.Json;
using Reclave.Engine.Server;
using Reclave.Formats.Tests;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AiFlyerTests
{
    private static JsonDocument Golden()
        => JsonDocument.Parse(typeof(AiFlyerTests).Assembly.GetManifestResourceStream("Flyer.json")!);
    private static Vector3 Point(JsonElement value) => new(value[0].GetSingle(), value[1].GetSingle(), value[2].GetSingle());
    private static void Close(Vector3 expected, Vector3 actual)
        => Assert.True(Vector3.Distance(expected, actual) <= 2e-5f + expected.Length() * 1e-6f, $"expected={expected}, actual={actual}");
    [Fact]
    public void MovementMatchesOriginalWithPitchYawAndClampedSpeed()
    {
        using var golden = Golden();
        foreach (var sample in Fixture.Rows(golden.RootElement, "movement"))
        {
            Close(Point(sample.GetProperty("expected")), AiFlyerRules.Movement(Point(sample.GetProperty("origin")),
                Point(sample.GetProperty("goal")), Point(sample.GetProperty("look")),
                sample.GetProperty("speed").GetSingle(), sample.GetProperty("limit").GetSingle()));
        }
    }
    [Fact]
    public void SteeringMatchesOriginalIncludingPersistentSideAndHundredTickRecheck()
    {
        using var golden = Golden();
        foreach (var sample in Fixture.Rows(golden.RootElement, "steering"))
        {
            var turns = sample.GetProperty("turns").GetInt32(); var side = Point(sample.GetProperty("side"));
            var actual = AiFlyerRules.MovePoint(Point(sample.GetProperty("origin")), Point(sample.GetProperty("previous")),
                Point(sample.GetProperty("forward")), Point(sample.GetProperty("goal")), sample.GetProperty("speed").GetSingle(),
                sample.GetProperty("turn").GetSingle(), sample.GetProperty("tick").GetInt32(), ref turns, ref side);
            Assert.True(sample.GetProperty("result").GetBoolean());
            Assert.Equal(-1, sample.GetProperty("moveSpeed").GetSingle());
            Assert.Equal(sample.GetProperty("afterTurns").GetInt32(), turns);
            Assert.Equal(Point(sample.GetProperty("afterSide")) == new Vector3(float.MaxValue), side == new Vector3(float.MaxValue));
            if (side != new Vector3(float.MaxValue)) { Close(Point(sample.GetProperty("afterSide")), side); }
            Close(Point(sample.GetProperty("expected")), actual);
        }
    }
    [Theory]
    [InlineData(0, 7)] [InlineData(100, 0)] [InlineData(100, -1)]
    public void DegenerateDistanceOrSpeedLimitProducesFiniteZero(float distance, float limit)
        => Assert.Equal(Vector3.Zero, AiFlyerRules.Movement(Vector3.Zero, new(distance, 0, 0), Vector3.Zero, -1, limit));
    private static ServerWorld Room() => PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
    private static CharacterObject Dragon(ServerWorld world)
        => Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("dragon", ("CLASSNAME", "Character"),
            ("ORIGIN", "0,0,80"), ("AI_TYPE", "Dragon"), ("AI_BEHAVIOUR", "Hold"), ("AI_ACTIVATED", "1"),
            ("AI_MAXSPEED", "7"), ("SPEED_FORWARD", "7"), ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("PHYS_FLYER", "1")))]);
    [Theory]
    [InlineData("Wraith")] [InlineData("Dragon")]
    public void FlightLimitUsesCharacterForwardSpeedInsteadOfAiMaxSpeed(string core)
    {
        var world = Room(); var npc = Dragon(world); npc.Ai.Evaluate("AI_TYPE", core);
        npc.Ai.Evaluate("AI_MAXSPEED", "1"); npc.State.SpeedForward = 3; world.Simulate();
        npc.Brain.Devices.BeginTick(); npc.Brain.MoveTowards(new(100, 0, 80), -1);
        if (core == "Wraith")
        { npc.Brain.PrepareScriptMotion(); Assert.InRange(npc.Core.Velocity.Length(), 2.99999f, 3.00001f); }
        else
        {
            var motion = npc.Motion;
            Assert.True(CharacterStep.Refresh(new ServerCharacterSide(world), npc.Index, ref npc.State,
                ref motion, npc.Brain.Devices.BuildFrame(), false));
            Assert.Equal(1, npc.State.Move.X);
        }
    }
    [Fact]
    public void MoveToUsesThreeDimensionalCharacterControlsWithoutNavigationOrDirectVelocity()
    {
        var world = Room(); var npc = Dragon(world); world.Simulate();
        Assert.Null(AiWorld.Of(world).Paths); var start = world.WorldMatrix(npc.Index).Translation;
        var motion = npc.Motion;
        for (var tick = 0; tick < 12; tick++)
        {
            npc.Brain.Devices.BeginTick(); Assert.True(npc.Brain.MoveTo(new(140, 0, 220), 1));
            Assert.False(npc.Brain.ScriptVelocityControlsAcceleration);
            Assert.True(CharacterStep.Refresh(new ServerCharacterSide(world), npc.Index, ref npc.State,
                ref motion, npc.Brain.Devices.BuildFrame(), false));
        }
        var travelled = world.WorldMatrix(npc.Index).Translation - start;
        Assert.True(travelled.X > 0 && travelled.Z > 0, $"travelled={travelled}");
        Assert.Equal(-6, npc.Brain.PathState); Assert.True(npc.State.Move.LengthSquared() > .9f);
    }
    [Fact]
    public void ClaimedMoveIsPreservedAndResetsFlightWhileClaimedLookControlsAxes()
    {
        var world = Room(); var npc = Dragon(world); world.Simulate();
        npc.Brain.Devices.BeginTick(); npc.Brain.Devices.Look(0, .25f);
        npc.Brain.MoveTowards(new(100, 0, 80), 7);
        var motion = npc.Motion;
        Assert.True(CharacterStep.Refresh(new ServerCharacterSide(world), npc.Index, ref npc.State,
            ref motion, npc.Brain.Devices.BuildFrame(), false));
        Assert.True(npc.State.Move.Y > .99f && MathF.Abs(npc.State.Move.X) < .01f);
        npc.Brain.Devices.BeginTick(); npc.Brain.Devices.Move(new(.25f, .5f, .75f));
        Assert.False(npc.Brain.MoveTo(new(0, 100, 80), 7));
        npc.Brain.MoveTowards(new(100, 0, 80), 7);
        Assert.True(CharacterStep.Refresh(new ServerCharacterSide(world), npc.Index, ref npc.State,
            ref motion, npc.Brain.Devices.BuildFrame(), false));
        Assert.Equal(new Vector3(.25f, .5f, .75f), npc.State.Move);
        using var diagnostics = new StringWriter(); npc.Brain.WriteDiagnostics(diagnostics);
        Assert.Contains("turns=0, speed=0", diagnostics.ToString());
    }
    [Fact]
    public void NewGoalSpeedChangeAndSpawnResetPersistentFlightState()
    {
        var world = Room(); var npc = Dragon(world); world.Simulate();
        for (var tick = 0; tick < 105; tick++)
        { npc.Brain.Devices.BeginTick(); Assert.True(npc.Brain.MoveTo(new(1, 1, 80), 7)); }
        using var running = new StringWriter(); npc.Brain.WriteDiagnostics(running);
        Assert.Contains("turns=101, speed=7", running.ToString());
        npc.Brain.Devices.BeginTick(); Assert.True(npc.Brain.MoveTo(new(0, -100, 80), 7));
        using var changed = new StringWriter(); npc.Brain.WriteDiagnostics(changed);
        Assert.Contains("turns=1, speed=0", changed.ToString());
        npc.Brain.Devices.BeginTick(); Assert.True(npc.Brain.MoveTo(new(float.MaxValue), 1));
        using var speed = new StringWriter(); npc.Brain.WriteDiagnostics(speed);
        Assert.Contains("turns=1, speed=1", speed.ToString());
        npc.Brain.Spawn(); using var spawned = new StringWriter(); npc.Brain.WriteDiagnostics(spawned);
        Assert.Contains("turns=0, speed=0", spawned.ToString()); Assert.False(npc.Brain.ScriptBusy);
    }
    [Fact]
    public void LifecycleResetBoundariesMatchOriginalOnBoundServerObjects()
    {
        using var golden = Golden();
        foreach (var sample in Fixture.Rows(golden.RootElement, "lifecycle"))
        {
            // Native allowed=false означает отсутствующие ссылки ядра; C#-ядро всегда привязано конструктором.
            if (!sample.GetProperty("allowed").GetBoolean()) { continue; }
            var world = Room(); var npc = Dragon(world); world.Simulate();
            for (var tick = 0; tick < 104; tick++)
            { npc.Brain.Devices.BeginTick(); npc.Brain.MoveTo(new(10, 100, 80), 7); }
            npc.Brain.Devices.BeginTick();
            if (!sample.GetProperty("moveFree").GetBoolean()) { npc.Brain.Devices.Move(Vector3.Zero); }
            Assert.Equal(sample.GetProperty("result").GetBoolean(), npc.Brain.MoveTo(
                sample.GetProperty("freshGoal").GetBoolean() ? new(0, 100, 80) : new(float.MaxValue),
                sample.GetProperty("speed").GetSingle()));
            Assert.Equal(Point(sample.GetProperty("afterGoal")), npc.Brain.Goal);
            using var diagnostics = new StringWriter(); npc.Brain.WriteDiagnostics(diagnostics);
            Assert.Contains(FormattableString.Invariant($"turns={sample.GetProperty("afterTurns").GetInt32()}, speed={sample.GetProperty("afterSpeed").GetSingle()}"), diagnostics.ToString());
        }
    }
    [Fact]
    public void ScriptFollowMovesVerticallyAndMovementToggleUsesNormalInertialBraking()
    {
        var world = Room(); var npc = Dragon(world);
        var target = world.Create(TestWorld.Node("destination", ("CLASSNAME", "Character"), ("ORIGIN", "140,0,220"),
            ("AI_BEHAVIOUR", "Hold"), ("AI_ACTIVATED", "1"), ("PHYS_NOGRAVITY", "1")));
        world.Simulate();
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 3, Sender: target));
        var start = world.WorldMatrix(npc.Index).Translation;
        for (var tick = 0; tick < 8; tick++) { world.Simulate(); }
        var travelled = world.WorldMatrix(npc.Index).Translation - start;
        Assert.True(travelled.X > 0 && travelled.Z > 0, $"travelled={travelled}");
        Assert.False(npc.Brain.ScriptVelocityControlsAcceleration);
        AiWorld.Of(world).MoveEnabled = false; var velocity = npc.Core.Velocity.Length(); world.Simulate();
        Assert.Equal(Vector3.Zero, npc.State.Move); Assert.True(npc.Core.Velocity.Length() < velocity);
        AiWorld.Of(world).MoveEnabled = true; world.Simulate(); Assert.NotEqual(Vector3.Zero, npc.State.Move);
        AiWorld.Of(world).Enabled = false; world.Simulate(); Assert.Equal(Vector3.Zero, npc.State.Move);
        AiWorld.Of(world).Enabled = true; world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 0));
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 2)); world.Simulate();
        Assert.Equal(Vector3.Zero, npc.State.Move);
    }
}
