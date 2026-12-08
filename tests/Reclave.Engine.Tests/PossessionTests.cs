using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class PossessionTests
{
    [Fact]
    public void PossessionDefersThenCreatesTemplateBodyWithCameraHealthCoinsAndOwnership()
    {
        var (world, game, player, source, target) = Room();
        world.Send(source.Index, new ObjectMessage(GameMessages.AddCoins, 79));
        world.Send(target.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(10, DamageType.Special)));
        var at = world.WorldMatrix(target.Index).Translation;
        Assert.Equal(1, Possess(world, source)); Assert.Equal(source.Index, player.Object); Assert.False(target.IsDestroyed);
        world.Simulate();
        var body = Assert.IsType<CharacterObject>(world[player.Object]);
        Assert.NotEqual(target.Index, body.Index); Assert.True(target.IsDestroyed);
        Assert.Equal("Copy", body.TemplateName); Assert.Equal("ZURANA_COPY", body.Name);
        Assert.Equal(3000, body.State.Health); Assert.Equal(new Vector3(0, 0, 175), body.State.CameraStandHead);
        Assert.Equal(at, world.WorldMatrix(body.Index).Translation); Assert.Equal(79, body.Coins);
        Assert.Equal(player.Slot, body.PlayerNumber); Assert.True(body.UsesClientControlFrames);
        Assert.Equal(-1, source.PlayerNumber); Assert.False(source.UsesClientControlFrames);
        Assert.True((source.Core.Flags & CharacterFlags.AiControlled) != 0); Assert.False(source.IsDestroyed);
        Assert.Equal(ObjectFlags.None, player.FlagsOf(source.Index)); Assert.Equal(GameObject.OwnFlags, player.FlagsOf(body.Index));
        Assert.Equal(body.Index, player.Registry.GetInt(ClientRegistry.Main, ClientRegistry.PlayerObject));
        Assert.Equal(body.Index, game.Records[player.Client].Object);
        Assert.Equal(world.Reference(source.Index), game.Records[player.Client].PreviousHost);
    }

    [Fact]
    public void RepeatedRequestDoesNotCreateTwoBodiesAndPreviousHostCanBeRecreated()
    {
        var (world, game, player, source, _) = Room();
        Assert.Equal(1, Possess(world, source)); Assert.Equal(0, Possess(world, source)); world.Simulate();
        var first = Assert.IsType<CharacterObject>(world[player.Object]);
        Assert.Equal(0, Possess(world, source));
        Assert.Equal(1, Possess(world, first, "$previoushost")); world.Simulate();
        var restored = Assert.IsType<CharacterObject>(world[player.Object]);
        Assert.Equal("Player_Test", restored.TemplateName); Assert.True(source.IsDestroyed);
        Assert.Equal(-1, first.PlayerNumber); Assert.False(first.IsDestroyed);
        Assert.Equal(world.Reference(first.Index), game.Records[player.Client].PreviousHost);
    }

    [Theory]
    [InlineData("source-dead")] [InlineData("target-dead")] [InlineData("target-deleted")]
    [InlineData("disconnected")] [InlineData("slot-reused")] [InlineData("owned-target")]
    public void InvalidatedPendingRequestCannotTransferControl(string invalidation)
    {
        var (world, _, player, source, target) = Room(); Assert.Equal(1, Possess(world, source));
        switch (invalidation)
        {
            case "source-dead": world.Send(source.Index, new ObjectMessage(GameMessages.Telefrag)); break;
            case "target-dead": world.Send(target.Index, new ObjectMessage(GameMessages.Telefrag)); break;
            case "target-deleted": world.Destroy(target.Index); break;
            case "disconnected": world.RemovePlayer(player); break;
            case "slot-reused":
                world.RemovePlayer(player); var replacement = world.AddPlayer(player.Client); world.SetPlayerObject(replacement.Slot, source.Index); break;
            case "owned-target": var other = world.AddPlayer(2); world.SetPlayerObject(other.Slot, target.Index); break;
        }
        world.Simulate(); Assert.Equal(source.Index, player.Object);
        Assert.DoesNotContain(world.Objects.OfType<CharacterObject>(), c => c.TemplateName == "Copy" && c.Index != target.Index);
    }

    [Fact]
    public void PendingTargetGenerationCannotBeReusedByAnotherNpc()
    {
        var (world, game, player, source, target) = Room(); Assert.Equal(1, Possess(world, source));
        game.Core.Flags |= ObjectFlags.NoRefresh; world.Destroy(target.Index); world.Simulate();
        var replacement = world.Create("Copy", Matrix4x4.CreateTranslation(300, 0, 10));
        Assert.Equal(target.Index, replacement); game.Core.Flags &= ~ObjectFlags.NoRefresh; world.Simulate();
        Assert.Equal(source.Index, player.Object); Assert.False(world[replacement]!.IsDestroyed);
    }

    [Fact]
    public void TwoPlayersCannotReserveTheSameTarget()
    {
        var (world, game, player, source, _) = Room();
        var other = world.AddPlayer(1); world.Send(game.Index, new ObjectMessage(ObjectMessages.ClientConnected, other.Client));
        var body = Assert.IsType<CharacterObject>(world[world.Create("Player_Test", Matrix4x4.CreateTranslation(-300, 0, 10), parameters: [other.Slot])]);
        world.SetPlayerObject(other.Slot, body.Index); game.Records[other.Client].Object = body.Index;
        Assert.Equal(1, Possess(world, source)); Assert.Equal(0, Possess(world, body)); world.Simulate();
        Assert.NotEqual(source.Index, player.Object); Assert.Equal(body.Index, other.Object);
    }

    [Fact]
    public void AWorldChangeDropsPendingPossessionAndPreviousHost()
    {
        var (world, game, player, source, _) = Room(); Assert.Equal(1, Possess(world, source));
        world.ChangeWorld("Possession.xw"); world.Simulate();
        Assert.Equal(0, player.Object); Assert.Equal(ObjectReference.None, game.Records[player.Client].PreviousHost);
        Assert.DoesNotContain(world.Objects, c => c.TemplateName == "Copy");
    }

    [Fact]
    public void DelayedActivatorCannotPossessAfterItsBodyOrConnectionDisappears()
    {
        var (world, _, player, source, target) = Room();
        world.Create(TestWorld.Node("copying", ("CLASSNAME", "Engine_Path"), ("TARGETNAME", "Copying_ep"),
            ("TIMEDMESSAGE", "12.9;0x1010;$activator;0;Zurana_Copy")));
        world.Send("Copying_ep", new ObjectMessage(ObjectMessages.Impulse, 1, Sender: source.Index));
        world.RemovePlayer(player);
        for (var i = 0; i < 262; i++) { world.Simulate(); }
        Assert.Equal(source.Index, player.Object); Assert.False(target.IsDestroyed);
    }

    [Fact]
    public void CopysDeathStillRunsItsTemplateScenario()
    {
        var (world, game, player, source, _) = Room(); Assert.Null(game.LevelResult);
        Assert.Equal(1, Possess(world, source)); world.Simulate(); Assert.Null(game.LevelResult);
        world.Send(player.Object, new ObjectMessage(GameMessages.Telefrag)); Assert.Equal(0, game.LevelResult);
    }

    [Fact]
    public void PossessionPreservesLevelDeathBindingWithoutEndingLevelDuringReplacement()
    {
        var (world, game, player, source, _) = Room(levelDeathEvent: true);
        Assert.Equal(1, Possess(world, source)); world.Simulate(); Assert.Null(game.LevelResult);
        world.Send(player.Object, new ObjectMessage(GameMessages.Telefrag)); Assert.Equal(0, game.LevelResult);
    }

    private static int Possess(ServerWorld world, CharacterObject source, string target = "Zurana_Copy")
        => world.Send(source.Index, new ObjectMessage(GameMessages.Possess, Data: target));

    private static (ServerWorld World, GameObject Game, Player Player, CharacterObject Source, CharacterObject Target) Room(bool levelDeathEvent = false)
    {
        static RegistryNode Template(string name) => TestWorld.Node(name, ("CLASSNAME", "Character"),
            ("PHYS_NOGRAVITY", "1"), ("PHYS_WIDTH", "16"), ("PHYS_HEIGHT", "32"), ("PHYS_HEIGHT_CROUCH", "24"), ("AI_SIGHT", "0"), ("AI_BEHAVIOUR", "Hold"),
            ("PROTECTION_FACTOR_SKIN", "0, All=0"), ("RPGOBJECT", "char"));
        var original = Template("Player_Test"); var copy = Template("Copy");
        original.Find("RPGOBJECT")!.Add(new("ATTRIB_HEALTH", "100")); original.Find("RPGOBJECT")!.Add(new("ATTRIB_MAXHEALTH", "100"));
        copy.Find("RPGOBJECT")!.Add(new("ATTRIB_HEALTH", "3000")); copy.Find("RPGOBJECT")!.Add(new("ATTRIB_MAXHEALTH", "3000"));
        copy.Add(new("AI_TYPE", "Zurana"));
        if (!levelDeathEvent) { copy.Add(new("AI_EVENT_ON_DIE", "0x128;$game;0")); }
        copy.Add(new("CAMERA_STAND_HEAD_OFFSET", "0,0,175"));
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "reclave-no-install"), TemplateLibrary.FromNodes([original, copy]));
        files.AddWorld("Possession.xw", TestBsp.RoomWorld(1000, 600));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" }); world.ChangeWorld("Possession.xw");
        var game = Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]); var player = world.AddPlayer(0);
        world.Send(game.Index, new ObjectMessage(ObjectMessages.ClientConnected, player.Client));
        var source = Assert.IsType<CharacterObject>(world[world.Create("Player_Test", Matrix4x4.CreateTranslation(-200, 0, 10), parameters: [player.Slot])]);
        world.SetPlayerObject(player.Slot, source.Index); player.SetFlagsOf(source.Index, GameObject.OwnFlags); game.Records[player.Client].Object = source.Index;
        var keys = TestWorld.Node("copy", ("CLASSNAME", "Copy"), ("TARGETNAME", "Zurana_Copy"), ("ORIGIN", "200,0,10"));
        if (levelDeathEvent) { keys.SetValue("AI_EVENT_ON_DIE0", "0x128;$game;0"); }
        var target = Assert.IsType<CharacterObject>(world[world.Create(keys)]);
        world.Simulate(); return (world, game, player, source, target);
    }
}
