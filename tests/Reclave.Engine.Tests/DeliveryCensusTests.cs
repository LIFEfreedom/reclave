using System.Numerics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Server;
using Reclave.Game;
using Reclave.Engine;
using Reclave.Diagnostics;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class DeliveryCensusTests
{
    [Theory]
    [InlineData("Player")]
    [InlineData(null)]
    public void RemaindersKeepSpeakerAndImplicitUseSourceButDoNotCountExplicitUse(string? mask)
    {
        var registry = new ServerClassRegistry(); GameServerClasses.Register(registry);
        var census = new DeliveryCensus();
        var speaker = TestWorld.Node("narr", ("CLASSNAME", "RPG"), ("TARGETNAME", "narr"), ("DIALOGUE", "LM04"));
        census.Add("map", new SpawnedObject(speaker, Matrix4x4.Identity), registry, 4, 0);
        var trigger = TestWorld.Node("lock", ("CLASSNAME", "TRIGGER_EXT"), ("USE_RPGOBJECT", "key"),
            ("MESSAGE_INSTANT0", "0x100C;narr;2"));
        if (mask is not null) { trigger.SetValue("INTERSECTIONFLAGS", mask); }
        census.Add("map", new SpawnedObject(trigger, Matrix4x4.Identity), registry, 5, 0);
        trigger.SetValue("INTERSECTIONFLAGS", "Use");
        census.Add("map", new SpawnedObject(trigger, Matrix4x4.Identity), registry, 6, 0);
        Assert.Empty(census.BaseObjects);
        Assert.Equal("4.0", Assert.Single(census.Speakers).Key);
        Assert.Equal("LM04", census.Speakers[0].Dialogue);
        var use = Assert.Single(census.ImplicitUses);
        Assert.Equal("5.0", use.Key); Assert.Equal("key", use.Item);
        Assert.Equal(mask ?? "Character", use.IntersectionFlags);
        Assert.Equal("/MESSAGE_INSTANT0=0x100C;narr;2", Assert.Single(use.Messages));
    }

    [Fact]
    public void PrefabExitUsesMainEntityOverrideAndKeepsItsSourceIdentity()
    {
        var files = new ResourceManager("", TemplateLibrary.FromNodes([]));
        files.AddWorld("prefab", TestBsp.RoomWorld([("CLASSNAME", "worldspawn"), ("MESSAGE", "0x128;$game;0")], [("CLASSNAME", "trigger_changeworld"),
            ("TARGETNAME", "exit"), ("MESSAGE", "0x128;$game;0")]));
        var registry = new ServerClassRegistry(); GameServerClasses.Register(registry);
        var census = new DeliveryCensus();
        var parent = TestWorld.Node("prefab", ("CLASSNAME", "prefab"), ("PREFAB", "prefab"),
            ("MAINENTITY", "exit"), ("MAINENTITY_MESSAGE", "0x128;$game;1"));
        census.AddPrefab("mission", new(parent, Matrix4x4.Identity), registry, files, "7.0");
        Assert.Equal(1, census.PrefabInstances);
        Assert.Equal("7.0@prefab/2.0", Assert.Single(census.BaseObjects).Key);
        Assert.Equal(2, census.Exits.Count);
        Assert.Equal("победа", census.Exits[1].Kind);
    }

    [Fact]
    public void PlayerCutsceneMessageDoesNotLatchFailureAndAcceptedGameResultIsLoggedOnce()
    {
        using var play = GamePlay.In([]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]);
        var lines = new List<string>(); play.Server.Log = lines.Add;
        play.Server.Send(play.Client.PlayerObject, new ObjectMessage(0x128, 0));
        Assert.Null(game.LevelResult);
        var objects = play.Server.Count;
        Assert.Equal(0, play.Server.Send(game.Index, new ObjectMessage(0x101A, Data: "VATARSPAWN")));
        Assert.Null(game.LevelResult); Assert.Equal(objects, play.Server.Count);
        SimpleMessage.Parse("0x128;$game;1").Send(play.Server, play.Client.PlayerObject, play.Client.PlayerObject);
        play.Server.Send(game.Index, new ObjectMessage(0x128, 0));
        Assert.Equal(1, game.LevelResult);
        Assert.Contains("0x128;1", Assert.Single(lines));
    }

    [Fact]
    public void LevelResultLogIdentifiesNamedSenderAndHandlesMissingSender()
    {
        using var play = GamePlay.In([]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]);
        var sender = play.Server.Create(TestWorld.Node("end", ("CLASSNAME", "RPG"), ("TARGETNAME", "exittrigger")));
        var lines = new List<string>(); play.Server.Log = lines.Add;
        play.Server.Send(game.Index, new ObjectMessage(0x128, 1, Sender: sender));
        var line = Assert.Single(lines);
        Assert.Contains($"отправитель={sender}, TARGETNAME=EXITTRIGGER, шаблон=RPG, класс=RPG, такт={play.Server.Tick}", line);
        play.Server.Send(game.Index, new ObjectMessage(0x128, 0)); Assert.Single(lines);
        play.Server.Send(game.Index, new ObjectMessage(ObjectMessages.WorldClosing)); lines.Clear();
        play.Server.Send(game.Index, new ObjectMessage(0x128, 0, Sender: -1));
        Assert.Contains("отправитель=-1, TARGETNAME=<нет>, шаблон=<нет>, класс=<нет>", Assert.Single(lines));
    }

    [Fact]
    public void FleeZoneLogsContactOnceWithoutManufacturingVictory()
    {
        using var play = GamePlay.In([]);
        var zone = play.Server.Create(TestWorld.Node("exit", ("CLASSNAME", "fleezone"), ("TARGETNAME", "exit")));
        var lines = new List<string>(); play.Server.Log = lines.Add;
        for (var i = 0; i < 3; i++)
        { play.Server.Send(zone, new ObjectMessage(GameMessages.TriggerTouch, play.Client.PlayerObject)); }
        Assert.Contains("fleezone=", Assert.Single(lines));
        Assert.Null(Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]).LevelResult);
    }

    [Fact]
    public void CensusSeparatesImplementedClassesCampaignMessagesAndExitKinds()
    {
        var registry = new ServerClassRegistry(); GameServerClasses.Register(registry);
        var census = new DeliveryCensus();
        var keys = TestWorld.Node("exit", ("CLASSNAME", "trigger_changeworld"), ("TARGETNAME", "leave"),
            ("TIMEDMESSAGE0", "1.5;0x129;$game;1;next"), ("MESSAGE0", "0x128;$player;1"),
            ("MESSAGE1", "0x128;$player;0"), ("MESSAGE2", "0x139;unrelated;1"), ("FLAGS", "128"));
        var nested = new RegistryNode("DATA", ""); nested.Add(new("MESSAGE", "0x131;$game;0")); keys.Add(nested);
        keys.Add(TestWorld.Node("$CHILD", ("CLASSNAME", "emitter"), ("MESSAGE", "0x141;$game;0")));
        census.Add("campaign", new(keys, Matrix4x4.Identity), registry);
        census.Add("campaign", new(TestWorld.Node("npc", ("CLASSNAME", "character")), Matrix4x4.Identity), registry);
        census.Add("campaign", new(TestWorld.Node("zone", ("CLASSNAME", "fleezone")), Matrix4x4.Identity), registry);
        census.Add("campaign", new(TestWorld.Node("bad", ("CLASSNAME", "func_door"), ("MESSAGE", "0x128;$game;1")), Matrix4x4.Identity), registry);

        var basic = Assert.Single(census.BaseObjects);
        Assert.Equal("этап 6", basic.Owner);
        Assert.Equal("trigger_changeworld", basic.Class);
        Assert.Equal("func_door", Assert.Single(census.UnknownClasses).Class);
        Assert.Equal([0x129, 0x131], census.GameMessages.Select(m => m.Code).ToArray());
        Assert.Equal(["trigger_changeworld", "победа", "результат 0", "fleezone"], census.Exits.Select(e => e.Kind).ToArray());
        Assert.Equal("/DATA/MESSAGE", census.GameMessages[1].Path);
        Assert.Equal("1.5;0x129;$game;1;next", census.GameMessages[0].Text);
    }
}
