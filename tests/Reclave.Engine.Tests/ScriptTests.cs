using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Xunit;
using static Reclave.Engine.Tests.PhysicsTests;

namespace Reclave.Engine.Tests;

/// <summary>Text messages, triggers and relays of levels on the synthetic room.</summary>
public class ScriptTests
{
    private const int Note = 0x4000;

    [Fact]
    public void TextRecordsParseAsTheEngineDoes()
    {
        var named = SimpleMessage.Parse("0x110;door1;3;some;text");
        Assert.Equal(new SimpleMessage(0x110, "DOOR1", MessageTarget.Name, 3, "some;text"), named);

        var self = SimpleMessage.Parse("0x33;;1;");
        Assert.Equal(MessageTarget.This, self.TargetType);
        Assert.Null(self.Text);

        // '$' words are case-sensitive; another one is a name as written.
        Assert.Equal(new SimpleMessage(0x30, "$Player", MessageTarget.Name, 0, null), SimpleMessage.Parse("0x30;$Player;0"));
        Assert.Equal(MessageTarget.AllPlayers, SimpleMessage.Parse("0x30;$allplayers").TargetType);

        // Numbers as strtoul with base 0: a leading 0 is octal.
        var octal = SimpleMessage.Parse("010;$game;010");
        Assert.Equal((8, MessageTarget.Game, 8), (octal.Code, octal.TargetType, octal.Param0));

        // An impulse carries its activator as sender; anything else the owner.
        Assert.Equal(new ObjectMessage(0x110, 5, 7, 9), SimpleMessage.Parse("0x110;x;5").Build(owner: 7, activator: 9));
        Assert.Equal(new ObjectMessage(0x33, 1, 9, 7, Data: "snd"), SimpleMessage.Parse("0x33;x;1;snd").Build(owner: 7, activator: 9));
    }

    [Fact]
    public void RecordsReachTheirTargets()
    {
        var world = Room(null, "Probe", Probe("a", "0,0,50", ""), Probe("b", "40,0,50", ""));
        var game = (ProbeObject)world[ServerWorld.GameObjectIndex]!;
        var a = Find(world, "a");
        var b = Find(world, "b");
        var log = new List<string>();
        world.Log = log.Add;

        SimpleMessage.Parse("0x4000;a;1;hello").Send(world, b.Index, activator: 5);
        Assert.Contains(new ObjectMessage(Note, 1, 5, b.Index, Data: "hello"), a.Messages);

        SimpleMessage.Parse("0x4000;$this;2").Send(world, b.Index, 5);
        Assert.Contains(b.Messages, message => message is { Code: Note, Param0: 2 });

        SimpleMessage.Parse("0x4000;$game;3").Send(world, b.Index, 5);
        Assert.Contains(game.Messages, message => message is { Code: Note, Param0: 3 });

        SimpleMessage.Parse("0x4000;$activator;4").Send(world, b.Index, 0);
        Assert.Contains("(CWO_SimpleMessage::SendMessage) Activator not known", log);

        // $player needs players: the nearest to the owner.
        SimpleMessage.Parse("0x4000;$player;6").Send(world, b.Index, 5);
        Assert.DoesNotContain(a.Messages, message => message.Param0 == 6);
        world.SetPlayerObject(0, a.Index);
        SimpleMessage.Parse("0x4000;$player;6").Send(world, b.Index, 5);
        Assert.Contains(a.Messages, message => message is { Code: Note, Param0: 6 });

        // Code 0 sends nothing.
        var before = a.Messages.Count;
        SimpleMessage.Parse("0;a;7").Send(world, b.Index, 5);
        Assert.Equal(before, a.Messages.Count);
    }

    [Fact]
    public void PrecacheRegistersWhatAMessageWillNeed()
    {
        var world = Room(Probe("a", "0,0,50", ""));
        var a = Find(world, "a");
        SimpleMessage.Parse("0x33;$this;0;sounds/door").SendPrecache(world, a.Index);
        Assert.True(world.Resources.Find("SND:sounds/door") > 0);
        var wrapper = Assert.Single(a.Precaches);
        Assert.Equal(new ObjectMessage(0x33, 0, -1, a.Index, Data: "sounds/door"), wrapper.Data);
    }

    [Fact]
    public void ContainersGroupKeysByTheLowestMatchingPrefix()
    {
        var container = new SimpleMessageContainer();
        container.Register(0, "MSG_FIRE");
        container.Register(3, "MSG_FIRE_ALT");
        Assert.True(container.Parse("MSG_FIRE7", "1;a;1"));
        Assert.True(container.Parse("MSG_FIRE_ALT", "2;a;2"));
        Assert.False(container.Parse("MSG_OTHER", "3;a;3"));
        Assert.Equal<int>([1, 2], container[0].Select(message => message.Code));
        Assert.Empty(container[3]);
        Assert.Throws<InvalidOperationException>(() => container.Register(0, "X"));
    }

