using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server.Rpg;

/// <summary>A named RPG value and its current, consumable value.</summary>
public sealed class RpgAttribute(int value)
{
    public int Value { get; set; } = value;

    public int Current { get; set; } = value;
}

/// <summary>The server-only tree common to character characteristics and items.</summary>
public abstract class RpgObject(string name, string className)
{
    private readonly List<RpgObject> _children = [];

    public string Name { get; } = name;

    public string ClassName { get; } = className;

    public IReadOnlyList<RpgObject> Children => _children;

    /// <summary>Серверное дерево RPG для побайтового повтора без сетевого зеркала.</summary>
    public virtual void WriteSimulationState(BinaryWriter writer)
    {
        writer.Write(Name); writer.Write(ClassName); writer.Write(_children.Count);
        foreach (var child in _children) { child.WriteSimulationState(writer); }
    }

    internal void AddChild(RpgObject child) => _children.Add(child);
}

/// <summary>Creates RPG objects from direct classes or the RPG template registry.</summary>
public sealed class RpgFactory(TemplateLibrary templates, Action<string>? log = null)
{
    private readonly List<string> _failures = [];

    public IReadOnlyList<string> Failures => _failures;

    public RpgObject? Create(string name) => Create(name, null);

    /// <summary>Creates the template named by a RPGOBJECT node's value and applies its child keys.</summary>
    public RpgObject? Create(RegistryNode node) => Create(node.Value.Trim(), node);

    private RpgObject? Create(string name, RegistryNode? overrides)
    {
        if (string.Equals(name, "char", StringComparison.OrdinalIgnoreCase))
        {
            var character = new RpgChar(name);
            character.Read(overrides?.Children ?? [], this);
            AddChildren(character, overrides?.Children ?? []);
            character.FinishInventory();
            return character;
        }

        // The original tries CRPG_Object_<name> before looking for a template. Bare `pickup` in
        // seven NPCs and terminal CLASSNAME values such as `unarmed` rely on this path.
        if (CreateItem(name, name) is { } direct)
        {
            direct.Read(overrides?.Children ?? []);
            AddChildren(direct, overrides?.Children ?? []);
            return direct;
        }

        var templateName = RpgItemNames.Resolve(name);
        if (templates.Find(templateName) is null)
        {
            return Fail(name);
        }

        var request = new RegistryNode(name, "");
        request.SetValue("CLASSNAME", templateName);
        foreach (var key in overrides?.Children ?? [])
        {
            request.Add(key.Clone());
        }

        var keys = templates.Evaluate(request);
        var className = keys.GetValue("RPGCLASS")?.Trim();
        className = string.IsNullOrEmpty(className) ? keys.GetValue("CLASSNAME")?.Trim() ?? "" : className;
        var item = CreateItem(name, className);
        if (item is null)
        {
            return Fail(name);
        }

        item.Read(keys.Children);
        AddChildren(item, keys.Children);
        return item;
    }

    private static RpgItem? CreateItem(string name, string className) => className.ToLowerInvariant() switch
    {
        "item" => new RpgItem(name, className),
        "melee" => new RpgMelee(name, className),
        "unarmed" => new RpgUnarmed(name, className),
        "shield" => new RpgShield(name, className),
        "potion" => new RpgPotion(name, className),
        "coin" => new RpgCoin(name, className),
        "pickup" => new RpgPickup(name, className),
        "ammo" or "burstammo" or "sniperammo" or "staffsecondary" => new RpgAmmo(name, className),
        "bow" or "summon" or "multiraysummon" or "multispreadsummon" or "releasesummon"
            or "spheredamage" or "stafffire" or "staffsummon"
            or "targetsummon" or "thresholdsummon" => new RpgWeapon(name, className),
        _ => null,
    };

    private void AddChildren(RpgObject parent, IReadOnlyList<RegistryNode> keys)
    {
        foreach (var key in keys.Where(key => key.Key.StartsWith("RPG_CHILD", StringComparison.OrdinalIgnoreCase)))
        {
            if (Create(key.Value.Trim(), key) is { } child)
            {
                parent.AddChild(child);
            }
        }
    }

    private RpgObject? Fail(string name)
    {
        var message = $"Could not create item: {name}";
        _failures.Add(name);
        log?.Invoke(message);
        return null;
    }
}

/// <summary>The four inventories and attributes of CRPG_Object_Char.</summary>
public sealed class RpgChar(string name) : RpgObject(name, "char")
{
    private static readonly ImmutableArray<string> AttributeNames =
        ["health", "maxhealth", "mana", "maxmana", "pain", "wait", "soundindex", "soundduration", "aura0", "aura1", "aura2"];

    private readonly Dictionary<string, RpgAttribute> _attributes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _skills = new(StringComparer.OrdinalIgnoreCase);
    private int _manaDelay;
    private int _manaRate;
    private int _regenDelay = 1;
    private int _regenRate = 1;
    private int _regenAmount;

    public IReadOnlyDictionary<string, RpgAttribute> Attributes => _attributes;

    public IReadOnlyDictionary<string, int> Skills => _skills;

    public RpgInventory[] Inventories { get; } = [new(), new(), new(), new()];
    // #132: тип предмета второй руки, снятого правилом «две руки»; −1 — возвращать нечего.
    private int _offHandBeforeTwoHanded = -1;

    public RpgAttribute Attribute(string name) => _attributes[name];

