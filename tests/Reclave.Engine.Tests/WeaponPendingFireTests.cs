using System.Reflection;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Characters;
using Reclave.Game.Server.Rpg;
using Reclave.Protocol;
using Xunit;

namespace Reclave.Engine.Tests;

// ReviewV2 #135: a shot queued on one weapon fires before a same-tick switch lands; only a
// weapon removed before the fire tick never fires nor spends ammo. Kept apart from WeaponTests
// (foreign work in progress there).
public sealed class WeaponPendingFireTests
{
    [Fact]
    public void PendingShotFiresBeforeTheSwitchOnTheSameTick()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_delayed", ("RPGCLASS", "summon"), ("ITEMTYPE", "0x20"),
                ("SUMMONDELAY", "1"), ("SPAWN", "shot"), ("FLAGS", "needammo"), ("NUMITEMS", "5")),
            TestWorld.Node("weapon_sword", ("RPGCLASS", "melee"), ("ITEMTYPE", "0")),
        ], ("WEAPON_SWORD", ""), ("WEAPON_DELAYED", ""));
        Assert.True(character.Rpg.Select(0, 0x20, forced: true));
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_DELAYED"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }

        var delayed = Assert.IsType<RpgWeapon>(character.Rpg.Inventories[0].Equipped);

        // Press: ActivateWeapon queues the summon 20 ticks out.
        Send(world, player, ControlButtons.Attack);
        Send(world, player, ControlButtons.None);

        // Switch at once: the equip waits for wait == 0, which lands exactly on the queued shot,
        // so the summon fires first (inventories tick before the switch) and the switch lands after.
        Assert.True(character.Rpg.Select(0, 0, forced: true));
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_SWORD"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }

        Assert.Equal("WEAPON_SWORD", character.Rpg.Inventories[0].Equipped?.Name);
        Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(4, delayed.NumItems);

        // No second shot follows.
        for (var tick = 0; tick < 20; tick++)
        {
            Send(world, player, ControlButtons.None);
        }

        Assert.Equal(4, delayed.NumItems);
    }

    // ReviewV4 #229/G4-1, ReviewV5 #262/G5-4: firing re-raises wait to ReloadTime
    // (FinishWeaponUse, like 100C83A0 in the original), so a switch pressed right after
    // the shot waits out the reload instead of landing on the fire tick: the removed
    // weapon's shot still fires first (tick 22 here), the switch lands ~20 ticks later
    // (tick 41), and only then the new weapon's auto-reload starts.
    [Fact]
    public void ReloadSwitchAfterShotWaitsOutReloadThenLands()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_crossbow", ("RPGCLASS", "summon"), ("ITEMTYPE", "0x20"),
                ("FLAGS", "needammo"), ("LINKEDITEMTYPES", "0x110"), ("MAGAZINESIZE", "2"),
                ("SUMMONDELAY", "0.1"), ("RELOADTIME", "1"), ("SPAWN", "shot")),
            TestWorld.Node("ammo_bolts", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x110"),
                ("NUMITEMS", "5"), ("SPAWN", "shot")),
            TestWorld.Node("weapon_reloader", ("RPGCLASS", "summon"), ("ITEMTYPE", "0x21"),
                ("FLAGS", "needammo autoreload"), ("LINKEDITEMTYPES", "0x111"), ("MAGAZINESIZE", "2"),
                ("SUMMONDELAY", "0.1"), ("RELOADTIME", "1"), ("SPAWN", "shot")),
            TestWorld.Node("ammo_cells", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x111"),
                ("NUMITEMS", "3"), ("SPAWN", "shot")),
        ], ("WEAPON_CROSSBOW", ""), ("WEAPON_RELOADER", ""), ("ITEM0", "ammo_bolts"), ("ITEM1", "ammo_cells"));
        character.Rpg.Select(0, 0x20, forced: true);
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_CROSSBOW"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }
        Assert.Equal("WEAPON_CROSSBOW", character.Rpg.Inventories[0].Equipped?.Name);
        for (var tick = 0; tick < 40 && character.Rpg.Attribute("wait").Current > 0; tick++)
        {
            Send(world, player, ControlButtons.None);
        }

        // Press: the empty magazine loads (2 in, 3 left) and queues the shot 20 ticks out.
        Send(world, player, ControlButtons.Attack);
        Send(world, player, ControlButtons.None);
        var bolts = character.Rpg.Inventories[1].Items.OfType<RpgAmmo>().First(ammo => ammo.ItemType == 0x110);
        Assert.Equal(2, bolts.Loaded);
        Assert.Equal(3, bolts.NumItems);

        // Switch at once: the 20-tick reload wait outlasts the 8-tick equip, so the switch
        // lands ~20 ticks after the queued shot - not on the fire tick.
        // ReviewV6 #285 (G5-4 rest) + ReviewV7 G7-1: the landing tick is asserted at
        // the full reload (39) - at >= 20 the equip-only landing passed too, so the
        // mutant without the wait re-raise in FinishWeaponUse survived.
        Assert.True(character.Rpg.Select(0, 0x21, forced: true));
        var pressedTick = world.Tick;
        var landedTick = -1;
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_RELOADER"; tick++)
        {
            Send(world, player, ControlButtons.None);
            landedTick = world.Tick;
        }
        Assert.Equal("WEAPON_RELOADER", character.Rpg.Inventories[0].Equipped?.Name);
        Assert.True(landedTick - pressedTick >= 39, $"switch landed at +{landedTick - pressedTick} ticks, reload wait is 39");

        // The crossbow shot fires first - it was still equipped - then the switch lands...
        Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(1, bolts.Loaded);
        Assert.Equal(3, bolts.NumItems);
        // ...and the new weapon's auto-reload starts once the delayed switch lands.
        var cells = character.Rpg.Inventories[1].Items.OfType<RpgAmmo>().First(ammo => ammo.ItemType == 0x111);
        Assert.Equal(2, cells.Loaded);
        Assert.Equal(1, cells.NumItems);
        Assert.True(character.State.HudReloadUntil > world.Tick);
    }

    // ReviewV3 #195/G-3: a bomb held across a weapon switch and released after it must not
    // queue, let alone fire, the removed weapon.
    [Fact]
    public void HeldBombReleasedAfterSwitchNeverFires()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_bomb", ("RPGCLASS", "thresholdsummon"), ("ITEMTYPE", "0x20"),
                ("SPAWN", "shot"), ("LONGTHROWTHRESHOLD", "0.1")),
            TestWorld.Node("weapon_sword", ("RPGCLASS", "melee"), ("ITEMTYPE", "0"),
                ("FLAGS", "needammo autoreload"), ("LINKEDITEMTYPES", "0x111"), ("MAGAZINESIZE", "2"),
                ("RELOADTIME", "1")),
            TestWorld.Node("ammo_cells", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x111"),
                ("NUMITEMS", "3"), ("SPAWN", "shot")),
        ], ("WEAPON_BOMB", ""), ("WEAPON_SWORD", ""), ("ITEM0", "ammo_cells"));
        character.Rpg.Select(0, 0x20, forced: true);
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_BOMB"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }
        Assert.Equal("WEAPON_BOMB", character.Rpg.Inventories[0].Equipped?.Name);

        // Hold the bomb, then switch away mid-hold through the weapon command.
        Send(world, player, ControlButtons.Attack);
        Send(world, player, ControlButtons.Attack);
        player.Receive(ControlRecord.Command(ControlCommands.NextWeapon));
        world.Simulate();
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_SWORD"; tick++)
        {
            Send(world, player, ControlButtons.Attack);
        }
        Assert.Equal("WEAPON_SWORD", character.Rpg.Inventories[0].Equipped?.Name);

        // The switch already cancelled the hold, so the new weapon's auto-reload starts
        // on the completion tick instead of waiting for a stale held shot.
        var cells = character.Rpg.Inventories[1].Items.OfType<RpgAmmo>().First(ammo => ammo.ItemType == 0x111);
        Assert.Equal(2, cells.Loaded);
        Assert.Equal(1, cells.NumItems);
        Assert.True(character.State.HudReloadUntil > world.Tick);

        // Release after the switch and let every pending delay lapse: no bomb may appear.
        for (var tick = 0; tick < 30; tick++)
        {
            Send(world, player, ControlButtons.None);
        }
        Assert.Empty(world.Objects.OfType<ProjectileObject>());
    }


    // ReviewV3 #200/G-9: Summon ставит wait на весь отсчёт, как в оригинале, поэтому смена
    // завершается не раньше отложенного выстрела, а автоперезарядка нового оружия начинается
    // сразу — чужой отложенный выстрел её не задерживает.
    [Fact]
    public void DelayedShotDoesNotDelayTheNewWeaponAutoReload()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_summon", ("RPGCLASS", "summon"), ("ITEMTYPE", "0x20"),
                ("SUMMONDELAY", "1"), ("SPAWN", "shot")),
            TestWorld.Node("weapon_reloader", ("RPGCLASS", "summon"), ("ITEMTYPE", "0x21"),
                ("FLAGS", "needammo autoreload"), ("LINKEDITEMTYPES", "0x111"), ("MAGAZINESIZE", "2"),
                ("SUMMONDELAY", "0.1"), ("RELOADTIME", "1"), ("SPAWN", "shot")),
            TestWorld.Node("ammo_cells", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x111"),
                ("NUMITEMS", "3"), ("SPAWN", "shot")),
        ], ("WEAPON_SUMMON", ""), ("WEAPON_RELOADER", ""), ("ITEM0", "ammo_cells"));
        character.Rpg.Select(0, 0x20, forced: true);
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_SUMMON"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }
        Assert.Equal("WEAPON_SUMMON", character.Rpg.Inventories[0].Equipped?.Name);
        for (var tick = 0; tick < 40 && character.Rpg.Attribute("wait").Current > 0; tick++)
        {
            Send(world, player, ControlButtons.None);
        }

        // Press: queues the summon 20 ticks out; the requested switch lands when the countdown
        // reaches 0 (Select itself succeeds at once).
        Send(world, player, ControlButtons.Attack);
        Send(world, player, ControlButtons.None);

        // Switch at once: it completes on the same tick as the queued shot, which fires first
        // (pre-Rpg.Tick pending-shot site), and the reloader's auto-reload starts
        // on that same tick (ReviewV5 #262, G5-1).
        Assert.True(character.Rpg.Select(0, 0x21, forced: true));
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_RELOADER"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }
        Assert.Equal("WEAPON_RELOADER", character.Rpg.Inventories[0].Equipped?.Name);
        var cells = character.Rpg.Inventories[1].Items.OfType<RpgAmmo>().First(ammo => ammo.ItemType == 0x111);
        Assert.Equal(2, cells.Loaded);
        Assert.Equal(1, cells.NumItems);
        Assert.True(character.State.HudReloadUntil > world.Tick);

        // Exactly one summon flies: no second shot follows.
        Assert.Single(world.Objects.OfType<ProjectileObject>());
        for (var tick = 0; tick < 25; tick++)
        {
            Send(world, player, ControlButtons.None);
        }
        Assert.True(world.Objects.OfType<ProjectileObject>().Count() <= 1);
    }
    // ReviewV4 #248 G4-2: cancelling a hold via a weapon switch deactivates the dropped
    // weapon, so the next press activates it at once instead of being swallowed.
    [Fact]
    public void SwitchDeactivatesTheDroppedHold()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_bomb", ("RPGCLASS", "thresholdsummon"), ("ITEMTYPE", "0x20"),
                ("SPAWN", "shot"), ("LONGTHROWTHRESHOLD", "0.1")),
            TestWorld.Node("weapon_sword", ("RPGCLASS", "melee"), ("ITEMTYPE", "0")),
        ], ("WEAPON_BOMB", ""), ("WEAPON_SWORD", ""));
        character.Rpg.Select(0, 0x20, forced: true);
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_BOMB"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }
        var bomb = Assert.IsType<RpgWeapon>(character.Rpg.Inventories[0].Equipped);

        // Hold the bomb, then switch away mid-hold through the weapon command.
        Send(world, player, ControlButtons.Attack);
        Send(world, player, ControlButtons.Attack);
        // The press lands on the next tick; holding keeps it armed without a release edge.
        Send(world, player, ControlButtons.Attack);
        Assert.True(bomb.Flags.HasFlag(RpgItemFlags.Activated), $"equipped={character.Rpg.Inventories[0].Equipped?.Name} wait={character.Rpg.Attribute("wait").Current} buttons={character.State.Buttons} flags={bomb.Flags}");
        player.Receive(ControlRecord.Command(ControlCommands.NextWeapon));
        world.Simulate();
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_SWORD"; tick++)
        {
            Send(world, player, ControlButtons.Attack);
        }
        Assert.Equal("WEAPON_SWORD", character.Rpg.Inventories[0].Equipped?.Name);

        // The switch already cancelled the hold: the dropped bomb is deactivated.
        Assert.False(bomb.Flags.HasFlag(RpgItemFlags.Activated));

        // Back on the bomb, a single press arms it at once.
        Send(world, player, ControlButtons.None);
        player.Receive(ControlRecord.Command(ControlCommands.NextWeapon));
        world.Simulate();
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_BOMB"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }
        Assert.Equal("WEAPON_BOMB", character.Rpg.Inventories[0].Equipped?.Name);
        for (var tick = 0; tick < 40 && character.Rpg.Attribute("wait").Current > 0; tick++)
        {
            Send(world, player, ControlButtons.None);
        }
        Send(world, player, ControlButtons.Attack);
        // The press lands on the next tick; holding keeps it armed without a release edge.
        Send(world, player, ControlButtons.Attack);
        Assert.True(bomb.Flags.HasFlag(RpgItemFlags.Activated), $"equipped={character.Rpg.Inventories[0].Equipped?.Name} wait={character.Rpg.Attribute("wait").Current} buttons={character.State.Buttons} flags={bomb.Flags}");
        Assert.Same(bomb, GetCharacterField(character, PrivateMembers.CharacterObject.HeldWeapon));
    }

    // ReviewV4 #248 #195: the FirePendingWeapon cleanup for a held weapon that no longer
    // matches the equipped one is reachable (an AI switch bypasses BeginEquip): a stale hold
    // is dropped, and a removed pending shot neither fires nor spends ammo.
    [Fact]
    public void StaleHoldFromAnotherWeaponIsClearedWithoutFiring()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_hold", ("RPGCLASS", "thresholdsummon"), ("ITEMTYPE", "0x20"),
                ("SPAWN", "shot"), ("LONGTHROWTHRESHOLD", "0.1")),
            TestWorld.Node("weapon_old", ("RPGCLASS", "summon"), ("ITEMTYPE", "0x21"),
                ("FLAGS", "needammo"), ("SUMMONDELAY", "1"), ("SPAWN", "shot")),
            TestWorld.Node("weapon_new", ("RPGCLASS", "melee"), ("ITEMTYPE", "0")),
            TestWorld.Node("ammo_old", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x121"),
                ("NUMITEMS", "3"), ("SPAWN", "shot")),
        ], ("WEAPON_HOLD", ""), ("WEAPON_OLD", ""), ("WEAPON_NEW", ""), ("ITEM0", "ammo_old"));
        character.Rpg.Select(0, 0, forced: true);
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_NEW"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }
        Assert.Equal("WEAPON_NEW", character.Rpg.Inventories[0].Equipped?.Name);
        var hold = Assert.IsType<RpgWeapon>(character.Rpg.Inventories[0].Items.First(item => item.Name == "WEAPON_HOLD"));
        var old = Assert.IsType<RpgWeapon>(character.Rpg.Inventories[0].Items.First(item => item.Name == "WEAPON_OLD"));
        var ammo = character.Rpg.Inventories[1].Items.OfType<RpgAmmo>().First(item => item.ItemType == 0x121);

        // A held bomb and a queued shot, both of weapons no longer equipped.
        SetCharacterField(character, PrivateMembers.CharacterObject.HeldWeapon, hold);
        SetCharacterField(character, PrivateMembers.CharacterObject.PendingWeapon, old);
        SetCharacterField(character, PrivateMembers.CharacterObject.WeaponFireTick, world.Tick);
        Send(world, player, ControlButtons.None);

        Assert.Null(GetCharacterField(character, PrivateMembers.CharacterObject.HeldWeapon));
        Assert.Null(GetCharacterField(character, PrivateMembers.CharacterObject.PendingWeapon));
        Assert.Empty(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(3, ammo.NumItems);
    }

    // ReviewV4 #248 G4-3 + ReviewV6 #275 + ReviewV7 G7-2/G7-4: checkpoint respawn
    // clears the interrupted actions (a held bomb, a queued shot, a melee swing,
    // the bow pair; a potion runs its ending) - and, exactly like a real death,
    // keeps the wait; unlike death it keeps Blocking and _weaponAfterReload.
    [Fact]
    public void CheckpointRespawnClearsInterruptedActionsButKeepsBodyAndInventory()
    {
        var (world, player, character) = Harness([
            TestWorld.Node("weapon_bomb", ("RPGCLASS", "thresholdsummon"), ("ITEMTYPE", "0x20"),
                ("SPAWN", "shot"), ("LONGTHROWTHRESHOLD", "0.1")),
            TestWorld.Node("weapon_old", ("RPGCLASS", "summon"), ("ITEMTYPE", "0x21"),
                ("SPAWN", "shot")),
            TestWorld.Node("weapon_sword", ("RPGCLASS", "melee"), ("ITEMTYPE", "0")),
        ], ("WEAPON_BOMB", ""), ("WEAPON_OLD", ""), ("WEAPON_SWORD", ""));
        character.Rpg.Select(0, 0, forced: true);
        for (var tick = 0; tick < 40 && character.Rpg.Inventories[0].Equipped?.Name != "WEAPON_SWORD"; tick++)
        {
            Send(world, player, ControlButtons.None);
        }
        var bomb = Assert.IsType<RpgWeapon>(character.Rpg.Inventories[0].Items.First(item => item.Name == "WEAPON_BOMB"));
        var old = Assert.IsType<RpgWeapon>(character.Rpg.Inventories[0].Items.First(item => item.Name == "WEAPON_OLD"));
        var sword = Assert.IsType<RpgMelee>(character.Rpg.Inventories[0].Equipped);
        var game = Assert.IsType<GameObject>(world[ServerWorld.GameObjectIndex]);
        var checkpointIndex = world.Create(TestWorld.Node("cp1", ("CLASSNAME", "Trigger_Checkpoint"), ("ORIGIN", "50,60,1")));
        typeof(GameObject).GetProperty(PrivateMembers.GameObject.CampaignPhase)!.GetSetMethod(nonPublic: true)!
            .Invoke(game, [(byte)2]);
        var records = (System.Collections.IDictionary)typeof(GameObject)
            .GetField(PrivateMembers.GameObject.Records, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(game)!;
        var record = new PlayerRecord(player.Client) { Object = character.Index };
        typeof(PlayerRecord).GetProperty(PrivateMembers.PlayerRecord.Checkpoint)!.GetSetMethod(nonPublic: true)!
            .Invoke(record, [world.Reference(checkpointIndex)]);
        records.Add(player.Client, record);

        var maxHealth = character.Rpg.Attribute("maxhealth").Current;
        character.Rpg.Attribute("health").Current = maxHealth / 2;
        // A held bomb, a queued shot, a melee swing and a potion in progress.
        SetCharacterField(character, PrivateMembers.CharacterObject.HeldWeapon, bomb);
        SetCharacterField(character, PrivateMembers.CharacterObject.PendingWeapon, old);
        SetCharacterField(character, PrivateMembers.CharacterObject.WeaponFireTick, world.Tick);
        SetCharacterField(character, PrivateMembers.CharacterObject.Melee, sword);
        // ReviewV5 #255: a real potion names an off-hand type - the checkpoint drink ending
        // resolves its inventory from the type, and a typeless double would wreck the main hand.
        // ReviewV6 #285 (G6-4): the potion comes from a template with its ITEMTYPE,
        // not from a reflection-set property.
        var unfinishedPotion = Assert.IsType<RpgPotion>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("potion_test", ("RPGCLASS", "potion"), ("ITEMTYPE", "0x106"))])).Create("potion_test"));
        SetCharacterField(character, PrivateMembers.CharacterObject.PotionUse, unfinishedPotion);
        SetCharacterField(character, PrivateMembers.CharacterObject.PotionRestore, sword);
        SetCharacterField(character, PrivateMembers.CharacterObject.PotionStage, 2);
        SetCharacterField(character, PrivateMembers.CharacterObject.PotionWasEquipped, true);
        // A bow mid-ChargeLoop, a reload-switch pending, blocking, and a wait both
        // branches keep (ReviewV7 G7-2/G7-4).
        var bowStage = typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.BowStage, BindingFlags.Instance | BindingFlags.NonPublic)!;
        bowStage.SetValue(character, Enum.Parse(bowStage.FieldType, "ChargeLoop"));
        SetCharacterField(character, PrivateMembers.CharacterObject.BowAnimationEnd, world.Tick + 100);
        SetCharacterField(character, PrivateMembers.CharacterObject.WeaponAfterReload, true);
        character.Core.Flags |= CharacterFlags.Blocking;
        character.Rpg.Attribute("wait").Current = 7;
        character.Die(-1, DamageType.None);

        Assert.False(character.IsDead);
        Assert.Null(GetCharacterField(character, PrivateMembers.CharacterObject.HeldWeapon));
        Assert.Null(GetCharacterField(character, PrivateMembers.CharacterObject.PendingWeapon));
        Assert.Null(GetCharacterField(character, PrivateMembers.CharacterObject.Melee));
        Assert.Null(GetCharacterField(character, PrivateMembers.CharacterObject.PotionUse));
        Assert.Null(GetCharacterField(character, PrivateMembers.CharacterObject.PotionRestore));
        Assert.Equal(0, GetCharacterField(character, PrivateMembers.CharacterObject.PotionStage));
        Assert.Equal(false, GetCharacterField(character, PrivateMembers.CharacterObject.PotionWasEquipped));
        Assert.Equal("None", GetCharacterField(character, PrivateMembers.CharacterObject.BowStage)?.ToString());
        Assert.Equal(-1, GetCharacterField(character, PrivateMembers.CharacterObject.BowAnimationEnd));
        Assert.Equal(true, GetCharacterField(character, PrivateMembers.CharacterObject.WeaponAfterReload));
        Assert.True((character.Core.Flags & CharacterFlags.Blocking) != 0);
        Assert.Equal(7, character.Rpg.Attribute("wait").Current);
        Assert.Equal(maxHealth, character.Rpg.Attribute("health").Current);
        var at = world.WorldMatrix(character.Index).Translation;
        Assert.True(Vector3.Distance(at, new Vector3(50, 60, 2)) < 2, at.ToString());
        Assert.Same(sword, character.Rpg.Inventories[0].Equipped);
        Assert.Contains(bomb, character.Rpg.Inventories[0].Items);
        Assert.Contains(old, character.Rpg.Inventories[0].Items);
    }

    private static object? GetCharacterField(CharacterObject character, string name)
        => typeof(CharacterObject).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(character);

    private static void SetCharacterField(CharacterObject character, string name, object? value)
        => typeof(CharacterObject).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(character, value);


    private static (ServerWorld World, Player Player, CharacterObject Character) Harness(
        RegistryNode[] weapons, params (string Key, string Value)[] inventory)
    {
        var generic = TestWorld.Node("use_generic", ("RPGCLASS", "item"), ("ITEMTYPE", "0x10e"));
        var rpgTemplates = TemplateLibrary.FromNodes([generic, .. weapons]);
        var shot = TestWorld.Node("shot", ("CLASSNAME", "Projectile"), ("VELOCITY", "10-20"));
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "reclave-no-install"),
            TemplateLibrary.FromNodes([shot]), rpgTemplates);
        files.AddWorld("Weapons.xw", TestBsp.Level(100, 200, []));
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

    private static void Send(ServerWorld world, Player player, ControlButtons buttons)
    {
        var record = ControlRecord.Buttons(buttons);
        record.Time = ControlQueue.FrameMs;
        player.Receive(record);
        world.Simulate();
    }

}
