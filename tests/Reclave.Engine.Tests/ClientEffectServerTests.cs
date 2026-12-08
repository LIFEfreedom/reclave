using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// What the server gives the client's effects (docs/plans/stage-5-7-client-effects.md, step 2):
/// ClientDebris '@' from a blow on the world or a burst arrow — not without a contact, a surface, or
/// on the sky, nor on a character —, 'A' from a shield's block; the opacity byte of 0x1018; the
/// camera's shake with its start tick, its text and default forms and the original's merging; the
/// attach models of the items in hand and the trail bit of a running melee attack.
/// </summary>
public class ClientEffectServerTests
{
    [Fact]
    public void DebrisMessagesCarryTheirFloatsAfterTheType()
    {
        var debris = ClientDebris.DebrisMessage(new Vector3(1, 2, 3), new Vector3(0, 0, 1), new Vector3(0.6f, 0.8f, 0));
        Assert.Equal(37, debris.Length);
        Assert.Equal((byte)'@', debris[0]);
        Assert.Equal(2f, BitConverter.ToSingle(debris, 5));
        Assert.True(ClientDebris.TryReadDebris(debris, out var point, out var normal, out var direction));
        Assert.Equal((new Vector3(1, 2, 3), Vector3.UnitZ, new Vector3(0.6f, 0.8f, 0)), (point, normal, direction));
        Assert.False(ClientDebris.TryReadSparks(debris, out _));

        var sparks = ClientDebris.SparksMessage(new Vector3(4, 5, 6));
        Assert.Equal([(byte)'A', .. BitConverter.GetBytes(4f), .. BitConverter.GetBytes(5f), .. BitConverter.GetBytes(6f)], sparks);
        Assert.True(ClientDebris.TryReadSparks(sparks, out var at));
        Assert.Equal(new Vector3(4, 5, 6), at);
    }

    [Theory]
    [InlineData(true, true, MediumFlags.Solid, true)]
    [InlineData(false, true, MediumFlags.Solid, false)]
    [InlineData(true, false, MediumFlags.Solid, false)]
    [InlineData(true, true, MediumFlags.Solid | MediumFlags.Sky, false)]
    public void DebrisNeedsAContactAndASurfaceThatIsNotTheSky(bool contact, bool surface, MediumFlags medium, bool sent)
    {
        var world = World();
        var hit = CollisionInfo.Create() with
        {
            IsHit = contact,
            Point = new Vector3(100, 0, 29),
            Plane = new Plane(-Vector3.UnitX, 100),
            Surface = surface ? SurfaceOf(medium) : null,
        };

        ClientDebrisEvents.Hit(world, hit, Vector3.UnitY);

        if (!sent)
        {
            Assert.Empty(world.ClassMessages);
            return;
        }

        var message = Assert.Single(world.ClassMessages);
        Assert.Equal("CLS:ClientDebris", world.Resources.NameOf(message.ClassNumber));
        Assert.Equal(hit.Point, message.Point);
        Assert.Equal(ClientDebris.DebrisMessage(hit.Point, -Vector3.UnitX, Vector3.UnitY), message.Data);
    }

    [Fact]
    public void AMeleeBlowOnTheWorldSendsDebrisAlongTheBladesMove()
    {
        var rig = CombatTests.MeleeWorld(window: true, unarmed: false);
        rig.World.Physics.PlaceAt(rig.Victim.Index, new Vector3(-60, 60, 1));
        rig.World.Physics.PlaceAt(rig.Attacker.Index, new Vector3(50, -20, 1));
        var sent = new List<ClassMessage>();
        Press(rig.World, rig.Player, sent);
        Assert.Empty(sent);
        for (var tick = 0; tick < 6; tick++)
        {
            // The attacker slides to the wall: the blade's tip (24 beyond the hand at x + 20) moves by
            // (3, 1, 0) between the ticks and reaches x = 100.
            rig.World.Physics.PlaceAt(rig.Attacker.Index, rig.World.WorldMatrix(rig.Attacker.Index).Translation + new Vector3(3, 1, 0));
            Continue(rig.World, rig.Player, sent);
        }

        // One blow: the wall's delay of 10 ticks holds the rest.
        var message = Assert.Single(sent);
        Assert.True(ClientDebris.TryReadDebris(message.Data, out var point, out var normal, out var direction));
        Assert.Equal(message.Point, point);
        Assert.Equal(100, point.X, 3);
        Assert.Equal(-Vector3.UnitX, normal);
        Assert.Equal(0, Vector3.Distance(Vector3.Normalize(new Vector3(3, 1, 0)), direction), 5);
    }

