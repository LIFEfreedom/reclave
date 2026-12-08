using System.Text.Json;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Tests;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using System.Numerics;
using System.Reflection;
using Reclave.Formats.Worlds;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AiFullFrameRegressionTests
{
    [Fact]
    public void AcceptedZeroLookStillProducesTheNativeControlRecord()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiLookSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var units = fixture.RootElement.GetProperty("zeroCommand").GetProperty("units");
        var devices = new AiDevices(); Assert.True(devices.Look(0, 0));
        var record = Assert.Single(devices.BuildFrame().Records, r => r.Type == Reclave.Engine.ControlType.Look);
        Assert.Equal(units[1].GetInt32(), record.Int16(2)); Assert.Equal(units[2].GetInt32(), record.Int16(4));
    }

    [Fact]
    public void InactiveDiagnosticsDistinguishTheNativeInstanceFromConfiguredBehaviour()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiStartupSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        foreach (var row in Fixture.Rows(fixture.RootElement.GetProperty("inactive"), "rows"))
        {
            var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
            var kind = (AiBehaviourKind)row.GetProperty("configured").GetInt32();
            var npc = Npc(world, "NPC", 0, 0, ("AI_BEHAVIOUR", kind.ToString()));
            world.Simulate();
            using var buffer = new MemoryStream(); using (var writer = new Utf8JsonWriter(buffer)) { npc.Brain.WriteDiagnostics(writer); }
            using var state = JsonDocument.Parse(buffer.ToArray());
            Assert.False(state.RootElement.GetProperty("initialized").GetBoolean());
            Assert.Equal(row.GetProperty("instance").GetInt32(), state.RootElement.GetProperty("behaviour").GetInt32());
            Assert.Equal((int)kind, state.RootElement.GetProperty("configuredBehaviour").GetInt32());
            Assert.Equal(kind, npc.Brain.Behaviour);
        }
    }

    [Fact]
    public void SelectingACombatTargetKeepsTheNavigationState()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiTargetSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var sample = fixture.RootElement.GetProperty("after");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 100, 1);
        npc.Brain.Knowledge.Entry(enemy).Set(AiFact.Spotted | AiFact.Detected, true);
        typeof(AiCore).GetProperty(nameof(AiCore.Target))!.SetValue(npc.Brain, world.Reference(enemy.Index));
        typeof(AiCore).GetProperty(nameof(AiCore.PathState))!.SetValue(npc.Brain, 3);
        var before = fixture.RootElement.GetProperty("before").GetProperty("goal");
        typeof(AiCore).GetProperty(nameof(AiCore.Goal))!.SetValue(npc.Brain, new Vector3(before[0].GetSingle(), before[1].GetSingle(), before[2].GetSingle()));
        var selected = typeof(AiCore).GetMethod(PrivateMembers.AiCore.CombatTarget, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(npc.Brain, []);
        Assert.Same(enemy, selected);
        Assert.Equal(sample.GetProperty("pathState").GetInt32(), npc.Brain.PathState);
        var goal = sample.GetProperty("goal");
        Assert.Equal(new Vector3(goal[0].GetSingle(), goal[1].GetSingle(), goal[2].GetSingle()), npc.Brain.Goal);
    }

    [Fact]
    public void ImmuneKeyDoesNotEmitAnotherMessageAtStartup()
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0, ("AI_ONSTART_IMMUNE", "1"), ("AI_ACTIVATED", "1"));
        Assert.True(npc.IsImmune);
        var immuneMessages = 0;
        world.DiagnosticMessage = (index, message) => { if (index == npc.Index && message.Code == GameMessages.Immortal) { immuneMessages++; } };
        world.Simulate(); Assert.True(npc.IsImmune); Assert.Equal(0, immuneMessages);
    }

    [Fact]
    public void AlliedPlayerLodDoesNotQueryTheFriendCache()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiStartupSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0, ("AI_ONSTART_PAUSE", "1"));
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, 0);
        var player = world.AddPlayer(0);
        var avatar = world.Create(TestWorld.Node("avatar", ("CLASSNAME", "Character"), ("TEAM", "0"), ("ORIGIN", "200,0,80"),
            ("PHYS_NOGRAVITY", "1")), parameters: [player.Slot]);
        world.SetPlayerObject(player.Slot, avatar);
        for (var tick = 1; tick <= 11; tick++)
        {
            world.Simulate();
            var sample = Fixture.Rows(fixture.RootElement.GetProperty("allied"), "rows").FirstOrDefault(r => r.GetProperty("tick").GetInt32() == tick);
            if (sample.ValueKind == JsonValueKind.Undefined) { continue; }
            var original = Fixture.Rows(sample, "knowledge").Single(e => e.GetProperty("index").GetInt32() == 544);
            var entry = npc.Brain.Knowledge.Entries.Single(e => e.Target.Index == avatar);
            Assert.Equal(original.GetProperty("flags").GetInt32(), (int)entry.Flags);
            Assert.Equal(original.GetProperty("mask").GetInt32(), (int)entry.Checked);
        }
    }

    [Fact]
    public void AlertMessageConfirmsBothDetectionAndHostility()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiCoreContracts.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var sample = fixture.RootElement.GetProperty("alert");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 100, 1);
        world.Send(npc.Index, new ObjectMessage(0x6002, enemy.Index));
        var entry = Assert.Single(npc.Brain.Knowledge.Entries);
        Assert.Equal(sample.GetProperty("flags").GetInt32(), (int)entry.Flags);
        Assert.Equal(sample.GetProperty("checked").GetInt32(), (int)entry.Checked);
    }

    [Fact]
    public void HearingUsesAnIndependentBodyTraceWithoutChangingTheVisualLosCache()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiHearingSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        foreach (var row in Fixture.Rows(fixture.RootElement, "rows"))
        {
            var raw = row.GetProperty("draw").GetInt32(); var wall = row.GetProperty("wall").GetBoolean();
            var result = AiPerception.Hearing(6, 50, 500, Vector3.Zero, new(100, 0, 0), 0, 100,
                false, false, () => wall, () => raw * (double)(float)(1d / 32767));
            Assert.Equal(row.GetProperty("value").GetBoolean(), result);
        }
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0, ("PHYS_GHOST", "1")); var enemy = Npc(world, "ENEMY", 90, 1, ("PHYS_GHOST", "1"));
        npc.Core.Flags |= ObjectFlags.NoRefresh; enemy.Core.Flags |= ObjectFlags.NoRefresh;
        AiWorld.Of(world).Motion(enemy);
        var position = world.WorldMatrix(enemy.Index).Translation; position.X = 100;
        world.Physics.PlaceAt(enemy.Index, position); world.Simulate();
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, 6);
        var entry = npc.Brain.Knowledge.Entry(enemy);
        world.DiagnosticRandomFraction = (_, _, _) => 10000 * (double)(float)(1d / 32767);
        Assert.True(npc.Brain.Knowledge.Hearing(enemy));
        Assert.Equal((AiFact)0, entry.Checked & AiFact.Los);
    }

    [Fact]
    public void PassiveCoreInvalidatesKnowledgeOnlyAtTheNativeTenTickPhase()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiPassiveSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 100, 1);
        npc.Core.Flags |= ObjectFlags.NoRefresh; enemy.Core.Flags |= ObjectFlags.NoRefresh;
        var entry = npc.Brain.Knowledge.Entry(enemy); entry.Set(AiFact.Spotted, false);
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, fixture.RootElement.GetProperty("initialTick").GetInt32());
        foreach (var row in Fixture.Rows(fixture.RootElement, "rows"))
        {
            world.Simulate(); Assert.True(npc.Brain.Refresh(passive: true));
            Assert.Equal(row.GetProperty("tick").GetInt32(), npc.Brain.Tick);
            Assert.Equal(row.GetProperty("flags").GetInt32(), (int)entry.Flags);
            Assert.Equal(row.GetProperty("checked").GetInt32(), (int)entry.Checked);
        }
    }

    [Fact]
    public void SpotsUsQueriesHostilityAndAttackBeforeReciprocalSight()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiCoreContracts.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var sample = fixture.RootElement.GetProperty("hostileLookup");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 100, 1);
        var entry = npc.Brain.Knowledge.Entry(enemy); entry.Set(AiFact.Detected, true);
        Assert.Equal(sample.GetProperty("value").GetBoolean(), npc.Brain.Knowledge.SpotsUs(enemy));
        Assert.Equal(sample.GetProperty("flags").GetInt32(), (int)entry.Flags);
        Assert.Equal(sample.GetProperty("checked").GetInt32(), (int)entry.Checked);
    }

    [Fact]
    public void NegativeFriendLookupDoesNotMarkTheFactChecked()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiCoreContracts.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var sample = fixture.RootElement.GetProperty("negativeFriend");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 100, 1);
        var entry = npc.Brain.Knowledge.Entry(enemy);
        Assert.Equal(sample.GetProperty("value").GetBoolean(), npc.Brain.Knowledge.Friend(enemy));
        Assert.Equal(sample.GetProperty("flags").GetInt32(), (int)entry.Flags);
        Assert.Equal(sample.GetProperty("checked").GetInt32(), (int)entry.Checked);
    }

    [Fact]
    public void NoiseDelayCountsExecutedActionsInsteadOfElapsedAiTicks()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiNoiseSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var sample = fixture.RootElement.GetProperty("countdown");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0, ("AI_REACTION", "0.1"));
        world.DiagnosticRandomFraction = (_, _, _) => sample.GetProperty("draw").GetInt32() * (double)(float)(1d / 32767);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.NoiseMethod, flags)!.Invoke(npc.Brain, [new Vector3(100, 0, 0)]);
        Assert.Equal(sample.GetProperty("before").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseUntil, flags)!.GetValue(npc.Brain)!);
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, sample.GetProperty("aiTick").GetInt32());
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.TakeAction, flags)!.Invoke(npc.Brain, []);
        Assert.Equal(sample.GetProperty("after").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseUntil, flags)!.GetValue(npc.Brain)!);
        Assert.Equal(sample.GetProperty("messages")[0].GetInt32(), npc.Brain.Devices.Sound);
    }

    [Fact]
    public void MeleeDecisionKeepsNativePhaseAndRemainingTicks()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiMeleeSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        foreach (var row in Fixture.Rows(fixture.RootElement, "rows"))
        {
            var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
            var npc = Npc(world, "NPC", 0, 0, ("PHYS_GHOST", "1"), ("AI_SKILL", row.GetProperty("skill").GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture)));
            var enemy = Npc(world, "ENEMY", 36, 1, ("PHYS_GHOST", "1"));
            npc.Brain.Knowledge.Entry(enemy).Set((AiFact)255, true);
            var motion = enemy.Motion; motion.Look = Vector3.Zero;
            typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, flags)!.SetValue(enemy, motion);
            typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, row.GetProperty("tick").GetInt32());
            typeof(AiCore).GetProperty(nameof(AiCore.Maneuver))!.SetValue(npc.Brain, (AiManeuver)row.GetProperty("maneuver").GetInt32());
            typeof(AiCore).GetField(PrivateMembers.AiCore.ManeuverTicks, flags)!.SetValue(npc.Brain, row.GetProperty("remaining").GetInt32());
            var draws = new Queue<JsonElement>(Fixture.RowsOrEmpty(row, "draws"));
            world.DiagnosticRandomFraction = (_, rule, _) =>
            {
                var draw = draws.Dequeue();
                var expected = draw.GetProperty("site").GetString() switch
                {
                    "1007B0D0" => "AiCore.Engage.7", "1009CA6B" => "AiCombatRules.Choose",
                    "1007B14D" => "AiCore.Engage.9", "1007AF6D" => "AiCore.Engage.Expired", _ => "AiCore.Engage.10",
                };
                Assert.Equal(expected, rule); return draw.GetProperty("raw").GetInt32() * (double)(float)(1d / 32767);
            };
            typeof(AiCore).GetMethod(PrivateMembers.AiCore.SelectMeleeManeuver, flags)!.Invoke(npc.Brain, [enemy, true]);
            Assert.Empty(draws); Assert.Equal(row.GetProperty("result").GetInt32(), (int)npc.Brain.Maneuver);
            Assert.Equal(row.GetProperty("resultRemaining").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.ManeuverTicks, flags)!.GetValue(npc.Brain)!);
            var pause = (int)typeof(AiCore).GetField(PrivateMembers.AiCore.CombatPause, flags)!.GetValue(npc.Brain)!;
            Assert.Equal(row.GetProperty("pause").GetInt32(), pause > 0 ? pause - 1 : pause);
        }
    }

    [Fact]
    public void ConfirmedSpotsUsSurvivesWhileDetectionStillHolds()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiCoreContracts.json")!;
        using var fixture = JsonDocument.Parse(stream);
        foreach (var row in Fixture.Rows(fixture.RootElement, "stickySpotsUs"))
        {
            var entry = new AiKnowledgeEntry(new(7, 1), (AiFact)row.GetProperty("flags").GetInt32(), (AiFact)row.GetProperty("checked").GetInt32());
            var observations = 0;
            var result = entry.SpotsUs(() => entry.Has(AiFact.Detected), () => { observations++; return false; });
            Assert.Equal(row.GetProperty("value").GetBoolean(), result); Assert.Equal(0, observations);
            Assert.Equal((AiFact)row.GetProperty("resultFlags").GetInt32(), entry.Flags);
            Assert.Equal((AiFact)row.GetProperty("resultChecked").GetInt32(), entry.Checked);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReciprocalSpottedQueryUsesExistingKnowledgeOnly(bool remembered)
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiCoreContracts.json")!;
        using var fixture = JsonDocument.Parse(stream);
        Assert.Equal(-1, fixture.RootElement.GetProperty("missingKnowledge").GetProperty("result").GetInt32());
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var observer = Npc(world, "OBSERVER", 0, 0, ("PHYS_GHOST", "1"));
        var target = Npc(world, "TARGET", 20, 1, ("PHYS_GHOST", "1"), ("AI_AWARENESS", "100"), ("AI_REACTION", "0"));
        observer.Brain.Knowledge.Entry(target).Set(AiFact.Detected, true);
        if (remembered) { target.Brain.Knowledge.Entry(observer).Set(AiFact.Detected, true); }
        Assert.Equal(remembered, observer.Brain.Knowledge.SpotsUs(target));
        if (remembered) { Assert.True(Assert.Single(target.Brain.Knowledge.Entries).Has(AiFact.Spotted)); }
        else { Assert.Empty(target.Brain.Knowledge.Entries); }
    }

    [Fact]
    public void BusyLookDeviceDoesNotSpendTheRemainingTurnTicks()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiLookSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0);
        var motion = npc.Motion; motion.Look = Vector3.Zero;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, flags)!.SetValue(npc, motion);
        foreach (var row in Fixture.Rows(fixture.RootElement, "blockedLook"))
        {
            typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, row.GetProperty("tick").GetInt32());
            if (row.GetProperty("refresh").GetBoolean()) { npc.Brain.Devices.BeginTick(); }
            typeof(AiCore).GetMethod(PrivateMembers.AiCore.SmoothLookGoal, flags)!.Invoke(npc.Brain, [.1f, 16]);
            Assert.Equal(row.GetProperty("remaining").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.LookTicks, flags)!.GetValue(npc.Brain)!);
            Assert.Equal(row.GetProperty("lookUnits")[2].GetInt32(), (int)(npc.Brain.Devices.Yaw * 65536d));
        }
    }

    [Fact]
    public void SpottedReleaseStartsCombatInTheSameCoreTick()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiScriptRelease.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var release = Fixture.Rows(fixture.RootElement, "rows").First(x => x.GetProperty("scripted").GetInt32() == 0);
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0, ("AI_ONSTART_PAUSE", "1"), ("AI_ONENEMYSPOTTED_RELEASE", "1"));
        var enemy = Npc(world, "ENEMY", 100, 1);
        world.Simulate(); npc.Brain.Knowledge.Entry(enemy).Set(AiFact.Detected | AiFact.Spotted, true);
        var releaseTarget = -1;
        world.DiagnosticMessage = (index, message) =>
        { if (index == npc.Index && message.Code == GameMessages.AiImpulse && message.Param0 == 0) { releaseTarget = message.Param1; } };
        world.Simulate();
        Assert.False(npc.Brain.ScriptBusy); Assert.Equal(release.GetProperty("activation").GetInt32(), npc.Brain.Activation);
        Assert.Equal(world.Reference(enemy.Index), npc.Brain.EngageTarget);
        Assert.Equal(enemy.Index, releaseTarget);
        Assert.Equal((AiBehaviourKind?)release.GetProperty("combat").GetInt32(),
            (AiBehaviourKind?)typeof(AiCore).GetField(PrivateMembers.AiCore.Combat, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(npc.Brain));
    }

    [Fact]
    public void CatchingFollowDoesNotReserveTheLookAlongThePath()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiLookSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var sample = fixture.RootElement.GetProperty("catchWithoutNavigation");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0, ("PHYS_GHOST", "1"));
        var target = Npc(world, "TARGET", 100, 0, ("PHYS_GHOST", "1"));
        var draws = new Queue<int>(Fixture.Rows(sample, "draws").Select(x => x.GetInt32()));
        world.DiagnosticRandomFraction = (_, _, _) => draws.Dequeue() * (double)(float)(1d / 32767);
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 1, Sender: target.Index));
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.ScriptFollowAction, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(npc.Brain, []);
        Assert.Empty(draws); Assert.Equal(sample.GetProperty("lookFree").GetBoolean(), npc.Brain.Devices.LookFree);
    }

    [Fact]
    public void FollowLookUsesTheNativeUnitPointAtLargeCoordinates()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiLookSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var sample = fixture.RootElement.GetProperty("followLook");
        static Vector3 Point(JsonElement a) => new(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle());
        var position = Point(sample.GetProperty("position")); var axis = Point(sample.GetProperty("axis"));
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0, ("PHYS_GHOST", "1"));
        var target = Npc(world, "TARGET", 200, 0, ("PHYS_GHOST", "1"));
        world.Physics.PlaceAt(npc.Index, position);
        var matrix = new Matrix4x4(axis.X, axis.Y, axis.Z, 0, -axis.Y, axis.X, 0, 0, 0, 0, 1, 0,
            position.X, position.Y + 8, position.Z, 1);
        world.Physics.PlaceInWorld(target.Index, matrix);
        npc.State.CameraStandHead = Point(sample.GetProperty("eye"));
        var motion = npc.Motion; motion.Look = Point(sample.GetProperty("look"));
        typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(npc, motion);
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 1, Sender: target.Index));
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.ScriptFollowAction, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(npc.Brain, []);
        var look = sample.GetProperty("frame").GetProperty("lookUnits");
        Assert.Equal(look[1].GetInt32(), (int)(npc.Brain.Devices.Pitch * 65536d));
        Assert.Equal(look[2].GetInt32(), (int)(npc.Brain.Devices.Yaw * 65536d));
    }

    [Fact]
    public void UnlistedAllyIsNotSeededOrAddedByCoreRegistration()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiCoreContracts.json")!;
        using var fixture = JsonDocument.Parse(stream);
        Assert.Equal(-1, fixture.RootElement.GetProperty("allyRegistration").GetProperty("result").GetInt32());
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var first = Npc(world, "FIRST", 0, 0, ("AI_ONSTART_PAUSE", "1"));
        var second = Npc(world, "SECOND", 200, 0, ("AI_ONSTART_PAUSE", "1"));
        world.Simulate(); world.Simulate();
        Assert.Empty(first.Brain.Knowledge.Entries); Assert.Empty(second.Brain.Knowledge.Entries);
    }

    [Fact]
    public void IdleKeepsNativeTenPercentLookChance()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiLookSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var idle = fixture.RootElement.GetProperty("idle");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0);
        var draws = new Queue<int>(Fixture.Rows(idle, "draws").Select(x => x.GetInt32()));
        world.DiagnosticRandomFraction = (_, _, _) => draws.Dequeue() * (double)(float)(1d / 32767);
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.Idle, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(npc.Brain, []);
        Assert.Empty(draws); Assert.Equal(idle.GetProperty("lookFree").GetBoolean(), npc.Brain.Devices.LookFree);
    }

    [Fact]
    public void FirstNoiseTurnMatchesNativeReasoningAndRandomHeadings()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiLookSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        Assert.Equal("8680d4d412a76608f426b42d89702a3043938d68354fba24f0c33fd3cbffc46a", fixture.RootElement.GetProperty("moduleSha256").GetString());
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        foreach (var row in Fixture.Rows(fixture.RootElement, "noiseTurns"))
        {
            var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
            var npc = Npc(world, "NPC", 0, 0, ("AI_REACTION", "0.1"));
            var motion = npc.Motion; motion.Look = Vector3.Zero;
            typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, flags)!.SetValue(npc, motion);
            npc.Ai.Evaluate("AI_REASONING", row.GetProperty("reasoning").ToString());
            var draws = new Queue<int>(Fixture.Rows(row, "draws").Select(x => x.GetInt32()));
            world.DiagnosticRandomFraction = (_, _, _) => draws.Dequeue() * (double)(float)(1d / 32767);
            var point = row.GetProperty("point");
            typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseField, flags)!.SetValue(npc.Brain,
                world.WorldMatrix(npc.Index).Translation + new Vector3(point[0].GetSingle(), point[1].GetSingle(), point[2].GetSingle()));
            typeof(AiCore).GetMethod(PrivateMembers.AiCore.TurnToNoise, flags)!.Invoke(npc.Brain, []);
            Assert.Empty(draws);
            Assert.Equal(row.GetProperty("heading").GetSingle(), (float)typeof(AiCore).GetField(PrivateMembers.AiCore.LookGoal, flags)!.GetValue(npc.Brain)!);
            Assert.Equal(row.GetProperty("remaining").GetInt32(),
                (int)typeof(AiCore).GetField(PrivateMembers.AiCore.LookTicks, flags)!.GetValue(npc.Brain)!);
        }
    }

    [Fact]
    public void SmoothLookAcceptsANewYawWithTheSamePitch()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiLookSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var sequence = fixture.RootElement.GetProperty("samePitch");
        Assert.Equal(sequence[0].GetProperty("nativeGoal").GetSingle(), sequence[1].GetProperty("nativeGoal").GetSingle());
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        foreach (var row in sequence.EnumerateArray())
        {
            npc.Brain.Devices.BeginTick();
            var heading = row.GetProperty("requested").GetSingle();
            typeof(AiCore).GetMethod(PrivateMembers.AiCore.SmoothLookGoal, flags)!.Invoke(npc.Brain, [heading, 16]);
            Assert.Equal(heading, (float)typeof(AiCore).GetField(PrivateMembers.AiCore.LookGoal, flags)!.GetValue(npc.Brain)!);
        }
    }

    [Fact]
    public void FollowReadsPathDisplacementAfterAnEarlierNpcSampledTheWorld()
    {
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(
            [[[new PathKey(0, new Vector3(0, 0, 80), Quaternion.Identity),
               new PathKey(1, new Vector3(0, 60, 80), Quaternion.Identity)]]]), "GameCampaign");
        Npc(world, "EARLY", -200, 0, ("AI_ONSTART_PAUSE", "1"));
        var path = world.Create(TestWorld.Node("path", ("CLASSNAME", "engine_path"), ("ORIGIN", "0,0,80"),
            ("RESOURCEDATA", "0"), ("FLAGS", "GamePhysics")));
        var follower = Npc(world, "FOLLOWER", 0, 0, ("PHYS_GHOST", "1"));
        for (var tick = 0; tick < 7; tick++) { world.Simulate(); }
        world.Send(follower.Index, new ObjectMessage(GameMessages.AiImpulse, 1, Sender: path));
        world.Simulate();
        Assert.InRange(AiWorld.Of(world).Motion(world[path]!).Y, 2.99f, 3.01f);
        Assert.InRange(follower.State.Move.Length(), .36f, .39f);
    }

    [Fact]
    public void RepeatedNoiseResetsDelayUntilTheFirstTurn()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiNoiseSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        Assert.Equal("8680d4d412a76608f426b42d89702a3043938d68354fba24f0c33fd3cbffc46a", fixture.RootElement.GetProperty("moduleSha256").GetString());
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var draws = new Queue<int>();
        world.DiagnosticRandomFraction = (_, rule, _) => rule == "AiCore.Noise.1" ? draws.Dequeue() * (double)(float)(1d / 32767) : 0;
        var npc = Npc(world, "NPC", 0, 0, ("AI_REACTION", "0.1"));
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var type = typeof(AiCore);
        foreach (var row in Fixture.Rows(fixture.RootElement, "rows"))
        {
            type.GetField(PrivateMembers.AiCore.NoiseTurning, flags)!.SetValue(npc.Brain, row.GetProperty("turning").GetBoolean());
            type.GetField(PrivateMembers.AiCore.Investigating, flags)!.SetValue(npc.Brain, row.GetProperty("investigating").GetBoolean());
            foreach (var raw in Fixture.RowsOrEmpty(row, "draws")) { draws.Enqueue(raw.GetInt32()); }
            var point = row.GetProperty("point");
            type.GetMethod(PrivateMembers.AiCore.NoiseMethod, flags)!.Invoke(npc.Brain, [new Vector3(point[0].GetSingle(), point[1].GetSingle(), point[2].GetSingle())]);
            Assert.Empty(draws);
            Assert.Equal(row.GetProperty("timer").GetInt32(), (int)type.GetField(PrivateMembers.AiCore.NoiseUntil, flags)!.GetValue(npc.Brain)!);
            var expected = row.GetProperty("noise");
            Assert.Equal(new Vector3(expected[0].GetSingle(), expected[1].GetSingle(), expected[2].GetSingle()), type.GetField(PrivateMembers.AiCore.NoiseField, flags)!.GetValue(npc.Brain));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void NativePauseReplacesFollowWithoutActivatingTheCore(int distance)
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiCoreContracts.json")!;
        using var fixture = JsonDocument.Parse(stream);
        Assert.Equal("8680d4d412a76608f426b42d89702a3043938d68354fba24f0c33fd3cbffc46a", fixture.RootElement.GetProperty("moduleSha256").GetString());
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0, ("PHYS_GHOST", "1"));
        var leader = Npc(world, "LEADER", distance, 1, ("PHYS_GHOST", "1"));
        var player = world.AddPlayer(0);
        var playerObject = world.Create(TestWorld.Node("player", ("CLASSNAME", "Character"), ("ORIGIN", "100,100,80"),
            ("PHYS_NOGRAVITY", "1"), ("TEAM", "-2")), parameters: [player.Slot]);
        world.SetPlayerObject(player.Slot, playerObject);
        world.Physics.PlaceAt(leader.Index, world.WorldMatrix(npc.Index).Translation + Vector3.UnitX * distance);
        Assert.InRange(Vector3.Distance(world.WorldMatrix(leader.Index).Translation, world.WorldMatrix(npc.Index).Translation) - distance, -.01f, .01f);
        var signals = new List<int>();
        world.DiagnosticMessage = (target, message) =>
        { if (target == leader.Index && message.Code == ObjectMessages.Impulse) { signals.Add(message.Param0); } };
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 21, Data: "0,0,0"));
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 1, Sender: leader.Index));
        Assert.Equal(fixture.RootElement.GetProperty("followSignals").GetProperty(distance == 0 ? "near" : "far").GetInt32(), Assert.Single(signals));
        Assert.Equal(Fixture.Rows(fixture.RootElement, "followOrders").Select(x => x.GetInt32()), npc.Brain.ScriptOrders.ToArray());
        world.Simulate();
        Assert.Equal(fixture.RootElement.GetProperty("inactiveScriptPriority").GetInt32(), npc.Brain.Priority);
        typeof(AiCore).GetProperty(nameof(AiCore.PathState))!.SetValue(npc.Brain, 3);
        Assert.True(npc.Brain.Devices.PlaySound(60, 20));
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 2));
        var pause = fixture.RootElement.GetProperty("pauseAfterFollow");
        Assert.Equal(pause.GetProperty("activation").GetInt32(), npc.Brain.Activation);
        Assert.Equal(ObjectReference.None, npc.Brain.ScriptFollow);
        Assert.Equal(Fixture.Rows(pause, "orders").Select(x => x.GetInt32()), npc.Brain.ScriptOrders.ToArray());
        Assert.Equal(pause.GetProperty("pathState").GetInt32(), npc.Brain.PathState);
        Assert.Equal(pause.GetProperty("soundFree").GetBoolean(), npc.Brain.Devices.SoundFree);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PausedScriptDoesNotPollUnregisteredPerceptionConditions(bool aggressive)
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0, ("AI_ONSTART_PAUSE", "1"));
        var enemy = Npc(world, "ENEMY", 20, 1);
        if (aggressive) { npc.Ai.Evaluate("AI_ONSTART_AGGRESSIVE", "1"); }
        npc.Rpg.Attribute("wait").Current = 5;
        world.Simulate(); world.Simulate();
        var entry = Assert.Single(npc.Brain.Knowledge.Entries);
        Assert.Equal(world.Reference(enemy.Index), entry.Target);
        Assert.Equal((AiFact)0, entry.Flags); Assert.Equal((AiFact)0, entry.Checked);
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiCoreContracts.json")!;
        using var fixture = JsonDocument.Parse(stream);
        Assert.Equal(fixture.RootElement.GetProperty("enemy").GetProperty("value").GetInt32() != 0, npc.Brain.Knowledge.Enemy(enemy));
        Assert.Equal((AiFact)0, entry.Checked);
        Assert.Empty(enemy.Brain.Knowledge.Entries);
    }

    private static CharacterObject Npc(ServerWorld world, string name, int x, int team, params (string, string)[] keys)
        => Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node(name,
            new[] { ("CLASSNAME", "Character"), ("TARGETNAME", name), ("ORIGIN", $"{x},0,80"), ("PHYS_NOGRAVITY", "1"),
                ("TEAM", team.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("AI_ACTIVATED", "0") }.Concat(keys).ToArray()))]);

    [Fact]
    public void PatienceKeepsNativeInclusiveUpperBound()
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiPersonalityTiming.json")!;
        using var fixture = JsonDocument.Parse(stream);
        Assert.Equal("8680d4d412a76608f426b42d89702a3043938d68354fba24f0c33fd3cbffc46a", fixture.RootElement.GetProperty("moduleSha256").GetString());
        foreach (var row in Fixture.Rows(fixture.RootElement, "rows"))
        {
            var calls = 0;
            var value = AiCombatRules.Patience(Enum.Parse<AiPersonalityKind>(row.GetProperty("personality").GetString()!), () =>
            { calls++; return row.GetProperty("raw").GetInt32() * (double)(float)(1d / 32767); });
            Assert.Equal(row.GetProperty("patience").GetInt32(), value);
            Assert.Equal(row.GetProperty("draws").GetInt32(), calls);
        }
    }

    [Theory]
    [InlineData("startup-pause")]
    [InlineData("startup-aggressive")]
    [InlineData("impulse-pause")]
    [InlineData("external-follow")]
    public void ScriptWindowKeepsNativeActivationAndStillAdvances(string scenario)
    {
        using var stream = typeof(AiFullFrameRegressionTests).Assembly.GetManifestResourceStream("AiScriptActivation.json")!;
        using var fixture = JsonDocument.Parse(stream);
        Assert.Equal("8680d4d412a76608f426b42d89702a3043938d68354fba24f0c33fd3cbffc46a", fixture.RootElement.GetProperty("moduleSha256").GetString());
        var window = fixture.RootElement.GetProperty("windows").GetProperty(scenario);
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        world.DiagnosticRandomFraction = (_, _, _) => 0;
        var keys = window.GetProperty("keys").EnumerateObject().Select(k => (k.Name, k.Value.GetString()!));
        var npc = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("npc", new[] {
            ("CLASSNAME", "Character"), ("ORIGIN", "0,0,80"), ("PHYS_NOGRAVITY", "1"),
            ("AI_ACTIVATED", "0"), ("AI_BEHAVIOUR", "Hold"), ("AI_PERSONALITY", "Passive") }.Concat(keys).ToArray()))]);
        var player = world.AddPlayer(0);
        var target = world.Create(TestWorld.Node("player", ("CLASSNAME", "Character"), ("ORIGIN", "100,0,80"),
            ("PHYS_NOGRAVITY", "1"), ("TEAM", "-2")), parameters: [player.Slot]);
        world.SetPlayerObject(player.Slot, target);
        foreach (var row in Fixture.Rows(window, "rows"))
        {
            if (row.TryGetProperty("beforeImpulse", out var before))
            { world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, before.GetInt32(), Sender: target)); }
            world.Simulate();
            if (row.TryGetProperty("afterImpulse", out var after))
            { world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, after.GetInt32(), Sender: target)); }
            Assert.Equal(row.GetProperty("activation").GetInt32(), npc.Brain.Activation);
            Assert.Equal(row.GetProperty("aiTick").GetInt32(), npc.Brain.Tick);
            if (row.TryGetProperty("scripted", out var scripted)) { Assert.Equal(scripted.GetBoolean(), npc.Brain.ScriptBusy); }
        }
    }
}