    [Fact]
    public void ATriggerSetsOffItsTargetWhenACharacterComesIn()
    {
        var world = Room(
            Node("trigger", ("CLASSNAME", "trigger"), ("ORIGIN", "50,0,50"), ("PHYSPRIM0", "BOX,16,16,16,0,0,0,0,trigger,0"), ("TARGET", "door"), ("MODE", "7")),
            Probe("door", "-50,0,50", ""),
            Probe("walker", "20,0,50", "BOX,8,8,8,0,0,0,0,character,world"));
        var walker = Find(world, "walker");
        var door = Find(world, "door");
        walker.Core.Velocity = new Vector3(8, 0, 0);
        var parameters = default(MoveParameters);
        world.Physics.Move(walker.Index, 1, ref parameters);

        Assert.Equal(28, world.WorldMatrix(walker.Index).Translation.X, 3);
        Assert.Contains(new ObjectMessage(ObjectMessages.Impulse, 7, 0, walker.Index), door.Messages);
    }

    [Fact]
    public void TriggerExtIsLockedOutWhileItsDelayRuns()
    {
        var world = Room(
            Node("switch", ("CLASSNAME", "trigger_ext"), ("TARGETNAME", "switch"), ("MESSAGE", "0x4000;door;1"), ("MESSAGE_DELAYED", "0x4000;door;2"),
                ("DELAY", "0.25"), ("TARGETS", "door"), ("IMPULSE", "3")),
            Probe("door", "0,0,50", ""));
        var door = Find(world, "door");
        world.Send("SWITCH", new ObjectMessage(ObjectMessages.Impulse, 0, 0, 9));
        Assert.Equal(
            [new ObjectMessage(ObjectMessages.Impulse, 3, 0, 9), new ObjectMessage(Note, 1, 9, world.FindAll("SWITCH")[0].Index)],
            door.Messages);

        world.Send("SWITCH", new ObjectMessage(ObjectMessages.Impulse, 0, 0, 9));
        for (var tick = 0; tick < 4; tick++)
        {
            world.Simulate();
        }

        Assert.Equal(2, door.Messages.Count);
        world.Simulate();
        Assert.Equal(Note, door.Messages[^1].Code);
        Assert.Equal(2, door.Messages[^1].Param0);
        Assert.Equal(-1, door.Messages[^1].Param1);

        world.Send("SWITCH", new ObjectMessage(ObjectMessages.Impulse, 0, 0, 9));
        Assert.Equal(5, door.Messages.Count);
    }

    [Fact]
    public void TriggerExtListensOnlyToItsIntersectObjectsAndGoesOnce()
    {
        var world = Room(
            Node("switch", ("CLASSNAME", "trigger_ext"), ("TARGETNAME", "switch"), ("MESSAGE", "0x4000;door;1"), ("TRIGGERFLAGS", "once"), ("INTERSECTOBJECTS", "hero; sidekick")),
            Probe("door", "0,0,50", ""),
            Probe("hero", "0,20,50", ""),
            Probe("other", "0,40,50", ""));
        var trigger = world.FindAll("SWITCH")[0];
        var door = Find(world, "door");
        world.Send(trigger.Index, new ObjectMessage(PhysicsMessages.Intersection, Find(world, "other").Index));
        Assert.Empty(door.Messages);

        world.Send(trigger.Index, new ObjectMessage(PhysicsMessages.Intersection, Find(world, "hero").Index));
        Assert.Single(door.Messages);
        Assert.True(trigger.IsDestroyed);
    }

