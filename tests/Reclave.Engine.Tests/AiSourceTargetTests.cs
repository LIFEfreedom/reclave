using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Tests;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(UdpCollection.Name)]
public sealed class AiSourceTargetTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InjuryReleasesOnlyItsOwnCoinActorAcrossBothTransports(bool udp)
    {
        var first = Actor("pickcoin_e1", "AI_EVENT_ON_INJURED", "0x110;pickcoin_e1_s;1;");
        var second = Actor("pickcoin_e1b", "AI_EVENT_ON_INJURED", "0x110;pickcoin_e1_sb;1;", 100);
        var firstPath = CoinPath("pickcoin_e1", "0");
        var secondPath = CoinPath("pickcoin_e1b", "100");
        using var game = new Harness(2, level: [first, firstPath, second, secondPath],
            files: Files("Outland_Wastes"), world: "Outland_Wastes", udp: udp);
        game.Load(); game.Frame();
        var a = Assert.IsType<CharacterObject>(game.World.FindAll("pickcoin_e1").Single());
        var b = Assert.IsType<CharacterObject>(game.World.FindAll("pickcoin_e1b").Single());
        var pathA = Assert.IsType<EnginePathObject>(game.World.FindAll("pickcoin_e1_s").Single());
        var pathB = Assert.IsType<EnginePathObject>(game.World.FindAll("pickcoin_e1_sb").Single());
        Assert.Equal(1, a.Brain.ScriptOrders[1]); Assert.Equal(1, b.Brain.ScriptOrders[1]);
        Assert.True(!pathA.IsRunning && !pathB.IsRunning,
            $"До урона: пути={pathA.IsRunning}/{pathB.IsRunning}, здоровье={a.State.Health}/{b.State.Health}, такт={game.World.Tick}");
        Hit(b);
        Assert.False(pathA.IsRunning); Assert.True(pathB.IsRunning);
        game.Frame(2);
        Assert.Equal(1, a.Brain.ScriptOrders[1]); Assert.Equal(0, b.Brain.ScriptOrders[1]);
        Hit(a); game.Frame(2);
        Assert.True(pathA.IsRunning); Assert.Equal(0, a.Brain.ScriptOrders[1]);
        Assert.Equal("pickcoin_e1_s", secondPath.GetValue("TARGETNAME"));
        Assert.True(game.WaitFor(() => game.Clients.All(c => c.World[pathB.Index] is { } copy
            && (copy.Core.Flags & AttachFlags.Running) != 0)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OgreDeathEnablesOnlyTheFirstWaitingDoorTrigger(bool udp)
    {
        var source = Actor("HiddenOgre3", "AI_EVENT_ON_DIE", "0x100b;HidnDoor4Trg;0;");
        var first = DoorTrigger("HiddnDoor4Trg");
        var second = DoorTrigger("HiddnDoor4Trg2");
        using var game = new Harness(2, level: [source, first, second], files: Files("Ark_Moor_L"), world: "Ark_Moor_L", udp: udp);
        game.Load(); game.Frame();
        var ogre = Assert.IsType<CharacterObject>(game.World.FindAll("HiddenOgre3").Single());
        var trigger = Assert.IsType<TriggerExtObject>(game.World.FindAll("HiddnDoor4Trg").Single());
        var other = Assert.IsType<TriggerExtObject>(game.World.FindAll("HiddnDoor4Trg2").Single());
        Assert.True((trigger.Flags & TriggerExtFlags.Waitspawn) != 0);
        game.World.Send(ogre.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(10000, DamageType.None)));
        Assert.True(ogre.IsDead);
        Assert.True((trigger.Flags & TriggerExtFlags.Waitspawn) == 0);
        Assert.True((other.Flags & TriggerExtFlags.Waitspawn) != 0);
        Assert.Equal("0x100b;HidnDoor4Trg;0;", source.GetValue("AI_EVENT_ON_DIE"));
    }

    [Fact]
    public void LichInjuryStartsItsAuthoredTimerAndKeepsEventOrder()
    {
        var source = Actor("InHoLichFlyer3", "AI_EVENT_ON_INJURED", "0x110;InHoLichFlyer3ws;1;");
        source.Add(new RegistryNode("AI_EVENT_ON_INJURED1", "0x110;after;1;"));
        var timer = TestWorld.Node("timer", ("CLASSNAME", "engine_path"), ("TARGETNAME", "InHoLichFlyer3w"),
            ("TIMEDMESSAGE0", "7;0x111;InHoLichFlyer3;24;"));
        var after = TestWorld.Node("after", ("CLASSNAME", "engine_path"), ("TARGETNAME", "after"));
        var world = new ServerWorld(TestWorld.ServerClasses(), Files("Ark_Moor_L"), new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld("Ark_Moor_L", [source, timer, after]); world.Simulate();
        var actor = Assert.IsType<CharacterObject>(world.FindAll("InHoLichFlyer3").Single());
        var path = Assert.IsType<EnginePathObject>(world.FindAll("InHoLichFlyer3w").Single());
        Assert.Empty(world.FindAll("InHoLichFlyer3ws")); Assert.False(path.IsRunning);
        Assert.Equal("0x110;InHoLichFlyer3w;1;", actor.Ai.Text("AI_EVENT_ON_INJURED"));
        Hit(actor);
        Assert.True(path.IsRunning);
        Assert.True(Assert.IsType<EnginePathObject>(world.FindAll("after").Single()).IsRunning);
        Assert.Equal("0x110;InHoLichFlyer3ws;1;", source.GetValue("AI_EVENT_ON_INJURED"));
    }

    [Theory]
    [InlineData("Other", "InHoLichFlyer3", "0x110;InHoLichFlyer3ws;1;")]
    [InlineData("Ark_Moor_L", "Other", "0x110;InHoLichFlyer3ws;1;")]
    [InlineData("Ark_Moor_L", "InHoLichFlyer3", "0x110;InHoLichFlyer3ws;2;")]
    public void OtherWorldActorOrAuthoredCommandIsNotRepaired(string name, string actorName, string message)
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), Files(name), new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld(name, [Actor(actorName, "AI_EVENT_ON_INJURED", message)]);
        var actor = Assert.IsType<CharacterObject>(world.FindAll(actorName).Single());
        Assert.Equal(message, actor.Ai.Text("AI_EVENT_ON_INJURED"));
        Assert.Equal(message, actor.Ai.Records.Single(r => r.Key == "AI_EVENT_ON_INJURED").Value);
    }

    [Theory]
    [InlineData("Other", "pickcoin_e1b", "1")]
    [InlineData("Outland_Wastes", "pickcoin_e1", "1")]
    [InlineData("Outland_Wastes", "pickcoin_e1b", "2")]
    public void OtherWorldBranchOrTimelineIsNotRenamed(string worldName, string actor, string weapon)
    {
        var source = CoinPath(actor, "0");
        source.SetValue("TIMEDMESSAGE1", $"0;0x111;{actor};24;{weapon}");
        var world = new ServerWorld(TestWorld.ServerClasses(), Files(worldName), new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld(worldName, [source]);
        Assert.Single(world.FindAll("pickcoin_e1_s")); Assert.Empty(world.FindAll("pickcoin_e1_sb"));
    }

    private static Reclave.Engine.ResourceManager Files(string name)
    {
        var files = TestWorld.Files(); files.AddWorld(name + ".xw", TestBsp.Level(1000, 300, [])); return files;
    }

    private static RegistryNode Actor(string name, string key, string value, int x = 0) => TestWorld.Node(name,
        ("CLASSNAME", "Character"), (key, value), ("TARGETNAME", name), ("ORIGIN", $"{x},0,80"),
        ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Hold"),
        ("AI_PERSONALITY", "Passive"), ("AI_IMPULSE0", "2"));

    private static RegistryNode CoinPath(string actor, string x) => TestWorld.Node("path",
        ("CLASSNAME", "engine_path"), ("TARGETNAME", "pickcoin_e1_s"), ("ORIGIN", x + ",100,80"),
        ("TIMEDMESSAGE0", $"0;0x111;{actor};0;"), ("TIMEDMESSAGE1", $"0;0x111;{actor};24;1"));

    private static RegistryNode DoorTrigger(string name) => TestWorld.Node(name,
        ("CLASSNAME", "trigger_ext"), ("TARGETNAME", name), ("TRIGGERFLAGS", "Impulse+WaitSpawn"));

    private static void Hit(CharacterObject actor) => actor.World.Send(actor.Index,
        new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(1, DamageType.None)));
}
