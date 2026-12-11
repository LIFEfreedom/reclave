using System.Collections.Immutable;
using System.Globalization;
using Reclave.Engine;
using Reclave.Formats.Registry;

namespace Reclave.Game;

/// <summary>The sides of the arena's choice: the heroes of the light or the dark campaign.</summary>
public enum ArenaSide { Light, Dark }

/// <summary>What a player of the arena plays: the side, the hero and the items.</summary>
public sealed record ArenaChoice(ArenaSide Side, string Hero, ImmutableArray<string> Items)
{
    public override string ToString() => string.Join(' ', [Side.ToString(), Hero, .. Items]);
}

/// <summary>
/// The arena's choice of a character (owner, 2026-11-30; decisions.md 44): the heroes of the light
/// and the dark campaign as their new game lists them, with every item the campaign could ever give
/// them and no gold. The campaign's NPCs are not offered (owner, 2026-12-03). Server and client read
/// the same install, so the client lists what the server will accept.
/// </summary>
public sealed class ArenaLoadouts
{
    /// <summary>The window ENTERWINDOW names in Sv.xrg, the arena's choice.</summary>
    public const string Window = "selectclass";

    /// <summary>The client's variable that says it shows the window; a client without it enters at once (bots, tests, --model).</summary>
    public const string WindowVariable = "SELECTCLASS";

    private readonly CampaignDefinition _definition;
    private readonly TemplateLibrary _templates;
    private readonly CampaignEquipment _equipment;
    private readonly Dictionary<ArenaSide, ImmutableArray<string>> _heroes = [];
    private readonly Dictionary<(ArenaSide, string), ImmutableArray<CampaignItem>> _items = [];
    // The window draws these every frame: a template is evaluated once.
    private readonly Dictionary<string, int> _health = new(StringComparer.OrdinalIgnoreCase);

    public ArenaLoadouts(CampaignDefinition definition, TemplateLibrary templates, TemplateLibrary rpgTemplates)
    {
        _definition = definition;
        _templates = templates;
        _equipment = new CampaignEquipment(rpgTemplates);
    }

    /// <summary>
    /// The heroes of a side in the order of its new game that can be armed: a slot for a weapon
    /// (an ITEMSLOT below 0x100) with an item for it. The campaign's guests with only a potion slot —
    /// 9320, Golem, Feticia, Stonegnome — carry their weapon in the template, which the arena's
    /// equipment replaces, so they stood unarmed (owner, 2026-11-30).
    /// </summary>
    public ImmutableArray<string> Heroes(ArenaSide side)
    {
        if (_heroes.TryGetValue(side, out var heroes)) { return heroes; }
        heroes = [.. (NewGame(side)?.Find("CHARACTERS")?.Children ?? []).Select(c => c.Key)
            .Where(name => _templates.Find("Player_" + name) is not null
                && Slots(side, name).Any(slot => slot.Type < 0x100 && Items(side, name).Any(item => item.Type == slot.Type)))];
        _heroes[side] = heroes;
        return heroes;
    }

    /// <summary>Every item the campaign has for the hero (its first items and all it can earn).</summary>
    public ImmutableArray<CampaignItem> Items(ArenaSide side, string hero)
    {
        var key = (side, hero.ToUpperInvariant());
        if (_items.TryGetValue(key, out var items)) { return items; }
        // ReviewV10 H-8: the name comes from a client, so one the campaign lacks is not kept.
        if ((NewGame(side)?.Find("CHARACTERS")?.Children ?? []).FirstOrDefault(c => c.Key.Equals(hero, StringComparison.OrdinalIgnoreCase)) is not { } character) { return []; }
        var names = (character.Find("ITEMS")?.Children ?? []).Concat(character.Find("AVAILABLEITEMS")?.Children ?? []).Select(c => c.Key);
        items = [.. names.Select(_equipment.Item).OfType<CampaignItem>().Where(item => item.Type >> 8 != 2 || item.Quantity <= 3)
            .DistinctBy(item => item.Id, StringComparer.OrdinalIgnoreCase)];
        _items[key] = items;
        return items;
    }

    /// <summary>The hero's slots as Campaign.xrg's ITEMSLOT lists them: type, icon and the group's label.</summary>
    public ImmutableArray<(int Type, string Icon, string Label)> Slots(ArenaSide side, string hero, bool ammo = false)
    {
        if (_definition.Character(hero) is not { } character) { return []; }
        var slots = ImmutableArray.CreateBuilder<(int, string, string)>();
        var prefix = ammo ? "SUBSLOT" : "ITEMSLOT";
        for (var i = 0; character.GetValue(prefix + i.ToString(CultureInfo.InvariantCulture)) is { } value; i++)
        {
            var fields = value.Split(',', StringSplitOptions.TrimEntries);
            var icon = (fields.Length > 1 ? fields[1] : "").Split(':', 2);
            slots.Add((KeyFlags.Number(fields[0]), icon[0], icon.Length > 1 ? icon[1] : ""));
        }
        return slots.ToImmutable();
    }

    /// <summary>
    /// What a hero starts with when the player has not chosen yet: the dearest item of each type it
    /// can hold — the arena has no gold (owner, 2026-11-30).
    /// </summary>
    public ImmutableArray<string> DefaultItems(ArenaSide side, string hero)
    {
        var slotTypes = Slots(side, hero).Select(s => s.Type).Concat(Slots(side, hero, ammo: true).Select(s => s.Type)).ToHashSet();
        return [.. Items(side, hero).Where(item => slotTypes.Contains(item.Type)).GroupBy(item => item.Type)
            .Select(group => group.MaxBy(item => item.Price)!.Id)];
    }

