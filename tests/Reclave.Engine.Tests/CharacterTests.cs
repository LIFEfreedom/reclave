using System.Globalization;
using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Animations;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Tests;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The character on the server over the synthetic level: speeds, jump, step, slope, falls and their
/// damage, ladder, water, crouching, sleep, death and appearing again, and the original's errors the
/// remake fixes (analysis/gameplay/physics.md §Персонаж).
/// </summary>
public class CharacterTests
{
    /// <summary>Gravity in the air per tick²: 2·(1 − 0.001).</summary>
    private const float Gravity = 1.998f;

    /// <summary>What the air takes of the velocity a call: slot 49 moves it by the length of (k, k, k), k = THICKNESS·|v|.</summary>
    private static readonly float AirDrag = 0.02f * MathF.Sqrt(3);

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", true)]
    [InlineData("2", false)]
    public void NoShadowKeyUsesOriginalEqualityAndRetainsOtherOptions(string value, bool expected)
    {
        var rig = Rig.ForPlayer([], keys: [("NO_SHADOW", value)]);
        Assert.Equal(expected, (rig.Character.State.Options & CharacterOptions.NoShadow) != 0);
        rig.Character.State.Options |= CharacterOptions.NoShadow | CharacterOptions.NoHud;
        Assert.True(ServerWorld.EvalKey(rig.Character, new RegistryNode("NO_SHADOW", "0")));
        Assert.Equal(CharacterOptions.NoHud, rig.Character.State.Options & (CharacterOptions.NoShadow | CharacterOptions.NoHud));
    }

    [Fact]
    public void CharacterUsesItsRpgAttributesAndEquippedItems()
    {
        var item = TestWorld.Node("item_base", ("RPGCLASS", "item"));
        var generic = TestWorld.Node("use_generic", ("CLASSNAME", "item_base"), ("ITEMTYPE", "0x10e"));
        var weapon = TestWorld.Node("weapon_test", ("RPGCLASS", "melee"), ("ITEMTYPE", "0"),
            ("MODEL", @"weapons\test"), ("FLAGS", "aiming"), ("ATTACHROTTRACK", "4"),
            ("ATTACHPOINT", "2"), ("ATTACHANGLES", "0,0.25,0.5"), ("ANIMTIMESCALE", "1.5"));
        var shield = TestWorld.Node("item_shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101"),
            ("MODEL", @"shields\test"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([item, generic, weapon, shield]));
        files.AddWorld("Physics.xw", TestBsp.Level(100, 200, []));
        var world = new ServerWorld(TestWorld.ServerClasses(), files,
            new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);

        var keys = Rig.CharacterKeys("0,0,1", ("AI_ACTIVATED", "1"), ("TEAM", "2"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_HEALTH", "75"), ("ATTRIB_MAXHEALTH", "120"),
            ("SKILL_SWORD", "1.5"), ("WEAPON_TEST", ""), ("ITEM_SHIELD_TEST", ""));
        rpg.Value = "char";
        keys.Add(rpg);
        var character = Assert.IsType<CharacterObject>(world[world.Create(keys)]);

        Assert.Equal(75, character.State.Health);
        Assert.Equal(120, character.State.MaxHealth);
        Assert.IsType<RpgMelee>(character.Rpg.Inventories[0].Equipped);
        Assert.IsType<RpgShield>(character.Rpg.Inventories[1].Equipped);
        Assert.NotEqual(0, character.State.WeaponModel);
        Assert.NotEqual(0, character.State.ShieldModel);
        Assert.Equal(4, character.State.WeaponNode);
        Assert.Equal(2, character.State.WeaponPoint);
        Assert.Equal(CharacterItemFlags.Aiming, character.State.WeaponFlags & CharacterItemFlags.Aiming);
        Assert.Equal(1.5f, character.State.AnimationTimeScale);

        world.Send(character.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(25, DamageType.None)));
        Assert.Equal(50, character.Rpg.Attribute("health").Current);
        Assert.Equal(50, character.State.Health);
        Assert.Equal(1, world.Send(character.Index, new ObjectMessage(GameMessages.Heal, 20)));
        Assert.Equal(70, character.State.Health);
        Assert.Equal(1, world.Send(character.Index, new ObjectMessage(GameMessages.AddCoins, 7)));
        Assert.Equal(7, character.Coins);
        Assert.Equal(7, character.Coins);
        Assert.Equal(2, world.Send(character.Index, new ObjectMessage(GameMessages.CharacterTeam)));
        Assert.Equal(384, world.Send(character.Index, new ObjectMessage(GameMessages.Skill, Data: "sword")));
        Assert.Equal(1, world.Send(character.Index, new ObjectMessage(GameMessages.SetWait, -1)));
        Assert.Equal(10000, character.Rpg.Attribute("wait").Current);
    }

