using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Reclave.Protocol;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>Подбор через настоящее касание физики, без прямой отправки GroundPickup.</summary>
[Collection(UdpCollection.Name)]
public class PickupTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PhysicalWeaponExchangeClearsTheOldModelForBothClients(bool udp)
    {
        var weapon = TestWorld.Node("weapon_test", ("RPGCLASS", "melee"), ("ITEMTYPE", "0"), ("MODEL", @"test\weapon"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([weapon]));
        files.AddWorld("Physics.xw", TestBsp.Level(100, 200, []));
        using var harness = new Harness(2, level: [], files: files, world: "Physics", udp: udp);
        harness.Load();
        var actor = Character(harness.World, new Vector3(-40, 0, 3));
        var unarmed = new RpgUnarmed("unarmed", "unarmed");
        Assert.True(actor.Rpg.GiveItem(unarmed).Accepted);
        var index = harness.World.Create(TestWorld.Node("weapon", ("CLASSNAME", "Item"),
            ("RPGOBJECT", "weapon_test"), ("FLAGS", "nofall"), ("ORIGIN", "0,0,16")));
        var ground = Assert.IsType<ItemObject>(harness.World[index]);
        Assert.NotEqual(0, ground.Core.Model0);
        harness.Frame();
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World[index] is { Core.Model0: > 0 })));

        WalkThrough(harness.World, actor, new Vector3(0, 0, 3));
        harness.World.DeliverPosted();
        Assert.Contains(actor.Rpg.Inventories[0].Items, item => item.Name == "weapon_test");
        Assert.Same(unarmed, ground.Item);
        Assert.Equal(0, ground.Core.Model0);
        harness.Frame();
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World[index] is { Core.Model0: 0 })));
    }

    [Theory]
    [InlineData("0x110;rec;7;picked")]
    [InlineData("0x4000;rec;7;picked")]
    public void PrefabPickupMessageOnlyReachesItsLocalReceiverThroughPhysicalContact(string message)
    {
        var files = Files();
        files.AddWorld(@"Prefab\Coin.xw", TestBsp.RoomWorld(
            [("CLASSNAME", "WORLDSPAWN")],
            [("CLASSNAME", "PickupReceiver"), ("TARGETNAME", "rec")],
            [("CLASSNAME", "Item"), ("TARGETNAME", "coin"), ("RPGOBJECT", "coin_test"),
             ("FLAGS", "nofall"), ("ORIGIN", "0,0,16"), ("MSG_ONPICKUP", message)]));
        var classes = TestWorld.ServerClasses(); classes.Register("PickupReceiver", static () => new PickupReceiver());
        var world = new ServerWorld(classes, files, new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0"))]);
        var global = Assert.IsType<PickupReceiver>(world[world.Create(TestWorld.Node("global", ("CLASSNAME", "PickupReceiver"), ("TARGETNAME", "rec")))]);
        world.SpawnWorld(@"Prefab\Coin", Matrix4x4.CreateTranslation(-30, 0, 0), "FIRST_");
        world.SpawnWorld(@"Prefab\Coin", Matrix4x4.CreateTranslation(30, 0, 0), "SECOND_");
        var first = Assert.IsType<PickupReceiver>(world.FindAll("FIRST_rec").Single());
        var second = Assert.IsType<PickupReceiver>(world.FindAll("SECOND_rec").Single());
        var actor = Character(world, new Vector3(-70, 0, 3));
        Assert.Empty(world.NamePrefix);
        foreach (var x in new[] { -30, 30 })
        {
            WalkThrough(world, actor, new Vector3(x, 0, 3));
            world.DeliverPosted();
        }
        Assert.Equal(14, actor.Coins); Assert.Empty(world.Objects.OfType<ItemObject>());
        Assert.Empty(global.Messages);
        foreach (var receiver in new[] { first, second })
        {
            var sent = Assert.Single(receiver.Messages);
            Assert.Equal(7, sent.Param0); Assert.Equal("picked", sent.Data);
            Assert.Equal(actor.Index, message.StartsWith("0x110", StringComparison.Ordinal) ? sent.Sender : sent.Param1);
        }
    }

    private sealed class PickupReceiver : ServerObject
    {
        public List<ObjectMessage> Messages { get; } = [];
        protected override int OnMessage(in ObjectMessage message)
        {
            if (message.Code is ObjectMessages.Impulse or 0x4000) { Messages.Add(message); return 1; }
            return base.OnMessage(message);
        }
    }

    [Theory]
    [InlineData("coin_test")]
    [InlineData("potion_test")]
    public void NpcTreasureStaysAtDeathPositionAboveASlope(string name)
    {
        var files = Files();
        files.AddWorld("Physics.xw", TestBsp.Level(100, 200,
            [TestBrush.Ramp(-80, 80, -80, 80, 0, 40)]));
        var world = new ServerWorld(TestWorld.ServerClasses(), files,
            new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0"))]);
        var npc = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("npc",
            ("CLASSNAME", "Character"), ("ORIGIN", "0,0,23"), ("DROPITEM", name)))]);
        var at = npc.Core.Position + new Vector3(0, 0, 16);
        npc.Die(-1, DamageType.None);
        var item = Assert.Single(world.Objects.OfType<ItemObject>());
        Assert.Equal(at, item.Core.Position);
        for (var tick = 0; tick < 200; tick++)
        {
            world.Simulate();
            Assert.Equal(at, item.Core.Position);
            Assert.Equal(Vector3.Zero, item.Core.Velocity);
        }

        var actor = Character(world, new Vector3(-40, 0, 63));
        WalkThrough(world, actor, at - new Vector3(0, 0, 16));
        world.DeliverPosted();
        Assert.Null(world[item.Index]);
        if (name == "coin_test") Assert.Equal(7, actor.Coins);
        else Assert.Equal(1, Assert.IsType<RpgPotion>(actor.Rpg.FindItem(0x106)).NumItems);
    }

    [Theory]
    [InlineData("coin_test", false)]
    [InlineData("potion_test", false)]
    [InlineData("coin_test", true)]
    [InlineData("potion_test", true)]
    public void BothClientsSeeNpcTreasureStayAtItsSpawnPosition(string name, bool udp)
    {
        using var harness = new Harness(2, level: [], files: Files(), world: "Physics", udp: udp);
        harness.Load();
        var npc = Assert.IsType<CharacterObject>(harness.World[harness.World.Create(TestWorld.Node("npc",
            ("CLASSNAME", "Character"), ("ORIGIN", "0,0,50"), ("DROPITEM", name)))]);
        npc.Die(-1, DamageType.None);
        var item = Assert.Single(harness.World.Objects.OfType<ItemObject>());
        var at = item.Core.Position;
        harness.Frame();
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World[item.Index]?.Core.Position == at)));
        for (var tick = 0; tick < 200; tick++)
        {
            harness.Frame();
            Assert.Equal(at, item.Core.Position);
        }

        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World[item.Index]?.Core.Position == at)));
    }

    [Theory]
    [InlineData("coin_test")]
    [InlineData("potion_test")]
    public void PlayerPicksUpTreasureDroppedByADeadNpc(string name)
    {
        var world = World();
        var actor = Character(world, new Vector3(-40, 0, 3));
        var keys = TestWorld.Node("npc", ("CLASSNAME", "Character"), ("ORIGIN", "0,0,3"),
            ("DROPITEM", name));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_HEALTH", "10"));
        rpg.Value = "char";
        keys.Add(rpg);
        var npc = Assert.IsType<CharacterObject>(world[world.Create(keys)]);
        world.Send(npc.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(20, DamageType.None)));
        var item = Assert.Single(world.Objects.OfType<ItemObject>());
        var index = item.Index;
        // 1014FC80: добыча шлёт 0x2002 с задержкой 0 — касание сразу забирает её.
        WalkThrough(world, actor, world.WorldMatrix(index).Translation - new Vector3(0, 0, 16));
        world.DeliverPosted();
        Assert.Null(world[index]);
        if (name == "coin_test") Assert.Equal(7, actor.Coins);
        else Assert.Equal(1, Assert.IsType<RpgPotion>(actor.Rpg.FindItem(0x106)).NumItems);
    }

    [Fact]
    public void NpcCannotTakeLevelTreasure()
    {
        var world = World();
        var npc = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("npc",
            ("CLASSNAME", "Character"), ("PHYS_WIDTH", "13"), ("ORIGIN", "-40,0,3")))]);
        world.Physics.PlaceAt(npc.Index, new Vector3(-40, 0, 3));
        var item = Coin(world, true);
        WalkThrough(world, npc, new Vector3(0, 0, 3));
        world.DeliverPosted();
        world.Simulate();
        Assert.NotNull(world[item]);
        Assert.Equal(0, npc.Coins);
    }

    [Fact]
    public void PickedUpPotionsStackAndHealThroughFWithoutConsumptionAtFullHealth()
    {
        var world = World();
        var actor = Character(world, new Vector3(-40, 0, 3));
        var first = Potion(world);
        WalkThrough(world, actor, new Vector3(0, 0, 3));
        world.DeliverPosted();
        Assert.Null(world[first]);
        var second = Potion(world);
        world.Simulate();
        Assert.Null(world[second]);
        var potion = Assert.IsType<RpgPotion>(actor.Rpg.FindItem(0x106));
        Assert.Equal(2, potion.NumItems);

        var use = new ControlRecord(ControlType.ActivateItem, "0x106"u8);
        Assert.True(actor.ProcessControl(use));
        Assert.Equal(2, potion.NumItems);
        actor.Rpg.Attribute("wait").Current = 0;
        actor.Rpg.Attribute("health").Current = 20;
        Assert.True(actor.ProcessControl(use));
        Assert.Equal(50, actor.Rpg.Attribute("health").Current);
        Assert.Equal(50, actor.State.Health);
        Assert.Equal(1, potion.NumItems);
        // The second one waits for the first to be drunk (ReviewV12 H12-1).
        Assert.True(actor.ProcessControl(use));
        Assert.Equal(50, actor.Rpg.Attribute("health").Current);
        Assert.Equal(1, potion.NumItems);
        for (var tick = 0; tick < 100 && potion.NumItems > 0; tick++) { world.Simulate(); }
        Assert.Equal(80, actor.Rpg.Attribute("health").Current);
        Assert.Equal(80, actor.State.Health);
        Assert.Null(actor.Rpg.FindItem(0x106));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WalkingThroughCoinDoesNotBlockAndPicksItUp(bool noFall)
    {
        var world = World();
        var actor = Character(world, new Vector3(-40, 0, 3));
        var item = Coin(world, noFall);

        WalkThrough(world, actor, new Vector3(0, 0, 3));
        world.DeliverPosted();

        Assert.Null(world[item]);
        Assert.Equal(7, actor.Coins);
        Assert.Equal(0, actor.State.PickupDialogue);
        Assert.Equal(-1, actor.State.PickupLine);
        WalkThrough(world, actor, new Vector3(40, 0, 3));
    }

    [Fact]
    public void GoldWithoutPickupMessageDoesNotReplayAnEarlierKeyNotification()
    {
        var dialogue = new RegistryNode("dialogue", "");
        var line = TestWorld.Node("3", ("TEXT", "Picked up spiral key"), ("SUBTITLEDURATION", "4"));
        dialogue.Add(line);
        using var play = GamePlay.With([], files => files.AddDialogue("dm04",
            Reclave.Formats.Sounds.Dialogue.Merge("dm04", ["dm04"], [dialogue])));
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("key", ("RPGCLASS", "pickup"), ("ITEMTYPE", "0x121"), ("PICKUPMSG", "dm04:3")),
            TestWorld.Node("gold", ("RPGCLASS", "coin"), ("ITEMTYPE", "0x301"), ("NUMCOIN", "7"), ("FLAGS", "autoactivate"))
        ]));
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        Assert.Equal(1, play.Server.Send(actor.Index, new ObjectMessage(GameMessages.GroundPickup,
            Data: Assert.IsType<RpgPickup>(factory.Create("key")))));
        play.Frame();
        Assert.Equal("Picked up spiral key", SubtitlePresentation.Select(play.Client, actor.Core.Position)?.Item.Text);
        Assert.Equal(1, play.Server.Send(actor.Index, new ObjectMessage(GameMessages.GroundPickup,
            Data: Assert.IsType<RpgCoin>(factory.Create("gold")))));
        play.Frame();
        Assert.Equal(7, actor.Coins);
        Assert.Null(SubtitlePresentation.Select(play.Client, actor.Core.Position));
    }

    [Theory]
    [InlineData("item")]
    [InlineData("coin")]
    [InlineData("potion")]
    [InlineData("shield")]
    public void ItemWithoutExplicitPickupMessageHasNoQuestKeyCaption(string className)
    {
        var factory = new RpgFactory(TemplateLibrary.FromNodes([TestWorld.Node("test", ("RPGCLASS", className))]));
        Assert.Empty(Assert.IsAssignableFrom<RpgItem>(factory.Create("test")).PickupMessage);
    }

    [Fact]
    public void PhysicalCoinKeepsAnExplicitNotificationFromItsPickupScript()
    {
        var world = World();
        var actor = Character(world, new Vector3(-40, 0, 3));
        var item = Coin(world, true);
        Assert.True(ServerWorld.EvalKey(world[item]!, new RegistryNode("MSG_ONPICKUP", "0x136;$activator;7;pickup:9")));
        WalkThrough(world, actor, new Vector3(0, 0, 3));
        world.DeliverPosted();
        Assert.Equal(7, actor.Coins);
        Assert.Equal("DLG:pickup", world.Resources.NameOf(actor.State.PickupDialogue), ignoreCase: true);
        Assert.Equal(9, actor.State.PickupLine);
        Assert.Equal(7, actor.State.PickupParameter);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StationaryCharacterPicksUpAnOverlappingCoin(bool noFall)
    {
        var world = World();
        var actor = Character(world, new Vector3(0, 0, 3));
        var item = Coin(world, noFall);

        world.Simulate();

        Assert.Null(world[item]);
        Assert.Equal(7, actor.Coins);
    }

    [Theory]
    [InlineData(false, 15f)]
    [InlineData(true, 16f)]
    public void GroundCoinKeepsItsPlacedHeightInsteadOfFallingToTheFloor(bool noFall, float expectedZ)
    {
        var world = World();
        var item = Coin(world, noFall);
        for (var tick = 0; tick < 50; tick++)
        {
            world.Simulate();
            Assert.Equal(expectedZ, world[item]!.Core.Position.Z, 3);
        }
    }

    [Fact]
    public void ContactNotificationsRespectExchangeDelay()
    {
        var world = World();
        var actor = Character(world, new Vector3(-40, 0, 3));
        var item = Coin(world, true);
        world.Send(item, new ObjectMessage(Reclave.Game.GameMessages.GroundExchange, 3,
            Data: ((ItemObject)world[item]!).Item));

        WalkThrough(world, actor, new Vector3(0, 0, 3));
        world.DeliverPosted();
        Assert.NotNull(world[item]);
        Assert.Equal(0, actor.Coins);
        for (var tick = 0; tick < 3; tick++) world.Simulate();
        Assert.NotNull(world[item]);
        world.Simulate();
        Assert.Null(world[item]);
        Assert.Equal(7, actor.Coins);
    }

    [Theory]
    [InlineData(false, "coin01")]
    [InlineData(true, "coin01")]
    [InlineData(false, "coin02")]
    [InlineData(true, "coin02")]
    public void BothClientsHearOnePickupAndOnlyOneCharacterGetsTheCoin(bool udp, string pickupSound)
    {
        using var harness = new Harness(2, level: [], files: Files(pickupSound), world: "Physics", udp: udp);
        var outputs = harness.Clients.Select(_ => new PickupSoundRecorder()).ToArray();
        for (var i = 0; i < outputs.Length; i++) harness.Clients[i].World.Sound = outputs[i];
        harness.Load();
        var actors = new[]
        {
            Character(harness.World, new Vector3(-40, -15, 3)),
            Character(harness.World, new Vector3(-40, 15, 3)),
        };
        var item = Coin(harness.World, true);
        harness.Frame();
        Assert.True(harness.WaitFor(() => harness.Clients.All(client => client.World[item] is { Core.Model1: > 0 })));
        foreach (var client in harness.Clients)
        { Assert.Equal("CTM:Glimmer2", client.World.Resources.NameOf(client.World[item]!.Core.Model1)); }
        foreach (var actor in actors)
        {
            WalkThrough(harness.World, actor, new Vector3(0, actor.Core.Position.Y, 3));
        }

        harness.World.DeliverPosted();
        Assert.Equal(7, actors.Sum(actor => actor.Coins));
        var sound = Assert.Single(harness.World.Sounds, s => s.Sound == harness.World.SoundNumber(pickupSound));
        Assert.Equal(actors.Single(actor => actor.Coins == 7).Core.Position, sound.Position);
        harness.Frame();
        Assert.True(harness.WaitFor(() => harness.Clients.All(client => client.World[item] is null)
            && outputs.All(output => output.Played.Any(s => s.Sound == sound.Sound))));
        harness.World.DeliverPosted();
        Assert.Equal(7, actors.Sum(actor => actor.Coins));
        harness.Frame(3);
        Assert.All(outputs, output => Assert.Equal(SoundEvent.FromRecord(sound.ToRecord()),
            Assert.Single(output.Played, s => s.Sound == sound.Sound)));
    }

    [Theory]
    [InlineData("", "EQ_MISC7")]
    [InlineData("eq_misc5", "eq_misc5")]
    public void InventoryPickupPlaysItsSoundPickupKeyOrTheDefault(string configured, string expected)
    {
        var world = World(configured);
        var actor = Character(world, new Vector3(-40, 0, 3));
        var item = Potion(world);
        WalkThrough(world, actor, new Vector3(0, 0, 3));
        world.DeliverPosted();
        Assert.Null(world[item]);
        var sound = Assert.Single(world.Sounds, s => s.Sound == world.SoundNumber(expected));
        Assert.Equal(actor.Core.Position, sound.Position);
    }

    private sealed class PickupSoundRecorder : ISoundOutput
    {
        public List<SoundEvent> Played { get; } = [];
        public void Play(in SoundEvent sound) => Played.Add(sound);
        public void PlayOwn(string sound, Vector3 position) { }
        public void Speak(int index, int sound, Vector3 position) { }
        public void Loop(int index, int slot, int sound, Vector3 position) { }
    }

    private static ResourceManager Files(string pickupSound = "", string potionSound = "")
    {
        var coin = TestWorld.Node("coin_test", ("RPGCLASS", "coin"), ("ITEMTYPE", "0x301"),
            ("FLAGS", "autoactivate"), ("NUMCOIN", "7"), ("SOUND_CAST", pickupSound));
        var potionKeys = new List<(string Key, string Value)>
        {
            ("RPGCLASS", "potion"),
            ("ITEMTYPE", "0x106"),
            ("FLAGS", "forceselected+consume"),
            ("NUMITEMS", "1"),
            ("POTION_HEALTH", "30"),
        };
        if (potionSound.Length > 0)
        {
            potionKeys.Add(("SOUND_PICKUP", potionSound));
        }

        var potion = TestWorld.Node("potion_test", [.. potionKeys]);
        var files = TestWorld.Files(TemplateLibrary.FromNodes([coin, potion]));
        files.AddWorld("Physics.xw", TestBsp.Level(100, 200, []));
        return files;
    }

    private static ServerWorld World(string potionSound = "")
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), Files(potionSound: potionSound),
            new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0"))]);
        return world;
    }

    private static CharacterObject Character(ServerWorld world, Vector3 at)
    {
        var player = world.AddPlayer(-1);
        var node = TestWorld.Node("character", ("CLASSNAME", "Character"), ("PHYS_WIDTH", "13"),
            ("AI_ACTIVATED", "1"), ("ORIGIN", FormattableString.Invariant($"{at.X},{at.Y},{at.Z}")));
        var actor = Assert.IsType<CharacterObject>(world[world.Create(node, parameters: [player.Slot])]);
        world.SetPlayerObject(player.Slot, actor.Index);
        world.Physics.PlaceAt(actor.Index, at);
        Assert.Equal(at, actor.Core.Position);
        return actor;
    }

    private static int Coin(ServerWorld world, bool noFall) => world.Create(TestWorld.Node("coin",
        ("CLASSNAME", "Item"), ("RPGOBJECT", "coin_test"), ("FLAGS", noFall ? "rotate+nofall" : "rotate"),
        ("PHYSPRIM0", "box,8,8,8,0,0,0,0,trigger+pickup,0"), ("ORIGIN", "0,0,16")));

    private static int Potion(ServerWorld world) => world.Create(TestWorld.Node("potion",
        ("CLASSNAME", "Item"), ("RPGOBJECT", "potion_test"), ("FLAGS", "rotate+nofall"),
        ("PHYSPRIM0", "box,8,8,8,0,0,9,offset,trigger+pickup,0"), ("ORIGIN", "0,0,7")));

    private static void WalkThrough(ServerWorld world, CharacterObject actor, Vector3 to)
    {
        var info = CollisionInfo.Create();
        Assert.True(world.Physics.MovePosition(-1, actor.Index, actor.Core.LocalMatrix,
            Matrix4x4.CreateTranslation(to), true, ref info), $"Предмет заблокировал движение: {info.Object}");
        Assert.Equal(to, actor.Core.Position);
    }
}