    public int Skill(string name) => _skills.GetValueOrDefault(name, 256);

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_manaDelay); writer.Write(_manaRate);
        writer.Write(_regenDelay); writer.Write(_regenRate); writer.Write(_regenAmount);
        writer.Write(_offHandBeforeTwoHanded);
        writer.Write(_attributes.Count);
        foreach (var pair in _attributes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        { writer.Write(pair.Key); writer.Write(pair.Value.Value); writer.Write(pair.Value.Current); }
        writer.Write(_skills.Count);
        foreach (var pair in _skills.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        { writer.Write(pair.Key); writer.Write(pair.Value); }
        writer.Write(Inventories.Length);
        foreach (var inventory in Inventories) { inventory.WriteSimulationState(writer); }
    }

    internal void Read(IReadOnlyList<RegistryNode> keys, RpgFactory factory)
    {
        if (_attributes.Count == 0)
        {
            foreach (var attribute in AttributeNames)
            {
                _attributes.Add(attribute, new RpgAttribute(attribute switch
                {
                    "health" or "maxhealth" or "mana" or "maxmana" => 100,
                    "wait" => 5,
                    "soundduration" => -1,
                    _ => 0,
                }));
            }
        }

        foreach (var key in keys)
        {
            var name = key.Key;
            if (name.StartsWith("ATTRIB_", StringComparison.OrdinalIgnoreCase))
            {
                var attribute = name[7..];
                if (_attributes.TryGetValue(attribute, out var value))
                {
                    value.Value = value.Current = KeyFlags.Number(key.Value);
                }
            }
            else if (name.StartsWith("SKILL_", StringComparison.OrdinalIgnoreCase))
            {
                _skills[name[6..]] = (int)(ObjectPlacement.ParseFloat(key.Value) * 256);
            }
            else if (name.Equals("MANAREG_DELAY", StringComparison.OrdinalIgnoreCase))
            {
                _regenDelay = KeyFlags.Ticks(key.Value);
            }
            else if (name.Equals("MANAREG_RATE", StringComparison.OrdinalIgnoreCase))
            {
                _regenRate = KeyFlags.Ticks(key.Value);
            }
            else if (name.Equals("MANAREG_AMOUNT", StringComparison.OrdinalIgnoreCase))
            {
                _regenAmount = KeyFlags.Number(key.Value);
            }
            else if (ItemName(key) is { Length: > 0 } itemName && factory.Create(itemName) is RpgItem item)
            {
                GiveItem(item);
            }
        }

        if (!Inventories.SelectMany(inventory => inventory.Items).Any(item => item.Name.Equals("use_generic", StringComparison.OrdinalIgnoreCase))
            && factory.Create("use_generic") is RpgItem generic)
        {
            GiveItem(generic);
        }
    }

    internal void FinishInventory()
    {
        foreach (var inventory in Inventories)
        {
            inventory.SelectFirst(this);
            inventory.Switch();
        }
        // Spawn equips every hand in turn: a bow first never sees the shield picked after it.
        OnSwitched(Inventories[0]);
        // ReviewV2 #133: сняв щит, двуручному сразу подбираем связанные боеприпасы.
        SelectLinkedAmmo();
    }

    // ReviewV3 №194: общий выбор связанного боеприпаса (FinishInventory, конец питья):
    // двуручному в главной — боеприпас во вторую, а не пустота. Только выбирает (Selected/_pending),
    // экипирует вызывающий через Switch.
    internal bool SelectLinkedAmmo()
    {
        if (Inventories[0].Equipped is not { LinkedItemTypes.Count: > 0 } weapon
            || weapon.LinkedItemTypes.Contains((Inventories[1].Selected ?? Inventories[1].Equipped)?.ItemType ?? -1))
        { return false; }
        foreach (var type in weapon.LinkedItemTypes)
        {
            if (Inventories[1].Select(type, this, forced: true)) { return true; }
        }
        return false;
    }

    // A bow takes both hands: a fresh bow clears the off hand, except its linked ammo.
    // Tick, spawn and the AI initial pick share this (each bypasses the others).
    // ReviewV2 #133: одна точка правила «две руки» (rpg.md:170, 100CEC30): предмет второй
    // руки, не связанный с двуручным оружием главной, убирает это оружие. Вызывается
    // из OnSwitched для обеих рук; прямые Switch без OnSwitched обходят правило.
    internal void EnforceHands(RpgInventory changed)
    {
        if (!ReferenceEquals(changed, Inventories[1]) || !OffHandConflictsWithMain())
        {
            return;
        }

        DeactivateEquipped(0);
        Inventories[0].Unequip();
    }

    // Главная рука держит двуручное, а вторая — не связанные с ним боеприпасы.
    internal bool OffHandConflictsWithMain() =>
        Inventories[0].Equipped is RpgWeapon main && TakesBothHands(main)
        && (Inventories[1].Selected ?? Inventories[1].Equipped) is { } off
        && (off is not RpgAmmo || !main.LinkedItemTypes.Contains(off.ItemType));

    internal void OnSwitched(RpgInventory inventory)
    {
        if (!ReferenceEquals(inventory, Inventories[0]))
        {
            EnforceHands(inventory);
            return;
        }

        if (inventory.Equipped is RpgWeapon fresh && TakesBothHands(fresh))
        {
            // #132: условие снятия прежнее; запоминаем только не-боеприпас — связанные
            // боеприпасы остаются, переход между двумя двуручными сохраняет прежнее запоминание.
            if ((Inventories[1].Selected ?? Inventories[1].Equipped) is { } off
                && (off is not RpgAmmo || !fresh.LinkedItemTypes.Contains(off.ItemType)))
            {
                if (off is not RpgAmmo)
                {
                    _offHandBeforeTwoHanded = off.ItemType;
                }

                DeactivateEquipped(1);
                Inventories[1].Unequip();
            }

            return;
        }

        if (_offHandBeforeTwoHanded < 0)
        {
            return;
        }

        var remembered = _offHandBeforeTwoHanded;
        _offHandBeforeTwoHanded = -1;
        var current = Inventories[1].Selected ?? Inventories[1].Equipped;
        if (current is not null && (current is not RpgAmmo
            || inventory.Equipped is RpgWeapon next && next.LinkedItemTypes.Contains(current.ItemType)))
        {
            return;
        }

        Inventories[1].Select(remembered, this, forced: true);
    }

    // Bows are RPGCLASS bow; crossbows are RPGCLASS summon with AI_TYPE RANGED_CROSSBOW
    // (template_weapon_crossbow, heavy overrides to bow) - both take both hands.
    private static bool TakesBothHands(RpgWeapon weapon) => weapon.IsBow || weapon.IsCrossbow;

    public RpgGiveResult GiveItem(RpgItem item)
    {
        var inventory = item.ItemType >> 8;
        return (uint)inventory < Inventories.Length ? Inventories[inventory].Give(item) : new RpgGiveResult(false, item);
    }

    public RpgItem? RemoveItem(string name)
    {
        foreach (var inventory in Inventories)
        {
            if (inventory.Remove(name) is { } removed)
            {
                return removed;
            }
        }

        return null;
    }

    public bool RemoveItem(RpgItem item) => Inventories.Any(inventory => inventory.Remove(item));

    public RpgItem? FindItem(int itemType) => Inventories.SelectMany(inventory => inventory.Items)
        .FirstOrDefault(item => item.ItemType == itemType);

    public bool SpendMana(int amount)
    {
        var mana = Attribute("mana");
        if (amount > mana.Current)
        {
            return false;
        }

        mana.Current -= amount;
        _manaDelay = _regenDelay;
        _manaRate = 0;
        return true;
    }

    public void RestoreMana(int amount)
    {
        var mana = Attribute("mana");
        mana.Current = Math.Min(Attribute("maxmana").Current, mana.Current + Math.Max(0, amount));
    }

    public bool Tick()
    {
        var pain = Attribute("pain");
        pain.Current = Math.Max(0, pain.Current - 3);
        var wait = Attribute("wait");
        if (wait.Current > 0)
        {
            wait.Current--;
        }

        var mana = Attribute("mana");
        var maximum = Attribute("maxmana").Current;
        if (mana.Current >= maximum)
        {
            mana.Current = maximum;
            _manaDelay = _manaRate = 0;
        }
        else if (_manaDelay > 0)
        {
            _manaDelay--;
        }
        else if (_regenRate > 0 && ++_manaRate > _regenRate)
        {
            mana.Current = Math.Min(maximum, mana.Current + _regenAmount);
            _manaRate = 0;
        }

        Attribute("health").Current = Math.Min(Attribute("health").Current, Attribute("maxhealth").Current);
        var switched = false;
        if (wait.Current == 0)
        {
            foreach (var inventory in Inventories)
            {
                var changed = inventory.Switch();
                switched |= changed;
                if (changed) { OnSwitched(inventory); }
                // GC:100CEC30/100CEA30: смена оружия выбирает связанный предмет второй руки.
                // ReviewV4 №194: общий метод вместо копии цикла (FinishInventory, конец питья, Tick).
                if (changed && ReferenceEquals(inventory, Inventories[0])) { SelectLinkedAmmo(); }
            }
        }

        return switched;
    }

    public bool Select(int inventory, int itemType, bool forced = false)
    {
        if ((uint)inventory >= Inventories.Length || !Inventories[inventory].Select(itemType, this, forced))
        {
            return false;
        }

        Attribute("wait").Current = Math.Max(Attribute("wait").Current, Inventories[inventory].Selected!.EquipAnimationMidTime);
        return true;
    }

    public bool SelectRelative(int inventory, int direction)
    {
        if ((uint)inventory >= Inventories.Length)
        {
            return false;
        }

        var items = Inventories[inventory].Items;
        if (items.Count == 0)
        {
            return false;
        }

        var selected = Inventories[inventory].Selected ?? Inventories[inventory].Equipped;
        var start = selected is null ? -1 : Inventories[inventory].IndexOf(selected);
        for (var offset = 1; offset <= items.Count; offset++)
        {
            var index = (start + (direction * offset) + (items.Count * 2)) % items.Count;
            if (Select(inventory, items[index].ItemType))
            {
                return true;
            }
        }

        return false;
    }

    public bool ActivateEquipped(int inventory, bool easyHealing = false) => (uint)inventory < Inventories.Length
        && Attribute("wait").Current == 0
        && Inventories[inventory].Equipped is { } item
        && item.Activate(this, easyHealing);

    public void DeactivateEquipped(int inventory)
    {
        if ((uint)inventory < Inventories.Length)
        {
            Inventories[inventory].Equipped?.Deactivate(this);
        }
    }

    internal bool Has(int type, bool equipped) => Inventories.SelectMany(inventory => inventory.Items)
        .Any(item => item.ItemType == type && (!equipped || Inventories[item.ItemType >> 8].Equipped == item));

    private static string? ItemName(RegistryNode key) =>
        key.Key.StartsWith("WEAPON_", StringComparison.OrdinalIgnoreCase)
        || key.Key.StartsWith("SPELL_", StringComparison.OrdinalIgnoreCase)
        || key.Key.StartsWith("ITEM_", StringComparison.OrdinalIgnoreCase)
        || key.Key.StartsWith("ARMOUR_", StringComparison.OrdinalIgnoreCase)
            ? key.Key
            : key.Key.StartsWith("ITEM", StringComparison.OrdinalIgnoreCase) ? key.Value.Trim() : null;
}

