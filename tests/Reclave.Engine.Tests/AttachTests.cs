using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Worlds;
using Reclave.Game;
using Reclave.Game.Server;
using Xunit;
using static Reclave.Engine.Tests.PhysicsTests;

namespace Reclave.Engine.Tests;

/// <summary>
/// The attach family on the synthetic room with one baked path: element 0 goes from (0, 0, 50) to
/// (0, 100, 50) in a second.
/// </summary>
public class AttachTests
{
    private const int Note = 0x4000;

    private static readonly PathKey[][][] Paths =
    [
        [[new PathKey(0, new Vector3(0, 0, 50), Quaternion.Identity), new PathKey(1, new Vector3(0, 100, 50), Quaternion.Identity)]],
    ];

    [Fact]
    public void APathPlaysOnImpulseAndStopsAtItsEnd()
    {
        var world = World(Node("door", ("CLASSNAME", "engine_path"), ("TARGETNAME", "door"), ("ORIGIN", "0,0,50"), ("RESOURCEDATA", "0"), ("FLAGS", "autoreset")));
        var door = (AttachObject)world.FindAll("DOOR")[0];
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 1, 0, 7));
        Assert.True(door.IsRunning);
        Run(world, 10);
        AssertNear(new Vector3(0, 50, 50), door.CurrentMatrix.Translation);

        // Without gamephysics the server leaves it where it was made.
        AssertNear(new Vector3(0, 0, 50), world.WorldMatrix(door.Index).Translation);

        Run(world, 11);
        Assert.False(door.IsRunning);
        AssertNear(new Vector3(0, 100, 50), door.CurrentMatrix.Translation);

        // Played to the end: the next impulse starts it from the beginning.
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 1, 0, 7));
        AssertNear(new Vector3(0, 0, 50), door.CurrentMatrix.Translation);
    }

    [Theory]
    [InlineData("Fuse")]
    [InlineData("fuse:")]
    public void AStationaryFuseCarrierLinksTheWholePathForServerVisibility(string model)
    {
        var world = World(Node("fuse", ("CLASSNAME", "engine_path"), ("MODEL0", model), ("RESOURCEDATA", "0"), ("TYPE", "1")));
        var fuse = Assert.IsType<EnginePathObject>(world.Objects.First(o => o is EnginePathObject));
        var box = fuse.VisibilityBounds!.Value;
        Assert.True(box.Min.Y <= -32);
        Assert.True(box.Max.Y >= 132);
        Assert.Equal(Vector3.Zero, world.WorldMatrix(fuse.Index).Translation);
    }

    [Fact]
    public void StopReverseAndResetWorkOnTheTime()
    {
        var world = World(Node("door", ("CLASSNAME", "engine_path"), ("TARGETNAME", "door"), ("ORIGIN", "0,0,50"), ("RESOURCEDATA", "0")));
        var door = (AttachObject)world.FindAll("DOOR")[0];
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 1));
        Run(world, 10);
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 0));
        Run(world, 5);
        Assert.Equal(0.5f, door.PathTime, 4);

        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 1));
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, -2));
        Run(world, 4);
        Assert.Equal(0.3f, door.PathTime, 4);

        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, -1));
        Assert.False(door.IsRunning);
        Assert.Equal(0, door.PathTime);
    }

    [Fact]
    public void APathStoppedInReverseKeepsItsTimeAndGoesOnFromIt()
    {
        // Played for 0.5 s, reversed for 0.2 s: stopped at 0.3, not −0.3 as the engine kept it (Р15).
        var world = World(Node("door", ("CLASSNAME", "engine_path"), ("TARGETNAME", "door"), ("ORIGIN", "0,0,50"), ("RESOURCEDATA", "0")));
        var door = (AttachObject)world.FindAll("DOOR")[0];
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 1));
        Run(world, 10);
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, -2));
        Run(world, 4);
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 0));
        Assert.False(door.IsRunning);
        Assert.Equal(0.3f, door.PathTime, 4);
        AssertNear(new Vector3(0, 30, 50), door.CurrentMatrix.Translation);

        // Stopped, reversed and played: back from 0.3, where the engine went on from −0.3.
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, -2));
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 1));
        Run(world, 2);
        Assert.Equal(0.2f, door.PathTime, 4);
        AssertNear(new Vector3(0, 20, 50), door.CurrentMatrix.Translation);
    }

    [Theory]
    [InlineData("0.1;sounds/creak", 0.1f, "sounds/creak")]
    [InlineData("2,wd_fall07a", 2f, "wd_fall07a")]
    [InlineData("3 met_mine08a", 3f, "met_mine08a")]
    [InlineData("5,0, rock_roll04b", 5f, "rock_roll04b")]
    [InlineData("0,2, wd_fall07a", 0.2f, "wd_fall07a")]
    [InlineData("1,4, met_impact17c", 1.4f, "met_impact17c")]
    [InlineData("10,20sound", 10f, "20sound")]
    [InlineData("wol", 0f, "")]
    public void TimedSoundsReadADecimalComma(string value, float time, string sound)
    {
        var (readTime, readSound) = AttachObject.SplitTimedSound(value);
        Assert.Equal(time, readTime, 5);
        Assert.Equal(sound, readSound);
    }

    [Fact]
    public void GamePhysicsMovesItOnTheServer()
    {
        var world = World(Node("lift", ("CLASSNAME", "engine_path"), ("TARGETNAME", "lift"), ("ORIGIN", "0,0,50"), ("RESOURCEDATA", "0"), ("FLAGS", "gamephysics+autostart")));
        var lift = (AttachObject)world.FindAll("LIFT")[0];
        Run(world, 11);
        AssertNear(new Vector3(0, 50, 50), world.WorldMatrix(lift.Index).Translation);
        Assert.True((lift.Core.Flags & AttachFlags.GamePhysics) != 0);
    }

    [Fact]
    public void TheTimelineSendsItsMessagesAndSoundsOnTime()
    {
        var world = World(
            Node("door", ("CLASSNAME", "engine_path"), ("TARGETNAME", "door"), ("ORIGIN", "0,0,50"), ("RESOURCEDATA", "0"),
                ("TIMEDMESSAGE", "0.2;0x4000;probe;1"), ("TIMEDMESSAGE1", "0.5;0x4000;probe;2"), ("TIMEDSOUND", "0.1;sounds/creak")),
            Probe("probe", "0,0,20", ""));
        var door = world.FindAll("DOOR")[0];
        var probe = Find(world, "probe");
        Assert.Equal(2, probe.Precaches.Count);
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 1, 0, 7));
        Run(world, 2);
        var sound = Assert.Single(world.Sounds);
        Assert.Equal("SND:sounds/creak", world.Resources.NameOf(sound.Sound));
        Assert.Empty(probe.Messages);

        Run(world, 2);
        Assert.Equal(new ObjectMessage(Note, 1, -1, door.Index), probe.Messages.Single());
        Run(world, 5);
        Assert.Single(probe.Messages);
        Run(world, 1);
        Assert.Equal(2, probe.Messages[^1].Param0);
    }

    [Fact]
    public void APauseWaitsForItsImpulse()
    {
        var world = World(
            Node("door", ("CLASSNAME", "engine_path"), ("TARGETNAME", "door"), ("ORIGIN", "0,0,50"), ("RESOURCEDATA", "0"),
                ("TIMEDMESSAGE", "0.1;1;;5"), ("TIMEDMESSAGE1", "0.2;0x4000;probe;1")),
            Probe("probe", "0,0,20", ""));
        var door = (AttachObject)world.FindAll("DOOR")[0];
        var probe = Find(world, "probe");
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: 0));
        Run(world, 6);
        Assert.False(door.IsRunning);
        Assert.Equal(0.1f, door.PathTime, 4);

        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 4));
        Assert.False(door.IsRunning);
        // ReviewV6 #285 (W6-5): the resume carries a real sender, but a resume
        // writes no activator (1001CA10) - the timeline message below must still
        // carry the starter's activator, 0. A resume that stored its sender
        // would put the probe's own index in Param1 instead.
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 5, Sender: probe.Index));
        Assert.True(door.IsRunning);
        Run(world, 1);
        Assert.Empty(probe.Messages);
        Run(world, 1);
        Assert.Equal(0, Assert.Single(probe.Messages).Param1);
    }

    [Fact]
    public void AJumpImpulseFiresAtItsTick()
    {
        // ReviewV6 #285 (W6-5): JUMP "time,target" sends the target an impulse a tick
        // before the jump time while the path plays - it had no test at all.
        var world = World(
            Node("door", ("CLASSNAME", "engine_path"), ("TARGETNAME", "door"), ("ORIGIN", "0,0,50"), ("RESOURCEDATA", "0"),
                ("JUMP", "0.25,probe")),
            Probe("probe", "0,0,20", ""));
        var door = (AttachObject)world.FindAll("DOOR")[0];
        var probe = Find(world, "probe");
        // ReviewV7 W7-3 + ReviewV6 #285: one tick at a time and the exact tick;
        // the door starts from a real sender, so the JUMP impulse must carry
        // that activator as its sender - a hard-coded 0 would show here.
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: probe.Index));
        var firedAt = -1;
        for (var tick = 1; tick <= 10 && probe.Messages.Count == 0; tick++)
        {
            Run(world, 1);
            if (probe.Messages.Count > 0) { firedAt = tick; }
        }
        Assert.Equal(new ObjectMessage(ObjectMessages.Impulse, 1, 0, probe.Index), Assert.Single(probe.Messages));
        Assert.Equal(0.2f, door.PathTime, 3);
        Assert.Equal(4, firedAt);
    }

    [Fact]
    public void AJumpImpulseFromALevelStartCarriesActivatorZero()
    {
        // ReviewV8 #285 (W8-3): a level-started path has no activator - the original
        // 0 (ReviewV5 #252), which a checkpoint target tells apart from -1. The JUMP
        // impulse must carry that 0, not the lost-activator -1.
        var world = World(
            Node("door", ("CLASSNAME", "engine_path"), ("TARGETNAME", "door"), ("ORIGIN", "0,0,50"), ("RESOURCEDATA", "0"),
                ("JUMP", "0.25,probe")),
            Probe("probe", "0,0,20", ""));
        var door = (AttachObject)world.FindAll("DOOR")[0];
        var probe = Find(world, "probe");
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: 0));
        Run(world, 10);
        Assert.Equal(new ObjectMessage(ObjectMessages.Impulse, 1, 0, 0), Assert.Single(probe.Messages));
    }

    [Fact]
    public void AHookFollowsItsCarrier()
    {
        var world = World(
            Node("carrier", ("CLASSNAME", "engine_path"), ("TARGETNAME", "carrier"), ("ORIGIN", "0,0,50"), ("RESOURCEDATA", "0"), ("FLAGS", "autostart")),
            Node("hook", ("CLASSNAME", "hook"), ("TARGETNAME", "hook"), ("ORIGIN", "10,0,50"), ("ATTACH", "10,0,50,carrier"), ("FLAGS", "unreliable")));
        var hook = (AttachObject)world.FindAll("HOOK")[0];
        Run(world, 11);
        AssertNear(new Vector3(10, 50, 50), hook.CurrentMatrix.Translation);
    }

    [Fact]
    public void AStoppedHookKeepsItsFirstMatrixInTheCache()
    {
        var world = World(
            Node("carrier", ("CLASSNAME", "engine_path"), ("TARGETNAME", "carrier"), ("ORIGIN", "0,0,50"), ("RESOURCEDATA", "0"), ("FLAGS", "autostart")),
            Node("hook", ("CLASSNAME", "hook"), ("TARGETNAME", "hook"), ("ORIGIN", "10,0,50"), ("ATTACH", "10,0,50,carrier")));
        var hook = (AttachObject)world.FindAll("HOOK")[0];
        AssertNear(new Vector3(10, 0, 50), hook.CurrentMatrix.Translation);
        Run(world, 11);
        AssertNear(new Vector3(10, 0, 50), hook.CurrentMatrix.Translation);
    }

    [Fact]
    public void AnEngineRotateTurnsAboutItsAxis()
    {
        var world = World(Node("wheel", ("CLASSNAME", "engine_rotate"), ("TARGETNAME", "wheel"), ("ORIGIN", "0,0,50"), ("SPEED", "0.25"), ("FLAGS", "autostart")));
        var wheel = (AttachObject)world.FindAll("WHEEL")[0];
        Run(world, 21);
        var matrix = wheel.CurrentMatrix;
        AssertNear(new Vector3(0, -1, 0), new Vector3(matrix.M11, matrix.M12, matrix.M13));
        AssertNear(new Vector3(0, 0, 50), matrix.Translation);
    }

    [Fact]
    public void AMergedSolidShowsItsPiecesOnImpulse()
    {
        var world = World(
            Node("wall", ("CLASSNAME", "mergedsolid"), ("TARGETNAME", "wall"), ("BSPMODELINDEX", "0")),
            Node("piece", ("CLASSNAME", "dynamic"), ("PARENT", "wall"), ("ORIGIN", "0,0,10")),
            Node("piece", ("CLASSNAME", "dynamic"), ("PARENT", "wall"), ("ORIGIN", "0,0,20")));
        var wall = world.FindAll("WALL")[0];
        var pieces = world.Objects.OfType<EnginePathObject>().ToList();
        Assert.Equal(2, pieces.Count);
        Assert.All(pieces, piece => Assert.Equal(ObjectFlags.Invisible | ObjectFlags.NoRefresh, piece.Core.Flags & (ObjectFlags.Invisible | ObjectFlags.NoRefresh)));
        Assert.NotEqual(0, wall.Core.Model0);

        Assert.Equal(1, world.Send(wall.Index, new ObjectMessage(ObjectMessages.Impulse, 1)));
        Assert.Equal(0, wall.Core.Model0);
        Assert.All(pieces, piece => Assert.Equal(ObjectFlags.None, piece.Core.Flags & (ObjectFlags.Invisible | ObjectFlags.NoRefresh)));
        Assert.All(pieces, piece => Assert.True(piece.IsRunning));
    }

    [Fact]
    public void AMergedSolidModelChangeAPlayerBringsIsThatPlayersViewOnly()
    {
        // Wilderness_II: trigger #419 sends 0x35;tiles_2;0; with the hero who walked in as the sender.
        var world = World(
            Node("tiles", ("CLASSNAME", "mergedsolid"), ("TARGETNAME", "tiles")),
            Node("tile", ("CLASSNAME", "model"), ("PARENT", "tiles"), ("MODEL", "Tile"), ("ORIGIN", "0,0,10")),
            Node("tile", ("CLASSNAME", "model"), ("PARENT", "tiles"), ("MODEL", "Tile"), ("ORIGIN", "0,0,20")),
            Node("host", ("CLASSNAME", "model"), ("TARGETNAME", "host"), ("ORIGIN", "0,0,30")),
            Node("guest", ("CLASSNAME", "model"), ("TARGETNAME", "guest"), ("ORIGIN", "0,0,40")),
            Node("switch", ("CLASSNAME", "model"), ("TARGETNAME", "switch"), ("ORIGIN", "0,0,50")));
        var group = world.FindAll("TILES")[0];
        var tiles = world.Objects.Where(o => o.Core.Parent == group.Index).ToList();
        Assert.Equal(2, tiles.Count);
        var model = tiles[0].Core.Model0;
        Assert.NotEqual(0, model);
        var host = world.AddPlayer(0);
        world.SetPlayerObject(host.Slot, world.FindAll("HOST")[0].Index);
        var guest = world.AddPlayer(1);
        world.SetPlayerObject(guest.Slot, world.FindAll("GUEST")[0].Index);

        var trigger = world.FindAll("SWITCH")[0].Index;
        SimpleMessage.Parse("0x35;tiles;0;").Send(world, trigger, host.Object);
        Assert.All(tiles, tile =>
        {
            Assert.Equal(model, tile.Core.Model0);
            Assert.Equal(ObjectFlags.Invisible, host.FlagsOf(tile.Index));
            Assert.Equal(ObjectFlags.None, guest.FlagsOf(tile.Index));
            Assert.True((tile.Core.ForClient(host.FlagsOf(tile.Index)).Flags & ObjectFlags.Invisible) != 0);
            Assert.True((tile.Core.ForClient(guest.FlagsOf(tile.Index)).Flags & ObjectFlags.Invisible) == 0);
        });

        // #502 gives the ring back to whoever walks into it.
        SimpleMessage.Parse("0x35;tiles;0;Tile").Send(world, trigger, host.Object);
        Assert.All(tiles, tile => { Assert.Equal(model, tile.Core.Model0); Assert.Equal(ObjectFlags.None, host.FlagsOf(tile.Index)); });

        // A change no player brings is the world's, as in the original.
        SimpleMessage.Parse("0x35;tiles;0;").Send(world, trigger, 0);
        Assert.All(tiles, tile => Assert.Equal(0, tile.Core.Model0));
    }

    [Fact]
    public void StaticsAreSolidAndWaitForTheirSpawn()
    {
        var world = World(
            Node("block", ("CLASSNAME", "static"), ("TARGETNAME", "block"), ("BSPMODELINDEX", "0")),
            Node("later", ("CLASSNAME", "static"), ("TARGETNAME", "later"), ("BSPMODELINDEX", "0"), ("WAITSPAWN", "1")));
        var block = world.FindAll("BLOCK")[0];
        var later = world.FindAll("LATER")[0];
        Assert.Equal(PrimitiveType.Model, block.Core.Primitive);
        Assert.Equal(CollisionFlags.PhysModel | CollisionFlags.PhysObject, block.Core.Collision);
        Assert.Equal(PrimitiveType.None, later.Core.Primitive);
        Assert.True((later.Core.Flags & ObjectFlags.Invisible) != 0);

        Assert.Equal(1, world.Send(later.Index, new ObjectMessage(GameMessages.WaitSpawn)));
        Assert.Equal(PrimitiveType.Model, later.Core.Primitive);
        Assert.Equal(ObjectFlags.None, later.Core.Flags & ObjectFlags.Invisible);
    }

    [Theory]
    [InlineData("BSPMODELINDEX", "0")]
    [InlineData("PHYSMODEL", "$WORLD:0")]
    [InlineData("MODEL", "$WORLD:0")]
    [InlineData("MODEL0", "$WORLD:0")]
    [InlineData("MODEL1", "$WORLD:0")]
    [InlineData("MODEL2", "$WORLD:0")]
    public void DelayedStaticKeepsItsPrefabModelAfterResourceScopeRestores(string key, string value)
    {
        var files = TestWorld.Files();
        files.AddWorld("Physics.xw", TestBsp.RoomWorld(Paths));
        files.AddWorld(@"Prefab\LateStatic.xw", TestBsp.RoomWorld(
            [("CLASSNAME", "WORLDSPAWN")],
            [("CLASSNAME", "static"), ("TARGETNAME", "later"), ("WAITSPAWN", "1"), (key, value)]));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld("Physics", [Node("prefab", ("CLASSNAME", "prefab"), ("TARGETNAME", "thing"),
            ("PREFAB", @"Prefab\LateStatic"), ("MAINENTITY", "later"))]);
        var prefab = world.FindAll("THING").Single();
        var later = world.FindAll(prefab.Index + "_LATER").Single();
        Assert.Equal(PrimitiveType.None, later.Core.Primitive);
        Assert.Equal(0, later.Core.Model0);
        Assert.Equal(0, later.Core.Model1);
        Assert.Equal(0, later.Core.Model2);
        Assert.True((later.Core.Flags & ObjectFlags.Invisible) != 0);

        Assert.Equal(1, world.Send(prefab.Index, new ObjectMessage(GameMessages.WaitSpawn)));
        var physical = key is "BSPMODELINDEX" or "PHYSMODEL";
        if (physical)
        {
            Assert.Equal(@"BSP:Prefab\LateStatic.XW:0", world.Resources.NameOf(later.Core.Physics.Model));
            Assert.Equal(PrimitiveType.Model, later.Core.Primitive);
        }
        else
        {
            Assert.Equal(PrimitiveType.None, later.Core.Primitive);
        }
        Assert.Equal(ObjectFlags.None, later.Core.Flags & ObjectFlags.Invisible);
        if (key != "PHYSMODEL")
        {
            var model = key switch { "MODEL1" => later.Core.Model1, "MODEL2" => later.Core.Model2, _ => later.Core.Model0 };
            Assert.Equal((physical ? "BSP:" : "XMD:") + @"Prefab\LateStatic.XW:0", world.Resources.NameOf(model));
        }
        Assert.Equal(0, world.Send(prefab.Index, new ObjectMessage(GameMessages.WaitSpawn)));
    }

    [Fact]
    public void ClientsPlaceTheFamilyWhereTheServerWouldAtTheirTick()
    {
        var files = TestWorld.Files();
        files.AddWorld("Synthetic.xw", TestBsp.RoomWorld(Paths));
        using var harness = new Harness(1, level:
            [
                Node("door", ("CLASSNAME", "engine_path"), ("TARGETNAME", "door"), ("ORIGIN", "0,0,50"), ("RESOURCEDATA", "0"), ("FLAGS", "autostart+loop")),
                Node("torch", ("CLASSNAME", "model"), ("PARENT", "door"), ("ORIGIN", "5,0,50")),
            ],
            files: files);
        harness.Load();
        var client = harness.Clients[0].World;
        var door = (AttachObject)harness.World.FindAll("DOOR")[0];
        var torch = harness.World.Objects.Single(obj => obj.ClassName.Equals("model", StringComparison.OrdinalIgnoreCase));
        for (var frame = 0; frame < 30; frame++)
        {
            harness.Frame();
            TestWorld.AssertSame(harness.World, client);
            AssertNear(door.CurrentMatrix.Translation, client[door.Index]!.WorldMatrix.Translation);

            // The torch rides on the door on the client; the server keeps it where it was made.
            AssertNear(door.CurrentMatrix.Translation + new Vector3(5, 0, 0), client[torch.Index]!.WorldMatrix.Translation);
        }
    }

    [Fact]
    public void APrefabBringsItsObjectsWithPrefixedNames()
    {
        var files = TestWorld.Files();
        files.AddWorld("Physics.xw", TestBsp.RoomWorld(Paths));
        files.AddWorld(@"Prefab\Gate.xw", TestBsp.RoomWorld(
            [("CLASSNAME", "WORLDSPAWN")],
            [("CLASSNAME", "engine_path"), ("TARGETNAME", "gate"), ("ORIGIN", "0,0,10"), ("BSPMODELINDEX", "0")],
            [("CLASSNAME", "trigger_ext"), ("TARGETNAME", "switch"), ("ORIGIN", "0,5,10"), ("TARGETS", "gate"), ("IMPULSE", "1")]));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld("Physics", [Node("prefab", ("CLASSNAME", "prefab"), ("TARGETNAME", "thing"), ("ORIGIN", "100,0,0"), ("PREFAB", @"Prefab\Gate"), ("MAINENTITY", "gate"))]);
        var prefab = world.FindAll("THING")[0];
        var gate = (AttachObject)world.FindAll(prefab.Index + "_GATE").Single();
        var trigger = world.FindAll(prefab.Index + "_SWITCH").Single();
        AssertNear(new Vector3(100, 0, 10), world.WorldMatrix(gate.Index).Translation);
        Assert.Equal(@"BSP:Prefab\Gate.XW:0", world.Resources.NameOf(gate.Core.Model0));
        Assert.Equal(prefab.Index, gate.Core.Parent);
        Assert.Equal(prefab.Index, trigger.Core.Parent);

        // The switch's TARGETS got the prefix too; an impulse to the prefab goes to its main object.
        world.Send(trigger.Index, new ObjectMessage(ObjectMessages.Impulse, 0, 0, 3));
        Assert.True(gate.IsRunning);
        world.Send(gate.Index, new ObjectMessage(ObjectMessages.Impulse, 0));
        Assert.False(gate.IsRunning);
        world.Send(prefab.Index, new ObjectMessage(ObjectMessages.Impulse, 1));
        Assert.True(gate.IsRunning);
    }

    private static ServerWorld World(params RegistryNode[] objects) => RoomOf(TestBsp.RoomWorld(Paths), "GameCampaign", objects);

    private static void Run(ServerWorld world, int ticks)
    {
        for (var i = 0; i < ticks; i++)
        {
            world.Simulate();
        }
    }

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 0.001f, $"expected {expected}, got {actual}");

    private static RegistryNode Node(string key, params (string Key, string Value)[] children) => TestWorld.Node(key, children);
}
