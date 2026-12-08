using System.Globalization;
using Reclave.Formats.Registry;

namespace Reclave.Game;

public readonly record struct CampaignAward(string Kind, string Target, string Item = "", int Gold = 0);

/// <summary>Доп. миссия пройденной миссии на карте: нет, предмет ещё не найден, найден (доп. миссия открыта).</summary>
public enum CampaignBonus { None, Hidden, Found }

/// <summary>Сохраняемый прогресс: открытое испытание есть в CAMPAIGN даже при пустом значении.</summary>
public sealed class CampaignProgress
{
    private readonly RegistryNode _state;
    public CampaignDefinition Definition { get; }
    public string Name => _state.Find("CAMPAIGN")!.Value;
    public int Difficulty => Number(_state.GetValue("DIFFICULTY"));
    public int Gold => Number(_state.GetValue("GOLD"));
    public string LastChallenge => _state.GetValue("LASTCHALLENGE") ?? "";
    public string LastCharacter => _state.GetValue("LASTCHARACTER") ?? "";
    public bool DarkCampaignUnlocked => Number(_state.GetValue("DARKCAMPAIGNUNLOCKED")) != 0;
    public bool QuitToMenu { get; set; }
    public int ChallengeCount => _state.Find("CAMPAIGN")!.Children.Count;