    [Theory]
    [InlineData("character", CollisionFlags.Character)]
    [InlineData("player", CollisionFlags.Player)]
    [InlineData(null, CollisionFlags.Character)]
    public void TriggerExtUseRpgObjectKeepsContactAfterWaitSpawn(string? flags, CollisionFlags expected)
    {
        var keys = Node("switch", ("CLASSNAME", "trigger_ext"), ("TARGETNAME", "switch"),
            ("ORIGIN", "50,0,50"), ("PHYSPRIM0", "BOX,16,16,16,0,0,0,0,trigger,0"),
            ("TRIGGERFLAGS", "waitspawn"), ("USE_RPGOBJECT", "item_key_test"), ("MESSAGE", "0x110;door;2"));
        if (flags is not null) { keys.Add(new RegistryNode("INTERSECTIONFLAGS", flags)); }
        var world = Room(keys, Probe("door", "-50,0,50", ""),
            Probe("hero", "20,0,50", $"BOX,8,8,8,0,0,0,0,{flags ?? "character"},world"));
        var trigger = world.FindAll("SWITCH")[0];
        var hero = Find(world, "hero");
        var door = Find(world, "door");
        Assert.Equal(expected, trigger.IntersectNotify);
        world.Send(trigger.Index, new ObjectMessage(PhysicsMessages.Intersection, hero.Index));
        Assert.Empty(door.Messages);
        world.Send(trigger.Index, new ObjectMessage(GameMessages.WaitSpawn));
        hero.Core.Velocity = new Vector3(8, 0, 0);
        var parameters = default(MoveParameters);
        world.Physics.Move(hero.Index, 1, ref parameters);
        Assert.Equal(new ObjectMessage(ObjectMessages.Impulse, 2, trigger.Index, hero.Index), Assert.Single(door.Messages));
        Assert.DoesNotContain(hero.Messages, message => message.Code == GameMessages.UseHint);
    }

    [Fact]
    public void TriggerExtExplicitUseKeepsItsItemHintAndRequiresUseImpulse()
    {
        var world = Room(
            Node("switch", ("CLASSNAME", "trigger_ext"), ("TARGETNAME", "switch"),
                ("INTERSECTIONFLAGS", "use"), ("USE_RPGOBJECT", "item_key_test"), ("MESSAGE", "0x110;door;1")),
            Probe("hero", "0,20,50", ""), Probe("door", "0,0,50", ""));
        var trigger = world.FindAll("SWITCH")[0];
        var hero = Find(world, "hero");

        Assert.Equal(CollisionFlags.Use | CollisionFlags.Player, trigger.IntersectNotify);
        world.Send(trigger.Index, new ObjectMessage(PhysicsMessages.Intersection, hero.Index));
        Assert.Contains(new ObjectMessage(GameMessages.UseHint, 0, 0, trigger.Index, Data: "item_key_test"), hero.Messages);
        Assert.Empty(Find(world, "door").Messages);
        world.Send(trigger.Index, new ObjectMessage(ObjectMessages.Impulse, 0, 0, hero.Index));
        Assert.Equal(new ObjectMessage(ObjectMessages.Impulse, 1, trigger.Index, hero.Index), Assert.Single(Find(world, "door").Messages));
    }

    [Fact]
    public void TriggerMessageSleepsItsWait()
    {
        var world = Room(
            Node("t", ("CLASSNAME", "trigger_message"), ("TARGETNAME", "t"), ("MESSAGE", "Hello."), ("WAIT", "0.1"), ("TARGET", "door")),
            Probe("door", "0,0,50", ""));
        var trigger = world.FindAll("T")[0];
        var door = Find(world, "door");
        var log = new List<string>();
        world.Log = log.Add;
        for (var i = 0; i < 4; i++)
        {
            world.Send(trigger.Index, new ObjectMessage(PhysicsMessages.Intersection, door.Index));
        }

        Assert.Equal(2, door.Messages.Count);
        Assert.Equal(2, log.Count(line => line == "Hello."));
        Assert.All(door.Messages, message => Assert.Equal(-1, message.Sender));
    }

    [Fact]
    public void AMessagePipeGoesRoundItsTargetsSkippingTheBusy()
    {
        var world = Room(
            Node("pipe", ("CLASSNAME", "messagepipe"), ("TARGETNAME", "pipe"), ("TYPE", "sequential"), ("TARGETS", "t1,t2;t3")),
            Probe("t1", "0,0,50", ""),
            Probe("t2", "0,20,50", ""),
            Probe("t3", "0,40,50", ""));
        var pipe = world.FindAll("PIPE")[0];
        var (t1, t2, t3) = (Find(world, "t1"), Find(world, "t2"), Find(world, "t3"));
        for (var i = 0; i < 3; i++)
        {
            world.Send(pipe.Index, new ObjectMessage(Note, i));
        }

        Assert.Equal<int>([0, 1, 2], new[] { t1, t2, t3 }.Select(t => t.Messages.Single().Param0));
        world.Send(pipe.Index, new ObjectMessage(GameMessages.PipeState, 1, 0, t2.Index));
        world.Send(pipe.Index, new ObjectMessage(Note, 3));
        world.Send(pipe.Index, new ObjectMessage(Note, 4));
        Assert.Equal(3, t1.Messages[^1].Param0);
        Assert.Equal(4, t3.Messages[^1].Param0);
        Assert.Single(t2.Messages);
    }

