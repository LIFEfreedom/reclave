using System.Numerics;
using System.Text.Json;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Worlds;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AiDragonTests
{
    [Fact]
    public void WeaponsMatchOriginalStrictRangesFacingWaitAndCooldown()
    {
        using var golden = JsonDocument.Parse(typeof(AiDragonTests).Assembly.GetManifestResourceStream("Dragon.json")!);
        static Vector3 Point(JsonElement value) => new(value[0].GetSingle(), value[1].GetSingle(), value[2].GetSingle());
        foreach (var sample in Fixture.Rows(golden.RootElement, "weapons"))
        {
            var kind = sample.GetProperty("weapon").GetInt32(); var forward = Point(sample.GetProperty("forward")); var delta = Point(sample.GetProperty("delta"));
            Assert.Equal(sample.GetProperty("inRange").GetBoolean(), AiDragonRules.InRange(kind, forward, delta));
            Assert.Equal(sample.GetProperty("rating").GetInt32(), AiDragonRules.Rating(kind, forward, delta,
                sample.GetProperty("wait").GetInt32(), sample.GetProperty("cooldown").GetInt32()));
        }
    }
    [Fact]
    public void FlightGateMatchesOriginalPathHeadingAndStrictVerticalWindow()
    {
        using var golden = JsonDocument.Parse(typeof(AiDragonTests).Assembly.GetManifestResourceStream("Dragon.json")!);
        static Vector3 Point(JsonElement value) => new(value[0].GetSingle(), value[1].GetSingle(), value[2].GetSingle());
        foreach (var sample in Fixture.Rows(golden.RootElement, "gates"))
        { Assert.Equal(sample.GetProperty("allowed").GetBoolean(), AiDragonRules.FlightGate(Point(sample.GetProperty("forward")), Point(sample.GetProperty("delta")))); }
    }
    [Fact]
    public void AimAnglesMatchNativeJitterAndRailFacesMatrixDirectionRatherThanWaypoint()
    {
        using var golden = JsonDocument.Parse(typeof(AiDragonTests).Assembly.GetManifestResourceStream("Dragon.json")!);
        static Vector3 Point(JsonElement value) => new(value[0].GetSingle(), value[1].GetSingle(), value[2].GetSingle());
        static void Look(JsonElement value, Vector2 actual)
        {
            Assert.InRange(Math.Abs(value[0].GetSingle() - actual.X), 0, 2e-6f);
            Assert.InRange(Math.Abs(value[1].GetSingle() - actual.Y), 0, 2e-6f);
        }
        foreach (var sample in Fixture.Rows(golden.RootElement, "aims"))
        { Look(sample.GetProperty("look"), AiDragonRules.AimAngles(Vector3.Zero, Vector3.Zero, Point(sample.GetProperty("point")))); }
        foreach (var sample in Fixture.Rows(golden.RootElement, "rails"))
        {
            if (sample.GetProperty("look").ValueKind == JsonValueKind.Null) { continue; }
            var origin = Point(sample.GetProperty("origin")); var direction = Point(sample.GetProperty("forward"));
            var angles = AiDragonRules.AimAngles(origin, origin, origin + direction); angles.X = -angles.X;
            Look(sample.GetProperty("look"), angles);
            Close(new(500, 600, 700), Point(sample.GetProperty("placed")));
            Assert.Equal(.55f, sample.GetProperty("queryTime").GetSingle(), 6);
        }
    }
    [Fact]
    public void RailTurnsOnYawChangeAloneAndDoesNotPointTowardsTheNextPosition()
    {
        var world = Room(); var dragon = Dragon(world); Command(world, "PATHS;other"); Run(world, 2);
        var yaw = Math.Abs(dragon.Motion.Look.Z); world.Simulate();
        Assert.InRange(Math.Abs(dragon.Motion.Look.Z), .001f, .04f);
        Assert.True(Math.Abs(dragon.Motion.Look.Z) > yaw);
        Assert.InRange(Math.Abs(dragon.Motion.Look.Y), 0, .0001f);
        Assert.True(world.WorldMatrix(dragon.Index).Translation.Y > 0);
        Run(world, 10);
        Assert.InRange(Math.Abs(dragon.Motion.Look.Z), .08f, .2f);
    }
    [Fact]
    public void RailKeepsTurningWhenOnlyPitchChanges()
    {
        var world = Room(); var dragon = Dragon(world); Command(world, "PATHS;pitch"); Run(world, 13);
        Assert.InRange(Math.Abs(dragon.Motion.Look.Y), .08f, .2f);
        Assert.InRange(Math.Abs(dragon.Motion.Look.Z), 0, .0001f);
    }
    private static readonly PathKey[][][] Paths =
    [
        [[new(0, new(0, 0, 80), Quaternion.Identity), new(1, new(100, 0, 80), Quaternion.Identity)]],
        [[new(0, new(0, 0, 80), Quaternion.Identity), new(1, new(0, 100, 80), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2))]],
        [[new(0, new(20, 30, 80), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2)), new(2, new(20, 50, 80), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2))]],
        [[new(0, new(0, 0, 80), Quaternion.Identity), new(1, new(100, 0, 80), Quaternion.CreateFromAxisAngle(Vector3.UnitY, -MathF.PI / 2))]],
    ];
    private static RegistryNode DragonNode
    {
        get
        {
            var node = TestWorld.Node("dragon", ("CLASSNAME", "Character"), ("TARGETNAME", "dragon"),
                ("ORIGIN", "0,0,80"), ("AI_TYPE", "Dragon"), ("AI_BEHAVIOUR", "Dragon"), ("AI_BHVR_PARAM", "death"),
                ("AI_ACTIVATED", "1"), ("TEAM", "0"), ("AI_IMMORTAL", "99"), ("PROTECTION_FACTOR_SKIN", "0, All=0.85, Special=0"),
                ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("PHYS_FLYER", "1"));
            var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_HEALTH", "1250"), ("ATTRIB_MAXHEALTH", "1250")); rpg.Value = "char"; node.Add(rpg);
            return node;
        }
    }
    private static RegistryNode Path(string name, int resource, params (string Key, string Value)[] messages)
        => TestWorld.Node(name, [("CLASSNAME", "engine_path"), ("TARGETNAME", name),
            ("RESOURCEDATA", resource.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("FLAGS", "gamephysics+autoreset"), .. messages]);
    private static ServerWorld Room(bool pathsFirst = false, params (string Key, string Value)[] messages)
    {
        RegistryNode[] paths = [Path("run", 0, messages), Path("other", 1), Path("death", 2), Path("pitch", 3)];
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(Paths), "GameCampaign", pathsFirst ? [.. paths, DragonNode] : [DragonNode, .. paths]);
        world.Simulate(); return world;
    }
    private static CharacterObject Dragon(ServerWorld world) => Assert.IsType<CharacterObject>(world.FindAll("dragon").Single());
    private static void Command(ServerWorld world, string command)
        => Assert.Equal(1, world.Send(Dragon(world).Index, new ObjectMessage(GameMessages.AiImpulse, 120, Data: command)));
    private static void Run(ServerWorld world, int ticks) { for (var i = 0; i < ticks; i++) { world.Simulate(); } }
    private static void Close(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < .001f, $"expected={expected}, actual={actual}");
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void SelectionTakesATickThenRailUsesFutureTimeWithoutRegistryOrderLag(bool pathsFirst)
    {
        var world = Room(pathsFirst, ("TIMEDMESSAGE0", "0;0x111;dragon;120;FIREATWILL")); var dragon = Dragon(world);
        Command(world, "paths;run"); var start = world.WorldMatrix(dragon.Index).Translation;
        world.Simulate(); Assert.True(dragon.Brain.DragonFlying); Assert.True(dragon.Brain.DragonFireBlocked);
        Assert.False(((EnginePathObject)world.FindAll("run").Single()).IsRunning); Close(start, world.WorldMatrix(dragon.Index).Translation);
        world.Simulate(); Assert.False(dragon.Brain.DragonFireBlocked);
        Close(new(5, 0, 80), world.WorldMatrix(dragon.Index).Translation);
        world.Simulate(); Close(new(10, 0, 80), world.WorldMatrix(dragon.Index).Translation);
        Assert.Equal(Vector3.Zero, dragon.Core.Velocity);
    }
    [Fact]
    public void PathsKeepValidPrefixAndAvoidImmediateRepeatWithSinglePathFallback()
    {
        var world = Room(); var dragon = Dragon(world);
        Command(world, "PATHS;run;missing;other"); world.Simulate();
        Assert.Equal(world.Reference(world.FindAll("run").Single().Index), dragon.Brain.DragonPath);
        Command(world, "RUNDONE"); world.Simulate(); Assert.Equal(world.Reference(world.FindAll("run").Single().Index), dragon.Brain.DragonPath);
        Command(world, "PATHS;run;other"); Command(world, "RUNDONE"); world.Simulate();
        Assert.Equal(world.Reference(world.FindAll("other").Single().Index), dragon.Brain.DragonPath);
        Command(world, "RUNDONE"); world.Simulate(); Assert.Equal(world.Reference(world.FindAll("run").Single().Index), dragon.Brain.DragonPath);
        Command(world, "PATHS"); Command(world, "RUNDONE"); Run(world, 4); Assert.False(dragon.Brain.DragonFlying);
    }
    [Fact]
    public void PauseKeepsRunStateButFreezesDragonAndResumeUsesCurrentRailTime()
    {
        var world = Room(); var dragon = Dragon(world); Command(world, "PATHS;run"); Run(world, 3);
        world.Send(dragon.Index, new ObjectMessage(GameMessages.AiImpulse, 2));
        var paused = world.WorldMatrix(dragon.Index).Translation; Run(world, 3);
        Assert.True(dragon.Brain.DragonFlying); Close(paused, world.WorldMatrix(dragon.Index).Translation);
        world.Send(dragon.Index, new ObjectMessage(GameMessages.AiImpulse, 0)); world.Simulate();
        Close(new(30, 0, 80), world.WorldMatrix(dragon.Index).Translation);
    }
    [Fact]
    public void HoldOverrideRejectsDragonCommandsAndResetClearsRunState()
    {
        var world = Room(); var dragon = Dragon(world); Command(world, "PATHS;run"); Run(world, 2);
        world.Send(dragon.Index, new ObjectMessage(GameMessages.AiImpulse, 66));
        Assert.Equal(0, world.Send(dragon.Index, new ObjectMessage(GameMessages.AiImpulse, 120, Data: "PATHS;run")));
        Assert.False(dragon.Brain.DragonFlying); Assert.Equal(ObjectReference.None, dragon.Brain.DragonPath);
        world.Send(dragon.Index, new ObjectMessage(GameMessages.AiImpulse, 79, Data: "death")); Run(world, 3);
        Assert.Equal(AiBehaviourKind.Dragon, dragon.Brain.Behaviour); Assert.False(dragon.Brain.DragonFlying);
    }
    [Fact]
    public void DeletedPathCannotAliasReplacementAtReusedObjectIndex()
    {
        var world = Room(); var dragon = Dragon(world); Command(world, "PATHS;run"); world.Simulate();
        var reference = dragon.Brain.DragonPath; world.Destroy(reference.Index);
        world.Create(Path("replacement", 1)); world.Simulate();
        Assert.Equal(ObjectReference.None, dragon.Brain.DragonPath); Assert.True(dragon.Brain.DragonFlying);
        Assert.False(((EnginePathObject)world.FindAll("replacement").Single()).IsRunning);
    }
    [Fact]
    public void RandomWaitCountsOnlyBetweenRunsAndHoverCommandsSetNativeBit()
    {
        var world = Room(); var dragon = Dragon(world); Command(world, "RANDOMWAIT;100");
        var before = dragon.Brain.DragonWait; Assert.InRange(before, 0, 1999); world.Simulate(); Assert.Equal(before - 1, dragon.Brain.DragonWait);
        Command(world, "ANIM_HOOVER"); Assert.NotEqual(CharacterOptions.None, dragon.State.Options & CharacterOptions.Hover);
        Command(world, "ANIM_FLY"); Assert.Equal(CharacterOptions.None, dragon.State.Options & CharacterOptions.Hover);
        Command(world, "RANDOMWAIT;0"); Command(world, "PATHS;run"); world.Simulate(); Command(world, "RANDOMWAIT;100");
        before = dragon.Brain.DragonWait; Run(world, 3); Assert.Equal(before, dragon.Brain.DragonWait);
    }
    [Fact]
    public void DeathThresholdStartsScenarioWithFullMatrixAndLeavesLivingRpgBody()
    {
        var world = Room(); var dragon = Dragon(world);
        world.Send(dragon.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(2000, DamageType.Special)));
        Assert.Equal(99, dragon.Rpg.Attribute("health").Current); Assert.False(dragon.IsDead);
        world.Simulate(); Assert.True(dragon.Brain.DragonDying);
        var path = (EnginePathObject)world.FindAll("death").Single(); Assert.True(path.IsRunning);
        Close(path.CurrentMatrix.Translation, world.WorldMatrix(dragon.Index).Translation);
        Assert.Equal(path.CurrentMatrix.M11, world.WorldMatrix(dragon.Index).M11, 5);
        Run(world, 3); Assert.InRange(path.PathTime, .149f, .151f); Assert.False(dragon.IsDead);
        Assert.Null(((GameObject)world[ServerWorld.GameObjectIndex]!).LevelResult);
    }
    [Fact]
    public void LevelResultComesOnlyFromTimelineAndLatchesOnceUntilWorldCloses()
    {
        var world = Room(false, ("TIMEDMESSAGE0", "0.2;0x128;$game;1")); var game = (GameObject)world[ServerWorld.GameObjectIndex]!;
        Command(world, "PATHS;run"); Run(world, 5); Assert.Null(game.LevelResult);
        Run(world, 2); Assert.Equal(1, game.LevelResult); var tick = game.LevelResultTick;
        world.Send(game.Index, new ObjectMessage(0x128, 2)); Assert.Equal(1, game.LevelResult); Assert.Equal(tick, game.LevelResultTick);
        world.Send(game.Index, new ObjectMessage(ObjectMessages.WorldClosing)); Assert.Null(game.LevelResult); Assert.Equal(-1, game.LevelResultTick);
    }
    private static (ServerWorld World, CharacterObject Dragon, CharacterObject Enemy) FireRoom()
    {
        var shot = TestWorld.Node("shot", ("CLASSNAME", "Projectile"), ("VELOCITY", "0"), ("LIFETIME", "100"), ("FLAGS", "trueoffset"));
        var breath = TestWorld.Node("weapon_breath", ("RPGCLASS", "summon"), ("AI_TYPE", "RANGED_DRAGONBREATH"),
            ("ITEMTYPE", "0"), ("SPAWN", "shot"), ("RELOADTIME", "0.1"));
        var files = new ResourceManager(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "reclave-no-install"),
            TemplateLibrary.FromNodes([shot]), TemplateLibrary.FromNodes([breath]));
        files.AddWorld("Dragon.xw", TestBsp.RoomWorld(Paths));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign", Seed = 1 });
        var node = DragonNode; node.Find("RPGOBJECT")!.SetValue("WEAPON_BREATH", "");
        world.ChangeWorld("Dragon", [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0")), node, Path("run", 0), Path("death", 2)]);
        world.Simulate(); var dragon = Dragon(world);
        Run(world, dragon.Rpg.Attribute("wait").Current); Assert.Equal(0, dragon.Rpg.Attribute("wait").Current);
        var enemy = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("enemy", ("CLASSNAME", "Character"),
            ("ORIGIN", "60,0,80"), ("TEAM", "1"), ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ONSTART_PAUSE", "1"), ("AI_ACTIVATED", "1")))]);
        dragon.Brain.Knowledge.Entry(enemy).Set(AiFact.Spotted, true);
        Assert.Equal(18, dragon.Brain.Weapon!.Class); return (world, dragon, enemy);
    }
    [Fact]
    public void FireRequiresPreviousAcquisitionAimAndFireAtWillThenUsesOrdinaryRpgReload()
    {
        var (world, dragon, enemy) = FireRoom(); Command(world, "PATHS;run");
        world.Simulate(); Assert.Equal(ObjectReference.None, dragon.Brain.DragonTarget);
        world.Simulate(); Assert.Equal(world.Reference(enemy.Index), dragon.Brain.DragonTarget); Assert.Empty(world.Objects.OfType<ProjectileObject>());
        world.Simulate(); Assert.True(dragon.Brain.DragonFireBlocked); Assert.Empty(world.Objects.OfType<ProjectileObject>());
        Command(world, "FIREATWILL"); world.Simulate();
        var shot = Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(dragon.Index, shot.Owner); Assert.InRange(dragon.Rpg.Attribute("wait").Current, 1, 2);
        world.Simulate(); Assert.Single(world.Objects.OfType<ProjectileObject>());
        Run(world, 2); Assert.True(world.Objects.OfType<ProjectileObject>().Count() > 1);
        Command(world, "PATHS"); Command(world, "RUNDONE"); var fired = world.Objects.OfType<ProjectileObject>().Count();
        Run(world, 4); Assert.Equal(fired, world.Objects.OfType<ProjectileObject>().Count());
    }
    [Fact]
    public void TargetDeathRequiresReacquisitionAndDoesNotRetainOldGeneration()
    {
        var (world, dragon, enemy) = FireRoom(); Command(world, "PATHS;run"); Run(world, 2);
        world.Destroy(enemy.Index); world.Simulate(); Assert.Equal(ObjectReference.None, dragon.Brain.DragonTarget);
        Command(world, "FIREATWILL"); world.Simulate(); Assert.Empty(world.Objects.OfType<ProjectileObject>());
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void DisabledAiOrMovementCannotApplyPendingRailPose(bool aiDisabled)
    {
        var world = Room(); var dragon = Dragon(world); Command(world, "PATHS;run"); Run(world, 2);
        var service = AiWorld.Of(world); if (aiDisabled) { service.Enabled = false; } else { service.MoveEnabled = false; }
        var paused = world.WorldMatrix(dragon.Index).Translation; Run(world, 2); Close(paused, world.WorldMatrix(dragon.Index).Translation);
        service.Enabled = service.MoveEnabled = true; world.Simulate(); Assert.True(world.WorldMatrix(dragon.Index).Translation.X > paused.X);
    }
    [Fact]
    public void TwoPlayersUseClosestSpottedTargetWithoutChangingBossHealthOrDamageProtection()
    {
        var (world, dragon, enemy) = FireRoom(); world.Send(enemy.Index, new ObjectMessage(GameMessages.SetTeam, 0));
        CharacterObject? nearest = null;
        for (var number = 0; number < 2; number++)
        {
            var player = world.AddPlayer(number);
            var character = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("player", ("CLASSNAME", "Character"),
                ("ORIGIN", number == 0 ? "80,0,80" : "60,0,80"), ("TEAM", "1"), ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1")), parameters: [player.Slot])]);
            world.SetPlayerObject(player.Slot, character.Index); dragon.Brain.Knowledge.Entry(character).Set(AiFact.Spotted, true);
            if (number == 1) { nearest = character; }
        }
        Command(world, "PATHS;run"); Run(world, 2);
        Assert.Equal(world.Reference(nearest!.Index), dragon.Brain.DragonTarget); Assert.Equal(1250, dragon.Rpg.Attribute("health").Current);
        world.Send(dragon.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(100, DamageType.Fire)));
        Assert.InRange(dragon.Rpg.Attribute("health").Current, 1235, 1236);
        var before = dragon.Rpg.Attribute("health").Current;
        world.Send(dragon.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(100, DamageType.Special)));
        Assert.Equal(before - 100, dragon.Rpg.Attribute("health").Current);
    }
    [Fact]
    public void SpawnClearsBossPathTargetDeathAndCommandWait()
    {
        var world = Room(); var dragon = Dragon(world); Command(world, "PATHS;run"); Run(world, 2); Command(world, "RANDOMWAIT;100");
        dragon.Brain.Spawn();
        Assert.False(dragon.Brain.DragonFlying); Assert.False(dragon.Brain.DragonDying); Assert.Equal(0, dragon.Brain.DragonWait);
        Assert.Equal(ObjectReference.None, dragon.Brain.DragonPath); Assert.Equal(ObjectReference.None, dragon.Brain.DragonTarget);
        Run(world, 3); Assert.False(dragon.Brain.DragonFlying);
    }
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void DragonMuzzleUsesBodyNodeTwelveAndPointFiveOrNodeTranslation(bool attachPoint)
    {
        var (world, dragon, _) = FireRoom();
        var offset = new Vector3(3, 5, 7);
        world.Files.AddXmd(@"XMD:dragon_mouth", CombatTests.Model([], attachPoint
            ? [Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero, offset] : [], skeletonNodes: 13));
        dragon.Core.Model0 = (ushort)world.Resources.Model("dragon_mouth");
        var matrix = dragon.Brain.Weapon!.AimMatrix!.Value;
        Close(world.WorldMatrix(dragon.Index).Translation + (attachPoint ? offset : Vector3.Zero), matrix.Translation);
        Assert.Equal(world.WorldMatrix(dragon.Index).M11, matrix.M11);
    }
    [Fact]
    public void OutOfBreathRangeSwitchesToBallThroughOrdinaryInventoryCommand()
    {
        var (world, dragon, enemy) = FireRoom();
        var ball = TestWorld.Node("weapon_ball", ("RPGCLASS", "summon"), ("AI_TYPE", "RANGED_DRAGONBALL"),
            ("ITEMTYPE", "1"), ("SPAWN", "shot"), ("RELOADTIME", "1"));
        Assert.True(dragon.Rpg.GiveItem(Assert.IsType<RpgWeapon>(new RpgFactory(TemplateLibrary.FromNodes([ball])).Create("weapon_ball"))).Accepted);
        world.Physics.Arrange(enemy.Index, Matrix4x4.CreateTranslation(1200, 0, 80), default);
        Command(world, "PATHS;run"); Run(world, 20);
        Assert.Equal(19, dragon.Brain.Weapon!.Class); Assert.Equal(1, dragon.Rpg.Inventories[0].Equipped!.ItemType);
        Assert.True(dragon.Brain.DragonFireBlocked); Assert.Empty(world.Objects.OfType<ProjectileObject>());
    }
}
