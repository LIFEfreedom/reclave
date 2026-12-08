using Reclave.Engine;
using System.Reflection;
using Reclave.Game;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Game.Server.Rpg;
using Reclave.Diagnostics;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class ServerSnapshotTests
{
    [Fact]
    public void RemovedObserverSlotsDoNotChangeTheSnapshotButActiveSlotsDo()
    {
        var world = CreateWorld(); world.AddPlayer(0);
        var before = ServerSnapshot.Capture(world);
        var observer = world.AddPlayer(3); world.RemovePlayer(observer);
        Assert.Equal(2, world.Players.Count);
        Assert.True(before.AsSpan().SequenceEqual(ServerSnapshot.Capture(world)));
        world.AddPlayer(3);
        Assert.False(before.AsSpan().SequenceEqual(ServerSnapshot.Capture(world)));
    }

    [Fact]
    // ReviewV2 #141 (plan step 4): the aidie seen-list is simulation state — entries
    // and their generations must show in the snapshot like every other hidden field.
    public void AiDieSeenEntriesAndGenerationsArePartOfTheSnapshot()
    {
        var world = CreateWorld();
        var trigger = Assert.IsType<TriggerAiDieObject>(world[world.Create(TestWorld.Node("aidie", ("CLASSNAME", "Trigger_AIDie")))]);
        var npc = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("npc", ("CLASSNAME", "Character")))]);
        var before = ServerSnapshot.Capture(world);
        var seen = (List<(ObjectReference Target, int First, int Last)>)typeof(TriggerAiDieObject)
            .GetField(PrivateMembers.TriggerAiDieObject.Seen, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(trigger)!;
        seen.Add((world.Reference(npc.Index), 10, 12));
        var withEntry = ServerSnapshot.Capture(world);
        Assert.False(before.AsSpan().SequenceEqual(withEntry));
        seen[0] = (new ObjectReference(npc.Index, (ushort)(npc.Generation + 1)), 10, 12);
        Assert.False(withEntry.AsSpan().SequenceEqual(ServerSnapshot.Capture(world)));
    }

    [Fact]
    public void BaseSnapshotIncludesNonCharacterClassState()
    {
        var world = CreateWorld();
        var attach = Assert.IsType<AttachObject>(world[world.Create(TestWorld.Node("path", ("CLASSNAME", "Attach")))]);
        var before = ServerSnapshot.Capture(world); var core = attach.Core;
        attach.State.TimeOwner = 17;
        Assert.Equal(core, attach.Core);
        Assert.False(before.AsSpan().SequenceEqual(ServerSnapshot.Capture(world)));
    }

    [Theory]
    [InlineData("Character", "_stunTicks")]
    [InlineData("Character", "_painPause")]
    [InlineData("Character", "_immobileTicks")]
    [InlineData("Character", "_respawnDelay")]
    [InlineData("Character", "_meleeNext")]
    [InlineData("Character", "_meleeEventCursor")]
    [InlineData("Character", "_meleeWindow")]
    [InlineData("Character", "_weaponStarted")]
    [InlineData("Character", "_weaponFireTick")]
    [InlineData("Character", "_weaponFraction")]
    [InlineData("Character", "_aimTarget")]
    [InlineData("Character", "_staffManaTick")]
    [InlineData("Character", "_aiControlTick")]
    [InlineData("Character", "_cutsceneStartTick")]
    [InlineData("Character", "_pendingCutsceneCamera")]
    [InlineData("Trigger_Ext", "_counter")]
    [InlineData("Trigger_Ext", "_busy")]
    [InlineData("Trigger_Ext", "_hitPoints")]
    [InlineData("Attach", "_next")]
    [InlineData("Siege", "_phaseTick")]
    [InlineData("MessagePipe", "_cursor")]
    [InlineData("Trigger_Damage", "_lastTick")]
    [InlineData("Projectile", "_destroyAt")]
    [InlineData("Projectile", "_timedOut")]
    [InlineData("Projectile", "_physicalImpactHandled")]
    [InlineData("Bouncer", "_bounces")]
    [InlineData("Homing", "_target")]
    [InlineData("Homing", "_turning")]
    [InlineData("Trigger_Message", "_skip")]
    [InlineData("Trigger_Destroy", "_hitPoints")]
    [InlineData("Trigger_AccPad", "_rest")]
    [InlineData("Explosion_Spawn", "_didSpawn")]
    [InlineData("Explosion_Spawn", "_didReset")]
    [InlineData("AttachModel", "_carrier")]
    [InlineData("AttachModel", "_nextDamage")]
    [InlineData("StaffShield", "_fadeTick")]
    [InlineData("ObjAnim", "_next")]
    [InlineData("ObjAnim", "_wait")]
    [InlineData("ObjAnim", "_awaited")]
    [InlineData("Engine_Path", "_played")]
    [InlineData("Item", "_pickupDelay")]
    [InlineData("Sound", "_next")]
    public void HiddenRuntimeChangeIsVisibleWithoutAReplicatedCoreChange(string className, string fieldName)
    {
        var world = CreateWorld();
        var obj = Assert.IsAssignableFrom<ServerObject>(world[world.Create(TestWorld.Node("subject", ("CLASSNAME", className)))]);
        var before = ServerSnapshot.Capture(world); var core = obj.Core;
        var field = Assert.IsAssignableFrom<FieldInfo>(obj.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic));
        var value = field.GetValue(obj);
        if (value is int[] counters && counters.Length > 0)
        {
            // Runtime countdown arrays (Sound._next) sit behind readonly fields:
            // mutate the contents in place instead of setting the field.
            counters[0]++;
            Assert.Equal(core, obj.Core);
            Assert.False(before.AsSpan().SequenceEqual(ServerSnapshot.Capture(world)), fieldName);
            return;
        }
        object changed = value switch
        {
            int number => number + 1, short number => (short)(number + 1),
            float number => number + 1, bool flag => !flag,
            ObjectReference => new ObjectReference(17, 3),
            _ => throw new InvalidOperationException(fieldName)
        };
        field.SetValue(obj, changed);
        Assert.Equal(core, obj.Core);
        Assert.False(before.AsSpan().SequenceEqual(ServerSnapshot.Capture(world)), fieldName);
    }

    // ReviewV4 #248 W4-3: collection state (PainBox victims, ExplosionSpawn spawned)
    // is part of the snapshot too, but cannot go through the scalar InlineData theory.
    [Fact]
    public void EffectCollectionStateIsPartOfTheSnapshot()
    {
        var world = CreateWorld();
        var pain = Assert.IsAssignableFrom<ServerObject>(world[world.Create(TestWorld.Node("pain", ("CLASSNAME", "PainBox")))]);
        var spawner = Assert.IsAssignableFrom<ServerObject>(world[world.Create(TestWorld.Node("spawner", ("CLASSNAME", "Explosion_Spawn")))]);
        var before = ServerSnapshot.Capture(world);
        var victims = Assert.IsAssignableFrom<Array>(typeof(PainBoxObject)
            .GetField(PrivateMembers.PainBoxObject.Victims, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(pain)!);
        var victimType = victims.GetType().GetElementType()!;
        // ReviewV6 #285 (W6-3): only NextTick changes - changing the reference too
        // let the mutant dropping writer.Write(victim.NextTick) survive.
        var sameReference = victimType.GetProperty("Reference")!.GetValue(victims.GetValue(0)!)!;
        victims.SetValue(Activator.CreateInstance(victimType, sameReference, 7), 0);
        Assert.False(before.AsSpan().SequenceEqual(ServerSnapshot.Capture(world)));
        var spawned = Assert.IsAssignableFrom<System.Collections.IList>(typeof(ExplosionSpawnObject)
            .GetField(PrivateMembers.ExplosionSpawnObject.Spawned, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(spawner)!);
        spawned.Add(new ObjectReference(17, 3));
        Assert.False(before.AsSpan().SequenceEqual(ServerSnapshot.Capture(world)));
        // ReviewV4 #248 (W4-3 rest): ObjAnim impulses and the Sound _next array are
        // simulation state too; neither fits the scalar theory above.
        var anim = Assert.IsAssignableFrom<ServerObject>(world[world.Create(TestWorld.Node("anim", ("CLASSNAME", "ObjAnim")))]);
        var impulses = Assert.IsAssignableFrom<System.Collections.IList>(typeof(ObjAnimObject)
            .GetField(PrivateMembers.ObjAnimObject.Impulses, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(anim)!);
        var impulseType = impulses.GetType().GetGenericArguments()[0];
        before = ServerSnapshot.Capture(world);
        impulses.Add(Activator.CreateInstance(impulseType, 5, 7));
        Assert.False(before.AsSpan().SequenceEqual(ServerSnapshot.Capture(world)));
        var sound = Assert.IsAssignableFrom<ServerObject>(world[world.Create(TestWorld.Node("sound", ("CLASSNAME", "Sound")))]);
        var next = Assert.IsAssignableFrom<Array>(typeof(SoundObject)
            .GetField(PrivateMembers.SoundObject.Next, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(sound)!);
        before = ServerSnapshot.Capture(world);
        next.SetValue(41, 0);
        Assert.False(before.AsSpan().SequenceEqual(ServerSnapshot.Capture(world)));
    }

    // ReviewV5 #262 (W5-4): StaffShockwave copies CurrentRadius every tick. Capture
    // serializes it via WriteSimulationState, so the radius must be readable from the
    // snapshot bytes and grow with the ticks while the core words stay put.
    [Fact]
    public void ShockwaveRadiusGrowthIsPartOfTheSnapshot()
    {
        var world = CreateWorld();
        var shock = Assert.IsType<StaffShockwaveObject>(world[world.Create(TestWorld.Node("shock",
            ("CLASSNAME", "StaffShockwave"), ("RADIUS", "100"), ("RADIUSGROWTH", "20")))]);
        var core = shock.Core;
        Assert.Equal(0, Radius(State(shock)));
        for (var tick = 0; tick < 3; tick++) { world.Simulate(); }
        Assert.Equal(core, shock.Core);
        Assert.True(Radius(State(shock)) > 0);
        static float Radius(byte[] state) => BitConverter.ToSingle(state, state.Length - 4);
        static byte[] State(ServerObject obj)
        { using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream); obj.WriteSimulationState(writer); return stream.ToArray(); }
    }

    [Fact]
    public void RandomDrawsIncludeAllThreeEntrypointsAndResetWithTheWorld()
    {
        var world = CreateWorld();
        world.Create(TestWorld.Node("one", ("CLASSNAME", "Model"), ("TARGETNAME", "same")));
        world.Create(TestWorld.Node("two", ("CLASSNAME", "Model"), ("TARGETNAME", "same")));
        Assert.Equal(2, world.FindAll("same").Count);
        var before = ServerSnapshot.Capture(world); var calls = world.RandomCalls;
        world.Random(1); Assert.Equal(calls, world.RandomCalls);
        world.Random(100); world.RandomFraction(); world.FindRandom("same");
        Assert.Equal(calls + 3, world.RandomCalls);
        Assert.False(before.AsSpan().SequenceEqual(ServerSnapshot.Capture(world)));
        world.ChangeWorld("Synthetic", TestWorld.Level()); Assert.Equal(0, world.RandomCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PostedMessageAndItsPayloadArePartOfTheSnapshot(bool cutscene)
    {
        var world = CreateWorld(); var before = ServerSnapshot.Capture(world);
        world.Post(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.Impulse, 7,
            Data: cutscene ? new CutsceneRequest("camera", Client: 3, StartObject: "start") : null));
        Assert.False(before.AsSpan().SequenceEqual(ServerSnapshot.Capture(world)));
        Assert.Single(world.PostedMessages);
        Assert.Equal(ServerSnapshot.Capture(world), ServerSnapshot.Capture(world));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WeaponSnapshotContainsLightAndBowMode(bool light)
    {
        var weapon = new RpgWeapon("weapon", "stafffire"); var before = RpgState();
        if (light) { weapon.TickLight(true); } else { weapon.UseBowMode(false); }
        Assert.False(before.AsSpan().SequenceEqual(RpgState()));
        byte[] RpgState()
        { using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream); weapon.WriteSimulationState(writer); return stream.ToArray(); }
    }

    [Fact]
    public void RememberedOffHandIsPartOfTheRpgSnapshot()
    {
        var world = CreateWorld();
        var character = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("subject", ("CLASSNAME", "Character")))]);
        var field = Assert.IsAssignableFrom<FieldInfo>(typeof(RpgChar).GetField(PrivateMembers.RpgChar.OffHandBeforeTwoHanded, BindingFlags.Instance | BindingFlags.NonPublic));
        var before = RpgState(character);
        field.SetValue(character.Rpg, (int)field.GetValue(character.Rpg)! + 1);
        Assert.False(before.AsSpan().SequenceEqual(RpgState(character)));

        static byte[] RpgState(CharacterObject character)
        { using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream); character.Rpg.WriteSimulationState(writer); return stream.ToArray(); }
    }

    [Fact]
    // ReviewV3 W-6: the equipment wait clock is simulation state — replays compare it byte for byte.
    public void EquipmentWaitStartIsPartOfTheSnapshot()
    {
        var world = CreateWorld();
        var game = Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]);
        var recordsField = Assert.IsAssignableFrom<FieldInfo>(typeof(GameObject).GetField(PrivateMembers.GameObject.Records, BindingFlags.Instance | BindingFlags.NonPublic));
        var records = (System.Collections.IDictionary)recordsField.GetValue(game)!;
        var record = new PlayerRecord(7) { EquipmentWaitStart = 5 };
        records.Add(7, record);
        var before = ServerSnapshot.Capture(world);
        record.EquipmentWaitStart = 6;
        Assert.False(before.AsSpan().SequenceEqual(ServerSnapshot.Capture(world)));
    }
    [Fact]
    public void EffectPassportDistinguishesCharactersWithTheSameRpgName()
    {
        var world = CreateWorld();
        var first = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("a", ("CLASSNAME", "Character")))]);
        var second = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("b", ("CLASSNAME", "Character")))]);
        Assert.Equal(first.Rpg.Name, second.Rpg.Name);
        var a = world[world.Create(TestWorld.Node("ea", ("CLASSNAME", "Explosion")), data: new EffectPassport { Character = first.Rpg })]!;
        var b = world[world.Create(TestWorld.Node("eb", ("CLASSNAME", "Explosion")), data: new EffectPassport { Character = second.Rpg })]!;
        Assert.False(State(a).AsSpan().SequenceEqual(State(b)));
        static byte[] State(ServerObject obj)
        { using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream); obj.WriteSimulationState(writer); return stream.ToArray(); }
    }

    private static ServerWorld CreateWorld()
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(), new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld("Synthetic", TestWorld.Level()); return world;
    }

    [Theory]
    [InlineData("core")]
    [InlineData("class")]
    [InlineData("ai")]
    [InlineData("rpg")]
    [InlineData("ammo")]
    [InlineData("queue")]
    public void SnapshotDetectsServerChangesAndDoesNotMutateTheWorld(string change)
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(), new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld("Synthetic", TestWorld.Level());
        var character = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("actor", ("CLASSNAME", "Character")))]);
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("shots", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x110"), ("NUMITEMS", "10"))]));
        var ammo = Assert.IsType<RpgAmmo>(factory.Create("shots"));
        Assert.Equal(10, ammo.NumItems);
        character.Rpg.GiveItem(ammo);
        var player = world.AddPlayer(0);
        var before = ServerSnapshot.Capture(world);
        Assert.Equal(before, ServerSnapshot.Capture(world));
        switch (change)
        {
            case "core": character.Core.AnimationTick++; break;
            case "class": character.State.ServerImpactTick++; break;
            case "ai": character.Brain.SetBehaviour(AiBehaviourKind.Explore, "new-goal"); break;
            case "rpg": character.Rpg.Attribute("mana").Current--; break;
            case "ammo": Assert.True(ammo.Load(3)); break;
            case "queue": player.Receive(ControlRecord.Command(ControlCommands.NextWeapon)); break;
        }
        Assert.NotEqual(before, ServerSnapshot.Capture(world));
    }

    [Fact]
    public void SnapshotIncludesEffectLifetimeOutsideTheReplicatedCore()
    {
        var first = Create(40); var second = Create(80);
        // Уравниваем сетевое ядро: должен остаться виден именно скрытый срок жизни.
        foreach (var pair in first.Objects.Zip(second.Objects)) { pair.Second.Core = pair.First.Core; }
        Assert.Equal(first.Objects.Select(obj => obj.Core), second.Objects.Select(obj => obj.Core));
        Assert.NotEqual(ServerSnapshot.Capture(first), ServerSnapshot.Capture(second));

        static ServerWorld Create(int duration)
        {
            var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(), new ServerOptions { PauseUntilLoaded = false });
            world.ChangeWorld("Synthetic", TestWorld.Level());
            world.Create(TestWorld.Node("effect", ("CLASSNAME", "Explosion"), ("DURATION", (duration * 0.05).ToString(System.Globalization.CultureInfo.InvariantCulture))));
            return world;
        }
    }
}
