using System.Numerics;
using System.Globalization;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Reclave.Protocol;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(UdpCollection.Name)]
public sealed class WeaponTests
{
    [Fact]
    public void InstantRaySoundStartsAtTheWeaponsMuzzleAndEndsAtTheAimTrace()
    {
        var weapon = TestWorld.Node("weapon_muzzle", ("RPGCLASS", "summon"), ("ITEMTYPE", "0"),
            ("MODEL", @"weapons\muzzle"), ("ATTACHROTTRACK", "0"), ("ATTACHPOINT", "0"), ("SPAWN", "muzzle_shot"));
        var (world, player, character) = Harness([weapon],
            [TestWorld.Node("muzzle_shot", ("CLASSNAME", "Instant"), ("SOUND_LRP", "LRP01"))], 10000,
            ("WEAPON_MUZZLE", ""));
        world.Files.AddXmd(@"XMD:players\muzzle", CombatTests.Model([], [Vector3.Zero]));
        world.Files.AddXmd(@"XMD:weapons\muzzle", CombatTests.Model([], [Vector3.Zero, Vector3.Zero,
            new Vector3(63.5f, -63.5f, 31.75f)]));
        character.Core.Model0 = (ushort)world.Resources.Model(@"players\muzzle");
        var sounds = RayShot(world, player);
        var sound = Assert.Single(sounds, sound => sound.Mode == 2);
        var body = world.WorldMatrix(character.Index).Translation;
        var end = body + character.State.CameraStandHead + Vector3.UnitX * character.State.FarPlane;
        Assert.InRange(Vector3.Distance(body + new Vector3(63.5f, -63.5f, 31.75f), sound.Position), 0, .001f);
        Assert.InRange(Vector3.Distance(end, sound.Position + sound.Direction), 0, .002f);
        Assert.Equal("SND:LRP01", world.Resources.NameOf(sound.Sound));
    }

    [Theory]
    [InlineData(false, "LRP01")]
    [InlineData(true, "LRP01")]
    [InlineData(false, "")]
    public void MultiRayPlaysOneFullSegmentPerChunkAndNoSoundWithoutAKey(bool hit, string soundName)
    {
        var weapon = TestWorld.Node("weapon_rays", ("RPGCLASS", "multiraysummon"), ("ITEMTYPE", "0"),
            ("RANGE", hit ? "500" : "30"), ("CHUNKS", "3"), ("SCATTER", "0"), ("SOUND_LRP", soundName));
        var (world, player, character) = Harness([weapon], ("WEAPON_RAYS", ""));
        var sounds = RayShot(world, player);
        var from = world.WorldMatrix(character.Index).Translation + character.State.CameraStandHead;
        var end = from + Vector3.UnitX * (hit ? 100 : 30);
        if (soundName.Length == 0) { Assert.Empty(sounds); return; }
        Assert.Equal(3, sounds.Count);
        Assert.All(sounds, sound =>
        {
            Assert.Equal(2, sound.Mode);
            Assert.InRange(Vector3.Distance(from, sound.Position), 0, .001f);
            Assert.InRange(Vector3.Distance(end - from, sound.Direction), 0, .001f);
            Assert.Equal(1, sound.Volume);
            Assert.Equal("SND:LRP01", world.Resources.NameOf(sound.Sound));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SwitchingToBowClearsTheOffHandButKeepsItsLinkedAmmo(bool withAmmo)
    {
        var templates = new List<RegistryNode>
        {
            TestWorld.Node("weapon_sword", ("RPGCLASS", "melee"), ("ITEMTYPE", "0")),
            TestWorld.Node("weapon_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x20"), ("LINKEDITEMTYPES", "0x120")),
            TestWorld.Node("shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101")),
        };
        var loadout = new List<(string Key, string Value)>
        {
            ("WEAPON_SWORD", ""), ("WEAPON_BOW", ""), ("ITEM0", "shield_test"),
        };
        if (withAmmo)
        {
            templates.Add(TestWorld.Node("bolt_test", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x120"), ("NUMITEMS", "10")));
            loadout.Add(("ITEM1", "bolt_test"));
        }

        var (world, player, character) = Harness([.. templates], [.. loadout]);
        Assert.IsType<RpgMelee>(character.Rpg.Inventories[0].Equipped);
        Assert.Equal("shield_test", character.Rpg.Inventories[1].Equipped?.Name);
        Assert.True(character.Rpg.Select(0, 0x20, forced: true));
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_BOW"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }

        Assert.Equal("WEAPON_BOW", character.Rpg.Inventories[0].Equipped?.Name);
        Assert.Equal(withAmmo ? "bolt_test" : null, character.Rpg.Inventories[1].Equipped?.Name);
        Assert.Equal(0, character.State.ShieldModel);
    }

    [Fact]
    public void SwitchingToSummonClassCrossbowClearsTheShield()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_sword", ("RPGCLASS", "melee"), ("ITEMTYPE", "0")),
            TestWorld.Node("weapon_lightxbow", ("RPGCLASS", "summon"), ("AI_TYPE", "RANGED_CROSSBOW"),
                ("ITEMTYPE", "0x21"), ("LINKEDITEMTYPES", "0x110")),
            TestWorld.Node("shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101")),
        ], ("WEAPON_SWORD", ""), ("WEAPON_LIGHTXBOW", ""), ("ITEM0", "shield_test"));
        Assert.IsType<RpgMelee>(character.Rpg.Inventories[0].Equipped);
        Assert.Equal("shield_test", character.Rpg.Inventories[1].Equipped?.Name);
        Assert.True(character.Rpg.Select(0, 0x21, forced: true));
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_LIGHTXBOW"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }

