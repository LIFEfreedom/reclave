using Reclave.Engine;
using Reclave.Game.Server.Rpg;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    private readonly List<AiWeapon> _weapons = [];
    public IReadOnlyList<AiWeapon> Weapons => _weapons;
    public AiWeapon? Weapon { get; private set; }
    private RpgItem? ManeuverShield
    {
        get
        {
            // Р15: GC:100955F0 сохраняет старый обработчик после снятия предмета.
            var item = Owner.Rpg.Inventories[1].Equipped;
            return item is RpgShield || item?.AiType.Equals("SHIELD_MAGIC", StringComparison.OrdinalIgnoreCase) == true ? item : null;
        }
    }
    public void RefreshWeapons(bool initial = false)
    {
        var inventory = Owner.Rpg.Inventories[0];
        // ReviewV4 #242 (A5-2): the settled tick compares in place - materializing
        // OfType().ToArray() and a Select() sequence per tick allocated every frame.
        var changed = false;
        var index = 0;
        // ReviewV6 #267 (A6-1): index loop - foreach over IReadOnlyList boxes the enumerator (~40 B/call).
        var inventoryItems = inventory.Items;
        for (var i = 0; i < inventoryItems.Count; i++)
        {
            if (inventoryItems[i] is not RpgWeapon weapon) { continue; }
            if (index >= _weapons.Count || !ReferenceEquals(_weapons[index].Item, weapon)) { changed = true; break; }
            index++;
        }

        if (!changed && index != _weapons.Count) { changed = true; }
        if (changed)
        {
            var items = inventory.Items.OfType<RpgWeapon>().ToArray();
            var old = _weapons.ToArray(); _weapons.Clear();
            foreach (var item in items) { _weapons.Add(old.FirstOrDefault(w => ReferenceEquals(w.Item, item)) ?? new(this, item)); }
        }
        if (initial && Owner.PlayerNumber < 0 && _weapons.Count > 0 && ReferenceEquals(inventory.Selected, inventory.Equipped))
        {
            var initialIndex = AiWeaponRules.InitialIndex(_weapons.Select(w => w.Class).ToArray());
            if (initialIndex >= 0 && inventory.Select(_weapons[initialIndex].Item.ItemType, Owner.Rpg))
            {
                if (inventory.Switch()) { Owner.Rpg.OnSwitched(inventory); }
                Owner.AiEquipInitial();
            }
        }
        AiWeapon? current = null;
        foreach (var weapon in _weapons)
        {
            if (ReferenceEquals(weapon.Item, inventory.Equipped)) { current = weapon; break; }
        }

        if (current != Weapon) { Weapon?.Reset(); Weapon = current; }
        if (!Owner.UsesClientControlFrames && Weapon is { } equipped) { Owner.AiSelectAmmo(equipped.Item); }
    }

    public bool SwitchWeapon(int mode = 0)
    {
        RefreshWeapons();
        var target = Resolve(_forcedTarget) ?? Resolve(EngageTarget) ?? Resolve(Target);
        var candidates = _weapons.Select(w => (w.Class, w.Usable, w.Rating(target, selecting: true))).ToArray();
        var selected = AiWeaponRules.SelectIndex(candidates, Weapon is null ? -1 : _weapons.IndexOf(Weapon), mode);
        if (selected < 0 || _weapons[selected] == Weapon) { return false; }
        var item = _weapons[selected].Item;
        // Команда 52 несёт байт ITEMTYPE, не индекс списка (Р15).
        return item.ItemType is >= 0 and <= 255 && Devices.Item(0,
            ControlRecord.Command(ControlCommands.Weapon, [(byte)item.ItemType]), false);
    }
    private void TickWeapons() { RefreshWeapons(); Weapon?.Tick(); }
}
