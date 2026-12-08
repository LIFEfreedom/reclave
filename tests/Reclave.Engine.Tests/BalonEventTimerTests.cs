using System.Numerics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Tests;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class BalonEventTimerTests
{
    [Fact]
    public void SightStartsOnlyItsOwnRestoredTimerAndReleasesAfterTheAuthoredDelay()
    {
        var world = World("Ark_Moor_D",
            Actor("balon_e2", "balon_e2s", "0"), Actor("balon_e2a", "balon_e2sa", "-600"),
            Actor("balon_e23", "balon_e2s3", "-1200"));
        var first = Assert.IsType<CharacterObject>(world.FindAll("balon_e2").Single());
        var other = Assert.IsType<CharacterObject>(world.FindAll("balon_e2a").Single());
        var later = Assert.IsType<CharacterObject>(world.FindAll("balon_e23").Single());
        var timer = Assert.IsType<EnginePathObject>(world.FindAll("balon_e2s").Single());
        Assert.Single(world.FindAll("balon_e2sa")); Assert.Empty(world.FindAll("balon_e2s3"));
        Assert.False(timer.IsRunning);
        var player = world.AddPlayer(0);
        var index = world.Create(TestWorld.Node("player", ("CLASSNAME", "Character"), ("ORIGIN", "100,0,80"),
            ("TEAM", "0"), ("PHYS_NOGRAVITY", "1"), ("MODEL", @"players\ai"), ("PHYS_HEIGHT", "100")), parameters: [player.Slot]);
        world.SetPlayerObject(player.Slot, index);
        for (var i = 0; i < 100 && !timer.IsRunning; i++) { world.Simulate(); }
        using var diagnostic = new StringWriter(); first.Brain.WriteDiagnostics(diagnostic);
        Assert.True(timer.IsRunning, $"npc={first.Core.Position}/{first.Team}, player={world[index]?.Core.Position}, " + diagnostic);
        Assert.Equal(1, first.Brain.ScriptOrders[1]);
        var spottedTick = world.Tick;
        for (var i = 0; i < 44; i++) { world.Simulate(); }
        Assert.Equal(1, first.Brain.ScriptOrders[1]);
        while (world.Tick < spottedTick + 48) { world.Simulate(); }
        Assert.Equal(0, first.Brain.ScriptOrders[1]);
        Assert.Equal(1, other.Brain.ScriptOrders[1]); Assert.Equal(1, later.Brain.ScriptOrders[1]);
        Assert.Equal("0x110;balon_e2s;1;", first.Ai.Text("AI_EVENT_ON_ENEMY_SPOTTED"));
    }

    [Theory]
    [InlineData("Other", "0x110;balon_e2s;1;")]
    [InlineData("Ark_Moor_D", "0x110;balon_e2s;2;")]
    public void OtherWorldOrChangedSourceRecordDoesNotRestoreTheTimer(string worldName, string message)
    {
        var actor = Actor("balon_e2", "balon_e2s", "0"); actor.SetValue("AI_EVENT_ON_ENEMY_SPOTTED", message);
        var world = World(worldName, actor); Assert.Empty(world.FindAll("balon_e2s"));
    }

    [Fact]
    public void ExistingExactDefinitionIsPreservedAndTheOtherMissingTimerIsStillRestored()
    {
        var world = World("Ark_Moor_D", Actor("balon_e2", "balon_e2s", "0"), Actor("balon_e2a", "balon_e2sa", "-600"),
            TestWorld.Node("existing", ("CLASSNAME", "engine_path"), ("TARGETNAME", "balon_e2s"),
                ("TIMEDMESSAGE0", "8;0x111;balon_e2;0;")));
        Assert.Single(world.FindAll("balon_e2s")); Assert.Single(world.FindAll("balon_e2sa"));
    }

    private static ServerWorld World(string name, params RegistryNode[] actors)
    {
        var files = TestWorld.Files(); files.AddWorld(name, TestBsp.Level(2000, 300, []));
        files.AddXmd(@"XMD:players\ai", CombatTests.Model(
            [CombatTests.Box(new Vector3(0, 0, 64), new Vector3(4), 0)], [Vector3.Zero]));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld(name, [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0")), .. actors]);
        return world;
    }

    private static RegistryNode Actor(string name, string timer, string x) => TestWorld.Node(name,
        ("CLASSNAME", "Character"), ("TARGETNAME", name), ("ORIGIN", x + ",0,80"), ("TEAM", "1"),
        ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1"), ("AI_SIGHTRANGE", "256"),
        ("MODEL", @"players\ai"), ("PHYS_HEIGHT", "100"),
        ("AI_BEHAVIOUR", "Hold"), ("AI_PERSONALITY", "Passive"), ("AI_ONSTART_PAUSE", "1"),
        ("AI_EVENT_ON_ENEMY_SPOTTED", $"0x110;{timer};1;"));
}
