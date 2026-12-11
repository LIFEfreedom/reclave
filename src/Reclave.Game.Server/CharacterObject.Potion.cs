using System.Globalization;
using System.Numerics;
using System.Text;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Engine;
using Reclave.Formats.Models;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Game.Characters;
using Reclave.Game.Server.AI;
using Reclave.Game.Server.Rpg;
using Reclave.Protocol;

namespace Reclave.Game.Server;

public sealed partial class CharacterObject
{
    private ControlButtons _lastItemButtons;

    // GC:10133190 +904: the right button's press went to a use hint, so holding it uses nothing else.
    private bool _secondaryPressUsedHint;
    private int _useHintTick = int.MinValue;
    private int _useTarget = -1;
    private RpgItem? _useItem;
    private RpgPotion? _potionUse;

    // The potion of the hotkey that has not been drunk yet: the hands are busy.
    private RpgPotion? _potionWaiting;
    private RpgItem? _potionRestore;
    private int _potionStage;
    private int _potionStageTick;
    private bool _potionWasEquipped;

    // ReviewV2 #136: зелья лечат x1,5 на лёгкой сложности (rpg.md); тот же источник,
    // что у бесплатного чекпоинта (Checkpoint.cs): сложность кампании, 0 — лёгкая.
    private bool EasyHealing => World[ServerWorld.GameObjectIndex] is GameObject { Campaign.Difficulty: 0 };

    private int _coins;

    // Decision 27: a player's hero in a campaign mission has no purse of its own -
    // Coins is the party's shared gold (GameObject.PartyCoins), so a pickup, a
    // checkpoint death and the HUD all move the same number for everyone. Outside
    // a campaign (and for NPCs) the purse stays personal.
    public int Coins
    {
        get => PartyGame is { } game ? game.PartyCoins : _coins;
        private set { if (PartyGame is { } game) { game.SetPartyCoins(value); } else { _coins = value; } }
    }