public readonly record struct RpgGiveResult(bool Accepted, RpgItem? Replaced);

/// <summary>One of a character's four item lists and its selected/equipped item.</summary>
public sealed class RpgInventory
{
    private readonly List<RpgItem> _items = [];
    private RpgItem? _pending;

    public IReadOnlyList<RpgItem> Items => _items;

    public RpgItem? Equipped { get; private set; }

    public RpgItem? Selected { get; private set; }

    internal int IndexOf(RpgItem item) => _items.IndexOf(item);

    internal void WriteSimulationState(BinaryWriter writer)
    {
        writer.Write(Equipped is null ? -1 : _items.IndexOf(Equipped));
        writer.Write(Selected is null ? -1 : _items.IndexOf(Selected));
        writer.Write(_pending is null ? -1 : _items.IndexOf(_pending));
        writer.Write(_items.Count);
        foreach (var item in _items) { item.WriteSimulationState(writer); }
    }

    internal RpgItem? Remove(string name)
    {
        var item = _items.FirstOrDefault(candidate => candidate.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (item is null)
        {
            return null;
        }

        Remove(item);
        return item;
    }

    internal bool Remove(RpgItem item)
    {
        if (!_items.Remove(item))
        {
            return false;
        }

        if (ReferenceEquals(Equipped, item))
        {
            Equipped = null;
        }

        if (ReferenceEquals(Selected, item))
        {
            Selected = null;
        }

        if (ReferenceEquals(_pending, item))
        {
            _pending = null;
        }

        return true;
    }

    public RpgGiveResult Give(RpgItem item)
    {
        var old = _items.FirstOrDefault(other => other.ItemType == item.ItemType);
        if (old is not null && old.Merge(item))
        {
            return new RpgGiveResult(true, null);
        }

        if (old is null)
        {
            _items.Add(item);
        }
        else
        {
            var index = _items.IndexOf(old);
            _items[index] = item;
            // ReviewV2 #137: замена перенаправляет все указатели инвентаря, как Remove их
            // сбрасывает; иначе Selected/_pending висят на старом объекте (встаёт перезарядка,
            // SelectRelative стартует с IndexOf(stale) = -1).
            if (ReferenceEquals(Equipped, old))
            {
                Equipped = item;
            }

            if (ReferenceEquals(Selected, old))
            {
                Selected = item;
            }

            if (ReferenceEquals(_pending, old))
            {
                _pending = item;
            }
        }

        return new RpgGiveResult(true, old);
    }

    public bool Select(int itemType, RpgChar owner, bool forced = false)
    {
        // ReviewV4 #242 (#180): loops instead of LINQ - the AI selects its ammunition every tick
        // (CharacterObject.AiSelectAmmo), and the lambdas over itemType and owner cost 96 B a call.
        RpgItem? item = null;
        for (var i = 0; i < _items.Count; i++)
        {
            if (_items[i].ItemType == itemType) { item = _items[i]; break; }
        }

        if (item is null || ReferenceEquals(item, Selected ?? Equipped)
            || (item.Flags & (RpgItemFlags.Unselectable | RpgItemFlags.Removed)) != 0
            || (!forced && item.Flags.HasFlag(RpgItemFlags.ForceSelected))
            || (item.Flags.HasFlag(RpgItemFlags.NeedLink) && !HasLinked(item, owner, equipped: false))
            || (item.Flags.HasFlag(RpgItemFlags.NeedEquippedLink) && !HasLinked(item, owner, equipped: true)))
        {
            return false;
        }

        Selected = item;
        _pending = item;
        return true;
    }

    private static bool HasLinked(RpgItem item, RpgChar owner, bool equipped)
    {
        var types = item.LinkedItemTypes;
        for (var i = 0; i < types.Count; i++)
        {
            if (owner.Has(types[i], equipped)) { return true; }
        }

        return false;
    }

    internal void SelectFirst(RpgChar owner, RpgItem? except = null)
    {
        foreach (var item in _items)
        {
            if (!ReferenceEquals(item, except) && Select(item.ItemType, owner))
            {
                return;
            }
        }
    }

    internal void Unequip()
    {
        Equipped = Selected = _pending = null;
    }

    internal bool Switch()
    {
        if (_pending is null || ReferenceEquals(Equipped, _pending))
        {
            _pending = null;
            return false;
        }

        Equipped = _pending;
        _pending = null;
        return true;
    }
}

/// <summary>A model drawn with an item (ATTACHMODELn): its MODEL value and the attach point, −1 for none.</summary>
public readonly record struct ItemAttachModel(string? Model, int Point);

[Flags]
public enum RpgItemFlags
{
    None = 0,
    RenderQuantity = 0x1,
    NoViewModel = 0x2,
    EvolveClientTrail = 0x4,
    Equipped = 0x8,
    RpgModelFlags = 0x10,
    Aiming = 0x20,
    CanBlock = 0x40,
    ForceWalk = 0x80,
    Unselectable = 0x100,
    AutoAim = 0x200,
    AutoReload = 0x400,
    AutoActivate = 0x800,
    Useless = 0x1000,
    Activated = 0x2000,
    NeedAmmo = 0x4000,
    NeedLink = 0x8000,
    NeedEquippedLink = 0x10000,
    KeepAfterMission = 0x20000,
    UnloadOnUnequip = 0x40000,
    Removed = 0x80000,
    NoConsume = 0x100000,
    QuestItem = 0x200000,
    ForceSelected = 0x400000,
    TwoHanded = 0x800000,
    Consume = 0x1000000,
    Usable = 0x2000000,
}

/// <summary>The common keys and inventory behaviour of CRPG_Object_Item.</summary>
public class RpgItem(string name, string className) : RpgObject(name, className)
{
    private static readonly ImmutableArray<string> FlagNames =
    [
        "renderquantity", "noviewmodel", "evolveclienttrail", "__equipped__", "rpgmodelflags", "aiming", "canblock", "forcewalk",
        "unselectable", "autoaim", "autoreload", "autoactivate", "useless", "__activated__", "needammo", "needlink",
        "needequippedlink", "keepaftermission", "unloadonunequip", "__removed__", "noconsume", "questitem", "forceselected",
        "twohanded", "consume", "__usable__",
    ];
    private static readonly ImmutableArray<string> SkillNames =
        ["unarmed", "sword", "axe", "hammer", "crossbow", "bow", "dagger", "magic", "summon", "bomb"];