    [Fact]
    public void AMeleeBlowOnACharacterSendsNoDebris()
    {
        var rig = CombatTests.MeleeWorld(window: true, unarmed: false);
        var sent = new List<ClassMessage>();
        Press(rig.World, rig.Player, sent);
        for (var tick = 0; tick < 12; tick++)
        {
            Continue(rig.World, rig.Player, sent);
        }

        Assert.Equal(90, rig.Victim.State.Health);
        Assert.Empty(sent);
    }

    [Fact]
    public void AFistOnAnObjectWithoutASurfaceSendsNoDebris()
    {
        var rig = CombatTests.MeleeWorld(window: false, unarmed: true);
        rig.World.Physics.PlaceAt(rig.Victim.Index, new Vector3(-60, 60, 1));
        var wall = rig.World.Create(TestWorld.Node("wall", ("CLASSNAME", "Probe"), ("ORIGIN", "30,0,30"),
            ("PHYSPRIM0", "BOX,1,30,30,0,0,0,,PHYSOBJECT,PROJECTILE")));
        var sent = new List<ClassMessage>();
        Press(rig.World, rig.Player, sent);
        for (var tick = 0; tick < 8; tick++)
        {
            Continue(rig.World, rig.Player, sent);
        }

        Assert.Contains(((ProbeObject)rig.World[wall]!).Messages, message => message.Code == GameMessages.Damage);
        Assert.Empty(sent);
    }

    [Theory]
    [InlineData("BurstArrow", true)]
    [InlineData("Tracer", false)]
    public void ABurstArrowSendsDebrisAlongItsFlightWhereItHitsTheWorld(string className, bool sent)
    {
        var world = World();
        var shot = world.Create(ObjectPlacement.WithMatrix(TestWorld.Node("arrow", ("CLASSNAME", className)), Matrix4x4.CreateTranslation(0, 0, 50)));
        world.Physics.SetVelocity(shot, new Vector3(30, 40, 0));
        var messages = new List<ClassMessage>();
        for (var tick = 0; tick < 6; tick++)
        {
            world.Simulate();
            messages.AddRange(world.ClassMessages);
        }

        if (!sent)
        {
            Assert.Empty(messages);
            return;
        }

        var message = Assert.Single(messages);
        Assert.True(ClientDebris.TryReadDebris(message.Data, out var point, out var normal, out var direction));
        Assert.Equal(100, point.Y, 3);
        Assert.Equal(-Vector3.UnitY, normal);
        Assert.Equal(0, Vector3.Distance(new Vector3(0.6f, 0.8f, 0), direction), 6);
    }

    [Fact]
    public void ABurstArrowOnAnObjectWithoutASurfaceSendsNoDebris()
    {
        var world = World();
        world.Create(TestWorld.Node("wall", ("CLASSNAME", "Probe"), ("ORIGIN", "40,0,50"), ("PHYSPRIM0", "BOX,1,10,10,0,0,0,,PHYSMODEL,0")));
        var shot = world.Create(ObjectPlacement.WithMatrix(TestWorld.Node("arrow", ("CLASSNAME", "BurstArrow")), Matrix4x4.CreateTranslation(0, 0, 50)));
        world.Physics.SetVelocity(shot, new Vector3(20, 0, 0));
        for (var tick = 0; tick < 4; tick++)
        {
            world.Simulate();
            Assert.Empty(world.ClassMessages);
        }
    }

    [Fact]
    public void AShieldsBlockSendsSparksAtTheBlowsPoint()
    {
        var world = World(TestWorld.Node("item_shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x100"),
            ("FLAGS", "canblock"), ("BLOCK_AREA", "90"), ("BLOCK_STUNDURATION", "0.2")));
        var attacker = Character(world, "40,0,1");
        var front = Character(world, "0,0,1", ("ITEM_SHIELD_TEST", ""));
        front.Core.Flags |= CharacterFlags.Blocking;
        var hit = new DamageInfo(20, DamageType.Blockable, 0) { Point = new Vector3(6, 1, 30), Direction = Vector3.UnitX };

