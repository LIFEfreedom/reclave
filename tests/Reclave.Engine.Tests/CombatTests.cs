using System.Buffers.Binary;
using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Animations;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Models;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Tests;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class CombatTests
{
    [Theory]
    [InlineData(false, 0, false)] [InlineData(false, 10, true)]
    [InlineData(true, 0, false)] [InlineData(true, 10, true)]
    public void AiAttackingUsesEquippedItemAndWaitBeforeContactWindow(bool unarmed, int wait, bool expected)
    {
        var rig = MeleeWorld(window: false, unarmed: unarmed);
        Assert.NotNull(rig.Attacker.Rpg.Inventories[0].Equipped);
        // The pair must be hostile for the fact to apply at all - the #177 team
        // gate otherwise answers false before the item/wait/window inputs.
        rig.World.Send(rig.Attacker.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        rig.Attacker.Rpg.Attribute("wait").Current = wait;
        Assert.True(rig.Victim.Brain.Knowledge.Detected(rig.Attacker));
        Assert.True(rig.Victim.Brain.Knowledge.Los(rig.Attacker));
        Assert.Equal(expected, rig.Victim.Brain.Knowledge.Attacking(rig.Attacker));
        Assert.Equal(expected, rig.Victim.Brain.Knowledge.Entry(rig.Attacker).Has(AiFact.Hostile));
    }

    [Fact]
    public void AiAttackingRequiresAnEquippedItemEvenWhileWaiting()
    {
        var rig = MeleeWorld(window: false, unarmed: false);
        var equipped = Assert.IsAssignableFrom<RpgItem>(rig.Attacker.Rpg.Inventories[0].Equipped);
        Assert.True(rig.Attacker.Rpg.RemoveItem(equipped));
        Assert.Null(rig.Attacker.Rpg.Inventories[0].Equipped);
        rig.Attacker.Rpg.Attribute("wait").Current = 10;
        Assert.True(rig.Victim.Brain.Knowledge.Detected(rig.Attacker));
        Assert.False(rig.Victim.Brain.Knowledge.Attacking(rig.Attacker));
        Assert.False(rig.Victim.Brain.Knowledge.Entry(rig.Attacker).Has(AiFact.Hostile));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    [InlineData(1, 7)]
    [InlineData(10, 1)]
    public void MeleeUsesMovementAttackAndOnlyHitsInsideTheAnimationWindow(int openType, int openParameter)
    {
        var closed = MeleeWorld(window: false, unarmed: false);
        PressAttack(closed.World, closed.Player);
        ContinueControls(closed.World, closed.Player);
        ContinueControls(closed.World, closed.Player);
        Assert.Equal(100, closed.Victim.State.Health);

        var open = MeleeWorld(window: true, unarmed: false, openType: openType, openParameter: openParameter);
        var trace = CollisionInfo.Create() with { TraceMode = 2 };
        var origin = open.World.WorldMatrix(open.Attacker.Index).Translation;
        Assert.True(open.World.Physics.IntersectLine(origin + new Vector3(20, 0, 28), origin + new Vector3(44, 0, 28),
            CollisionFlags.Projectile, CollisionFlags.Character, MediumFlags.Solid | MediumFlags.PhysSolid,
            open.Attacker.Index, true, ref trace), $"manual trace miss, victim={open.World.WorldMatrix(open.Victim.Index).Translation}");
        Assert.Equal(open.Victim.Index, trace.Object);
        open.Attacker.Core.Flags |= CharacterFlags.Crouching;
        var melee = Assert.IsType<RpgMelee>(open.Attacker.Rpg.Inventories[0].Equipped);
        Assert.Equal("swing", melee.SoundSwing);
        var swing = open.World.SoundNumber(melee.SoundSwing);
        PressAttack(open.World, open.Player);
        Assert.Equal(6, (ushort)open.Attacker.Core.Anim2 & 0xFF);
        for (var i = 0; i < 5 && open.World.Sounds.All(sound => sound.Sound != swing); i++)
        {
            ContinueControls(open.World, open.Player);
        }

        Assert.Contains(open.World.Sounds, sound => sound.Sound == swing);
        Assert.True(open.Victim.State.Health < 100,
            $"health={open.Victim.State.Health}, anim={(ushort)open.Attacker.Core.Anim2}, wait={open.Attacker.Rpg.Attribute("wait").Current}, attacker={open.World.WorldMatrix(open.Attacker.Index).Translation}, victim={open.World.WorldMatrix(open.Victim.Index).Translation}");
        Assert.Equal(90, open.Victim.State.Health);
        Assert.Contains(open.World.Sounds, sound => sound.Sound == open.World.SoundNumber("hit_character"));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 7)]
    [InlineData(10, 0)]
    public void MeleeWindowClosesBeforeTheNextTick(int closeType, int closeParameter)
    {
        var rig = MeleeWorld(window: true, unarmed: false, closeType: closeType,
            closeParameter: closeParameter, lastDuration: 1);
        var at = rig.World.WorldMatrix(rig.Victim.Index).Translation;
        rig.World.Physics.PlaceAt(rig.Victim.Index, at + new Vector3(40, 0, 0));
        PressAttack(rig.World, rig.Player);
        for (var tick = 0; tick < 10; tick++) ContinueControls(rig.World, rig.Player);
        Assert.Equal(100, rig.Victim.State.Health);

        rig.World.Physics.PlaceAt(rig.Victim.Index, at);
        for (var tick = 0; tick < 3; tick++) ContinueControls(rig.World, rig.Player);
        Assert.Equal(100, rig.Victim.State.Health);
    }

    [Fact]
    public void MeleeSweepsBeforeClosingAWindowInTheSameTick()
    {
        var rig = MeleeWorld(window: true, unarmed: false, openDuration: 0.01f, lastDuration: 1);
        PressAttack(rig.World, rig.Player);
        ContinueControls(rig.World, rig.Player);
        Assert.Equal(90, rig.Victim.State.Health);
    }

    // The fixture's blade runs along y=0 and the victim's body spans y in [-5, 5] around its
    // centre: at a 9-unit offset the thin lines pass 4 units beside the body (a graze through
    // a robe's edge), at 16 they pass 11 units beside it (a clean miss).
    [Theory]
    [InlineData(9, 90)]
    [InlineData(16, 100)]
    public void MeleeBladeCatchesAnEdgeGrazeWithinItsRadius(float offsetY, int health)
    {
        var rig = MeleeWorld(window: true, unarmed: false);
        var at = rig.World.WorldMatrix(rig.Victim.Index).Translation;
        rig.World.Physics.PlaceAt(rig.Victim.Index, at + new Vector3(0, offsetY, 0));
        PressAttack(rig.World, rig.Player);
        for (var i = 0; i < 5; i++) { ContinueControls(rig.World, rig.Player); }
        Assert.Equal(health, rig.Victim.State.Health);
    }

    [Fact]
    public void MeleeTypeTenZeroOpensAClosedWindowWithoutSwingSound()
    {
        var rig = MeleeWorld(window: true, unarmed: false, openType: 10, openParameter: 0);
        PressAttack(rig.World, rig.Player);
        ContinueControls(rig.World, rig.Player);
        Assert.Equal(90, rig.Victim.State.Health);
        Assert.DoesNotContain(rig.World.Sounds, sound => sound.Sound == rig.World.SoundNumber("swing"));
    }

    [Fact]
    public void UnarmedContactWaitsTenTicksBeforeDamagingAgain()
    {
        var rig = MeleeWorld(window: false, unarmed: true, openDuration: 2);
        PressAttack(rig.World, rig.Player);
        for (var tick = 0; tick < 5 && rig.Victim.State.Health == 100; tick++) { ContinueControls(rig.World, rig.Player); }
        Assert.Equal(90, rig.Victim.State.Health);
        for (var tick = 0; tick < 9; tick++)
        {
            ContinueControls(rig.World, rig.Player); Assert.Equal(90, rig.Victim.State.Health);
        }
        ContinueControls(rig.World, rig.Player); Assert.Equal(80, rig.Victim.State.Health);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void UnarmedSweepsBetweenEndpointsAndStopsAtAnObstacle(bool blocked)
    {
        var rig = MeleeWorld(window: false, unarmed: true);
        rig.World.Physics.PlaceAt(rig.Attacker.Index, new Vector3(-80, 0, 1));
        if (blocked)
        {
            rig.World.Create(TestWorld.Node("wall", ("CLASSNAME", "Static"), ("ORIGIN", "0,0,30"),
                ("PHYSPRIM0", "BOX,1,30,30,0,0,0,,PHYSOBJECT,PROJECTILE")));
        }
        PressAttack(rig.World, rig.Player);
        for (var tick = 0; tick < 5; tick++) { ContinueControls(rig.World, rig.Player); }
        Assert.Equal(100, rig.Victim.State.Health);
        rig.World.Physics.PlaceAt(rig.Attacker.Index, new Vector3(80, 0, 1));
        ContinueControls(rig.World, rig.Player);
        Assert.Equal(blocked ? 100 : 90, rig.Victim.State.Health);
    }

    [Fact]
    public void UnarmedHitsWithoutAnAnimationWindowAndReadsHitRadius()
    {
        var rig = MeleeWorld(window: false, unarmed: true);
        var weapon = Assert.IsType<RpgUnarmed>(rig.Attacker.Rpg.Inventories[0].Equipped);
        Assert.Equal(25, weapon.HitRadius);

        PressAttack(rig.World, rig.Player);
        for (var i = 0; i < 5 && rig.Victim.State.Health == 100; i++)
        {
            ContinueControls(rig.World, rig.Player);
        }

        Assert.True(rig.Victim.State.Health < 100,
            $"health={rig.Victim.State.Health}, anim={(ushort)rig.Attacker.Core.Anim2}, wait={rig.Attacker.Rpg.Attribute("wait").Current}, attacker={rig.World.WorldMatrix(rig.Attacker.Index).Translation}, victim={rig.World.WorldMatrix(rig.Victim.Index).Translation}");
        Assert.Equal(90, rig.Victim.State.Health);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(2)]
    [InlineData(0)]
    public void MeleeComboFollowsTheAnimationEventAndUsesItsFractionalMultiplier(int comboEvent)
    {
        var rig = MeleeWorld(window: true, unarmed: false, combo: true, comboEvent: comboEvent);
        var weapon = Assert.IsType<RpgMelee>(rig.Attacker.Rpg.Inventories[0].Equipped);
        Assert.Equal(1.5f, weapon.Multiplier(1));

        PressAttack(rig.World, rig.Player);
        ContinueControls(rig.World, rig.Player);
        Assert.Equal(90, rig.Victim.State.Health);
        ContinueControls(rig.World, rig.Player, ControlButtons.Attack);
        ContinueControls(rig.World, rig.Player);
        for (var i = 0; i < 10 && ((ushort)rig.Attacker.Core.Anim2 & 0xFF) != 1; i++)
        {
            ContinueControls(rig.World, rig.Player);
        }

        Assert.Equal(1, (ushort)rig.Attacker.Core.Anim2 & 0xFF);
        for (var i = 0; i < 5 && rig.Victim.State.Health == 90; i++)
        {
            ContinueControls(rig.World, rig.Player);
        }

        Assert.Equal(75, rig.Victim.State.Health);
    }

    [Theory]
    [InlineData(6, false)] [InlineData(21, false)]
    [InlineData(6, true)] [InlineData(21, true)]
    public void MeleeFinisherCreatesItsTimedSpecialWithoutRequiringAHitAndDoesNotRepeatACharacterHit(int specialEvent, bool hit)
    {
        var rig = MeleeWorld(window: hit, unarmed: false, combo: true, specialEvent: specialEvent);
        PressAttack(rig.World, rig.Player);
        for (var tick = 0; tick < 45 && !rig.World.Objects.Any(o => o.ClassName == "Model"); tick++)
        { ContinueControls(rig.World, rig.Player, tick % 4 == 0 ? ControlButtons.Attack : ControlButtons.None); }
        var effect = Assert.Single(rig.World.Objects, o => o.ClassName == "Model");
        Assert.Equal(rig.Attacker.Index, effect.Owner);
        if (!hit) Assert.Equal(rig.Attacker.Core.Position + new Vector3(44, 0, 28), effect.Core.Position);
        for (var tick = 0; tick < 12; tick++) ContinueControls(rig.World, rig.Player);
        Assert.Single(rig.World.Objects, o => o.ClassName == "Model");
    }

    [Fact]
    public void MeleeKeepsQueuedComboUntilALateAnimationEvent()
    {
        var rig = MeleeWorld(window: true, unarmed: false, combo: true, openDuration: 1.6f);
        PressAttack(rig.World, rig.Player);
        ContinueControls(rig.World, rig.Player, ControlButtons.Attack);
        for (var i = 0; i < 40 && ((ushort)rig.Attacker.Core.Anim2 & 0xFF) != 1; i++)
        { ContinueControls(rig.World, rig.Player); }
        Assert.Equal(1, (ushort)rig.Attacker.Core.Anim2 & 0xFF);
    }

    [Fact]
    public void GroundCoinsAndPotionsAutoActivate()
    {
        var coin = TestWorld.Node("item_coin_test", ("RPGCLASS", "coin"), ("ITEMTYPE", "0x301"),
            ("FLAGS", "autoactivate"), ("NUMCOIN", "7"));
        var potion = TestWorld.Node("item_potion_test", ("RPGCLASS", "potion"), ("ITEMTYPE", "0x106"),
            ("FLAGS", "autoactivate"), ("POTION_HEALTH", "30"));
        var world = CharacterWorld(coin, potion);
        var character = Character(world, "0,0,1", [], [("ATTRIB_HEALTH", "100"), ("ATTRIB_MAXHEALTH", "100")]);
        var factory = new RpgFactory(world.Files.RpgTemplates);

        var coinIndex = Ground(world, (RpgItem)factory.Create("item_coin_test")!, character.Index);
        Assert.Equal(1, world.Send(character.Index, new ObjectMessage(GameMessages.GroundPickup,
            Sender: coinIndex, Data: ((ItemObject)world[coinIndex]!).Item)));
        Assert.Equal(7, character.Coins);
        Assert.Null(world[coinIndex]);

        var potionIndex = Ground(world, (RpgItem)factory.Create("item_potion_test")!, character.Index);
        Assert.Equal(0, world.Send(character.Index, new ObjectMessage(GameMessages.GroundPickup,
            Sender: potionIndex, Data: ((ItemObject)world[potionIndex]!).Item)));
        Assert.NotNull(world[potionIndex]);
        world.Send(character.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(40, DamageType.None)));
        Assert.Equal(1, world.Send(character.Index, new ObjectMessage(GameMessages.GroundPickup,
            Sender: potionIndex, Data: ((ItemObject)world[potionIndex]!).Item)));
        Assert.Equal(90, character.State.Health);
        Assert.Null(world[potionIndex]);
    }

    // ReviewV12 H12-2: the body took the coins, and the potion brought its health back from 0.
    [Fact]
    public void ADeadBodyTakesNothingFromTheGround()
    {
        var coin = TestWorld.Node("item_coin_test", ("RPGCLASS", "coin"), ("ITEMTYPE", "0x301"),
            ("FLAGS", "autoactivate"), ("NUMCOIN", "7"));
        var potion = TestWorld.Node("item_potion_test", ("RPGCLASS", "potion"), ("ITEMTYPE", "0x106"),
            ("FLAGS", "autoactivate"), ("POTION_HEALTH", "30"));
        var world = CharacterWorld(coin, potion);
        var character = Character(world, "0,0,1", [], [("ATTRIB_HEALTH", "100"), ("ATTRIB_MAXHEALTH", "100")]);
        var factory = new RpgFactory(world.Files.RpgTemplates);
        character.Die(-1, DamageType.None);
        Assert.True(character.IsDead);
        var health = character.State.Health;
        foreach (var name in new[] { "item_coin_test", "item_potion_test" })
        {
            var ground = Ground(world, (RpgItem)factory.Create(name)!, character.Index);
            Assert.Equal(0, world.Send(character.Index, new ObjectMessage(GameMessages.GroundPickup,
                Sender: ground, Data: ((ItemObject)world[ground]!).Item)));
            Assert.NotNull(world[ground]);
        }

        Assert.Equal(0, character.Coins);
        Assert.Equal(health, character.State.Health);
    }

    [Fact]
    public void GroundWeaponExchangeReturnsTheOldWeaponWithDelay()
    {
        var oldTemplate = TestWorld.Node("weapon_old", ("RPGCLASS", "melee"), ("ITEMTYPE", "0"));
        var newTemplate = TestWorld.Node("weapon_new", ("RPGCLASS", "melee"), ("ITEMTYPE", "0"));
        var world = CharacterWorld(oldTemplate, newTemplate);
        var character = Character(world, "0,0,1", [], [("WEAPON_OLD", "")]);
        var ground = Ground(world, (RpgItem)new RpgFactory(world.Files.RpgTemplates).Create("weapon_new")!, character.Index);

        Assert.Equal(1, world.Send(character.Index, new ObjectMessage(GameMessages.GroundPickup,
            Sender: ground, Data: ((ItemObject)world[ground]!).Item)));

        Assert.Equal("weapon_new", character.Rpg.Inventories[0].Equipped!.Name, ignoreCase: true);
        Assert.Equal("weapon_old", ((ItemObject)world[ground]!).Item!.Name, ignoreCase: true);
        for (var tick = 0; tick < 40; tick++)
        {
            world.Simulate();
        }

        Assert.Equal("weapon_new", character.Rpg.Inventories[0].Equipped!.Name, ignoreCase: true);
    }

    [Fact]
    public void PickupMessageFiresAndThreePartsBuildAnItem()
    {
        var part1 = Part("part_one", 0x101);
        var part2 = Part("part_two", 0x102);
        var part3 = Part("part_three", 0x103);
        var bomb = Combined();
        var world = CharacterWorld(part1, part2, part3, bomb);
        var character = Character(world, "0,0,1", [], []);
        var target = Assert.IsType<ProbeObject>(world[world.Create(TestWorld.Node("target", ("CLASSNAME", "Probe"), ("TARGETNAME", "door")))]);
        var factory = new RpgFactory(world.Files.RpgTemplates);
        var first = Ground(world, (RpgItem)factory.Create("part_one")!, character.Index, "0x110;door;9");

        world.Send(character.Index, new ObjectMessage(GameMessages.GroundPickup,
            Sender: first, Data: ((ItemObject)world[first]!).Item));
        Assert.Contains(new ObjectMessage(ObjectMessages.Impulse, 9, first, character.Index), target.Messages);

        foreach (var name in new[] { "part_two", "part_three" })
        {
            var ground = Ground(world, (RpgItem)factory.Create(name)!, character.Index);
            world.Send(character.Index, new ObjectMessage(GameMessages.GroundPickup,
                Sender: ground, Data: ((ItemObject)world[ground]!).Item));
        }

        Assert.NotNull(character.Rpg.FindItem(3));
        Assert.Null(character.Rpg.FindItem(0x101));
        Assert.Null(character.Rpg.FindItem(0x102));
        Assert.Null(character.Rpg.FindItem(0x103));
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("1", false)]
    public void CoopPartsSpreadOverAlliedPlayersBuildTheItemForTheLastPicker(string partnerTeam, bool combines)
    {
        var bomb = Combined();
        var world = CharacterWorld(Part("part_one", 0x101), Part("part_two", 0x102), Part("part_three", 0x103), bomb);
        var picker = Character(world, "0,0,1", [("TEAM", "0"), ("PLAYERNR", "0")], []);
        var partner = Character(world, "40,0,1", [("TEAM", partnerTeam), ("PLAYERNR", "1")], []);
        world.SetPlayerObject(0, picker.Index);
        world.SetPlayerObject(1, partner.Index);
        var factory = new RpgFactory(world.Files.RpgTemplates);
        foreach (var (who, name) in new[] { (partner, "part_one"), (partner, "part_two"), (picker, "part_three") })
        {
            var ground = Ground(world, (RpgItem)factory.Create(name)!, who.Index);
            world.Send(who.Index, new ObjectMessage(GameMessages.GroundPickup,
                Sender: ground, Data: ((ItemObject)world[ground]!).Item));
        }

        Assert.Equal(combines, picker.Rpg.FindItem(3) is not null);
        Assert.Null(partner.Rpg.FindItem(3));
        Assert.Equal(!combines, partner.Rpg.FindItem(0x101) is not null);
        Assert.Equal(!combines, partner.Rpg.FindItem(0x102) is not null);
        Assert.Equal(!combines, picker.Rpg.FindItem(0x103) is not null);
    }

    [Fact]
    public void DroppedDeathItemStaysAtTheDeathPosition()
    {
        var drop = TestWorld.Node("item_drop", ("RPGCLASS", "item"), ("ITEMTYPE", "0x180"));
        var world = CharacterWorld(drop);
        var character = Character(world, "0,0,1", [("DROPITEM", "item_drop")], [("ATTRIB_HEALTH", "10")]);

        world.Send(character.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(20, DamageType.None)));
        var item = Assert.Single(world.Objects.OfType<ItemObject>());
        var start = world.WorldMatrix(item.Index).Translation;
        for (var tick = 0; tick < 8; tick++)
        {
            world.Simulate();
        }

        Assert.Equal(start, world.WorldMatrix(item.Index).Translation);
    }

    [Fact]
    public void DamageCombinesBodyTypeAndArmourTables()
    {
        var world = CharacterWorld();
        var victim = Character(world, "0,0,1",
            [("DAMAGE_FACTOR_HEAD", "2, Slash=3, Crush=4"), ("PROTECTION_FACTOR_CHAIN", "0, Slash=0.25, Crush=0,5")],
            [("ATTRIB_HEALTH", "1000"), ("ATTRIB_MAXHEALTH", "1000")]);

        world.Send(victim.Index, new ObjectMessage(GameMessages.Damage, Sender: -1,
            Data: new DamageInfo(10, DamageType.Slash | DamageType.Crush, 33)));

        Assert.Equal(820, victim.State.Health);
    }

    [Fact]
    public void DamageAllAndSkinAliasApplyToTheirRows()
    {
        var world = CharacterWorld();
        var victim = Character(world, "0,0,1",
            [("DAMAGE_FACTOR_SKIN", "2"), ("DAMAGE_FACTOR_ARMS", "1, All=2"), ("PROTECTION_FACTOR_SKIN", "0, All=0")],
            [("ATTRIB_HEALTH", "100"), ("ATTRIB_MAXHEALTH", "100")]);

        world.Send(victim.Index, new ObjectMessage(GameMessages.Damage,
            Data: new DamageInfo(10, DamageType.None, 0)));
        world.Send(victim.Index, new ObjectMessage(GameMessages.Damage,
            Data: new DamageInfo(10, DamageType.Fire | DamageType.Cold, 1)));

        Assert.Equal(40, victim.State.Health);
    }

    [Theory]
    [InlineData("OTHER", "0.5", 50, 950)]
    [InlineData("OTHER", "0.85", 50, 986)]
    [InlineData("CHAIN", "0,5", 30, 950)]
    [InlineData("CHAIN", "0,8", 30, 981)]
    [InlineData("CHAIN", "0.5", 70, 950)]
    [InlineData("CHAIN", "0.5", 79, 950)]
    public void ProtectionUsesOtherDecimalCommaAndTheWholeWeaponLocationRange(string armour, string factor, byte location, int health)
    {
        var world = CharacterWorld();
        var victim = Character(world, "0,0,1", [("PROTECTION_FACTOR_" + armour, "0, Crush=" + factor)],
            [("ATTRIB_HEALTH", "1000"), ("ATTRIB_MAXHEALTH", "1000")]);
        world.Send(victim.Index, new ObjectMessage(GameMessages.Damage,
            Data: new DamageInfo(100, DamageType.Crush, location)));
        Assert.Equal(health, victim.State.Health);
    }

    [Fact]
    public void AlliesAndSelfDoNotDamageButSelfForceStillPushes()
    {
        var world = CharacterWorld();
        var victim = Character(world, "0,0,1", [("TEAM", "1")], [("ATTRIB_HEALTH", "100")]);
        var ally = Character(world, "40,0,1", [("TEAM", "1")], []);

        world.Send(victim.Index, new ObjectMessage(GameMessages.Damage, Sender: ally.Index,
            Data: new DamageInfo(20, DamageType.None)));
        world.Send(victim.Index, new ObjectMessage(GameMessages.Damage, Sender: victim.Index,
            Data: new DamageInfo(20, DamageType.None) { Force = new Vector3(3, 0, 0) }));

        Assert.Equal(100, victim.State.Health);
        Assert.True(victim.Core.Velocity.X > 0);
    }

    [Fact]
    public void ShieldBlocksOnlyFromTheFrontWhileReady()
    {
        var world = CharacterWorld(Shield());
        var attacker = Character(world, "40,0,1", [], []);
        var front = Character(world, "0,0,1", [], [("ATTRIB_HEALTH", "100"), ("ITEM_SHIELD_TEST", "")]);
        front.Core.Flags |= CharacterFlags.Blocking;

        var hit = new DamageInfo(20, DamageType.Blockable, 0)
            { Point = Vector3.Zero, Direction = Vector3.UnitX };
        world.Send(front.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: hit));

        Assert.Equal(100, front.State.Health);
        Assert.Equal(4, front.Rpg.Attribute("wait").Current);
        Assert.Equal(6, attacker.Rpg.Attribute("wait").Current);

        var back = Character(world, "-40,0,1", [], [("ATTRIB_HEALTH", "100"), ("ITEM_SHIELD_TEST", "")]);
        back.Core.Flags |= CharacterFlags.Blocking;
        world.Send(back.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index,
            Data: hit with { Direction = -Vector3.UnitX }));
        Assert.Equal(80, back.State.Health);

        var waiting = Character(world, "0,40,1", [], [("ATTRIB_HEALTH", "100"), ("ATTRIB_WAIT", "2"), ("ITEM_SHIELD_TEST", "")]);
        waiting.Core.Flags |= CharacterFlags.Blocking;
        world.Send(waiting.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: hit));
        Assert.Equal(80, waiting.State.Health);
    }

    [Fact]
    public void ShieldBodyCodeNeverDamagesAndNpcStunIsApplied()
    {
        var world = CharacterWorld(Shield());
        var victim = Character(world, "0,0,1", [], [("ATTRIB_HEALTH", "100"), ("ITEM_SHIELD_TEST", "")]);

        world.Send(victim.Index, new ObjectMessage(GameMessages.Damage,
            Data: new DamageInfo(20, DamageType.None, 80)));
        Assert.Equal(100, victim.State.Health);

        world.Send(victim.Index, new ObjectMessage(GameMessages.Damage,
            Data: new DamageInfo(10, DamageType.None, Stun: 5)));
        Assert.Equal(90, victim.State.Health);
        Assert.Equal(5, victim.Rpg.Attribute("wait").Current);
        Assert.True(victim.State.Options.HasFlag(CharacterOptions.Pain));
    }

    [Fact]
    public void MassiveDamageKillsAnOtherwiseImmortalCharacter()
    {
        var world = CharacterWorld(Shield());
        var victim = Character(world, "0,0,1", [], [("ATTRIB_HEALTH", "100"), ("ITEM_SHIELD_TEST", "")]);
        victim.State.Options |= CharacterOptions.GiveAll;
        Assert.True(victim.Rpg.ActivateEquipped(1));
        victim.Core.Flags |= CharacterFlags.Blocking;

        world.Send(victim.Index, new ObjectMessage(GameMessages.Damage,
            Data: new DamageInfo(3000, DamageType.None)));

        Assert.True(victim.IsDead);
        Assert.False(victim.Rpg.Inventories[1].Equipped!.Flags.HasFlag(RpgItemFlags.Activated));
        Assert.False(victim.Core.Flags.HasFlag(CharacterFlags.Blocking));
    }

    [Theory]
    [InlineData(0, 0, 50, 3)]
    [InlineData(0, -8, 30, 71)]
    [InlineData(0, 8, 30, 80)]
    public void CharacterTraceReturnsBodyAndItemHitCodes(float x, float y, float z, int code)
    {
        var (world, character) = HitWorld();
        var at = world.WorldMatrix(character.Index).Translation;
        var info = CollisionInfo.Create() with { TraceMode = 1 };

        Assert.True(world.Physics.IntersectLine(at + new Vector3(-20 + x, y, z), at + new Vector3(20 + x, y, z),
            CollisionFlags.None, CollisionFlags.Character, MediumFlags.Solid, -1, true, ref info));
        Assert.Equal(code, info.HitCode);
        Assert.Equal(0, info.Node);
    }

    [Fact]
    public void CharacterTraceMissesBetweenBodiesInsideThePrimitive()
    {
        var (world, character) = HitWorld();
        var at = world.WorldMatrix(character.Index).Translation;
        var info = CollisionInfo.Create() with { TraceMode = 1 };

        Assert.False(world.Physics.IntersectLine(at + new Vector3(-20, 4, 15), at + new Vector3(20, 4, 15),
            CollisionFlags.None, CollisionFlags.Character, MediumFlags.Solid, -1, true, ref info));
        Assert.False(info.IsHit);
    }

    [Theory]
    [InlineData("Tracer", 0)]
    [InlineData("Tracer", 1)]
    [InlineData("Tracer", 2)]
    [InlineData("BurstArrow", 0)]
    [InlineData("BurstArrow", 1)]
    [InlineData("BurstArrow", 2)]
    [InlineData("Homing", 0)]
    [InlineData("Homing", 1)]
    [InlineData("Homing", 2)]
    [InlineData("Instant", 0)]
    public void ProjectileBodyHitUsesTheLocationEvenAfterItsOwnerDies(string className, int ownerState)
    {
        var (world, target) = HitWorld(("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"),
            ("DAMAGE_FACTOR_HEAD", "2"), ("PROTECTION_FACTOR_SKIN", "0, All=0"));
        var owner = Character(world, "0,-60,1", [], [("ATTRIB_HEALTH", "100")]);
        world.Send(owner.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        world.Send(target.Index, new ObjectMessage(GameMessages.SetTeam, 2));
        var ownerReference = world.Reference(owner.Index);
        var keys = TestWorld.Node("shot", ("CLASSNAME", className), ("VELOCITY", "40"),
            ("DAMAGE", "5, Pierce"), ("DESTROYDELAY", "0.1"));
        var origin = world.WorldMatrix(target.Index).Translation + new Vector3(-20, 0, 50);
        var shot = Assert.IsAssignableFrom<ProjectileObject>(world[world.Create(keys,
            Matrix4x4.CreateTranslation(origin), owner.Index, data: new EffectPassport { WeaponDamage = 5 })]);

        if (ownerState > 0)
        {
            owner.Die(-1, DamageType.Pierce);
            Assert.True(owner.IsDead);
            if (ownerState == 2)
            {
                world.Destroy(owner.Index);
                var replacement = Character(world, "0,-60,1", [], [("ATTRIB_HEALTH", "100")]);
                Assert.Equal(ownerReference.Index, replacement.Index);
                world.Send(replacement.Index, new ObjectMessage(GameMessages.SetTeam, target.Team));
                Assert.NotEqual(ownerReference, world.Reference(replacement.Index));
                Assert.Equal(-1, shot.Owner);
            }
        }

        world.Simulate();

        // XMD выдаёт HitCode 3 (голова): (5 + 5 из паспорта) × 2, а не урон в торс.
        Assert.Equal(80, target.State.Health);
        Assert.Equal(10, shot.Damage.Amount);
        Assert.True(shot.IsStopped);
        Assert.Equal(ownerReference, shot.OwnerReference);
    }

    [Theory]
    [InlineData("Tracer", false)]
    [InlineData("Tracer", true)]
    [InlineData("BurstArrow", false)]
    [InlineData("BurstArrow", true)]
    [InlineData("Bouncer", false)]
    [InlineData("Bouncer", true)]
    public void NoDamageOnImpactRemainsAnUnusedFlagAsInTheOriginal(string className, bool noDestroy)
    {
        var (world, target) = HitWorld(("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"),
            ("DAMAGE_FACTOR_HEAD", "2"), ("PROTECTION_FACTOR_SKIN", "0, All=0"));
        var keys = TestWorld.Node("shot", ("CLASSNAME", className), ("VELOCITY", "40"),
            ("DAMAGE", "5, Pierce"), ("ABSORBINGOBJECTS", "characters"),
            ("FLAGS", "NOATTACH+NODAMAGEONIMPACT" + (noDestroy ? "+NODESTROY" : "")));
        var origin = world.WorldMatrix(target.Index).Translation + new Vector3(-20, 0, 50);
        world.Create(keys, Matrix4x4.CreateTranslation(origin), data: new EffectPassport { WeaponDamage = 5 });

        world.Simulate();

        // Р15, строка 21: бит читается, но оригинальные Tracer/Explode его не проверяют.
        Assert.Equal(80, target.State.Health);
    }

    [Fact]
    public void CharacterPoseIsCachedForOneTick()
    {
        var (world, character) = HitWorld();
        var old = world.WorldMatrix(character.Index).Translation;
        Assert.True(TraceHead(world, old));

        var moved = old + new Vector3(6, 0, 0);
        world.Physics.PlaceAt(character.Index, moved);
        Assert.False(TraceHead(world, moved));

        world.Simulate();
        Assert.True(TraceHead(world, world.WorldMatrix(character.Index).Translation));
    }

    private static bool TraceHead(ServerWorld world, Vector3 at)
    {
        var info = CollisionInfo.Create() with { TraceMode = 1 };
        return world.Physics.IntersectLine(at + new Vector3(0, -20, 50), at + new Vector3(0, 20, 50),
            CollisionFlags.None, CollisionFlags.Character, MediumFlags.Solid, -1, true, ref info);
    }

    private static (ServerWorld World, CharacterObject Character) HitWorld(params (string Key, string Value)[] extraKeys)
    {
        var weapon = TestWorld.Node("weapon_hit", ("RPGCLASS", "melee"), ("ITEMTYPE", "0"),
            ("MODEL", @"weapons\hit"), ("ATTACHPOINT", "0"));
        var shield = TestWorld.Node("item_shield_hit", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x100"),
            ("MODEL", @"shields\hit"), ("ATTACHPOINT", "1"));
        var generic = TestWorld.Node("use_generic", ("RPGCLASS", "item"), ("ITEMTYPE", "0x10e"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([weapon, shield, generic]));
        files.AddWorld("Physics.xw", TestBsp.Level(100, 200, []));
        files.AddXmd(@"XMD:players\hit", Model([Box(new Vector3(0, 0, 50), new Vector3(2), 3)],
            [new Vector3(0, -8, 30), new Vector3(0, 8, 30)]));
        files.AddXmd(@"XMD:weapons\hit", Model([Box(Vector3.Zero, new Vector3(2), 71)], [Vector3.Zero]));
        files.AddXmd(@"XMD:shields\hit", Model([Box(Vector3.Zero, new Vector3(2), 80)], [Vector3.Zero]));
        var world = new ServerWorld(TestWorld.ServerClasses(), files,
            new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        var keys = TestWorld.Node("character", ("CLASSNAME", "Character"), ("ORIGIN", "0,0,1"),
            ("PHYS_WIDTH", "13"), ("MODEL", @"players\hit"), ("AI_ACTIVATED", "1"));
        foreach (var (key, value) in extraKeys) keys.SetValue(key, value);
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"), ("WEAPON_HIT", ""), ("ITEM_SHIELD_HIT", ""));
        rpg.Value = "char";
        keys.Add(rpg);
        return (world, Assert.IsType<CharacterObject>(world[world.Create(keys)]));
    }

    private static RegistryNode Shield() => TestWorld.Node("item_shield_test", ("RPGCLASS", "shield"),
        ("ITEMTYPE", "0x100"), ("FLAGS", "canblock"), ("BLOCK_AREA", "90"),
        ("BLOCK_STUNDURATION", "0.2"), ("BLOCK_STUNATTACKERDURATION", "0.3"));

    private static ServerWorld CharacterWorld(params RegistryNode[] templates)
    {
        var generic = TestWorld.Node("use_generic", ("RPGCLASS", "item"), ("ITEMTYPE", "0x10e"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([generic, .. templates]));
        files.AddWorld("Physics.xw", TestBsp.Level(100, 200, []));
        var world = new ServerWorld(TestWorld.ServerClasses(), files,
            new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        return world;
    }

    private static CharacterObject Character(ServerWorld world, string origin,
        (string Key, string Value)[] keys, (string Key, string Value)[] rpgKeys)
    {
        var node = TestWorld.Node("character", [("CLASSNAME", "Character"), ("ORIGIN", origin),
            ("PHYS_WIDTH", "13"), ("AI_ACTIVATED", "1"), .. keys]);
        var rpg = TestWorld.Node("RPGOBJECT", [("ATTRIB_WAIT", "0"), .. rpgKeys]);
        rpg.Value = "char";
        node.Add(rpg);
        return Assert.IsType<CharacterObject>(world[world.Create(node)]);
    }

    private static RegistryNode Part(string name, int type) => TestWorld.Node(name,
        ("RPGCLASS", "pickup"), ("ITEMTYPE", $"0x{type:X}"), ("COMBINETO", "bomb_done"));

    // As pickup_gp_full: the result lists its parts, the parts carry only COMBINETO (RpgPickups.xrg).
    private static RegistryNode Combined() => TestWorld.Node("bomb_done",
        ("RPGCLASS", "pickup"), ("ITEMTYPE", "3"), ("COMBINEFROM", "0x101,0x102,0x103"));

    private static int Ground(ServerWorld world, RpgItem item, int at, string? message = null)
    {
        int index;
        if (message is null)
        {
            index = world.Create("Item", world.WorldMatrix(at));
        }
        else
        {
            var keys = TestWorld.Node("item", ("CLASSNAME", "Item"), ("MSG_ONPICKUP", message));
            index = world.Create(keys, world.WorldMatrix(at));
        }

        world.Send(index, new ObjectMessage(GameMessages.GroundExchange, Data: item));
        return index;
    }

    internal static (ServerWorld World, Player Player, CharacterObject Attacker, CharacterObject Victim) MeleeWorld(
        bool window, bool unarmed, bool combo = false, int openType = 1, int openParameter = 0,
        int closeType = 2, int closeParameter = 0, float openDuration = 0.4f, float lastDuration = 0.2f,
        int comboEvent = 20, bool npcAttacker = false, int specialEvent = 0)
    {
        var className = unarmed ? "unarmed" : "melee";
        var weapon = TestWorld.Node("weapon_test", ("RPGCLASS", className), ("ITEMTYPE", "0"), ("AI_TYPE", npcAttacker ? unarmed ? "MELEE_UNARMED_SMALL" : "MELEE_SWORD" : ""),
            ("MODEL", @"weapons\test"), ("ATTACHROTTRACK", "0"), ("ATTACHPOINT", "0"),
            ("DAMAGE", "10, Slash+Blockable"), ("IMPACTFORCE", "1"), ("SKILL", "sword"),
            ("MELEE_NUMBASIC", "7"), ("HITRADIUS", "25"), ("SOUND_SWING", "swing"),
            ("SOUND_HITCHAR", "hit_character"), ("SOUND_CAST", "cast"),
            ("MELEE_COMBOTIMEGAP", combo ? "1" : "0.3"), ("MELEE_COMBOMULTIPLIER1", combo ? "1.5" : "1"));
        for (var attack = 0; attack < 7; attack++)
        {
            var next = combo && (attack == 0 || specialEvent != 0 && attack == 1) ? attack + 1 : 0;
            weapon.Add(new RegistryNode($"MELEE_ATTACK{attack}", $"Test:{attack},{next}"));
        }
        if (specialEvent != 0) weapon.Add(new RegistryNode("SPAWN_SPECIAL", "Model"));

        var generic = TestWorld.Node("use_generic", ("RPGCLASS", "item"), ("ITEMTYPE", "0x10e"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([weapon, generic]));
        files.AddWorld("Physics.xw", TestBsp.Level(100, 200, []));
        files.AddXmd(@"XMD:players\fighter", Model([Box(new Vector3(0, 0, 28), new Vector3(5, 5, 20), 0)], [new Vector3(20, 0, 28)]));
        files.AddXmd(@"XMD:weapons\test", Model([], [Vector3.Zero, Vector3.Zero, Vector3.Zero, new Vector3(24, 0, 0)]));
        var sequences = Enumerable.Range(0, 7).Select(sequence =>
        {
            var continues = combo && (sequence == 0 || specialEvent != 0 && sequence == 1);
            return AnimationBuilder.Sequence(0, 0, 0,
                new TestKey(openDuration, [Quaternion.Identity], [Vector3.Zero],
                    Type: window ? openType : 0, C: window ? openParameter : 0),
                new TestKey(lastDuration, [Quaternion.Identity], [Vector3.Zero],
                    Type: specialEvent != 0 && sequence == 2 ? specialEvent : continues ? comboEvent : window ? closeType : 0,
                    C: continues && comboEvent != 20 ? 1 : closeParameter));
        }).ToArray();
        using (var file = DataFile.Read(new MemoryStream(AnimationBuilder.Set(sequences))))
        {
            files.AddAnimationSet("Test", AnimationSet.Read(file));
        }

        var world = new ServerWorld(TestWorld.ServerClasses(), files,
            new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        var player = world.AddPlayer(0);
        var attacker = Fighter(world, "0,0,1", npcAttacker ? -1 : player.Slot);
        if (!npcAttacker) { world.SetPlayerObject(player.Slot, attacker.Index); }
        var first = ControlRecord.Buttons(ControlButtons.None);
        first.Time = 1;
        player.Receive(first);
        var victim = Fighter(world, "40,0,1");
        return (world, player, attacker, victim);
    }

    private static CharacterObject Fighter(ServerWorld world, string origin, int player = -1)
    {
        var node = TestWorld.Node("character", ("CLASSNAME", "Character"), ("ORIGIN", origin),
            ("PHYS_WIDTH", "13"), ("MODEL", @"players\fighter"), ("AI_ACTIVATED", "1"),
            ("PROTECTION_FACTOR_SKIN", "0, All=0"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"), ("ATTRIB_HEALTH", "100"),
            ("ATTRIB_MAXHEALTH", "100"), ("SKILL_SWORD", "1"), ("WEAPON_TEST", ""));
        rpg.Value = "char";
        node.Add(rpg);
        return Assert.IsType<CharacterObject>(world[world.Create(node, parameters: player < 0 ? [] : [player])]);
    }

    private static void PressAttack(ServerWorld world, Player player)
    {
        var attack = ControlRecord.Buttons(ControlButtons.Attack);
        attack.Time = ControlQueue.FrameMs;
        player.Receive(attack);
        world.Simulate();
        var release = ControlRecord.Buttons(ControlButtons.None);
        release.Time = ControlQueue.FrameMs;
        player.Receive(release);
        world.Simulate();
    }

    private static void ContinueControls(ServerWorld world, Player player, ControlButtons buttons = ControlButtons.None)
    {
        var record = ControlRecord.Buttons(buttons);
        record.Time = ControlQueue.FrameMs;
        player.Receive(record);
        world.Simulate();
    }

    internal static XmdModel Model(IReadOnlyList<XmdSolid> solids, IReadOnlyList<Vector3> points, bool articulated = false,
        Vector3? torsoCenter = null, int? skeletonNodes = null)
    {
        var cluster = TestNode.Dir("CLUSTER", 0,
            TestNode.Leaf("MISCELLANEOUS", [.. Shorts(0, 0), .. Ints(0, 0), .. Floats(-1, -1, -1, 1, 1, 1)]),
            TestNode.Leaf("VERTEXFRAMES", VertexFrame(), userData0: 1),
            TestNode.Leaf("TVERTEXFRAMES", [.. Ints(3), .. Floats(0, 0, 0, 0, 0, 0)], userData0: 1),
            TestNode.Leaf("TRIANGLES", Shorts(0, 1, 2), userData0: 1));
        var nodeCount = skeletonNodes ?? (torsoCenter is not null ? 9 : articulated ? 2 : 1);
        byte[] nodes = [.. Shorts(0x100), .. Floats(0, 0, 0), .. Shorts(0, 0, nodeCount - 1, 0), .. Floats(1, 1), .. Shorts(0, 0)];
        for (var node = 1; node < nodeCount; node++)
        {
            var center = node == 8 && torsoCenter is { } torso ? torso : Vector3.Zero;
            nodes = [.. nodes, .. Shorts(0x100), .. Floats(center.X, center.Y, center.Z),
                .. Shorts(0, 0, 0, 0), .. Floats(1, 1), .. Shorts(node, 1)];
        }

        var skeleton = TestNode.Dir("SKELETON", 0,
            TestNode.Leaf("NODES", nodes, userData0: nodeCount),
            TestNode.Leaf("NODEINDICES", Shorts([.. Enumerable.Range(1, nodeCount - 1)]), userData0: nodeCount - 1),
            TestNode.Leaf("ATTACHPOINTS", [.. points.SelectMany(AttachPoint)], userData0: points.Count));
        var model = TestNode.Dir("EXTENDEDMODEL", 0,
            TestNode.Leaf("SURFACES", SurfaceBuilder.Surface("SKIN", SurfaceFlags.None, [[new TestLayer("SKIN")]]), userData0: 1),
            TestNode.Dir("CLUSTERS", 0, cluster), skeleton,
            TestNode.Leaf("SOLIDS", [.. solids.SelectMany(Solid)], userData0: solids.Count));
        using var file = DataFile.Read(new MemoryStream(DataFileBuilder.Build(true, model)));
        return XmdModel.Read(file);
    }

    internal static XmdSolid Box(Vector3 center, Vector3 half, int code) => new(0, code,
    [
        new Plane(Vector3.UnitX, -center.X - half.X), new Plane(-Vector3.UnitX, center.X - half.X),
        new Plane(Vector3.UnitY, -center.Y - half.Y), new Plane(-Vector3.UnitY, center.Y - half.Y),
        new Plane(Vector3.UnitZ, -center.Z - half.Z), new Plane(-Vector3.UnitZ, center.Z - half.Z),
    ]);

    private static byte[] Solid(XmdSolid solid) =>
        [.. Shorts(0x100, solid.Planes.Count, solid.Node, solid.HitCode), .. solid.Planes.SelectMany(PlaneBytes)];

    private static byte[] PlaneBytes(Plane plane) => Floats(plane.Normal.X, plane.Normal.Y, plane.Normal.Z, plane.D);

    private static byte[] AttachPoint(Vector3 point) => [.. Shorts(0x100, 0, 0), .. Floats(point.X, point.Y, point.Z)];

    private static byte[] VertexFrame() =>
        [.. Ints(0x200), .. Floats(1, -1, -1, -1, 1, 1, 1), .. Ints(0), .. Floats(0, 0, 0), .. Ints(3),
            .. Floats(0, 0, 0, 1, 0, 0, 0, 1, 0), .. Floats(0, 0, 1, 0, 0, 1, 0, 0, 1)];

    private static byte[] Shorts(params int[] values)
    {
        var data = new byte[values.Length * 2];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 2), checked((short)values[i]));
        }

        return data;
    }

    private static byte[] Ints(params int[] values)
    {
        var data = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(i * 4), values[i]);
        }

        return data;
    }

    private static byte[] Floats(params float[] values)
    {
        var data = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 4), values[i]);
        }

        return data;
    }
}