    public int ItemType { get; protected set; }
    public int Price { get; protected set; }
    public int NumItems { get; protected set; }
    public string IconSurface { get; protected set; } = "";
    public string AmmoSurface1 { get; protected set; } = "";
    public string AmmoSurface2 { get; protected set; } = "";
    // dm04:3 — конкретный спиральный ключ, а не универсальное уведомление о предмете.
    public string PickupMessage { get; protected set; } = "";
    public int MagazineSize { get; protected set; } = -1;
    public int ReloadTime { get; protected set; }
    public string? Model { get; protected set; }
    public int AttachRotationTrack { get; protected set; }
    public int AttachPoint { get; protected set; }
    public Vector3 AttachAngles { get; protected set; }
    public string? AnimationStance { get; protected set; }
    public string? AnimationAttack { get; protected set; }
    public string? AnimationReload { get; protected set; }
    public string? AnimationEquip { get; protected set; }
    public int EquipAnimationMidTime { get; protected set; } = 8;
    public string? SoundEquip { get; protected set; }
    public string? SoundUnequip { get; protected set; }
    public string? SoundCast { get; protected set; }
    public string? SoundPickup { get; protected set; }
    public string? SoundReload { get; protected set; }
    public string? SoundAnimation1 { get; protected set; }
    public string? SoundAnimation2 { get; protected set; }
    public string? SoundAnimation3 { get; protected set; }
    public string? SoundAnimation4 { get; protected set; }
    public RpgItemFlags Flags { get; protected set; }
    public float AnimationTimeScale { get; protected set; } = 1;
    public int MuzzleAttachPoint { get; protected set; } = 2;
    public string Skill { get; protected set; } = "unarmed";
    public string AiType { get; protected set; } = "";
    public List<int> LinkedItemTypes { get; } = [];

    public virtual byte Light => 255;

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(ItemType); writer.Write(NumItems); writer.Write((int)Flags);
        if (this is RpgAmmo ammo) { writer.Write(ammo.Loaded); }
    }

    /// <summary>
    /// ATTACHMODEL (= ATTACHMODEL0), ATTACHMODEL1, ATTACHMODEL2: the models drawn with the item in
    /// its matrix — a sword's DoubleTrail, a staff's light (GC:10131BF0, slots 1–3 of
    /// CAutoVar_AttachModel; research-carriers.md §A6, §D).
    /// </summary>
    public ItemAttachModel[] AttachModels { get; } = new ItemAttachModel[3];

    internal void Read(IReadOnlyList<RegistryNode> keys)
    {
        foreach (var key in keys)
        {
            if (ReadKey(key.Key.ToUpperInvariant(), key.Value))
            {
                continue;
            }
        }
    }

    protected virtual bool ReadKey(string key, string value)
    {
        if (key.StartsWith("ATTACHMODEL", StringComparison.Ordinal))
        {
            ReadAttachModel(key, value);
            return true;
        }

        switch (key)
        {
            case "AI_TYPE": AiType = value.Trim().ToUpperInvariant(); return true;
            case "ITEMTYPE": ItemType = KeyFlags.Number(value); return true;
            case "PRICE": Price = KeyFlags.Number(value); return true;
            case "NUMITEMS": NumItems = KeyFlags.Number(value); return true;
            case "ICONSURFACE": IconSurface = value.Trim(); return true;
            case "AMMOSURFACE1": AmmoSurface1 = value.Trim(); return true;
            case "AMMOSURFACE2": AmmoSurface2 = value.Trim(); return true;
            case "PICKUPMSG": PickupMessage = value.Trim(); return true;
            case "MAGAZINESIZE": MagazineSize = KeyFlags.Number(value); return true;
            case "RELOADTIME": ReloadTime = value.Trim().Equals("anim", StringComparison.OrdinalIgnoreCase) ? -1 : KeyFlags.Ticks(value); return true;
            case "MODEL": Model = value.Trim(); return true;
            case "ATTACHROTTRACK": AttachRotationTrack = KeyFlags.Number(value); return true;
            case "ATTACHPOINT": AttachPoint = KeyFlags.Number(value); return true;
            case "ATTACHANGLES": AttachAngles = ObjectPlacement.ParseVector(value); return true;
            case "ANIM_STANCE": AnimationStance = value.Trim(); return true;
            case "ANIM_ATTACK": AnimationAttack = value.Trim(); return true;
            case "ANIM_RELOAD": AnimationReload = value.Trim(); return true;
            case "ANIM_EQUIP": AnimationEquip = value.Trim(); return true;
            case "EQUIPANIM_MIDTIME": EquipAnimationMidTime = KeyFlags.Ticks(value); return true;
            case "SOUND_EQUIP": SoundEquip = value.Trim(); return true;
            case "SOUND_UNEQUIP": SoundUnequip = value.Trim(); return true;
            case "SOUND_CAST": SoundCast = value.Trim(); return true;
            case "SOUND_PICKUP": SoundPickup = value.Trim(); return true;
            case "SOUND_RELOAD": SoundReload = value.Trim(); return true;
            case "SOUND_ANIM1": SoundAnimation1 = value.Trim(); return true;
            case "SOUND_ANIM2": SoundAnimation2 = value.Trim(); return true;
            case "SOUND_ANIM3": SoundAnimation3 = value.Trim(); return true;
            case "SOUND_ANIM4": SoundAnimation4 = value.Trim(); return true;
            case "FLAGS": Flags = (RpgItemFlags)KeyFlags.Parse(value, FlagNames); return true;
            case "ANIMTIMESCALE": AnimationTimeScale = ObjectPlacement.ParseFloat(value); return true;
            case "MUZZLEATTACHPOINT": MuzzleAttachPoint = KeyFlags.Number(value); return true;
            case "SKILL":
                var skill = value.Trim();
                var skillIndex = KeyFlags.Number(skill);
                Skill = char.IsAsciiDigit(skill.FirstOrDefault()) && (uint)skillIndex < SkillNames.Length ? SkillNames[skillIndex] : skill;
                return true;
            case "LINKEDITEMTYPES":
                LinkedItemTypes.AddRange(value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(KeyFlags.Number));
                return true;
            default: return false;
        }
    }