    [Fact]
    public void RpgCommandsSwitchAtTheMidpointAndActivateForcedItems()
    {
        var item = TestWorld.Node("item_base", ("RPGCLASS", "item"));
        var generic = TestWorld.Node("use_generic", ("CLASSNAME", "item_base"), ("ITEMTYPE", "0x10e"));
        var first = TestWorld.Node("weapon_first", ("RPGCLASS", "melee"), ("ITEMTYPE", "0"),
            ("MODEL", @"weapons\first"), ("SOUND_UNEQUIP", "put_away"));
        var second = TestWorld.Node("weapon_second", ("RPGCLASS", "melee"), ("ITEMTYPE", "9"),
            ("MODEL", @"weapons\second"), ("EQUIPANIM_MIDTIME", "0.1"), ("SOUND_EQUIP", "draw"));
        var potion = TestWorld.Node("item_potion_test", ("RPGCLASS", "potion"), ("ITEMTYPE", "0x106"),
            ("FLAGS", "forceselected"), ("NUMITEMS", "1"), ("POTION_HEALTH", "20"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([item, generic, first, second, potion]));
        files.AddWorld("Physics.xw", TestBsp.Level(100, 200, []));
        var world = new ServerWorld(TestWorld.ServerClasses(), files,
            new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        var keys = Rig.CharacterKeys("0,0,1", ("AI_ACTIVATED", "1"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"), ("WEAPON_FIRST", ""),
            ("WEAPON_SECOND", ""), ("ITEM_POTION_TEST", ""));
        rpg.Value = "char";
        keys.Add(rpg);
        var character = Assert.IsType<CharacterObject>(world[world.Create(keys)]);
        var firstModel = world.Resources.Model(@"weapons\first");
        var secondModel = world.Resources.Model(@"weapons\second");
        Assert.Equal(firstModel, character.State.WeaponModel);

        character.State.HeadMedium = MediumFlags.Liquid;
        Assert.True(character.ProcessControl(ControlRecord.Command(ControlCommands.NextWeapon)));
        Assert.Equal("weapon_first", character.Rpg.Inventories[0].Selected!.Name, ignoreCase: true);
        character.State.HeadMedium = MediumFlags.None;
        Assert.True(character.ProcessControl(ControlRecord.Command(ControlCommands.NextWeapon)));
        Assert.Equal("weapon_second", character.Rpg.Inventories[0].Selected!.Name, ignoreCase: true);
        Assert.Equal(firstModel, character.State.WeaponModel);
        Assert.Contains(world.Sounds, sound => sound.Sound == world.SoundNumber("put_away"));
        Assert.Contains(world.Sounds, sound => sound.Sound == world.SoundNumber("draw"));
        world.Simulate();
        Assert.Equal(firstModel, character.State.WeaponModel);
        world.Simulate();
        Assert.Equal(secondModel, character.State.WeaponModel);

        character.Rpg.Attribute("health").Current = 50;
        Assert.True(character.ProcessControl(new ControlRecord(ControlType.ActivateItem, "0x106"u8)));
        Assert.Equal(70, character.Rpg.Attribute("health").Current);
        Assert.Null(character.Rpg.FindItem(0x106));
    }

    [Fact]
    public void ADeadHeroDrinksNoPotionAndSwitchesNoWeapon()
    {
        // A potion pressed right after the killing blow played its drink on the body before the defeat screen.
        var first = TestWorld.Node("weapon_first", ("RPGCLASS", "melee"), ("ITEMTYPE", "0"), ("MODEL", @"weapons\first"));
        var second = TestWorld.Node("weapon_second", ("RPGCLASS", "melee"), ("ITEMTYPE", "9"), ("MODEL", @"weapons\second"));
        var potion = TestWorld.Node("item_potion_test", ("RPGCLASS", "potion"), ("ITEMTYPE", "0x106"),
            ("NUMITEMS", "1"), ("POTION_HEALTH", "20"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([first, second, potion]));
        files.AddWorld("Physics.xw", TestBsp.Level(100, 200, []));
        var world = new ServerWorld(TestWorld.ServerClasses(), files,
            new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        var keys = Rig.CharacterKeys("0,0,1");
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"), ("WEAPON_FIRST", ""), ("WEAPON_SECOND", ""), ("ITEM_POTION_TEST", ""));
        rpg.Value = "char";
        keys.Add(rpg);
        var character = Assert.IsType<CharacterObject>(world[world.Create(keys)]);
        world.Simulate();

        character.Die(-1, DamageType.None);
        Assert.True(character.IsDead);
        var health = character.Rpg.Attribute("health").Current;
        Assert.True(character.ProcessControl(new ControlRecord(ControlType.ActivateItem, "0x106"u8)));
        Assert.Equal(health, character.Rpg.Attribute("health").Current);
        Assert.NotNull(character.Rpg.FindItem(0x106));
        Assert.True(character.ProcessControl(ControlRecord.Command(ControlCommands.NextWeapon)));
        Assert.Equal("weapon_first", character.Rpg.Inventories[0].Selected!.Name, ignoreCase: true);
    }

    [Fact]
    public void UseHintConsumesAKeyAndFiresItsTrigger()
    {
        var generic = TestWorld.Node("use_generic", ("RPGCLASS", "pickup"), ("ITEMTYPE", "0x10e"), ("DONTDESTROY", "1"));
        var key = TestWorld.Node("item_key_test", ("RPGCLASS", "pickup"), ("ITEMTYPE", "0x101"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([generic, key]));
        files.AddWorld("Physics.xw", TestBsp.Level(100, 200, []));
        var world = new ServerWorld(TestWorld.ServerClasses(), files,
            new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);

        var keys = Rig.CharacterKeys("0,0,1");
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"), ("ITEM_KEY_TEST", ""));
        rpg.Value = "char";
        keys.Add(rpg);
        var player = world.AddPlayer(0);
        var character = Assert.IsType<CharacterObject>(world[world.Create(keys, parameters: [player.Slot])]);
        world.SetPlayerObject(player.Slot, character.Index);
        var target = Assert.IsType<ProbeObject>(world[world.Create(TestWorld.Node("target", ("CLASSNAME", "Probe")))]);

        Assert.Equal(1, world.Send(character.Index,
            new ObjectMessage(GameMessages.UseHint, Sender: target.Index, Data: "item_key_test")));
        var idle = ControlRecord.Buttons(ControlButtons.None);
        idle.Time = 1;
        player.Receive(idle);
        var attack = ControlRecord.Buttons(ControlButtons.Attack2);
        attack.Time = ControlQueue.FrameMs;
        player.Receive(attack);
        world.Simulate();
        var release = ControlRecord.Buttons(ControlButtons.None);
        release.Time = ControlQueue.FrameMs;
        player.Receive(release);
        world.Simulate();

        Assert.Contains(new ObjectMessage(ObjectMessages.Impulse, 1, 0, character.Index), target.Messages);
        Assert.DoesNotContain(character.Rpg.Inventories[1].Items,
            item => item.Name.Equals("item_key_test", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(1f, 8f, 1f)]
    [InlineData(0.5f, 4f, 0.675f)]
    [InlineData(0.05f, 0f, 0.35f)]
    public void APlayerRunsOrWalksAtItsSpeed(float forward, float target, float control)
    {
        // Run 8 or walk 4 (the input is 1 or 0.5, nothing below 0.1); each tick the ground gives
        // back c·(t − v) of what is missing, c = 0.35 + 0.65·|m|, and the air takes 3.46 %:
        // v = c·t / (c + drag) — 7.73 and 3.80 a tick.
        var rig = Rig.ForPlayer([]);
        for (var tick = 0; tick < 12; tick++)
        {
            rig.Tick(ControlRecord.Move(new Vector3(forward, 0, 0)));
        }

        var v = rig.Character.Core.Velocity;
        Assert.Equal(control * target / (control + AirDrag), v.X, 3);
        Assert.Equal(0, v.Y, 3);
        Assert.Equal(0, rig.Position.Z, 2);
    }

    [Fact]
    public void APlayerBackpedalsThirtyPercentSlower()
    {
        var rig = Rig.ForPlayer([]);
        for (var tick = 0; tick < 12; tick++)
        {
            rig.Tick(ControlRecord.Move(new Vector3(1, 0, 0)));
        }

        var forward = rig.Character.Core.Velocity.X;
        for (var tick = 0; tick < 30; tick++)
        {
            rig.Tick(ControlRecord.Move(new Vector3(-1, 0, 0)));
        }

        var backward = rig.Character.Core.Velocity.X;
        Assert.True(forward > 0); Assert.True(backward < 0);
        Assert.InRange(-backward / forward, 0.65, 0.75);
    }

    [Fact]
    public void AnNpcBackpedalsAtFullSpeed()
    {
        // The script order drives the NPC like production does; the empty level ends near
        // ±90, so both speeds are read mid-flight, before either wall.
        var world = PhysicsTests.Level([]);
        var npc = Rig.Npc(world, "0,0,1");
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 20, Data: "1,0,0"));
        for (var tick = 0; tick < 6; tick++)
        {
            world.Simulate();
        }

        var forward = npc.Core.Velocity.X;
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 20, Data: "-1,0,0"));
        for (var tick = 0; tick < 8; tick++)
        {
            world.Simulate();
        }

        var backward = npc.Core.Velocity.X;
        Assert.True(forward > 0); Assert.True(backward < 0);
        Assert.InRange(-backward / forward, 0.9, 1.1);
    }

    [Fact]
    public void ANoclipPlayerBackpedalsAtFullSpeed()
    {
        var rig = Rig.ForPlayer([]);
        rig.Player.Cheats = true;
        rig.Tick(ControlRecord.Command(ControlCommands.Noclip));
        rig.Tick(ControlRecord.Buttons(ControlButtons.None));
        Assert.Equal(CharacterPhysicsType.Noclip, CharacterStep.PhysicsTypeOf(rig.Character.Core));
        for (var tick = 0; tick < 12; tick++)
        {
            rig.Tick(ControlRecord.Move(new Vector3(1, 0, 0)));
        }

        var forward = rig.Character.Core.Velocity.X;
        for (var tick = 0; tick < 30; tick++)
        {
            rig.Tick(ControlRecord.Move(new Vector3(-1, 0, 0)));
        }

        var backward = rig.Character.Core.Velocity.X;
        Assert.True(forward > 0); Assert.True(backward < 0);
        Assert.InRange(-backward / forward, 0.9, 1.1);
    }

    [Theory]
    [InlineData("13")]
    [InlineData("15")]
    public void AJumpRisesAsHighAsItsSpeedAllows(string jump)
    {
        var rig = Rig.ForPlayer([], keys: ("SPEED_JUMP", jump));
        for (var tick = 0; tick < 4; tick++)
        {
            rig.Tick(ControlRecord.Buttons(ControlButtons.None));
        }

        var floor = rig.Position.Z;
        var top = floor;
        var inAir = 0;
        rig.Tick(ControlRecord.Buttons(ControlButtons.Jump));
        for (var tick = 0; tick < 40; tick++)
        {
            rig.Tick(ControlRecord.Buttons(ControlButtons.Jump));
            top = MathF.Max(top, rig.Position.Z);
            inAir += rig.Position.Z > floor + 0.5f ? 1 : 0;
        }

        // The jump's own step has no gravity (the ground set "supported" before the jump), then
        // each tick the air takes its share and gravity 1.998: 45.6 and 57.8 for a whole tick, not
        // J²/2g. The rig's records stand at 2/128 of their tick, so the jump's step is 126/128.
        var j = float.Parse(jump, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(Apex(j, 126f / 128), top - floor, 2);
        Assert.InRange(inAir, 12, 16);

        // A held jump jumps once: the button re-arms only when released.
        Assert.Equal(floor, rig.Position.Z, 1);
    }

    [Fact]
    public void ALandingJumpHasItsVoiceLine()
    {
        // Р15: the jump on landing (event 2) gave no line, the jump from the ground (20) does.
        var rig = Rig.ForPlayer([]);
        rig.Tick(ControlRecord.Buttons(ControlButtons.Jump));
        rig.Tick(ControlRecord.Buttons(ControlButtons.None));
        Assert.Equal(CharacterLines.Jump, rig.Character.LastLine.Line);
        var first = rig.Character.LastLine.Tick;
        rig.Tick(ControlRecord.Buttons(ControlButtons.Jump));
        var rising = 0;
        for (var tick = 0; tick < 30 && rising == 0; tick++)
        {
            var before = rig.Character.Core.Velocity.Z;
            rig.Tick(ControlRecord.Buttons(ControlButtons.Jump));
            rising = before < 0 && rig.Character.Core.Velocity.Z > 0 ? rig.World.Tick : 0;
        }

        Assert.NotEqual(0, rising);
        Assert.True(rig.Character.LastLine.Tick > first, $"{rig.Character.LastLine}");
    }

    [Fact]
    public void TheCameraAssistRestsInItsDeadZone()
    {
        // Р15, physics.md п. 12: the original pulled the pitch to −0.045 and made it jitter there.
        // The pull is min(2, |v|)·0.00125 a tick, 10 ticks after the mouse moved the pitch; the room
        // is long enough to run for 70 ticks.
        var rig = Rig.ForPlayer(PhysicsTests.RoomOf(TestBsp.Level(1000, 200, []), "GameCampaign"), origin: "-900,0,1");
        for (var tick = 0; tick < 3; tick++)
        {
            rig.Tick(ControlRecord.Buttons(ControlButtons.None));
        }

        rig.Character.State.Options |= CharacterOptions.CameraAssist;
        rig.Tick(ControlRecord.Look(0, -3276, 0));
        for (var tick = 0; tick < 30; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.UnitX));
        }

        Assert.True(rig.Character.Core.Velocity.X > 7, $"{rig.Character.Core.Velocity}");
        Assert.Equal(-3276 / 65536f, rig.Character.Motion.Angles.Y, 5);

        // Below the zone it comes up into it, at most one pull past −0.055, and stays.
        rig.Tick(ControlRecord.Look(0, -3276, 0), ControlRecord.Move(Vector3.UnitX));
        for (var tick = 0; tick < 40; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.UnitX));
        }

        var settled = rig.Character.Motion.Angles.Y;
        Assert.InRange(settled, -0.055f, -0.055f + 0.0025f);
        rig.Tick(ControlRecord.Move(Vector3.UnitX));
        Assert.Equal(settled, rig.Character.Motion.Angles.Y, 6);
    }

    private static float Apex(float jump, float firstStep)
    {
        var keep = 1 - AirDrag;
        var v = jump * keep;
        var z = v * firstStep;
        var top = z;
        while (v > 0)
        {
            v *= keep;
            z += v - (Gravity / 2);
            v -= Gravity;
            top = MathF.Max(top, z);
        }

        return top;
    }

    [Theory]
    [InlineData(12f, true)]
    [InlineData(13f, false)]
    public void AStepOfTwelveAndAHalfIsClimbed(float height, bool climbed)
    {
        var rig = Rig.ForPlayer([TestBrush.Box(new Vector3(40, -100, 0), new Vector3(100, 100, height))]);
        for (var tick = 0; tick < 20; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.UnitX));
        }

