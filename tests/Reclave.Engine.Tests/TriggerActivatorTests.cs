using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Worlds;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Protocol;
using Xunit;

namespace Reclave.Engine.Tests;

// ReviewV2 #141: triggers and attachments address their activators by generation-safe reference,
// never by a raw slot index that a freed slot can reuse.
public sealed class TriggerActivatorTests
{
    [Fact]
    public void AidieDoesNotDamageAnObjectReusingAFreedSlot()
    {
        var world = World(TestWorld.Node("aidie", ("CLASSNAME", "Trigger_AIDie"), ("TARGETNAME", "aidie"),
            ("ACTIVATIONDELAY", "0"), ("VELOCITY", "0,0,100"),
            ("ORIGIN", "500,0,1")));
        var trigger = Assert.IsType<TriggerAiDieObject>(world.FindRandom("aidie"));
        var npc = Npc(world, "0,0,1");
        world.Send(trigger.Index, new ObjectMessage(GameMessages.TriggerTouch, npc.Index));
        for (var i = 0; i < 4; i++)
        {
            world.Simulate();
        }

        Assert.True(npc.State.Health < 100);
        var slot = npc.Index;
        world.Destroy(slot);
        var next = Npc(world, "0,0,1");
        Assert.Equal(slot, next.Index);
        for (var i = 0; i < 4; i++)
        {
            world.Simulate();
        }

        Assert.Equal(100, next.State.Health);
    }

    [Fact]
    public void TouchFiresTheTriggerWithTheToucherAsActivator()
    {
        // ReviewV6 #285 (W6-5): a touch (Intersection/TriggerTouch) fires trigger_ext
        // with the toucher as the activator its targets see.
        var world = World(
            TestWorld.Node("probe", ("CLASSNAME", "Probe"), ("TARGETNAME", "probe")),
            TestWorld.Node("gate", ("CLASSNAME", "trigger_ext"), ("TARGETNAME", "gate"), ("TARGETS", "probe"), ("IMPULSE", "1")));
        var probe = Assert.IsType<ProbeObject>(world.FindRandom("probe"));
        var trigger = Assert.IsType<TriggerExtObject>(world.FindRandom("gate"));
        var npc = Npc(world, "0,0,1");
        world.Send(trigger.Index, new ObjectMessage(GameMessages.TriggerTouch, npc.Index));
        var message = Assert.Single(probe.Messages);
        Assert.Equal(ObjectMessages.Impulse, message.Code);
        Assert.Equal(npc.Index, message.Sender);
    }

    [Fact]
    public void AidieSkipsATargetThatBecameAPlayer()
    {
        var world = World(TestWorld.Node("aidie", ("CLASSNAME", "Trigger_AIDie"), ("TARGETNAME", "aidie"),
            ("ACTIVATIONDELAY", "0"), ("VELOCITY", "0,0,100"),
            ("ORIGIN", "500,0,1")));
        var trigger = Assert.IsType<TriggerAiDieObject>(world.FindRandom("aidie"));
        var npc = Npc(world, "0,0,1");
        world.Send(trigger.Index, new ObjectMessage(GameMessages.TriggerTouch, npc.Index));
        world.Simulate();
        Assert.True(npc.Core.Velocity != Vector3.Zero);

        // Possession marks the character with the Player flag, as the game flow does.
        npc.Core.Collision |= CollisionFlags.Player;
        world.Physics.SetVelocity(npc.Index, Vector3.Zero);
        world.Simulate();
        world.Simulate();
        Assert.Equal(Vector3.Zero, npc.Core.Velocity);
    }


    // ReviewV3 W-7: a target that became a player must not keep its aidie entry across the
    // possession — ACTIVATIONDELAY restarts when it stops being a player.
    [Fact]
    public void AidieDropsAStaleEntryForATargetThatBecameAPlayer()
    {
        var world = World(TestWorld.Node("aidie", ("CLASSNAME", "Trigger_AIDie"), ("TARGETNAME", "aidie"),
            ("ACTIVATIONDELAY", "1"),
            ("ORIGIN", "500,0,1")));
        var trigger = Assert.IsType<TriggerAiDieObject>(world.FindRandom("aidie"));
        var npc = Npc(world, "0,0,1");
        for (var i = 0; i < 5; i++)
        {
            world.Send(trigger.Index, new ObjectMessage(GameMessages.TriggerTouch, npc.Index));
            world.Simulate();
        }
        Assert.Equal(100, npc.State.Health);

        // Possession marks the character with the Player flag, as the game flow does;
        // the stale entry must go away while the target is a player.
        npc.Core.Collision |= CollisionFlags.Player;
        for (var i = 0; i < 30; i++)
        {
            world.Simulate();
        }

        // Back to an NPC: the delay restarts instead of firing from the old first tick.
        npc.Core.Collision &= ~CollisionFlags.Player;
        for (var i = 0; i < 5; i++)
        {
            world.Send(trigger.Index, new ObjectMessage(GameMessages.TriggerTouch, npc.Index));
            world.Simulate();
        }
        Assert.Equal(100, npc.State.Health);

        // ...and the trigger still drowns after the fresh delay.
        for (var i = 0; i < 25; i++)
        {
            world.Send(trigger.Index, new ObjectMessage(GameMessages.TriggerTouch, npc.Index));
            world.Simulate();
        }
        Assert.True(npc.State.Health < 100);
    }