    [Fact]
    public void AMessageBranchSendsTheImpulsesMessage()
    {
        var world = Room(
            Node("branch", ("CLASSNAME", "messagebranch"), ("TARGETNAME", "branch"), ("MSG_IMPULSE1", "0x4000;a;11"), ("MSG_IMPULSE2", "0x4000;b;22")),
            Probe("a", "0,0,50", ""),
            Probe("b", "0,20,50", ""));
        var branch = world.FindAll("BRANCH")[0];
        Assert.Equal(1, world.Send(branch.Index, new ObjectMessage(ObjectMessages.Impulse, 2, 0, 5)));
        Assert.Equal(new ObjectMessage(Note, 22, 5, branch.Index), Find(world, "b").Messages.Single());
        Assert.DoesNotContain(Find(world, "a").Messages, message => message.Code == Note);
    }

    [Fact]
    public void ASystemPassesImpulsesToItsChildren()
    {
        var world = Room(
            Node("sys", ("CLASSNAME", "system"), ("TARGETNAME", "sys")),
            TestWorld.Node("c1", ("CLASSNAME", "Probe"), ("TARGETNAME", "c1"), ("PARENT", "sys")),
            TestWorld.Node("c2", ("CLASSNAME", "Probe"), ("TARGETNAME", "c2"), ("PARENT", "sys")));
        var impulse = new ObjectMessage(ObjectMessages.Impulse, 4, 0, 9);
        Assert.Equal(1, world.Send(world.FindAll("SYS")[0].Index, impulse));
        Assert.Equal(impulse, Find(world, "c1").Messages.Single());
        Assert.Equal(impulse, Find(world, "c2").Messages.Single());
    }

    [Fact]
    public void ObjAnimRunsItsActionsAndWaitsForImpulses()
    {
        var world = Room(
            Node("anim", ("CLASSNAME", "objanim"), ("TARGETNAME", "anim"), ("ACTION2", "msg door 9"), ("ACTION0", "impulse door 5"), ("ACTION1", "wait impulse 2")),
            Probe("door", "0,0,50", ""));
        var anim = world.FindAll("ANIM")[0];
        var door = Find(world, "door");
        world.Simulate();
        Assert.Equal(new ObjectMessage(ObjectMessages.Impulse, 5), door.Messages.Single());
        world.Simulate();
        Assert.Single(door.Messages);

        world.Send(anim.Index, new ObjectMessage(ObjectMessages.Impulse, 2));
        world.Simulate();
        Assert.Equal(new ObjectMessage(GameMessages.ScriptedAnimation, 9), door.Messages[^1]);
    }

    [Fact]
    public void TriggerDestroyGoesWithItsNamesakesAtNoHitPoints()
    {
        var world = Room(
            Node("crate", ("CLASSNAME", "trigger_destroy"), ("TARGETNAME", "crates"), ("HITPOINTS", "30"), ("TARGET", "door"), ("MODE", "4")),
            Node("crate", ("CLASSNAME", "trigger_destroy"), ("TARGETNAME", "crates"), ("TARGET", "door")),
            Probe("door", "0,0,50", ""));
        var crates = world.FindAll("CRATES").ToList();
        var door = Find(world, "door");
        var hit = new ObjectMessage(GameMessages.Damage, 0, 0, 7, Data: new DamageInfo(20, DamageType.Crush));
        Assert.Equal(1, world.Send(crates[0].Index, hit));
        Assert.Empty(door.Messages);
        world.Send(crates[0].Index, hit);

        // One impulse to TARGET: the namesake goes on its own name's impulse without firing.
        Assert.Equal(new ObjectMessage(ObjectMessages.Impulse, 4, 0, -1), door.Messages.Single());
        Assert.All(crates, crate => Assert.True(crate.IsDestroyed));
    }

    [Fact]
    public void TriggerDamageHitsOnTicksOfItsInterval()
    {
        var world = Room(
            Node("fire", ("CLASSNAME", "trigger_damage"), ("TARGETNAME", "fire"), ("DAMAGE", "10"), ("HITSPERSECOND", "5")),
            Node("pit", ("CLASSNAME", "trigger_damage"), ("TARGETNAME", "pit"), ("HITSPERSECOND", "-1")),
            Probe("victim", "0,0,50", ""));
        var victim = Find(world, "victim");
        var fire = world.FindAll("FIRE")[0].Index;
        for (var tick = 0; tick < 8; tick++)
        {
            world.Simulate();
            world.Send(fire, new ObjectMessage(PhysicsMessages.Intersection, victim.Index));
            world.Send(fire, new ObjectMessage(PhysicsMessages.Intersection, victim.Index));
        }

        var hits = victim.Messages.Where(message => message.Code == GameMessages.Damage).ToList();
        Assert.Equal(2, hits.Count);
        Assert.All(hits, message => Assert.Equal(new DamageInfo(2, DamageType.Fire), message.Data));

        world.Send(world.FindAll("PIT")[0].Index, new ObjectMessage(PhysicsMessages.Intersection, victim.Index));
        Assert.Equal((ushort)16960, ((DamageInfo)victim.Messages[^1].Data!).Amount);
    }