        Assert.Equal("WEAPON_LIGHTXBOW", character.Rpg.Inventories[0].Equipped?.Name);
        Assert.Null(character.Rpg.Inventories[1].Equipped);
        Assert.Equal(0, character.State.ShieldModel);
    }

    [Theory]
    [InlineData("bow", "RANGED_BOW", "0x20", "0x120")]
    [InlineData("summon", "RANGED_CROSSBOW", "0x21", "0x110")]
    public void SwitchingBackToSwordRestoresTheShieldRemovedByTwoHands(string weaponClass, string aiType, string weaponType, string ammoType)
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_sword", ("RPGCLASS", "melee"), ("ITEMTYPE", "0")),
            TestWorld.Node("weapon_twohand", ("RPGCLASS", weaponClass), ("AI_TYPE", aiType),
                ("ITEMTYPE", weaponType), ("LINKEDITEMTYPES", ammoType)),
            TestWorld.Node("ammo_test", ("RPGCLASS", "ammo"), ("ITEMTYPE", ammoType), ("NUMITEMS", "10")),
            TestWorld.Node("shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101")),
        ], ("WEAPON_SWORD", ""), ("WEAPON_TWOHAND", ""), ("ITEM0", "shield_test"), ("ITEM1", "ammo_test"));
        Assert.IsType<RpgMelee>(character.Rpg.Inventories[0].Equipped);
        Assert.Equal("shield_test", character.Rpg.Inventories[1].Equipped?.Name);

        Assert.True(character.Rpg.Select(0, KeyFlags.Number(weaponType), forced: true));
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_TWOHAND"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }

        Assert.Equal("WEAPON_TWOHAND", character.Rpg.Inventories[0].Equipped?.Name);
        Assert.Equal("ammo_test", character.Rpg.Inventories[1].Equipped?.Name);

        Assert.True(character.Rpg.Select(0, 0, forced: true));
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_SWORD"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }

        Assert.Equal("WEAPON_SWORD", character.Rpg.Inventories[0].Equipped?.Name);
        Assert.Equal("shield_test", character.Rpg.Inventories[1].Equipped?.Name);
    }

    [Fact]
    public void ReturningToSwordWithoutTheRememberedShieldLeavesTheOffHandAlone()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_sword", ("RPGCLASS", "melee"), ("ITEMTYPE", "0")),
            TestWorld.Node("weapon_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x20"), ("LINKEDITEMTYPES", "0x120")),
            TestWorld.Node("bolt_test", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x120"), ("NUMITEMS", "10")),
            TestWorld.Node("shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101")),
        ], ("WEAPON_SWORD", ""), ("WEAPON_BOW", ""), ("ITEM0", "shield_test"), ("ITEM1", "bolt_test"));
        Assert.True(character.Rpg.Select(0, 0x20, forced: true));
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_BOW"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }

        Assert.Equal("bolt_test", character.Rpg.Inventories[1].Equipped?.Name);
        Assert.NotNull(character.Rpg.RemoveItem("shield_test"));

        Assert.True(character.Rpg.Select(0, 0, forced: true));
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_SWORD"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }

        Assert.Equal("WEAPON_SWORD", character.Rpg.Inventories[0].Equipped?.Name);
        Assert.Equal("bolt_test", character.Rpg.Inventories[1].Equipped?.Name);
    }

    [Fact]
    public void SpawnedBowStartsWithAnEmptyOffHand()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x20")),
            TestWorld.Node("shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101")),
        ], ("WEAPON_BOW", ""), ("ITEM0", "shield_test"));
        Assert.IsType<RpgWeapon>(character.Rpg.Inventories[0].Equipped);
        for (var tick = 0; tick < 5; tick++) { Send(world, player, ControlButtons.None); }
        Assert.Null(character.Rpg.Inventories[1].Equipped);
        Assert.Equal(0, character.State.ShieldModel);
    }

    // ReviewV2 #133: явный выбор не связанного с луком щита снимает лук (100CEC30).
    [Fact]
    public void NextItemToShieldRemovesTheBowFromMainHand()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x20"), ("LINKEDITEMTYPES", "0x120")),
            TestWorld.Node("ammo_test", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x120"), ("NUMITEMS", "10")),
            TestWorld.Node("shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101")),
        ], ("WEAPON_BOW", ""), ("ITEM1", "ammo_test"), ("ITEM1", "shield_test"));
        Assert.Equal(0x20, character.Rpg.Inventories[0].Equipped?.ItemType);
        Assert.Equal(0x120, character.Rpg.Inventories[1].Equipped?.ItemType);

        Assert.True(character.ProcessControl(ControlRecord.Command(ControlCommands.NextItem)));
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[1].Equipped?.ItemType != 0x101; tick++)
        {
            Send(world, player, ControlButtons.None);
        }

        Assert.Equal(0x101, character.Rpg.Inventories[1].Equipped?.ItemType);
        Assert.Null(character.Rpg.Inventories[0].Equipped);
    }

    // ReviewV2 #133: автоматический возврат после зелья не создаёт пару лук+щит: щит
    // не возвращается, пока в главной руке лук.
    [Fact]
    public void PotionRestoreDoesNotBringBackShieldWhileBowInMainHand()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x20"), ("LINKEDITEMTYPES", "0x120")),
            TestWorld.Node("potion_test", ("RPGCLASS", "potion"), ("ITEMTYPE", "0x106"), ("NUMITEMS", "1"), ("POTION_HEALTH", "20")),
            TestWorld.Node("shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101")),
        ], ("WEAPON_BOW", ""), ("ITEM1", "potion_test"), ("ITEM1", "shield_test"));
        Assert.Equal(0x20, character.Rpg.Inventories[0].Equipped?.ItemType);
        Assert.Null(character.Rpg.Inventories[1].Equipped);

        // Состояние «лук в руке, зелье надето» достижимо сменой главной руки посреди питья;
        // здесь собираем его напрямую, минуя правило выбора.
        Assert.True(character.Rpg.Inventories[1].Select(0x106, character.Rpg));
        Assert.True(character.Rpg.Inventories[1].Switch());
        character.Rpg.Attribute("health").Current = 50;
        character.Rpg.Attribute("wait").Current = 0;
        Assert.True(character.ProcessControl(new ControlRecord(ControlType.ActivateItem, "0x106"u8)));
        for (var tick = 0; tick < 10; tick++) { Send(world, player, ControlButtons.None); }

        Assert.Equal(0x20, character.Rpg.Inventories[0].Equipped?.ItemType);
        Assert.Null(character.Rpg.Inventories[1].Equipped);
    }

    // ReviewV3 №194: лук + щит раньше стрел, питьё надетого зелья — во второй руке
    // оказывается связанный боеприпас (и выбранным для автоперезарядки), а не пустота.
    [Fact]
    public void PotionRestorePicksLinkedArrowsForBowInMainHand()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x20"), ("LINKEDITEMTYPES", "0x120")),
            TestWorld.Node("potion_test", ("RPGCLASS", "potion"), ("ITEMTYPE", "0x106"), ("NUMITEMS", "1"), ("POTION_HEALTH", "20")),
            TestWorld.Node("shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101")),
            TestWorld.Node("ammo_test", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x120"), ("NUMITEMS", "10")),
        ], ("WEAPON_BOW", ""), ("ITEM1", "potion_test"), ("ITEM1", "shield_test"), ("ITEM1", "ammo_test"));
        Assert.Equal(0x20, character.Rpg.Inventories[0].Equipped?.ItemType);
        Assert.True(character.Rpg.Inventories[1].Select(0x106, character.Rpg));
        Assert.True(character.Rpg.Inventories[1].Switch());
        character.Rpg.Attribute("health").Current = 50;
        character.Rpg.Attribute("wait").Current = 0;
        Assert.True(character.ProcessControl(new ControlRecord(ControlType.ActivateItem, "0x106"u8)));
        for (var tick = 0; tick < 10; tick++) { Send(world, player, ControlButtons.None); }
        Assert.Equal(0x20, character.Rpg.Inventories[0].Equipped?.ItemType);
        Assert.Equal(0x120, character.Rpg.Inventories[1].Equipped?.ItemType);
        Assert.Equal(0x120, character.Rpg.Inventories[1].Selected?.ItemType);
    }

    // ReviewV2 #133: спавн с луком раньше ближнего и щитом раньше стрел: сняв щит,
    // FinishInventory сразу подбирает связанные боеприпасы.
    [Fact]
    public void SpawnedBowTakesLinkedArrowsOverShield()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x20"), ("LINKEDITEMTYPES", "0x120")),
            TestWorld.Node("shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101")),
            TestWorld.Node("ammo_test", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x120"), ("NUMITEMS", "10")),
        ], ("WEAPON_BOW", ""), ("ITEM1", "shield_test"), ("ITEM1", "ammo_test"));
        Assert.Equal(0x20, character.Rpg.Inventories[0].Equipped?.ItemType);
        Assert.Equal(0x120, character.Rpg.Inventories[1].Selected?.ItemType);
        for (var tick = 0; tick < 5; tick++) { Send(world, player, ControlButtons.None); }
        Assert.Equal(0x120, character.Rpg.Inventories[1].Equipped?.ItemType);
    }

    private static List<SoundEvent> RayShot(ServerWorld world, Player player)
    {
        var sounds = new List<SoundEvent>();
        foreach (var buttons in new[] { ControlButtons.Attack, ControlButtons.None, ControlButtons.None })
        {
            Send(world, player, buttons);
            sounds.AddRange(world.Sounds);
        }
        return sounds;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void WeaponLaunchKeepsItsOwnMuzzleEvenWhenTheStaffUsesASecondarySkill(bool staff, bool trueOffset)
    {
        var weapon = TestWorld.Node("weapon_muzzle", ("RPGCLASS", staff ? "stafffire" : "summon"),
            ("ITEMTYPE", "0"), ("MODEL", @"weapons\muzzle"), ("ATTACHROTTRACK", "0"),
            ("ATTACHPOINT", "0"), ("SPAWN", "muzzle_shot"), ("ATTACK", "muzzle_shot"));
        var (world, player, character) = Harness([weapon,
            TestWorld.Node("staff_secondary", ("RPGCLASS", "staffsecondary"), ("ITEMTYPE", "0x109")),
        ], [TestWorld.Node("muzzle_shot", ("CLASSNAME", "Projectile"), ("VELOCITY", "0"),
            ("FLAGS", trueOffset ? "TRUEOFFSET" : ""))], ("WEAPON_MUZZLE", ""), ("ITEM0", "staff_secondary"));
        world.Files.AddXmd(@"XMD:players\muzzle", CombatTests.Model([], [Vector3.Zero]));
        world.Files.AddXmd(@"XMD:weapons\muzzle", CombatTests.Model([], [Vector3.Zero, Vector3.Zero,
            new Vector3(63.5f, -63.5f, 31.75f)]));
        character.Core.Model0 = (ushort)world.Resources.Model(@"players\muzzle");

        Press(world, player);

        var shot = Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Same(character.Rpg.Inventories[0].Equipped, shot.Passport!.MuzzleWeapon);
        Assert.Equal(staff ? "staffsecondary" : "summon", shot.Passport.Weapon!.ClassName);
        Assert.Equal(staff, (shot.Core.Flags & ProjectileObjectFlags.StaffGlow) != 0);
        Assert.Equal(trueOffset ? 63.5f : 0, shot.Core.Position.X, 4);
        Assert.Equal(trueOffset ? -63.5f : 0, shot.Core.Position.Y, 4);
        Assert.Equal(trueOffset ? 0x00404040 : 0x0060202F, shot.Core.Data6);
    }

    [Fact]
    public void StaffShieldDrainsManaOnItsDelayAndEndsWhenManaRunsOut()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_staff", ("RPGCLASS", "stafffire"), ("ITEMTYPE", "0"),
                ("SHIELD", "shield"), ("SHIELD_MANACOST", "30"), ("SHIELD_MANADRAWDELAY", "0.1")),
            TestWorld.Node("staff_secondary", ("RPGCLASS", "staffsecondary"), ("ITEMTYPE", "0x109")),
        ], [TestWorld.Node("shield", ("CLASSNAME", "StaffShield"))],
            ("WEAPON_STAFF", ""), ("ITEM0", "staff_secondary"));
        Send(world, player, ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);
        var shield = Assert.Single(world.Objects.OfType<StaffShieldObject>());
        Assert.Equal(character.Index, shield.Core.Parent);
        Assert.Equal(70, character.State.Mana);
        Send(world, player, ControlButtons.Attack2);
        Assert.Equal(70, character.State.Mana);
        Send(world, player, ControlButtons.Attack2);
        Assert.Equal(40, character.State.Mana);
        Send(world, player, ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);
        Assert.Equal(10, character.State.Mana);
        Send(world, player, ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);

        Assert.Empty(world.Objects.OfType<StaffShieldObject>());
        Assert.Equal(10, character.State.Mana);
    }

    [Theory]
    [InlineData("stafffire", 0x10)]
    [InlineData("stafffire", 0x11)]
    [InlineData("staffsummon", 0x16)]
    public void SwitchingFromADaggerToAStaffSelectsItsSecondaryAndEnablesTheShield(string kind, int itemType)
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_dagger", ("RPGCLASS", "melee"), ("ITEMTYPE", "0")),
            TestWorld.Node("weapon_staff", ("RPGCLASS", kind), ("ITEMTYPE", itemType.ToString(CultureInfo.InvariantCulture)),
                ("LINKEDITEMTYPES", "0x109"), ("SHIELD", "shield"), ("SHIELD_MANACOST", "4"),
                ("SHIELD_MANADRAWDELAY", "100")),
            TestWorld.Node("staff_secondary", ("RPGCLASS", "staffsecondary"), ("ITEMTYPE", "0x109"),
                ("LINKEDITEMTYPES", "0x10,0x11,0x16"), ("FLAGS", "canblock+needequippedlink")),
        ], [TestWorld.Node("shield", ("CLASSNAME", "StaffShield"))],
            ("WEAPON_DAGGER", ""), ("WEAPON_STAFF", ""), ("ITEM0", "staff_secondary"));
        character.Rpg.RemoveItem("use_generic");
        Assert.Null(character.Rpg.Inventories[1].Equipped);
        Assert.True(character.Rpg.Select(0, itemType));
        for (var tick = 0; tick < 12; tick++) Send(world, player, ControlButtons.None);
        Assert.Equal("staff_secondary", character.Rpg.Inventories[1].Equipped!.Name);
        Send(world, player, ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);
        Assert.Equal(character.Index, Assert.Single(world.Objects.OfType<StaffShieldObject>()).Core.Parent);
        Assert.Equal(96, character.State.Mana);
        Send(world, player, ControlButtons.None);
        Send(world, player, ControlButtons.None);
        Assert.Empty(world.Objects.OfType<StaffShieldObject>());
    }

    [Theory]
    [InlineData("stafffire", -1)]
    [InlineData("stafffire", 1)]
    [InlineData("stafffire", 0)]
    [InlineData("staffsummon", -1)]
    [InlineData("staffsummon", 1)]
    [InlineData("staffsummon", 0)]
    public void ActiveStaffShieldBlocksWithoutAnAngleDirectionOrOrdinaryShieldWait(string kind, int direction)
    {
        var (world, player, character) = StaffShieldScene(kind, [("SOUND_SHIELDIMPACT", "staff_block")]);
        Send(world, player, ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);
        var shield = Assert.Single(world.Objects.OfType<StaffShieldObject>());
        Assert.NotEqual(0, character.State.ShieldFlags & CharacterItemFlags.CanBlock);
        Assert.NotEqual(ObjectFlags.None, character.Core.Flags & CharacterFlags.Blocking);

        var owner = character.StateFor(ObjectFlags.HighPrecision);
        var copy = CharacterState.Default;
        var writer = new NetWriter(1024);
        Assert.True(CharacterState.WriteDelta(ref writer, in owner, in copy));
        var reader = new NetReader(writer.Written);
        CharacterState.ReadDelta(ref reader, ref copy);
        copy.Buttons = ControlButtons.Attack2;
        var predicted = default(ObjectCore);
        CharacterStep.UpdateItemStance(ref predicted, in copy);
        Assert.NotEqual(ObjectFlags.None, predicted.Flags & CharacterFlags.Blocking);
        character.Rpg.Attribute("wait").Current = 7;
        shield.Core.AnimationTick = -1;

        var amount = world.Send(character.Index, new ObjectMessage(GameMessages.Damage,
            Data: new DamageInfo(20, DamageType.Blockable)
            {
                Point = world.WorldMatrix(character.Index).Translation,
                Direction = direction == 0 ? null : Vector3.UnitX * direction,
            }));

        Assert.Equal(0, amount);
        Assert.Equal(100, character.State.Health);
        Assert.Equal(7, character.Rpg.Attribute("wait").Current);
        Assert.Equal(world.Tick, shield.Core.AnimationTick);
        Assert.Single(world.Sounds, sound => sound.Sound == world.SoundNumber("staff_block"));

        // A staff's block sends no ClientDebris sparks (100BDCC0 forwards it to the staff's shield).
        Assert.Empty(world.ClassMessages);
    }

    [Theory]
    [InlineData("3, 0.5, 2", 3, 10u, 2)]
    [InlineData(null, 1, 40u, 5)]
    public void StaffAttackShakesTheCameraByItsKey(string? key, float strength, uint ticks, float speed)
    {
        // Р15 row 8: the original's staves shook by the defaults whatever ATTACK_CAMERASHAKE said.
        var staff = TestWorld.Node("weapon_staff", ("RPGCLASS", "stafffire"), ("ITEMTYPE", "0"), ("ATTACK", "shot"));
        if (key is not null) staff.SetValue("ATTACK_CAMERASHAKE", key);
        var (world, player, character) = Harness([staff], ("WEAPON_STAFF", ""));

        // It fires on the release, and shakes from that tick.
        Send(world, player, ControlButtons.Attack);
        Send(world, player, ControlButtons.None);
        var started = character.State.Clock;

        Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Equal((strength, ticks, speed, started), (character.State.ShakeStrength, character.State.ShakeDuration, character.State.ShakeSpeed, character.State.ShakeStart));
    }

    [Fact]
    public void StaffShockwaveShakesTheCameraByItsKey()
    {
        var (world, player, character) = StaffShieldScene("stafffire", [
            ("ATTACK", "shot"), ("SHOCKWAVE", "shot"), ("SHOCKWAVE_MANACOST", "20"), ("SHIELD_MANADRAWDELAY", "100"),
            ("ATTACK_CAMERASHAKE", "2, 1, 1"), ("SHOCKWAVE_CAMERASHAKE", "6, 1.5, 4"),
        ]);
        Send(world, player, ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);
        Assert.Single(world.Objects.OfType<StaffShieldObject>());

        Send(world, player, ControlButtons.Attack | ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);

        Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Equal((6f, 30u, 4f), (character.State.ShakeStrength, character.State.ShakeDuration, character.State.ShakeSpeed));
    }

    [Theory]
    [InlineData("staffsummon", false)] [InlineData("staffsummon", true)]
    [InlineData("stafffire", false)] [InlineData("stafffire", true)]
    public void StaffShieldComboCastsOneWaveWithoutStartingCompanionChargeOrPayingTwice(string kind, bool simultaneous)
    {
        var mana = kind == "stafffire" ? 300 : 100;
        var (world, player, character) = StaffShieldScene(kind, [
            ("ATTACK", "shot"), ("SHOCKWAVE", "shot"), ("SHOCKWAVE_MANACOST", (mana / 2).ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("SHOCKWAVE_RELOADTIME", "1.5"), ("SHOCKWAVE_DELAY", "0.1"),
            ("SHIELD_MANACOST", "0"), ("SHIELD_MANADRAWDELAY", "100"),
            ("SUMMON_MANACOST", "100"), ("SUMMON_THRESHOLD", "0.2"), ("SUMMON_DELAY", "3.5"),
        ]);
        character.Rpg.Attribute("mana").Current = character.Rpg.Attribute("maxmana").Current = mana;
        var shots = new HashSet<ObjectReference>();
        if (!simultaneous) { Tick(ControlButtons.Attack2); }
        for (var tick = 0; tick < 12; tick++) Tick(ControlButtons.Attack | ControlButtons.Attack2);
        Assert.Single(shots);
        Assert.Equal(mana / 2, character.State.Mana);
        Tick(ControlButtons.None);
        for (var tick = 0; tick < 80; tick++) Tick(ControlButtons.None);
        Assert.Equal(mana / 2, character.State.Mana);
        Assert.Single(shots);
        void Tick(ControlButtons buttons)
        {
            Send(world, player, buttons);
            foreach (var shot in world.Objects.OfType<ProjectileObject>()) shots.Add(world.Reference(shot.Index));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StaffStanceWithoutAnActiveShieldDoesNotBlock(bool outOfMana)
    {
        var (world, player, character) = StaffShieldScene("stafffire");
        if (outOfMana) character.Rpg.Attribute("mana").Current = 0;
        Send(world, player, ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);
        Assert.NotEqual(ObjectFlags.None, character.Core.Flags & CharacterFlags.Blocking);
        if (!outOfMana)
        {
            world.Destroy(Assert.Single(world.Objects.OfType<StaffShieldObject>()).Index);
        }

        world.Send(character.Index, new ObjectMessage(GameMessages.Damage,
            Data: new DamageInfo(20, DamageType.Blockable)
            { Point = world.WorldMatrix(character.Index).Translation, Direction = -Vector3.UnitX }));

        Assert.Empty(world.Objects.OfType<StaffShieldObject>());
        Assert.Equal(80, character.State.Health);
    }

    [Fact]
    public void AStaffShieldPressedInTheWaitComesUpWhileHeldAndBlocks()
    {
        // The complaint: a mage's shield let every blow through. Its press fell in the wait of a shot
        // or an equip, was refused, and holding the button never raised it — only the stance showed.
        // GC:10133190 asks the item every tick the button is held, so it comes when the wait runs out.
        var (world, player, character) = StaffShieldScene("stafffire");
        character.Rpg.Attribute("wait").Current = 3;
        Send(world, player, ControlButtons.Attack2);
        Assert.Empty(world.Objects.OfType<StaffShieldObject>());

        for (var tick = 0; tick < 4 && !world.Objects.OfType<StaffShieldObject>().Any(); tick++)
        {
            Send(world, player, ControlButtons.Attack2);
        }

        Assert.Single(world.Objects.OfType<StaffShieldObject>());
        Assert.Equal(70, character.State.Mana);
        var amount = world.Send(character.Index, new ObjectMessage(GameMessages.Damage,
            Data: new DamageInfo(20, DamageType.Blockable)
            { Point = world.WorldMatrix(character.Index).Translation, Direction = -Vector3.UnitX }));
        Assert.Equal(0, amount);
        Assert.Equal(100, character.State.Health);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DestroyedStaffShieldDoesNotDrainOrControlTheReusedSlotAndCanBeRecreated(bool sameClass)
    {
        var (world, player, character) = StaffShieldScene("stafffire");
        Send(world, player, ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);
        var shield = Assert.Single(world.Objects.OfType<StaffShieldObject>());
        var reference = world.Reference(shield.Index);
        world.Destroy(shield.Index);
        var replacement = world.Create(sameClass ? "shield" : "Probe", Matrix4x4.Identity);
        Assert.Equal(shield.Index, replacement);
        Assert.NotEqual(reference, world.Reference(replacement));

        Send(world, player, ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);
        Assert.Equal(70, character.State.Mana);
        Send(world, player, ControlButtons.None);
        Assert.NotNull(world[replacement]);
        Assert.False(world[replacement]!.IsDestroyed);
        if (world[replacement] is ProbeObject probe)
        {
            Assert.DoesNotContain(probe.Messages, message => message.Code == GameMessages.StaffShield);
        }

        Send(world, player, ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);
        Assert.Equal(40, character.State.Mana);
        var created = Assert.Single(world.Objects.OfType<StaffShieldObject>(), obj => obj.Index != replacement);
        Assert.Equal(character.Index, created.Core.Parent);
        Assert.NotEqual(reference, world.Reference(created.Index));
    }

    [Theory]
    [InlineData("stafffire")]
    [InlineData("staffsummon")]
    public void AReusedStaffShieldSlotDoesNotSelectTheShockwaveOrItsDelay(string kind)
    {
        var (world, player, character) = StaffShieldScene(kind, [
            ("ATTACK", "shot"), ("SHOCKWAVE", "shot"), ("SHOCKWAVE_MANACOST", "20"),
            ("SHOCKWAVE_DELAY", "0.5"), ("SHIELD_MANADRAWDELAY", "100"),
        ]);
        Send(world, player, ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);
        var shield = Assert.Single(world.Objects.OfType<StaffShieldObject>());
        world.Destroy(shield.Index);
        Assert.Equal(shield.Index, world.Create("shield", Matrix4x4.Identity));

        Send(world, player, ControlButtons.Attack | ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);

        Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(70, character.State.Mana);
    }

    // ReviewV10 H-10: the golem appeared SUMMON_MAXRANGE ahead whatever stood there, behind a wall too.
    // GC:100C27F0: SUMMON_MARGIN before the first obstacle, and not at all nearer than SUMMON_MINRANGE.
    [Theory]
    [InlineData(1000, 0, 120f)]
    [InlineData(100, 0, 70f)]
    [InlineData(100, 60, null)]
    public void ACompanionAppearsBeforeTheWall(int wall, int from, float? at)
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_staff", ("RPGCLASS", "staffsummon"), ("ITEMTYPE", "0"), ("SUMMON", "golem"),
                ("SUMMON_MANACOST", "40"), ("SUMMON_THRESHOLD", "0.05"), ("SUMMON_DELAY", "0.05"), ("SUMMON_MAXCOMPISAR", "1"),
                ("SUMMON_MINRANGE", "50"), ("SUMMON_MAXRANGE", "150"), ("SUMMON_MARGIN", "30")),
        ], [TestWorld.Node("golem", ("CLASSNAME", "Null"))], wall, ("WEAPON_STAFF", ""));
        Assert.True(world.Physics.Place(character.Index, Matrix4x4.CreateTranslation(from, 0, 1)));
        for (var tick = 0; tick < 10; tick++) { Send(world, player, ControlButtons.Attack); }
        for (var tick = 0; tick < 20; tick++) { Send(world, player, ControlButtons.None); }
        var golem = world.Objects.SingleOrDefault(obj => obj.TemplateName == "golem");
        Assert.Equal(at is null ? 100 : 60, character.State.Mana);
        if (at is null) { Assert.Null(golem); return; }
        var place = world.WorldMatrix(golem!.Index).Translation;
        Assert.Equal(at.Value, place.X, 1f);
        Assert.InRange(place.Z, 1, 10);
    }

    private static (ServerWorld World, Player Player, CharacterObject Character) StaffShieldScene(
        string kind, (string Key, string Value)[]? keys = null)
    {
        var scene = Harness([
            TestWorld.Node("weapon_staff", [("RPGCLASS", kind), ("ITEMTYPE", "0"), ("SHIELD", "shield"),
                ("SHIELD_MANACOST", "30"), ("SHIELD_MANADRAWDELAY", "0.1"), .. keys ?? []]),
            TestWorld.Node("staff_secondary", ("RPGCLASS", "staffsecondary"), ("ITEMTYPE", "0x109"),
                ("FLAGS", "canblock")),
        ], [TestWorld.Node("shield", ("CLASSNAME", "StaffShield"), ("RADIUS", "128,128,128"))],
            ("WEAPON_STAFF", ""), ("ITEM0", "staff_secondary"),
            ("ATTRIB_HEALTH", "100"), ("ATTRIB_MAXHEALTH", "100"));
        ServerWorld.EvalKey(scene.Character, new RegistryNode("PROTECTION_FACTOR_SKIN", "0, all=0"));
        return scene;
    }

    [Fact]
    public void AHeldStaffShieldStopsTheStaffsRegenerationAndFallsWhenTheManaRunsOut()
    {
        // The staves' numbers (RpgWeapons.xrg): the shield drains 4 every 0.2 s, the staff gives back 4
        // every 0.1 s after 3 s of rest — more than the drain, so a shield that let it run held for ever.
        var (world, player, character) = StaffShieldScene("stafffire", [
            ("SHIELD_MANACOST", "4"), ("SHIELD_MANADRAWDELAY", "0.2"),
            ("MANAREG_DELAY", "3"), ("MANAREG_RATE", "0.1"), ("MANAREG_AMOUNT", "4"),
        ]);
        character.Rpg.Attribute("mana").Current = character.Rpg.Attribute("maxmana").Current = 100;
        Send(world, player, ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);
        Assert.Single(world.Objects.OfType<StaffShieldObject>());

        var lowest = 100;
        for (var tick = 0; tick < 120; tick++)
        {
            Send(world, player, ControlButtons.Attack2);
            lowest = Math.Min(lowest, character.Rpg.Attribute("mana").Current);
        }

        // 100 mana last 25 draws: the shield falls by the 104th tick and the staff never refilled it.
        Assert.True(lowest < 4, $"lowest mana {lowest}");
        Assert.Empty(world.Objects.OfType<StaffShieldObject>());
    }

    [Fact]
    public void StaffManaRegenerationUsesRatePlusOneAndTheManaCap()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_staff", ("RPGCLASS", "stafffire"), ("ITEMTYPE", "0"),
                ("MANAREG_DELAY", "0"), ("MANAREG_RATE", "0.1"), ("MANAREG_AMOUNT", "3")),
        ], ("WEAPON_STAFF", ""));
        character.Rpg.Attribute("mana").Current = 95;

        Send(world, player, ControlButtons.None);
        Assert.Equal(95, character.State.Mana);
        Send(world, player, ControlButtons.None);
        Assert.Equal(95, character.State.Mana);
        Send(world, player, ControlButtons.None);
        Assert.Equal(98, character.State.Mana);
        for (var tick = 0; tick < 3; tick++) Send(world, player, ControlButtons.None);
        Assert.Equal(100, character.State.Mana);
    }

    [Fact]
    public void AiSummoningStaffUsesTheOrdinaryHoldSpendsManaAndCreatesAFollowingAlly()
    {
        var staff = TestWorld.Node("weapon_staff", ("RPGCLASS", "staffsummon"), ("AI_TYPE", "RANGED_MAGICSTAFF_SPIRIT"),
            ("ITEMTYPE", "0"), ("SUMMON", "companion"), ("SUMMON_THRESHOLD", "0.1"),
            ("SUMMON_MAXRANGE", "40"), ("SUMMON_MARGIN", "1"), ("SUMMON_MANACOST", "10"));
        var (world, _, character) = Harness([staff], [TestWorld.Node("companion", ("CLASSNAME", "Character"),
            ("PHYS_GHOST", "1"), ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Follow"))], ("WEAPON_STAFF", ""));
        world.Files.AddXmd(@"XMD:players\summon_target", CombatTests.Model(
            [CombatTests.Box(new Vector3(0, 0, 30), new Vector3(8, 8, 12), 0)], [Vector3.Zero]));
        var enemy = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("enemy", ("CLASSNAME", "Character"),
            ("TARGETNAME", "enemy"), ("ORIGIN", "70,0,1"), ("MODEL", @"players\summon_target"),
            ("TEAM", "1"), ("AI_PERSONALITY", "Passive"), ("AI_ONSTART_PAUSE", "1")))]);
        character.Ai.Evaluate("AI_USEFLAGS", "summon");
        world.Send(character.Index, new ObjectMessage(GameMessages.AiControl, 1)); world.Simulate();
        Assert.True(character.Brain.Knowledge.Los(enemy));
        Assert.Equal(1, world.Send(character.Index, new ObjectMessage(GameMessages.AiImpulse, 31, enemy.Index, enemy.Index, Data: "enemy")));
        var presses = 0;
        for (var i = 0; i < 8; i++) { world.Simulate(); if ((character.State.Buttons & ControlButtons.Attack) != 0) { presses++; } }
        var companion = Assert.Single(world.Objects.OfType<CharacterObject>(), c => c != character && c != enemy);
        Assert.True(presses >= 2); Assert.Equal(90, character.State.Mana);
        Assert.Equal(world.Reference(character.Index), companion.OwnerReference); Assert.Equal(character.Team, companion.Team);
        Assert.True((companion.Core.Flags & CharacterFlags.AiControlled) != 0);
        Assert.Equal(world.Reference(character.Index), companion.Brain.Leader);
    }

    [Fact]
    public void ZeroDelayStaffSummonFiresOnTheThresholdTick()
    {
        // ReviewV4 #229 (G5-1): the summon is queued inside TickWeapons itself with
        // delay 0 - it fires on that same tick, not one tick later.
        var staff = TestWorld.Node("weapon_staff", ("RPGCLASS", "staffsummon"), ("ITEMTYPE", "0"),
            ("SUMMON", "companion"), ("SUMMON_THRESHOLD", "0.1"), ("SUMMON_MAXRANGE", "40"),
            ("SUMMON_MARGIN", "1"), ("SUMMON_MANACOST", "10"));
        var (world, player, character) = Harness([staff], [
            TestWorld.Node("companion", ("CLASSNAME", "Character"), ("PHYS_WIDTH", "13"),
                ("PHYS_GHOST", "1"), ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Follow")),
        ], ("WEAPON_STAFF", ""));
        Send(world, player, ControlButtons.Attack);
        Send(world, player, ControlButtons.Attack);
        Send(world, player, ControlButtons.Attack);
        Assert.DoesNotContain(world.Objects.OfType<CharacterObject>(), obj => obj.Index != character.Index);
        Send(world, player, ControlButtons.Attack);
        Assert.Single(world.Objects.OfType<CharacterObject>(), obj => obj.Index != character.Index);
    }
    [Theory]
    [InlineData(0, true)]
    [InlineData(0, false)]
    [InlineData(-4, true)]
    public void ASummonedCompanionsTimeRunsOut(int team, bool summonerStays)
    {
        // ReviewV10 H-1: the term was ended by a blow of the summoner's. In a campaign both are of one
        // team, the ally filter dropped it, and the golem stayed for good, out of the staff's limit.
        // GC:100C29E0 gives the companion its term, GC:10133530 ends it - no death, no corpse.
        var staff = TestWorld.Node("weapon_staff", ("RPGCLASS", "staffsummon"), ("ITEMTYPE", "0"),
            ("SUMMON", "companion"), ("SUMMON_THRESHOLD", "0.1"), ("SUMMON_MAXRANGE", "40"),
            ("SUMMON_MARGIN", "1"), ("SUMMON_MANACOST", "10"), ("SUMMON_COMPISDURATION", "1"));
        var (world, player, character) = Harness([staff], [
            TestWorld.Node("companion", ("CLASSNAME", "Character"), ("PHYS_WIDTH", "13"), ("PHYS_GHOST", "1"),
                ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Follow"), ("TIMEOUT_EFFECT_GROUND", "gone"), ("TELEPORT_EFFECT", "moved")),
            TestWorld.Node("gone", ("CLASSNAME", "Ext_Model"), ("TARGETNAME", "gone")),
            TestWorld.Node("moved", ("CLASSNAME", "Ext_Model"), ("TARGETNAME", "moved")),
        ], ("WEAPON_STAFF", ""));
        world.Send(character.Index, new ObjectMessage(GameMessages.SetTeam, team));
        Hold(world, player, 3);
        var companion = Assert.Single(world.Objects.OfType<CharacterObject>(), obj => obj != character);
        Assert.Equal(team, companion.Team);
        if (!summonerStays) { world.Destroy(character.Index); }

        var lived = 0;
        while (!companion.IsDead && lived < 40) { world.Simulate(); lived++; }
        Assert.InRange(lived, 18, 21);
        Assert.Equal(0, companion.State.Opacity);
        Assert.NotNull(world.FindRandom("gone"));
        Assert.Null(world.FindRandom("moved"));
        Assert.Equal(-1, companion.LastLine.Line);

        for (var tick = 0; tick < 18; tick++) { world.Simulate(); }
        Assert.Contains(companion, world.Objects);
        for (var tick = 0; tick < 4; tick++) { world.Simulate(); }
        Assert.DoesNotContain(companion, world.Objects);
    }

    [Fact]
    public void CompanionLimitIsPerStaffAndFreesDestroyedSlots()
    {
        var staffA = TestWorld.Node("weapon_staff_a", ("RPGCLASS", "staffsummon"), ("ITEMTYPE", "0"),
            ("SUMMON", "companion"), ("SUMMON_THRESHOLD", "0.1"), ("SUMMON_MAXRANGE", "40"),
            ("SUMMON_MARGIN", "1"), ("SUMMON_MANACOST", "10"), ("SUMMON_CAMERASHAKE", "0.5,0.2,1"));
        var staffB = TestWorld.Node("weapon_staff_b", ("RPGCLASS", "staffsummon"), ("ITEMTYPE", "1"),
            ("SUMMON", "companion"), ("SUMMON_THRESHOLD", "0.1"), ("SUMMON_MAXRANGE", "40"),
            ("SUMMON_MARGIN", "1"), ("SUMMON_MANACOST", "10"));
        var (world, player, character) = Harness([staffA, staffB], [
            TestWorld.Node("companion", ("CLASSNAME", "Character"), ("PHYS_WIDTH", "13"),
                ("PHYS_GHOST", "1"), ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Follow")),
        ], ("WEAPON_STAFF_A", ""), ("WEAPON_STAFF_B", ""));

        Hold(world, player, 3);
        var first = Assert.Single(world.Objects.OfType<CharacterObject>(), obj => obj.Index != character.Index);
        Assert.Equal(character.Team, first.Team);
        Assert.True((first.Core.Flags & CharacterFlags.AiControlled) != 0);
        Assert.Equal(world.Reference(character.Index), first.Brain.Leader);
        Assert.Equal(90, character.State.Mana);
        Assert.Equal(0.5f, character.State.ShakeStrength);
        Assert.Equal(4u, character.State.ShakeDuration);
        Assert.Equal(1, character.State.ShakeSpeed);
        Hold(world, player, 3);
        Assert.Single(world.Objects.OfType<CharacterObject>(), obj => obj.Index != character.Index);
        Assert.Equal(90, character.State.Mana);

        Assert.True(character.Rpg.Select(0, 1, forced: true));
        for (var tick = 0; tick < 10; tick++) Send(world, player, ControlButtons.None);
        Assert.Same(character.Rpg.Inventories[0].Items.Single(item => item.ItemType == 1), character.Rpg.Inventories[0].Equipped);
        Hold(world, player, 3);
        Assert.Equal(3, world.Objects.OfType<CharacterObject>().Count());
        Assert.Equal(80, character.State.Mana);
        world.Destroy(first.Index);
        Assert.True(character.Rpg.Select(0, 0, forced: true));
        for (var tick = 0; tick < 10; tick++) Send(world, player, ControlButtons.None);
        Hold(world, player, 3);
        Assert.Equal(3, world.Objects.OfType<CharacterObject>().Count());
        Assert.Equal(70, character.State.Mana);
    }

    [Theory]
    [InlineData(1, 0.3f)]
    [InlineData(3, -1f)]
    [InlineData(6, 0.5f)]
    [InlineData(8, 1f)]
    [InlineData(11, -1f)]
    public void BurstBowRespectsQuickShotChargeWindowAndCancellation(int hold, float fraction)
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0"),
                ("BURST_FLAGS", "needammo"), ("LINKEDITEMTYPES", "0x120"),
                ("QUICKSHOT_RELEASETIME", "0.1"), ("QUICKSHOT_VELOCITYFRACTION", "0.3"),
                ("VELOCITYSPREAD", "0"),
                ("SUBCHARGEANIMSTART", "0.2"), ("SUBCHARGEANIMHOLD", "0.4"), ("SUBCHARGEANIMEND", "0.5")),
            TestWorld.Node("arrows", ("RPGCLASS", "burstammo"), ("ITEMTYPE", "0x120"),
                ("NUMITEMS", "2"), ("SPAWN", "shot")),
        ], ("WEAPON_BOW", ""), ("ITEM0", "arrows"));
        var ammo = Assert.Single(character.Rpg.Inventories[1].Items.OfType<RpgAmmo>());

        Hold(world, player, hold);

        if (fraction < 0)
        {
            Assert.Empty(world.Objects.OfType<ProjectileObject>());
            Assert.Equal(1, ammo.Loaded);
        }
        else
        {
            Assert.Equal(fraction, Assert.Single(world.Objects.OfType<ProjectileObject>()).Passport!.Fraction, 3);
            Assert.Equal(1, ammo.Loaded);
        }
        Assert.Equal(fraction < 0 ? 1 : 0, ammo.NumItems);
    }

    [Fact]
    public void SingleBurstArrowUsesFixedOffsetsAcrossRepeatedShots()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0"),
                ("BURST_FLAGS", "needammo"), ("LINKEDITEMTYPES", "0x120"),
                ("XOFFSET", "0.02"), ("YOFFSET", "0.015"), ("VELOCITYSPREAD", "0")),
            TestWorld.Node("arrows", ("RPGCLASS", "burstammo"), ("ITEMTYPE", "0x120"),
                ("NUMITEMS", "10"), ("SPAWN", "shot")),
        ], ("WEAPON_BOW", ""), ("ITEM0", "arrows"));
        var ammo = Assert.Single(character.Rpg.Inventories[1].Items.OfType<RpgAmmo>());
        for (var shot = 0; shot < 5; shot++)
        {
            Assert.Equal(1, ammo.Loaded);
            Press(world, player);
            var projectile = Assert.Single(world.Objects.OfType<ProjectileObject>());
            Assert.Equal(0.02f, projectile.Core.Velocity.Y / projectile.Core.Velocity.X, 4);
            Assert.Equal(0.015f, projectile.Core.Velocity.Z / projectile.Core.Velocity.X, 4);
            world.Destroy(projectile.Index);
            for (var tick = 0; tick < 20; tick++) Send(world, player, ControlButtons.None);
        }
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.7f)]
    [InlineData(1f)]
    public void MultipleBurstArrowsKeepLinearSpreadAndUnityAlsoReducesVerticalScatter(float unity)
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0"),
                ("BURST_FLAGS", "needammo"), ("LINKEDITEMTYPES", "0x120"),
                ("XSPREAD", "0.1"), ("YSPREAD", "0.02"), ("YOFFSET", "0"),
                ("SPREADUNITY", unity.ToString(CultureInfo.InvariantCulture)), ("VELOCITYSPREAD", "0")),
            TestWorld.Node("arrows", ("RPGCLASS", "burstammo"), ("ITEMTYPE", "0x120"),
                ("NUMITEMS", "5"), ("SPAWN", "shot")),
        ], ("WEAPON_BOW", ""), ("ITEM0", "arrows"));
        Assert.True(Assert.Single(character.Rpg.Inventories[1].Items.OfType<RpgAmmo>()).Load(5));
        Press(world, player);
        var shots = world.Objects.OfType<ProjectileObject>().ToArray();
        Assert.Equal(5, shots.Length);
        for (var i = 0; i < shots.Length; i++)
        {
            var velocity = shots[i].Core.Velocity;
            var column = (i / 4f) - 0.5f;
            Assert.InRange(velocity.Y / velocity.X, (column * unity * 0.1f) - ((1 - unity) * 0.1f) - 0.00001f,
                (column * unity * 0.1f) + ((1 - unity) * 0.1f) + 0.00001f);
            Assert.InRange(MathF.Abs(velocity.Z / velocity.X), 0, ((1 - unity) * 0.02f) + 0.00001f);
        }
    }

    [Fact]
    public void SniperBowCyclesZoomAndFiresOneStraightArrow()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0"),
                ("SNIPER_FLAGS", "needammo"), ("LINKEDITEMTYPES", "0x121"), ("ZOOM1", "2"), ("ZOOM2", "4")),
            TestWorld.Node("arrows", ("RPGCLASS", "sniperammo"), ("ITEMTYPE", "0x121"),
                ("NUMITEMS", "2"), ("SPAWN", "shot")),
        ], ("WEAPON_BOW", ""), ("ITEM0", "arrows"));
        Send(world, player, ControlButtons.None);
        character.Rpg.Select(1, 0x121, forced: true);
        Send(world, player, ControlButtons.None);
        foreach (var zoom in new[] { 2f, 4f, 1f })
        {
            Send(world, player, ControlButtons.Attack2);
            Send(world, player, ControlButtons.Attack2);
            Assert.Equal(zoom, character.State.Zoom);
            Assert.Equal(zoom > 1 ? 1 : 0, character.State.NoForward);
            Send(world, player, ControlButtons.None);
            Send(world, player, ControlButtons.None);
        }

        Press(world, player);

        var shot = Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(0, shot.Passport!.SpeedMode);
        Assert.Equal(0f, shot.Core.Velocity.Y, 4);
        Assert.Equal(0f, shot.Core.Velocity.Z, 4);
        var arrows = Assert.Single(character.Rpg.Inventories[1].Items.OfType<RpgAmmo>());
        Assert.Equal(0, arrows.NumItems);
        Assert.Equal(1, arrows.Loaded);
    }

    [Fact]
    public void MultiSpreadConsumesOneItemAndCanReachBothInclusiveLimits()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_spread", ("RPGCLASS", "multispreadsummon"), ("ITEMTYPE", "0"),
                ("FLAGS", "needammo+consume"), ("NUMITEMS", "32"), ("SPAWN", "shot"),
                ("MINPROJECTILES", "3"), ("MAXPROJECTILES", "5")),
        ], ("WEAPON_SPREAD", ""));
        var counts = new HashSet<int>();
        for (var volley = 0; volley < 32; volley++)
        {
            Press(world, player);
            var shots = world.Objects.OfType<ProjectileObject>().ToArray();
            Assert.InRange(shots.Length, 3, 5);
            counts.Add(shots.Length);
            Assert.Equal(31 - volley, character.Rpg.Inventories[0].Equipped!.NumItems);
            foreach (var shot in shots) world.Destroy(shot.Index);
        }
        Assert.Contains(3, counts);
        Assert.Contains(5, counts);
    }

    [Theory]
    [InlineData(true, 120)]
    [InlineData(false, 100)]
    public void FullAimLockAddsTwentyPercentOnlyToAutoAimWeapons(bool autoAim, int expectedDamage)
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_homing", ("RPGCLASS", "summon"), ("ITEMTYPE", "0"),
                ("FLAGS", autoAim ? "autoaim" : ""), ("DAMAGE", "100"), ("SPAWN", "shot")),
        ], ("WEAPON_HOMING", ""));
        world.Files.AddXmd(@"XMD:players\aim", CombatTests.Model([
            CombatTests.Box(new Vector3(0, 0, 40), new Vector3(5, 5, 40), 0)], []));
        var target = world.Create(TestWorld.Node("target", ("CLASSNAME", "Character"), ("ORIGIN", "80,0,1"),
            ("MODEL", @"players\aim"),
            ("PHYS_WIDTH", "13"), ("PHYS_HEIGHT", "40"), ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1")));
        for (var tick = 0; tick < 45; tick++) Send(world, player, ControlButtons.None);
        Assert.Equal(target, character.State.AimTarget);
        Assert.Equal(autoAim ? 2 : 0, character.State.AimLock);

        Press(world, player);

        var shot = Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(expectedDamage, shot.Damage.Amount);
        Assert.Equal(world.Reference(target), shot.Passport!.Target);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void ProjectileAutoAimNeedsBothTheGamePolicyAndThePassportWeaponFlag(bool enabled, bool weaponFlag, bool corrected)
    {
        var (world, player, character, target) = AutoAimScene(weaponFlag);
        var game = Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]);
        Assert.False(game.AutoAimEnabled);
        game.AutoAimEnabled = enabled;
        Send(world, player, ControlButtons.None);

        var shot = AutoAimShot(world, character);

        var aimOrigin = world.WorldMatrix(character.Index).Translation + character.State.CameraStandHead;
        var direction = corrected ? Vector3.Normalize(world.WorldMatrix(target.Index).Translation + new Vector3(0, 12, 36) - aimOrigin) : Vector3.UnitX;
        Assert.InRange(Vector3.Distance(direction * 10, shot.Core.Velocity), 0, 1e-4f);
        Assert.InRange(Vector3.Distance(corrected ? aimOrigin : aimOrigin + new Vector3(30, 0, 0), shot.Core.Position), 0, 1e-4f);
        Assert.Equal(target.Index, character.State.AimTarget);
        Assert.Equal(player.Object, character.Index);
    }

    [Theory]
    [InlineData("1", false)]
    [InlineData("2", false)]
    [InlineData("0.5", true)]
    [InlineData("1, pierce=0.25", true)]
    public void ProjectileAutoAimKeepsAnEquallyOrMoreVulnerableManuallyAimedBodyPart(string manualFactor, bool corrected)
    {
        var (world, player, character, target) = AutoAimScene(true, manualFactor);
        Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]).AutoAimEnabled = true;
        Send(world, player, ControlButtons.None);

        var shot = AutoAimShot(world, character);

        Assert.Equal(corrected, shot.Core.Velocity.Y > 0.01f);
        Assert.Equal(target.Index, character.State.AimTarget);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProjectileAutoAimDoesNotShootThroughAnObstacleToTheTorso(bool characterObstacle)
    {
        var (world, player, character, _) = AutoAimScene(true);
        Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]).AutoAimEnabled = true;
        Send(world, player, ControlButtons.None);
        var obstacle = TestWorld.Node("obstacle", ("CLASSNAME", characterObstacle ? "Character" : "Probe"),
            ("ORIGIN", "40,6,51"), ("PHYSPRIM0", "BOX,2,2,6,0,0,0,,PHYSMODEL,0"));
        if (characterObstacle)
        {
            world.Files.AddXmd(@"XMD:players\obstacle", CombatTests.Model([
                CombatTests.Box(Vector3.Zero, new Vector3(2, 2, 6), 0)], []));
            obstacle.SetValue("MODEL", @"players\obstacle");
            obstacle.SetValue("AI_ACTIVATED", "1");
        }
        world.Create(obstacle);

        Assert.InRange(Vector3.Distance(new Vector3(10, 0, 0), AutoAimShot(world, character).Core.Velocity), 0, 1e-4f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProjectileAutoAimDoesNotUseADestroyedTargetsReusedSlot(bool reuse)
    {
        var (world, player, character, target) = AutoAimScene(true);
        Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]).AutoAimEnabled = true;
        Send(world, player, ControlButtons.None);
        world.Destroy(target.Index);
        if (reuse)
        {
            var replacement = world.Create(TestWorld.Node("replacement", ("CLASSNAME", "Character"),
                ("ORIGIN", "80,0,1"), ("MODEL", @"players\autoaim"), ("AI_ACTIVATED", "1"),
                ("PHYS_WIDTH", "13"), ("PHYS_HEIGHT", "80"), ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"),
                ("PROTECTION_FACTOR_SKIN", "0, all=0"), ("DAMAGE_FACTOR_LEGS", "0.5")));
            Assert.Equal(target.Index, replacement);
        }

        Assert.InRange(Vector3.Distance(new Vector3(10, 0, 0), AutoAimShot(world, character).Core.Velocity), 0, 1e-4f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProjectileAutoAimDoesNotApplyToANpcOrAServerOnlyPlayer(bool bot)
    {
        var (world, _, character, _) = AutoAimScene(true);
        Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]).AutoAimEnabled = true;
        var owner = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("npc", ("CLASSNAME", "Character"),
            ("ORIGIN", "0,0,1"), ("AI_ACTIVATED", "1")))]);
        if (bot) world.SetPlayerObject(1, owner.Index);
        var matrix = Matrix4x4.CreateRotationZ(0.4f);
        matrix.Translation = new Vector3(30, 0, 64);
        var shot = Assert.IsType<ProjectileObject>(world[world.Create(TestWorld.Node("shot", ("CLASSNAME", "Projectile"),
            ("VELOCITY", "10")), matrix, owner.Index, data: new EffectPassport { Weapon = character.Rpg.Inventories[0].Equipped })]);

        Assert.Equal(matrix.Translation, shot.Core.Position);
        Assert.InRange(Vector3.Distance(Vector3.TransformNormal(new Vector3(10, 0, 0), matrix), shot.Core.Velocity), 0, 1e-4f);
    }

    [Fact]
    public void ProjectileAutoAimRunsThroughTheRealWeaponControlAndPassport()
    {
        var (world, player, character, target) = AutoAimScene(true);
        Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]).AutoAimEnabled = true;

        Press(world, player);

        var shot = Assert.Single(world.Objects.OfType<ProjectileObject>());
        var origin = world.WorldMatrix(character.Index).Translation + character.State.CameraStandHead;
        var direction = Vector3.Normalize(world.WorldMatrix(target.Index).Translation + new Vector3(0, 12, 36) - origin);
        Assert.InRange(Vector3.Distance(direction, Vector3.Normalize(shot.Core.Velocity)), 0, 1e-4f);
        Assert.Same(character.Rpg.Inventories[0].Equipped, shot.Passport!.Weapon);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProjectileAutoAimChangesTheFrameBeforeTheMuzzlePositionOrRenderOffset(bool trueOffset)
    {
        var (world, player, character, target) = AutoAimScene(true);
        Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]).AutoAimEnabled = true;
        Send(world, player, ControlButtons.None);
        world.Files.AddXmd(@"XMD:players\muzzle", CombatTests.Model([], [Vector3.Zero]));
        world.Files.AddXmd(@"XMD:weapons\muzzle", CombatTests.Model([], [Vector3.Zero, Vector3.Zero, new Vector3(5, -5, 15)]));
        ServerWorld.EvalKey(character, new RegistryNode("MODEL", @"players\muzzle"));
        var muzzleWeapon = Assert.IsAssignableFrom<RpgItem>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("muzzle", ("RPGCLASS", "summon"), ("MODEL", @"weapons\muzzle"),
                ("ATTACHROTTRACK", "0"), ("ATTACHPOINT", "0")),
        ])).Create("muzzle"));
        var bodyOrigin = world.WorldMatrix(character.Index).Translation;
        var aimOrigin = bodyOrigin + character.State.CameraStandHead;
        var shot = Assert.IsType<ProjectileObject>(world[world.Create(TestWorld.Node("shot", ("CLASSNAME", "Projectile"),
            ("VELOCITY", "10"), ("FLAGS", trueOffset ? "TRUEOFFSET" : "")),
            Matrix4x4.CreateTranslation(aimOrigin + new Vector3(30, 0, 0)), character.Index,
            data: new EffectPassport { Weapon = character.Rpg.Inventories[0].Equipped, MuzzleWeapon = muzzleWeapon,
                WeaponDamageType = DamageType.Pierce })]);

        var direction = Vector3.Normalize(world.WorldMatrix(target.Index).Translation + new Vector3(0, 12, 36) - aimOrigin);
        Assert.InRange(Vector3.Distance(direction * 10, shot.Core.Velocity), 0, 1e-4f);
        Assert.InRange(Vector3.Distance(trueOffset ? bodyOrigin + new Vector3(5, -5, 15) : aimOrigin, shot.Core.Position), 0, 1e-4f);
        Assert.Equal(trueOffset ? 0x00404040 : 0x0C423D27, shot.Core.Data6);
    }

    [Fact]
    public void BombConsumesItsOwnStackWithoutLinkedAmmunition()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_bomb", ("RPGCLASS", "thresholdsummon"), ("ITEMTYPE", "0"),
                ("FLAGS", "needammo+consume"), ("LINKEDITEMTYPES", "0x101"), ("NUMITEMS", "1"), ("SPAWN", "shot")),
        ], ("WEAPON_BOMB", ""));

        Press(world, player);
        Press(world, player);

        Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(0, character.Rpg.Inventories[0].Equipped!.NumItems);
    }

    [Fact]
    public void RepeatedSummonPressesDoNotPostponePendingProjectile()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_summon", ("RPGCLASS", "summon"), ("ITEMTYPE", "0"),
                ("SPAWN", "shot"), ("SUMMONDELAY", "0.5"), ("RELOADTIME", "1")),
        ], ("WEAPON_SUMMON", ""));
        Send(world, player, ControlButtons.None);
        for (var tick = 0; tick < 20 && character.Rpg.Attribute("wait").Current > 0; tick++) { Send(world, player, ControlButtons.None); }
        Assert.Equal(0, character.Rpg.Attribute("wait").Current);
        for (var tick = 0; tick < 10; tick++)
        {
            Send(world, player, tick % 3 == 0 ? ControlButtons.Attack : ControlButtons.None);
            Assert.Empty(world.Objects.OfType<ProjectileObject>());
        }
        for (var tick = 0; tick < 3; tick++) { Send(world, player, ControlButtons.None); }
        Assert.Single(world.Objects.OfType<ProjectileObject>());
    }
    [Fact]
    public void OrdinarySummonKeepsTemplateSpeedAndDoesNotCreatePrecachedSpawnEffect()
    {
        var (world, player, _) = Harness([
            TestWorld.Node("weapon_summon", ("RPGCLASS", "summon"), ("ITEMTYPE", "0"),
                ("SPAWN", "shot"), ("SPAWNEFFECT", "shot")),
        ], ("WEAPON_SUMMON", ""));

        Press(world, player);

        var shot = Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.InRange(shot.Core.Velocity.Length(), 10, 19.999f);
        Assert.Equal(0, shot.Passport!.SpeedMode);
    }

    [Fact]
    public void MagazineLoadsFiresAndRefillsWithoutLosingAmmo()
    {
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("bolts", ("RPGCLASS", "ammo"), ("NUMITEMS", "5"), ("MAXITEMS", "10"),
                ("SPAWN", "shot")),
        ]));
        var ammo = Assert.IsType<RpgAmmo>(factory.Create("bolts"));

        Assert.True(ammo.Load(3));
        Assert.Equal(3, ammo.Loaded);
        Assert.Equal(2, ammo.NumItems);
        Assert.True(ammo.Fire());
        ammo.Refill();

        Assert.Equal(0, ammo.Loaded);
        Assert.Equal(4, ammo.NumItems);
    }

    [Fact]
    public void SummonUsesTheLinkedAmmoTemplateAndMagazine()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_crossbow", ("RPGCLASS", "summon"), ("ITEMTYPE", "0"),
                ("FLAGS", "needammo"), ("LINKEDITEMTYPES", "0x110"), ("MAGAZINESIZE", "2")),
            TestWorld.Node("ammo_bolts", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x110"),
                ("NUMITEMS", "3"), ("SPAWN", "shot")),
        ], ("WEAPON_CROSSBOW", ""), ("ITEM0", "ammo_bolts"));

        Press(world, player);

        var ammo = Assert.Single(character.Rpg.Inventories[1].Items.OfType<RpgAmmo>());
        Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(1, ammo.Loaded);
        Assert.Equal(1, ammo.NumItems);
    }

    [Fact]
    public void ThresholdSummonChoosesShortAndLongVelocityFractions()
    {
        var (world, player, _) = Harness([
            TestWorld.Node("weapon_bomb", ("RPGCLASS", "thresholdsummon"), ("ITEMTYPE", "0"),
                ("SPAWN", "shot"), ("LONGTHROWTHRESHOLD", "0.1")),
        ], ("WEAPON_BOMB", ""));

        Hold(world, player, 1);
        Assert.Single(world.Objects.OfType<ProjectileObject>());
        Hold(world, player, 3);

        var velocities = world.Objects.OfType<ProjectileObject>().Select(projectile => projectile.Core.Velocity.Length()).ToArray();
        Assert.Equal(2, velocities.Length);
        Assert.Equal(10, velocities[0], 3);
        Assert.Equal(20, velocities[1], 3);
    }

    [Fact]
    public void StaffAttackSpendsManaAndRefusesTheNextUnaffordableShot()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_staff", ("RPGCLASS", "stafffire"), ("ITEMTYPE", "0"),
                ("ATTACK", "shot"), ("ATTACK_MANACOST", "60")),
        ], ("WEAPON_STAFF", ""));

        Press(world, player);
        Press(world, player);

        Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(40, character.Rpg.Attribute("mana").Current);
        Assert.Equal(40, character.State.Mana);
    }

    [Fact]
    public void BowAutomaticallyLoadsTheFirstArrowAndAddsOnePerSecondaryPress()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0"),
                ("BURST_FLAGS", "needammo"), ("LINKEDITEMTYPES", "0x120"), ("MAXLOADEDARROWS", "3"),
                ("YOFFSET", "0"), ("QUICKSHOT_VELOCITYFRACTION", "0.3")),
            TestWorld.Node("arrows", ("RPGCLASS", "burstammo"), ("ITEMTYPE", "0x120"),
                ("NUMITEMS", "5"), ("SPAWN", "shot"), ("MODEL", @"weapons\arrow"), ("FLAGS", "noviewmodel")),
        ], ("WEAPON_BOW", ""), ("ITEM0", "arrows"));
        var ammo = Assert.Single(character.Rpg.Inventories[1].Items.OfType<RpgAmmo>());

        Send(world, player, ControlButtons.Attack2);
        Send(world, player, ControlButtons.Attack2);
        Assert.Equal(2, ammo.Loaded);
        Assert.Equal(2, character.State.LoadedArrowCount);
        Send(world, player, ControlButtons.None);
        Send(world, player, ControlButtons.Attack2);
        Send(world, player, ControlButtons.None);
        Assert.Equal(3, ammo.Loaded);
        Assert.Equal(3, character.State.LoadedArrowCount);

        Press(world, player);

        Assert.Equal(3, world.Objects.OfType<ProjectileObject>().Count());
        Assert.Equal(1, ammo.Loaded);
        Assert.Equal(1, character.State.LoadedArrowCount);
        Assert.Equal(1, ammo.NumItems);
    }

    [Fact]
    public void BowModeReadsTheDataPrefixesAndSwitchesBackToBurst()
    {
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("weapon_test_bow", ("RPGCLASS", "bow"), ("BURST_DAMAGE", "50, pierce"),
                ("SNIPER_DAMAGE", "70, sniper"), ("BURST_RELOADTIME", "0.2"),
                ("SNIPER_RELOADTIME", "1"), ("SUBCHARGEANIMSTART", "0.66")),
        ]));
        var bow = Assert.IsType<RpgWeapon>(factory.Create("weapon_test_bow"));
        Assert.Equal(50, bow.Damage);
        Assert.Equal(13, bow.ChargeStart);

        bow.UseBowMode(true);
        Assert.Equal(70, bow.Damage);
        Assert.Equal(DamageType.Sniper, bow.DamageType);
        Assert.Equal(20, bow.ReloadTime);

        bow.UseBowMode(false);
        Assert.Equal(50, bow.Damage);
        Assert.Equal(4, bow.ReloadTime);
    }

    [Fact]
    public void SummoningStaffShortPressAttacksButLongHoldBeforeAWallFails()
    {
        var (world, player, _) = Harness([
            TestWorld.Node("weapon_staff", ("RPGCLASS", "staffsummon"), ("ITEMTYPE", "0"),
                ("ATTACK", "shot"), ("SUMMON", "Character"), ("SUMMON_THRESHOLD", "0.1"),
                ("SUMMON_MINRANGE", "200"), ("SUMMON_MAXRANGE", "400"), ("SUMMONFAIL", "Ext_Model")),
        ], ("WEAPON_STAFF", ""));

        Press(world, player);
        Assert.Single(world.Objects.OfType<ProjectileObject>());

        Hold(world, player, 3);

        Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Single(world.Objects, obj => obj.GetType() == typeof(ExtModelObject));
        Assert.Single(world.Objects.OfType<CharacterObject>());
    }

    [Fact]
    public void StaffAttackUsesSecondarySkillAndItsOwnDamageKeys()
    {
        var (world, player, _) = Harness([
            TestWorld.Node("weapon_staff", ("RPGCLASS", "stafffire"), ("ITEMTYPE", "0"),
                ("ATTACK", "shot"), ("ATTACK_DAMAGE", "20, fire"), ("SKILL", "magic")),
            TestWorld.Node("staff_secondary", ("RPGCLASS", "staffsecondary"), ("ITEMTYPE", "0x109"),
                ("SKILL", "bomb")),
        ], ("WEAPON_STAFF", ""), ("ITEM0", "staff_secondary"), ("SKILL_BOMB", "0.5"), ("SKILL_MAGIC", "0.1"));

        Press(world, player);

        var shot = Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(10, shot.Damage.Amount);
        Assert.Equal(DamageType.Fire, shot.Damage.Type);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SphereRefreshUsesTheWeaponRadiusTypeSkillAndHitEffectWithoutAttack(bool separateDamageType)
    {
        var weapon = TestWorld.Node("weapon_sphere", ("RPGCLASS", "spheredamage"), ("ITEMTYPE", "0"),
            ("DAMAGE", separateDamageType ? "20" : "20, magic"), ("SKILL", "magic"), ("HITRADIUS", "48"),
            ("DAMAGE_EFFECT", "Ext_Model"));
        if (separateDamageType) weapon.SetValue("DAMAGETYPE", "magic");
        var (world, player, character) = Harness([weapon], ("WEAPON_SPHERE", ""), ("SKILL_MAGIC", "0.5"));
        world.Physics.PlaceAt(character.Index, new(0, 0, 80));
        var targetKeys = TestWorld.Node("target", ("CLASSNAME", "Character"), ("ORIGIN", "60.5,0,80"),
            ("PHYS_WIDTH", "13"), ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1"),
            ("PROTECTION_FACTOR_SKIN", "0, All=0"), ("DAMAGE_FACTOR_TORSO", "1, magic=2"));
        var attributes = TestWorld.Node("RPGOBJECT", ("ATTRIB_HEALTH", "100"), ("ATTRIB_MAXHEALTH", "100"));
        attributes.Value = "char";
        targetKeys.Add(attributes);
        var target = Assert.IsType<CharacterObject>(world[world.Create(targetKeys)]);

        Send(world, player, ControlButtons.None);

        Assert.Equal(80, target.State.Health);
        Assert.Equal(character.Index, Assert.Single(world.Objects.OfType<ExtModelObject>()).Owner);
    }

    [Theory]
    [InlineData(33, null, 0)] [InlineData(33, "0", 0)] [InlineData(33, "0.2", 0)]
    [InlineData(33, null, 10)] [InlineData(33, "0", 10)] [InlineData(33, "0.2", 10)]
    [InlineData(34, null, 0)] [InlineData(34, "0", 0)] [InlineData(34, "0.2", 0)]
    [InlineData(34, null, 10)] [InlineData(34, "0", 10)] [InlineData(34, "0.2", 10)]
    public void DirectAiItemImpulseAppliesOnceEvenBetweenTicksAndDuringWait(int code, string? duration, int wait)
    {
        var (world, _, npc) = Harness([
            TestWorld.Node("weapon_direct", ("RPGCLASS", "summon"), ("AI_TYPE", "RANGED_MAGICZAP"), ("ITEMTYPE", "0"), ("SPAWN", "shot")),
            TestWorld.Node("potion_direct", ("RPGCLASS", "potion"), ("ITEMTYPE", "0x100"), ("NUMITEMS", "3"), ("POTION_HEALTH", "10")),
        ], ("WEAPON_DIRECT", ""), ("ITEM0", "potion_direct"));
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiControl, 1));
        Reclave.Game.Server.AI.AiWorld.Of(world).ScriptOnly = true; world.Simulate();
        npc.Rpg.Attribute("health").Current = 50; npc.Rpg.Attribute("maxhealth").Current = 100;
        var potion = Assert.IsType<RpgPotion>(npc.Rpg.Inventories[1].Equipped);
        npc.Rpg.Attribute("wait").Current = wait;

        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, code, Data: duration));
        if (code == 34) { Assert.Equal(60, npc.Rpg.Attribute("health").Current); Assert.Equal(2, potion.NumItems); }
        for (var i = 0; i < 6; i++) { world.Simulate(); }

        if (code == 33) { Assert.Single(world.Objects.OfType<ProjectileObject>()); }
        else { Assert.Equal(60, npc.Rpg.Attribute("health").Current); Assert.Equal(2, potion.NumItems); }
        Assert.False(npc.Brain.ScriptBusy);
        Assert.Equal(ControlButtons.None, npc.State.Buttons & (ControlButtons.Attack | ControlButtons.Attack2));
    }

    [Theory]
    [InlineData("0")] [InlineData("0.2")]
    public void DirectAiBowImpulseReleasesThroughTheOrdinaryWeaponPipeline(string duration)
    {
        var (world, _, npc) = Harness([TestWorld.Node("weapon_direct", ("RPGCLASS", "bow"),
            ("AI_TYPE", "RANGED_BOW"), ("ITEMTYPE", "0"), ("SPAWN", "shot"), ("QUICKSHOT_RELEASETIME", "0.3"))], ("WEAPON_DIRECT", ""));
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiControl, 1));
        Reclave.Game.Server.AI.AiWorld.Of(world).ScriptOnly = true; world.Simulate();
        npc.Rpg.Attribute("wait").Current = 10;
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 33, Data: duration));
        for (var i = 0; i < 6; i++) { world.Simulate(); }
        Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.False(npc.Rpg.Inventories[0].Equipped!.Flags.HasFlag(RpgItemFlags.Activated));
    }

    [Theory]
    [InlineData("0")] [InlineData("0.1")]
    public void Script35OverridesCachedCharacterAimForAnArbitraryObjectAndDelayedShot(string delay)
    {
        var (world, _, npc) = Harness([TestWorld.Node("weapon_direct", ("RPGCLASS", "summon"),
            ("AI_TYPE", "RANGED_MAGICZAP"), ("ITEMTYPE", "0"), ("SPAWN", "shot"), ("SUMMONDELAY", delay))], ("WEAPON_DIRECT", ""));
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiControl, 1));
        Reclave.Game.Server.AI.AiWorld.Of(world).ScriptOnly = true; world.Simulate();
        var oldTarget = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("old", ("CLASSNAME", "Character"),
            ("ORIGIN", "60,0,1"), ("PHYS_NOGRAVITY", "1"), ("PHYS_GHOST", "1")))]);
        world.Create(TestWorld.Node("new", ("CLASSNAME", "Static"), ("TARGETNAME", "NEW"), ("ORIGIN", "0,60,71")));
        npc.Brain.Devices.BeginTick(); Assert.True(npc.Brain.Weapon!.Aim(oldTarget, true));
        for (var i = 0; i < 4; i++) { world.Simulate(); }
        var existing = world.Objects.OfType<ProjectileObject>().Select(o => world.Reference(o.Index)).ToHashSet();
        Assert.NotNull(npc.Brain.Weapon!.AimMatrix);
        npc.Rpg.Attribute("wait").Current = 0;

        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 35, Data: "NEW"));
        for (var i = 0; i < 3; i++) { world.Simulate(); }

        var shot = Assert.Single(world.Objects.OfType<ProjectileObject>(), o => !existing.Contains(world.Reference(o.Index)));
        var direction = Vector3.Normalize(shot.Core.Velocity);
        Assert.InRange(Math.Abs(direction.X), 0, 0.0001f); Assert.True(direction.Y > 0.6f);
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void Script35BeforeFirstAiRefreshUsesTheCurrentWeaponAndRequiresATarget(bool validTarget)
    {
        var (world, _, npc) = Harness([TestWorld.Node("weapon_direct", ("RPGCLASS", "summon"),
            ("AI_TYPE", "RANGED_MAGICZAP"), ("ITEMTYPE", "0"), ("SPAWN", "shot"))], ("WEAPON_DIRECT", ""));
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiControl, 1));
        Reclave.Game.Server.AI.AiWorld.Of(world).ScriptOnly = true;
        world.Create(TestWorld.Node("new", ("CLASSNAME", "Static"), ("TARGETNAME", "NEW"), ("ORIGIN", "0,60,71")));
        Assert.Null(npc.Brain.Weapon);
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 35, Data: validTarget ? "NEW" : "MISSING"));
        if (validTarget) { Assert.NotNull(npc.Brain.Weapon?.AimMatrix); }
        world.Simulate();
        if (validTarget)
        {
            var direction = Vector3.Normalize(Assert.Single(world.Objects.OfType<ProjectileObject>()).Core.Velocity);
            Assert.InRange(Math.Abs(direction.X), 0, 0.0001f); Assert.True(direction.Y > 0.6f);
        }
        else { Assert.Empty(world.Objects.OfType<ProjectileObject>()); }
    }

    private static (ServerWorld World, Player Player, CharacterObject Character) Harness(
        RegistryNode[] weapons, params (string Key, string Value)[] inventory)
        => Harness(weapons, [], inventory);

    private static (ServerWorld World, Player Player, CharacterObject Character) Harness(
        RegistryNode[] weapons, RegistryNode[] effects, params (string Key, string Value)[] inventory)
        => Harness(weapons, effects, 100, inventory);

    private static (ServerWorld World, Player Player, CharacterObject Character) Harness(
        RegistryNode[] weapons, RegistryNode[] effects, int radius, params (string Key, string Value)[] inventory)
    {
        var generic = TestWorld.Node("use_generic", ("RPGCLASS", "item"), ("ITEMTYPE", "0x10e"));
        var rpgTemplates = TemplateLibrary.FromNodes([generic, .. weapons]);
        var shot = TestWorld.Node("shot", ("CLASSNAME", "Projectile"), ("VELOCITY", "10-20"));
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "reclave-no-install"),
            TemplateLibrary.FromNodes([shot, .. effects]), rpgTemplates);
        files.AddWorld("Weapons.xw", TestBsp.Level(radius, 200, []));
        var world = new ServerWorld(TestWorld.ServerClasses(), files,
            new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign", Seed = 1 });
        world.ChangeWorld("Weapons", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        var keys = TestWorld.Node("character", ("CLASSNAME", "Character"), ("ORIGIN", "0,0,1"),
            ("PHYS_WIDTH", "13"), ("AI_ACTIVATED", "1"));
        var rpg = TestWorld.Node("RPGOBJECT", [("ATTRIB_WAIT", "0"), ("ATTRIB_MANA", "100"),
            ("ATTRIB_MAXMANA", "100"), .. inventory]);
        rpg.Value = "char";
        keys.Add(rpg);
        var player = world.AddPlayer(0);
        var character = Assert.IsType<CharacterObject>(world[world.Create(keys, parameters: [player.Slot])]);
        world.SetPlayerObject(player.Slot, character.Index);
        var idle = ControlRecord.Buttons(ControlButtons.None);
        idle.Time = 1;
        player.Receive(idle);
        return (world, player, character);
    }

    [Theory]
    [InlineData("autoaim")]
    [InlineData("aiming")]
    [InlineData("")]
    public void AimSelectionPrefersAStrongOffAxisTargetOverANearLooseTarget(string flags)
    {
        var (world, player, character) = AimScene(flags);
        AimCandidate(world, character, 30, 25);
        var exact = AimCandidate(world, character, 80, 2);

        Send(world, player, ControlButtons.None);

        Assert.Equal(exact.Index, character.State.AimTarget);
        Assert.Equal(exact.Index, world.Send(character.Index, new ObjectMessage(GameMessages.AimTarget)));
        Assert.Equal(0, character.State.AimFlags & 6);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AimSelectionSkipsANearAllyForTheEnemyBehindIt(bool ally)
    {
        // decisions.md 56: the auto-aim and the staff's homing fallback (0x1043) never lock on an ally.
        var (world, player, character) = AimScene();
        world.Send(character.Index, new ObjectMessage(GameMessages.SetTeam, 0));
        var near = AimCandidate(world, character, 40, -3, ("TEAM", ally ? "0" : "7"));
        var enemy = AimCandidate(world, character, 80, 8, ("TEAM", "7"));

        Send(world, player, ControlButtons.None);

        var expected = ally ? enemy.Index : near.Index;
        Assert.Equal(expected, character.State.AimTarget);
        Assert.Equal(expected, world.Send(character.Index, new ObjectMessage(GameMessages.AimTarget)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AimSelectionUsesDistanceForStrongTargetsAndScoreForLooseTargets(bool strong)
    {
        var (world, player, character) = AimScene();
        var far = AimCandidate(world, character, 80, strong ? 10 : 30);
        var near = AimCandidate(world, character, 40, strong ? -10 : -25);
        Send(world, player, ControlButtons.None);
        Assert.Equal(near.Index, character.State.AimTarget);
        world.Destroy(near.Index);
        Send(world, player, ControlButtons.None);
        Assert.Equal(far.Index, character.State.AimTarget);
        Assert.Equal(0, character.State.AimLock);
    }

    [Theory]
    [InlineData(-20, 0, false)]
    [InlineData(0.5f, 0, false)]
    [InlineData(80, 130, false)]
    [InlineData(80, 74, true)]
    [InlineData(30, 25, true)]
    public void AimSelectionRejectsBehindTooCloseAndOutsideTheAccuracyCone(float x, float y, bool selected)
    {
        var (world, player, character) = AimScene();
        var target = AimCandidate(world, character, x, y);
        Send(world, player, ControlButtons.None);
        Assert.Equal(selected ? target.Index : -1, character.State.AimTarget);
        if (selected) Assert.InRange(character.State.AimRange, (ushort)((x - 2) * 1.5f), (ushort)(x * 1.5f));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AimRangeUsesBothTheWeaponAndTheTargetAndKeepsFiveUnitsOfHysteresis(bool targetRange)
    {
        var (world, player, character) = AimScene(range: targetRange ? 100 : 80);
        var target = AimCandidate(world, character, 76, 0,
            ("MAXTARGETINGDISTANCE", targetRange ? "80" : "100"));
        Send(world, player, ControlButtons.None);
        Assert.Equal(-1, character.State.AimTarget);
        WorldPlace(74);
        Send(world, player, ControlButtons.None);
        Assert.Equal(target.Index, character.State.AimTarget);
        WorldPlace(84);
        Send(world, player, ControlButtons.None);
        Assert.Equal(target.Index, character.State.AimTarget);
        WorldPlace(86);
        Send(world, player, ControlButtons.None);
        Assert.Equal(-1, character.State.AimTarget);
        Assert.Equal(0, character.State.AimLock);

        void WorldPlace(float x) => world.Physics.PlaceAt(target.Index,
            new Vector3(x, 0, world.WorldMatrix(target.Index).Translation.Z));
    }

    [Fact]
    public void AimSelectionChecksVisibilityBeforeAcceptingTheBetterCandidate()
    {
        var (world, player, character) = AimScene();
        var hidden = AimCandidate(world, character, 40, 0);
        var visible = AimCandidate(world, character, 80, 15);
        world.Create(TestWorld.Node("wall", ("CLASSNAME", "Probe"), ("ORIGIN", "20,0,65"),
            ("PHYSPRIM0", "BOX,2,2,20,0,0,0,,PHYSMODEL,0")));
        Send(world, player, ControlButtons.None);
        Assert.NotEqual(hidden.Index, character.State.AimTarget);
        Assert.Equal(visible.Index, character.State.AimTarget);
        Assert.Equal(0, character.State.AimHitCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(80)]
    public void AimRadiusShrinksWithSpeedButItsDivisorStaysBetweenOneAndTen(float speed)
    {
        var (world, player, character) = AimScene();
        var target = AimCandidate(world, character, 80, 0);
        ServerWorld.EvalKey(character, new RegistryNode("PHYS_NOGRAVITY", "1"));
        character.Core.Velocity = new Vector3(0, 0, speed);
        var bounds = world.Physics.Bounds(target.Index);
        Send(world, player, ControlButtons.None);
        Assert.Equal(target.Index, character.State.AimTarget);
        Assert.Equal((bounds.Max - bounds.Min).Length() * 0.25f / Math.Clamp(character.Core.Velocity.Length() * 0.25f, 1, 10),
            character.State.AimRadius, 5);
    }

    [Theory]
    [InlineData(false, false, 0, 255)]
    [InlineData(false, true, 0, 6)]
    [InlineData(true, false, 2, 255)]
    [InlineData(true, true, 4, 6)]
    public void AimAccuracyAndPrecisionSeparateTheGamePolicyFromTheWeaponFlag(bool enabled, bool autoAim,
        byte flags, byte precision)
    {
        var (world, player, character) = AimScene(autoAim ? "autoaim" : "aiming");
        var target = AimCandidate(world, character, 80, 0);
        Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]).AutoAimEnabled = enabled;
        Send(world, player, ControlButtons.None);
        Assert.Equal(target.Index, character.State.AimTarget);
        Assert.Equal(0, character.State.AimLock);
        Send(world, player, ControlButtons.None);
        Assert.Equal(flags, character.State.AimFlags & 6);
        Assert.Equal(precision, character.State.AimPrecision);
        Assert.Equal(autoAim ? 0.05f : 0, character.State.AimLock);
        Assert.Equal(0x82, character.State.AimHitCode);
        Assert.Equal(120, character.State.AimRange);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    public void LooseAimHasFullPrecisionAndTheUnnamedFlagSuppressesNearAssistance(bool suppressed, byte flags)
    {
        var (world, player, character) = AimScene();
        AimCandidate(world, character, 80, 30, ("FLAGS", suppressed ? "512" : "0"));
        Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]).AutoAimEnabled = true;
        Send(world, player, ControlButtons.None);
        Send(world, player, ControlButtons.None);
        Assert.True(character.State.AimTarget >= 0);
        Assert.Equal(flags, character.State.AimFlags & 6);
        Assert.Equal(255, character.State.AimPrecision);
        Assert.Equal(0.05f, character.State.AimLock);
        Assert.Equal(suppressed, character.State.AimRadius == 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AimLockRestartsWhenTheTargetChangesOrItsSlotIsReused(bool reuse)
    {
        var (world, player, character) = AimScene();
        var target = AimCandidate(world, character, 80, 0);
        for (var i = 0; i < 45; i++) Send(world, player, ControlButtons.None);
        Assert.Equal(2, character.State.AimLock);
        Assert.Equal(255, character.State.AimPrecision);
        if (reuse) world.Destroy(target.Index);
        var replacement = AimCandidate(world, character, reuse ? 80 : 60, 0);
        if (reuse) Assert.Equal(target.Index, replacement.Index);
        Send(world, player, ControlButtons.None);
        Assert.Equal(replacement.Index, character.State.AimTarget);
        Assert.Equal(0, character.State.AimLock);
        Assert.Equal(0, character.State.AimPrecision);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeadOrNoclipPlayersDoNotKeepAimFlagsOrTargets(bool dead)
    {
        var (world, player, character) = AimScene();
        AimCandidate(world, character, 80, 0);
        Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]).AutoAimEnabled = true;
        Send(world, player, ControlButtons.None);
        Assert.Equal(4, character.State.AimFlags & 6);
        character.Core.Flags |= dead ? CharacterFlags.Dead : CharacterFlags.Noclip;
        Send(world, player, ControlButtons.None);
        Assert.Equal(-1, character.State.AimTarget);
        Assert.Equal(0, character.State.AimLock);
        Assert.Equal(0, character.State.AimFlags);
        Assert.Equal(0, character.State.AimHitCode);
        Assert.Equal(0, character.State.AimRadius);
    }

    [Fact]
    public void AimStateBelongsOnlyToTheOwnerAndSurvivesItsWireRoundTrip()
    {
        var (world, player, character) = AimScene();
        AimCandidate(world, character, 80, 0);
        Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]).AutoAimEnabled = true;
        Send(world, player, ControlButtons.None);
        Send(world, player, ControlButtons.None);
        var owner = character.StateFor(ObjectFlags.HighPrecision);
        var other = character.StateFor(ObjectFlags.None);
        Assert.Equal(character.State, owner);
        Assert.Equal(-1, other.AimTarget);
        Assert.Equal(0, other.AimFlags);
        Assert.Equal(0, other.AimPrecision);
        Assert.Equal(0, other.AimLock);
        Assert.Equal(0, other.AimHitCode);
        Assert.Equal(0, other.AimRadius);
        Assert.Equal(0, other.AimRange);
        var writer = new NetWriter(1024);
        var copy = CharacterState.Default;
        Assert.True(CharacterState.WriteDelta(ref writer, in owner, in copy));
        var reader = new NetReader(writer.Written);
        CharacterState.ReadDelta(ref reader, ref copy);
        Assert.Equal(owner, copy);
    }

    [Fact]
    public void ALooseTargetDoesNotRedirectAProjectileEvenWhenTheTorsoIsVisible()
    {
        var (world, player, character, target) = AutoAimScene(true);
        Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]).AutoAimEnabled = true;
        var position = world.WorldMatrix(target.Index).Translation;
        world.Physics.PlaceAt(target.Index, position + new Vector3(0, 85, 0));
        Send(world, player, ControlButtons.None);
        Assert.Equal(target.Index, character.State.AimTarget);
        Assert.Equal(2, character.State.AimFlags & 6);
        Assert.Equal(255, character.State.AimPrecision);
        Assert.InRange(Vector3.Distance(new Vector3(10, 0, 0), AutoAimShot(world, character).Core.Velocity), 0, 1e-4f);
    }

    [Fact]
    public void AStrongLargeTargetIsNotLimitedByTheHundredUnitLooseMissThreshold()
    {
        var (world, player, character) = AimScene(range: 1000);
        var target = AimCandidate(world, character, 500, 205, ("PHYS_WIDTH", "200"));
        Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]).AutoAimEnabled = true;
        Send(world, player, ControlButtons.None);
        Assert.Equal(target.Index, character.State.AimTarget);
        Assert.Equal(4, character.State.AimFlags & 6);
        Assert.True(character.State.AimRadius > 100);
    }

    [Theory]
    [InlineData("70", 0)]
    [InlineData("80", 0x82)]
    public void ManualAimHitCodeUsesTheTraceFractionAndTheTargetsMaximumRange(string range, byte hitCode)
    {
        var (world, player, character) = AimScene();
        AimCandidate(world, character, 80, 0, ("MAXTARGETINGDISTANCE", range));
        Send(world, player, ControlButtons.None);
        Assert.Equal(-1, character.State.AimTarget);
        Assert.Equal(hitCode, character.State.AimHitCode);
    }

    [Theory]
    [InlineData("FLAGS", "waitspawn")]
    [InlineData("FLAGS", "spawndead")]
    public void AimSelectionSkipsAbsentAndDeadCandidates(string key, string value)
    {
        var (world, player, character) = AimScene();
        AimCandidate(world, character, 40, 0, (key, value));
        Send(world, player, ControlButtons.None);
        Assert.Equal(-1, character.State.AimTarget);
        Assert.Equal(0, character.State.AimLock);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AimStateIsReplicatedToTheOwnerWithoutLeakingToTheOtherClient(bool udp)
    {
        using var harness = new Harness(2, level: [], udp: udp);
        harness.Load();
        var player = harness.World.Players.First(player => player is { Client: >= 0 })!;
        var character = Assert.IsType<CharacterObject>(harness.World[harness.World.Create(TestWorld.Node("owner",
            ("CLASSNAME", "Character"), ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1")),
            parameters: [player.Slot])]);
        harness.World.SetPlayerObject(player.Slot, character.Index);
        player.SetFlagsOf(character.Index, GameObject.OwnFlags);
        character.NextRefreshTick = int.MaxValue;
        character.State.AimTarget = 123;
        character.State.AimLock = 1.25f;
        character.State.AimPrecision = 159;
        character.State.AimFlags = 4;
        character.State.AimHitCode = 0x82;
        character.State.AimRadius = 19.5f;
        character.State.AimRange = 654;
        for (var i = 0; i < 30; i++)
        {
            harness.Frame();
            if (udp) Thread.Sleep(1);
        }

        for (var i = 0; i < 2; i++)
        {
            var copy = Assert.IsType<ClientObject>(harness.Clients[i].World[character.Index]);
            var state = System.Runtime.InteropServices.MemoryMarshal.Read<CharacterState>(copy.State);
            var own = harness.Clients[i].World.PlayerObject == character.Index;
            Assert.Equal(character.StateFor(own ? ObjectFlags.HighPrecision : ObjectFlags.None), state);
        }
    }

    private static (ServerWorld World, Player Player, CharacterObject Character) AimScene(string flags = "autoaim", float range = 100)
        => Harness([TestWorld.Node("weapon_aim", ("RPGCLASS", "summon"), ("ITEMTYPE", "0"),
            ("FLAGS", flags), ("RANGE", range.ToString(CultureInfo.InvariantCulture)))], [], 1000, ("WEAPON_AIM", ""));

    private static CharacterObject AimCandidate(ServerWorld world, CharacterObject owner, float x, float y,
        params (string Key, string Value)[] keys)
    {
        world.Files.AddXmd(@"XMD:players\cone", CombatTests.Model([
            CombatTests.Box(new Vector3(0, 0, 8), new Vector3(4, 4, 8), 2)], []));
        var z = world.WorldMatrix(owner.Index).Translation.Z + owner.State.CameraStandHead.Z - 13;
        var target = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("target", [("CLASSNAME", "Character"),
            ("ORIGIN", string.Create(CultureInfo.InvariantCulture, $"{x},{y},{z}")), ("MODEL", @"players\cone"),
            ("PHYS_WIDTH", "4"), ("PHYS_HEIGHT", "8"), ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"),
            ("AI_ACTIVATED", "1"), .. keys]))]);
        world.Physics.PlaceAt(target.Index, new Vector3(x, y, z));
        return target;
    }

    private static (ServerWorld World, Player Player, CharacterObject Character, CharacterObject Target) AutoAimScene(
        bool weaponFlag, string manualFactor = "0.5")
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_autoaim", ("RPGCLASS", "summon"), ("ITEMTYPE", "0"),
                ("FLAGS", weaponFlag ? "autoaim" : ""), ("DAMAGE", "0, pierce"), ("SPAWN", "shot")),
        ], ("WEAPON_AUTOAIM", ""));
        world.Files.AddXmd(@"XMD:players\autoaim", CombatTests.Model([
            CombatTests.Box(new Vector3(0, 0, 64), new Vector3(5, 3, 8), 2),
            CombatTests.Box(new Vector3(0, 12, 36), new Vector3(6, 3, 6), 0) with { Node = 8 },
        ], [], torsoCenter: new Vector3(0, 12, 36)));
        var target = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("target", ("CLASSNAME", "Character"),
            ("ORIGIN", "80,0,1"), ("MODEL", @"players\autoaim"), ("PHYS_WIDTH", "13"), ("PHYS_HEIGHT", "80"),
            ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1"),
            ("PROTECTION_FACTOR_SKIN", "0, all=0"), ("DAMAGE_FACTOR_LEGS", manualFactor)))]);
        Send(world, player, ControlButtons.None);
        Assert.Equal(target.Index, character.State.AimTarget);
        return (world, player, character, target);
    }

    private static ProjectileObject AutoAimShot(ServerWorld world, CharacterObject character)
    {
        var origin = world.WorldMatrix(character.Index).Translation + character.State.CameraStandHead + new Vector3(30, 0, 0);
        return Assert.IsType<ProjectileObject>(world[world.Create(TestWorld.Node("shot", ("CLASSNAME", "Projectile"),
            ("VELOCITY", "10")), Matrix4x4.CreateTranslation(origin), character.Index,
            data: new EffectPassport { Weapon = character.Rpg.Inventories[0].Equipped, WeaponDamageType = DamageType.Pierce })]);
    }

    [Fact]
    public void PassivePlayerKeepsChosenAmmoAndCapturedPlayerUsesAiPriority()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0"),
                ("AI_TYPE", "RANGED_BOW"), ("LINKEDITEMTYPES", "0x120,0x121")),
            TestWorld.Node("ordinary", ("RPGCLASS", "burstammo"), ("ITEMTYPE", "0x120"),
                ("AI_TYPE", "AMMO_BURST"), ("NUMITEMS", "4")),
            TestWorld.Node("sniper", ("RPGCLASS", "sniperammo"), ("ITEMTYPE", "0x121"),
                ("AI_TYPE", "AMMO_SNIPER"), ("NUMITEMS", "4")),
        ], ("WEAPON_BOW", ""), ("ITEM0", "ordinary"), ("ITEM1", "sniper"));
        Assert.True(character.UsesClientControlFrames);
        character.Rpg.Select(1, 0x120, forced: true);
        Assert.Equal("ordinary", character.Rpg.Inventories[1].Selected!.Name);
        for (var tick = 0; tick < 12; tick++) Send(world, player, ControlButtons.None);
        Assert.Equal("ordinary", character.Rpg.Inventories[1].Equipped!.Name);

        world.Send(character.Index, new ObjectMessage(GameMessages.AiControl, 1));
        for (var tick = 0; tick < 12; tick++) Send(world, player, ControlButtons.None);
        Assert.Equal("sniper", character.Rpg.Inventories[1].Equipped!.Name);

        world.Send(character.Index, new ObjectMessage(GameMessages.AiControl, 0));
        character.Rpg.Select(1, 0x120, forced: true);
        Assert.Equal("ordinary", character.Rpg.Inventories[1].Selected!.Name);
        for (var tick = 0; tick < 12; tick++) Send(world, player, ControlButtons.None);
        Assert.Equal("ordinary", character.Rpg.Inventories[1].Equipped!.Name);
    }

    private static void Press(ServerWorld world, Player player) => Hold(world, player, 1);

    private static void Hold(ServerWorld world, Player player, int ticks)
    {
        for (var i = 0; i < ticks; i++)
        {
            Send(world, player, ControlButtons.Attack);
        }

        Send(world, player, ControlButtons.None);
        Send(world, player, ControlButtons.None);
    }

    private static void Send(ServerWorld world, Player player, ControlButtons buttons)
    {
        var record = ControlRecord.Buttons(buttons);
        record.Time = ControlQueue.FrameMs;
        player.Receive(record);
        world.Simulate();
    }
}