    // The data's trigger_aidie carry neither ACTIVE nor ACTIVATIONDELAY: the class defaults must
    // still drown a character staying in, after the default 40 ticks (GC:1006BFC0).
    [Fact]
    public void AidieWithClassDefaultsSuffocatesAfterTheDefaultDelay()
    {
        var world = World(TestWorld.Node("aidie", ("CLASSNAME", "Trigger_AIDie"), ("TARGETNAME", "aidie"),
            ("ORIGIN", "500,0,1")));
        var trigger = Assert.IsType<TriggerAiDieObject>(world.FindRandom("aidie"));
        var npc = Npc(world, "0,0,1");
        var start = world.Tick;
        var firstDamage = -1;
        for (var i = 0; i < 60 && firstDamage < 0; i++)
        {
            world.Send(trigger.Index, new ObjectMessage(GameMessages.TriggerTouch, npc.Index));
            world.Simulate();
            if (npc.State.Health < 100)
            {
                firstDamage = world.Tick - start;
            }
        }

        Assert.InRange(firstDamage, 40, 43);
    }

    [Fact]
    public void DelayedTriggerMessageCarriesNoSenderOnceTheActivatorIsGone()
    {
        var world = World(
            TestWorld.Node("switch", ("CLASSNAME", "Trigger_Ext"), ("TARGETNAME", "switch"),
                ("DELAY", "0.1"), ("MESSAGE_DELAYED0", "0x4000;receiver;0;")),
            TestWorld.Node("receiver", ("CLASSNAME", "Probe"), ("TARGETNAME", "receiver"),
                ("ORIGIN", "500,0,1")));
        var trigger = Assert.IsType<TriggerExtObject>(world.FindRandom("switch"));
        var receiver = Assert.IsType<ProbeObject>(world.FindRandom("receiver"));
        var npc = Npc(world, "0,0,1");
        world.Send(trigger.Index, new ObjectMessage(ObjectMessages.Impulse, Sender: npc.Index));
        world.Destroy(npc.Index);
        var next = Npc(world, "0,0,1");
        Assert.Equal(npc.Index, next.Index);
        for (var i = 0; i < 5; i++)
        {
            world.Simulate();
        }

        var delayed = Assert.Single(receiver.Messages, message => message.Code == 0x4000);
        Assert.Equal(trigger.Index, delayed.Sender);
        Assert.Equal(-1, delayed.Param1);
    }

    [Fact]
    public void AttachTimelineMessageCarriesNoSenderOnceTheActivatorIsGone()
    {
        PathKey[][][] paths = [[[new(0, new(0, 0, 0), Quaternion.Identity), new(20, new(0, 0, 100), Quaternion.Identity)]]];
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(paths), "GameCampaign",
            TestWorld.Node("door", ("CLASSNAME", "engine_path"), ("TARGETNAME", "door"),
                ("RESOURCEDATA", "0"), ("ORIGIN", "0,0,50"), ("FLAGS", "GamePhysics"),
                ("TIMEDMESSAGE0", "0.05;0x4000;receiver;0;")),
            TestWorld.Node("receiver", ("CLASSNAME", "Probe"), ("TARGETNAME", "receiver"),
                ("ORIGIN", "500,0,1")));
        var door = Assert.IsType<EnginePathObject>(world.FindRandom("door"));
        var receiver = Assert.IsType<ProbeObject>(world.FindRandom("receiver"));
        var npc = Npc(world, "0,0,1");
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 1, 0, npc.Index));
        world.Destroy(npc.Index);
        var next = Npc(world, "0,0,1");
        Assert.Equal(npc.Index, next.Index);
        for (var i = 0; i < 5; i++)
        {
            world.Simulate();
        }

        var timed = Assert.Single(receiver.Messages, message => message.Code == 0x4000);
        Assert.Equal(door.Index, timed.Sender);
        Assert.Equal(-1, timed.Param1);
    }

    private static ServerWorld World(params RegistryNode[] objects) =>
        PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign", objects);

    private static CharacterObject Npc(ServerWorld world, string origin)
    {
        var keys = TestWorld.Node("npc", ("CLASSNAME", "Character"), ("ORIGIN", origin),
            ("PHYS_WIDTH", "13"), ("PHYS_NOGRAVITY", "1"), ("TEAM", "0"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_HEALTH", "100"), ("ATTRIB_MAXHEALTH", "100"));
        rpg.Value = "char";
        keys.Add(rpg);
        return Assert.IsType<CharacterObject>(world[world.Create(keys)]);
    }
}
