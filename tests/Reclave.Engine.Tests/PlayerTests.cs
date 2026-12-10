using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Server;
using Reclave.Transport;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>Players: slots of sessions, the game object's characters, the client's registry, per-client flags.</summary>
public class PlayerTests
{
    [Fact]
    public void AClientThatEntersGetsACharacterOfItsOwn()
    {
        using var harness = new Harness(0, level: Level());
        var a = harness.Connect("a", As("a"));
        var b = harness.Connect("b", As("b"));
        harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        Assert.Equal(2, game.Records.Count);
        var playerA = harness.Network.Sessions.Single(session => session.Name == "a").Player!;
        var own = playerA.Object;
        Assert.IsType<ControlProbeObject>(harness.World[own]);
        Assert.Equal(new Vector3(30, 40, 51), harness.World.WorldMatrix(own).Translation);
        Assert.Equal(GameObject.OwnFlags, playerA.FlagsOf(own));

        // PLAYEROBJ and GAMEOBJ come with the registry within four ticks; the owner gets its
        // character's flags and velocity, the other client neither.
        harness.World.Physics.SetVelocity(own, new Vector3(1, 2, 3));
        harness.Frame(4);
        Assert.Equal(own, a.World.PlayerObject);
        Assert.Equal(ServerWorld.GameObjectIndex, a.World.Registry.GetInt(ClientRegistry.Main, ClientRegistry.GameObject));
        Assert.NotEqual(own, b.World.PlayerObject);
        Assert.Equal(GameObject.OwnFlags, a.World[own]!.Core.Flags & GameObject.OwnFlags);
        Assert.Equal(new Vector3(1, 2, 3), a.World[own]!.Core.Velocity);
        Assert.Equal(ObjectFlags.None, b.World[own]!.Core.Flags & GameObject.OwnFlags);
        Assert.Equal(Vector3.Zero, b.World[own]!.Core.Velocity);
    }

    [Fact]
    public void TheGameObjectCrossesAWorldChangeAndThePlayersComeAgain()
    {
        using var harness = new Harness(0, level: Level());
        var a = harness.Connect("a", As("a"));
        harness.Load();
        harness.Frame(4);
        var game = harness.World[ServerWorld.GameObjectIndex];
        var player = harness.Network.Sessions[0].Player!;
        Assert.True(player.Object > 0);

        harness.World.ChangeWorld("Synthetic", Level());
        Assert.Same(game, harness.World[ServerWorld.GameObjectIndex]);
        Assert.Equal(0, player.Object);
        Assert.Single(((GameObject)game!).Records);

        // A frame tells the client of the new world; then it loads and enters again.
        harness.Frame(0);
        harness.Load();
        harness.Frame(4);
        Assert.IsType<ControlProbeObject>(harness.World[player.Object]);
        Assert.Equal(player.Object, a.World.PlayerObject);
    }

    [Fact]
    public void ANewGameObjectHearsOfTheClientsAlreadyThere()
    {
        // The client says Hello before the server has a world: the game object comes later.
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(), new ServerOptions { Seed = 1 });
        using var network = new ServerNetwork(world);
        var listener = new LoopbackListener();
        network.AddListener(listener);
        using var session = new ServerSession(listener.Connect(), new ClientWorld(TestWorld.ClientClasses()), As("early"));
        session.Start();
        network.ReceiveAll();
        // ReviewV9 N9-1: the player comes with the answer to the server's Challenge.
        network.SendUpdates();
        session.ReceiveAll(new LocalClock());
        network.ReceiveAll();
        Assert.NotNull(world.PlayerOf(0));