    private GameObject? PartyGame => World[ServerWorld.GameObjectIndex] is GameObject { Campaign: not null } game
        && World.PlayerOfObject(Index) is not null ? game : null;
    private void BeginEquip(int inventory)
    {
        if (_heldWeapon is { } held && held.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase))
        { held.Deactivate(Rpg); _heldWeapon = null; SetFullBody(0); }
        // G3: switching the primary hand away cancels any held shot, so a bomb held
        // across the switch and released later cannot queue the removed weapon.
        if (inventory == 0 && _heldWeapon is { } switched && !ReferenceEquals(switched, Rpg.Inventories[0].Selected))
        { switched.Deactivate(Rpg); _heldWeapon = null; SetFullBody(0); }
        if (_pendingWeapon is { } pending && pending.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase))
        { _pendingWeapon = null; }
        _bowAnimationEnd = -1;
        _bowStage = BowStage.None;
        var items = Rpg.Inventories[inventory];
        if (Rpg.Inventories[0].Equipped is RpgWeapon equipped && equipped.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase))
        { Rpg.DeactivateEquipped(0); }
        if (inventory == 1 && Rpg.Inventories[0].Equipped is RpgWeapon bow
            && bow.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase)
            && items.Selected is RpgAmmo selected && bow.LinkedItemTypes.Contains(selected.ItemType))
        {
            // Смена стрел сразу запускает позу нового режима, без отдельного нажатия ПКМ.
            if (items.Equipped is RpgAmmo previous) { previous.Refill(); }
            items.Switch();
            Equip();
            return;
        }
        var at = World.WorldMatrix(Index).Translation;
        World.PlaySound(at, World.SoundNumber(items.Equipped?.SoundUnequip));
        World.PlaySound(at, World.SoundNumber(items.Selected?.SoundEquip));
        if (items.Selected?.AnimationEquip is { Length: > 0 } animation)
        {
            SetFullBody(AnimationReferences.Parse(World.Resources, animation));
        }
    }

    private void UseItems()
    {
        // Режим посоха определяется щитом, в том числе при одновременном ПКМ+ЛКМ.
        var staff = Rpg.Inventories[0].Equipped is RpgWeapon weapon
            && weapon.ClassName.ToLowerInvariant() is "stafffire" or "staffsummon";
        if (staff) { Use(1, ControlButtons.Attack2); }
        Use(0, ControlButtons.Attack);
        if (!staff) { Use(1, ControlButtons.Attack2); }
        _lastItemButtons = State.Buttons;

        void Use(int inventory, ControlButtons button)
        {
            if ((State.Buttons & button) != 0 && (_lastItemButtons & button) == 0)
            {
                if (inventory == 1) { _secondaryPressUsedHint = UseHint(); }
                if (inventory != 1 || !_secondaryPressUsedHint)
                {
                    ActivateItem(inventory);
                }
            }
            else if ((State.Buttons & button) != 0)
            {
                // GC:10133190 asks the equipped item every tick the button is held, not only on the
                // press; StaffSecondary's slot 26 (a press during wait) does nothing and its slot 41
                // always lets it through. A staff's shield pressed in the wait of a shot or an equip
                // comes up as soon as the wait runs out — before, it never came while the stance was up.
                if (inventory == 1 && !_secondaryPressUsedHint && staff && StaffShield < 0
                    && Rpg.Inventories[1].Equipped is { } held && (held.Flags & RpgItemFlags.Activated) == 0
                    && held.ClassName.Equals("staffsecondary", StringComparison.OrdinalIgnoreCase))
                {
                    ActivateItem(1);
                }
            }
            else if ((State.Buttons & button) == 0 && (_lastItemButtons & button) != 0)
            {
                DeactivateItem(inventory);
            }
        }
    }

    private void ActivateItem(int inventory, bool direct = false)
    {
        var item = Rpg.Inventories[inventory].Equipped;
        if (!direct && item is RpgMelee current && ReferenceEquals(_melee, current) && Core.Anim2 == _meleeAnimation)
        { ActivateMelee(current); }
        else if (direct ? item?.Activate(Rpg, EasyHealing) == true : Rpg.ActivateEquipped(inventory, EasyHealing))
        {
            if (item is RpgMelee melee) { ActivateMelee(melee); }
            else if (item is RpgWeapon weapon && inventory == 0) { ActivateWeapon(weapon); }
            else if (item is RpgAmmo ammo && inventory == 1) { ActivateSecondary(ammo, direct); }
            else if (item is RpgPotion potion) { BeginPotionUse(potion, equipped: true); }
        }
    }

    // GC:100CCBC0/100CE5E0: the hotkey only names the item to use, one at a time, and it is used when
    // `wait` is over. So a press in the middle of a blow, a reload or another drink waits for its end, and
    // more presses add nothing: they healed at once, a potion each (ReviewV12 H12-1).
    private void DrinkWaitingPotion()
    {
        if (_potionWaiting is not { } potion || _potionUse is not null || Rpg.Attribute("wait").Current != 0) { return; }
        _potionWaiting = null;
        var items = Rpg.Inventories[potion.ItemType >> 8];
        // Asked before the drink: the last potion leaves the hand with it.
        var equipped = ReferenceEquals(items.Equipped, potion);
        if (items.Items.Contains(potion) && potion.Activate(Rpg, EasyHealing)) { BeginPotionUse(potion, equipped); }
    }

    // GC:1014B010/100CCE30: питьё — последовательность рук: прежний предмет второй руки
    // убирается (ANIM_EQUIP зелья), бутылка пьётся (ANIM_ATTACK), затем прежний предмет
    // достаётся обратно. Лечение уже применено Activate; здесь только рука и анимации.
    private void BeginPotionUse(RpgPotion potion, bool equipped)
    {
        _potionUse = potion;
        _potionWasEquipped = equipped;
        _potionRestore = equipped ? null : Rpg.Inventories[potion.ItemType >> 8].Equipped;
        if (equipped)
        {
            StartPotionDrink();
        }
        else
        {
            _potionStage = 1;
            _potionStageTick = World.Tick + Math.Max(1, potion.EquipAnimationMidTime);
            PlayItemAnimation(potion.AnimationEquip);
            var at = World.WorldMatrix(Index).Translation;
            World.PlaySound(at, World.SoundNumber(_potionRestore?.SoundUnequip));
            World.PlaySound(at, World.SoundNumber(potion.SoundEquip));
        }

        Equip();
        SyncHealthFromRpg();
    }

    private void StartPotionDrink()
    {
        var potion = _potionUse!;
        _potionStage = 2;
        var drinkTicks = ItemAnimationTicks(potion.AnimationAttack);
        _potionStageTick = World.Tick + drinkTicks;
        // RELOADTIME anim: пока пьёт, предметы ждут конца анимации.
        Rpg.Attribute("wait").Current = Math.Max(Rpg.Attribute("wait").Current, drinkTicks);
        PlayItemAnimation(potion.AnimationAttack);
        World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(potion.SoundCast));
        Equip();
        SyncHealthFromRpg();
    }

    private void TickPotionUse()
    {
        if (_potionUse is null || World.Tick < _potionStageTick) { return; }
        var potion = _potionUse;
        if (_potionStage == 1)
        {
            StartPotionDrink();
            return;
        }

        if (_potionStage == 2 && !_potionWasEquipped)
        {
            _potionStage = 3;
            _potionStageTick = World.Tick + Math.Max(1, _potionRestore?.EquipAnimationMidTime ?? potion.EquipAnimationMidTime);
            PlayItemAnimation(_potionRestore?.AnimationEquip ?? potion.AnimationEquip);
            var at = World.WorldMatrix(Index).Translation;
            World.PlaySound(at, World.SoundNumber(potion.SoundUnequip));
            World.PlaySound(at, World.SoundNumber(_potionRestore?.SoundEquip));
            return;
        }

        FinishPotionUse();
    }

    // ReviewV5 #255: the drink’s ending - the last worn potion gives way to the next
    // available item (usually the shield), then the visuals re-equip. A checkpoint
    // respawn runs the same ending instead of leaving the bottle in hand.
    private void FinishPotionUse()
    {
        if (_potionUse is null) { return; }
        var potion = _potionUse;
        _potionUse = null;
        _potionRestore = null;
        _potionStage = 0;
        if (_potionWasEquipped)
        {
            // Надетое зелье после питья сменяется обычным доступным предметом.
            var items = Rpg.Inventories[potion.ItemType >> 8];
            items.Unequip();
            items.SelectFirst(Rpg, except: potion);
            items.Switch();
            // ReviewV2 #133: автоматический возврат не создаёт пару лук+щит: при
            // двуручном в главной щит не возвращается (в отличие от явного выбора).
            if (Rpg.OffHandConflictsWithMain())
            {
                // ReviewV3 №194: как в FinishInventory — связанный боеприпас, а не пустота.
                items.Unequip();
                Rpg.SelectLinkedAmmo();
                items.Switch();
            }
            PlayItemAnimation(items.Equipped?.AnimationEquip);
        }

        _potionWasEquipped = false;
        Equip();
    }

    private int ItemAnimationTicks(string? animation)
    {
        var reference = AnimationReferences.Parse(World.Resources, animation);
        return Animations.Find(reference) is { } sequence
            ? Math.Max(1, (int)MathF.Ceiling(sequence.Duration * TickTime.PerSecond / Math.Max(0.01f, State.AnimationTimeScale)))
            : 1;
    }

    private void DeactivateItem(int inventory)
    {
        if (inventory == 0) { ReleaseWeapon(); } else { ReleaseSecondary(); }
        Rpg.DeactivateEquipped(inventory);
    }

    // GC:1009F2A0: прямое применение минует wait; отпускание/заряд остаются общими с вводом игрока.
    internal void AiApplyItem(int inventory, bool hold)
    {
        ActivateItem(inventory, direct: true);
        var button = inventory == 0 ? ControlButtons.Attack : ControlButtons.Attack2;
        if (hold) { _lastItemButtons |= button; }
        else { DeactivateItem(inventory); _lastItemButtons &= ~button; }
    }

    private int TakeGroundItem(RpgItem item, int ground)
    {
        RpgItem? replaced = null;
        if (item.Flags.HasFlag(RpgItemFlags.AutoActivate))
        {
            var used = item switch
            {
                RpgCoin coin => World.Send(Index, new ObjectMessage(GameMessages.AddCoins, coin.Coins, Sender: ground)) != 0,
                RpgPotion potion => World.Send(Index, new ObjectMessage(GameMessages.Heal, RpgPotion.PotionHeal(potion.Health, EasyHealing), Sender: ground)) != 0,
                _ => false,
            };
            if (!used)
            {
                return 0;
            }

            // GC:100CB870: звук применения монеты звучит у подобравшего её персонажа.
            World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(item.SoundCast));
        }
        else
        {
            var result = Rpg.GiveItem(item);
            if (!result.Accepted)
            {
                return 0;
            }

            replaced = result.Replaced;
            if (item is RpgPickup pickup && CombineWithParty(pickup) is { } combined)
            {
                Rpg.GiveItem(combined);
            }

            // GC:100D3320: звук подбирания у подобравшего (SOUND_PICKUP ключа или EQ_MISC7).
            World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(item.SoundPickup ?? "EQ_MISC7"));

            Equip();
        }

        // Сбрасываем старую подпись до MSG_ONPICKUP: сценарий может задать новую явно.
        State.PickupDialogue = 0; State.PickupLine = -1; State.PickupParameter = 0;
        if (ground >= 0 && World[ground] is ItemObject)
        {
            World.Send(ground, new ObjectMessage(GameMessages.GroundExchange, 40, 1, Index, Data: replaced));
        }

        State.PickupIcon = HudSurface(item.IconSurface); State.PickupTick = World.Tick;
        SetPickupText(item.PickupMessage, item is RpgCoin pickedCoin ? pickedCoin.Coins : item.NumItems);
        SyncHud();

        return 1;
    }

    /// <summary>
    /// COMBINETO: the picker's parts first, then those of the living allied players
    /// (decisions.md 57). In single play the picker is the only holder, as in the original. A partner
    /// that gave a part re-equips, as after any item taken away.
    /// </summary>
    private RpgItem? CombineWithParty(RpgPickup pickup)
    {
        var party = new List<CharacterObject> { this };
        if (PlayerNumber >= 0)
        {
            foreach (var index in World.PlayerObjects)
            {
                if (index != Index && World[index] is CharacterObject
                    { IsDead: false, IsSpectator: false, PlayerNumber: >= 0 } partner && IsAlly(partner))
                {
                    party.Add(partner);
                }
            }
        }

        var donors = new List<RpgChar>();
        var combined = pickup.Combine([.. party.Select(member => member.Rpg)], RpgFactory, donors);
        foreach (var partner in party)
        {
            if (partner != this && donors.Contains(partner.Rpg))
            {
                partner.Equip();
                partner.SyncHud();
            }
        }

        return combined;
    }

    private void DropItem()
    {
        if (_dropItem is not { Length: > 0 } name || RpgFactory.Create(name) is not RpgItem item)
        {
            return;
        }

        // 1014FC80: добыча шлёт 0x2002 с P0 = 0 — подбирается сразу, без задержки обмена.
        PutOnGround(item, Index, 0);
    }

    /// <summary>
    /// A mission item of a partner who left (decisions.md 69), taken as from the ground. One of a type
    /// this hero already has lies down by him instead: a hero carries one of each, and the level may
    /// need both.
    /// </summary>
    internal void TakeMissionItem(RpgItem item)
    {
        if (Rpg.FindItem(item.ItemType) is null) { TakeGroundItem(item, -1); }
        else { PutOnGround(item); }
    }

    internal void PutOnGround(RpgItem item, int owner = -1, int delay = 40)
    {
        var matrix = Matrix4x4.CreateTranslation(World.WorldMatrix(Index).Translation + new Vector3(0, 0, 16));
        // Добыча остаётся на месте смерти, в том числе над склоном.
        var keys = new RegistryNode("drop", "");
        keys.SetValue("CLASSNAME", "Item");
        keys.SetValue("FLAGS", "nofall");
        var ground = World.Create(keys, matrix, owner);
        if (ground >= 0)
        {
            World.Send(ground, new ObjectMessage(GameMessages.GroundExchange, delay, Sender: Index, Data: item));
        }
    }

    private RpgItem? ActiveUseHint()
    {
        if (_useItem is null || _useTarget < 0 || World.Tick - _useHintTick > 2
            || !Rpg.Inventories[1].Items.Contains(_useItem))
        {
            _useItem = null;
            _useTarget = -1;
            return null;
        }

        return _useItem;
    }

    private bool UseHint()
    {
        if (ActiveUseHint() is not { } item) { return false; }
        if (Rpg.Attribute("wait").Current == 0)
        {
            var target = _useTarget;
            if (!item.UseOn(Rpg, () => World.Send(target, new ObjectMessage(ObjectMessages.Impulse, 1, 0, Index))))
            {
                Rpg.RemoveItem(item);
                Equip();
            }

            _useItem = null;
            _useTarget = -1;
        }

        return true;
    }

    /// <summary>
    /// Appearing (101462A0): spawndead — at once dead; the options of FLAGS; an NPC takes the first
    /// free place of 26 around its own at steps 4, 16 and 64 (its own place is never tried) or is
    /// removed, a model left in its stead; a player takes its own place, or the first of the same
    /// places around it it can reach (<see cref="PlacePlayer"/>), or waits for one — the original put
    /// a player that did not fit in noclip, and a second player at the start never left it (#7). Then
    /// <see cref="Appear"/>.
    /// </summary>
    private void SyncLoadedArrows()
    {
        State.LoadedArrowModel = 0; State.LoadedArrowCount = 0;
        if (!IsDead && Rpg.Inventories[0].Equipped is RpgWeapon bow
            && bow.ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase)
            && AmmoFor(bow) is { Loaded: > 0, Model.Length: > 0 } arrows)
        {
            State.LoadedArrowModel = (ushort)World.Resources.Model(arrows.Model);
            State.LoadedArrowCount = (byte)Math.Clamp(arrows.Loaded, 0, byte.MaxValue);
        }
    }

    private ushort HudSurface(string name) => name.Length == 0 ? (ushort)0 : checked((ushort)World.Resources.GetOrAdd("SUR:" + name));

    private uint HudItem(RpgItem? item, bool backdrop = false) => item is null ? 0 : HudData.Item(HudSurface(item.IconSurface),
        // Заряженные стрелы и болты остаются у игрока до выстрела.
        item.Flags.HasFlag(RpgItemFlags.RenderQuantity) ? item.NumItems + (item is RpgAmmo ammo ? ammo.Loaded : 0) : -1, backdrop: backdrop,
        highlight: item.Flags.HasFlag(RpgItemFlags.Activated));

    private void SyncHud()
    {
        if (State.PlayerNumber < 0) { return; }
        var inventories = Rpg.Inventories;
        var useItem = ActiveUseHint();
        State.HudHand0 = HudItem(inventories[0].Equipped);
        var secondary = inventories[0].Equipped is RpgWeapon ranged && ranged.Flags.HasFlag(RpgItemFlags.NeedAmmo)
            ? AmmoFor(ranged) ?? inventories[1].Equipped : inventories[1].Equipped;
        State.HudHand1 = HudItem(secondary);
        // GC:101505A0: USE заменяет поверхность руки, но +1816 и флаги остаются от экипированного предмета.
        if (useItem is not null)
        { State.HudHand1 = HudData.Item(HudSurface(useItem.IconSurface), HudData.Quantity(State.HudHand1), backdrop: true,
            highlight: (State.HudHand1 & HudData.Highlight) != 0); }
        // GC:1014AD10: постоянные иконки всех questitem, а не выбранных предметов.
        // Предмет с количеством (зелья) идёт первым, остальные сохраняют порядок.
        Span<uint> slots = stackalloc uint[4];
        slots.Clear();
        var count = 0;
        foreach (var inventory in inventories)
        {
            foreach (var item in inventory.Items)
            {
                if (!item.Flags.HasFlag(RpgItemFlags.QuestItem)) { continue; }
                if (item.Flags.HasFlag(RpgItemFlags.RenderQuantity))
                {
                    if (item.NumItems <= 0) { continue; }
                    if (count < slots.Length)
                    {
                        for (var slot = count; slot > 0; slot--)
                        { slots[slot] = HudData.Item(HudData.Surface(slots[slot - 1]), -1); }
                    }
                    slots[0] = HudItem(item);
                }
                else if (count < slots.Length) { slots[count] = HudItem(item); }
                count++;
            }
        }
        State.HudSlot0 = slots[0]; State.HudSlot1 = slots[1];
        State.HudSlot2 = slots[2]; State.HudSlot3 = slots[3];
        State.HudCoins = Coins;
        State.HudMode = byte.MaxValue; State.HudWeapon = 0;
        // GC:100C3620 -> 100D3500: melee and unarmed take the base HUD slot, which reads only an Ammo item;
        // with none the server clears +1784, so nothing is drawn under the health bar. Mode 0x8001 (the
        // combo bar GC:1015B4E0) is set by no item: dead code, stage 5.1 item 18.
        if (inventories[0].Equipped is RpgWeapon weapon and not RpgMelee)
        {
            if (weapon.AttackManaCost > 0 || weapon.SummonManaCost > 0 || weapon.ClassName.Contains("staff", StringComparison.OrdinalIgnoreCase)) { State.HudMode = 0; }
            // GC:100BE960: the staff's HUD takes the surface from its secondary (item_staff_shield has no
            // AMMOSURFACE1), so the raised shield keeps the mana bar; SHIELD_ICONSURFACE (100BE0F0) never
            // reaches this slot — it hid the bar the shield drains.
            if (AmmoFor(weapon) is { } ammo)
            {
                if (MagazineCapacity(weapon, ammo) > 0 && ammo.AmmoSurface1.Length > 0)
                {
                    State.HudSurface = HudData.Item(HudSurface(ammo.AmmoSurface1), ammo.Loaded);
                    State.HudAmmoOverlay = HudSurface(ammo.AmmoSurface2);
                }
            }
        }
        if (World.PlayerOfObject(Index) is { } owner)
        {
            var label = new System.Runtime.CompilerServices.StrongBox<string>("");
            World.Send(State.AimTarget, new ObjectMessage(309, Data: label));
            owner.Registry.Set(ClientRegistry.Main, "HUD_TARGET_NAME", label.Value ?? "");
            owner.Registry.Set(ClientRegistry.Main, "HUD_TARGET_INDEX", State.AimTarget);
            label.Value = "";
            World.Send(State.FocusTarget, new ObjectMessage(309, Data: label));
            owner.Registry.Set(ClientRegistry.Main, "HUD_FOCUS_NAME", label.Value ?? "");
        }
    }

    private void SetPickupText(string message, int parameter)
    {
        var separator = message.LastIndexOf(':');
        if (separator < 1 || !short.TryParse(message.AsSpan(separator + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var line)) { return; }
        SetPickupText((ushort)World.Resources.GetOrAdd("DLG:" + message[..separator]), line, parameter);
    }

    private void SetPickupText(ushort dialogue, short line, int parameter)
    {
        State.PickupDialogue = dialogue;
        State.PickupLine = line; State.PickupParameter = parameter; State.PickupTick = World.Tick;
    }

}