    // GC:100D4510 (the ATTACHMODEL branch): the slot is the number after the key plus one, 1…3, the
    // others are taken and dropped; the value is "point#model" or a model alone, whose point is −1.
    // The original fell back to the whole value when the part after '#' named no model; resources
    // here always number a name, so that fallback never comes.
    private void ReadAttachModel(string key, string value)
    {
        var slot = KeyFlags.Number(key[11..]) + 1;
        if (slot is < 1 or >= 4)
        {
            return;
        }

        var separator = value.IndexOf('#', StringComparison.Ordinal);
        var model = (separator < 0 ? value : value[(separator + 1)..]).Trim();
        var point = separator < 0 || model.Length == 0 ? -1 : KeyFlags.Number(value[..separator]);
        AttachModels[slot - 1] = new ItemAttachModel(model.Length == 0 ? value.Trim() : model, point);
    }

    public virtual bool Merge(RpgItem other)
    {
        if (!Flags.HasFlag(RpgItemFlags.NeedAmmo))
        {
            return false;
        }

        NumItems += other.NumItems;
        return true;
    }

    public virtual bool Activate(RpgChar owner, bool easyHealing = false)
    {
        if ((Flags & (RpgItemFlags.Activated | RpgItemFlags.Removed)) != 0)
        {
            return false;
        }

        Flags |= RpgItemFlags.Activated;
        return true;
    }

    public virtual bool UseOn(RpgChar owner, Action useTarget) => true;

    public virtual void Deactivate(RpgChar owner) => Flags &= ~RpgItemFlags.Activated;

    public bool ConsumeItem()
    {
        if (NumItems <= 0)
        {
            return false;
        }

        NumItems--;
        return true;
    }
}

public class RpgWeapon(string name, string className) : RpgItem(name, className)
{
    private readonly Dictionary<string, string> _burstKeys = [];
    private readonly Dictionary<string, string> _sniperKeys = [];
    private bool? _sniper;
    private float _magicLight;
    private float _magicLightFade;

    private bool HasMagicLight => ClassName.Equals("stafffire", StringComparison.OrdinalIgnoreCase)
        || ClassName.Equals("staffsummon", StringComparison.OrdinalIgnoreCase);

