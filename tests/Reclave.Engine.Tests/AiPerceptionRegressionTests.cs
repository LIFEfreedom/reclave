using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Tests;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Game.Server.Rpg;
using Reclave.Formats.Registry;
using Reclave.Formats.Worlds;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AiPerceptionRegressionTests
{
    [Fact]
    public void AnOccupiedMoveDeviceStillUpdatesTheGroundMovementHistory()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var row = fixture.RootElement.GetProperty("busyMovementHistory");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        npc.State.SpeedForward = 6; npc.Ai.Evaluate("AI_MAXSPEED", "7.2"); npc.Brain.Devices.Move(Vector3.Zero);
        npc.Brain.MoveTowards(new Vector3(100, 0, 80), 4);
        Assert.Equal(row.GetProperty("previousSpeed").GetSingle(), (float)typeof(AiCore).GetField(PrivateMembers.AiCore.PreviousSpeed, Private)!.GetValue(npc.Brain)!);
        Assert.Equal(row.GetProperty("previousCoefficient").GetSingle(), (float)typeof(AiCore).GetField(PrivateMembers.AiCore.PreviousCoefficient, Private)!.GetValue(npc.Brain)!);
        Assert.True((bool)typeof(AiCore).GetField(PrivateMembers.AiCore.MovedThisTick, Private)!.GetValue(npc.Brain)!);
        Assert.Equal(Vector3.Zero, (Vector3)typeof(AiDevices).GetField(PrivateMembers.AiDevices.Move, Private)!.GetValue(npc.Brain.Devices)!);
    }

    [Fact]
    public void AStationaryTickClearsTheMovementCorrectionHistory()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var row = fixture.RootElement.GetProperty("stationaryMovementHistory");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        npc.Ai.Evaluate("AI_ONSTART_PAUSE", "1"); npc.Brain.Wake(); world.Simulate();
        typeof(AiCore).GetField(PrivateMembers.AiCore.PreviousSpeed, Private)!.SetValue(npc.Brain, 6f);
        typeof(AiCore).GetField(PrivateMembers.AiCore.PreviousCoefficient, Private)!.SetValue(npc.Brain, 1.2f);
        world.Simulate();
        Assert.Equal(row.GetProperty("previousSpeed").GetSingle(), (float)typeof(AiCore).GetField(PrivateMembers.AiCore.PreviousSpeed, Private)!.GetValue(npc.Brain)!);
        Assert.Equal(row.GetProperty("previousCoefficient").GetSingle(), (float)typeof(AiCore).GetField(PrivateMembers.AiCore.PreviousCoefficient, Private)!.GetValue(npc.Brain)!);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    public void RiposteRechecksTheWeaponDeviceBeforeDispatchingTheNextManeuver(int counter)
    {
        using var fixture = GoldenDocument("AiMeleeSequence.json"); var row = fixture.RootElement.GetProperty("riposteDispatch");
        var (world, _, npc, enemy) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
        world.Send(enemy.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        world.Physics.Arrange(enemy.Index, Matrix4x4.CreateTranslation(20, 0, 1), default);
        npc.Ai.Evaluate("AI_SKILL", "100"); npc.Brain.SetPersonality(AiPersonalityKind.Berserker); npc.Brain.RefreshWeapons();
        npc.Rpg.Attribute("wait").Current = 0;
        typeof(AiWeapon).GetProperty(nameof(AiWeapon.AttackCounter))!.SetValue(npc.Brain.Weapon, counter);
        typeof(AiCore).GetField(PrivateMembers.AiCore.MeleeThreshold, Private)!.SetValue(npc.Brain, 1);
        world.DiagnosticRandomFraction = (_, rule, _) => throw new InvalidOperationException(rule);
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.ExecuteManeuver, Private)!.Invoke(npc.Brain, [enemy, AiManeuver.Riposte, true]);
        Assert.Equal(row.GetProperty("phase").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.ChargePhase, Private)!.GetValue(npc.Brain)!);
        var buttons = (ControlButtons)Assert.Single(npc.Brain.Devices.BuildFrame().Records, r => r.Type == ControlType.Buttons).UInt32(0);
        Assert.True(buttons.HasFlag(ControlButtons.Attack));
    }

    [Fact]
    public void FreeCombatPointAlternatesFromTheNativeFirstSideAfterAnObstruction()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json");
        foreach (var row in Fixture.Rows(fixture.RootElement.GetProperty("freePointSearchSide"), "rows"))
        {
            var world = PhysicsTests.RoomOf(TestBsp.NavigableLevel(1000, 300,
                NavigationBuilder.Grid(c => c.Z < 10 || c.X is 36 or 37 ? (byte)0 : (byte)1,
                    1, new(-256, -256, 0))), "GameCampaign");
            var npc = Npc(world, "NPC", 0, 0);
            world.Physics.Arrange(npc.Index, Matrix4x4.CreateTranslation(0, 0, 82), default);
            var draws = 0;
            world.DiagnosticRandomFraction = (_, rule, _) =>
            { Assert.Equal("AiCore.FreeCombatPoint.1", rule); draws++; return row.GetProperty("raw").GetInt32() * (double)(float)(1d / 32767); };
            var point = (Vector3)typeof(AiCore).GetMethod(PrivateMembers.AiCore.FreeCombatPoint, Private)!.Invoke(npc.Brain, [0d, 64f, .25d, (double?).25d])!;
            Assert.Equal(1, draws); Assert.NotEqual(new Vector3(float.MaxValue), point);
            Assert.Equal(Math.Sign(row.GetProperty("point")[1].GetSingle()), Math.Sign(point.Y));
        }
    }

    [Fact]
    public void ScriptFollowKeepsTheNativeCatchUpThresholds()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json");
        foreach (var row in Fixture.Rows(fixture.RootElement.GetProperty("followCatchThresholds"), "rows"))
        {
            var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
            var npc = Npc(world, "NPC", 0, 0); var target = Npc(world, "TARGET", row.GetProperty("distance").GetInt32(), 0);
            world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 1, Sender: target.Index));
            var point = world.WorldMatrix(npc.Index).Translation + new Vector3(row.GetProperty("catchPoint").GetSingle(), 0, 0);
            typeof(AiCore).GetField(PrivateMembers.AiCore.ScriptCatching, Private)!.SetValue(npc.Brain, row.GetProperty("catchingBefore").GetBoolean());
            typeof(AiCore).GetField(PrivateMembers.AiCore.CatchPoint, Private)!.SetValue(npc.Brain, point);
            world.DiagnosticRandomFraction = (_, _, _) => 0;
            typeof(AiCore).GetMethod(PrivateMembers.AiCore.ScriptFollowAction, Private)!.Invoke(npc.Brain, []);
            Assert.Equal(row.GetProperty("catchingAfter").GetBoolean(),
                (bool)typeof(AiCore).GetField(PrivateMembers.AiCore.ScriptCatching, Private)!.GetValue(npc.Brain)!);
            Assert.Equal(row.GetProperty("snaps").GetArrayLength() == 0 ? point : new Vector3(float.MaxValue),
                (Vector3)typeof(AiCore).GetField(PrivateMembers.AiCore.CatchPoint, Private)!.GetValue(npc.Brain)!);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void ScriptAnimationDoesNotAddAnUnrequestedMoveRecord(int remaining)
    {
        using var fixture = GoldenDocument("AiScriptActivation.json"); var row = fixture.RootElement.GetProperty("emptyScriptFrame");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        typeof(AiCore).GetField(PrivateMembers.AiCore.ScriptAnimation, Private)!.SetValue(npc.Brain, 99);
        typeof(AiCore).GetField(PrivateMembers.AiCore.ScriptAnimationUntil, Private)!.SetValue(npc.Brain, world.Tick + remaining);
        Assert.True((bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.ScriptAction, Private)!.Invoke(npc.Brain, [])!);
        Assert.True(npc.Brain.Devices.MoveFree);
        Assert.Equal(row.GetProperty("controlMessages").GetInt32(), npc.Brain.Devices.BuildFrame().Records.Count);
        Assert.DoesNotContain(npc.Brain.Devices.BuildFrame().Records, r => r.Type == ControlType.Move);
    }

    [Fact]
    public void MeleeRatingMeasuresTheCentersOfTheWorldBounds()
    {
        using var fixture = GoldenDocument("AiMeleeSequence.json"); var contract = fixture.RootElement.GetProperty("centers");
        foreach (var row in Fixture.Rows(contract, "rows"))
        {
            var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
            var npc = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("npc", ("CLASSNAME", "Character"),
                ("ORIGIN", "0,0,80"), ("PHYS_NOGRAVITY", "1"), ("PHYS_WIDTH", "13"), ("PHYS_HEIGHT", "28")))]);
            var enemy = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("enemy", ("CLASSNAME", "Character"),
                ("ORIGIN", "60.9,0,80"), ("PHYS_NOGRAVITY", "1"), ("PHYS_WIDTH", "13"),
                ("PHYS_HEIGHT", row.GetProperty("targetHeight").GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture))))]);
            var item = Assert.IsAssignableFrom<RpgWeapon>(new RpgFactory(TemplateLibrary.FromNodes([
                TestWorld.Node("weapon", ("RPGCLASS", "melee"), ("AI_TYPE", "MELEE_SWORD"), ("ITEMTYPE", "5"))])).Create("weapon"));
            npc.Rpg.Inventories[0].Give(item); npc.Rpg.Inventories[0].Select(item.ItemType, npc.Rpg); npc.Rpg.Inventories[0].Switch();
            npc.Ai.Evaluate("AI_SKILL", "0"); npc.Rpg.Attribute("wait").Current = 0; npc.Brain.RefreshWeapons();
            Assert.Equal(row.GetProperty("targetHeight").GetSingle() - contract.GetProperty("ownHeight").GetSingle(),
                world.Physics.Bounds(enemy.Index).Center.Z - world.Physics.Bounds(npc.Index).Center.Z);
            var draws = new Queue<JsonElement>(Fixture.RowsOrEmpty(row, "draws"));
            world.DiagnosticRandomFraction = (_, rule, _) =>
            { Assert.Equal("AiWeapon.Rating.1", rule); return draws.Dequeue()[1].GetInt32() * (double)(float)(1d / 32767); };
            Assert.Equal(row.GetProperty("rating").GetInt32(), npc.Brain.Weapon!.Rating(enemy));
            Assert.Empty(draws);
        }
    }

    [Fact]
    public void MeleeAnalysisPreservesItsLazyAttackQueryAndUsesThreatInsteadOfBlockPose()
    {
        using var fixture = GoldenDocument("AiMeleeSequence.json");
        foreach (var row in Fixture.Rows(fixture.RootElement.GetProperty("analysis"), "rows"))
        {
            var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
            var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 48, 1);
            var motion = enemy.Motion; motion.Look.Z = row.GetProperty("heading").GetSingle();
            typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(enemy, motion);
            if (row.GetProperty("blocking").GetBoolean()) { enemy.Core.Flags |= CharacterFlags.Blocking; }
            var entry = npc.Brain.Knowledge.Entry(enemy); entry.Set((AiFact)row.GetProperty("checkedBefore").GetInt32(), false);
            entry.Set(AiFact.Detected, true);
            typeof(AiCore).GetMethod(PrivateMembers.AiCore.AnalyzeSituation, Private)!.Invoke(npc.Brain, [enemy]);
            Assert.Equal(row.GetProperty("checkedAfter").GetInt32(), (int)entry.Checked);
            Assert.Equal(row.GetProperty("movement").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.SituationMovement, Private)!.GetValue(npc.Brain)!);
            Assert.Equal(row.GetProperty("facing").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.SituationFacing, Private)!.GetValue(npc.Brain)!);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PatrolKeepsThePathLookWhileCatchingUp(bool moveBusy)
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var row = fixture.RootElement.GetProperty("patrolCatchUp").GetProperty("rows")[1];
        Assert.Equal(113, row.GetProperty("tick").GetInt32()); Assert.Single(Fixture.Rows(row, "look"));
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        world.Create(TestWorld.Node("path", ("CLASSNAME", "engine_path"), ("TARGETNAME", "PATH"), ("ORIGIN", "100,100,80")));
        npc.Brain.SetBehaviour(AiBehaviourKind.Patrol, "PATH");
        typeof(AiCore).GetProperty(nameof(AiCore.Lod))!.SetValue(npc.Brain, 3);
        typeof(AiCore).GetField(PrivateMembers.AiCore.Catching, Private)!.SetValue(npc.Brain, true);
        typeof(AiCore).GetField(PrivateMembers.AiCore.CatchPoint, Private)!.SetValue(npc.Brain, new Vector3(100, 100, 80));
        var motion = npc.Motion; motion.Look = Vector3.Zero; typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(npc, motion);
        if (moveBusy) { npc.Brain.Devices.Move(Vector3.Zero); }
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.Patrol, Private)!.Invoke(npc.Brain, [false]);
        if (!moveBusy) { Assert.Equal(new Vector3(100, 100, 80), npc.Brain.Goal); }
        Assert.True(fixture.RootElement.GetProperty("patrolCatchDispatch").GetProperty("catching").GetBoolean());
        Assert.True((bool)typeof(AiCore).GetField(PrivateMembers.AiCore.Catching, Private)!.GetValue(npc.Brain)!);
        Assert.False(npc.Brain.Devices.MoveFree);
        Assert.Equal(0, npc.Brain.Devices.Yaw);
    }

    [Fact]
    public void CatchingThePatrolPathKeepsTheExistingRequestState()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var row = fixture.RootElement.GetProperty("patrolCatchUp").GetProperty("rows")[3];
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        world.Create(TestWorld.Node("path", ("CLASSNAME", "engine_path"), ("TARGETNAME", "PATH"), ("ORIGIN", "0,0,80")));
        npc.Brain.SetBehaviour(AiBehaviourKind.Patrol, "PATH");
        typeof(AiCore).GetProperty(nameof(AiCore.Lod))!.SetValue(npc.Brain, 3);
        typeof(AiCore).GetProperty(nameof(AiCore.PathState))!.SetValue(npc.Brain, 3);
        typeof(AiCore).GetField(PrivateMembers.AiCore.Catching, Private)!.SetValue(npc.Brain, true);
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.Patrol, Private)!.Invoke(npc.Brain, [false]);
        Assert.Equal(row.GetProperty("pathState").GetInt32(), npc.Brain.PathState);
        Assert.False((bool)typeof(AiCore).GetField(PrivateMembers.AiCore.Catching, Private)!.GetValue(npc.Brain)!);
    }

    [Fact]
    public void FreeCombatPointSnapsItsStartBeforeTheNavigationStraightTest()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var row = fixture.RootElement.GetProperty("freePointSnappedStart");
        var world = PhysicsTests.RoomOf(TestBsp.NavigableLevel(1000, 300,
            NavigationBuilder.Grid(c => c.Z < 10 ? (byte)0 : (byte)1, 1, new(-256, -256, 0))), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0);
        world.Physics.Arrange(npc.Index, Matrix4x4.CreateTranslation(0, 0, row.GetProperty("position")[2].GetSingle()), default);
        world.DiagnosticRandomFraction = (_, _, _) => 0;
        var point = row.GetProperty("point"); var expected = new Vector3(point[0].GetSingle(), point[1].GetSingle(), point[2].GetSingle());
        Assert.False(world.Navigation!.Queries.Straight(world.WorldMatrix(npc.Index).Translation, expected,
            Reclave.Engine.Server.Navigation.NavBody.Standard, out _));
        var actual = (Vector3)typeof(AiCore).GetMethod(PrivateMembers.AiCore.FreeCombatPoint, Private)!.Invoke(npc.Brain,
            [0d, row.GetProperty("radius").GetSingle(), .0625d, (double?).0625d])!;
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ADeadCharacterDoesNotRunAiEvenWhenNativeCoreStorageRemainsActive()
    {
        using var fixture = GoldenDocument("AiWraithIdleSequence.json"); var row = fixture.RootElement.GetProperty("deadCore");
        Assert.True(row.GetProperty("validStorage").GetBoolean()); Assert.False(row.GetProperty("validAlive").GetBoolean());
        Assert.Equal(0, row.GetProperty("actions").GetInt32());
        Assert.Equal(row.GetProperty("before").GetRawText(), row.GetProperty("after").GetRawText());
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 100, 1);
        npc.Ai.Evaluate("AI_TYPE", "Wraith"); npc.Brain.SetBehaviour(AiBehaviourKind.Wraith); npc.Brain.Wake();
        npc.Brain.Knowledge.Entry(enemy).Set(AiFact.Detected, true); npc.Brain.Devices.Move(Vector3.UnitX);
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, row.GetProperty("before").GetProperty("aiTick").GetInt32());
        npc.Die(-1, DamageType.None); world.Simulate(); world.Simulate();
        Assert.True(npc.IsDead); Assert.False(AiWorld.Valid(npc)); Assert.Equal(0, npc.Brain.Activation);
        Assert.Empty(npc.Brain.Knowledge.Entries);
        Assert.Equal(row.GetProperty("before").GetProperty("aiTick").GetInt32(), npc.Brain.Tick);
        var frame = npc.Brain.Devices.BuildFrame();
        Assert.Equal(ControlType.Buttons, Assert.Single(frame.Records).Type); Assert.Equal(0u, frame.Records[0].UInt32(0));
    }

    [Fact]
    public void AttackDetectionUsesTheWeaponClassIndependentlyOfItsViewModelFlag()
    {
        using var fixture = GoldenDocument("AiPerceptionSequence.json"); var contract = fixture.RootElement.GetProperty("attackClass");
        foreach (var row in Fixture.Rows(contract, "rows"))
        {
            var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
            var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", contract.GetProperty("distance").GetInt32(), 1);
            var melee = row.GetProperty("melee").GetBoolean();
            var item = Assert.IsAssignableFrom<RpgWeapon>(new RpgFactory(TemplateLibrary.FromNodes([
                TestWorld.Node("weapon", ("RPGCLASS", melee ? "melee" : "bow"), ("AI_TYPE", melee ? "MELEE_SWORD" : "RANGED_BOW"), ("ITEMTYPE", "5"),
                    ("FLAGS", row.GetProperty("noViewModel").GetBoolean() ? "2" : "0"))])).Create("weapon"));
            enemy.Rpg.Inventories[0].Give(item); enemy.Rpg.Inventories[0].Select(5, enemy.Rpg); enemy.Rpg.Inventories[0].Switch();
            enemy.Rpg.Attribute("wait").Current = contract.GetProperty("wait").GetInt32();
            var motion = enemy.Motion; motion.Look.Z = contract.GetProperty("heading").GetSingle();
            typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(enemy, motion);
            npc.Brain.Knowledge.Entry(enemy).Set(AiFact.Detected | AiFact.Los, true);
            Assert.Equal(row.GetProperty("result").GetBoolean(), npc.Brain.Knowledge.Attacking(enemy));
        }
    }

    [Fact]
    public void BattleVoiceRequiresADistantVisiblePursuitTarget()
    {
        using var fixture = GoldenDocument("AiVoiceSequence.json");
        foreach (var row in Fixture.Rows(fixture.RootElement.GetProperty("battle"), "rows"))
        {
            var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
            var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", row.GetProperty("distance").GetInt32(), 1);
            typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, 20);
            typeof(AiCore).GetProperty(nameof(AiCore.Maneuver))!.SetValue(npc.Brain, (AiManeuver)row.GetProperty("maneuver").GetInt32());
            typeof(AiCore).GetField(PrivateMembers.AiCore.SituationFacing, Private)!.SetValue(npc.Brain, 1);
            npc.Brain.Knowledge.Entry(enemy).Set(AiFact.Los, row.GetProperty("los").GetBoolean());
            typeof(AiCore).GetMethod(PrivateMembers.AiCore.BattleVoice, Private)!.Invoke(npc.Brain, [enemy]);
            var sounds = row.GetProperty("sounds");
            Assert.Equal(sounds.GetArrayLength() == 0 ? (int?)null : sounds[0].GetInt32(), npc.Brain.Devices.Sound);
        }
    }

    [Fact]
    public void CloseMeleeEngageDoesNotPlayThePursuitVoice()
    {
        var (world, _, npc, enemy) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
        world.Send(enemy.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        npc.Brain.Knowledge.Entry(enemy).Set((AiFact)255, true); npc.Brain.RefreshWeapons();
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, 20);
        typeof(AiCore).GetField(PrivateMembers.AiCore.SituationFacing, Private)!.SetValue(npc.Brain, 1);
        world.DiagnosticRandomFraction = (_, _, _) => 0;
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.Engage, Private)!.Invoke(npc.Brain, [enemy, false]);
        Assert.Null(npc.Brain.Devices.Sound);
    }

    [Fact]
    public void InRangeRangedEngageDoesNotPlayThePursuitVoice()
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 400, 1);
        var bow = Assert.IsAssignableFrom<RpgWeapon>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("bow", ("RPGCLASS", "bow"), ("AI_TYPE", "RANGED_BOW"), ("ITEMTYPE", "5"), ("FLAGS", "0"))])).Create("bow"));
        npc.Rpg.Inventories[0].Give(bow); npc.Rpg.Inventories[0].Select(bow.ItemType, npc.Rpg); npc.Rpg.Inventories[0].Switch();
        Assert.Same(bow, npc.Rpg.Inventories[0].Equipped);
        npc.Brain.RefreshWeapons(); npc.Brain.SetPersonality(AiPersonalityKind.Passive);
        npc.Brain.Knowledge.Entry(enemy).Set(AiFact.Los, true);
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, 20);
        Assert.True(npc.Brain.Weapon!.InRange(enemy));
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.Engage, Private)!.Invoke(npc.Brain, [enemy, false]);
        Assert.Null(npc.Brain.Devices.Sound);
    }

    [Fact]
    public void EvadeRequiresTheStrictMeleeGateBeforeChoosingAnAwayPoint()
    {
        using var fixture = GoldenDocument("AiEvadeSequence.json"); var row = fixture.RootElement.GetProperty("strictGate");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 150, 1);
        foreach (var character in new[] { npc, enemy })
        {
            character.Core.Physics = character.Core.Physics with { Primitive = PrimitiveType.Box, SizeX = 4, SizeY = 4, SizeZ = 4 };
            world.Physics.Arrange(character.Index, world.WorldMatrix(character.Index), default);
        }
        var sword = Assert.IsType<RpgMelee>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("sword", ("RPGCLASS", "melee"), ("AI_TYPE", "MELEE_SWORD"), ("ITEMTYPE", "5"))])).Create("sword"));
        enemy.Rpg.Inventories[0].Give(sword); enemy.Rpg.Inventories[0].Select(5, enemy.Rpg); enemy.Rpg.Inventories[0].Switch();
        enemy.Rpg.Attribute("wait").Current = 0;
        var motion = enemy.Motion; motion.Look.Z = .5f; typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(enemy, motion);
        var entry = npc.Brain.Knowledge.Entry(enemy); entry.Set((AiFact)ushort.MaxValue, false); entry.Set(AiFact.Detected | AiFact.SpotsUs | AiFact.Attacking, true);
        Assert.False((bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.AnyMeleeThreat, Private)!.Invoke(npc.Brain, [])!);
        Assert.True((bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.Threat, Private)!.Invoke(npc.Brain, [enemy, 1])!);
        var draws = new List<string>(); world.DiagnosticRandomFraction = (_, rule, _) => { draws.Add(rule); return 0; };
        Assert.Equal(row.GetProperty("result").GetBoolean(), (bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.Evade, Private)!.Invoke(npc.Brain, [enemy, false, null])!);
        Assert.False(npc.Brain.Devices.MoveFree);
        Assert.Equal("100AB593", row.GetProperty("randomSites")[1][0].GetString());
        Assert.Equal("AiCore.Evade.2", draws[0]);
    }

    [Fact]
    public void BattleIntensityUsesOnlyAlreadyKnownEnemies()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var rows = fixture.RootElement.GetProperty("battleIntensity").GetProperty("rows");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 40, 1);
        world.Simulate(); npc.Brain.Knowledge.Clear(); enemy.Brain.Knowledge.Clear(); npc.State.PlayerNumber = 0;
        Assert.Contains(enemy, AiWorld.Of(world).Characters);
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.UpdateIntensity, Private)!.Invoke(npc.Brain, []);
        Assert.Empty(npc.Brain.Knowledge.Entries); Assert.Empty(enemy.Brain.Knowledge.Entries);
        foreach (var row in Fixture.NonEmpty(rows, "battleIntensity.rows"))
        {
            var entry = npc.Brain.Knowledge.Entry(enemy); entry.Set((AiFact)ushort.MaxValue, false);
            entry.Set((AiFact)row.GetProperty("flags").GetInt32(), true);
            typeof(AiCore).GetMethod(PrivateMembers.AiCore.UpdateIntensity, Private)!.Invoke(npc.Brain, []);
            Assert.Equal(row.GetProperty("result").GetInt32() * 255, npc.State.BattleIntensity);
        }
    }

    [Fact]
    public void FreeCombatPointUsesNavigationWithoutASecondBodySweep()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var row = fixture.RootElement.GetProperty("freePointNavigation");
        var world = PhysicsTests.RoomOf(TestBsp.NavigableLevel(25, 300,
            NavigationBuilder.Grid(c => c.Z < 10 ? (byte)0 : (byte)1, 1, new(-256, -256, 0))), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); world.DiagnosticRandomFraction = (_, _, _) => 0;
        world.Physics.Arrange(npc.Index, Matrix4x4.CreateTranslation(0, 0, row.GetProperty("position")[2].GetSingle()), default);
        npc.Core.Physics = npc.Core.Physics with { Primitive = PrimitiveType.Box, SizeX = 8, SizeY = 8, SizeZ = 8, Intersection = CollisionFlags.World };
        var point = row.GetProperty("point"); var expected = new Vector3(point[0].GetSingle(), point[1].GetSingle(), point[2].GetSingle());
        var from = world.WorldMatrix(npc.Index); from.Translation += Vector3.UnitZ;
        var to = from; to.Translation = expected + Vector3.UnitZ;
        var collision = CollisionInfo.Create();
        Assert.True(world.Physics.IntersectState(-1, npc.Core.Physics, from, to, npc.Index, ref collision));
        var actual = (Vector3)typeof(AiCore).GetMethod(PrivateMembers.AiCore.FreeCombatPoint, Private)!.Invoke(npc.Brain,
            [0d, row.GetProperty("radius").GetSingle(), .0625d, (double?).0625d])!;
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void RangedRetreatWithoutNavigationDoesNotFallBackToFreeSpaceEvade()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var row = fixture.RootElement.GetProperty("retreatWithoutNavigation");
        var (world, _, npc, enemy) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
        Assert.Null(world.Navigation); world.Send(enemy.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        npc.Brain.Knowledge.Entry(enemy).Set((AiFact)255, true);
        var result = (bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.RetreatFromMelee, Private)!.Invoke(npc.Brain, [enemy])!;
        Assert.Equal(row.GetProperty("result").GetBoolean(), result);
        Assert.Equal(row.GetProperty("moveFree").GetBoolean(), npc.Brain.Devices.MoveFree);
    }

    [Fact]
    public void BypassChoosesTheSideBeforeItsAngularOffset()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var row = fixture.RootElement.GetProperty("bypassDirection");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        typeof(AiCore).GetProperty(nameof(AiCore.Goal))!.SetValue(npc.Brain, new Vector3(100, 0, 80));
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, 1);
        var draws = new Queue<JsonElement>(Fixture.Rows(row, "draws"));
        world.DiagnosticRandomFraction = (_, rule, _) =>
        {
            if (rule == "AiCore.FreeCombatPoint.1") { return 0; }
            var draw = draws.Dequeue(); Assert.Equal(draw.GetProperty("site").GetString() == "100AA405" ? "AiCore.Bypass.2" : "AiCore.Bypass.1", rule);
            return draw.GetProperty("raw").GetInt32() * (double)(float)(1d / 32767);
        };
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.Bypass, Private)!.Invoke(npc.Brain, [8f]);
        var point = (Vector3)typeof(AiCore).GetField(PrivateMembers.AiCore.SideStep, Private)!.GetValue(npc.Brain)!;
        Assert.InRange(Math.Abs(AiPerception.Angle(new(0, 0, 80), point, 0, false) - row.GetProperty("heading").GetDouble()), 0, 1e-5);
        Assert.Empty(draws);
    }

    [Fact]
    public void FlankFallbackRunsTheChargesOwnAttackDecision()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var row = fixture.RootElement.GetProperty("flankChargeFallback");
        var world = PhysicsTests.RoomOf(TestBsp.NavigableLevel(1000, 300,
            NavigationBuilder.Grid(_ => (byte)0, 4, new(-256, -256, 0))), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 80, 1);
        var item = Assert.IsType<RpgMelee>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("sword", ("RPGCLASS", "melee"), ("AI_TYPE", "MELEE_SWORD"), ("ITEMTYPE", "5"))])).Create("sword"));
        var inventory = npc.Rpg.Inventories[0]; inventory.Give(item); inventory.Select(5, npc.Rpg); inventory.Switch(); npc.Brain.RefreshWeapons();
        var range = Assert.IsType<AiWeapon>(npc.Brain.Weapon).Range(enemy);
        world.Physics.Arrange(enemy.Index, Matrix4x4.CreateTranslation((range.Minimum + range.Maximum) * .5f, 0, 80), default);
        npc.Rpg.Attribute("wait").Current = 0;
        npc.Ai.Evaluate("AI_SKILL", "0"); var ratings = 0;
        world.DiagnosticRandomFraction = (_, rule, _) => { if (rule == "AiWeapon.Rating.1") { ratings++; } return 1; };
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.ExecuteManeuver, Private)!.Invoke(npc.Brain, [enemy, AiManeuver.Flank, true]);
        Assert.Equal(row.GetProperty("calls").GetArrayLength(), ratings);
    }

    [Fact]
    public void DodgeFlankPhasePerformsTheFlanksAttackDecision()
    {
        using var fixture = GoldenDocument("AiDodgeSequence.json"); var row = fixture.RootElement.GetProperty("flankDispatch");
        var (world, _, npc, enemy) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
        world.Send(enemy.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        world.Physics.Arrange(enemy.Index, Matrix4x4.CreateTranslation(20, 0, 1), default);
        npc.Ai.Evaluate("AI_SKILL", "100"); npc.Brain.RefreshWeapons(); world.DiagnosticRandomFraction = (_, _, _) => 0;
        typeof(AiCore).GetField(PrivateMembers.AiCore.ChargePhase, Private)!.SetValue(npc.Brain, row.GetProperty("phase").GetInt32());
        typeof(AiCore).GetField(PrivateMembers.AiCore.ChargeTimer, Private)!.SetValue(npc.Brain, row.GetProperty("timerBefore").GetInt32());
        typeof(AiCore).GetField(PrivateMembers.AiCore.ChargeGoal, Private)!.SetValue(npc.Brain, new Vector3(100, 0, 1));
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, 1);
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.ExecuteManeuver, Private)!.Invoke(npc.Brain, [enemy, AiManeuver.Dodge, true]);
        var buttons = (ControlButtons)Assert.Single(npc.Brain.Devices.BuildFrame().Records, r => r.Type == ControlType.Buttons).UInt32(0);
        Assert.True(buttons.HasFlag(ControlButtons.Attack));
        Assert.Equal(row.GetProperty("timerAfter").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.ChargeTimer, Private)!.GetValue(npc.Brain)!);
    }

    [Fact]
    public void ScriptReleaseKeepsTheAcceptedLookBeforeBodyQuantization()
    {
        using var fixture = GoldenDocument("AiScriptRelease.json"); var row = fixture.RootElement.GetProperty("absoluteHeading");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        var motion = npc.Motion; motion.Look = new(0, 0, row.GetProperty("bodyBefore").GetSingle());
        typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(npc, motion);
        npc.Brain.Devices.Look(0, row.GetProperty("yawDelta").GetSingle());
        motion.Look.Z = row.GetProperty("bodyAfter").GetSingle();
        typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(npc, motion);
        npc.Brain.ClearScript();
        Assert.Equal(row.GetProperty("heading").GetSingle(), (float)typeof(AiCore).GetField(PrivateMembers.AiCore.Heading, Private)!.GetValue(npc.Brain)!);
    }

    [Fact]
    public void WraithIdleRadiusRoundsTheVariationBeforeAddingTheBaseDistance()
    {
        using var fixture = GoldenDocument("AiWraithIdleSequence.json"); var row = fixture.RootElement.GetProperty("idleRadius");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        npc.Ai.Evaluate("AI_TYPE", "Wraith"); npc.State.SpeedForward = row.GetProperty("speed").GetSingle();
        npc.Brain.SetBehaviour(AiBehaviourKind.Wraith);
        var raw = row.GetProperty("draws")[0][1].GetInt32();
        world.DiagnosticRandomFraction = (_, rule, _) => rule == "AiCore.WraithIdle.1" ? raw * (double)(float)(1d / 32767) : 0;
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.WraithIdle, Private)!.Invoke(npc.Brain, []);
        Assert.Equal(row.GetProperty("radius").GetSingle(), npc.Brain.Goal.X);
    }

    [Fact]
    public void ChangingTheRootBehaviourDoesNotStopTheExternalPathObject()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var expected = fixture.RootElement.GetProperty("rootChangePath").GetProperty("rows")[0].GetProperty("messages");
        PathKey[][][] paths = [[[new(0, new(0, 0, 80), Quaternion.Identity), new(20, new(20, 0, 80), Quaternion.Identity)]]];
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(paths), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        var path = world.Create(TestWorld.Node("path", ("CLASSNAME", "engine_path"), ("TARGETNAME", "PATH"), ("RESOURCEDATA", "0")));
        npc.Brain.SetBehaviour(AiBehaviourKind.Patrol, "PATH");
        var messages = 0; world.DiagnosticMessage = (target, message) => { if (target == path && message.Code == ObjectMessages.Impulse) { messages++; } };
        npc.Brain.SetBehaviour(AiBehaviourKind.Survive);
        Assert.Equal(expected.GetArrayLength(), messages);
    }

    [Fact]
    public void FlankUsesTheSameSideAcrossWholeHeadingTurns()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json");
        foreach (var row in Fixture.Rows(fixture.RootElement.GetProperty("flankDirection"), "rows"))
        {
            var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
            var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 0, 1);
            world.Physics.Arrange(npc.Index, Matrix4x4.CreateTranslation(0, -40, 80), default);
            var motion = enemy.Motion; motion.Look = new(0, 0, row.GetProperty("bodyHeading").GetSingle());
            typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(enemy, motion);
            typeof(AiCore).GetMethod(PrivateMembers.AiCore.Flank, Private)!.Invoke(npc.Brain, [enemy, false]);
            var goal = (Vector3)typeof(AiCore).GetField(PrivateMembers.AiCore.ChargeGoal, Private)!.GetValue(npc.Brain)!;
            Assert.InRange(Math.Abs(AiPerception.Angle(new(0, -40, 80), goal, 0) - row.GetProperty("heading").GetDouble()), 0, 1e-5);
        }
    }

    [Fact]
    public void ForcedTargetRetainsR15PriorityWithoutASpottedFact()
    {
        using var fixture = GoldenDocument("AiTargetSequence.json");
        foreach (var row in Fixture.Rows(fixture.RootElement.GetProperty("forcedPerception"), "rows"))
        {
            var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
            var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "TARGET", 200, 1);
            npc.Brain.SetBehaviour(AiBehaviourKind.Engage, "TARGET");
            var entry = npc.Brain.Knowledge.Entry(enemy); entry.Set((AiFact)ushort.MaxValue, false);
            entry.Set(AiFact.Spotted, row.GetProperty("spotted").GetBoolean());
            var selected = typeof(AiCore).GetMethod(PrivateMembers.AiCore.CombatTarget, Private)!.Invoke(npc.Brain, []);
            Assert.Equal(row.GetProperty("spotted").GetBoolean(), row.GetProperty("result").GetBoolean());
            Assert.Equal(enemy, selected);
            Assert.Equal(world.Reference(enemy.Index), npc.Brain.Target);
        }
    }

    [Fact]
    public void FlankKeepsItsPreviousGoalWhenTheNewPointIsBlocked()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var row = fixture.RootElement.GetProperty("flankKeepsGoal");
        var world = PhysicsTests.RoomOf(TestBsp.NavigableLevel(1000, 300,
            NavigationBuilder.Grid(_ => (byte)0, 4, new(-256, -256, 0))), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 64, 1);
        var point = row.GetProperty("goal"); var goal = new Vector3(point[0].GetSingle(), point[1].GetSingle(), point[2].GetSingle());
        typeof(AiCore).GetField(PrivateMembers.AiCore.ChargeGoal, Private)!.SetValue(npc.Brain, goal);
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, 1);
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.Flank, Private)!.Invoke(npc.Brain, [enemy, false]);
        Assert.Equal(goal, (Vector3)typeof(AiCore).GetField(PrivateMembers.AiCore.ChargeGoal, Private)!.GetValue(npc.Brain)!);
    }

    [Fact]
    public void PatrolLooksAlongThePublishedPathMatrix()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var row = fixture.RootElement.GetProperty("patrolPublishedLook");
        PathKey[][][] paths = [[[new(0, new(0, 0, 1), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, .4f)),
            new(20, new(20, 0, 1), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, .8f))]]];
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(paths), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        var path = Assert.IsType<EnginePathObject>(world[world.Create(TestWorld.Node("path",
            ("CLASSNAME", "engine_path"), ("TARGETNAME", "PATH"), ("RESOURCEDATA", "0"), ("ORIGIN", "0,0,1")))]);
        Assert.NotEqual(path.CurrentMatrix.M12, world.WorldMatrix(path.Index).M12);
        var motion = npc.Motion; motion.Look = Vector3.Zero;
        typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(npc, motion);
        npc.Brain.SetBehaviour(AiBehaviourKind.Patrol, "PATH");
        typeof(AiCore).GetProperty(nameof(AiCore.Lod))!.SetValue(npc.Brain, 3);
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.Patrol, Private)!.Invoke(npc.Brain, [false]);
        var direction = row.GetProperty("point")[0].GetSingle() - row.GetProperty("position")[0].GetSingle();
        Assert.Equal(1, direction); Assert.Equal(0, npc.Brain.Devices.Yaw);
    }

    [Fact]
    public void EvadeRoundsTheWorldPointBeforeChoosingItsHeading()
    {
        using var fixture = GoldenDocument("AiEvadeSequence.json"); var row = fixture.RootElement.GetProperty("quantizedHeading");
        var (world, _, npc, enemy) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
        static Vector3 Point(JsonElement value) => new(value[0].GetSingle(), value[1].GetSingle(), value[2].GetSingle());
        world.Physics.Arrange(npc.Index, Matrix4x4.CreateTranslation(Point(row.GetProperty("origin"))), default);
        world.Physics.Arrange(enemy.Index, Matrix4x4.CreateTranslation(Point(row.GetProperty("enemy"))), default);
        world.Send(enemy.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        var motion = npc.Motion; motion.Look = new(0, 0, row.GetProperty("bodyHeading").GetSingle());
        typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(npc, motion);
        npc.State.SpeedForward = 8; npc.Ai.Evaluate("AI_MAXSPEED", "7"); npc.Ai.Evaluate("AI_EVADESPEED", "5");
        npc.Brain.Knowledge.Entry(enemy).Set((AiFact)255, true);
        var look = row.GetProperty("look"); npc.Brain.Devices.Look(look[1].GetSingle(), look[2].GetSingle());
        Assert.True((bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.Evade, Private)!.Invoke(npc.Brain, [enemy, false, null])!);
        var move = (Vector3)typeof(AiDevices).GetField(PrivateMembers.AiDevices.Move, Private)!.GetValue(npc.Brain.Devices)!;
        Assert.InRange(Math.Abs(move.Y / Math.Abs(move.X) - row.GetProperty("ratio").GetDouble()), 0, 1e-7);
    }

    [Fact]
    public void ChangingBehaviourKeepsTheCurrentNoiseInvestigation()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var row = fixture.RootElement.GetProperty("noiseAcrossBehaviour").GetProperty("after");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseTurning, Private)!.SetValue(npc.Brain, true);
        typeof(AiCore).GetField(PrivateMembers.AiCore.Investigating, Private)!.SetValue(npc.Brain, true);
        typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseField, Private)!.SetValue(npc.Brain, new Vector3(17, 31, 52));
        typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseUntil, Private)!.SetValue(npc.Brain, 19);
        npc.Brain.SetBehaviour(AiBehaviourKind.Survive);
        Assert.Equal(row.GetProperty("turning").GetBoolean(), (bool)typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseTurning, Private)!.GetValue(npc.Brain)!);
        Assert.Equal(row.GetProperty("investigating").GetBoolean(), (bool)typeof(AiCore).GetField(PrivateMembers.AiCore.Investigating, Private)!.GetValue(npc.Brain)!);
        Assert.Equal(new Vector3(17, 31, 52), (Vector3)typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseField, Private)!.GetValue(npc.Brain)!);
        Assert.Equal(row.GetProperty("timer").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseUntil, Private)!.GetValue(npc.Brain)!);
    }

    [Fact]
    public void GlobalMeleeScanDoesNotDiscoverCharactersOutsideItsKnowledge()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var row = fixture.RootElement.GetProperty("meleeScan").GetProperty("rows")[0];
        var (world, _, npc, enemy) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
        world.Send(enemy.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        var sword = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("sword", ("RPGCLASS", "melee"), ("AI_TYPE", "MELEE_SWORD"), ("ITEMTYPE", "5"))])).Create("sword");
        enemy.Rpg.Inventories[0].Give(Assert.IsType<RpgMelee>(sword)); enemy.Rpg.Inventories[0].Select(5, enemy.Rpg); enemy.Rpg.Inventories[0].Switch();
        world.Simulate(); npc.Brain.Knowledge.Clear();
        Assert.Contains(enemy, AiWorld.Of(world).Characters);
        Assert.Equal(row.GetProperty("known").GetInt32(), npc.Brain.Knowledge.Entries.Count);
        Assert.Equal(row.GetProperty("result").GetBoolean(), (bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.AnyMeleeThreat, Private)!.Invoke(npc.Brain, [])!);
        Assert.Empty(npc.Brain.Knowledge.Entries);
    }

    [Fact]
    public void BusyScriptAnimationDoesNotOccupyTheLookDevice()
    {
        using var fixture = GoldenDocument("AiScriptActivation.json"); var row = fixture.RootElement.GetProperty("busyAnimationFrame");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.PauseScript, Private)!.Invoke(npc.Brain, []);
        typeof(AiCore).GetField(PrivateMembers.AiCore.ScriptAnimation, Private)!.SetValue(npc.Brain, 99);
        typeof(AiCore).GetField(PrivateMembers.AiCore.ScriptAnimationUntil, Private)!.SetValue(npc.Brain, world.Tick + 10);
        Assert.True((bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.ScriptAction, Private)!.Invoke(npc.Brain, [])!);
        Assert.DoesNotContain(npc.Brain.Devices.BuildFrame().Records, r => r.Type == ControlType.Look);
        var expected = Convert.FromBase64String(row.GetProperty("frame").GetString()!);
        Assert.Equal(expected[1], npc.Brain.Devices.BuildFrame().Bytes);
    }

    [Fact]
    public void WraithNavigationUsesItsConfiguredHalfWidthAndCrouchHeight()
    {
        using var fixture = GoldenDocument("AiWraithIdleSequence.json"); var row = fixture.RootElement.GetProperty("bodyQuery"); var call = row.GetProperty("calls")[0];
        var world = PhysicsTests.RoomOf(TestBsp.NavigableLevel(1000, 300,
            NavigationBuilder.Grid(c => c.Z is 0 or >= 4 ? (byte)0 : (byte)1, 4, new(-256, -256, 0))), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); npc.State.Width = call.GetProperty("width").GetByte(); npc.State.CrouchHeight = call.GetProperty("height").GetByte();
        var point = new Vector3(0, 0, 16);
        Assert.Equal(row.GetProperty("result").GetBoolean(), (bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.WraithPointFree, Private)!.Invoke(npc.Brain, [point])!);
    }

    [Fact]
    public void ChangingBehaviourKeepsThePersonalityAttackThresholds()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var row = fixture.RootElement.GetProperty("personalityAcrossBehaviour");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        var fields = new[] { "_meleeThreshold", "_shotThreshold", "_patience" };
        for (var i = 0; i < fields.Length; i++) { typeof(AiCore).GetField(fields[i], Private)!.SetValue(npc.Brain, row.GetProperty("before")[i].GetInt32()); }
        npc.Brain.SetBehaviour(AiBehaviourKind.Engage);
        for (var i = 0; i < fields.Length; i++) { Assert.Equal(row.GetProperty("after")[i].GetInt32(), (int)typeof(AiCore).GetField(fields[i], Private)!.GetValue(npc.Brain)!); }
    }

    [Fact]
    public void ForcedEngageDoesNotPollUnrelatedEnemyKnowledge()
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var target = Npc(world, "TARGET", 200, 1); var other = Npc(world, "OTHER", -200, 1);
        npc.Brain.Knowledge.Entry(target).Set(AiFact.Spotted, true);
        npc.Brain.Knowledge.Entry(other); npc.Brain.SetBehaviour(AiBehaviourKind.Engage, "TARGET"); npc.Brain.Wake();
        Assert.True(npc.Brain.Refresh(false)); Assert.Equal((AiFact)0, npc.Brain.Knowledge.Entry(other).Checked);
    }

    [Fact]
    public void UnderAttackReadsOnlyConfirmedCachedAttacks()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json");
        foreach (var row in Fixture.Rows(fixture.RootElement.GetProperty("underAttack"), "rows"))
        {
            var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
            var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 200, 1);
            var entry = npc.Brain.Knowledge.Entry(enemy);
            entry.Set((AiFact)row.GetProperty("flags").GetInt32(), true);
            entry.Invalidate((AiFact)ushort.MaxValue); entry.Set((AiFact)row.GetProperty("checked").GetInt32(), (row.GetProperty("flags").GetInt32() & 16) != 0);
            var before = (entry.Flags, entry.Checked);
            typeof(AiCore).GetField(PrivateMembers.AiCore.Injured, Private)!.SetValue(npc.Brain, row.GetProperty("injured").GetBoolean());
            Assert.Equal(row.GetProperty("result").GetBoolean(), (bool)typeof(AiCore).GetProperty("UnderAttack", Private)!.GetValue(npc.Brain)!);
            Assert.Equal(before, (entry.Flags, entry.Checked));
        }
    }

    [Fact]
    public void ACompletedMeleePressDoesNotOccupyTheNextTicksItemDevice()
    {
        using var fixture = GoldenDocument("AiMeleeSequence.json"); var row = fixture.RootElement.GetProperty("weaponTick");
        var (_, _, npc, enemy) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
        npc.Brain.RefreshWeapons(); var weapon = Assert.IsType<AiWeapon>(npc.Brain.Weapon);
        npc.Brain.Devices.BeginTick(); Assert.True(weapon.Aim(enemy, true));
        npc.Rpg.Attribute("wait").Current = row.GetProperty("wait").GetInt32();
        npc.Brain.Devices.BeginTick(); weapon.Tick();
        Assert.Equal(row.GetProperty("itemFree").GetBoolean(), npc.Brain.Devices.ItemFree(0));
        Assert.Equal(row.GetProperty("counter").GetInt32(), weapon.AttackCounter);
    }

    [Fact]
    public void WraithVelocityDoesNotCreateAGroundMoveRecord()
    {
        using var fixture = GoldenDocument("AiWraithIdleSequence.json"); var row = fixture.RootElement.GetProperty("flightFrame");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        npc.Ai.Evaluate("AI_TYPE", "WRAITH");
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.WraithMoveTowards, Private)!.Invoke(npc.Brain, [new Vector3(200, 0, 80), 4f]);
        Assert.Equal(0, row.GetProperty("moveRecords").GetInt32());
        Assert.DoesNotContain(npc.Brain.Devices.BuildFrame().Records, r => r.Type == ControlType.Move);
    }

    [Fact]
    public void ReplacingAScriptAnimationWithAnEmptyNameClearsThePreviousPose()
    {
        using var fixture = GoldenDocument("AiScriptActivation.json"); var row = fixture.RootElement.GetProperty("animationReplacement");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        // Прежняя анимация импульса 5 — замещающая (флаг +8 = 0): 1009F0E0 останавливает её через
        // 10137BE0 с 0, полнотелая (FORCEANIM, Ark_Moor_D DoorBackholder) остаётся.
        typeof(AiCore).GetField(PrivateMembers.AiCore.ScriptAnimation, Private)!.SetValue(npc.Brain, row.GetProperty("before").GetInt32());
        npc.State.ReplacementAnimation = row.GetProperty("before").GetInt16();
        npc.Core.Anim2 = 7;
        var messages = 0; world.DiagnosticMessage = (_, m) => { if (m.Code == GameMessages.CharacterAnimation) { messages++; } };
        Assert.True(npc.Brain.Message(new ObjectMessage(GameMessages.AiImpulse, 5, Data: "")));
        Assert.Equal(row.GetProperty("after").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.ScriptAnimation, Private)!.GetValue(npc.Brain)!);
        Assert.Equal(row.GetProperty("directCalls")[0].GetInt32(), npc.State.ReplacementAnimation); Assert.Equal(7, npc.Core.Anim2); Assert.Equal(0, messages);
    }

    [Fact]
    public void ChargeUsesTheWeaponsMinimumWithoutTheTargetsWidth()
    {
        using var fixture = GoldenDocument("AiChargeSequence.json"); var row = fixture.RootElement.GetProperty("minimumWithoutTarget");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", row.GetProperty("distance").GetInt32(), 1);
        var item = Assert.IsAssignableFrom<RpgWeapon>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("sword", ("RPGCLASS", "melee"), ("AI_TYPE", "MELEE_SWORD"), ("ITEMTYPE", "0"))])).Create("sword"));
        npc.Rpg.GiveItem(item); npc.Rpg.Select(0, item.ItemType); npc.Rpg.Inventories[0].Switch(); npc.Brain.RefreshWeapons();
        npc.Rpg.Attribute("wait").Current = row.GetProperty("wait").GetInt32();
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.Charge, Private)!.Invoke(npc.Brain, [enemy, false]);
        var move = Assert.Single(npc.Brain.Devices.BuildFrame().Records, r => r.Type == ControlType.Move);
        Assert.Contains(Fixture.Rows(row, "calls"), c => c.GetProperty("kind").GetString() == "move");
        Assert.True(move.Int16(0) > 0);
    }

    [Fact]
    public void ScriptOnlyDoesNotPollGroundPerceptionAndKeepsTheNativeZeroLook()
    {
        using var fixture = GoldenDocument("AiCoreContracts.json"); var row = fixture.RootElement.GetProperty("scriptOnly");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 200, 1);
        npc.Brain.Knowledge.Entry(enemy); npc.Brain.Wake(); AiWorld.Of(world).ScriptOnly = true;
        Assert.True(npc.Brain.Refresh(false));
        Assert.Equal((AiFact)0, npc.Brain.Knowledge.Entry(enemy).Checked);
        var actual = npc.Brain.Devices.BuildFrame();
        Assert.Single(actual.Records, r => r.Type == ControlType.Look);
        Assert.Equal(row.GetProperty("frame")[1].GetInt32(), actual.Bytes);
    }

    [Fact]
    public void ManeuverReservationDoesNotPressTheSecondaryAttack()
    {
        using var fixture = GoldenDocument("AiSecondarySequence.json"); var row = fixture.RootElement.GetProperty("reservation");
        var (world, _, npc, enemy) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
        world.Send(enemy.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        world.Physics.Arrange(npc.Index, Matrix4x4.CreateTranslation(0, 0, 1), default);
        world.Physics.Arrange(enemy.Index, Matrix4x4.CreateTranslation(48, 0, 1), default);
        var shield = Assert.IsType<RpgShield>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("shield", ("RPGCLASS", "shield"), ("AI_TYPE", "SHIELD"), ("ITEMTYPE", "257"))])).Create("shield"));
        var inventory = npc.Rpg.Inventories[1]; inventory.Give(shield); inventory.Select(shield.ItemType, npc.Rpg); inventory.Switch();
        var entry = npc.Brain.Knowledge.Entry(enemy); entry.Set((AiFact)255, false); entry.Set(AiFact.Detected | AiFact.SpotsUs, true);
        npc.Brain.RefreshWeapons(); npc.Brain.Devices.BeginTick();
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, 1);
        typeof(AiCore).GetField(PrivateMembers.AiCore.ManeuverBlocking, Private)!.SetValue(npc.Brain, true);
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.Engage, Private)!.Invoke(npc.Brain, [enemy, false]);
        Assert.Equal(row.GetProperty("occupied").GetBoolean(), !npc.Brain.Devices.ItemFree(1));
        var buttons = (ControlButtons)Assert.Single(npc.Brain.Devices.BuildFrame().Records, r => r.Type == ControlType.Buttons).UInt32(0);
        Assert.Equal(row.GetProperty("action").GetInt32() != 0, buttons.HasFlag(ControlButtons.Attack2));
    }

    [Fact]
    public void DodgeChecksItsOwnAttackChanceBeforeTheWeapon()
    {
        using var fixture = GoldenDocument("AiDodgeSequence.json"); var row = fixture.RootElement.GetProperty("rows")[0];
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 200, 1);
        npc.Ai.Evaluate("AI_SKILL", row.GetProperty("skill").ToString());
        npc.Brain.Devices.Look(0, 0);
        var draws = new Queue<JsonElement>(Fixture.Rows(row, "draws"));
        world.DiagnosticRandomFraction = (_, rule, _) =>
        {
            var draw = draws.Dequeue(); Assert.Equal(draw.GetProperty("site").GetString() == "100A5FC0" ? "AiCore.Dodge.Attack" : "AiCore.Dodge.1", rule);
            return draw.GetProperty("raw").GetInt32() * (double)(float)(1d / 32767);
        };
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.ExecuteManeuver, Private)!.Invoke(npc.Brain, [enemy, AiManeuver.Dodge, true]);
        Assert.Empty(draws); Assert.Equal(row.GetProperty("remaining").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.ChargeTimer, Private)!.GetValue(npc.Brain)!);
    }

    [Fact]
    public void WraithFullRefreshDoesNotRunGroundDetection()
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 200, 1);
        npc.Ai.Evaluate("AI_TYPE", "WRAITH"); npc.Ai.Evaluate("AI_BEHAVIOUR", "Wraith"); npc.Ai.Evaluate("AI_AWARENESS", "0");
        npc.Brain.Spawn(); npc.Brain.Wake();
        var entry = npc.Brain.Knowledge.Entry(enemy); entry.Set(AiFact.Attacking, false);
        Assert.True(npc.Brain.Refresh(false));
        Assert.False(entry.Checked.HasFlag(AiFact.Detected)); Assert.True(entry.Checked.HasFlag(AiFact.Spotted));
    }

    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    [Fact]
    public void WraithSpottedUsesAttackingAfterAwarenessInsteadOfDetected()
    {
        using var fixture = GoldenDocument("AiWraithSpottedSequence.json");
        foreach (var row in Fixture.Rows(fixture.RootElement, "rows"))
        {
            var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
            var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 300, 1);
            npc.Ai.Evaluate("AI_TYPE", "WRAITH"); npc.Ai.Evaluate("AI_AWARENESS", "0");
            var entry = npc.Brain.Knowledge.Entry(enemy); var flags = (AiFact)row.GetProperty("flags").GetInt32();
            entry.Set(AiFact.Detected, (flags & AiFact.Detected) != 0);
            if ((row.GetProperty("checked").GetInt32() & 16) != 0) { entry.Set(AiFact.Attacking, (flags & AiFact.Attacking) != 0); }
            Assert.Equal(row.GetProperty("result").GetBoolean(), npc.Brain.Knowledge.Spotted(enemy));
            Assert.Equal(row.GetProperty("afterFlags").GetInt32(), (int)entry.Flags);
            Assert.Equal(row.GetProperty("afterChecked").GetInt32(), (int)entry.Checked);
        }
    }

    [Fact]
    public void ChargeStartsItsRetreatTimerOnlyBelowTheNative48UnitBoundary()
    {
        using var fixture = GoldenDocument("AiChargeSequence.json");
        foreach (var row in Fixture.Rows(fixture.RootElement, "rows"))
        {
            var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
            var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 48, 1);
            world.Physics.Arrange(npc.Index, Matrix4x4.CreateTranslation(0, 0, 80), default);
            world.Physics.Arrange(enemy.Index, Matrix4x4.CreateTranslation(row.GetProperty("distance").GetSingle(), 0, 80), default);
            typeof(AiCore).GetField(PrivateMembers.AiCore.ChargeTimer, Private)!.SetValue(npc.Brain, -1);
            npc.Rpg.Attribute("wait").Current = row.GetProperty("wait").GetInt32();
            var draws = new Queue<JsonElement>(Fixture.RowsOrEmpty(row, "draws"));
            world.DiagnosticRandomFraction = (_, rule, _) =>
            { Assert.Equal("AiCore.Charge.1", rule); return draws.Dequeue().GetProperty("raw").GetInt32() * (double)(float)(1d / 32767); };
            typeof(AiCore).GetMethod(PrivateMembers.AiCore.Charge, Private)!.Invoke(npc.Brain, [enemy, true]);
            Assert.Empty(draws); Assert.Equal(row.GetProperty("phase").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.ChargePhase, Private)!.GetValue(npc.Brain)!);
            Assert.Equal(row.GetProperty("remaining").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.ChargeTimer, Private)!.GetValue(npc.Brain)!);
        }
    }

    [Fact]
    public void WraithIdleAlsoChoosesTheNativeFirstVoiceDelay()
    {
        using var fixture = GoldenDocument("AiWraithIdleSequence.json");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        npc.Ai.Evaluate("AI_TYPE", "WRAITH"); npc.Brain.SetBehaviour(AiBehaviourKind.Wraith);
        var draws = new Queue<JsonElement>(Fixture.Rows(fixture.RootElement, "draws"));
        world.DiagnosticRandomFraction = (_, rule, _) =>
        { var draw = draws.Dequeue(); Assert.Equal(draw.GetProperty("rule").GetString(), rule); return draw.GetProperty("raw").GetInt32() * (double)(float)(1d / 32767); };
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.WraithIdle, Private)!.Invoke(npc.Brain, []);
        Assert.Empty(draws); Assert.Null(npc.Brain.Devices.Sound);
    }

    [Fact]
    public void DamageEvaluatesNoiseAndDetectionBeforeSettingItsFacts()
    {
        using var fixture = GoldenDocument("AiDamageSequence.json");
        foreach (var row in Fixture.Rows(fixture.RootElement, "rows"))
        {
            var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
            var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 48, 1);
            npc.Ai.Evaluate("AI_AWARENESS", row.GetProperty("awareness").GetSingle().ToString(System.Globalization.CultureInfo.InvariantCulture));
            npc.Ai.Evaluate("AI_SIGHTRANGE", "0"); npc.Ai.Evaluate("AI_HEARINGRANGE", "0");
            var entry = npc.Brain.Knowledge.Entry(enemy);
            if (row.GetProperty("cached").GetBoolean()) { entry.Set(AiFact.Detected, true); }
            var draws = new Queue<JsonElement>(Fixture.Rows(row, "draws"));
            world.DiagnosticRandomFraction = (_, rule, _) =>
            { Assert.Equal("AiCore.Noise.1", rule); return draws.Dequeue().GetProperty("raw").GetInt32() * (double)(float)(1d / 32767); };
            npc.Brain.Damage(enemy.Index);
            Assert.Empty(draws); Assert.Equal(row.GetProperty("flags").GetInt32(), (int)entry.Flags);
            Assert.Equal(row.GetProperty("checked").GetInt32(), (int)entry.Checked);
            Assert.Equal(row.GetProperty("remaining").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseUntil, Private)!.GetValue(npc.Brain)!);
            Assert.Equal(row.GetProperty("noiseVoice").GetBoolean(), (bool)typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseVoice, Private)!.GetValue(npc.Brain)!);
            Assert.Equal(row.GetProperty("messages")[0].GetInt32(), npc.Brain.Devices.Sound);
        }
    }

    [Fact]
    public void NoiseAfterCombatGetsAFreshReactionDelayAndVoice()
    {
        // ReviewV2 A5, №146: GC:100A30E0 сбрасывает расследование целиком — вход в бой гасит и
        // поворот к шуму, иначе следующий шум идёт в расследование без задержки и реплики.
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 400, 1);
        npc.Brain.Wake();
        world.DiagnosticRandomFraction = (_, _, _) => 0;
        npc.Brain.Knowledge.Entry(enemy).Set(AiFact.Detected | AiFact.Hostile, true);
        npc.Brain.DetectedNoise(enemy);
        world.Simulate(); world.Simulate();
        Assert.True((bool)typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseTurning, Private)!.GetValue(npc.Brain)!);
        npc.Brain.Knowledge.Entry(enemy).Set(AiFact.Spotted, true);
        world.Simulate();
        Assert.False((bool)typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseTurning, Private)!.GetValue(npc.Brain)!);
        world.Destroy(enemy.Index);
        world.Simulate();
        var second = Npc(world, "ENEMY2", -400, 1);
        npc.Brain.Knowledge.Entry(second).Set(AiFact.Detected | AiFact.Hostile, true);
        npc.Brain.DetectedNoise(second);
        Assert.Equal(16, (int)typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseUntil, Private)!.GetValue(npc.Brain)!);
        Assert.False((bool)typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseVoice, Private)!.GetValue(npc.Brain)!);
    }

    [Fact]
    public void VoiceDuringSimulationIsSentImmediatelyAndIsNotRepeatedByControl()
    {
        using var fixture = GoldenDocument("AiVoiceSequence.json");
        var line = Fixture.Rows(fixture.RootElement, "rows").Single(r => r.GetProperty("messages").GetArrayLength() > 0).GetProperty("messages")[0].GetInt32();
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        world.Simulate(); npc.Brain.Devices.Reset(); var messages = new List<int>();
        world.DiagnosticMessage = (target, message) =>
        { if (target == npc.Index && message.Code == GameMessages.CharacterSound) { messages.Add(message.Param0); } };
        world.DiagnosticBeforeRefresh = obj =>
        {
            if (obj != npc) { return; }
            Assert.True((bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.Speak, Private)!.Invoke(npc.Brain, [line, 100])!);
            Assert.Equal(line, Assert.Single(messages));
        };
        world.Simulate(); Assert.Equal(line, Assert.Single(messages));
    }

    [Fact]
    public void NewCoreNotifiesPreviouslyRegisteredCoresInTheirRefreshOrder()
    {
        using var fixture = GoldenDocument("AiRegistrationSequence.json"); var row = fixture.RootElement.GetProperty("rows")[0];
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var indices = Fixture.Rows(row, "targets").Select(v => v.GetInt32()).ToArray();
        var previous = indices.Order().ToDictionary(i => i, i => Npc(world, i.ToString(System.Globalization.CultureInfo.InvariantCulture), 0, 0));
        foreach (var index in indices) { Assert.True(previous[index].Brain.Refresh(passive: true)); }
        var newcomer = Npc(world, "NEW", 0, 0); var targets = new List<int>();
        world.DiagnosticMessage = (target, message) =>
        { if (message.Code == 0x6013 && message.Sender == newcomer.Index) { targets.Add(target); } };
        Assert.True(newcomer.Brain.Refresh(passive: true));
        Assert.Equal(indices.Select(i => previous[i].Index), targets);
    }

    [Fact]
    public void FarSeenVoiceRetriesAfterTheSoundDeviceBecomesFree()
    {
        using var fixture = GoldenDocument("AiPerceptionSequence.json"); var row = fixture.RootElement.GetProperty("farRetry");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", row.GetProperty("distance").GetInt32(), 1);
        npc.Ai.Evaluate("AI_AWARENESS", "1000");
        var entry = npc.Brain.Knowledge.Entry(enemy); entry.Set(AiFact.Detected, true);
        npc.Brain.Devices.PlaySound(999, 1); npc.Brain.Knowledge.Spotted(enemy);
        Assert.Empty(Fixture.RowsOrEmpty(row, "first")); Assert.Equal(999, npc.Brain.Devices.Sound);
        npc.Brain.Devices.Reset(); entry.Invalidate(AiFact.Spotted); npc.Brain.Knowledge.Spotted(enemy);
        Assert.Equal(row.GetProperty("afterRelease")[0].GetInt32(), npc.Brain.Devices.Sound);
    }

    [Fact]
    public void FirstIdleVoiceWaitsForTheNativeChosenInterval()
    {
        using var fixture = GoldenDocument("AiVoiceSequence.json");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        npc.Ai.Evaluate("AI_MIN_IDLE_SOUND_INTERVAL", ".1"); npc.Ai.Evaluate("AI_MAX_IDLE_SOUND_INTERVAL", ".2");
        foreach (var row in Fixture.Rows(fixture.RootElement, "rows"))
        {
            var draws = new Queue<int>(Fixture.RowsOrEmpty(row, "draws").Select(d => d.GetProperty("raw").GetInt32()));
            world.DiagnosticRandomFraction = (_, rule, _) =>
            { Assert.Equal("AiCore.IdleVoice.1", rule); return draws.Dequeue() * (double)(float)(1d / 32767); };
            typeof(AiCore).GetMethod(PrivateMembers.AiCore.IdleVoiceMethod, Private)!.Invoke(npc.Brain, []);
            Assert.Empty(draws); Assert.Equal(row.GetProperty("remaining").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.IdleVoiceField, Private)!.GetValue(npc.Brain)!);
            var sound = npc.Brain.Devices.ConsumeSound();
            if (row.GetProperty("messages").GetArrayLength() == 0) { Assert.Null(sound); }
            else { Assert.Equal(row.GetProperty("messages")[0].GetInt32(), sound); }
        }
    }

    [Fact]
    public void VoiceRemainsBusyOnTheTickItsNativePeriodReachesZero()
    {
        using var fixture = GoldenDocument("AiVoiceSequence.json");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        Assert.True((bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.Speak, Private)!.Invoke(npc.Brain, [61, 1])!);
        foreach (var row in Fixture.Rows(fixture.RootElement, "cooldown"))
        { npc.Brain.Devices.BeginTick(); Assert.Equal(row.GetProperty("free").GetBoolean(), npc.Brain.Devices.SoundFree); }
    }

    [Fact]
    public void ExistingCombatChildDoesNotStopItsParentPathAgain()
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var path = world.Create(TestWorld.Node("path", ("CLASSNAME", "engine_path"), ("TARGETNAME", "PATH")));
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 36, 1);
        npc.Brain.Wake(); world.Simulate(); npc.Brain.SetBehaviour(AiBehaviourKind.Patrol, "PATH");
        npc.Brain.Knowledge.Entry(enemy).Set(AiFact.Spotted | AiFact.Detected, true);
        typeof(AiCore).GetProperty(nameof(AiCore.Target))!.SetValue(npc.Brain, world.Reference(enemy.Index));
        var stops = 0; world.DiagnosticMessage = (target, message) =>
        { if (target == path && message.Code == ObjectMessages.Impulse && message.Param0 == 0) { stops++; } };
        for (var i = 0; i < 2; i++) { Assert.True((bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.CombatAction, Private)!.Invoke(npc.Brain, [])!); }
        Assert.Equal(1, stops);
          npc.Brain.SetBehaviour(AiBehaviourKind.Engage, "ENEMY"); Assert.Equal(1, stops);
    }

    [Fact]
    public void SeenVoiceUsesFullBoundingWidthsForTheNearRange()
    {
        using var fixture = GoldenDocument("AiPerceptionSequence.json"); var row = fixture.RootElement.GetProperty("nearVoice");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", row.GetProperty("distance").GetInt32(), 1);
        npc.Ai.Evaluate("AI_AWARENESS", "1000"); npc.Brain.Knowledge.Entry(enemy).Set(AiFact.Detected, true);
        npc.Brain.Knowledge.Spotted(enemy);
        Assert.Equal(row.GetProperty("messages")[0].GetInt32(), npc.Brain.Devices.Sound);
    }

    [Fact]
    public void CharacterRequestsTheRangedAimBeforeRpgWithoutAttacking()
    {
        using var fixture = GoldenDocument("AiAimSequence.json");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var target = Npc(world, "TARGET", 48, 0);
        var item = Assert.IsAssignableFrom<RpgWeapon>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("crossbow", ("RPGCLASS", "melee"), ("AI_TYPE", "RANGED_CROSSBOW"), ("ITEMTYPE", "0"))])).Create("crossbow"));
        var inventory = npc.Rpg.Inventories[0]; inventory.Give(item); inventory.Select(item.ItemType, npc.Rpg); inventory.Switch();
        npc.Brain.RefreshWeapons(); Assert.False(npc.Brain.Weapon!.Aim(target, false)); npc.Brain.Wake();
        var draws = new Queue<int>(Fixture.Rows(fixture.RootElement.GetProperty("characterRows")[0], "draws").Select(d => d.GetProperty("raw").GetInt32()));
        world.DiagnosticRandomFraction = (_, rule, normal) => rule == "AiWeapon.Aim.1" ? draws.Dequeue() * (double)(float)(1d / 32767) : normal;
        world.Simulate();
        Assert.Empty(draws); Assert.Equal(ControlButtons.None, npc.State.Buttons & ControlButtons.Attack);
        Assert.NotNull(npc.Brain.Weapon.AimMatrix);
    }

    [Fact]
    public void MeleeDecisionChecksTheEquippedShieldAfterChoosingAManeuver()
    {
        using var fixture = GoldenDocument("AiSecondarySequence.json"); var row = fixture.RootElement.GetProperty("decision");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 36, 1);
        npc.Ai.Evaluate("AI_SKILL", row.GetProperty("skill").ToString());
        var shield = Assert.IsType<RpgShield>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("shield", ("RPGCLASS", "shield"), ("AI_TYPE", "SHIELD"), ("ITEMTYPE", "257"))])).Create("shield"));
        var inventory = npc.Rpg.Inventories[1]; inventory.Give(shield); inventory.Select(shield.ItemType, npc.Rpg); inventory.Switch();
        npc.Brain.Knowledge.Entry(enemy).Set((AiFact)255, true);
        var motion = enemy.Motion; motion.Look = Vector3.Zero;
        typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(enemy, motion);
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, row.GetProperty("tick").GetInt32());
        var draws = new Queue<JsonElement>(Fixture.Rows(row, "draws"));
        world.DiagnosticRandomFraction = (_, rule, _) =>
        {
            var draw = draws.Dequeue(); var expected = draw.GetProperty("site").GetString() switch
            { "1007B0D0" => "AiCore.Engage.7", "1009CA6B" => "AiCombatRules.Choose", "1007B14D" => "AiCore.Engage.9", _ => "AiCore.Engage.8" };
            Assert.Equal(expected, rule); return draw.GetProperty("raw").GetInt32() * (double)(float)(1d / 32767);
        };
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.SelectMeleeManeuver, Private)!.Invoke(npc.Brain, [enemy, true]);
        Assert.Empty(draws); Assert.Equal(row.GetProperty("result").GetInt32(), (int)npc.Brain.Maneuver);
        Assert.Equal(row.GetProperty("blocking").GetBoolean(), (bool)typeof(AiCore).GetField(PrivateMembers.AiCore.ManeuverBlocking, Private)!.GetValue(npc.Brain)!);
    }

    [Fact]
    public void UnequippedShieldDoesNotKeepTheOriginalStaleHandler()
    {
        using var fixture = GoldenDocument("AiSecondarySequence.json");
        Assert.Equal(1, fixture.RootElement.GetProperty("afterClass").GetInt32());
        Assert.Equal(-1, fixture.RootElement.GetProperty("equipped").GetInt32());
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        var shield = Assert.IsType<RpgShield>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("shield", ("RPGCLASS", "shield"), ("AI_TYPE", "SHIELD"), ("ITEMTYPE", "257"))])).Create("shield"));
        var inventory = npc.Rpg.Inventories[1]; Assert.True(inventory.Give(shield).Accepted);
        Assert.True(inventory.Select(shield.ItemType, npc.Rpg)); inventory.Switch();
        var property = typeof(AiCore).GetProperty("ManeuverShield", Private)!;
        Assert.Same(shield, property.GetValue(npc.Brain));
        typeof(RpgInventory).GetProperty(nameof(RpgInventory.Equipped))!.SetValue(inventory, null);
        typeof(RpgInventory).GetProperty(nameof(RpgInventory.Selected))!.SetValue(inventory, null);
        Assert.Contains(shield, inventory.Items); Assert.Null(property.GetValue(npc.Brain));
    }

    [Fact]
    public void MovingDuringFarPursuitDoesNotChargeTheCloseCombatCost()
    {
        using var fixture = GoldenDocument("AiPursuitSequence.json");
        foreach (var row in Fixture.Rows(fixture.RootElement, "rows"))
        {
            var (world, _, npc, enemy) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
            world.Physics.Arrange(npc.Index, Matrix4x4.CreateTranslation(0, 0, 1), default);
            world.Physics.Arrange(enemy.Index, Matrix4x4.CreateTranslation(row.GetProperty("distance").GetSingle(), 0, 1), default);
            typeof(AiCore).GetProperty(nameof(AiCore.PreviousPosition))!.SetValue(npc.Brain, new Vector3(-1, 0, 1));
            typeof(AiCore).GetProperty(nameof(AiCore.Cost))!.SetValue(npc.Brain, 1);
            typeof(AiCore).GetMethod(PrivateMembers.AiCore.UpdateMeleeCost, Private)!.Invoke(npc.Brain, [enemy]);
            Assert.Equal(row.GetProperty("cost").GetInt32(), npc.Brain.Cost);
        }
    }

    [Fact]
    public void WaitingWithAMeleeTokenStillChecksWeaponSwitching()
    {
        using var fixture = GoldenDocument("AiPursuitSequence.json"); var row = fixture.RootElement.GetProperty("switch");
        var (world, _, npc, enemy) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
        npc.Ai.Evaluate("AI_USEFLAGS", "switchweapon"); npc.Ai.Evaluate("AI_SKILL", "40");
        world.Send(enemy.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        world.Physics.Arrange(npc.Index, Matrix4x4.CreateTranslation(0, 0, 1), default);
        world.Physics.Arrange(enemy.Index, Matrix4x4.CreateTranslation(36, 0, 1), default);
        var motion = enemy.Motion; motion.Look = Vector3.Zero;
        typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(enemy, motion);
        var entry = npc.Brain.Knowledge.Entry(enemy); entry.Set((AiFact)255, false); entry.Set(AiFact.Spotted | AiFact.Detected | AiFact.SpotsUs, true);
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, row.GetProperty("tick").GetInt32());
        var draws = new Queue<int>(Fixture.Rows(row, "draws").Select(d => d.GetProperty("raw").GetInt32()));
        world.DiagnosticRandomFraction = (_, rule, _) =>
        { Assert.True(rule is "AiCore.Engage.5" or "AiCore.Engage.6", rule); return draws.Dequeue() * (double)(float)(1d / 32767); };
        npc.Brain.RefreshWeapons();
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.Engage, Private)!.Invoke(npc.Brain, [enemy, false]);
        Assert.Empty(draws);
    }

    [Fact]
    public void RangedSpreadIsDrawnLazilyOncePerCharacterTickWithoutPressingAttack()
    {
        using var fixture = GoldenDocument("AiAimSequence.json");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 48, 1);
        npc.Ai.Evaluate("AI_SKILL", fixture.RootElement.GetProperty("skill").ToString());
        npc.Ai.Evaluate("AI_HITRATIO", fixture.RootElement.GetProperty("hitRatio").ToString());
        var item = Assert.IsAssignableFrom<RpgWeapon>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("crossbow", ("RPGCLASS", "melee"), ("AI_TYPE", "RANGED_CROSSBOW"))])).Create("crossbow"));
        var weapon = new AiWeapon(npc.Brain, item);
        var draws = new Queue<int>();
        world.DiagnosticRandomFraction = (_, rule, _) =>
        { Assert.Equal("AiWeapon.Aim.1", rule); return draws.Dequeue() * (double)(float)(1d / 32767); };
        Assert.False(weapon.Aim(enemy, false));
        foreach (var row in Fixture.Rows(fixture.RootElement, "characterRows"))
        {
            foreach (var draw in Fixture.RowsOrEmpty(row, "draws")) { draws.Enqueue(draw.GetProperty("raw").GetInt32()); }
            Assert.NotNull(weapon.AimMatrix); Assert.Empty(draws);
        }
    }

    [Fact]
    public void AnActiveCombatChildDoesNotPollOtherEnemies()
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); npc.Brain.Wake();
        var enemy = Npc(world, "ENEMY", 48, 1); var other = Npc(world, "OTHER", 200, 1);
        world.Simulate();
        enemy.Core.Flags |= ObjectFlags.NoRefresh; other.Core.Flags |= ObjectFlags.NoRefresh;
        npc.Brain.Knowledge.Clear(); npc.Brain.Knowledge.Entry(enemy).Set(AiFact.Spotted | AiFact.Detected, true);
        var ignored = npc.Brain.Knowledge.Entry(other);
        typeof(AiCore).GetProperty(nameof(AiCore.EngageTarget))!.SetValue(npc.Brain, world.Reference(enemy.Index));
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, 4);
        typeof(AiCore).GetField(PrivateMembers.AiCore.Combat, Private)!.SetValue(npc.Brain, (AiBehaviourKind?)AiBehaviourKind.Engage);
        world.Simulate();
        Assert.Equal(5, npc.Brain.Tick);
        Assert.Equal((AiFact)0, ignored.Checked);
        Assert.Equal(world.Reference(enemy.Index), npc.Brain.EngageTarget);
    }

    private static JsonDocument GoldenDocument(string name) => JsonDocument.Parse(typeof(AiPerceptionRegressionTests).Assembly.GetManifestResourceStream(name)!);
    private static CharacterObject Npc(ServerWorld world, string name, int x, int team)
        => Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node(name, ("CLASSNAME", "Character"), ("TARGETNAME", name),
            ("ORIGIN", $"{x},0,80"), ("TEAM", team.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("PHYS_NOGRAVITY", "1"), ("PHYS_GHOST", "1")))]);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SeenVoiceStartsWhenReactionIsScheduledAndIsRememberedEvenWithBusySound(bool busy)
    {
        using var fixture = GoldenDocument("AiPerceptionSequence.json");
        var row = Fixture.Rows(fixture.RootElement, "seen").Single(r => r.GetProperty("busy").GetBoolean() == busy);
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 36, 1);
        npc.Ai.Evaluate("AI_AWARENESS", "100"); npc.Ai.Evaluate("AI_REACTION", "0.1");
        var entry = npc.Brain.Knowledge.Entry(enemy); entry.Set(AiFact.Detected, true);
        if (busy) { npc.Brain.Devices.PlaySound(999, 10); }
        Assert.Equal(row.GetProperty("spotted").GetBoolean(), npc.Brain.Knowledge.Spotted(enemy));
        Assert.Equal(row.GetProperty("seen").GetBoolean(), (bool)typeof(AiCore).GetField(PrivateMembers.AiCore.SeenVoice, Private)!.GetValue(npc.Brain)!);
        Assert.Equal(row.GetProperty("pending").GetInt32(), (int)entry.Pending);
        Assert.Equal(row.GetProperty("period").GetInt32(), entry.Period);
        Assert.Equal(busy ? 999 : row.GetProperty("messages")[0].GetInt32(), npc.Brain.Devices.Sound);
    }

    [Fact]
    public void InactiveAttackDoesNotEvaluateDetection()
    {
        using var fixture = GoldenDocument("AiPerceptionSequence.json"); var row = fixture.RootElement.GetProperty("inactiveAttack");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", 100, 1);
        var entry = npc.Brain.Knowledge.Entry(enemy);
        world.DiagnosticRandomFraction = (_, _, _) => throw new InvalidOperationException("Нативная ветка не опрашивает зрение");
        Assert.Equal(row.GetProperty("value").GetBoolean(), npc.Brain.Knowledge.Attacking(enemy));
        Assert.Equal(row.GetProperty("flags").GetInt32(), (int)entry.Flags);
        Assert.Equal(row.GetProperty("checked").GetInt32(), (int)entry.Checked);
    }

    [Fact]
    public void RunningNoiseTurnKeepsItsGoalWithoutNewRandomDraws()
    {
        using var fixture = GoldenDocument("AiLookSequence.json");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign"); var npc = Npc(world, "NPC", 0, 0);
        var motion = npc.Motion; motion.Look = Vector3.Zero;
        typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(npc, motion);
        typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseField, Private)!.SetValue(npc.Brain, new Vector3(100, 0, 80));
        foreach (var row in Fixture.Rows(fixture.RootElement, "repeatedNoiseTurn"))
        {
            if (row.GetProperty("refresh").GetBoolean()) { npc.Brain.Devices.BeginTick(); }
            var draws = new Queue<int>(Fixture.RowsOrEmpty(row, "draws").Select(d => d.GetInt32()));
            world.DiagnosticRandomFraction = (_, _, _) => draws.Dequeue() * (double)(float)(1d / 32767);
            typeof(AiCore).GetMethod(PrivateMembers.AiCore.TurnToNoise, Private)!.Invoke(npc.Brain, []);
            Assert.Empty(draws);
            Assert.Equal(row.GetProperty("remaining").GetInt32(), (int)typeof(AiCore).GetField(PrivateMembers.AiCore.LookTicks, Private)!.GetValue(npc.Brain)!);
            Assert.Equal(row.GetProperty("heading").GetSingle(), (float)typeof(AiCore).GetField(PrivateMembers.AiCore.LookGoal, Private)!.GetValue(npc.Brain)!);
        }
    }

    [Fact]
    public void FarWaitPollsNativeTauntChanceWithoutTryingToAttack()
    {
        using var fixture = GoldenDocument("AiPerceptionSequence.json"); var row = fixture.RootElement.GetProperty("wait");
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", row.GetProperty("distance").GetInt32(), 1);
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, row.GetProperty("tick").GetInt32());
        npc.Brain.Devices.Look(0, 0);
        var draws = new Queue<JsonElement>(Fixture.Rows(row, "draws"));
        world.DiagnosticRandomFraction = (_, rule, _) =>
        { Assert.Equal("AiCore.Wait.Taunt", rule); return draws.Dequeue().GetProperty("raw").GetInt32() * (double)(float)(1d / 32767); };
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.ExecuteManeuver, Private)!.Invoke(npc.Brain, [enemy, AiManeuver.Wait, true]);
        Assert.Empty(draws);
    }

    [Fact]
    public void MeleeThreatDistinguishesReachFromActualAttackDirection()
    {
        using var fixture = GoldenDocument("AiPerceptionSequence.json");
        foreach (var row in Fixture.Rows(fixture.RootElement, "threats"))
        {
            var (world, _, npc, enemy) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
            world.Send(enemy.Index, new ObjectMessage(GameMessages.SetTeam, 1));
            world.Physics.Arrange(npc.Index, Matrix4x4.CreateTranslation(0, 0, 1), default);
            world.Physics.Arrange(enemy.Index, Matrix4x4.CreateTranslation(row.GetProperty("distance").GetSingle(), 0, 1), default);
            var motion = enemy.Motion; motion.Look = new(0, 0, row.GetProperty("heading").GetSingle());
            typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(enemy, motion);
            var entry = npc.Brain.Knowledge.Entry(enemy); entry.Set((AiFact)255, false); entry.Set(AiFact.Detected | AiFact.SpotsUs, true);
            Assert.Equal(row.GetProperty("strict").GetBoolean(), (bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.MeleeThreat, Private)!.Invoke(npc.Brain, [enemy])!);
            foreach (var (name, mode) in new[] { ("melee", 1), ("ranged", 2) })
            { Assert.Equal(row.GetProperty(name).GetBoolean(), (bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.Threat, Private)!.Invoke(npc.Brain, [enemy, mode])!); }
        }
    }

    [Fact]
    public void WaitingMeleeDoesNotAimAttackOrChargeTheActiveCombatCost()
    {
        using var fixture = GoldenDocument("AiMeleeSequence.json"); var row = fixture.RootElement.GetProperty("rows")[0];
        var (world, _, npc, enemy) = CombatTests.MeleeWorld(true, false, npcAttacker: true);
        world.Send(enemy.Index, new ObjectMessage(GameMessages.SetTeam, 1)); npc.Ai.Evaluate("AI_SKILL", "40");
        world.Physics.Arrange(npc.Index, Matrix4x4.CreateTranslation(0, 0, 1), default);
        world.Physics.Arrange(enemy.Index, Matrix4x4.CreateTranslation(48, 0, 1), default);
        var motion = enemy.Motion; motion.Look = Vector3.Zero;
        typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(enemy, motion);
        var entry = npc.Brain.Knowledge.Entry(enemy); entry.Set((AiFact)255, false); entry.Set(AiFact.Detected | AiFact.SpotsUs, true);
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, row.GetProperty("tick").GetInt32());
        typeof(AiCore).GetProperty(nameof(AiCore.Cost))!.SetValue(npc.Brain, 1);
        typeof(AiCore).GetProperty(nameof(AiCore.PreviousPosition))!.SetValue(npc.Brain, world.WorldMatrix(npc.Index).Translation);
        npc.Brain.RefreshWeapons();
        world.DiagnosticRandomFraction = (_, _, _) => throw new InvalidOperationException("Нативное WAIT не выбирает атаку");
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.Engage, Private)!.Invoke(npc.Brain, [enemy, false]);
        Assert.Equal((AiManeuver)row.GetProperty("result").GetInt32(), npc.Brain.Maneuver);
        Assert.Equal(row.GetProperty("cost").GetInt32(), npc.Brain.Cost);
        Assert.Equal(-1, npc.Brain.Weapon!.AttackCounter);
    }

    [Fact]
    public void AllySwingsDoNotDeclareAnEnemy()
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var ally = Npc(world, "ALLY", 60, 0);
        var item = Assert.IsAssignableFrom<RpgWeapon>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("weapon", ("RPGCLASS", "melee"), ("AI_TYPE", "MELEE_SWORD"), ("ITEMTYPE", "5"), ("FLAGS", "0"))])).Create("weapon"));
        ally.Rpg.Inventories[0].Give(item); ally.Rpg.Inventories[0].Select(5, ally.Rpg); ally.Rpg.Inventories[0].Switch();
        var motion = ally.Motion; motion.Look = new(0, 0, .5f);
        typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(ally, motion);
        var entry = npc.Brain.Knowledge.Entry(ally); entry.Set(AiFact.Detected | AiFact.Los, true);
        for (var tick = 0; tick < 100; tick++)
        {
            ally.Rpg.Attribute("wait").Current = 10;
            Assert.False(npc.Brain.Knowledge.Attacking(ally));
            Assert.False(entry.Has(AiFact.Hostile));
            entry.Invalidate(AiFact.Attacking);
        }
        Assert.False(npc.Brain.Knowledge.Enemy(ally));
        Assert.False(entry.Has(AiFact.Hostile));
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.Observe, Private)!.Invoke(npc.Brain, []);
        Assert.NotEqual(world.Reference(ally.Index), npc.Brain.Target);
    }

    [Fact]
    public void KnowledgeTickDoesNotAllocateAfterWarmup()
    {
        // ReviewV3 #180: Tick без копий — структурные перечислители, удаления через stackalloc.
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var friend = Npc(world, "FRIEND", 50, 0); var foe = Npc(world, "FOE", 60, 1);
        var knowledge = npc.Brain.Knowledge;
        knowledge.Entry(friend); knowledge.SetRelation(friend, 1);
        knowledge.Entry(foe); knowledge.SetRelation(foe, -1);
        world.Destroy(foe.Index);
        for (var i = 0; i < 5; i++) { knowledge.Tick(world.Tick); }
        Assert.DoesNotContain(knowledge.Entries, e => e.Target == world.Reference(foe.Index));
        Assert.Single(knowledge.Entries);
        // Окна по правилу большинства (FrameAllocationTests.Measure): в полном параллельном прогоне
        // поздний tier-up попадает в одну сумму, а то, что Tick выделяет каждый раз, видно в каждом окне.
        var (silent, report) = FrameAllocationTests.Measure(() => knowledge.Tick(world.Tick));
        Assert.True(silent, report);
    }

    [Fact]
    public void NeutralSwingsDoNotDeclareAnEnemy()
    {
        // ReviewV3 #177 (GC:100A8B40 → 100A2D10 → 100A2C40): чисто командная проверка —
        // нейтрал команды −2 не враг команде 0, взмах не ставит HOSTILE.
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var neutral = Npc(world, "NEUTRAL", 60, -2);
        var item = Assert.IsAssignableFrom<RpgWeapon>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("weapon", ("RPGCLASS", "melee"), ("AI_TYPE", "MELEE_SWORD"), ("ITEMTYPE", "5"), ("FLAGS", "0"))])).Create("weapon"));
        neutral.Rpg.Inventories[0].Give(item); neutral.Rpg.Inventories[0].Select(5, neutral.Rpg); neutral.Rpg.Inventories[0].Switch();
        var motion = neutral.Motion; motion.Look = new(0, 0, .5f);
        typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(neutral, motion);
        var entry = npc.Brain.Knowledge.Entry(neutral); entry.Set(AiFact.Detected | AiFact.Los, true);
        for (var tick = 0; tick < 100; tick++)
        {
            neutral.Rpg.Attribute("wait").Current = 10;
            Assert.False(npc.Brain.Knowledge.Attacking(neutral));
            Assert.False(entry.Has(AiFact.Hostile));
            entry.Invalidate(AiFact.Attacking);
        }
        Assert.False(npc.Brain.Knowledge.Enemy(neutral));
        Assert.False(entry.Has(AiFact.Hostile));
    }

    // ReviewV4 #227 (A4-1): a scenario-declared enemy (explicit negative relation) attacks
    // as an enemy: combat selection already follows it through Enemy(), and the swing is seen.
    // A neutral with no relation keeps the #177 behaviour.
    [Fact]
    public void DeclaredEnemyAllySwingsAreSeenAsAttacking()
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var ally = Npc(world, "ALLY", 60, 0);
        var item = Assert.IsAssignableFrom<RpgWeapon>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("weapon", ("RPGCLASS", "melee"), ("AI_TYPE", "MELEE_SWORD"), ("ITEMTYPE", "5"),
                ("DAMAGETYPE", "Blockable"))])).Create("weapon"));
        ally.Rpg.Inventories[0].Give(item); ally.Rpg.Inventories[0].Select(item.ItemType, ally.Rpg); ally.Rpg.Inventories[0].Switch();
        var shield = Assert.IsType<RpgShield>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("shield", ("RPGCLASS", "shield"), ("AI_TYPE", "SHIELD"), ("ITEMTYPE", "257"))])).Create("shield"));
        var offHand = npc.Rpg.Inventories[1]; offHand.Give(shield); offHand.Select(shield.ItemType, npc.Rpg); offHand.Switch();
        npc.Ai.Evaluate("AI_SKILL", "0"); npc.Rpg.Attribute("wait").Current = 0; npc.Brain.RefreshWeapons();
        var motion = ally.Motion; motion.Look = new(0, 0, .5f);
        typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(ally, motion);
        var entry = npc.Brain.Knowledge.Entry(ally); entry.Set(AiFact.Detected | AiFact.Los, true);
        npc.Brain.Knowledge.SetRelation(ally, -1);
        for (var tick = 0; tick < 100; tick++)
        {
            ally.Rpg.Attribute("wait").Current = 10;
            Assert.True(npc.Brain.Knowledge.Attacking(ally));
            entry.Invalidate(AiFact.Attacking);
        }

        Assert.True(npc.Brain.Knowledge.Enemy(ally));
        Assert.True(entry.Has(AiFact.Hostile));
        Assert.True((bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.ShouldBlock, Private)!.Invoke(npc.Brain, [ally])!);
    }

    // Предки Ark_Moor_D (`alwaysblock+switchweapon`) стояли со щитом и не били: флаг попал в решение
    // личности (1009CC50), а CanAttack отказывает, пока оно истинно. В оригинале он поднимает щит
    // только в погоне (100A4EF0).
    [Theory]
    [InlineData("alwaysblock+switchweapon")]
    [InlineData("switchweapon")]
    public void AlwaysBlockRaisesTheShieldInPursuitButDoesNotStopTheAttack(string flags)
    {
        var (npc, enemy) = ShieldBearer(400, flags, "Normal");
        Assert.False((bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.ShouldBlock, Private)!.Invoke(npc.Brain, [enemy])!);
        npc.Brain.Devices.BeginTick();
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.Pursue, Private)!.Invoke(npc.Brain, [enemy]);
        Assert.Equal(flags.StartsWith("alwaysblock", StringComparison.Ordinal), !npc.Brain.Devices.ItemFree(1));
    }

    // CHARGE/FLANK/STANDFAST (100AB7D0, 100A5830, 100A62E0): не атакуя, ИИ поднимает щит по рейтингу
    // ядра 100A0EA0 — личность (и то, атакует ли цель) тут не спрашивается, даже у Berserker.
    [Theory]
    [InlineData(AiManeuver.Charge, "Normal")]
    [InlineData(AiManeuver.Flank, "Normal")]
    [InlineData(AiManeuver.StandFast, "Normal")]
    [InlineData(AiManeuver.Charge, "Berserker")]
    public void ManeuverWithoutAnAttackRaisesTheShieldByItsRatingAlone(AiManeuver maneuver, string personality)
    {
        var (npc, enemy) = ShieldBearer(200, "", personality);
        npc.Brain.Devices.BeginTick();
        typeof(AiCore).GetMethod(PrivateMembers.AiCore.ExecuteManeuver, Private)!.Invoke(npc.Brain, [enemy, maneuver, false]);
        Assert.False(npc.Brain.Devices.ItemFree(1));
        var buttons = (ControlButtons)Assert.Single(npc.Brain.Devices.BuildFrame().Records, r => r.Type == ControlType.Buttons).UInt32(0);
        Assert.True(buttons.HasFlag(ControlButtons.Attack2));
    }

    private static (CharacterObject Npc, CharacterObject Enemy) ShieldBearer(int distance, string flags, string personality)
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", distance, 1);
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("weapon", ("RPGCLASS", "melee"), ("AI_TYPE", "MELEE_SWORD"), ("ITEMTYPE", "5"), ("DAMAGETYPE", "Blockable")),
            TestWorld.Node("shield", ("RPGCLASS", "shield"), ("AI_TYPE", "SHIELD"), ("ITEMTYPE", "257"))]));
        foreach (var (who, slot, name) in new[] { (enemy, 0, "weapon"), (npc, 0, "weapon"), (npc, 1, "shield") })
        {
            var item = Assert.IsAssignableFrom<RpgItem>(factory.Create(name)); var inventory = who.Rpg.Inventories[slot];
            inventory.Give(item); inventory.Select(item.ItemType, who.Rpg); inventory.Switch();
        }
        npc.Ai.Evaluate("AI_USEFLAGS", flags); npc.Ai.Evaluate("AI_PERSONALITY", personality);
        npc.Rpg.Attribute("wait").Current = 0; npc.Brain.RefreshWeapons();
        var entry = npc.Brain.Knowledge.Entry(enemy); entry.Set((AiFact)255, false); entry.Set(AiFact.Detected | AiFact.Los, true);
        typeof(AiCore).GetProperty(nameof(AiCore.Tick))!.SetValue(npc.Brain, 100);
        return (npc, enemy);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void DeclaredFriendOfATeamEnemyIsNotAnEnemy(int relation)
    {
        // ReviewV5 #261 (A5-5): an explicit scenario relation wins over the team function -
        // a team enemy with relation +1/0 is not an Enemy(), though Attacking() still runs
        // the pure team check (recorded in R15 5.5, not reconciled with the original).
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var foe = Npc(world, "FOE", 48, 1);
        Assert.True(AiKnowledge.Enemy(npc.Team, foe.Team));
        npc.Brain.Knowledge.SetRelation(foe, relation);
        Assert.False(npc.Brain.Knowledge.Enemy(foe));
    }

    [Fact]
    public void AlertReachesRegisteredTeamAlliesWithinFourHundredThatItNeverKnew()
    {
        // GC:100ABEA0 mode 0: the update list, team allies, FRIEND in own knowledge or < 400 with a trace.
        // The port walked only its own knowledge, so an unnamed ally standing next to a fight heard nothing.
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        // Solid bodies: the trace must hit the ally itself (a ghost is never hit).
        world.Files.AddXmd(@"XMD:players\alert_target", CombatTests.Model([CombatTests.Box(new Vector3(0, 0, 30), new Vector3(8, 8, 12), 0)], [Vector3.Zero]));
        CharacterObject Solid(string name, int x, int team) => Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node(name,
            ("CLASSNAME", "Character"), ("TARGETNAME", name), ("ORIGIN", $"{x},0,1"), ("MODEL", @"players\alert_target"),
            ("TEAM", team.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("PHYS_NOGRAVITY", "1")))]);
        var npc = Solid("NPC", 0, 0); var enemy = Solid("ENEMY", -100, 1);
        var near = Solid("NEAR", 200, 0); var far = Solid("FAR", 450, 0); // nothing on the line to NEAR
        var silent = Solid("SILENT", -150, 0); var foe = Solid("FOE", -250, 1);
        var service = AiWorld.Of(world);
        world.Simulate();
        foreach (var registered in new[] { npc, near, far, foe }) { service.Register(registered); }
        Assert.True(npc.Brain.Knowledge.Trace(near));
        Assert.DoesNotContain(npc.Brain.Knowledge.Entries, e => e.Target == world.Reference(near.Index));

        npc.Brain.Alert(enemy);

        bool Alerted(CharacterObject c) => c.Brain.Knowledge.Entries.Any(e => e.Target == world.Reference(enemy.Index)
            && e.Has(AiFact.Detected) && e.Has(AiFact.Hostile));
        Assert.True(Alerted(near));
        Assert.False(Alerted(far));
        Assert.False(Alerted(silent));
        Assert.False(Alerted(foe));
        // The bare trace makes no entry about the ally in the sender's knowledge.
        Assert.DoesNotContain(npc.Brain.Knowledge.Entries, e => e.Target == world.Reference(near.Index));
    }

    [Fact]
    public void AlertReachesAFriendInKnowledgeAtAnyDistance()
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var enemy = Npc(world, "ENEMY", -100, 1); var far = Npc(world, "FAR", 450, 0);
        AiWorld.Of(world).Register(npc); AiWorld.Of(world).Register(far);
        npc.Brain.Knowledge.SetRelation(far, 1);
        Assert.True(npc.Brain.Knowledge.ShouldRemember(far));
        npc.Brain.Knowledge.Entry(far);

        npc.Brain.Alert(enemy);

        Assert.Contains(far.Brain.Knowledge.Entries, e => e.Target == world.Reference(enemy.Index) && e.Has(AiFact.Hostile));
    }

    [Fact]
    public void AllyAlertCascadeDoesNotDeclareAnEnemy()
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Npc(world, "NPC", 0, 0); var friend = Npc(world, "FRIEND", 50, 0); var ally = Npc(world, "ALLY", 60, 0);
        var item = Assert.IsAssignableFrom<RpgWeapon>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("weapon", ("RPGCLASS", "melee"), ("AI_TYPE", "MELEE_SWORD"), ("ITEMTYPE", "5"), ("FLAGS", "0"))])).Create("weapon"));
        ally.Rpg.Inventories[0].Give(item); ally.Rpg.Inventories[0].Select(5, ally.Rpg); ally.Rpg.Inventories[0].Switch();
        var motion = ally.Motion; motion.Look = new(0, 0, .5f);
        typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, Private)!.SetValue(ally, motion);
        var entry = npc.Brain.Knowledge.Entry(ally); entry.Set(AiFact.Detected | AiFact.Los, true);
        npc.Brain.Knowledge.Entry(friend).Set(AiFact.Los, true);
        ally.Rpg.Attribute("wait").Current = 10;
        Assert.False(npc.Brain.Knowledge.Attacking(ally));
        npc.Brain.Alert(ally);
        Assert.False(entry.Has(AiFact.Hostile));
        Assert.False(npc.Brain.Knowledge.Enemy(ally));
        Assert.Empty(friend.Brain.Knowledge.Entries);
        Assert.True(npc.Brain.Message(new ObjectMessage(0x6002, ally.Index)));
        Assert.True(entry.Has(AiFact.Detected));
        Assert.False(entry.Has(AiFact.Hostile));
        Assert.False(npc.Brain.Knowledge.Enemy(ally));
    }
}
