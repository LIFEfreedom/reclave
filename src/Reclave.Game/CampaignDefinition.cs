using Reclave.Formats.Registry;

namespace Reclave.Game;

/// <summary>Данные кампании из установки; состояние прохождения хранится отдельно.</summary>
public sealed class CampaignDefinition
{
    private readonly RegistryNode _data;

    public CampaignDefinition(RegistryNode data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data.Clone();
        if (_data.Find("campaigns") is null || _data.Find("challenges") is null)
        { throw new InvalidDataException("В Campaign.xrg отсутствуют campaigns или challenges."); }
    }

    public static CampaignDefinition Load(string path) => new(RegistryText.Load(path));

    public RegistryNode? Campaign(string name) => _data.Find("campaigns")?.Find(name)?.Clone();

    public IReadOnlyList<RegistryNode> Challenges => _data.Find("challenges")!.Clone().Children;

    public RegistryNode? Location(string name) => _data.Find("locations")?.Find(name)?.Clone();

    public RegistryNode? Character(string name) => _data.Find("characters")?.Find(name)?.Clone();

    public RegistryNode? Challenge(string id, string? character = null)
    {
        if (_data.Find("challenges")?.Find(id) is not { } original) { return null; }
        var result = original.Clone();
        if (character is not null)
        {
            var variant = original.FindAll("character").FirstOrDefault(node => node.Value.Split('+', StringSplitOptions.TrimEntries)
                .Contains(character, StringComparer.OrdinalIgnoreCase));
            if (original.Find("character") is not null && variant is null) { return null; }
            if (variant is not null)
            {
                foreach (var key in variant.Children)
                {
                    var index = result.IndexOf(key.Key);
                    if (index < 0) { result.Add(key.Clone()); }
                    else { result.SetChild(index, key.Clone()); }
                }
            }
        }
        return result;
    }

    /// <summary>
    /// Испытания, которые открывают особые награды миссии (<c>SPECIALAWARD_n challenge:id</c>, у самой
    /// миссии и у любого её варианта героя): предмет, найденный в миссии, открывает доп. миссию.
    /// </summary>
    public IReadOnlyList<string> BonusChallenges(string id)
    {
        if (_data.Find("challenges")?.Find(id) is not { } original) { return []; }
        List<string> result = [];
        foreach (var node in original.FindAll("character").Prepend(original))
        {
            foreach (var award in node.Children)
            {
                if (!award.Key.StartsWith("specialaward_", StringComparison.OrdinalIgnoreCase)) { continue; }
                foreach (var entry in award.Value.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var parts = entry.Split(':');
                    if (parts.Length == 2 && parts[0].Equals("challenge", StringComparison.OrdinalIgnoreCase)
                        && Challenge(parts[1]) is not null && !result.Contains(parts[1], StringComparer.OrdinalIgnoreCase))
                    { result.Add(parts[1]); }
                }
            }
        }
        return result;
    }

    public RegistryNode NewGame(string name, int difficulty)
    {
        if (_data.Find("newgame_" + name) is not { } initial || Campaign(name) is null)
        { throw new InvalidDataException($"Неизвестная кампания '{name}'."); }
        if (difficulty is < 0 or > 2) { throw new ArgumentOutOfRangeException(nameof(difficulty)); }
        var state = initial.Clone();
        state.Key = "GAMESTATE";
        state.SetValue("DIFFICULTY", difficulty.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return state;
    }
}