    [Fact]
    public void ATeleportPutsTheVisitorAtTheDestination()
    {
        var world = Room(
            Node("tele", ("CLASSNAME", "trigger_teleport"), ("ORIGIN", "50,0,50"), ("PHYSPRIM0", "BOX,16,16,16,0,0,0,0,trigger,0"), ("TARGET", "dest"), ("TELEPORT_SILENT", "")),
            Node("dest", ("CLASSNAME", "info_teleport_destination"), ("TARGETNAME", "dest"), ("ORIGIN", "-50,-50,60")),
            Probe("walker", "20,0,50", "BOX,8,8,8,0,0,0,0,character,world"));
        var walker = Find(world, "walker");
        walker.Core.Velocity = new Vector3(8, 0, 0);
        var parameters = default(MoveParameters);
        world.Physics.Move(walker.Index, 1, ref parameters);

        // Where it stood relative to the trigger, now relative to the destination: 22 short of it in x.
        var at = world.WorldMatrix(walker.Index).Translation;
        Assert.Equal(new Vector3(-72, -50, 60), at);
        Assert.Contains(walker.Messages, message => message.Code == GameMessages.Teleported);
    }

    [Fact]
    public void TheHostsProbeSetsOffTriggersAndTellsOfATeleport()
    {
        var world = Room(
            Node("trigger", ("CLASSNAME", "trigger"), ("ORIGIN", "0,60,50"), ("PHYSPRIM0", "BOX,16,16,16,0,0,0,0,trigger,0"), ("TARGET", "door"), ("MODE", "7")),
            Probe("door", "-50,0,50", ""),
            Node("tele", ("CLASSNAME", "trigger_teleport"), ("ORIGIN", "50,0,50"), ("PHYSPRIM0", "BOX,16,16,16,0,0,0,0,trigger,0"), ("TARGET", "dest"), ("TELEPORT_SILENT", "")),
            Node("dest", ("CLASSNAME", "info_teleport_destination"), ("TARGETNAME", "dest"), ("ORIGIN", "-50,-50,60")));
        var index = world.Create(DebugProbe.ClassId, Matrix4x4.CreateTranslation(0, 0, 10));
        var probe = Assert.IsType<DebugProbe>(world[index]);
        var door = Find(world, "door");

        probe.Goal = new Vector3(0, 60, 10);
        world.Simulate();
        Assert.Equal(new Vector3(0, 60, 10), world.WorldMatrix(index).Translation);
        Assert.Contains(new ObjectMessage(ObjectMessages.Impulse, 7, 0, index), door.Messages);

        probe.Goal = new Vector3(50, 0, 10);
        world.Simulate();
        world.Simulate();
        Assert.Equal(new Vector3(-50, -50, 20), probe.Moved?.Translation);
        Assert.Equal(new Vector3(-50, -50, 20), world.WorldMatrix(index).Translation);
    }

    [Fact]
    public void AnAccelerationPadThrowsThenRests()
    {
        var world = Room(
            Node("pad", ("CLASSNAME", "trigger_accpad"), ("TARGETNAME", "pad"), ("VELOCITY", "0 0 16")),
            Probe("jumper", "0,0,50", ""));
        var pad = world.FindAll("PAD")[0].Index;
        var jumper = Find(world, "jumper");
        var touch = new ObjectMessage(PhysicsMessages.Intersection, jumper.Index);
        world.Send(pad, touch);
        Assert.Equal(new Vector3(0, 0, 16), jumper.Core.Velocity);

        jumper.Core.Velocity = Vector3.Zero;
        world.Send(pad, touch);
        Assert.Equal(Vector3.Zero, jumper.Core.Velocity);
        for (var tick = 0; tick < 4; tick++)
        {
            world.Simulate();
        }

        world.Send(pad, touch);
        Assert.Equal(new Vector3(0, 0, 16), jumper.Core.Velocity);
    }

    private static RegistryNode Node(string key, params (string Key, string Value)[] children) => TestWorld.Node(key, children);
}