    // ReviewV2 #138: арбалеты — RPGCLASS summon с AI_TYPE RANGED_CROSSBOW
    // (шаблон template_weapon_crossbow, heavy переопределяет bow); прежняя проверка
    // ClassName оставлена для совместимости шаблонов.
    public bool IsCrossbow => ClassName.Equals("crossbow", StringComparison.OrdinalIgnoreCase)
        || AiType.Equals("RANGED_CROSSBOW", StringComparison.OrdinalIgnoreCase);
    public bool IsBow => ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase)
        || AiType.Equals("RANGED_BOW", StringComparison.OrdinalIgnoreCase);

    public override byte Light => HasMagicLight ? (byte)(_magicLight * 255) : base.Light;

    public override void WriteSimulationState(BinaryWriter writer)
    {
        base.WriteSimulationState(writer);
        writer.Write(_magicLight); writer.Write(_magicLightFade);
        writer.Write(_sniper.HasValue); if (_sniper is { } sniper) { writer.Write(sniper); }
    }

    /// <summary>100BDEA0: посох разгорается в DarkZone, гаснет вне неё; 100C15B0 отдаёт байт.</summary>
    public void TickLight(bool dark)
    {
        if (!HasMagicLight) { return; }
        _magicLight = _magicLightFade <= 0 ? dark ? 1 : 0
            : Math.Clamp((float)(_magicLight + (dark ? 0.05 : -0.05) / _magicLightFade), 0, 1);
    }

    public int Damage { get; private set; }
    public DamageType DamageType { get; private set; }
    public string? DamageEffect { get; private set; }
    public string? Spawn { get; private set; }
    public string? SpawnEffect { get; private set; }
    public float StartOffset { get; private set; }
    public int SummonDelay { get; private set; }
    public float Range { get; private set; } = 1000;
    public float MoveBack { get; private set; }
    public int MinimumProjectiles { get; private set; } = 1;
    public int MaximumProjectiles { get; private set; } = 1;
    public float HeadingSpread { get; private set; }
    public float PitchSpread { get; private set; }
    public float XSpread { get; private set; } = 0.1f;
    public float YSpread { get; private set; } = 0.1f;
    public float XOffset { get; private set; }
    public float YOffset { get; private set; } = 0.5f;
    public float SpreadUnity { get; private set; } = 0.8f;
    public float ColumnSpread { get; private set; } = 5;
    public float VelocitySpread { get; private set; } = 0.1f;
    public float QuickShotFraction { get; private set; } = 0.5f;
    public int QuickShotReleaseTime { get; private set; } = 6;
    public int ChargeStart { get; private set; }
    public int ChargeEnd { get; private set; } = 100;
    public int ChargeHold { get; private set; } = 60;
    public int MaximumLoadedArrows { get; private set; } = 10;
    public int LongThrowThreshold { get; private set; } = 10;
    public int QuickSummonDelay { get; private set; }
    public int Chunks { get; private set; } = 1;
    public string? SoundLrp { get; private set; }
    public float Scatter { get; private set; }
    public float RangedImpactForce { get; private set; }
    public string? EndSpawn { get; private set; }
    public string? Attack { get; private set; }
    public string? AttackEffect { get; private set; }
    public string? Shield { get; private set; }
    public string? SoundShieldImpact { get; private set; }
    public string? Shockwave { get; private set; }
    public int AttackManaCost { get; private set; }
    public int ShieldManaCost { get; private set; }
    public string ShieldIconSurface { get; private set; } = "";
    public int ShockwaveManaCost { get; private set; }
    public int AttackReloadTime { get; private set; }
    public int ShieldReloadTime { get; private set; }
    public int ShockwaveReloadTime { get; private set; }
    public int ShockwaveStallTime { get; private set; }
    public int ShockwaveDelay { get; private set; }
    public int AttackDamage { get; private set; }
    public DamageType AttackDamageType { get; private set; }
    public int ShockwaveDamage { get; private set; }
    public DamageType ShockwaveDamageType { get; private set; }
    public int ShieldDuration { get; private set; }
    public int ShieldManaDrawDelay { get; private set; }
    public int ManaRegenDelay { get; private set; }
    public int ManaRegenRate { get; private set; }
    public int ManaRegenAmount { get; private set; }
    public string? Summon { get; private set; }
    public int SummonManaCost { get; private set; }
    public int SummonReloadTime { get; private set; }
    public int SummonStallTime { get; private set; }
    public int SummonDelayTicks { get; private set; }
    public int SummonThreshold { get; private set; } = 12;
    public string? SummonFail { get; private set; }
    /// <summary>
    /// The staves' ATTACK_, SHOCKWAVE_ and SUMMON_CAMERASHAKE, "strength, seconds, speed" (StaffFire
    /// 100C0BF0, StaffSummon): what their 0x1011 to the owner carries. The original put them where
    /// the handler does not look and every staff shook by the defaults; Р15 (5.2 row 10, 5.7 row 8)
    /// sends the keys. Null without the key: the defaults, as the original.
    /// </summary>
    public CameraShakeInfo? AttackShake { get; private set; }

    public CameraShakeInfo? ShockwaveShake { get; private set; }

    public CameraShakeInfo? SummonShake { get; private set; }
    public float SummonMinimumRange { get; private set; }
    public float SummonMaximumRange { get; private set; } = 256;
    public float SummonMargin { get; private set; }
    public int MaximumCompanions { get; private set; } = 1;
    public int CompanionDuration { get; private set; }
    public float SphereRadius { get; private set; } = 8;
    public float SphereForce { get; private set; }
    public float Zoom1 { get; private set; } = 1.5f;
    public float Zoom2 { get; private set; } = 3;

    public void UseBowMode(bool sniper)
    {
        if (_sniper == sniper)
        {
            return;
        }

        _sniper = sniper;
        foreach (var (key, value) in sniper ? _sniperKeys : _burstKeys)
        {
            ReadKey(key, value);
        }
    }

    /// <summary>Анимации помощников CBurstBow/CSniperBow из исходных ключей режима.</summary>
    public string? BowAnimation(string action, bool crouching)
    {
        var keys = _sniper == true ? _sniperKeys : _burstKeys;
        var key = "ANIM_" + action;
        return keys.GetValueOrDefault(key + (crouching ? "_CROUCH" : "_STAND")) ?? keys.GetValueOrDefault(key);
    }

    public string? BowSound(string action) => (_sniper == true ? _sniperKeys : _burstKeys).GetValueOrDefault("SOUND_" + action);

    private static CameraShakeInfo Shake(string value)
    {
        var shake = ObjectPlacement.ParseVector(value);
        return new CameraShakeInfo(0, shake.X, shake.Y, shake.Z);
    }

    protected override bool ReadKey(string key, string value)
    {
        if (ClassName.Equals("bow", StringComparison.OrdinalIgnoreCase)
            && (key.StartsWith("BURST_", StringComparison.Ordinal) || key.StartsWith("SNIPER_", StringComparison.Ordinal)))
        {
            var sniper = key.StartsWith("SNIPER_", StringComparison.Ordinal);
            (sniper ? _sniperKeys : _burstKeys)[key[(sniper ? 7 : 6)..]] = value;
            if (!sniper)
            {
                ReadKey(key[6..], value);
            }

            return true;
        }

        switch (key)
        {
            case "MAGICLIGHT_FADEDURATION": _magicLightFade = ObjectPlacement.ParseFloat(value); return true;
            case "DAMAGE":
                var fields = value.Split(',');
                Damage = KeyFlags.Number(fields[0]);
                if (fields.Length > 1)
                {
                    DamageType = (DamageType)KeyFlags.Parse(fields[1], DamageTypes.Names);
                }

                return true;
            case "DAMAGETYPE":
                DamageType = (DamageType)KeyFlags.Parse(value, DamageTypes.Names);
                return true;
            case "DAMAGE_EFFECT":
                DamageEffect = value.Trim();
                return true;
            case "SPAWN": case "PROJECTILE": Spawn = value.Trim(); return true;
            case "SPAWNEFFECT": case "EFFECT": SpawnEffect = value.Trim(); return true;
            case "STARTOFFSET": StartOffset = ObjectPlacement.ParseFloat(value); return true;
            case "SUMMONDELAY": SummonDelay = KeyFlags.Ticks(value); return true;
            case "RANGE": Range = ObjectPlacement.ParseFloat(value); return true;
            case "MOVEBACK": MoveBack = ObjectPlacement.ParseFloat(value); return true;
            case "MINPROJECTILES": MinimumProjectiles = KeyFlags.Number(value); return true;
            case "MAXPROJECTILES": MaximumProjectiles = KeyFlags.Number(value); return true;
            case "HEADINGSPREAD": HeadingSpread = ObjectPlacement.ParseFloat(value) / 360; return true;
            case "PITCHSPREAD": PitchSpread = ObjectPlacement.ParseFloat(value) / 360; return true;
            case "XSPREAD": XSpread = ObjectPlacement.ParseFloat(value); return true;
            case "YSPREAD": YSpread = ObjectPlacement.ParseFloat(value); return true;
            case "XOFFSET": XOffset = ObjectPlacement.ParseFloat(value); return true;
            case "YOFFSET": YOffset = ObjectPlacement.ParseFloat(value); return true;
            case "SPREADUNITY": SpreadUnity = ObjectPlacement.ParseFloat(value); return true;
            case "COLUMNSPREAD": ColumnSpread = ObjectPlacement.ParseFloat(value); return true;
            case "VELOCITYSPREAD": VelocitySpread = ObjectPlacement.ParseFloat(value); return true;
            case "QUICKSHOT_VELOCITYFRACTION": case "QUICKSHOT_VELOCITYUFRACTION": QuickShotFraction = ObjectPlacement.ParseFloat(value); return true;
            case "QUICKSHOT_RELEASETIME": QuickShotReleaseTime = KeyFlags.Ticks(value); return true;
            case "CHARGE_START": case "SUBCHARGEANIMSTART": ChargeStart = KeyFlags.Ticks(value); return true;
            case "CHARGE_HOLD": case "SUBCHARGEANIMHOLD": ChargeHold = KeyFlags.Ticks(value); return true;
            case "CHARGE_END": case "SUBCHARGEANIMEND": ChargeEnd = KeyFlags.Ticks(value); return true;
            case "MAXLOADEDARROWS": MaximumLoadedArrows = Math.Max(1, KeyFlags.Number(value)); return true;
            case "LONGTHROWTHRESHOLD": LongThrowThreshold = KeyFlags.Ticks(value); return true;
            case "QUICKSUMMONDELAY": QuickSummonDelay = KeyFlags.Ticks(value); return true;
            case "CHUNKS": Chunks = Math.Max(1, KeyFlags.Number(value)); return true;
            case "SOUND_LRP": SoundLrp = value.Trim(); return true;
            case "SCATTER": Scatter = ObjectPlacement.ParseFloat(value); return true;
            case "IMPACTFORCE": RangedImpactForce = ObjectPlacement.ParseFloat(value); return true;
            case "ENDSPAWN": EndSpawn = value.Trim(); return true;
            case "ATTACK": Attack = value.Trim(); return true;
            case "ATTACKEFFECT": AttackEffect = value.Trim(); return true;
            case "SHIELD": Shield = value.Trim(); return true;
            case "SOUND_SHIELDIMPACT": SoundShieldImpact = value.Trim(); return true;
            case "SHOCKWAVE": Shockwave = value.Trim(); return true;
            case "ATTACK_MANACOST": AttackManaCost = KeyFlags.Number(value); return true;
            case "SHIELD_MANACOST": ShieldManaCost = KeyFlags.Number(value); return true;
            case "SHIELD_ICONSURFACE": ShieldIconSurface = value.Trim(); return true;
            case "SHOCKWAVE_MANACOST": ShockwaveManaCost = KeyFlags.Number(value); return true;
            case "ATTACK_RELOADTIME": AttackReloadTime = KeyFlags.Ticks(value); return true;
            case "SHIELD_RELOADTIME": ShieldReloadTime = KeyFlags.Ticks(value); return true;
            case "SHOCKWAVE_RELOADTIME": ShockwaveReloadTime = KeyFlags.Ticks(value); return true;
            case "SHOCKWAVE_STALLTIME": ShockwaveStallTime = KeyFlags.Ticks(value); return true;
            case "SHOCKWAVE_DELAY": ShockwaveDelay = KeyFlags.Ticks(value); return true;
            case "ATTACK_DAMAGE":
                EffectKeys.Damage(value, out var attackDamage, out var attackType, out _);
                AttackDamage = attackDamage;
                AttackDamageType = attackType;
                return true;
            case "SHOCKWAVE_DAMAGE":
                EffectKeys.Damage(value, out var waveDamage, out var waveType, out _);
                ShockwaveDamage = waveDamage;
                ShockwaveDamageType = waveType;
                return true;
            case "SHIELD_DURATION": ShieldDuration = KeyFlags.Ticks(value); return true;
            case "SHIELD_MANADRAWDELAY": ShieldManaDrawDelay = KeyFlags.Ticks(value); return true;
            case "MANAREG_DELAY": ManaRegenDelay = KeyFlags.Ticks(value); return true;
            case "MANAREG_RATE": ManaRegenRate = KeyFlags.Ticks(value); return true;
            case "MANAREG_AMOUNT": ManaRegenAmount = KeyFlags.Number(value); return true;
            case "SUMMON": Summon = value.Trim(); return true;
            case "SUMMON_MANACOST": SummonManaCost = KeyFlags.Number(value); return true;
            case "SUMMON_RELOADTIME": SummonReloadTime = KeyFlags.Ticks(value); return true;
            case "SUMMON_STALLTIME": SummonStallTime = KeyFlags.Ticks(value); return true;
            case "SUMMON_DELAY": SummonDelayTicks = KeyFlags.Ticks(value); return true;
            case "SUMMON_THRESHOLD": SummonThreshold = KeyFlags.Ticks(value); return true;
            case "SUMMONFAIL": SummonFail = value.Trim(); return true;
            case "ATTACK_CAMERASHAKE": AttackShake = Shake(value); return true;
            case "SHOCKWAVE_CAMERASHAKE": ShockwaveShake = Shake(value); return true;
            case "SUMMON_CAMERASHAKE": SummonShake = Shake(value); return true;
            case "SUMMON_MINRANGE": SummonMinimumRange = ObjectPlacement.ParseFloat(value); return true;
            case "SUMMON_MAXRANGE": SummonMaximumRange = ObjectPlacement.ParseFloat(value); return true;
            case "SUMMON_MARGIN": SummonMargin = ObjectPlacement.ParseFloat(value); return true;
            case "SUMMON_MAXCOMPANIONS": case "SUMMON_MAXCOMPISAR": MaximumCompanions = Math.Max(1, KeyFlags.Number(value)); return true;
            case "SUMMON_COMPANIONDURATION": case "SUMMON_COMPISDURATION": CompanionDuration = KeyFlags.Ticks(value); return true;
            case "HITRADIUS": case "HITRADUIS": SphereRadius = ObjectPlacement.ParseFloat(value); return true;
            case "FORCE": SphereForce = ObjectPlacement.ParseFloat(value); return true;
            case "ZOOM1": Zoom1 = ObjectPlacement.ParseFloat(value); return true;
            case "ZOOM2": Zoom2 = ObjectPlacement.ParseFloat(value); return true;
            default:
                return base.ReadKey(key, value);
        }
    }
}

