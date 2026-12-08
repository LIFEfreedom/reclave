using System.Globalization;
using Reclave.Formats.Registry;

namespace Reclave.Game;

public sealed record CampaignItem(string Id, int Type, int Price, int Quantity, string Icon, string Model, bool KeepAfterMission)
{
    public string Name => "§LITEMNAME_" + LocalizationId;
    public string Description => "§LITEMDESC_" + LocalizationId;

    private string LocalizationId
    {
        get
        {
            var name = RpgItemNames.Resolve(Id).ToUpperInvariant();
            var separator = name.LastIndexOf('_');
            // Наборы болтов/стрел/зелий имеют общий ключ строки; количество передаётся как §p0.
            return separator >= 0 && int.TryParse(name.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out _)
                ? name[..separator] : name;
        }
    }
}

/// <summary>Оригинальный бюджет GOLD минус цены ITEMS; списки предметов у клиентов независимы.</summary>
public sealed class CampaignEquipment(TemplateLibrary templates)
{
    private readonly Dictionary<string, CampaignItem?> _items = new(StringComparer.OrdinalIgnoreCase);

    public CampaignItem? Item(string name)
    {
        if (_items.TryGetValue(name, out var item)) { return item; }
        var template = RpgItemNames.Resolve(name);
        if (templates.Find(template) is null) { _items[name] = null; return null; }
        var request = new RegistryNode(name, ""); request.SetValue("CLASSNAME", template);
        var keys = templates.Evaluate(request);
        var type = Number(keys.GetValue("ITEMTYPE")); var price = Number(keys.GetValue("PRICE"));
        var quantity = Number(keys.GetValue("NUMITEMS"));
        if (type is < 0 or >= 1024 || price < 0 || quantity < 0) { throw new InvalidDataException($"Неверные параметры предмета '{name}'."); }
        item = new CampaignItem(name, type, price, quantity, keys.GetValue("ICONSURFACE") ?? "", keys.GetValue("MODEL") ?? "",
            (keys.GetValue("FLAGS") ?? "").Split([',', '+', ' '], StringSplitOptions.RemoveEmptyEntries).Contains("keepaftermission", StringComparer.OrdinalIgnoreCase));
        _items[name] = item;
        return item;
    }

    public IReadOnlyList<CampaignItem> Owned(CampaignProgress progress, int slot) =>
        [.. progress.PlayerItems(slot).Select(name => Item(name) ?? throw new InvalidDataException($"Неизвестный сохранённый предмет '{name}'."))];

    public IReadOnlyList<CampaignItem> Available(CampaignProgress progress, int slot) =>
        [.. (progress.CharacterState(progress.PlayerCharacter(slot))?.Find("AVAILABLEITEMS")?.Children ?? [])
            .Where(c => c.Value.Length == 0 || progress.IsOpen(c.Value)).Select(c => Item(c.Key) ?? throw new InvalidDataException($"Неизвестный доступный предмет '{c.Key}'."))];

    public void Validate(CampaignProgress progress, TemplateLibrary heroes)
    {
        var state = progress.SaveState();
        var characters = (state.Find("CHARACTERS")?.Children ?? []).Concat(
            (state.Find("PLAYERS")?.Children ?? []).SelectMany(p => p.Find("CHARACTERS")?.Children ?? []));
        foreach (var character in characters)
        {
            var model = "Player_" + character.Key;
            if (heroes.Find(model) is null) { throw new InvalidDataException($"Нет шаблона героя '{model}'."); }
            foreach (var node in (character.Find("ITEMS")?.Children ?? []).Concat(character.Find("AVAILABLEITEMS")?.Children ?? []))
            {
                var item = Item(node.Key) ?? throw new InvalidDataException($"Неизвестный предмет '{node.Key}'.");
                if (item.Type >> 8 != 2) { continue; }
                if (item.Quantity > 3) { throw new InvalidDataException($"Неверный уровень брони '{node.Key}'."); }
                var armour = model + (item.Quantity > 0 ? "A" + item.Quantity.ToString(CultureInfo.InvariantCulture) : "");
                if (heroes.Find(armour) is null) { throw new InvalidDataException($"Нет шаблона героя '{armour}'."); }
            }
        }
    }

    public int FreeGold(CampaignProgress progress, int slot) => (int)Math.Clamp((long)progress.Gold - Owned(progress, slot).Sum(i => (long)i.Price), int.MinValue, int.MaxValue);

    public bool Buy(CampaignProgress progress, int slot, string id)
    {
        var item = Available(progress, slot).FirstOrDefault(i => i.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (item is null || item.Type >> 8 == 2 && item.Quantity > 3) { return false; }
        var owned = Owned(progress, slot);
        var old = owned.FirstOrDefault(i => i.Type == item.Type);
        if ((long)FreeGold(progress, slot) + (old?.Price ?? 0) < item.Price) { return false; }
        progress.SetPlayerItems(slot, owned.Where(i => i.Type != item.Type).Select(i => i.Id).Append(item.Id));
        return true;
    }

    public static bool Sell(CampaignProgress progress, int slot, string id)
    {
        var names = progress.PlayerItems(slot);
        if (!names.Contains(id, StringComparer.OrdinalIgnoreCase)) { return false; }
        progress.SetPlayerItems(slot, names.Where(i => !i.Equals(id, StringComparison.OrdinalIgnoreCase)));
        return true;
    }

    public string PlayerTemplate(CampaignProgress progress, int slot)
    {
        var level = Owned(progress, slot).FirstOrDefault(i => i.Type >> 8 == 2)?.Quantity ?? 0;
        return "Player_" + progress.PlayerCharacter(slot) + (level > 0 ? "A" + level.ToString(CultureInfo.InvariantCulture) : "");
    }

    private static int Number(string? value) => string.IsNullOrWhiteSpace(value) ? 0 :
        value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? int.Parse(value.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
        : int.Parse(value, CultureInfo.InvariantCulture);
}

/// <summary>Ошибочные имена оригинальных ресурсов, уже поддерживаемые RPG ремейка.</summary>
public static class RpgItemNames
{
    public static string Resolve(string name) => name.ToLowerInvariant() switch
    {
        "weapon_hammer_heavymoringstar" => "weapon_hammer_heavymorningstar",
        "item_shield_scutum_b" => "item_shield_ancient",
        "item_shield_scutum_r" => "item_shield_ancient2",
        _ => name,
    };
}
