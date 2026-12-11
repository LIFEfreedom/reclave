using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Worlds;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class SiegeTests
{
    [Fact]
    public void SceneStartUnmountsMachineThenFreezesRider()
    {
        var world = World();
        var siege = Assert.IsType<SiegeObject>(world.FindRandom("machine"));
        var rider = Character(world, "0,0,1");
        world.Send(rider.Index, new ObjectMessage(GameMessages.Mount, siege.Index));
        Assert.Equal(rider.Index, siege.Rider);
        Assert.Equal(1, world.Send(rider.Index, new ObjectMessage(GameMessages.StartInGameCutscene)));
        Assert.Equal(-1, siege.Rider); Assert.Equal(ObjectFlags.None, rider.Core.Flags & CharacterFlags.Controlling);
        Assert.Equal(CharacterFlags.Immobile | CharacterFlags.Hidden, rider.Core.Flags & (CharacterFlags.Immobile | CharacterFlags.Hidden));
        Assert.Equal(1, rider.State.CutsceneMode);
    }

    private static readonly PathKey[][][] Paths =
    [
        [[new PathKey(0, new Vector3(0, 0, 10), Quaternion.Identity), new PathKey(1, new Vector3(100, 0, 10), Quaternion.Identity)]],
    ];

    [Fact]
    public void LevelMountRequestIsForwardedFromTheMachineToItsActivator()
    {
        var world = World();
        var siege = Assert.IsType<SiegeObject>(world.FindRandom("machine"));
        var rider = Character(world, "0,0,1");
        var other = Character(world, "0,20,1");
        var request = SimpleMessage.Parse("0x100F;machine;0;").Build(other.Index, rider.Index);

        Assert.Equal(1, world.Send(siege.Index, request));

        Assert.Equal(rider.Index, siege.Rider);
        Assert.True((rider.Core.Flags & CharacterFlags.Controlling) != 0);
        Assert.False((other.Core.Flags & CharacterFlags.Controlling) != 0);
        Assert.Equal(0, world.Send(siege.Index, request with { Param1 = -1 }));
    }

    [Fact]
    public void OneRiderChargesReleasesAndFiresTheEmitter()
    {
        var world = World();
        var siege = Assert.IsType<SiegeObject>(world.FindRandom("machine"));
        var rider = Character(world, "0,0,1");
        var second = Character(world, "0,20,1");

        Assert.Equal(1, world.Send(rider.Index, new ObjectMessage(GameMessages.Mount, siege.Index)));
        Assert.Equal(rider.Index, siege.Rider);
        Assert.True((rider.Core.Flags & CharacterFlags.Controlling) != 0);
        Assert.Equal(0, world.Send(second.Index, new ObjectMessage(GameMessages.Mount, siege.Index)));
        Assert.Equal(rider.Index, siege.Rider);
        Assert.Equal(rider.Index, siege.State.SiegeRider);
        Assert.Equal(ObjectFlags.None, second.Core.Flags & CharacterFlags.Controlling);

        Assert.True(rider.ProcessControl(ControlRecord.Look(0, short.MaxValue, short.MaxValue)));
        Assert.Equal(10 / 360f, siege.State.SiegeYaw, 5);
        Assert.Equal(10 / 360f, siege.State.SiegePitch, 5);
        Assert.True(world.WorldMatrix(siege.Index).M12 < 0);
        Assert.True(world.WorldMatrix(siege.Index).M13 > 0);

        Assert.True(rider.ProcessControl(ControlRecord.Buttons(ControlButtons.Attack)));
        world.Simulate();
        world.Simulate();
        Assert.Equal(1, siege.State.SiegeCharge);
        Assert.True(rider.ProcessControl(ControlRecord.Buttons(ControlButtons.None)));
        world.Simulate();

        var emitter = Assert.IsType<EmitterObject>(world[siege.Emitter]);
        var shot = Assert.Single(emitter.Emitted);
        var projectile = Assert.IsType<ProjectileObject>(world[world.Resolve(shot)]);
        Assert.Equal(siege.Emitter, projectile.Owner);
        Assert.Equal(20, projectile.Core.Velocity.Length(), 3);
        Assert.True(projectile.Core.Velocity.Y < 0);
        Assert.True(projectile.Core.Velocity.Z > 0);
    }

    [Fact]
    public void AutoChargeWaitsForAttackAndUsesTheEmittersOwnVelocityAfterEachReload()
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(),
            new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld("Siege", [
            TestWorld.Node("gun", ("CLASSNAME", "Emitter"), ("TARGETNAME", "gun"),
                ("PARENT", "machine"), ("SPAWN", "Projectile"), ("VELOCITY", "100")),
            TestWorld.Node("machine", ("CLASSNAME", "Siege"), ("TARGETNAME", "machine"),
                ("EMITTER", "gun"), ("SIEGEFLAGS", "autocharge"),
                ("CHARGEDURATION", "0.1"), ("RELEASEDURATION", "0"), ("RELOADDURATION", "0.1")),
        ]);
        var siege = Assert.IsType<SiegeObject>(world.FindRandom("machine"));
        var emitter = Assert.IsType<EmitterObject>(world[siege.Emitter]);
        var rider = Character(world, "0,0,1");
        world.Send(rider.Index, new ObjectMessage(GameMessages.Mount, siege.Index));
        for (var shot = 0; shot < 2; shot++)
        {
            for (var tick = 0; tick < 40; tick++)
            {
                rider.ProcessControl(ControlRecord.Buttons(ControlButtons.None));
                world.Simulate();
            }

            Assert.Equal(shot, emitter.TotalEmitted);
            Assert.Equal(1, siege.State.SiegePhase);
            Assert.Equal(1, siege.State.SiegeCharge);
            rider.ProcessControl(ControlRecord.Buttons(ControlButtons.Attack));
            rider.ProcessControl(ControlRecord.Buttons(ControlButtons.None));
            world.Simulate();
            Assert.Equal(shot + 1, emitter.TotalEmitted);
            var projectile = Assert.IsType<ProjectileObject>(world[world.Resolve(emitter.Emitted[^1])]);
            Assert.Equal(siege.Emitter, projectile.Owner);
            Assert.Equal(new Vector3(100, 0, 0), projectile.Core.Velocity);
        }
    }

    // ReviewV10 W-5: a machine left in the middle of its charge froze there, and fired the next rider's
    // first tick. GC:1005C620, 1005D050: it goes on by itself, and a controlled charge is let go with the rider.
    [Theory]
    [InlineData("0", 1, 1f)]
    [InlineData("controlledcharge", 1, null)]
    [InlineData("autocharge", 0, 0f)]
    public void AMachineLeftInTheMiddleOfItsChargeGoesOnByItself(string flags, int shots, float? charge)
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(),
            new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld("Siege", [
            TestWorld.Node("gun", ("CLASSNAME", "Emitter"), ("TARGETNAME", "gun"),
                ("PARENT", "machine"), ("SPAWN", "Projectile"), ("VELOCITY", "100")),
            TestWorld.Node("machine", ("CLASSNAME", "Siege"), ("TARGETNAME", "machine"),
                ("EMITTER", "gun"), ("SIEGEFLAGS", flags),
                ("CHARGEDURATION", "1"), ("RELEASEDURATION", "0.1"), ("RELOADDURATION", "0.1")),
        ]);
        var siege = Assert.IsType<SiegeObject>(world.FindRandom("machine"));
        var emitter = Assert.IsType<EmitterObject>(world[siege.Emitter]);
        var first = Character(world, "0,0,1");
        world.Send(first.Index, new ObjectMessage(GameMessages.Mount, siege.Index));
        first.ProcessControl(ControlRecord.Buttons(ControlButtons.Attack));
        for (var tick = 0; tick < 5; tick++) { world.Simulate(); }
        Assert.Equal(1, siege.State.SiegePhase);
        first.ProcessControl(ControlRecord.Buttons(ControlButtons.Attack | ControlButtons.Attack2));
        Assert.Equal(-1, siege.Rider);

        for (var tick = 0; tick < 60; tick++) { world.Simulate(); }
        Assert.Equal(shots, emitter.TotalEmitted);
        if (charge is { } full) { Assert.Equal(full, siege.State.SiegeReleaseCharge); }
        else { Assert.InRange(siege.State.SiegeReleaseCharge, 0.01f, 0.9f); }

        var second = Character(world, "0,20,1");
        world.Send(second.Index, new ObjectMessage(GameMessages.Mount, siege.Index));
        Assert.Equal(second.Index, siege.Rider);
        for (var tick = 0; tick < 60; tick++) { world.Simulate(); }
        Assert.Equal(shots, emitter.TotalEmitted);
    }

    [Fact]
    public void HoldingAttackCompletesTheChargeWithoutAnotherButtonRecord()
    {
        var world = World("0.2");
        var siege = Assert.IsType<SiegeObject>(world.FindRandom("machine"));
        var rider = Character(world, "0,0,1");
        world.Send(rider.Index, new ObjectMessage(GameMessages.Mount, siege.Index));
        rider.ProcessControl(ControlRecord.Buttons(ControlButtons.Attack));
        for (var tick = 0; tick < 5; tick++) world.Simulate();
        var emitter = Assert.IsType<EmitterObject>(world[siege.Emitter]);
        Assert.Equal(1, emitter.TotalEmitted);
        Assert.Equal(1, siege.State.SiegeReleaseCharge);
        rider.ProcessControl(ControlRecord.Buttons(ControlButtons.None));
        for (var tick = 0; tick < 20; tick++) world.Simulate();
        Assert.Equal(1, emitter.TotalEmitted);
    }

    // ReviewV2 #141: the shot (MSG_FIRE first) reaches every live object named EMITTER at
    // the moment of the shot, never a single slot index stored when the world spawned.
    [Fact]
    public void FireHitsEveryLiveEmitterAfterFireMessages()
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(),
            new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld("Siege", [
            TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0")),
            TestWorld.Node("gun1", ("CLASSNAME", "Emitter"), ("TARGETNAME", "gun"),
                ("PARENT", "machine"), ("SPAWN", "Projectile"), ("QUANTITY", "1")),
            TestWorld.Node("gun2", ("CLASSNAME", "Emitter"), ("TARGETNAME", "gun"),
                ("PARENT", "machine"), ("SPAWN", "Projectile"), ("QUANTITY", "1")),
            TestWorld.Node("receiver", ("CLASSNAME", "Probe"), ("TARGETNAME", "receiver")),
            TestWorld.Node("machine", ("CLASSNAME", "Siege"), ("TARGETNAME", "machine"),
                ("EMITTER", "gun"), ("SIEGEFLAGS", "controlledcharge"), ("LIMITX", "10"), ("LIMITY", "10"),
                ("CHARGEDURATION", "0.1"), ("RELEASEDURATION", "0"), ("RELOADDURATION", "0.1"),
                ("MINEMITTERVELOCITY", "5"), ("MAXEMITTERVELOCITY", "20"),
                ("MSG_FIRE", "0x4000;receiver;0;")),
        ]);
        var siege = Assert.IsType<SiegeObject>(world.FindRandom("machine"));
        var guns = world.FindAll("gun").Cast<EmitterObject>().ToList();
        Assert.Equal(2, guns.Count);
        var receiver = Assert.IsType<ProbeObject>(world.FindRandom("receiver"));
        var rider = Character(world, "0,0,1");
        world.Send(rider.Index, new ObjectMessage(GameMessages.Mount, siege.Index));

        var log = new List<(int Target, int Code)>();
        world.DiagnosticMessage = (target, message) => log.Add((target, message.Code));
        for (var tick = 0; tick < 15 && (guns[0].TotalEmitted < 1 || guns[1].TotalEmitted < 1); tick++)
        {
            rider.ProcessControl(ControlRecord.Buttons(ControlButtons.Attack));
            world.Simulate();
        }

        rider.ProcessControl(ControlRecord.Buttons(ControlButtons.None));
        Assert.Equal([1, 1], [guns[0].TotalEmitted, guns[1].TotalEmitted]);
        var fired = log.FindIndex(entry => entry.Target == receiver.Index);
        var firstShot = log.FindIndex(entry => entry.Target == guns[0].Index || entry.Target == guns[1].Index);
        Assert.True(fired >= 0 && fired < firstShot);

        world.Destroy(guns[0].Index);
        for (var tick = 0; tick < 15 && guns[1].TotalEmitted < 2; tick++)
        {
            rider.ProcessControl(ControlRecord.Buttons(ControlButtons.Attack));
            world.Simulate();
        }

        rider.ProcessControl(ControlRecord.Buttons(ControlButtons.None));
        Assert.Equal(1, guns[0].TotalEmitted);
        Assert.Equal(2, guns[1].TotalEmitted);
    }

    [Fact]
    public void AttackTwoAndDeathBothReleaseTheMachine()
    {
        var world = World();
        var siege = Assert.IsType<SiegeObject>(world.FindRandom("machine"));
        var rider = Character(world, "0,0,1");

        world.Send(rider.Index, new ObjectMessage(GameMessages.Mount, siege.Index));
        rider.ProcessControl(ControlRecord.Buttons(ControlButtons.Attack2));
        Assert.Equal(-1, siege.Rider);
        Assert.Equal(ObjectFlags.None, rider.Core.Flags & CharacterFlags.Controlling);

        world.Send(rider.Index, new ObjectMessage(GameMessages.Mount, siege.Index));
        rider.Die(-1, DamageType.None);
        Assert.Equal(-1, siege.Rider);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeathAndTelefragSendUnmountAndLeaveTheRespawnedPlayerVisible(bool telefrag)
    {
        using var game = GamePlay.In([], 0, null, "0,0,1",
            TestWorld.Node("receiver", ("CLASSNAME", "Probe"), ("TARGETNAME", "receiver")),
            TestWorld.Node("machine", ("CLASSNAME", "Siege"), ("TARGETNAME", "machine"),
                ("MSG_MOUNT", "0x1018;$activator;0;"), ("MSG_UNMOUNT", "0x4000;receiver;0;")));
        var world = game.Server;
        var siege = Assert.IsType<SiegeObject>(world.FindRandom("machine"));
        var receiver = Assert.IsType<ProbeObject>(world.FindRandom("receiver"));
        var rider = Assert.IsType<CharacterObject>(world[world.Players[0]!.Object]);
        Assert.Equal(1, world.Send(rider.Index, new ObjectMessage(GameMessages.Mount, siege.Index)));
        Assert.Equal(0, rider.State.Opacity);

        if (telefrag) world.Send(rider.Index, new ObjectMessage(GameMessages.Telefrag, Sender: siege.Index));
        else rider.Die(-1, DamageType.None);

        Assert.True(rider.IsDead);
        Assert.Equal(-1, siege.Rider);
        Assert.Equal(0, siege.State.SiegeRider);
        Assert.Equal(ObjectFlags.None, rider.Core.Flags & CharacterFlags.Controlling);
        Assert.Equal(255, rider.State.Opacity);
        var unmount = Assert.Single(receiver.Messages, message => message.Code == 0x4000);
        Assert.Equal(rider.Index, unmount.Param1);

        world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(GameMessages.RespawnRequest, rider.PlayerNumber));
        game.Frame();
        game.Frame();

        var respawned = Assert.IsType<CharacterObject>(world[world.Players[0]!.Object]);
        Assert.NotSame(rider, respawned);
        Assert.False(respawned.IsDead);
        Assert.Equal(255, respawned.State.Opacity);
        Assert.Equal(ObjectFlags.None, respawned.Core.Flags
            & (CharacterFlags.Controlling | CharacterFlags.Immobile | CharacterFlags.Hidden));
        Assert.Equal(1, world.Send(respawned.Index, new ObjectMessage(GameMessages.Mount, siege.Index)));
    }

    [Fact]
    public void ZeroMountOnAnUnmountedCharacterDoesNotChangeItsState()
    {
        var world = World();
        var rider = Character(world, "0,0,1");
        rider.Core.Flags |= CharacterFlags.Immobile | CharacterFlags.Hidden;
        rider.State.Opacity = 64;
        var flags = rider.Core.Flags;

        Assert.Equal(0, world.Send(rider.Index, new ObjectMessage(GameMessages.Mount, 0)));

        Assert.Equal(flags, rider.Core.Flags);
        Assert.Equal(64, rider.State.Opacity);
    }

    [Fact]
    public void MountMessagesUseTheNewRiderAsActivator()
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(),
            new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld("Siege", [
            TestWorld.Node("receiver", ("CLASSNAME", "Probe"), ("TARGETNAME", "receiver")),
            TestWorld.Node("machine", ("CLASSNAME", "Siege"), ("TARGETNAME", "machine"),
                ("MSG_MOUNT", "0x4000;receiver;0;"), ("MSG_MOUNT1", "0x1018;$activator;0;")),
        ]);
        var siege = Assert.IsType<SiegeObject>(world.FindRandom("machine"));
        var receiver = Assert.IsType<ProbeObject>(world.FindRandom("receiver"));
        var first = Character(world, "0,0,1");
        var next = Character(world, "0,20,1");

        Assert.Equal(1, world.Send(first.Index, new ObjectMessage(GameMessages.Mount, siege.Index)));
        Assert.Equal(0, first.State.Opacity);
        first.ProcessControl(ControlRecord.Buttons(ControlButtons.Attack2));
        Assert.Equal(1, world.Send(next.Index, new ObjectMessage(GameMessages.Mount, siege.Index)));

        Assert.Equal(next.Index, siege.Rider);
        Assert.Equal(0, next.State.Opacity);
        Assert.Equal(new[] { first.Index, next.Index }, receiver.Messages
            .Where(message => message.Code == 0x4000).Select(message => message.Param1));
    }

    [Fact]
    public void ZeroChargeDurationFiresWithFullFiniteVelocity()
    {
        var world = World("0");
        var siege = Assert.IsType<SiegeObject>(world.FindRandom("machine"));
        var rider = Character(world, "0,0,1");
        world.Send(rider.Index, new ObjectMessage(GameMessages.Mount, siege.Index));
        rider.ProcessControl(ControlRecord.Buttons(ControlButtons.Attack));
        Assert.Equal(1, siege.State.SiegeCharge);
        var charging = siege.State;
        charging.SiegePhase = 1;
        Assert.Equal(1, charging.SiegeEngineTime(charging.SiegePhaseTick));
        world.Simulate();
        rider.ProcessControl(ControlRecord.Buttons(ControlButtons.None));

        Assert.Equal(1, siege.State.SiegeReleaseCharge);
        var emitter = Assert.IsType<EmitterObject>(world[siege.Emitter]);
        var shot = Assert.Single(emitter.Emitted);
        Assert.Equal(20, world[world.Resolve(shot)]!.Core.Velocity.Length(), 3);
    }

    [Fact]
    public void LockPlayerKeepsTheRiderAndAnEmptyMachineCentersItself()
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(),
            new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld("Siege", [
            TestWorld.Node("machine", ("CLASSNAME", "Siege"), ("TARGETNAME", "machine"),
                ("SIEGEFLAGS", "lockplayer"), ("LIMITX", "10"), ("LIMITY", "10")),
        ]);
        var siege = Assert.IsType<SiegeObject>(world.FindRandom("machine"));
        var rider = Character(world, "0,0,1");
        world.Send(rider.Index, new ObjectMessage(GameMessages.Mount, siege.Index));
        rider.ProcessControl(ControlRecord.Look(0, short.MaxValue, short.MaxValue));

        rider.ProcessControl(ControlRecord.Buttons(ControlButtons.Attack2));
        Assert.Equal(rider.Index, siege.Rider);

        rider.Die(-1, DamageType.None);
        Assert.Equal(-1, siege.Rider);
        for (var i = 0; i < 3; i++)
        {
            world.Simulate();
        }

        Assert.Equal(0, siege.State.SiegeYaw);
        Assert.Equal(0, siege.State.SiegePitch);
    }

    [Fact]
    public void APrefabSiegeResolvesItsPrefixedEmitter()
    {
        var files = TestWorld.Files();
        files.AddWorld("Siege.xw", TestBsp.RoomWorld());
        files.AddWorld(@"Prefab\Siege.xw", TestBsp.RoomWorld(
            [("CLASSNAME", "WORLDSPAWN")],
            [("CLASSNAME", "Emitter"), ("TARGETNAME", "gun"), ("SPAWN", "Projectile"), ("QUANTITY", "1")],
            [("CLASSNAME", "Siege"), ("TARGETNAME", "machine"), ("EMITTER", "gun")]));
        var world = new ServerWorld(TestWorld.ServerClasses(), files,
            new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld("Siege", [
            TestWorld.Node("prefab", ("CLASSNAME", "prefab"), ("TARGETNAME", "thing"),
                ("PREFAB", @"Prefab\Siege"), ("MAINENTITY", "machine")),
        ]);

        var prefab = world.FindAll("THING")[0];
        var siege = Assert.IsType<SiegeObject>(world.FindAll(prefab.Index + "_MACHINE").Single());
        var emitter = Assert.IsType<EmitterObject>(world[siege.Emitter]);

        Assert.Same(world.FindAll(prefab.Index + "_GUN").Single(), emitter);
    }

    [Fact]
    public void TurningAParentedSiegeKeepsItsWorldPosition()
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(),
            new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld("Siege", [
            TestWorld.Node("base", ("CLASSNAME", "Counter"), ("TARGETNAME", "base"), ("ORIGIN", "100,0,0")),
            TestWorld.Node("machine", ("CLASSNAME", "Siege"), ("TARGETNAME", "machine"),
                ("PARENT", "base"), ("ORIGIN", "110,0,0"), ("LIMITX", "10"), ("LIMITY", "10")),
        ]);
        var siege = Assert.IsType<SiegeObject>(world.FindRandom("machine"));
        var rider = Character(world, "110,0,1");
        var before = world.WorldMatrix(siege.Index).Translation;

        world.Send(rider.Index, new ObjectMessage(GameMessages.Mount, siege.Index));
        rider.ProcessControl(ControlRecord.Look(0, short.MaxValue, short.MaxValue));

        Assert.Equal(before, world.WorldMatrix(siege.Index).Translation);
    }

    [Fact]
    public void EngineTimeChargesAndAcceleratesItsRelease()
    {
        var state = new AttachState { SiegePhase = 1, SiegePhaseTick = 10, SiegeChargeDuration = 20 };
        Assert.Equal(0.5f, state.SiegeEngineTime(20), 5);

        state.SiegePhase = 2;
        state.SiegePhaseTick = 30;
        state.SiegeReleaseDuration = 20;
        state.SiegeReleaseCharge = 0.8f;
        Assert.Equal(0.4f, state.SiegeEngineTime(40), 5);

        state.SiegeAcceleratedRelease = 1;
        Assert.Equal(0.75f, state.SiegeEngineTime(40), 5);
    }

    [Fact]
    public void ResolvedPathElementIsReusedWithoutAllocating()
    {
        // ReviewV4 #242 (#151): a drawn path object resolves its path element on every
        // frame (two string cuts in AttachPaths.Find); the answer stands with the world's
        // resources, so a repeat hands back the same element and allocates nothing.
        var files = TestWorld.Files();
        files.AddWorld("Synthetic.xw", TestBsp.RoomWorld(Paths));
        using var harness = new Harness(1, files: files, level:
        [
            TestWorld.Node("arm", ("CLASSNAME", "engine_path"), ("TARGETNAME", "arm"),
                ("BSPMODELINDEX", "0"), ("RESOURCEDATA", "0")),
            TestWorld.Node("machine", ("CLASSNAME", "Siege"), ("TARGETNAME", "machine"),
                ("ENGINES", "arm"), ("SIEGEFLAGS", "controlledcharge"),
                ("CHARGEDURATION", "0.2"), ("RELEASEDURATION", "0.2")),
        ]);
        harness.Load();
        harness.Frame();

        var arm = Assert.IsType<EnginePathObject>(harness.World.FindRandom("arm"));
        var client = harness.Clients[0].World;
        var copy = client[arm.Index]!;
        var view = Assert.IsType<AttachClient>(copy.Class).View(copy);
        var attach = client.AttachWorld();
        var element = attach.Path(view.State.PathResource, copy.Core.Anim0);
        Assert.NotNull(element);

        var (silent, report) = FrameAllocationTests.Measure(() => Assert.Same(element, attach.Path(view.State.PathResource, copy.Core.Anim0)), warmup: 100);
        Assert.True(silent, report);
    }

    // The same machine in another world, its arm's path going the other way.
    private static readonly PathKey[][][] OtherPaths =
    [
        [[new PathKey(0, new Vector3(0, 0, 10), Quaternion.Identity), new PathKey(1, new Vector3(-100, 0, 10), Quaternion.Identity)]],
    ];

    private static List<RegistryNode> ArmLevel() =>
    [
        TestWorld.Node("arm", ("CLASSNAME", "engine_path"), ("TARGETNAME", "arm"),
            ("BSPMODELINDEX", "0"), ("RESOURCEDATA", "0")),
        TestWorld.Node("machine", ("CLASSNAME", "Siege"), ("TARGETNAME", "machine"),
            ("ENGINES", "arm"), ("SIEGEFLAGS", "controlledcharge"),
            ("CHARGEDURATION", "0.2"), ("RELEASEDURATION", "0.2")),
    ];

    // The arm's path resource on both sides and the element each side's attach world resolves.
    private static (int ServerResource, int ClientResource, PathElement? Server, PathElement? Client) ResolvedArm(Harness harness)
    {
        var arm = Assert.IsType<EnginePathObject>(harness.World.FindRandom("arm"));
        var serverResource = arm.View.State.PathResource;
        var server = harness.World.AttachWorld().Path(serverResource, arm.Core.Anim0);
        var client = harness.Clients[0].World;
        var copy = client[arm.Index]!;
        var clientResource = Assert.IsType<AttachClient>(copy.Class).View(copy).State.PathResource;
        return (serverResource, clientResource, server, client.AttachWorld().Path(clientResource, copy.Core.Anim0));
    }

    [Fact]
    public void ResolvedPathElementBelongsToItsWorld()
    {
        // ReviewV7 D7-2: resource numbers start over with each world, while the server's and
        // the client's attach worlds live through ChangeWorld/BeginWorld - the same number in
        // the next world must name that world's path, not the element kept from the last.
        var files = TestWorld.Files();
        files.AddWorld("Synthetic.xw", TestBsp.RoomWorld(Paths));
        files.AddWorld("Second.xw", TestBsp.RoomWorld(OtherPaths));
        using var harness = new Harness(1, files: files, level: ArmLevel());
        harness.Load();
        harness.Frame();
        var first = ResolvedArm(harness);
        Assert.Equal(new Vector3(100, 0, 10), first.Server!.Sequences[0][^1].Position);
        Assert.Equal(new Vector3(100, 0, 10), first.Client!.Sequences[0][^1].Position);

        harness.World.ChangeWorld("Second", ArmLevel());
        for (var i = 0; i < 20 && harness.Clients[0].World.WorldName != "Second"; i++) { harness.Frame(0); }
        harness.Load();
        harness.Frame();
        var second = ResolvedArm(harness);

        // The case the cache got wrong: the very same numbers on both sides.
        Assert.Equal(first.ServerResource, second.ServerResource);
        Assert.Equal(first.ClientResource, second.ClientResource);
        Assert.Equal(new Vector3(-100, 0, 10), second.Server!.Sequences[0][^1].Position);
        Assert.Equal(new Vector3(-100, 0, 10), second.Client!.Sequences[0][^1].Position);
    }

    [Fact]
    public void ResolvedPathElementFollowsANumberSetLater()
    {
        // ReviewV7 D7-2: a client's table may set a number after an object asked for it;
        // the empty answer under no name is not kept for the name that comes.
        var files = TestWorld.Files();
        files.AddWorld("Synthetic.xw", TestBsp.RoomWorld(Paths));
        var resources = new MapResources("Synthetic");
        var cache = new PathElementCache();

        Assert.Null(cache.Find(files, resources, 5, 0));
        resources.Set(5, ResourceClass.WorldData, "XWD:Synthetic.XW:0");
        var element = cache.Find(files, resources, 5, 0);

        Assert.NotNull(element);
        Assert.Equal(new Vector3(100, 0, 10), element.Sequences[0][^1].Position);
    }

    [Fact]
    public void EnginePartsFollowTheReplicatedSiegeTime()
    {
        var files = TestWorld.Files();
        files.AddWorld("Synthetic.xw", TestBsp.RoomWorld(Paths));
        using var harness = new Harness(1, files: files, level:
        [
            TestWorld.Node("arm", ("CLASSNAME", "engine_path"), ("TARGETNAME", "arm"),
                ("BSPMODELINDEX", "0"), ("RESOURCEDATA", "0")),
            TestWorld.Node("machine", ("CLASSNAME", "Siege"), ("TARGETNAME", "machine"),
                ("ENGINES", "arm"), ("SIEGEFLAGS", "controlledcharge"),
                ("CHARGEDURATION", "0.2"), ("RELEASEDURATION", "0.2")),
        ]);
        harness.Load();
        var arm = Assert.IsType<EnginePathObject>(harness.World.FindRandom("arm"));
        var siege = Assert.IsType<SiegeObject>(harness.World.FindRandom("machine"));
        var rider = Character(harness.World, "0,0,1");

        Assert.Equal(1, harness.World.Send(rider.Index, new ObjectMessage(GameMessages.Mount, siege.Index)));
        harness.World.Send(siege.Index, new ObjectMessage(GameMessages.SiegeControl, Sender: rider.Index,
            Data: ControlRecord.Buttons(ControlButtons.Attack)));
        harness.Frame();

        var client = harness.Clients[0].World;
        Assert.InRange(arm.CurrentMatrix.Translation.X, 24.9f, 25.1f);
        Assert.True(Vector3.Distance(arm.CurrentMatrix.Translation, client[arm.Index]!.WorldMatrix.Translation) < 0.001f);

        harness.World.Send(siege.Index, new ObjectMessage(GameMessages.SiegeControl, Sender: rider.Index,
            Data: ControlRecord.Buttons(ControlButtons.None)));
        harness.Frame();

        Assert.InRange(arm.CurrentMatrix.Translation.X, 18.6f, 18.9f);
        Assert.True(Vector3.Distance(arm.CurrentMatrix.Translation, client[arm.Index]!.WorldMatrix.Translation) < 0.001f);
    }

    [Fact]
    public void LocalRiderLooksFromThePredictedSiegeCamera()
    {
        using var game = GamePlay.In([], 0, null, "0,0,1",
            TestWorld.Node("machine", ("CLASSNAME", "Siege"), ("TARGETNAME", "machine"),
                ("CAMERA", "machine"), ("LIMITX", "10"), ("LIMITY", "10")));
        var siege = Assert.IsType<SiegeObject>(game.Server.FindRandom("machine"));
        var rider = game.Server.Players[0]!.Object;
        Assert.Equal(1, game.Server.Send(rider, new ObjectMessage(GameMessages.Mount, siege.Index)));
        game.Frame();

        var server = game.Server.WorldMatrix(siege.Index);
        Assert.True(game.Client.TryGetCamera(out var before));
        Assert.Equal(server, before.Matrix);

        game.Input.Look(1000, -1000);
        game.Frame(ticks: 0);

        Assert.Equal(server, game.Server.WorldMatrix(siege.Index));
        Assert.True(game.Client.TryGetCamera(out var predicted));
        var limit = 10 / 360f;
        var expected = Matrix4x4.CreateRotationY(-limit * MathF.Tau)
            * Matrix4x4.CreateRotationZ(-limit * MathF.Tau)
            * server;
        Assert.True(AttachMotion.Equal(expected, predicted.Matrix, 0.0001f), $"{predicted.Matrix}");
    }

    [Fact]
    public void RiderInterestLooksFromTheCurrentSiegeCamera()
    {
        using var game = GamePlay.In([], 0, TestBsp.Corridor(), "-200,0,50",
            TestWorld.Node("camera", ("CLASSNAME", "Counter"), ("TARGETNAME", "camera"), ("ORIGIN", "-200,20,50")),
            TestWorld.Node("seen", ("CLASSNAME", "Counter"), ("TARGETNAME", "seen"), ("ORIGIN", "200,40,50")),
            TestWorld.Node("machine", ("CLASSNAME", "Siege"), ("TARGETNAME", "machine"),
                ("CAMERA", "camera"), ("ORIGIN", "-200,20,50")));
        var rider = game.Server.Players[0]!.Object;
        var siege = Assert.IsType<SiegeObject>(game.Server.FindRandom("machine"));
        var camera = game.Server.FindRandom("camera")!.Index;
        var seen = game.Server.FindRandom("seen")!.Index;
        Assert.Equal(1, game.Server.Send(rider, new ObjectMessage(GameMessages.Mount, siege.Index)));
        for (var tick = 0; tick <= SessionInterest.Delay; tick++)
        {
            game.Frame();
        }

        Assert.Null(game.Client[seen]);
        game.Server.Physics.PlaceAt(camera, new Vector3(200, 0, 50));
        game.Frame();

        Assert.NotNull(game.Client[seen]);
        Assert.NotNull(game.Client[siege.Index]);
        Assert.NotNull(game.Client[siege.State.SiegeCamera]);
    }

    [Fact]
    public void NumberedFireMessagesDriveAnEmitterWithoutAnEmitterKey()
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(),
            new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld("Siege", [
            TestWorld.Node("gun", ("CLASSNAME", "Emitter"), ("TARGETNAME", "gun"),
                ("SPAWN", "Projectile")),
            TestWorld.Node("machine", ("CLASSNAME", "Siege"), ("TARGETNAME", "machine"),
                ("CHARGEDURATION", "0"), ("RELEASEDURATION", "0"),
                ("MSG_FIRE0", "0x110;gun;0;"), ("MSG_FIRE1", "0x110;gun;0;")),
        ]);
        var siege = Assert.IsType<SiegeObject>(world.FindRandom("machine"));
        var emitter = Assert.IsType<EmitterObject>(world.FindRandom("gun"));
        var rider = Character(world, "0,0,1");

        world.Send(rider.Index, new ObjectMessage(GameMessages.Mount, siege.Index));
        world.Send(siege.Index, new ObjectMessage(GameMessages.SiegeControl, Sender: rider.Index,
            Data: ControlRecord.Buttons(ControlButtons.Attack)));
        world.Send(siege.Index, new ObjectMessage(GameMessages.SiegeControl, Sender: rider.Index,
            Data: ControlRecord.Buttons(ControlButtons.None)));
        world.Simulate();

        Assert.Equal(2, emitter.Emitted.Count);
        Assert.Equal(2, emitter.TotalEmitted);
    }

    [Fact]
    public void ExcludedMaximumChargeMessagesDoNotFireButReleaseStillDoes()
    {
        var world = World();
        var siege = Assert.IsType<SiegeObject>(world.FindRandom("machine"));
        var emitter = Assert.IsType<EmitterObject>(world.FindRandom("gun"));
        ServerWorld.EvalKey(siege, new Reclave.Formats.Registry.RegistryNode("MSG_MAXCHARGE", "0x110;gun;0;"));
        ServerWorld.EvalKey(siege, new Reclave.Formats.Registry.RegistryNode("SIEGEFLAGS", "autocharge"));
        var rider = Character(world, "0,0,1");
        world.Send(rider.Index, new ObjectMessage(GameMessages.Mount, siege.Index));
        for (var tick = 0; tick < 10; tick++) world.Simulate();

        Assert.Equal(1, siege.State.SiegePhase);
        Assert.Equal(1, siege.State.SiegeCharge);
        Assert.Equal(0, emitter.TotalEmitted);
        world.Send(siege.Index, new ObjectMessage(GameMessages.SiegeControl, Sender: rider.Index,
            Data: ControlRecord.Buttons(ControlButtons.Attack)));
        world.Send(siege.Index, new ObjectMessage(GameMessages.SiegeControl, Sender: rider.Index,
            Data: ControlRecord.Buttons(ControlButtons.None)));
        world.Simulate();
        Assert.Equal(1, emitter.TotalEmitted);
        Assert.Single(emitter.Emitted);
    }

    private static ServerWorld World(string chargeDuration = "0.1")
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(),
            new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld("Siege", [
            TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0")),
            TestWorld.Node("gun", ("CLASSNAME", "Emitter"), ("TARGETNAME", "gun"),
                ("PARENT", "machine"), ("SPAWN", "Projectile"), ("QUANTITY", "1")),
            TestWorld.Node("machine", ("CLASSNAME", "Siege"), ("TARGETNAME", "machine"),
                ("EMITTER", "gun"), ("SIEGEFLAGS", "controlledcharge"), ("LIMITX", "10"), ("LIMITY", "10"),
                ("CHARGEDURATION", chargeDuration), ("RELEASEDURATION", "0"), ("RELOADDURATION", "0.1"),
                ("MINEMITTERVELOCITY", "5"), ("MAXEMITTERVELOCITY", "20")),
        ]);
        return world;
    }

    private static CharacterObject Character(ServerWorld world, string origin)
    {
        var keys = TestWorld.Node("character", ("CLASSNAME", "Character"), ("ORIGIN", origin),
            ("PHYS_WIDTH", "13"), ("AI_ACTIVATED", "1"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"), ("ATTRIB_HEALTH", "100"),
            ("ATTRIB_MAXHEALTH", "100"));
        rpg.Value = "char";
        keys.Add(rpg);
        return Assert.IsType<CharacterObject>(world[world.Create(keys)]);
    }
}