public readonly record struct MeleeAttack(string Animation, int Next);

public class RpgMelee(string name, string className) : RpgWeapon(name, className)
{
    private readonly Dictionary<int, MeleeAttack> _attacks = [];
    private readonly Dictionary<int, float> _multipliers = [];

    public IReadOnlyDictionary<int, MeleeAttack> Attacks => _attacks;
    public int NumBasic { get; private set; } = 1;
    public int NumForward { get; private set; }
    public int ComboTimeGap { get; private set; } = 6;
    public int StunDuration { get; private set; } = 10;
    public float ImpactForce { get; private set; }
    public string? SoundHitWorld { get; private set; }
    public string? SoundHitCharacter { get; private set; }
    public string? SoundSwing { get; private set; }
    public string? SpawnHit { get; private set; }
    public string? SpawnHitPlayer { get; private set; }
    public string? SpawnSpecial { get; private set; }

    public float Multiplier(int combo) => _multipliers.GetValueOrDefault(combo, 1);

    protected override bool ReadKey(string key, string value)
    {
        if (key.StartsWith("MELEE_ATTACK", StringComparison.Ordinal)
            && int.TryParse(key.AsSpan(12), out var attack))
        {
            var comma = value.LastIndexOf(',');
            _attacks[attack] = new MeleeAttack((comma < 0 ? value : value[..comma]).Trim(),
                comma < 0 ? 0 : KeyFlags.Number(value[(comma + 1)..]));
            return true;
        }

        if (key.StartsWith("MELEE_COMBOMULTIPLIER", StringComparison.Ordinal)
            && int.TryParse(key.AsSpan(21), out var combo))
        {
            _multipliers[combo] = ObjectPlacement.ParseFloat(value);
            return true;
        }

        switch (key)
        {
            case "MELEE_NUMBASIC": NumBasic = KeyFlags.Number(value); return true;
            case "MELEE_NUMFWD": NumForward = KeyFlags.Number(value); return true;
            case "MELEE_COMBOTIMEGAP": ComboTimeGap = KeyFlags.Ticks(value); return true;
            case "MELEE_STUNDURATION": StunDuration = KeyFlags.Ticks(value); return true;
            case "IMPACTFORCE": ImpactForce = ObjectPlacement.ParseFloat(value); return true;
            case "SOUND_HITWORLD": SoundHitWorld = value.Trim(); return true;
            case "SOUND_HITCHAR": SoundHitCharacter = value.Trim(); return true;
            case "SOUND_SWING": SoundSwing = value.Trim(); return true;
            case "SPAWN_HIT": SpawnHit = value.Trim(); return true;
            case "SPAWN_HITPLAYER": SpawnHitPlayer = value.Trim(); return true;
            case "SPAWN_SPECIAL": SpawnSpecial = value.Trim(); return true;
            default: return base.ReadKey(key, value);
        }
    }
}