        if (climbed)
        {
            Assert.True(rig.Position.X > 50, $"{rig.Position}");
            Assert.Equal(height, rig.Position.Z, 0);
        }
        else
        {
            Assert.InRange(rig.Position.X, 20, 40 - 13);
            Assert.Equal(0, rig.Position.Z, 1);
        }
    }

    [Theory]
    [InlineData(20f, true)]
    [InlineData(60f, false)]
    public void ASlopeUpTo46DegreesCanBeWalkedUp(float rise, bool walkable)
    {
        // A ramp from x 30 to 70: 20 up over 40 (27°) or 60 up (56°), a shelf after it.
        var rig = Rig.ForPlayer(
            [TestBrush.Ramp(30, 70, -100, 100, 0, rise), TestBrush.Box(new Vector3(70, -100, 0), new Vector3(100, 100, rise))],
            origin: "0,0,1");
        for (var tick = 0; tick < 30; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.UnitX));
        }

        if (walkable)
        {
            Assert.True(rig.Position.X > 70 && rig.Position.Z > rise - 1, $"{rig.Position}");
        }
        else
        {
            Assert.True(rig.Position.Z < rise / 2, $"{rig.Position}");
        }
    }

    [Theory]
    [InlineData(30f, -1, 100, 100)]
    [InlineData(120f, CharacterLines.LandMedium, 100, 100)]
    [InlineData(250f, CharacterLines.LandMedium, 70, 90)]
    [InlineData(400f, CharacterLines.LandHard, 10, 40)]
    [InlineData(600f, CharacterLines.Death, -1000, 0)]
    public void AFallSoundsAboveTwelveAndHurtsAboveTwentyFour(float height, int line, int least, int most)
    {
        // With the air's drag the speed at the floor is 10 from 30, 19 from 120, 26 from 250, 31
        // from 400 and 36 from 600: a line above 12 (22 up to 19, 23 up to 27, 24 above), above 24
        // (s − 24)·0.1 of the maximum of 100.
        var world = PhysicsTests.RoomOf(TestBsp.Level(100, 1000, []), "GameCampaign");
        var npc = Rig.Npc(world, $"0,0,{height}");
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 2)); // Проверяем падение без реплик мирного поведения.
        for (var tick = 0; tick < 60; tick++)
        {
            world.Simulate();
        }

        Assert.Equal(line, npc.LastLine.Line);
        Assert.InRange(npc.State.Health, least, most);
        Assert.Equal(most <= 0, npc.IsDead);
        if (npc.IsDead)
        {
            Assert.Equal(CharacterPhysicsType.Dead, CharacterStep.PhysicsTypeOf(npc.Core));
        }
    }

    [Fact]
    public void ADamageVolumeHurtsAStandingPlayer()
    {
        // The lava pit of Kam-Zara (docs/levels/Kam-Zara.md D): a brush volume with DAMAGE 100 at
        // HITSPERSECOND 20 hurts whoever stands in it five a tick, not only while falling in.
        var volume = TestBsp.Block(TestBrush.Box(new Vector3(-30, -30, 0), new Vector3(30, 30, 60)));
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld([], volume), "GameCampaign",
            TestWorld.Node("lava", ("CLASSNAME", "Trigger_Damage"), ("BSPMODELINDEX", "1"),
                ("ORIGIN", "0,0,0"), ("DAMAGE", "100"), ("HITSPERSECOND", "20")));
        var rig = Rig.ForPlayer(world, "0,0,1", ("PROTECTION_FACTOR_SKIN", "0, Fire=0"));
        var trigger = world.Objects.Single(obj => obj.ClassName.Contains("damage", StringComparison.OrdinalIgnoreCase));
        Assert.True(trigger.Core.Physics.Primitive == PrimitiveType.Model, $"trigger prim {trigger.Core.Physics.Primitive}");
        Assert.True(world.Physics.Touches(trigger.Index, rig.Index), "trigger does not touch player");
        Assert.True(world.Physics.Touches(rig.Index, trigger.Index), "player does not touch trigger");
        var health = rig.Character.State.Health;
        for (var tick = 0; tick < 10; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.Zero));
        }

        Assert.True(rig.Character.State.Health < health, $"health {rig.Character.State.Health} of {health}");
    }

    [Fact]
    public void ADamageVolumeHurtsAPlayerRestingOnAMediumFloor()
    {
        // The bottom of the Kam-Zara lava lake is a PhysSolid leaf with no face on it: a box
        // rests there by the BSP centre fallback alone, its placements are blocked and let no
        // intersection notifications out — the volume must still hurt whoever stands in it.
        var volume = TestBsp.Block(TestBrush.Box(new Vector3(-30, -30, 0), new Vector3(30, 30, 60)));
        var world = PhysicsTests.RoomOf(TestBsp.MediumFloorWorld(volume), "GameCampaign",
            TestWorld.Node("lava", ("CLASSNAME", "Trigger_Damage"), ("BSPMODELINDEX", "1"),
                ("ORIGIN", "0,0,0"), ("DAMAGE", "40"), ("HITSPERSECOND", "20")));
        var rig = Rig.ForPlayer(world, "0,0,30", ("PROTECTION_FACTOR_SKIN", "0, Fire=0"));
        for (var tick = 0; tick < 25; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.Zero));
        }

        var resting = rig.Position;
        var health = rig.Character.State.Health;
        Assert.True(health > 0, $"dead before resting: {health}");
        for (var tick = 0; tick < 25; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.Zero));
        }

        Assert.Equal(resting, rig.Position);
        Assert.True(rig.Character.State.Health < health,
            $"health {rig.Character.State.Health} of {health} while standing in the volume");
    }

    private static readonly (string Key, string Value) LavaSkin = ("PROTECTION_FACTOR_SKIN", "0, Fire=0");

    private static ServerWorld LavaWorld(params RegistryNode[] objects) =>
        PhysicsTests.RoomOf(TestBsp.MediumFloorWorld(TestBsp.Block(TestBrush.Box(new Vector3(-30, -30, 0), new Vector3(30, 30, 60)))), "GameCampaign",
            [TestWorld.Node("lava", ("CLASSNAME", "Trigger_Damage"), ("TARGETNAME", "lava"), ("BSPMODELINDEX", "1"),
                ("ORIGIN", "0,0,0"), ("DAMAGE", "40"), ("HITSPERSECOND", "20")), .. objects]);

    private static void AssertRestingPlayerIsHurt(Rig rig)
    {
        for (var tick = 0; tick < 25; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.Zero));
        }

        var health = rig.Character.State.Health;
        Assert.True(health > 0, $"dead before resting: {health}");
        for (var tick = 0; tick < 25; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.Zero));
        }

        Assert.True(rig.Character.State.Health < health,
            $"health {rig.Character.State.Health} of {health} while standing in the volume");
    }

    [Fact]
    public void AnItemInADamageVolumeDoesNotShieldTheStandingPlayer()
    {
        // The poll reports pickups as well. One lying first in the report takes no damage, so
        // it must not take the tick either: the player would stand in the lava unharmed for good.
        var world = LavaWorld(PhysicsTests.Probe("item", "0,0,30", "BOX,8,8,8,0,0,0,0,pickup,world"));
        AssertRestingPlayerIsHurt(Rig.ForPlayer(world, "0,0,30", LavaSkin));
    }

    [Fact]
    public void ACorpseInADamageVolumeDoesNotShieldTheStandingPlayer()
    {
        var world = LavaWorld();
        var npc = Rig.Npc(world, "-16,0,30", LavaSkin);
        var rig = Rig.ForPlayer(world, "16,0,30", LavaSkin);
        // First in the report; the hero would be dead too if the lava had to kill it.
        npc.Die(-1, DamageType.None);
        Assert.True(npc.IsDead);
        AssertRestingPlayerIsHurt(rig);
    }

    // ReviewV12 W12-3: the first in the report took the tick, and the second stood in the lava unharmed.
    [Fact]
    public void ADamageVolumeHurtsEveryoneInItTheSame()
    {
        var world = LavaWorld();
        var npc = Rig.Npc(world, "-16,0,30", LavaSkin);
        var rig = Rig.ForPlayer(world, "16,0,30", LavaSkin);
        var (first, second) = (npc.State.Health, rig.Character.State.Health);
        for (var tick = 0; tick < 25; tick++) { rig.Tick(ControlRecord.Move(Vector3.Zero)); }
        Assert.False(npc.IsDead);
        Assert.True(npc.State.Health < first);
        Assert.Equal(first - npc.State.Health, second - rig.Character.State.Health);
    }

    [Fact]
    public void ADamageVolumeHitsOnceATickPastTheSixteenBitTick()
    {
        // The tick mark is 16 bits wide. Compared as an int it stops matching at tick 32768,
        // 27 minutes into a server's life, and every report of one tick would hit.
        var world = LavaWorld();
        var rig = Rig.ForPlayer(world, "80,0,30", LavaSkin);
        var lava = world.FindAll("LAVA")[0].Index;
        typeof(ServerWorld).GetField(PrivateMembers.ServerWorld.TickBackingField, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(world, 40_000);
        var health = rig.Character.State.Health;
        world.Send(lava, new ObjectMessage(PhysicsMessages.Intersection, rig.Index));
        world.Send(lava, new ObjectMessage(PhysicsMessages.Intersection, rig.Index));
        Assert.Equal(health - 2, rig.Character.State.Health);
    }

    [Fact]
    public void ALadderTakesAPlayerUpAndOverItsTop()
    {
        var rig = Rig.ForPlayer([TestBrush.Box(new Vector3(30, -100, 0), new Vector3(100, 100, 80), surface: TestBsp.LadderSurface)]);
        var climbed = false;
        for (var tick = 0; tick < 80 && !climbed; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.UnitX));
            climbed = CharacterStep.ControlModeOf(rig.Character.Core) == ControlMode.Ladder && rig.Position.Z > 10;
        }

        // SPEED_FORWARD/4 up the wall, the air's share taken after the velocity is set.
        Assert.True(climbed, $"{rig.Position}");
        Assert.Equal(2 * (1 - AirDrag), rig.Character.Core.Velocity.Z, 3);
        for (var tick = 0; tick < 60; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.UnitX));
        }

        Assert.Equal(ControlMode.Normal, CharacterStep.ControlModeOf(rig.Character.Core));
        Assert.True(rig.Position.X > 30 && rig.Position.Z >= 80, $"{rig.Position}");
    }

    [Fact]
    public void TurningAwayFromALadderDoesNotThrowThePlayerUp()
    {
        // Р15, physics.md п. 8: only the top edge throws; the original threw on any exit after five ticks.
        var rig = Rig.ForPlayer([TestBrush.Box(new Vector3(30, -100, 0), new Vector3(100, 100, 200), surface: TestBsp.LadderSurface)]);
        for (var tick = 0; tick < 30; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.UnitX));
        }

        Assert.Equal(ControlMode.Ladder, CharacterStep.ControlModeOf(rig.Character.Core));
        rig.Tick(ControlRecord.Look(0, 0, short.MinValue), ControlRecord.Move(Vector3.Zero));
        rig.Tick(ControlRecord.Move(Vector3.Zero));
        rig.Tick(ControlRecord.Move(Vector3.Zero));
        Assert.Equal(ControlMode.Normal, CharacterStep.ControlModeOf(rig.Character.Core));
        Assert.True(rig.Character.Core.Velocity.Z < 1, $"{rig.Character.Core.Velocity}");
    }

    [Fact]
    public void WaterHoldsACharacterUpAndItSwimsToTheTop()
    {
        var world = PhysicsTests.Level([TestBrush.Box(new Vector3(-100, -100, 0), new Vector3(100, 100, 120), TestBsp.Water)]);
        var npc = Rig.Npc(world, "0,0,10");
        var start = world.WorldMatrix(npc.Index).Translation.Z;
        for (var tick = 0; tick < 100; tick++)
        {
            world.Simulate();
        }

        // No gravity in water (density 1); a swimmer with its head under rises to the surface.
        var z = world.WorldMatrix(npc.Index).Translation.Z;
        Assert.True(z > start + 30, $"{z}");
        Assert.True(z < 120, $"{z}");
        Assert.Equal(MediumFlags.Liquid, npc.State.FeetMedium & MediumFlags.Liquid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(140)]
    public void AWaterJumpStartsTheJumpOfTheGroundJump(int group)
    {
        // 1006EC60: trigger_waterjump throws a swimmer out and starts the replacing animation of its
        // weapon's group, base + 9 (10137BE0), the same as the jump from the ground (10158140).
        // The remake set only the velocity (archive #6). Group 140 is the bow's.
        var ground = Rig.ForPlayer([]);
        Arm(ground.Character, group);
        ground.Tick(ControlRecord.Buttons(ControlButtons.Jump));
        ground.Tick(ControlRecord.Buttons(ControlButtons.None));
        var jump = ground.Character.State.ReplacementAnimation;
        Assert.Equal(group + CharacterAnimations.Jump, jump);

        var world = PhysicsTests.Level(
            [TestBrush.Box(new Vector3(-100, -100, 0), new Vector3(100, 100, 120), TestBsp.Water)],
            TestWorld.Node("waterjump", ("CLASSNAME", "trigger_waterjump")));
        var swimmer = Rig.ForPlayer(world, "0,0,10");
        Arm(swimmer.Character, group);
        for (var tick = 0; tick < 5; tick++)
        {
            swimmer.Tick(ControlRecord.Buttons(ControlButtons.None));
        }

        Assert.True(swimmer.Character.State.SwimTicks > 0);
        Assert.Equal(0, swimmer.Character.State.ReplacementAnimation);
        var trigger = world.Objects.Single(obj => obj is TriggerWaterJumpObject).Index;
        world.Send(trigger, new ObjectMessage(ObjectMessages.Impulse, 1, 0, swimmer.Index));
        Assert.Equal(new Vector3(10, 0, 20), swimmer.Character.Core.Velocity);
        Assert.Equal(jump, swimmer.Character.State.ReplacementAnimation);
        Assert.Equal(swimmer.Character.State.Clock, swimmer.Character.State.ReplacementTick);

        static void Arm(CharacterObject character, int group) =>
            character.Core.Anim0 = (short)((character.Core.Anim0 & 0xF) | (group << 4));
    }

    [Fact]
    public void AHeadUnderWaterDrownsAfterAMinuteButAChestDoesNot()
    {
        // Р15, physics.md п. 7: the point above the head counts, a tick at a time.
        var world = PhysicsTests.Level([TestBrush.Box(new Vector3(-100, -100, 0), new Vector3(100, 100, 50), TestBsp.Water)]);
        var wading = Rig.Npc(world, "0,0,1");
        for (var tick = 0; tick < 1400; tick++)
        {
            world.Simulate();
        }

        Assert.Equal(0, wading.State.Drowning);
        Assert.Equal(100, wading.State.Health);

        // Under a thin slab with water above it the point over the head stays in water: past 1 200
        // ticks the swimmer drowns.
        var under = PhysicsTests.Level(UnderASlab());
        var swimmer = Rig.Npc(under, "0,0,1");
        for (var tick = 0; tick < 1400; tick++)
        {
            under.Simulate();
        }

        Assert.Equal(MediumFlags.Liquid, swimmer.State.HeadMedium & MediumFlags.Liquid);
        Assert.InRange(swimmer.State.Drowning, 1350, 1400);
        Assert.True(swimmer.State.Health < 100, $"{swimmer.State.Health}");
    }

    [Fact]
    public void DrowningCountsTicksNotPhysicsSteps()
    {
        // Р15, physics.md п. 7: the original counted every call, and a player turning the mouse —
        // a physics step before each look record — drowned three times as fast.
        var rig = Rig.ForPlayer(UnderASlab());
        var counted = 0;
        for (var tick = 0; tick < 60; tick++)
        {
            if (tick == 50)
            {
                counted = rig.Character.State.Drowning;
            }

            rig.Tick(ControlRecord.Look(0, 0, 300), ControlRecord.Look(0, 0, 300), ControlRecord.Look(0, 0, 300));
        }

        Assert.Equal(MediumFlags.Liquid, rig.Character.State.HeadMedium & MediumFlags.Liquid);
        Assert.True(counted > 0, $"{counted}");
        Assert.Equal(counted + 10, rig.Character.State.Drowning);
    }

    // Water up to 80, a solid slab from 80 to 85 and water again above it: a swimmer stops under the
    // slab with the point 15 over its head in the upper water.
    private static TestBrush[] UnderASlab() =>
    [
        TestBrush.Box(new Vector3(-100, -100, 0), new Vector3(100, 100, 80), TestBsp.Water),
        TestBrush.Box(new Vector3(-100, -100, 80), new Vector3(100, 100, 85)),
        TestBrush.Box(new Vector3(-100, -100, 85), new Vector3(100, 100, 200), TestBsp.Water),
    ];

    [Fact]
    public void ACrouchingPlayerStaysDownUnderALowCeiling()
    {
        var rig = Rig.ForPlayer([TestBrush.Box(new Vector3(30, -100, 40), new Vector3(70, 100, 200))]);
        for (var tick = 0; tick < 3; tick++)
        {
            rig.Tick(ControlRecord.Buttons(ControlButtons.Crouch));
        }

        Assert.Equal(CharacterPhysicsType.Crouching, CharacterStep.PhysicsTypeOf(rig.Character.Core));
        for (var tick = 0; tick < 12; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.UnitX));
        }

        Assert.InRange(rig.Position.X, 35, 65);
        rig.Tick(ControlRecord.Buttons(ControlButtons.None), ControlRecord.Move(Vector3.Zero));
        for (var tick = 0; tick < 3; tick++)
        {
            rig.Tick(ControlRecord.Buttons(ControlButtons.None));
        }

        Assert.Equal(CharacterPhysicsType.Crouching, CharacterStep.PhysicsTypeOf(rig.Character.Core));
        for (var tick = 0; tick < 20; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.UnitX));
        }

        Assert.True(rig.Position.X > 75, $"{rig.Position}");
        Assert.Equal(CharacterPhysicsType.Standing, CharacterStep.PhysicsTypeOf(rig.Character.Core));
    }

    [Fact]
    public void ASleepingNpcFallsWhenItsSupportGoes()
    {
        // Р15, physics.md п. 6: the original left it hanging in the air.
        var world = PhysicsTests.Level([], PhysicsTests.Probe("shelf", "0,0,60", "BOX,30,30,5,0,0,0"));
        var npc = Rig.Npc(world, "0,0,66");
        for (var tick = 0; tick < 40; tick++)
        {
            world.Simulate();
        }

        Assert.True(npc.Motion.Sleep > 4);
        var resting = world.WorldMatrix(npc.Index).Translation.Z;
        Assert.InRange(resting, 64, 68);
        world.Destroy(PhysicsTests.Find(world, "SHELF").Index);
        for (var tick = 0; tick < 30; tick++)
        {
            world.Simulate();
        }

        Assert.True(world.WorldMatrix(npc.Index).Translation.Z < 5, $"{world.WorldMatrix(npc.Index).Translation}");
    }

    [Fact]
    public void AnNpcTicksOnlyOnceUntilAPlayerComesNear()
    {
        // The AI core's activation (100AD070): one tick after appearing, then nothing — no fall
        // either — until a living player comes within max(AWARENESS, SIGHT, HEARING, 1024).
        var world = PhysicsTests.RoomOf(TestBsp.Level(2000, 200, []), "GameCampaign");
        var npc = (CharacterObject)world[world.Create(Rig.CharacterKeys("0,0,100"))]!;
        var rig = Rig.ForPlayer(world, origin: "1500,0,1");
        for (var tick = 0; tick < 30; tick++)
        {
            rig.Tick(ControlRecord.Buttons(ControlButtons.None));
        }

        Assert.False(npc.IsAwake);
        Assert.Equal(1024, npc.ActivationRange);
        var hanging = world.WorldMatrix(npc.Index).Translation.Z;
        Assert.InRange(hanging, 100, 102);
        world.Physics.PlaceAt(rig.Index, new Vector3(1000, 0, 1));
        for (var tick = 0; tick < 30; tick++)
        {
            rig.Tick(ControlRecord.Buttons(ControlButtons.None));
        }

        Assert.True(npc.IsAwake);
        Assert.True(world.WorldMatrix(npc.Index).Translation.Z < 1, $"{world.WorldMatrix(npc.Index).Translation}");
    }

    [Fact]
    public void AKilledPlayerFallsAsABodyAndAsksToAppearAgain()
    {
        var game = PhysicsTests.RoomOf(TestBsp.Level(100, 200, []), "Probe", []);
        var rig = Rig.ForPlayer(game);
        rig.Tick(ControlRecord.Buttons(ControlButtons.None));
        rig.Tick(ControlRecord.Command(ControlCommands.Kill));
        rig.Tick(ControlRecord.Buttons(ControlButtons.None));
        Assert.True(rig.Character.IsDead);
        Assert.Equal(CharacterPhysicsType.Dead, CharacterStep.PhysicsTypeOf(rig.Character.Core));
        Assert.Equal(new Vector3(13, 13, 16), rig.Character.Core.PrimitiveSize);
        Assert.Equal(CollisionFlags.World | CollisionFlags.PhysModel, rig.Character.Core.Intersection);
        var probe = (ProbeObject)game[ServerWorld.GameObjectIndex]!;
        var killed = Assert.Single(probe.Messages, message => message.Code == GameMessages.CharacterKilled);
        Assert.Equal(rig.Player.Slot, killed.Param0);

        // The attack button asks the game after 30 ticks, not before.
        for (var tick = 0; tick < 20; tick++)
        {
            rig.Tick(ControlRecord.Buttons(tick % 2 == 0 ? ControlButtons.Attack : ControlButtons.None));
        }

        Assert.DoesNotContain(probe.Messages, message => message.Code == GameMessages.RespawnRequest);
        for (var tick = 0; tick < 20; tick++)
        {
            rig.Tick(ControlRecord.Buttons(tick % 2 == 0 ? ControlButtons.Attack : ControlButtons.None));
        }

        var request = probe.Messages.First(message => message.Code == GameMessages.RespawnRequest);
        Assert.Equal(rig.Index, request.Sender);
    }

    [Fact]
    public void ADeadPlayerAppearsAgainThroughTheGameAndItsBodyGoes()
    {
        // 0x12F only marks the player's record; the game's tick gives the new character and takes the
        // old body away first (10058E40, 10050F90, GW:100B92E0). Handled at once, the request changed
        // the slots under the players' pass and broke it.
        using var game = GamePlay.In([]);
        var server = game.Server;
        var player = server.Players[0]!;
        var body = player.Object;
        game.Input.Command(game.Time.Now, ControlCommands.Kill);
        for (var frame = 0; frame < 35; frame++)
        {
            game.Frame();
        }

        Assert.True(((CharacterObject)server[body]!).IsDead);
        game.Input.Press(ControlButtons.Attack);
        for (var frame = 0; frame < 3; frame++)
        {
            game.Frame();
        }

        Assert.NotEqual(body, player.Object);
        Assert.False(((CharacterObject)server[player.Object]!).IsDead);
        Assert.Null(server[body]);
        Assert.Single(server.Objects, obj => obj is CharacterObject);
        game.Input.Release(ControlButtons.Attack);
        for (var frame = 0; frame < 10; frame++)
        {
            game.Frame();
        }

        Assert.Equal(player.Object, game.Client.PlayerObject);
        Assert.True(game.Client.Prediction.HasHead);
    }

    [Fact]
    public void ADeadBoxThatDoesNotFitIsTriedAgain()
    {
        // Р15, physics.md п. 11: the original left the living, solid box for good.
        var rig = Rig.ForPlayer([TestBrush.Box(new Vector3(30, -100, 45), new Vector3(100, 100, 200))], keys: ("PHYS_DEAD_RADIUS", "20"));
        for (var tick = 0; tick < 3; tick++)
        {
            rig.Tick(ControlRecord.Buttons(ControlButtons.Crouch));
        }

        for (var tick = 0; tick < 16; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.UnitX));
        }

        Assert.True(rig.Position.X > 45, $"{rig.Position}");
        Assert.Equal(CharacterPhysicsType.Crouching, CharacterStep.PhysicsTypeOf(rig.Character.Core));

        // Crouched under a ceiling at 45 the dead box, raised by 20 to 52, does not fit.
        rig.World.Send(rig.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(1000, DamageType.None)));
        Assert.True(rig.Character.IsDead);
        Assert.Equal(CharacterPhysicsType.Crouching, CharacterStep.PhysicsTypeOf(rig.Character.Core));
        rig.Tick(ControlRecord.Move(Vector3.Zero));
        Assert.Equal(CharacterPhysicsType.Crouching, CharacterStep.PhysicsTypeOf(rig.Character.Core));

        // Out from under it the next tick puts it in.
        rig.World.Physics.PlaceAt(rig.Index, new Vector3(0, 0, 1));
        rig.Tick(ControlRecord.Move(Vector3.Zero));
        Assert.Equal(CharacterPhysicsType.Dead, CharacterStep.PhysicsTypeOf(rig.Character.Core));
    }

    [Fact]
    public void AHiddenBodyStaysHiddenWhenItsDeadBoxFitsLater()
    {
        // The retry of the dead box (Р15) set the type's bits and showed a HIDEWHENDEAD body again.
        var rig = Rig.ForPlayer([TestBrush.Box(new Vector3(30, -100, 45), new Vector3(100, 100, 200))], keys: [("PHYS_DEAD_RADIUS", "20"), ("HIDEWHENDEAD", "1")]);
        for (var tick = 0; tick < 3; tick++)
        {
            rig.Tick(ControlRecord.Buttons(ControlButtons.Crouch));
        }

        for (var tick = 0; tick < 16; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.UnitX));
        }

        rig.World.Send(rig.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(1000, DamageType.None)));
        Assert.NotEqual(ObjectFlags.None, rig.Character.Core.Flags & CharacterFlags.Noclip);
        rig.World.Physics.PlaceAt(rig.Index, new Vector3(0, 0, 1));
        rig.Tick(ControlRecord.Move(Vector3.Zero));
        Assert.Equal(CharacterPhysicsType.Dead, CharacterStep.PhysicsTypeOf(rig.Character.Core));
        Assert.NotEqual(ObjectFlags.None, rig.Character.Core.Flags & CharacterFlags.Noclip);
    }

    [Theory]
    [InlineData("PHYS_IMMUNE", "1")]
    [InlineData("AI_ONSTART_IMMUNE", "1")]
    public void AnImmuneCharacterTakesNoDamageNorPushUntilItIsMadeVulnerable(string key, string value)
    {
        // +932 is one byte (10147860, 100B02E0, 10152EE0 case 0x100D): PHYS_IMMUNE once only cut the
        // amount — the push went on — and 0x100D(0) could not take it away.
        var world = PhysicsTests.RoomOf(TestBsp.Level(200, 200, []), "GameCampaign");
        var npc = Rig.Npc(world, "0,0,1", (key, value));
        world.Simulate();
        Assert.True(npc.IsImmune);
        world.Send(npc.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(50, DamageType.None) { Force = new Vector3(30, 0, 0) }));
        Assert.Equal(100, npc.State.Health);
        Assert.Equal(Vector3.Zero, npc.Core.Velocity with { Z = 0 });
        world.Send(npc.Index, new ObjectMessage(GameMessages.Immortal, 0));
        world.Send(npc.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(50, DamageType.None)));
        Assert.Equal(50, npc.State.Health);
    }

    [Fact]
    public void TheScriptsAiImpulseWakesAnNpcAndTheLevelsImpulseDoesNot()
    {
        // The stand-in for the AI core's activation woke on 0x110, the impulse doors and paths take;
        // the AI takes 0x111 (100AFF00 → 100AD750: 0 and 64–95 wake it).
        var world = PhysicsTests.RoomOf(TestBsp.Level(200, 200, []), "GameCampaign");
        var npc = (CharacterObject)world[world.Create(Rig.CharacterKeys("0,0,100"))]!;
        world.Simulate();
        Assert.False(npc.IsAwake);
        world.Send(npc.Index, new ObjectMessage(ObjectMessages.Impulse, 0));
        Assert.False(npc.IsAwake);
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 1));
        Assert.False(npc.IsAwake);
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 72));
        Assert.True(npc.IsAwake);
    }

    [Fact]
    public void AMoveRecordIsNoMoreThanAFullMove()
    {
        // The server does not trust the client (docs/architecture.md §Сервер): an int16 of 32 767 was
        // a move of 128 — a swim or a flight 100 times too fast.
        var rig = Rig.ForPlayer([]);
        var data = new byte[6];
        BitConverter.TryWriteBytes(data.AsSpan(0), (short)32767);
        BitConverter.TryWriteBytes(data.AsSpan(2), (short)-32768);
        BitConverter.TryWriteBytes(data.AsSpan(4), (short)300);
        rig.Tick(new ControlRecord(ControlType.Move, data));
        rig.Tick(ControlRecord.Buttons(ControlButtons.None));
        Assert.Equal(new Vector3(1, -1, 1), rig.Character.State.Move);
    }

    [Fact]
    public void AKnockbackCutsItsOwnPushNotTheFall()
    {
        // Р15, physics.md п. 10: the original cut the sum, so a hit in a fall stopped the fall.
        var rig = Rig.ForPlayer([], origin: "0,0,100");
        for (var tick = 0; tick < 8; tick++)
        {
            rig.Tick(ControlRecord.Buttons(ControlButtons.None));
        }

        var falling = rig.Character.Core.Velocity;
        Assert.True(falling.Z < -8, $"{falling}");
        rig.World.Send(rig.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(0, DamageType.None) { Force = new Vector3(50, 0, 30) }));
        Assert.Equal(falling + new Vector3(20, 0, 8), rig.Character.Core.Velocity);
    }

    [Fact]
    public void ATelefragKillsAtOnce()
    {
        var world = PhysicsTests.Level([]);
        var npc = Rig.Npc(world, "0,0,1");
        world.Simulate();
        Assert.Equal(0, world.Send(npc.Index, new ObjectMessage(GameMessages.Telefrag, Sender: npc.Index)));
        Assert.False(npc.IsDead);
        Assert.Equal(1, world.Send(npc.Index, new ObjectMessage(GameMessages.Telefrag, Sender: 1)));
        Assert.True(npc.IsDead);
        Assert.Equal(CharacterLines.Death, npc.LastLine.Line);
    }

    [Fact]
    public void NoclipIsACheat()
    {
        var rig = Rig.ForPlayer([]);
        rig.Tick(ControlRecord.Command(ControlCommands.Noclip));
        rig.Tick(ControlRecord.Buttons(ControlButtons.None));
        Assert.Equal(CharacterPhysicsType.Standing, CharacterStep.PhysicsTypeOf(rig.Character.Core));

        rig.Player.Cheats = true;
        rig.Tick(ControlRecord.Command(ControlCommands.Noclip));
        rig.Tick(ControlRecord.Buttons(ControlButtons.None));
        Assert.Equal(CharacterPhysicsType.Noclip, CharacterStep.PhysicsTypeOf(rig.Character.Core));
        Assert.Equal(PrimitiveType.None, rig.Character.Core.Primitive);

        // Flying up through the ceiling of a noclip.
        for (var tick = 0; tick < 20; tick++)
        {
            rig.Tick(ControlRecord.Move(Vector3.UnitZ));
        }

        Assert.True(rig.Position.Z > 200, $"{rig.Position}");
    }

    [Fact]
    public void AWaitingNpcAppearsOnItsSpawnMessage()
    {
        var world = PhysicsTests.Level([]);
        var npc = Rig.Npc(world, "0,0,1", ("FLAGS", "WaitSpawn"));
        Assert.True(npc.IsWaitingToSpawn);
        Assert.Equal(PrimitiveType.None, npc.Core.Primitive);
        Assert.Equal(CharacterFlags.WaitSpawn | CharacterFlags.Dead | CharacterFlags.Noclip, npc.Core.Flags & (CharacterFlags.WaitSpawn | CharacterFlags.Dead | CharacterFlags.Noclip));
        world.Simulate();
        world.Send(npc.Index, new ObjectMessage(GameMessages.WaitSpawn));
        Assert.False(npc.IsWaitingToSpawn);
        Assert.False(npc.IsDead);
        Assert.Equal(CharacterPhysicsType.Standing, CharacterStep.PhysicsTypeOf(npc.Core));
        Assert.Equal(ObjectFlags.SendVelocity, npc.Core.Flags & ObjectFlags.SendVelocity);

        // Its own place is never tried: the first try is two up.
        Assert.Equal(new Vector3(0, 0, 3), world.WorldMatrix(npc.Index).Translation);
    }

    [Fact]
    public void AnNpcWithNoPlaceIsReplacedByAModel()
    {
        // Inside a solid block every place of the 78 is taken. (A place outside the world model's
        // box is free: the check asks the hash, as the engine's does.)
        var world = PhysicsTests.RoomOf(TestBsp.Level(200, 400, [TestBrush.Box(new Vector3(-200, -200, 0), new Vector3(200, 200, 300))]), "GameCampaign");
        var index = world.Create(Rig.CharacterKeys("0,0,150", ("MODEL", @"characters\knight")));
        Assert.Equal(-1, index);
        Assert.Contains(world.Objects, obj => obj.ClassName == "Model" && obj.Core.Model0 != 0);
    }

    [Theory]
    [InlineData(108)]
    [InlineData(162)]
    [InlineData(-144)]
    public void AnNpcLooksAndStandsTheWayItWasPlaced(float angle)
    {
        // 101462A0 turns the look and the body to the placement (cd+488, cd+1600): the first tick finds
        // nothing to turn. With the look still at 0 the NPC turned on the spot and kept its body off.
        var world = PhysicsTests.Level([]);
        var npc = Rig.Npc(world, "0,0,1", ("ANGLE", angle.ToString(CultureInfo.InvariantCulture)));
        var placed = npc.Core.Anim1;
        Assert.Equal(CharacterAnimator.WrapHalf(-angle / 360), CharacterAnimator.HeadingOf(placed), 3);
        for (var tick = 0; tick < 3; tick++)
        {
            world.Simulate();
            Assert.Equal(0, npc.State.ReplacementAnimation);
            Assert.Equal(placed, npc.Core.Anim1);
        }
    }

    [Fact]
    public void ABodyFromTheStartLiesInItsForcedAnimationAtOnce()
    {
        // 101462A0: spawndead starts FORCEANIM before any tick (10139C00) — a dead NPC's refresh never
        // animates, so without it the body stood in its rest pose. The start is its own tick less
        // FORCEANIMSTARTTIME.
        var world = AnimatedLevel();
        var body = Rig.Npc(world, "0,0,1", ("ANIMLIST", "Anim_Test"), ("FLAGS", "SpawnDead"), ("FORCEANIM", "animlist:3"), ("FORCEANIMSTARTTIME", "0.1"));
        Assert.True(body.IsDead);
        Assert.Equal(3, body.Core.Anim2);
        Assert.Equal(6, CharacterStep.AnimationStateOf(body.Core));
        Assert.Equal(world.Tick - 2, body.Core.AnimationTick);
        world.Simulate();
        world.Simulate();
        Assert.Equal(3, body.Core.Anim2);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(0)]
    public void AScriptsReplacingAnimationLeavesABodysForcedAnimation(int next)
    {
        // Ark_Moor_D: все четыре орка зовутся DoorBackholder, три из них — трупы со spawndead и
        // FORCEANIM. Сценарий шлёт на это имя импульс 5 (замещающая анимация), затем 5 или 0. Сброс
        // останавливает анимацию в её канале (GC:1009F0E0/1009F170): 10137BE0 обнуляет только
        // замещающую, Anim2 трупа остаётся. Без этого тело вставало в позу покоя.
        var world = AnimatedLevel();
        var body = Rig.Npc(world, "0,0,1", ("ANIMLIST", "Anim_Test"), ("FLAGS", "SpawnDead+KeepBody"), ("FORCEANIM", "animlist:3"));
        world.Send(body.Index, new ObjectMessage(GameMessages.AiImpulse, 5, Data: "animlist:4"));
        Assert.Equal(4, body.State.ReplacementAnimation);
        world.Simulate();
        world.Send(body.Index, new ObjectMessage(GameMessages.AiImpulse, next, Data: next == 5 ? "0" : null));
        world.Simulate();
        world.Simulate();
        Assert.True(body.IsDead);
        Assert.Equal(3, body.Core.Anim2);
        Assert.Equal(0, body.State.ReplacementAnimation);
    }

    [Fact]
    public void AScriptsFullBodyAnimationStopsInItsOwnChannel()
    {
        // Импульс 6 — полнотелая (1009F0E0, флаг +8 = 1): сброс 1009F170 зовёт 10137B70 с 0 — Anim2
        // обнуляется, замещающая не трогается.
        var world = AnimatedLevel();
        var npc = Rig.Npc(world, "0,0,1", ("ANIMLIST", "Anim_Test"));
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 6, Data: "animlist:4"));
        Assert.Equal(4, npc.Core.Anim2);
        CharacterStep.Replace(npc.State.Clock, ref npc.State, 5);
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 0));
        Assert.Equal(0, npc.Core.Anim2);
        Assert.Equal(npc.State.Clock, npc.Core.AnimationTick);
        Assert.Equal(5, npc.State.ReplacementAnimation);
    }

    [Fact]
    public void CharactersWalkEachInAPhaseOfItsOwn()
    {
        // 10147440: cd+2600 = rand(), from the world's generator here — walks and steps are not in step.
        var world = PhysicsTests.Level([]);
        var phases = Enumerable.Range(0, 4).Select(i => Rig.Npc(world, $"{(i * 40) - 60},0,1").State.WalkPhase).ToList();
        Assert.True(phases.Distinct().Count() > 1, string.Join(", ", phases));
    }

    [Fact]
    public void TheOwnerAloneGetsTheInput()
    {
        var rig = Rig.ForPlayer([]);
        rig.Tick(ControlRecord.Buttons(ControlButtons.Jump | ControlButtons.Crouch));
        rig.Tick(ControlRecord.Buttons(ControlButtons.Jump | ControlButtons.Crouch));
        var owner = rig.Character.StateFor(ObjectFlags.HighPrecision | ObjectFlags.SendVelocity);
        var other = rig.Character.StateFor(ObjectFlags.None);
        Assert.Equal(ControlButtons.Jump | ControlButtons.Crouch, owner.Buttons);
        Assert.Equal(ControlButtons.None, other.Buttons);
        Assert.Equal(owner.PlayerNumber, other.PlayerNumber);
        Assert.Equal(owner.Width, other.Width);
    }

    // The level of PhysicsTests with the animation list Anim_Test: every cell the one sequence of Test.
    private static ServerWorld AnimatedLevel()
    {
        var files = TestWorld.Files();
        files.AddWorld("Physics.xw", TestBsp.Level(100, 200, []));
        using (var file = DataFile.Read(new MemoryStream(AnimationBuilder.Set(AnimationBuilder.Sequence(0, 0, 0, [new TestKey(0.2f, [Quaternion.Identity], [Vector3.Zero])])))))
        {
            files.AddAnimationSet("Test", AnimationSet.Read(file));
        }

        var list = new RegistryNode("ANIMLIST", "");
        for (var cell = 0; cell < 30; cell++)
        {
            list.Add(new RegistryNode($"Cell{cell}", "Test:0"));
        }

        files.AddAnimationList("Anim_Test", AnimationList.Merge("Anim_Test", ["Anim_Test"], [list]));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        return world;
    }

    private sealed class Rig(ServerWorld world, Player player, int index)
    {
        public ServerWorld World { get; } = world;

        public Player Player { get; } = player;

        public int Index { get; } = index;

        public CharacterObject Character => (CharacterObject)World[Index]!;

        public Vector3 Position => World.WorldMatrix(Index).Translation;

        /// <summary>A player's character in a level of the brushes, one unit above the floor by default.</summary>
        public static Rig ForPlayer(TestBrush[] brushes, string origin = "0,0,1", params (string Key, string Value)[] keys) =>
            ForPlayer(PhysicsTests.Level(brushes), origin, keys);

        /// <summary>
        /// A player's character in the world. Its queue starts with a record of 1 ms, so each frame
        /// takes the record of the tick before: what a <see cref="Tick"/> sends acts in the next one.
        /// </summary>
        public static Rig ForPlayer(ServerWorld world, string origin = "0,0,1", params (string Key, string Value)[] keys)
        {
            var player = world.AddPlayer(0);
            var index = world.Create(CharacterKeys(origin, keys), parameters: [player.Slot]);
            world.SetPlayerObject(player.Slot, index);
            var first = ControlRecord.Buttons(ControlButtons.None);
            first.Time = 1;
            player.Receive(first);
            return new Rig(world, player, index);
        }

        /// <summary>An NPC of the character template's sizes, awake from the start (AI_ACTIVATED).</summary>
        public static CharacterObject Npc(ServerWorld world, string origin, params (string Key, string Value)[] keys) =>
            (CharacterObject)world[world.Create(CharacterKeys(origin, [("AI_ACTIVATED", "1"), .. keys]))]!;

        public static RegistryNode CharacterKeys(string origin, params (string Key, string Value)[] keys) =>
            TestWorld.Node("character", [("CLASSNAME", "Character"), ("ORIGIN", origin), ("PHYS_WIDTH", "13"), .. keys]);

        /// <summary>A tick with the records as the client sends them: the first 50 ms after the last, the rest with it.</summary>
        public void Tick(params ControlRecord[] records)
        {
            for (var i = 0; i < records.Length; i++)
            {
                var record = records[i];
                record.Time = (byte)(i == 0 ? ControlQueue.FrameMs : 0);
                Player.Receive(record);
            }

            World.Simulate();
        }
    }
}