    public CampaignProgress(CampaignDefinition definition, RegistryNode state)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(state);
        Definition = definition;
        _state = state.Clone();
        _state.Key = "GAMESTATE";
        if (_state.Find("CAMPAIGN") is not { } campaign || definition.Campaign(campaign.Value) is null
            || _state.Find("CHARACTERS") is null || Difficulty is < 0 or > 2 || Gold < 0)
        { throw new InvalidDataException("Неверное состояние кампании."); }
    }

    public RegistryNode SaveState() => _state.Clone();

    /// <summary>GC100456B5: метаданные файла; Level — старшая открытая миссия минус один.</summary>
    public RegistryNode SaveFileState(DateTime time)
    {
        var state = SaveState();
        state.SetValue("Time", time.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
        state.SetValue("Date", time.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var prefix = Name.Equals("Light", StringComparison.OrdinalIgnoreCase) ? "l_m" : "d_m";
        var level = 1;
        foreach (var challenge in state.Find("CAMPAIGN")!.Children)
        {
            if (challenge.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(challenge.Key.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            { level = Math.Max(level, number); }
        }
        state.SetValue("Level", (level - 1).ToString(CultureInfo.InvariantCulture));
        return state;
    }
    public bool IsOpen(string id) => _state.Find("CAMPAIGN")!.Find(id) is not null;
    public bool IsCompleted(string id) => (Result(id).Flags & 2) != 0;

    /// <summary>
    /// Ремейк: подсказка карты есть только у пройденной миссии с особыми наградами-испытаниями;
    /// <see cref="CampaignBonus.Found"/>, когда все её доп. миссии уже открыты.
    /// </summary>
    public CampaignBonus Bonus(string id)
    {
        if (!IsCompleted(id) || Definition.BonusChallenges(id) is not { Count: > 0 } bonuses) { return CampaignBonus.None; }
        return bonuses.All(IsOpen) ? CampaignBonus.Found : CampaignBonus.Hidden;
    }
    public (int Flags, int Best, int Maximum) Result(string id)
    {
        var values = (_state.Find("CAMPAIGN")!.GetValue(id) ?? "").Split(',');
        return (Number(values[0]), values.Length > 1 ? Number(values[1]) : 0, values.Length > 2 ? Number(values[2]) : 0);
    }

    public IReadOnlyList<string> Characters(string id)
    {
        if (Definition.Challenge(id) is not { } challenge) { return []; }
        var available = _state.Find("CHARACTERS")!.Children.Where(c => Number(c.GetValue("AVAILABLE")) != 0).Select(c => c.Key);
        var choices = challenge.FindAll("CHARACTER").SelectMany(c => c.Value.Split('+', StringSplitOptions.TrimEntries)).ToList();
        return [.. available.Where(c => choices.Count == 0 || choices.Contains(c, StringComparer.OrdinalIgnoreCase))];
    }

    public RegistryNode? CharacterState(string name) => _state.Find("CHARACTERS")!.Find(name)?.Clone();

    public string PlayerCharacter(int slot) => _state.Find("PLAYERS")?.Find(slot.ToString(CultureInfo.InvariantCulture))?.GetValue("CHARACTER") ?? "";

    /// <summary>Расширение сохранения для кооператива; оригинальные CHARACTERS остаются состоянием первого игрока.</summary>
    public bool SelectPlayerCharacter(int slot, string name)
    {
        if (slot < 0 || !Characters(LastChallenge).Contains(name, StringComparer.OrdinalIgnoreCase)) { return false; }
        var player = PlayerState(slot);
        player.SetValue("CHARACTER", name);
        if (player.Find("CHARACTERS") is null) { player.Add(new RegistryNode("CHARACTERS", "")); }
        var characters = player.Find("CHARACTERS")!;
        if (characters.Find(name) is null)
        {
            var character = new RegistryNode(name, "");
            character.Add(CharacterState(name)?.Find("ITEMS")?.Clone() ?? new RegistryNode("ITEMS", ""));
            characters.Add(character);
        }
        if (slot == 0) { _state.SetValue("LASTCHARACTER", name); }
        return true;
    }

    public IReadOnlyList<string> PlayerItems(int slot)
    {
        var name = PlayerCharacter(slot);
        var character = _state.Find("PLAYERS")?.Find(slot.ToString(CultureInfo.InvariantCulture))?.Find("CHARACTERS")?.Find(name);
        return [.. (character ?? _state.Find("CHARACTERS")?.Find(name))?.Find("ITEMS")?.Children.Select(c => c.Key) ?? []];
    }

    public void SetPlayerItems(int slot, IEnumerable<string> names)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        var name = PlayerCharacter(slot);
        var character = PlayerState(slot).Find("CHARACTERS")?.Find(name)
            ?? throw new InvalidOperationException("Персонаж игрока не выбран.");
        var items = new RegistryNode("ITEMS", "");
        foreach (var item in names.Distinct(StringComparer.OrdinalIgnoreCase)) { items.Add(new RegistryNode(item, "")); }
        character.SetChild(character.IndexOf("ITEMS"), items);
        if (slot == 0 && _state.Find("CHARACTERS")!.Find(name) is { } original)
        {
            var index = original.IndexOf("ITEMS");
            if (index < 0) { original.Add(items.Clone()); } else { original.SetChild(index, items.Clone()); }
        }
    }

    private RegistryNode PlayerState(int slot)
    {
        if (_state.Find("PLAYERS") is null) { _state.Add(new RegistryNode("PLAYERS", "")); }
        var players = _state.Find("PLAYERS")!;
        var key = slot.ToString(CultureInfo.InvariantCulture);
        if (players.Find(key) is null) { players.Add(new RegistryNode(key, "")); }
        return players.Find(key)!;
    }

    public bool Select(string id, string character)
    {
        if (!IsOpen(id) || !Characters(id).Contains(character, StringComparer.OrdinalIgnoreCase)
            || Definition.Challenge(id, character) is null) { return false; }
        _state.SetValue("LASTCHALLENGE", id);
        _state.SetValue("LASTCHARACTER", character);
        QuitToMenu = false;
        return true;
    }

    public void MarkStarted(string id)
    {
        if (!IsOpen(id)) { throw new InvalidOperationException("Испытание закрыто."); }
        var old = Result(id);
        StoreResult(id, old.Flags | 1, old.Best, old.Maximum);
    }

    public void CompleteCutscene(string id)
    {
        if (Definition.Challenge(id)?.GetValue("TYPE")?.Equals("cutscene", StringComparison.OrdinalIgnoreCase) != true)
        { throw new InvalidOperationException("Испытание не является роликом."); }
        var old = Result(id);
        StoreResult(id, old.Flags | 3, old.Best, old.Maximum);
    }

    /// <summary>
    /// Лучшее золото начисляется разницей. GC10049F75: из AWARD золото и предметы — только при первой
    /// победе; испытания, герои и special — при каждой, и SPECIALAWARD тоже, так что предмет доп. миссии,
    /// найденный при повторном прохождении, её открывает.
    /// </summary>
    public IReadOnlyList<CampaignAward> Win(RegistryNode challenge, int collected, int maximum, uint specialAwards)
    {
        ArgumentNullException.ThrowIfNull(challenge);
        if (!IsOpen(challenge.Key)) { throw new InvalidOperationException("Испытание закрыто."); }
        maximum = Math.Max(0, maximum);
        collected = Math.Clamp(collected, 0, maximum);
        var old = Result(challenge.Key);
        // GC10049F75: это действие завершения, повторная победа также возвращает в меню.
        QuitToMenu = (challenge.GetValue("AWARD") ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains("special:quittomenu", StringComparer.OrdinalIgnoreCase);
        AddGold(Math.Max(0, collected - old.Best));
        StoreResult(challenge.Key, old.Flags | 3, Math.Max(old.Best, collected), maximum);
        List<CampaignAward> awards = [];
        var first = (old.Flags & 2) == 0;
        Reward(challenge.GetValue("AWARD") ?? "", awards, first);
        for (var bit = 0; bit < 32; bit++)
        { if ((specialAwards & (1u << bit)) != 0) { Reward(challenge.GetValue("SPECIALAWARD_" + bit.ToString(CultureInfo.InvariantCulture)) ?? "", awards, first); } }
        var maxAward = Definition.Campaign(Name)?.GetValue("MAXGOLDAWARD")?.Split(',');
        if (maxAward is { Length: >= 2 } && Gold >= Number(maxAward[0])) { Reward("character:" + maxAward[1], awards, first: true); }
        return awards;
    }

    public void AddGold(int value) => _state.SetValue("GOLD", Math.Clamp((long)Gold + value, 0, int.MaxValue).ToString(CultureInfo.InvariantCulture));

    /// <summary>GC10049F75: NEVERFAIL сохраняет лучший сбор после смерти, без AWARD победы.</summary>
    public void RecordFrenzy(RegistryNode challenge, int collected, int maximum)
    {
        ArgumentNullException.ThrowIfNull(challenge);
        if (!IsOpen(challenge.Key)) { throw new InvalidOperationException("Испытание закрыто."); }
        maximum = Math.Max(0, maximum);
        collected = Math.Clamp(collected, 0, maximum);
        var old = Result(challenge.Key);
        AddGold(Math.Max(0, collected - old.Best));
        StoreResult(challenge.Key, old.Flags | 3, Math.Max(old.Best, collected), maximum);
    }

    /// <summary>GC1003F0B5: провал обновляет предел уровня, сохраняя лучший сбор и флаги.</summary>
    public void RecordFailure(string id, int maximum)
    {
        if (!IsOpen(id)) { throw new InvalidOperationException("Испытание закрыто."); }
        var old = Result(id);
        StoreResult(id, old.Flags, old.Best, Math.Max(0, maximum));
    }

    private void StoreResult(string id, int flags, int best, int maximum) => _state.Find("CAMPAIGN")!
        .SetValue(id, string.Create(CultureInfo.InvariantCulture, $"{flags},{best},{maximum}"));

    private void Reward(string text, List<CampaignAward> awards, bool first)
    {
        foreach (var entry in text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = entry.Split(':');
            if (parts.Length < 2) { continue; }
            switch (parts[0].ToUpperInvariant())
            {
                case "GOLD" when first:
                    var gold = Math.Max(0, Number(parts[1]));
                    AddGold(gold);
                    if (gold > 0) { awards.Add(new("gold", "", Gold: gold)); }
                    break;
                case "CHALLENGE" when Definition.Challenge(parts[1]) is not null:
                    if (!IsOpen(parts[1]))
                    { _state.Find("CAMPAIGN")!.Add(new RegistryNode(parts[1], "")); awards.Add(new("challenge", parts[1])); }
                    break;
                case "CHARACTER":
                    if (_state.Find("CHARACTERS")!.Find(parts[1]) is { } hero && Number(hero.GetValue("AVAILABLE")) == 0)
                    { hero.SetValue("AVAILABLE", "1"); awards.Add(new("character", parts[1])); }
                    break;
                case "ITEM" when first && parts.Length == 3:
                    var character = _state.Find("CHARACTERS")!.Find(parts[1]);
                    if (character is not null)
                    {
                        if (character.Find("AVAILABLEITEMS") is null) { character.Add(new RegistryNode("AVAILABLEITEMS", "")); }
                        if (character.Find("AVAILABLEITEMS")!.GetValue(parts[2]) is not { Length: 0 })
                        { character.Find("AVAILABLEITEMS")!.SetValue(parts[2], ""); awards.Add(new("item", parts[1], parts[2])); }
                    }
                    break;
                case "SPECIAL" when parts[1].Equals("unlockdarkcampaign", StringComparison.OrdinalIgnoreCase):
                    if (!DarkCampaignUnlocked)
                    { _state.SetValue("DARKCAMPAIGNUNLOCKED", "1"); awards.Add(new("special", parts[1])); }
                    break;
                case "SPECIAL" when parts[1].Equals("quittomenu", StringComparison.OrdinalIgnoreCase):
                    QuitToMenu = true; break;
            }
        }
    }

    private static int Number(string? value) => string.IsNullOrWhiteSpace(value) ? 0 :
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number
        : throw new InvalidDataException($"Неверное целое в прогрессе кампании: '{value}'.");
}