public sealed class RpgUnarmed(string name, string className) : RpgMelee(name, className)
{
    public float HitRadius { get; private set; } = 8;

    protected override bool ReadKey(string key, string value)
    {
        if (key is "HITRADIUS" or "HITRADUIS")
        {
            HitRadius = ObjectPlacement.ParseFloat(value);
            return true;
        }

        return base.ReadKey(key, value);
    }
}

public sealed class RpgShield(string name, string className) : RpgItem(name, className)
{
    public string? AnimationBlockStanding { get; private set; }
    public string? AnimationBlockCrouching { get; private set; }
    public string? SoundBlock { get; private set; }
    public float BlockCosine { get; private set; } = -1;
    public int BlockStunDuration { get; private set; } = 7;
    public int BlockStunAttackerDuration { get; private set; } = 8;

    protected override bool ReadKey(string key, string value)
    {
        switch (key)
        {
            case "ANIM_BLOCK0": AnimationBlockStanding = value.Trim(); return true;
            case "ANIM_BLOCK1": AnimationBlockCrouching = value.Trim(); return true;
            case "SOUND_BLOCK": SoundBlock = value.Trim(); return true;
            case "BLOCK_AREA": BlockCosine = MathF.Cos(ObjectPlacement.ParseFloat(value) * MathF.PI / 360); return true;
            case "BLOCK_STUNDURATION": BlockStunDuration = KeyFlags.Ticks(value); return true;
            case "BLOCK_STUNATTACKERDURATION": BlockStunAttackerDuration = KeyFlags.Ticks(value); return true;
            default: return base.ReadKey(key, value);
        }
    }
}

public sealed class RpgPotion(string name, string className) : RpgItem(name, className)
{
    public int Health { get; private set; }

    // ReviewV2 #136: rpg.md — POTION_HEALTH x1,5 на лёгкой сложности (целочисленная
    // математика оригинала: усечение, как у комбо-множителей).
    internal static int PotionHeal(int amount, bool easy) => easy ? (amount * 3) / 2 : amount;

    public override bool Merge(RpgItem other)
    {
        if (other is not RpgPotion) return false;
        NumItems += other.NumItems;
        return true;
    }

    public override bool Activate(RpgChar owner, bool easyHealing = false)
    {
        var health = owner.Attribute("health");
        var maximum = owner.Attribute("maxhealth").Current;
        if (health.Current >= maximum || NumItems <= 0 || !base.Activate(owner)) return false;
        health.Current = Math.Min(maximum, health.Current + PotionHeal(Health, easyHealing));
        if (!Flags.HasFlag(RpgItemFlags.NoConsume))
        {
            ConsumeItem();
            if (NumItems == 0) owner.RemoveItem(this);
        }

        Deactivate(owner);
        return true;
    }

    protected override bool ReadKey(string key, string value)
    {
        if (key == "POTION_HEALTH")
        {
            Health = KeyFlags.Number(value);
            return true;
        }

        return base.ReadKey(key, value);
    }
}

public sealed class RpgCoin(string name, string className) : RpgItem(name, className)
{
    public int Coins { get; private set; } = 20;

    protected override bool ReadKey(string key, string value)
    {
        if (key == "NUMCOIN")
        {
            Coins = KeyFlags.Number(value);
            return true;
        }

        return base.ReadKey(key, value);
    }
}

public sealed class RpgPickup(string name, string className) : RpgItem(name, className)
{
    public bool DontDestroy { get; private set; }
    public string? CombineTo { get; private set; }
    public List<int> CombineFrom { get; } = [];

    protected override bool ReadKey(string key, string value)
    {
        if (key == "DONTDESTROY")
        {
            DontDestroy = KeyFlags.Number(value) != 0;
            return true;
        }

        if (key == "COMBINETO")
        {
            CombineTo = value.Trim();
            return true;
        }

        if (key == "COMBINEFROM")
        {
            CombineFrom.AddRange(value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(KeyFlags.Number));
            return true;
        }

        return base.ReadKey(key, value);
    }

    public override bool UseOn(RpgChar owner, Action useTarget)
    {
        useTarget();
        return DontDestroy;
    }

    public RpgItem? Combine(RpgChar owner, RpgFactory factory) => Combine([owner], factory, null);

    /// <summary>
    /// 100CAF00: the part names its result (COMBINETO); the result lists the part types it is made of
    /// (COMBINEFROM: pickup_gp_full has 0x192,0x193,0x194, the parts carry only COMBINETO). The parts
    /// are gathered from the holders, the picker first: each is taken from the first holder that has
    /// it. In coop the parts of Mines_of_Ungard's charge can be spread over the party (decisions.md
    /// 57); the original has one holder. <paramref name="donors"/> gets every holder that gave a part.
    /// </summary>
    public RpgItem? Combine(IReadOnlyList<RpgChar> holders, RpgFactory factory, ICollection<RpgChar>? donors)
    {
        if (CombineTo is not { Length: > 0 } || factory.Create(CombineTo) is not RpgPickup result
            || result.CombineFrom.Count == 0)
        {
            return null;
        }

        var parts = new List<(RpgChar Holder, RpgItem Part)>(result.CombineFrom.Count);
        foreach (var type in result.CombineFrom)
        {
            var found = holders.Select(holder => (Holder: holder, Part: holder.FindItem(type)))
                .FirstOrDefault(entry => entry.Part is not null);
            if (found.Part is null)
            {
                return null;
            }

            parts.Add((found.Holder, found.Part));
        }

        foreach (var (holder, part) in parts)
        {
            holder.RemoveItem(part);
            if (donors is not null && !donors.Contains(holder)) { donors.Add(holder); }
        }

        return result;
    }
}

public sealed class RpgAmmo(string name, string className) : RpgItem(name, className)
{
    public int MaxItems { get; private set; }
    public string? Spawn { get; private set; }
    public int Loaded { get; private set; }

    protected override bool ReadKey(string key, string value)
    {
        if (key == "MAXITEMS")
        {
            MaxItems = KeyFlags.Number(value);
            return true;
        }

        if (key == "SPAWN")
        {
            Spawn = value.Trim();
            return true;
        }

        return base.ReadKey(key, value);
    }

    public override bool Merge(RpgItem other)
    {
        if (other is not RpgAmmo)
        {
            return false;
        }

        NumItems = MaxItems > 0 ? Math.Min(MaxItems, NumItems + other.NumItems) : NumItems + other.NumItems;
        return true;
    }

    public bool Load(int capacity)
    {
        var count = Math.Min(Math.Max(0, capacity - Loaded), NumItems);
        Loaded += count;
        NumItems -= count;
        return count > 0;
    }

    public bool Fire()
    {
        if (Loaded <= 0)
        {
            return false;
        }

        Loaded--;
        return true;
    }

    public bool Consume()
    {
        if (NumItems <= 0)
        {
            return false;
        }

        NumItems--;
        return true;
    }

    public void Refill()
    {
        NumItems += Loaded;
        Loaded = 0;
    }
}