        world.ChangeWorld("Synthetic", Level());
        var game = Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]);
        Assert.Equal("early", game.Records[0].Name);
        Assert.Equal("Player_Test", game.Records[0].Character);
    }

    [Fact]
    public void AClientNeverHasACopyBeforeItsParent()
    {
        // The child comes first in the level and in the table; a tight budget sends a record or two
        // an update, so the child would reach the client before its parent.
        List<RegistryNode> level =
        [
            TestWorld.Node("Mover", ("CLASSNAME", "Mover"), ("PARENT", "LATE"), ("ORIGIN", "5,0,0")),
            .. TestWorld.Level(),
            TestWorld.Node("Mover", ("CLASSNAME", "Mover"), ("TARGETNAME", "late"), ("ORIGIN", "40,0,0")),
        ];
        using var harness = new Harness(1, new ServerNetworkOptions { UpdateBudget = 60, LoadingBudget = 60 }, level);
        var client = harness.Clients[0].World;
        for (var frame = 0; frame < 200 && harness.Clients[0].State != Protocol.SessionState.InGame; frame++)
        {
            harness.Frame(0);
            AssertParentsFirst(client);
        }

        for (var frame = 0; frame < 30; frame++)
        {
            harness.Frame();
            AssertParentsFirst(client);
        }

        var child = harness.World.Objects.Single(obj => obj.ClassName == "Mover" && obj.Core.Parent != 0 && harness.World[obj.Core.Parent]!.Name == "LATE");
        Assert.NotNull(client[child.Index]);
        Assert.False(client[child.Index]!.WaitsForParent);
    }

    [Fact]
    public void AnUpdateGoesAfterEveryTickAndThePauseReachesTheClient()
    {
        using var harness = new Harness(1);
        harness.Load();
        var client = harness.Clients[0];
        var applied = client.World.UpdatesApplied;
        harness.Frame(3);
        Assert.Equal(applied + 3, client.World.UpdatesApplied);
        Assert.Equal(1, client.World.LastHeader.Ticks);
        Assert.False(client.ServerPaused);

        harness.World.PausedByHost = true;
        harness.Frame(0);
        Assert.True(client.ServerPaused);
        harness.World.PausedByHost = false;
        harness.Frame(0);
        Assert.False(client.ServerPaused);
    }

    // ReviewV12 E12-1: the game takes a guest's commands while the host's menu holds the world, and
    // nothing of what they changed reached anyone before the first tick.
    [Fact]
    public void WhatACommandChangesInThePauseReachesTheClientsAtOnce()
    {
        using var harness = new Harness(0, level: Level());
        var a = harness.Connect("a", As("a"));
        var b = harness.Connect("b", As("b"));
        harness.Load();
        harness.Frame(4);
        var player = harness.Network.Sessions.Single(session => session.Name == "a").Player!;
        harness.World.PausedByHost = true;
        harness.Frame(0);
        var tick = harness.World.Tick;
        var applied = b.World.UpdatesApplied;

        // What a command would change: the player's registry and an object.
        a.GameCommand("equip_buy something");
        player.Registry.Set(ClientRegistry.Main, "PROBE", 7);
        harness.World.Physics.SetVelocity(player.Object, new Vector3(1, 2, 3));
        harness.Frame(0);
        Assert.Equal(7, a.World.Registry.GetInt(ClientRegistry.Main, "PROBE"));
        Assert.Equal(new Vector3(1, 2, 3), a.World[player.Object]!.Core.Velocity);
        Assert.Equal(0, a.World.LastHeader.Ticks);
        Assert.Equal(tick, a.World.ServerTick);
        Assert.Equal(applied + 1, b.World.UpdatesApplied);

        // Nothing more goes until somebody does something again.
        for (var frame = 0; frame < 20; frame++) { harness.Frame(0); }
        Assert.Equal(applied + 1, b.World.UpdatesApplied);

        harness.World.PausedByHost = false;
        harness.Frame(3);
        Assert.Equal(applied + 4, b.World.UpdatesApplied);
        Assert.Equal(harness.World.Tick, b.World.ServerTick);
    }

    private static List<RegistryNode> Level() =>
        [.. TestWorld.Level(), TestWorld.Node("start", ("CLASSNAME", "info_player_start"), ("ORIGIN", "30,40,50"))];

    private static ClientSessionOptions As(string name) => new()
    {
        Variables = [new KeyValuePair<string, string>("NAME", name), new KeyValuePair<string, string>("MODEL", "Player_Test")],
        Build = "tests",
    };

    private static void AssertParentsFirst(ClientWorld client)
    {
        foreach (var obj in client.Objects)
        {
            Assert.True(obj.Core.Parent == 0 || client[obj.Core.Parent] is not null, $"{obj} arrived before its parent {obj.Core.Parent}");
        }
    }
}