        world.Send(front.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: hit));

        Assert.Equal(100, front.State.Health);
        var message = Assert.Single(world.ClassMessages);
        Assert.Equal("CLS:ClientDebris", world.Resources.NameOf(message.ClassNumber));
        Assert.Equal(new Vector3(6, 1, 30), message.Point);
        Assert.Equal(ClientDebris.SparksMessage(new Vector3(6, 1, 30)), message.Data);

        // A blow from behind is not blocked: no sparks.
        world.Simulate();
        world.Send(front.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: hit with { Direction = -Vector3.UnitX }));
        Assert.Equal(80, front.State.Health);
        Assert.Empty(world.ClassMessages);
    }

    [Theory]
    [InlineData("0x1018;$this;255;", 255)]
    [InlineData("0x1018;$this;0;", 0)]
    [InlineData("0x1018;$this;0x17F;", 0x7F)]
    public void OpacityIsTheByteOfTheLevelsMessage(string record, int opacity)
    {
        // Levels send 0x1018 255 and 0x1018 0 (ch_cam): 255 is a whole character, not 255/65536 of one.
        var world = World();
        var character = Character(world, "0,0,1");
        Assert.Equal(255, character.State.Opacity);
        SimpleMessage.Parse(record).Send(world, character.Index, -1);
        Assert.Equal(opacity, character.State.Opacity);
    }

    [Theory]
    [InlineData("4, 3, 5", 4, 60u, 5)]
    [InlineData("7, 1, 5", 7, 20u, 5)]
    [InlineData("2/0.52/3", 2, 10u, 3)]
    [InlineData("3", 3, 0u, 0)]
    public void ALevelsTextShakesTheCamera(string text, float strength, uint ticks, float speed)
    {
        var world = World();
        var character = Character(world, "0,0,1");
        character.State.Clock = 500;
        SimpleMessage.Parse("0x1011;$this;0;" + text).Send(world, character.Index, -1);
        Assert.Equal((strength, ticks, speed, 500), Shake(character));
    }

    [Fact]
    public void AShakeWithoutDataTakesTheDefaultsAndTwoEqualShakesDifferByTheirStart()
    {
        var world = World();
        var character = Character(world, "0,0,1");
        character.State.Clock = 100;
        world.Send(character.Index, new ObjectMessage(GameMessages.CameraShake));
        Assert.Equal((1f, 40u, 5f, 100), Shake(character));

        // After it is over the same shake again: only its start differs.
        character.State.Clock = 150;
        world.Send(character.Index, new ObjectMessage(GameMessages.CameraShake));
        Assert.Equal((1f, 40u, 5f, 150), Shake(character));
    }

    [Fact]
    public void AWeakerShakeLeavesTheRunningOneButItsSpeed()
    {
        var world = World();
        var character = Character(world, "0,0,1");
        character.State.Clock = 100;
        Text(world, character, "4, 2, 5");
        character.State.Clock = 110;
        Text(world, character, "3, 5, 9");
        Assert.Equal((4f, 40u, 9f, 100), Shake(character));

        // As strong but shorter, too; as strong and as long — the original compared the start tick
        // with 0.7 of the old ticks, so late in a game the new one wins, 8 ticks back from its full
        // amplitude, and early in one the running one stays.
        Text(world, character, "4, 1, 5");
        Assert.Equal((4f, 40u, 5f, 100), Shake(character));
        Text(world, character, "4, 2, 6");
        Assert.Equal((4f, 40u, 6f, 102), Shake(character));
        character.State.Clock = 20;
        character.State.ShakeStart = 0;
        Text(world, character, "4, 2, 7");
        Assert.Equal((4f, 40u, 7f, 0), Shake(character));
    }

    [Theory]
    [InlineData(110, 104)]
    [InlineData(102, 101)]
    [InlineData(138, 138)]
    public void AStrongerShakeStartsEarlierToGoOnFromTheRunningAmplitude(int now, int start)
    {
        // The running one: strength 2 over 40 ticks from tick 100. The new one, 4 over 60 ticks,
        // starts at now − 60·0.05·0.2·(envelope·2/4)·20: at full amplitude (tick 110) 6 ticks back,
        // on its rise (102) or its fall (138) less.
        var world = World();
        var character = Character(world, "0,0,1");
        character.State.Clock = 100;
        Text(world, character, "2, 2, 5");
        character.State.Clock = now;
        Text(world, character, "4, 3, 5");
        Assert.Equal((4f, 60u, 5f, start), Shake(character));
    }

    [Fact]
    public void TheEquippedItemsAttachModelsGoWithTheCharacter()
    {
        var weapon = TestWorld.Node("weapon_trail", ("RPGCLASS", "melee"), ("ITEMTYPE", "0"), ("MODEL", @"weapons\test"),
            ("ATTACHMODEL", "DoubleTrail:Trail_Sword02,2,3"), ("ATTACHMODEL1", "3#Sprite:S_Spark01"),
            ("ATTACHMODEL3", "dropped"));
        var shield = TestWorld.Node("item_shield_trail", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x100"),
            ("MODEL", "Sphere:Shield01"), ("ATTACHMODEL2", "DynLight:LO=0 0 50"));
        var world = World(weapon, shield);
        var character = Character(world, "0,0,1", ("WEAPON_TRAIL", ""), ("ITEM_SHIELD_TRAIL", ""));
        var state = character.State;

        Assert.Equal(Model(world, "DoubleTrail:Trail_Sword02,2,3"), state.WeaponAttachModel0);
        Assert.Equal(255, state.WeaponAttachPoint0);
        Assert.Equal(Model(world, "Sprite:S_Spark01"), state.WeaponAttachModel1);
        Assert.Equal(3, state.WeaponAttachPoint1);
        Assert.Equal(0, state.WeaponAttachModel2);

        // A model with ':' is a procedural model now, not dropped.
        Assert.Equal(Model(world, "Sphere:Shield01"), state.ShieldModel);
        Assert.Equal((0, 0), (state.ShieldAttachModel0, state.ShieldAttachModel1));
        Assert.Equal(Model(world, "DynLight:LO=0 0 50"), state.ShieldAttachModel2);
        Assert.Equal(255, state.ShieldAttachPoint2);
        Assert.DoesNotContain(Enumerable.Range(1, world.Resources.Count - 1), number => world.Resources.NameOf(number).Contains("dropped", StringComparison.Ordinal));
    }

    [Fact]
    public void TheTrailBitStandsWhileTheMeleeAttackRuns()
    {
        var rig = CombatTests.MeleeWorld(window: true, unarmed: false);
        Assert.Equal(0, rig.Attacker.State.WeaponFlags & CharacterItemFlags.EvolveClientTrail);
        Press(rig.World, rig.Player, []);
        var attack = rig.Attacker.Core.Anim2;
        Assert.NotEqual(0, rig.Attacker.State.WeaponFlags & CharacterItemFlags.EvolveClientTrail);

        var ticks = 0;
        while (rig.Attacker.Core.Anim2 == attack && ticks++ < 60)
        {
            Assert.NotEqual(0, rig.Attacker.State.WeaponFlags & CharacterItemFlags.EvolveClientTrail);
            Continue(rig.World, rig.Player, []);
        }

        Assert.NotEqual(attack, rig.Attacker.Core.Anim2);
        Assert.Equal(0, rig.Attacker.State.WeaponFlags & CharacterItemFlags.EvolveClientTrail);
    }

    private static (float, uint, float, int) Shake(CharacterObject character) =>
        (character.State.ShakeStrength, character.State.ShakeDuration, character.State.ShakeSpeed, character.State.ShakeStart);

    private static void Text(ServerWorld world, CharacterObject character, string text) =>
        world.Send(character.Index, new ObjectMessage(GameMessages.CameraShake, Data: text));

    private static ushort Model(ServerWorld world, string name) => (ushort)world.Resources.Find(ResourceNames.Model(name));

    private static Surface SurfaceOf(MediumFlags medium) => new("WALL", SurfaceFlags.None, "", 0, 0, 0, 0, 0, 0, 0,
        [new SurfaceSequence(0, 0, 0, 0, [new SurfaceKeyFrame(1, default, "", 1, 0, 0, [], [], MediumDescription.SolidSpace with { Flags = (uint)medium }, [])])],
        new Dictionary<string, string>(), null);

    private static void Press(ServerWorld world, Player player, List<ClassMessage> sent)
    {
        Continue(world, player, sent, ControlButtons.Attack);
        Continue(world, player, sent);
    }

    private static void Continue(ServerWorld world, Player player, List<ClassMessage> sent, ControlButtons buttons = ControlButtons.None)
    {
        var record = ControlRecord.Buttons(buttons);
        record.Time = ControlQueue.FrameMs;
        player.Receive(record);
        world.Simulate();
        sent.AddRange(world.ClassMessages);
    }

    // The room of TestBsp.Level, x and y in [−100, 100], z in [0, 200], with the items' templates.
    private static ServerWorld World(params RegistryNode[] templates)
    {
        var generic = TestWorld.Node("use_generic", ("RPGCLASS", "item"), ("ITEMTYPE", "0x10e"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([generic, .. templates]));
        files.AddWorld("Physics.xw", TestBsp.Level(100, 200, []));
        var world = new ServerWorld(TestWorld.ServerClasses(), files,
            new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign", Seed = 1 });
        world.ChangeWorld("Physics", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        return world;
    }

    private static CharacterObject Character(ServerWorld world, string origin, params (string Key, string Value)[] rpgKeys)
    {
        var node = TestWorld.Node("character", ("CLASSNAME", "Character"), ("ORIGIN", origin),
            ("PHYS_WIDTH", "13"), ("AI_ACTIVATED", "1"));
        var rpg = TestWorld.Node("RPGOBJECT", [("ATTRIB_WAIT", "0"), ("ATTRIB_HEALTH", "100"), ("ATTRIB_MAXHEALTH", "100"), .. rpgKeys]);
        rpg.Value = "char";
        node.Add(rpg);
        return Assert.IsType<CharacterObject>(world[world.Create(node)]);
    }
}
