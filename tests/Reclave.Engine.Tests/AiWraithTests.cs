using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Tests;
using Reclave.Formats.Registry;
using Reclave.Formats.Worlds;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AiWraithTests
{
    private sealed class DeathReceiver : ServerObject
    {
        public int Count { get; private set; }
        protected override int OnMessage(in ObjectMessage message)
        { if (message.Code == ObjectMessages.Impulse) { Count++; return 1; } return base.OnMessage(message); }
    }
    private static JsonDocument Golden()
    {
        using var stream = typeof(AiWraithTests).Assembly.GetManifestResourceStream("Wraith.json")!;
        return JsonDocument.Parse(stream);
    }
    private static Vector3 Point(JsonElement element) => new(element[0].GetSingle(), element[1].GetSingle(), element[2].GetSingle());
    private static void Close(Vector3 expected, Vector3 actual)
        => Assert.True(Vector3.Distance(expected, actual) <= 2e-5f + expected.Length() * 1e-6f, $"expected={expected}, actual={actual}");
    [Fact]
    public void AwarenessMatchesOriginalRangeMotionAndWaitBoundaries()
    {
        using var golden = Golden();
        foreach (var sample in Fixture.Rows(golden.RootElement, "awareness"))
        {
            var position = Point(sample.GetProperty("position"));
            Assert.Equal(sample.GetProperty("expected").GetBoolean(), AiWraithRules.Awareness(Vector3.Zero,
                position, position - Point(sample.GetProperty("previous")), sample.GetProperty("range").GetSingle(),
                sample.GetProperty("wait").GetInt32() != 0));
        }
    }
    [Fact]
    public void DirectVelocityMatchesOriginalIncludingZeroAndSpeedLimit()
    {
        using var golden = Golden();
        foreach (var sample in Fixture.Rows(golden.RootElement, "velocity"))
        {
            Close(Point(sample.GetProperty("expected")), AiWraithRules.Velocity(Point(sample.GetProperty("origin")),
                Point(sample.GetProperty("goal")), sample.GetProperty("speed").GetSingle(), sample.GetProperty("limit").GetSingle()));
        }
    }
    [Fact]
    public void ConeAndCircleMatchOriginalIncludingInnerGoalAndReverseDirection()
    {
        using var golden = Golden();
        foreach (var sample in Fixture.Rows(golden.RootElement, "turn"))
        {
            var origin = Point(sample.GetProperty("origin")); var previous = Point(sample.GetProperty("previous"));
            var forward = Point(sample.GetProperty("forward")); var goal = Point(sample.GetProperty("goal"));
            var turn = sample.GetProperty("turn").GetSingle();
            Assert.Equal(0, sample.GetProperty("firstSpeed").GetSingle());
            Assert.Equal(sample.GetProperty("cone").GetBoolean(), AiWraithRules.InTurnCone(origin, previous, forward, goal, turn));
            var circle = AiWraithRules.TurnCircle(origin, previous, forward, goal, sample.GetProperty("speed").GetSingle(), turn,
                out var center, out var axis);
            Assert.Equal(sample.GetProperty("circle").GetBoolean(), circle);
            if (circle)
            {
                Close(Point(sample.GetProperty("center")), center); Close(Point(sample.GetProperty("axis")), axis);
                Close(Point(sample.GetProperty("stepPoint")), AiWraithRules.TurnPoint(origin, previous, forward, center, turn));
            }
            else { Close(goal, Point(sample.GetProperty("stepPoint"))); }
        }
    }
    [Fact]
    public void OrbitVisibilityUsesTheTargetCenterInsteadOfTheSightTrace()
    {
        var (world, npc) = ArmedWraith();
        var enemy = Enemy(world, "enemy", new(0, 0, 80));
        world.Files.AddXmd(@"XMD:players\contact", CombatTests.Model(
            [CombatTests.Box(new(0, 0, 5), new(16, 16, 100), 0)], [Vector3.Zero]));
        world.Physics.PlaceAt(npc.Index, new(-100, 0, 80));
        world.Simulate();
        var center = world.Physics.Bounds(enemy.Index).Center;
        var from = center + new Vector3(100, 0, 0);
        var blocker = world.Create(TestWorld.Node("blocker", ("CLASSNAME", "Model"),
            ("PHYSPRIM0", "BOX,1,10,0.2,0,0,0,,PHYSOBJECT,")));
        world.Physics.PlaceAt(blocker, center + new Vector3(50, 0, 0));
        var hit = CollisionInfo.Create() with { TraceMode = 1 };
        Assert.True(world.Physics.IntersectLine(from, center, 0, (CollisionFlags)0x24,
            (Reclave.Formats.Surfaces.MediumFlags)3, npc.Index, true, ref hit));
        Assert.Equal(blocker, hit.Object);
        var upper = center; upper.Z = world.Physics.Bounds(enemy.Index).Max.Z - 1;
        hit = CollisionInfo.Create() with { TraceMode = 1 };
        Assert.True(world.Physics.IntersectLine(from, upper, 0, (CollisionFlags)0x24,
            (Reclave.Formats.Surfaces.MediumFlags)3, npc.Index, true, ref hit));
        Assert.Equal(enemy.Index, hit.Object);
        var visible = typeof(AiCore).GetMethod(PrivateMembers.AiCore.WraithTargetVisible, BindingFlags.NonPublic | BindingFlags.Instance)!;
        Assert.False((bool)visible.Invoke(npc.Brain, [from, enemy])!);
    }
    [Fact]
    public void TurnPointKeepsTheOriginalX87PrecisionBeforeStoringX()
    {
        // GC10086EB0, вход полного Zuranas_Mansion на такте 13; X остаётся в x87 до суммы.
        var point = AiWraithRules.TurnPoint(new(1125.3572f, -139.89014f, 57.20003f),
            new(1118.8705f, -137.31285f, 57.730022f), new(.9266936f, -.3681214f, -.07566792f),
            new(1112, -153.5727f, 54.38632f), (float)(Math.PI / 16));
        Assert.Equal(new Vector3(1126.2106f, -140.4354f, 57.087902f), point);
    }
    [Fact]
    public void AttackStartsOutsideHalfTheOrbitRadiusLikeTheOriginal()
    {
        using var stream = typeof(AiWraithTests).Assembly.GetManifestResourceStream("WraithAttack.json")!;
        using var fixture = JsonDocument.Parse(stream);
        foreach (var row in Fixture.Rows(fixture.RootElement, "rows"))
        {
            var (world, npc) = ArmedWraith(); var target = Enemy(world, "enemy", Point(row.GetProperty("target")));
            world.Physics.PlaceAt(target.Index, Point(row.GetProperty("target")));
            world.Physics.PlaceAt(npc.Index, Point(row.GetProperty("own")));
            typeof(AiCore).GetProperty(nameof(AiCore.PreviousPosition))!.SetValue(npc.Brain, Point(row.GetProperty("previous")));
            npc.Ai.Evaluate("AI_DISTANCE", row.GetProperty("radius").GetRawText());
            npc.Brain.Knowledge.Entry(target).Set(AiFact.Los, row.GetProperty("los").GetBoolean());
            Assert.Equal(Point(row.GetProperty("point")), world.Physics.Bounds(target.Index).Center);
            var ready = typeof(AiCore).GetMethod(PrivateMembers.AiCore.WraithReady, BindingFlags.NonPublic | BindingFlags.Instance)!;
            Assert.True(row.GetProperty("expected").GetBoolean() == (bool)ready.Invoke(npc.Brain, [target])!, row.GetRawText());
        }
    }
    [Fact]
    public void RejectedOrbitCandidatesFallBackAlongTheTargetsForwardAxis()
    {
        var (world, npc) = ArmedWraith();
        var enemy = Enemy(world, "enemy", new(0, 0, 80));
        world.Physics.PlaceAt(npc.Index, new(120, 0, 80));
        world.Simulate();
        var matrix = EngineAngles.Matrix(new(0, 0, .25f)); matrix.Translation = world.WorldMatrix(enemy.Index).Translation;
        world.Physics.PlaceInWorld(enemy.Index, matrix);
        matrix = world.WorldMatrix(enemy.Index);
        var center = world.Physics.Bounds(enemy.Index).Center;
        var blocker = world.Create(TestWorld.Node("blocker", ("CLASSNAME", "Model"),
            ("PHYSPRIM0", "BOX,30,30,30,0,0,0,,PHYSOBJECT,")));
        world.Physics.PlaceAt(blocker, center);
        world.DiagnosticRandomFraction = (_, rule, value) => rule == "AiCore.WraithOrbitPoint.1" ? .5 : value;
        var orbit = typeof(AiCore).GetMethod(PrivateMembers.AiCore.WraithOrbitPoint, BindingFlags.NonPublic | BindingFlags.Instance)!;
        var result = (Vector3)orbit.Invoke(npc.Brain, [enemy])!;
        Assert.Equal(center + new Vector3(matrix.M11, matrix.M12, matrix.M13) * 100, result);
    }
    [Fact]
    public void HalfSpherePointsMatchOriginalWithDefinedHemisphereLimit()
    {
        using var golden = Golden();
        foreach (var sample in Fixture.Rows(golden.RootElement, "halfSphere"))
        {
            var v = Fixture.Rows(sample, "matrix").Select(x => x.GetSingle()).ToArray();
            var matrix = new Matrix4x4(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13], v[14], v[15]);
            var expected = Fixture.Rows(sample, "points").Select(Point).ToArray();
            var actual = AiWraithRules.HalfSphere(matrix, sample.GetProperty("radius").GetSingle(), sample.GetProperty("spacing").GetSingle()).ToArray();
            Assert.Equal(expected.Length, actual.Length);
            for (var index = 0; index < actual.Length; index++) { Close(expected[index], actual[index]); }
        }
    }
    [Fact]
    public void RandomFlightDirectionMatchesOriginalRotationsAndRandomSeeds()
    {
        using var golden = Golden();
        foreach (var sample in Fixture.Rows(golden.RootElement, "randomFlight"))
        {
            var v = Fixture.Rows(sample, "matrix").Select(x => x.GetSingle()).ToArray();
            var matrix = new Matrix4x4(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13], v[14], v[15]);
            var turns = sample.GetProperty("turns");
            var frame = AiWraithRules.RandomFlightFrame(matrix, turns[0].GetSingle(), turns[1].GetSingle(), turns[2].GetSingle());
            Close(Point(sample.GetProperty("expected")), AiWraithRules.HalfSphere(frame, sample.GetProperty("radius").GetSingle(), 48).First());
            Assert.Equal(matrix.Translation, frame.Translation);
        }
    }
    [Fact]
    public void ApproachAndDiveBoundariesMatchOriginalBranches()
    {
        using var golden = Golden();
        foreach (var sample in Fixture.Rows(golden.RootElement, "approach"))
        {
            var origin = Point(sample.GetProperty("origin")); var target = Point(sample.GetProperty("targetPosition"));
            var box = new Box3(target - new Vector3(16, 16, 0), target + new Vector3(16, 16, 20));
            var action = sample.GetProperty("wait").GetInt32() != 0 ? "stop"
                : sample.GetProperty("rating").GetInt32() != 0 && AiWraithRules.Contains(box, origin + Vector3.UnitZ * 10) ? "dive"
                : AiWraithRules.RetargetApproach(origin, target, Point(sample.GetProperty("targetPoint")), Point(sample.GetProperty("goal"))) ? "retarget" : "continue";
            Assert.Equal(sample.GetProperty("action").GetString(), action);
        }
        foreach (var sample in Fixture.Rows(golden.RootElement, "dive"))
        {
            Assert.Equal(sample.GetProperty("action").GetString() == "wander",
                AiWraithRules.DiveFinished(Point(sample.GetProperty("origin")), Point(sample.GetProperty("goal"))));
        }
    }
    private static ServerWorld Room() => PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
    private static CharacterObject Npc(ServerWorld world, string name, string origin, string type = "Wraith", bool ghost = true)
        => Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("npc", ("CLASSNAME", "Character"),
            ("TARGETNAME", name), ("ORIGIN", origin), ("AI_TYPE", type), ("AI_ACTIVATED", "1"),
            ("AI_BEHAVIOUR", "Hold"), ("AI_MAXSPEED", "7"), ("AI_IDLESPEED", "7"), ("SPEED_FORWARD", "7"),
            ("PHYS_GHOST", ghost ? "1" : "0"), ("PHYS_NOGRAVITY", "1"), ("PHYS_FLYER", "1")))]);
    private static void Send(CharacterObject npc, int impulse, string? data = null)
        => npc.World.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, impulse, Data: data));
    [Fact]
    public void ScriptFlightMovesOncePerTickInThreeDimensionsWithoutNavigation()
    {
        var world = Room(); var npc = Npc(world, "flyer", "0,0,80"); Npc(world, "destination", "140,0,220", "Character", false);
        world.Simulate(); Assert.Null(AiWorld.Of(world).Paths);
        Send(npc, 28, "destination"); var start = world.WorldMatrix(npc.Index).Translation;
        var distance = 0f; var previous = start;
        for (var tick = 0; tick < 8; tick++)
        { world.Simulate(); var current = world.WorldMatrix(npc.Index).Translation; distance += Vector3.Distance(current, previous); previous = current; }
        var travelled = world.WorldMatrix(npc.Index).Translation - start;
        Assert.InRange(distance, 48.9f, 49.1f); Assert.True(travelled.X > 0 && travelled.Z > 0, $"travelled={travelled}");
        Assert.Equal(-6, npc.Brain.PathState); Assert.Equal(Vector3.Zero, npc.State.Move);
    }
    [Fact]
    public void PauseAndMovementToggleStopFlightAndReleaseCanStartANewRoute()
    {
        var world = Room(); var npc = Npc(world, "flyer", "0,0,80"); Npc(world, "destination", "700,0,80", "Character", false);
        world.Simulate(); Send(npc, 28, "destination"); world.Simulate(); Assert.Equal(Vector3.Zero, npc.Core.Velocity); world.Simulate();
        Assert.True(npc.Core.Velocity.X > 6.9f);
        AiWorld.Of(world).MoveEnabled = false; var stopped = world.WorldMatrix(npc.Index).Translation;
        world.Simulate(); Assert.Equal(stopped, world.WorldMatrix(npc.Index).Translation);
        AiWorld.Of(world).MoveEnabled = true; world.Simulate(); Assert.True(npc.Core.Velocity.X > 6.9f);
        AiWorld.Of(world).Enabled = false; stopped = world.WorldMatrix(npc.Index).Translation;
        world.Simulate(); Assert.Equal(stopped, world.WorldMatrix(npc.Index).Translation);
        AiWorld.Of(world).Enabled = true; world.Simulate(); Assert.True(npc.Core.Velocity.X > 6.9f);
        Send(npc, 2); world.Simulate(); Assert.Equal(Vector3.Zero, npc.Core.Velocity);
        Send(npc, 0); Send(npc, 28, "destination"); world.Simulate(); world.Simulate(); Assert.True(npc.Core.Velocity.X > 6.9f);
        npc.Brain.Spawn(); Assert.False(npc.Brain.ScriptBusy); Assert.False(npc.Brain.ScriptVelocityControlsAcceleration);
    }
    [Fact]
    public void WraithIsBlindAndDeafEvenWhenGenericRangesAreLarge()
    {
        var world = Room(); var npc = Npc(world, "flyer", "0,0,80"); var target = Npc(world, "target", "500,0,80", "Character", false);
        npc.Ai.Evaluate("AI_AWARENESS", "200"); npc.Ai.Evaluate("AI_SIGHT", "100"); npc.Ai.Evaluate("AI_HEARING", "100");
        world.Simulate(); Assert.False(npc.Brain.Knowledge.Awareness(target));
        Assert.False(npc.Brain.Knowledge.Sight(target, true)); Assert.False(npc.Brain.Knowledge.Hearing(target));
        world.Physics.PlaceAt(target.Index, new(100, 0, 80)); world.Simulate();
        Assert.True(npc.Brain.Knowledge.Awareness(target));
    }
    [Fact]
    public void ScriptMoveRespectsAnAlreadyClaimedMovementDevice()
    {
        var world = Room(); var npc = Npc(world, "flyer", "0,0,80"); world.Simulate();
        var before = npc.Brain.ScriptVelocityControlsAcceleration;
        npc.Brain.Devices.BeginTick(); Assert.True(npc.Brain.Devices.Move(Vector3.Zero));
        Assert.False(npc.Brain.MoveTo(new(100, 0, 80), 7));
        npc.Brain.MoveTowards(new(100, 0, 80), 7);
        Assert.Equal(before, npc.Brain.ScriptVelocityControlsAcceleration);
    }
    [Fact]
    public void AFullTurnStopsAndChangingGoalResetsTheTurn()
    {
        var world = Room(); var npc = Npc(world, "flyer", "0,0,80"); world.Simulate();
        for (var tick = 0; tick < 34; tick++)
        {
            npc.Brain.Devices.BeginTick(); Assert.True(npc.Brain.MoveTo(new(-100, 0, 80), 7));
            npc.Brain.PrepareScriptMotion();
        }
        Assert.Equal(Vector3.Zero, npc.Core.Velocity);
        npc.Brain.Devices.BeginTick(); Assert.True(npc.Brain.MoveTo(new(100, 0, 80), 7)); npc.Brain.PrepareScriptMotion();
        Assert.Equal(Vector3.Zero, npc.Core.Velocity);
        npc.Brain.Devices.BeginTick(); Assert.True(npc.Brain.MoveTo(new(100, 0, 80), 7)); npc.Brain.PrepareScriptMotion();
        Assert.InRange(npc.Core.Velocity.X, 6.9f, 7.1f);
        Assert.Equal(-6, npc.Brain.PathState);
    }
    [Fact]
    public void GhostFlightCrossesTheRoomWallWithoutDoubleMovement()
    {
        var world = Room(); var npc = Npc(world, "flyer", "900,0,80"); Npc(world, "destination", "1200,0,80");
        world.Simulate(); Send(npc, 28, "destination"); var start = world.WorldMatrix(npc.Index).Translation;
        for (var tick = 0; tick < 25; tick++) { world.Simulate(); }
        Assert.InRange(world.WorldMatrix(npc.Index).M41 - start.X, 167.9f, 168.1f);
        Assert.True(world.WorldMatrix(npc.Index).M41 > 1000);
    }
    [Fact]
    public void ZeroTurnStopsWithoutWritingNonFinitePhysics()
    {
        var world = Room(); var npc = Npc(world, "flyer", "0,0,80"); npc.Ai.Evaluate("AI_MAXTURN", "0"); world.Simulate();
        npc.Brain.Devices.BeginTick(); Assert.True(npc.Brain.MoveTo(new(-100, 0, 80), 7)); npc.Brain.PrepareScriptMotion();
        Assert.Equal(Vector3.Zero, npc.Core.Velocity);
    }
    private static (ServerWorld World, CharacterObject Npc) ArmedWraith(int attacks = -1, float speed = 0, World? level = null)
    {
        var sphere = TestWorld.Node("weapon_contact", ("RPGCLASS", "spheredamage"), ("AI_TYPE", "MELEE_WRAITH"),
            ("ITEMTYPE", "0"), ("DAMAGE", "10, magic"), ("SKILL", "-1"), ("HITRADIUS", "8"), ("RELOADTIME", "1"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([sphere])); files.AddWorld("Physics.xw", level ?? TestBsp.Level(1000, 300, []));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0"))]);
        var keys = TestWorld.Node("npc", ("CLASSNAME", "Character"), ("TARGETNAME", "wraith"), ("ORIGIN", "0,0,80"),
            ("AI_TYPE", "Wraith"), ("AI_BEHAVIOUR", "Wraith"), ("AI_ACTIVATED", "1"), ("AI_AWARENESS", "200"),
            ("AI_SKILL", "100"),
            ("AI_MAXSPEED", speed.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("AI_IDLESPEED", "7"),
            ("SPEED_FORWARD", speed.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("PHYS_FLYER", "1"), ("PHYS_WIDTH", "10"), ("PHYS_HEIGHT", "10"),
            ("TEAM", "0"), ("AI_WRAITHTIMER", "0.01"));
        if (attacks >= 0) { keys.SetValue("AI_WRAITHATTACKS", attacks.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_HEALTH", "100"), ("ATTRIB_MAXHEALTH", "100"), ("ATTRIB_WAIT", "0"), ("WEAPON_CONTACT", ""));
        rpg.Value = "char"; keys.Add(rpg);
        return (world, Assert.IsType<CharacterObject>(world[world.Create(keys)]));
    }
    private static CharacterObject Enemy(ServerWorld world, string name, Vector3 position, int team = 1, bool player = false)
    {
        world.Files.AddXmd(@"XMD:players\contact", CombatTests.Model(
            [CombatTests.Box(new(0, 0, 5), new(5, 5, 5), 0)], [Vector3.Zero]));
        var keys = TestWorld.Node("enemy", ("CLASSNAME", "Character"), ("TARGETNAME", name),
            ("ORIGIN", FormattableString.Invariant($"{position.X},{position.Y},{position.Z}")), ("TEAM", team.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("MODEL", @"players\contact"), ("PHYS_WIDTH", "16"), ("PHYS_HEIGHT", "10"), ("PHYS_NOGRAVITY", "1"),
            ("PHYS_GHOST", "1"), ("AI_ACTIVATED", "1"), ("AI_ONSTART_PAUSE", "1"), ("PROTECTION_FACTOR_SKIN", "0, All=0"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_HEALTH", "100"), ("ATTRIB_MAXHEALTH", "100")); rpg.Value = "char"; keys.Add(rpg);
        var slot = player ? world.AddPlayer(0).Slot : -1;
        var enemy = Assert.IsType<CharacterObject>(world[world.Create(keys, parameters: player ? [slot] : [])]);
        if (player) { world.SetPlayerObject(slot, enemy.Index); }
        return enemy;
    }
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void SpawnWaitDoesNotSpendTheKamikazeCounterBeforeContact(int wait)
    {
        var (world, npc) = ArmedWraith(1);
        npc.Rpg.Attribute("wait").Current = wait;
        for (var tick = 0; tick < 12; tick++) { world.Simulate(); }
        Assert.False(npc.IsDead);
        Assert.Equal(1, npc.Brain.WraithAttacksRemaining);
        Assert.Equal(0, npc.Rpg.Attribute("wait").Current);
    }

    [Fact]
    public void RespawnClearsThePendingContactBeforeAnUnrelatedWait()
    {
        var (world, npc) = ArmedWraith(1);
        var enemy = Enemy(world, "enemy", new(23.5f, 0, 80));
        world.Simulate();
        Assert.Equal(90, enemy.State.Health);
        world.Destroy(enemy.Index);
        npc.Brain.Spawn(); npc.Brain.Wake();
        npc.Rpg.Attribute("wait").Current = 1;
        world.Simulate();
        Assert.False(npc.IsDead);
        Assert.Equal(1, npc.Brain.WraithAttacksRemaining);
    }

    [Fact]
    public void MissesDoNotStartReloadOrSpendTheKamikazeCounter()
    {
        var (world, npc) = ArmedWraith(1);
        for (var tick = 0; tick < 45; tick++) { world.Simulate(); }
        Assert.False(npc.IsDead); Assert.Equal(1, npc.Brain.WraithAttacksRemaining);
        Assert.Equal(0, npc.Rpg.Attribute("wait").Current);
    }
    [Fact]
    public void SuccessfulContactArmsOrdinaryDeathOnTheLastReloadTick()
    {
        var (world, npc) = ArmedWraith(1); var enemy = Enemy(world, "enemy", new(23.5f, 0, 80));
        world.Classes.Register("DeathReceiver", static () => new DeathReceiver());
        var receiver = Assert.IsType<DeathReceiver>(world[world.Create(TestWorld.Node("receiver", ("CLASSNAME", "DeathReceiver"), ("TARGETNAME", "death")))]);
        npc.Ai.Evaluate("AI_EVENT_ON_DIE", "0x110;death;1");
        world.Simulate(); Assert.Equal(90, enemy.State.Health); Assert.Equal(19, npc.Rpg.Attribute("wait").Current);
        Assert.Equal(1, npc.Brain.WraithAttacksRemaining);
        for (var tick = 0; tick < 18; tick++) { world.Simulate(); Assert.False(npc.IsDead); }
        Assert.Equal(1, npc.Rpg.Attribute("wait").Current);
        world.Simulate(); Assert.True(npc.IsDead); Assert.False(npc.IsDestroyed);
        Assert.Equal(0, npc.Brain.WraithAttacksRemaining); Assert.Equal(90, enemy.State.Health);
        Assert.Equal(AiCore.WraithPhase.Idle, npc.Brain.WraithState); Assert.Equal(ObjectReference.None, npc.Brain.WraithTarget);
        npc.Brain.Died(); world.Simulate(); Assert.Equal(1, receiver.Count);
    }
    [Fact]
    public void ContactRefreshAndReloadOrderMatchOriginalCharTick()
    {
        using var golden = Golden();
        foreach (var sample in Fixture.Rows(golden.RootElement, "reload"))
        {
            var (world, npc) = ArmedWraith();
            if (sample.GetProperty("hit").GetBoolean()) { Enemy(world, "enemy", new(23.5f, 0, 80)); }
            npc.Rpg.Attribute("wait").Current = sample.GetProperty("wait").GetInt32();
            world.Simulate();
            Assert.Equal(4, sample.GetProperty("refreshes").GetInt32());
            Assert.Equal(sample.GetProperty("after").GetInt32(), npc.Rpg.Attribute("wait").Current);
        }
    }
    [Fact]
    public void StaticContactBoxBoundariesMatchOriginalIncludingDeepOverlapWithoutContact()
    {
        using var golden = Golden();
        foreach (var sample in Fixture.Rows(golden.RootElement, "contactBox"))
        {
            var own = Point(sample.GetProperty("own")); var other = Point(sample.GetProperty("other"));
            var hit = CollisionInfo.Create() with { TraceMode = 2 };
            Assert.Equal(sample.GetProperty("overlap").GetBoolean(), BuiltInShapes.AxisAlignedBoxes(own, own, other, other,
                Point(sample.GetProperty("sizeA")), Point(sample.GetProperty("sizeB")), true, ref hit));
            Assert.Equal(sample.GetProperty("contact").GetBoolean(), hit.IsHit);
            if (hit.IsHit) { Assert.InRange(Math.Abs(sample.GetProperty("distance").GetSingle() - hit.Distance), 0, 2e-5); }
        }
    }
    [Fact]
    public void ScriptPauseDoesNotDisableEquippedContactRefresh()
    {
        var (world, npc) = ArmedWraith(1); var enemy = Enemy(world, "enemy", new(23.5f, 0, 80));
        Send(npc, 2); world.Simulate();
        Assert.True(npc.Brain.ScriptBusy); Assert.Equal(90, enemy.State.Health); Assert.Equal(19, npc.Rpg.Attribute("wait").Current);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void WorldOrPhysicalObjectContactPreventsDamageToTheCharacter(bool floor)
    {
        var (world, npc) = ArmedWraith(1);
        var origin = world.WorldMatrix(npc.Index).Translation;
        if (floor) { origin.Z = 6; world.Physics.PlaceAt(npc.Index, origin); }
        var enemy = Enemy(world, "enemy", origin + new Vector3(23.5f, 0, 0));
        if (!floor)
        {
            var blocker = world.Create(TestWorld.Node("blocker", ("CLASSNAME", "Model"),
                ("PHYSPRIM0", "BOX,1,1,1,0,0,0,,PHYSOBJECT,")));
            world.Physics.PlaceAt(blocker, origin + new Vector3(8.25f, 0, 0));
        }
        world.Simulate();
        Assert.Equal(100, enemy.State.Health); Assert.Equal(0, npc.Rpg.Attribute("wait").Current);
        Assert.Equal(1, npc.Brain.WraithAttacksRemaining);
    }
    [Fact]
    public void DeepCharacterOverlapWithoutAContactDoesNotStartReload()
    {
        var (world, npc) = ArmedWraith(1); var enemy = Enemy(world, "enemy", new(7, 0, 80));
        world.Simulate(); Assert.Equal(100, enemy.State.Health); Assert.Equal(0, npc.Rpg.Attribute("wait").Current);
        Assert.Equal(1, npc.Brain.WraithAttacksRemaining);
    }
    [Fact]
    public void KamikazeCounterAndTimerMatchOriginalBranches()
    {
        using var golden = Golden();
        foreach (var sample in Fixture.Rows(golden.RootElement, "kamikaze"))
        {
            var (world, npc) = ArmedWraith(sample.GetProperty("attacks").GetInt32());
            var enemy = Enemy(world, "enemy", new(23.5f, 0, 80));
            world.Simulate();
            Assert.Equal(90, enemy.State.Health);
            world.Destroy(enemy.Index);
            npc.Rpg.Attribute("wait").Current = sample.GetProperty("wait").GetInt32(); world.Simulate();
            Assert.Equal(sample.GetProperty("remaining").GetInt32(), npc.Brain.WraithAttacksRemaining);
            Assert.Equal(sample.GetProperty("armed").GetBoolean(), npc.IsDead);
        }
    }
    [Fact]
    public void VultureAndDragonBatDefaultsSurviveAndRepeatContactAfterReload()
    {
        var (world, npc) = ArmedWraith(); var enemy = Enemy(world, "enemy", new(23.5f, 0, 80));
        for (var tick = 0; tick < 45; tick++) { world.Simulate(); }
        Assert.False(npc.IsDead); Assert.Equal(-1, npc.Brain.WraithAttacksRemaining); Assert.True(enemy.State.Health == 70, $"HP={enemy.State.Health}, wait={npc.Rpg.Attribute("wait").Current}, own={npc.Core.Position}, enemy={enemy.Core.Position}");
    }
    [Fact]
    public void FriendlyOrImmuneContactDoesNotArmDeath()
    {
        var (world, npc) = ArmedWraith(1); var enemy = Enemy(world, "ally", new(23.5f, 0, 80), team: 0);
        for (var tick = 0; tick < 25; tick++) { world.Simulate(); }
        Assert.Equal(100, enemy.State.Health); Assert.Equal(0, npc.Rpg.Attribute("wait").Current); Assert.Equal(1, npc.Brain.WraithAttacksRemaining);
        world.Send(enemy.Index, new ObjectMessage(GameMessages.SetTeam, 1)); world.Send(enemy.Index, new ObjectMessage(GameMessages.Immortal, 1));
        for (var tick = 0; tick < 25; tick++) { world.Simulate(); }
        Assert.False(npc.IsDead); Assert.Equal(100, enemy.State.Health); Assert.Equal(1, npc.Brain.WraithAttacksRemaining);
    }
    [Fact]
    public void AutonomousFlightChoosesAnEnemyAndPassesThroughApproachAndDive()
    {
        var (world, npc) = ArmedWraith(speed: 7); var enemy = Enemy(world, "enemy", new(40, 0, 80));
        world.Send(enemy.Index, new ObjectMessage(GameMessages.Immortal, 1));
        var phases = new HashSet<AiCore.WraithPhase>();
        for (var tick = 0; tick < 110; tick++) { world.Simulate(); phases.Add(npc.Brain.WraithState); }
        Assert.Equal(world.Reference(enemy.Index), npc.Brain.WraithTarget);
        Assert.Contains(AiCore.WraithPhase.Approach, phases); Assert.True(phases.Contains(AiCore.WraithPhase.Dive), $"phases={string.Join(',', phases)}, own={npc.Core.Position}, enemy={enemy.Core.Position}, goal={npc.Brain.Goal}, wait={npc.Rpg.Attribute("wait").Current}, weapon={npc.Brain.Weapon?.Class}");
        Assert.Equal(100, enemy.State.Health); Assert.Equal(-6, npc.Brain.PathState);
        Send(npc, 69); world.Simulate(); Assert.Equal(AiCore.WraithPhase.Idle, npc.Brain.WraithState); Assert.Equal(ObjectReference.None, npc.Brain.WraithTarget);
        Send(npc, 75); world.Simulate(); Assert.Equal(AiBehaviourKind.Wraith, npc.Brain.Behaviour);
    }
    // ReviewV12 W12-1: в тесноте свободной точки для пике нет, и призрак навсегда висел в этой фазе.
    [Fact]
    public void ADiveWithoutAFreePointGoesStraightAheadAndEnds()
    {
        var (world, npc) = ArmedWraith(speed: 7, level: TestBsp.NavigableLevel(1000, 300,
            NavigationBuilder.Grid(_ => 0, 8, new(-1024, -256, 0))));
        var enemy = Enemy(world, "enemy", new(40, 0, 80));
        world.Send(enemy.Index, new ObjectMessage(GameMessages.Immortal, 1));
        int dives = 0, stuck = 0;
        for (var tick = 0; tick < 200; tick++)
        {
            world.Simulate();
            stuck = npc.Brain.WraithState == AiCore.WraithPhase.Dive ? stuck + 1 : 0;
            if (stuck == 1) { dives++; }
            Assert.True(stuck < 60, $"пике не кончается: own={npc.Core.Position}, goal={npc.Brain.Goal}");
        }

        Assert.True(dives > 0);
    }
    [Fact]
    public void TargetDeathSelectsTheOtherPlayerAndSpawnClearsState()
    {
        var (world, npc) = ArmedWraith(speed: 7); var first = Enemy(world, "first", new(80, 0, 80), player: true);
        var second = Enemy(world, "second", new(150, 0, 80), player: true);
        world.Simulate(); Assert.Equal(world.Reference(first.Index), npc.Brain.WraithTarget);
        world.Destroy(first.Index); world.Simulate(); Assert.Equal(world.Reference(second.Index), npc.Brain.WraithTarget);
        npc.Brain.Spawn(); Assert.Equal(ObjectReference.None, npc.Brain.WraithTarget); Assert.Equal(AiCore.WraithPhase.Idle, npc.Brain.WraithState);
    }
    [Theory]
    [InlineData("Vatar")] [InlineData("DurzuSpawn")]
    public void SpecialCoresAcceptGroundHoldAndFollow(string type)
    {
        var world = PhysicsTests.RoomOf(TestBsp.NavigableLevel(1000, 300,
            NavigationBuilder.Grid(c => c.Z == 0 ? (byte)0 : (byte)1, 4, new(-1024, -256, 0))), "GameCampaign");
        var npc = Npc(world, "special", "0,0,1", type, false); world.Send(npc.Index, new ObjectMessage(GameMessages.SetTeam, 0)); Enemy(world, "leader", new(300, 0, 1), team: 0);
        world.Simulate(); Assert.True(npc.Brain.SupportsGroundBehaviour); Assert.Equal(AiBehaviourKind.Hold, npc.Brain.Behaviour);
        Send(npc, 67, "leader"); var start = npc.Core.Position;
        for (var tick = 0; tick < 8; tick++) { world.Simulate(); }
        Assert.Equal(AiBehaviourKind.Follow, npc.Brain.Behaviour); Assert.True(npc.Core.Position.X > start.X);
    }
    [Theory]
    [InlineData("Dragon", true)] [InlineData("Durzu", true)] [InlineData("Vatar", true)] [InlineData("Zurana", true)]
    [InlineData("Character", false)] [InlineData("Wraith", false)] [InlineData("DurzuSpawn", false)]
    public void BossesKeepActivationWhenTheOrdinaryDeactivationTimerExpires(string type, bool staysActive)
    {
        var world = Room(); var npc = Npc(world, "special", "0,0,80", type);
        npc.Ai.Evaluate("AI_ACTIVATED", "0"); npc.Ai.Evaluate("AI_ACTIVATIONTIME", "0");
        npc.Brain.Spawn(); npc.Brain.Wake(3);
        for (var tick = 0; tick < 30; tick++) { world.Simulate(); }
        Assert.Equal(staysActive, npc.Brain.Active); Assert.Equal(staysActive ? 3 : 1, npc.Brain.Activation);
    }
    [Fact]
    public void AreaInfoUsesInvisibleVolumeAndOriginalBoundaryRules()
    {
        var world = Room(); var area = Assert.IsType<AreaInfoObject>(world[world.Create(TestWorld.Node("area",
            ("CLASSNAME", "AreaInfo"), ("ORIGIN", "0,0,80"), ("PHYSPRIM0", "BOX,10,20,30,0,0,0,,STATIC,")))]);
        Assert.True(area.Contains(new(10, 20, 110))); Assert.False(area.Contains(new(-10, 0, 80)));
        Assert.False(area.Contains(new(0, -20, 80))); Assert.False(area.Contains(new(0, 0, 50)));
        Assert.Equal(0, area.Core.Model0);
    }
}
