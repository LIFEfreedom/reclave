using System.Numerics;
using System.Text.Json;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AiVatarTests
{
    [Fact]
    public void SyntheticWeaponOrderStartsWithNormalInsteadOfTheHomingItemTypeAsIndex()
    {
        var (_, boss) = ArmedRoom();
        boss.Brain.RefreshWeapons(initial: true);
        var equipped = Assert.IsAssignableFrom<RpgWeapon>(boss.Rpg.Inventories[0].Equipped);
        Assert.Equal("weapon_vatar_normal", equipped.Name);
        Assert.Equal(1, equipped.ItemType);
    }

    [Fact]
    public void SpecialSelectionUsesItemTypeWhenItsListNeighbourIsUnusable()
    {
        var (world, boss) = ArmedRoom();
        var inventory = boss.Rpg.Inventories[0];
        // Синтетическая перестановка: ITEMTYPE больше не равен индексу + 1.
        var normal = inventory.Items.Single(item => item.ItemType == 1);
        Assert.True(inventory.Remove(normal)); Assert.True(inventory.Give(normal).Accepted);
        boss.Brain.RefreshWeapons();
        inventory.Items.Single(item => item.ItemType == 1).Read([new("FLAGS", "unselectable")]);
        inventory.Items.Single(item => item.ItemType == 3).Read([new("FLAGS", "unselectable")]);
        Assert.True(inventory.Select(4, boss.Rpg)); inventory.Switch(); boss.Brain.RefreshWeapons();
        world.Send(boss.Index, new ObjectMessage(GameMessages.SetTeam, 0));
        var player = world.AddPlayer(0);
        var target = world.Create(TestWorld.Node("player", ("CLASSNAME", "Character"), ("ORIGIN", "500,0,10"),
            ("TEAM", "1"), ("PHYS_NOGRAVITY", "1")), parameters: [player.Slot]);
        world.SetPlayerObject(player.Slot, target);
        Run(world, 30);
        Assert.Equal(2, inventory.Selected!.ItemType);
    }

    private static (ServerWorld World, CharacterObject Boss) ArmedRoom()
    {
        var (world, boss) = Room();
        RegistryNode[] weapons = [
            TestWorld.Node("weapon_vatar_normal", ("RPGCLASS", "summon"), ("ITEMTYPE", "1"), ("AI_TYPE", "RANGED_MAGICBALL")),
            TestWorld.Node("weapon_vatar_homing", ("RPGCLASS", "MultiSpreadSummon"), ("ITEMTYPE", "2"), ("AI_TYPE", "RANGED_MAGICBALL")),
            TestWorld.Node("weapon_vatar_throw", ("RPGCLASS", "summon"), ("ITEMTYPE", "3"), ("AI_TYPE", "RANGED_VATARTHROW")),
            TestWorld.Node("weapon_vatar_stomp", ("RPGCLASS", "SphereDamage"), ("ITEMTYPE", "4"), ("AI_TYPE", "MELEE_VATARSTOMP"))];
        var factory = new RpgFactory(TemplateLibrary.FromNodes(weapons));
        foreach (var node in weapons) { Assert.True(boss.Rpg.GiveItem(Assert.IsAssignableFrom<RpgWeapon>(factory.Create(node.Key))).Accepted); }
        return (world, boss);
    }

    [Fact]
    public void WeaponSelectionAndAttackDecisionsMatchOriginalDll()
    {
        using var golden = JsonDocument.Parse(typeof(AiVatarTests).Assembly.GetManifestResourceStream("Vatar.json")!);
        foreach (var sample in Fixture.Rows(golden.RootElement, "weapons"))
        {
            var distance = sample.GetProperty("distance").GetDouble();
            Assert.Equal(sample.GetProperty("result").GetInt32(), AiVatarRules.WeaponType(distance * distance,
                sample.GetProperty("draw").GetInt32(), sample.GetProperty("wait").GetInt32(), sample.GetProperty("needed").GetBoolean()));
        }
        foreach (var sample in Fixture.Rows(golden.RootElement, "attacks"))
        {
            var distance = sample.GetProperty("distance").GetDouble();
            var result = AiVatarRules.Attack(distance * distance, sample.GetProperty("melee").GetBoolean(), sample.GetProperty("rangedReady").GetBoolean(),
                sample.GetProperty("approaching").GetBoolean(), sample.GetProperty("tick").GetInt32(), sample.GetProperty("draw").GetInt32());
            Assert.Equal(sample.GetProperty("result").GetBoolean(), result.Attack);
            Assert.Equal(sample.GetProperty("moving").GetBoolean(), result.Approaching);
        }
        foreach (var sample in Fixture.Rows(golden.RootElement, "recoveries"))
        {
            Assert.Equal(4, sample.GetProperty("phase").GetInt32());
            Assert.Equal(sample.GetProperty("result").GetInt32(), AiVatarRules.Recovery(sample.GetProperty("itemType").GetInt32(), sample.GetProperty("melee").GetBoolean()));
        }
    }
    [Fact]
    public void AutonomousTeleportChoosesFreePointAndUsesAnyPlatformEntry()
    {
        var (world, boss) = Room();
        Command(world, boss, "TELEPORTTIME;0;0;.05;.05;.05"); Command(world, boss, "ADDPOINTS;point;other");
        Command(world, boss, "PLATTFORMPOINTS;point;other");
        world.Create(TestWorld.Node("blocker", ("CLASSNAME", "Character"), ("ORIGIN", "200,0,10"), ("PHYS_NOGRAVITY", "1")));
        Run(world, 5); Assert.Equal(world.Reference(world.FindAll("other").Single().Index), boss.Brain.VatarPoint);
        Assert.True(boss.Brain.VatarOnPlatform); Close(new(300, 0, 10), world.WorldMatrix(boss.Index).Translation);
    }
    [Fact]
    public void NoFreeAutonomousPointsCompletesWithoutHidingOrMovingBoss()
    {
        var (world, boss) = Room(true); boss.Core.Model0 = 77;
        var position = world.WorldMatrix(boss.Index).Translation;
        Command(world, boss, "TELEPORTTIME;0;0;.05;.05;.05"); Command(world, boss, "ADDPOINTS;point");
        world.Destroy(world.FindAll("point").Single().Index); Run(world, 5);
        Assert.Equal(ObjectReference.None, boss.Brain.VatarPoint); Assert.Equal(4, boss.Brain.VatarPhase);
        Assert.Equal(77, boss.Core.Model0); Close(position, world.WorldMatrix(boss.Index).Translation);
    }

    [Fact]
    public void AutonomousPointMustFitTheActualBodyBeyondTheOriginalProbe()
    {
        var (world, boss) = Room();
        world.Physics.SetPhysics(boss.Index, boss.Core.Physics with { SizeX = 80, SizeY = 80 });
        world.Create(TestWorld.Node("blocker", ("CLASSNAME", "Character"), ("ORIGIN", "260,0,10"),
            ("PHYS_WIDTH", "13"), ("PHYS_NOGRAVITY", "1")));
        var origin = world.WorldMatrix(boss.Index).Translation;
        Command(world, boss, "TELEPORTTIME;0;0;.05;.05;.05");
        Command(world, boss, "ADDPOINTS;point");
        Run(world, 5);
        Assert.Equal(ObjectReference.None, boss.Brain.VatarPoint);
        Close(origin, world.WorldMatrix(boss.Index).Translation);
    }
    [Fact]
    public void ExplicitPointWinsOverPlatformSelection()
    {
        var (world, boss) = Room(); Command(world, boss, "PLATTFORMPOINTS;other"); Command(world, boss, "ONPLATTFORM");
        Command(world, boss, "TELEPORTTIME;0;0;.05;.05;.05"); Command(world, boss, "TELEPORTTO;point"); Run(world, 4);
        Close(new(200, 0, 10), world.WorldMatrix(boss.Index).Translation);
    }
    [Fact]
    public void PlatformTimerPreventsRepeatedTeleportUntilItExpires()
    {
        var (world, boss) = Room(); Command(world, boss, "TELEPORTTIME;0;0;.05;.05;.05");
        Command(world, boss, "ADDPOINTS;point"); Command(world, boss, "PLATTFORMPOINTS;other"); Command(world, boss, "ONPLATTFORM");
        Run(world, 5); Assert.True(boss.Brain.VatarOnPlatform); Run(world, 22); Assert.Equal(0, boss.Brain.VatarPhase);
        Run(world, 72); Assert.Equal(1, boss.Brain.VatarPlatformTime); Assert.Equal(0, boss.Brain.VatarPhase);
        world.Simulate(); Assert.Equal(1, boss.Brain.VatarPhase); Assert.Equal(0, boss.Brain.VatarPlatformTime);
    }
    [Fact]
    public void PointFallbackUsesOnlyThreeClosestValidPoints()
    {
        var (world, boss) = Room();
        world.Create(Point("far", "-800,0,10")); world.Create(Point("middle", "400,0,10"));
        var player = world.AddPlayer(0);
        var target = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("player", ("CLASSNAME", "Character"),
            ("ORIGIN", "600,0,10"), ("TEAM", "1"), ("PHYS_NOGRAVITY", "1")), parameters: [player.Slot])]);
        world.SetPlayerObject(player.Slot, target.Index);
        Command(world, boss, "TELEPORTTIME;0;0;.05;.05;.05"); Command(world, boss, "ADDPOINTS;far;point;other;middle");
        // У синтетического игрока нет XMD: LOS невозможен, точки находятся позади его направления +X.
        Run(world, 3); Assert.NotEqual(world.Reference(world.FindAll("far").Single().Index), boss.Brain.VatarPoint);
        Assert.Contains(boss.Brain.VatarPoint, boss.Brain.VatarPoints); Assert.NotEqual(ObjectReference.None, boss.Brain.VatarPoint);
    }
    [Fact]
    public void ClosestPlayerSelectionDropsDestroyedGenerationAndNeutralTeam()
    {
        var (world, boss) = Room(); world.Send(boss.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        CharacterObject Player(int client, string origin, int team)
        {
            var player = world.AddPlayer(client);
            var character = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("player", ("CLASSNAME", "Character"),
                ("ORIGIN", origin), ("TEAM", team.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("PHYS_NOGRAVITY", "1")), parameters: [player.Slot])]);
            world.SetPlayerObject(player.Slot, character.Index); return character;
        }
        var far = Player(0, "600,0,10", 0); var near = Player(1, "100,0,10", 0); _ = Player(2, "-60,0,10", -2);
        world.Simulate(); Assert.Equal(world.Reference(near.Index), boss.Brain.VatarTarget);
        var reference = boss.Brain.VatarTarget; world.Destroy(near.Index); world.Simulate();
        Assert.Equal(-1, world.Resolve(reference)); Assert.Equal(world.Reference(far.Index), boss.Brain.VatarTarget);
        world.Send(far.Index, new ObjectMessage(GameMessages.SetTeam, 1)); world.Simulate(); Assert.Equal(ObjectReference.None, boss.Brain.VatarTarget);
    }
    [Fact]
    public void TeleportPhasesAndIntervalsMatchOriginalDll()
    {
        using var golden = JsonDocument.Parse(typeof(AiVatarTests).Assembly.GetManifestResourceStream("Vatar.json")!);
        foreach (var sample in Fixture.Rows(golden.RootElement, "phases"))
        {
            var step = AiVatarRules.TeleportStep(sample.GetProperty("phase").GetInt32(), sample.GetProperty("wait").GetInt32(),
                sample.GetProperty("recovery").GetInt32(), 7, 9, sample.GetProperty("selected").GetBoolean());
            Assert.Equal(sample.GetProperty("result").GetInt32(), step.Phase);
            Assert.Equal(sample.GetProperty("remaining").GetInt32(), step.Wait);
            Assert.Equal(sample.GetProperty("nextRecovery").GetInt32(), step.Recovery);
        }
        foreach (var sample in Fixture.Rows(golden.RootElement, "intervals"))
        {
            Assert.Equal(sample.GetProperty("result").GetInt32(), AiVatarRules.TeleportInterval(sample.GetProperty("minimum").GetInt32(),
                sample.GetProperty("spread").GetInt32(), sample.GetProperty("fraction").GetDouble()));
        }
    }
    [Fact]
    public void CommandsKeepValidPrefixAppendDuplicatesAndClearBothLists()
    {
        var (world, boss) = Room(); Command(world, boss, "addpoints;point;missing;other");
        Assert.Equal([world.Reference(world.FindAll("point").Single().Index)], boss.Brain.VatarPoints);
        Command(world, boss, "ADDPOINTS;point;other"); Assert.Equal(3, boss.Brain.VatarPoints.Count);
        Command(world, boss, "PLATTFORMPOINTS;other"); Assert.Single(boss.Brain.VatarPlatformPoints);
        Command(world, boss, "CLEARPOINTS"); Assert.Empty(boss.Brain.VatarPoints); Assert.Empty(boss.Brain.VatarPlatformPoints);
    }
    [Fact]
    public void PlatformImpulseRefreshesOneHundredTicks()
    {
        var (world, boss) = Room(); Command(world, boss, "ONPLATTFORM"); Run(world, 99);
        Assert.Equal(1, boss.Brain.VatarPlatformTime); Command(world, boss, "ONPLATTFORM"); Run(world, 100);
        Assert.Equal(0, boss.Brain.VatarPlatformTime);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void TeleportArrivesAfterSeparatePhasesAndPreservesFacingAndAnimationClock(bool effects)
    {
        var (world, boss) = Room(effects); boss.Core.Model0 = 77;
        var rotation = Matrix4x4.CreateRotationZ(.7f); rotation.Translation = world.WorldMatrix(boss.Index).Translation;
        world.Physics.PlaceInWorld(boss.Index, rotation);
        var facing = world.WorldMatrix(boss.Index); var clock = boss.Core.AnimationTick;
        Command(world, boss, "TELEPORTTIME;2;2;.05;.05;.05"); Command(world, boss, "TELEPORTTO;point");
        Run(world, 1); Assert.Equal(1, boss.Brain.VatarPhase); Run(world, 1); Assert.Equal(2, boss.Brain.VatarPhase);
        Run(world, 1); Assert.Equal(2, boss.Brain.VatarPhase); Assert.Equal(effects ? 0 : 77, boss.Core.Model0);
        Run(world, 1); Assert.Equal(3, boss.Brain.VatarPhase); Assert.Equal(77, boss.Core.Model0);
        Close(new(200, 0, 10), world.WorldMatrix(boss.Index).Translation);
        Assert.InRange(MathF.Abs(facing.M11 - world.WorldMatrix(boss.Index).M11), 0, .000001f); Assert.Equal(clock, boss.Core.AnimationTick);
        Run(world, 2); Assert.Equal(4, boss.Brain.VatarPhase); Run(world, 20); Assert.Equal(0, boss.Brain.VatarPhase);
        Assert.Equal(0, boss.Rpg.Attribute("wait").Current);
        if (effects) { foreach (var name in new[] { "vat_teleffstart", "vat_teleffend", "vatar_teltrail" })
            { Assert.Equal(-1, world.FindAll(name).Single().Core.Data3); } }
    }
    [Theory]
    [InlineData("missing")] [InlineData("")]
    public void MissingExplicitDestinationDoesNotStartOrReplaceTeleport(string name)
    {
        var (world, boss) = Room(); Command(world, boss, $"TELEPORTTO;{name}"); Assert.Equal(0, boss.Brain.VatarPhase);
        Command(world, boss, "TELEPORTTO;point"); var point = boss.Brain.VatarPoint;
        Command(world, boss, $"TELEPORTTO;{name}"); Assert.Equal(point, boss.Brain.VatarPoint); Assert.Equal(1, boss.Brain.VatarPhase);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ArrivalRejectsOccupiedOrWallPointAndRestoresModel(bool wall)
    {
        var geometry = wall ? TestBsp.Level(1000, 400, [TestBrush.Box(new(150, -100, 0), new(250, 100, 200), TestBsp.Solid)]) : null;
        var (world, boss) = Room(true, geometry); boss.Core.Model0 = 77;
        var origin = world.WorldMatrix(boss.Index).Translation;
        if (!wall) { world.Create(TestWorld.Node("blocker", ("CLASSNAME", "Character"), ("ORIGIN", "200,0,10"), ("PHYS_NOGRAVITY", "1"))); }
        Command(world, boss, "TELEPORTTIME;2;2;.05;.05;.05"); Command(world, boss, "TELEPORTTO;point"); Run(world, 4);
        Assert.Equal(4, boss.Brain.VatarPhase); Assert.Equal(77, boss.Core.Model0);
        Close(origin, world.WorldMatrix(boss.Index).Translation);
    }
    [Fact]
    public void DestroyedDestinationDoesNotAliasObjectReusingIndex()
    {
        var (world, boss) = Room(true); Command(world, boss, "TELEPORTTIME;2;2;.05;.05;.05");
        var origin = world.WorldMatrix(boss.Index).Translation;
        Command(world, boss, "TELEPORTTO;point"); var original = boss.Brain.VatarPoint; Run(world, 3);
        world.Destroy(original.Index); world.Create(Point("replacement", "300,0,10")); Run(world, 1);
        Assert.Equal(4, boss.Brain.VatarPhase); Close(origin, world.WorldMatrix(boss.Index).Translation);
    }
    [Fact]
    public void HoldAndSpawnResetListsTimersAndHiddenModel()
    {
        var (world, boss) = Room(true); boss.Core.Model0 = 77;
        Command(world, boss, "ADDPOINTS;point"); Command(world, boss, "ONPLATTFORM");
        Command(world, boss, "TELEPORTTIME;2;2;.05;.05;.05"); Command(world, boss, "TELEPORTTO;point"); Run(world, 3);
        Assert.Equal(0, boss.Core.Model0); boss.Brain.SetBehaviour(AiBehaviourKind.Hold);
        Assert.Equal(77, boss.Core.Model0); Assert.Empty(boss.Brain.VatarPoints); Assert.Equal(0, boss.Brain.VatarPhase);
        foreach (var name in new[] { "vat_teleffstart", "vat_teleffend", "vatar_teltrail" })
        { Assert.Equal(-1, world.FindAll(name).Single().Core.Data3); }
        Assert.Equal(0, world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 120, Data: "TELEPORTTO;point")));
        Assert.Equal(1, world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 77)));
        Command(world, boss, "ADDPOINTS;point"); Command(world, boss, "ONPLATTFORM"); boss.Brain.Spawn();
        Assert.Empty(boss.Brain.VatarPoints); Assert.Equal(0, boss.Brain.VatarPlatformTime); Assert.Equal(0, boss.Brain.VatarInterval);
    }
    [Fact]
    public void PauseStopsPhaseAndResumeContinuesIt()
    {
        var (world, boss) = Room(); Command(world, boss, "TELEPORTTO;point"); Run(world, 2);
        world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 2)); var wait = boss.Brain.VatarWait; Run(world, 5);
        Assert.Equal(wait, boss.Brain.VatarWait); world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 0)); Run(world, 1);
        Assert.Equal(wait - 1, boss.Brain.VatarWait);
    }
    [Fact]
    public void BehaviourMessageCommandUsesTheSameHandler()
    {
        var (world, boss) = Room(); Assert.Equal(1, world.Send(boss.Index, new ObjectMessage(0x6400, Data: "ADDPOINTS;point")));
        Assert.Single(boss.Brain.VatarPoints); Assert.Equal(0, world.Send(boss.Index, new ObjectMessage(0x6400, Data: "unknown")));
    }
    [Fact]
    public void ArrivalSendsImpulseToDestinationPath()
    {
        var (world, boss) = Room(); var point = world.FindAll("point").Single();
        // Путь начинает сообщение на ближайшем обновлении после импульса прибытия.
        Assert.IsType<EnginePathObject>(point);
        Command(world, boss, "TELEPORTTIME;2;2;.05;.05;.05"); Command(world, boss, "TELEPORTTO;point"); Run(world, 4);
        Assert.True(((EnginePathObject)point).IsRunning);
    }
    [Fact]
    public void DeathDuringTravelRestoresModelAndStopsEffects()
    {
        var (world, boss) = Room(true); boss.Core.Model0 = 77;
        Command(world, boss, "TELEPORTTIME;2;2;.05;.05;.05"); Command(world, boss, "TELEPORTTO;point"); Run(world, 3);
        Assert.Equal(0, boss.Core.Model0); boss.Brain.Died(); Assert.Equal(77, boss.Core.Model0);
        foreach (var name in new[] { "vat_teleffstart", "vat_teleffend", "vatar_teltrail" })
        { Assert.Equal(-1, world.FindAll(name).Single().Core.Data3); }
    }
    [Fact]
    public void RecoveryDoesNotBypassOrdinaryRpgWait()
    {
        var (world, boss) = Room(); Command(world, boss, "TELEPORTTIME;2;2;.05;.05;.05");
        Command(world, boss, "TELEPORTTO;point"); Run(world, 6); Assert.Equal(4, boss.Brain.VatarPhase);
        boss.Rpg.Attribute("wait").Current = 10; world.Simulate(); Assert.Equal(9, boss.Rpg.Attribute("wait").Current);
    }
    private static RegistryNode Point(string name, string origin) => TestWorld.Node(name, ("CLASSNAME", "Engine_Path"), ("TARGETNAME", name), ("ORIGIN", origin));
    private static (ServerWorld World, CharacterObject Boss) Room(bool effects = false, Reclave.Formats.Worlds.World? geometry = null)
    {
        var nodes = new List<RegistryNode> { Point("point", "200,0,10"), Point("other", "300,0,10"),
            TestWorld.Node("boss", ("CLASSNAME", "Character"), ("TARGETNAME", "boss"), ("AI_TYPE", "Vatar"), ("AI_BEHAVIOUR", "Vatar"),
                ("ORIGIN", "0,0,10"), ("AI_ACTIVATED", "1"), ("AI_SIGHT", "0"), ("AI_HEARING", "0"), ("PHYS_NOGRAVITY", "1")) };
        if (effects) { foreach (var name in new[] { "vat_teleffstart", "vat_teleffend", "vatar_teltrail" })
            { nodes.Add(TestWorld.Node(name, ("CLASSNAME", "Model"), ("TARGETNAME", name), ("ORIGIN", "0,0,10"))); } }
        var world = PhysicsTests.RoomOf(geometry ?? TestBsp.RoomWorld(1000, 400), "GameCampaign", [.. nodes]); world.Simulate();
        return (world, Assert.IsType<CharacterObject>(world.FindAll("boss").Single()));
    }
    private static void Command(ServerWorld world, CharacterObject boss, string text) => Assert.Equal(1,
        world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 120, Data: text)));
    private static void Run(ServerWorld world, int ticks) { for (var i = 0; i < ticks; i++) { world.Simulate(); } }
    private static void Close(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < .001f, $"{expected} != {actual}");
}