    /// <summary>The template the choice plays, or null when the server must not accept it.</summary>
    public string? Template(ArenaChoice choice)
    {
        var hero = Heroes(choice.Side).FirstOrDefault(h => h.Equals(choice.Hero, StringComparison.OrdinalIgnoreCase));
        if (hero is null) { return null; }
        var available = Items(choice.Side, hero);
        var chosen = new List<CampaignItem>();
        foreach (var id in choice.Items)
        {
            if (available.FirstOrDefault(i => i.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) is not { } item
                || chosen.Any(c => c.Type == item.Type)) { return null; }
            chosen.Add(item);
        }
        var level = chosen.FirstOrDefault(i => i.Type >> 8 == 2)?.Quantity ?? 0;
        var template = "Player_" + hero + (level > 0 ? "A" + level.ToString(CultureInfo.InvariantCulture) : "");
        return _templates.Find(template) is null ? null : template;
    }

    /// <summary>
    /// The items the hero gets on top of its template: its fixed items, then the chosen ones, in the
    /// campaign's order (its ITEMS first, the purchases after).
    /// </summary>
    public ImmutableArray<string> Grants(ArenaChoice choice) =>
        [.. FixedItems(choice.Side, choice.Hero).Concat(choice.Items).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// The hero's first items (ITEMS) of a type no slot or sub-slot holds: the window cannot choose
    /// them, the campaign gives them always. The staves' shield on the right button is one —
    /// item_staff_shield, 0x109 — so the arena's mages had none.
    /// </summary>
    public ImmutableArray<string> FixedItems(ArenaSide side, string hero)
    {
        var slotTypes = Slots(side, hero).Select(s => s.Type).Concat(Slots(side, hero, ammo: true).Select(s => s.Type)).ToHashSet();
        var character = (NewGame(side)?.Find("CHARACTERS")?.Children ?? []).FirstOrDefault(c => c.Key.Equals(hero, StringComparison.OrdinalIgnoreCase));
        return [.. (character?.Find("ITEMS")?.Children ?? []).Select(c => _equipment.Item(c.Key)).OfType<CampaignItem>()
            .Where(item => !slotTypes.Contains(item.Type)).Select(item => item.Id).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The model a template draws, for the preview.</summary>
    public string Model(string template)
    {
        if (_templates.Find(template) is null) { return ""; }
        var request = new RegistryNode("", ""); request.SetValue("CLASSNAME", template);
        return _templates.Evaluate(request).GetValue("MODEL") ?? "";
    }

    /// <summary>The health a template gives (its RPGOBJECT's MAXHEALTH), for the hero's description.</summary>
    public int Health(string template)
    {
        if (_health.TryGetValue(template, out var health)) { return health; }
        health = RpgObject(template) is { } rpg ? KeyFlags.Number(rpg.GetValue("ATTRIB_MAXHEALTH") ?? rpg.GetValue("ATTRIB_HEALTH") ?? "0") : 0;
        _health[template] = health;
        return health;
    }

    private RegistryNode? RpgObject(string template)
    {
        if (_templates.Find(template) is null) { return null; }
        var request = new RegistryNode("", ""); request.SetValue("CLASSNAME", template);
        return _templates.Evaluate(request).Find("RPGOBJECT");
    }

    /// <summary>
    /// The arena's command for a choice: <c>loadout &lt;side&gt; &lt;hero&gt; [item…]</c>, an item by its
    /// place in <see cref="Items"/> — a hero with all its ammunition would not fit a line of
    /// 256 characters by name (ClientRules.MaxText); both ends read the same install.
    /// </summary>
    public string Command(ArenaChoice choice)
    {
        var items = Items(choice.Side, choice.Hero);
        var places = choice.Items.Select(id => Place(items, id))
            .Where(place => place >= 0).Select(place => place.ToString(CultureInfo.InvariantCulture));
        return string.Join(' ', ["loadout", choice.Side.ToString().ToLowerInvariant(), choice.Hero, .. places]);
    }

    private static int Place(ImmutableArray<CampaignItem> items, string id)
    {
        for (var i = 0; i < items.Length; i++) { if (items[i].Id.Equals(id, StringComparison.OrdinalIgnoreCase)) { return i; } }
        return -1;
    }

    /// <summary>Reads what <see cref="Command"/> wrote (the words after <c>loadout</c>); false for an unknown side or item.</summary>
    public bool TryParse(string argument, out ArenaChoice choice)
    {
        choice = new ArenaChoice(ArenaSide.Light, "", []);
        var words = argument.Split((char[])[' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length < 2) { return false; }
        if (!Enum.TryParse<ArenaSide>(words[0], ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed)) { return false; }
        var items = Items(parsed, words[1]);
        var ids = new List<string>();
        foreach (var word in words.Skip(2))
        {
            if (!int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var place) || place >= items.Length) { return false; }
            ids.Add(items[place].Id);
        }
        choice = new ArenaChoice(parsed, words[1], [.. ids]);
        return true;
    }

    private RegistryNode? NewGame(ArenaSide side) => side switch
    {
        ArenaSide.Light => _definition.NewGame("light", 0),
        ArenaSide.Dark => _definition.NewGame("dark", 0),
        _ => null,
    };
}
