using Reclave.Formats.Registry;

namespace Reclave.Game.Server;

/// <summary>
/// Remake, coop (decisions.md 50): what every player of the mission did — health lost, damage dealt
/// to others, gold picked up into the shared purse, and deaths since the mission was chosen on the
/// map (a replay of the mission keeps counting them). The scoreboard gets a page of it, the last one,
/// when two or more players took part in the mission. The original has no such page.
/// </summary>
public sealed partial class GameObject
{
    /// <param name="name">Имя игрока; пустое — клиент сам пишет «Игрок N» по строке таблицы на языке своего издания.</param>
    internal sealed class CoopStats(string name)
    {
        public string Name { get; set; } = name;
        public long DamageTaken { get; set; }
        public long DamageDealt { get; set; }
        public long Coins { get; set; }
        public int Deaths { get; set; }
        /// <summary>Whether the player entered the mission: one still loading it takes no part yet.</summary>
        public bool TookPart { get; set; }
    }

    /// <summary>The players of the current mission by client, one who left by a negative number.</summary>
    private readonly Dictionary<int, CoopStats> _coopStats = [];

    internal IReadOnlyDictionary<int, CoopStats> CoopStatistics => _coopStats;

    /// <summary>The scoreboard page type of the coop statistics (the original's pages are 0–3).</summary>
    public const int CoopStatsPage = 4;

    // The mission chosen on the map: everything, deaths too, starts from zero.
    private void ResetCoopStats() => _coopStats.Clear();

    // The mission (or its replay) starts: the players present take part, deaths carry over.
    private void StartCoopStats()
    {
        var deaths = _coopStats.ToDictionary(p => p.Key, p => p.Value.Deaths);
        _coopStats.Clear();
        foreach (var record in _records.Values.OrderBy(r => r.Place).ThenBy(r => r.Client))
        { _coopStats[record.Client] = new CoopStats(record.Name) { Deaths = deaths.GetValueOrDefault(record.Client), TookPart = record.Entered }; }
    }

    // The number of a client who left is given to the next one, who starts a row of their own.
    private void LeaveCoopStats(int client)
    {
        if (!_coopStats.Remove(client, out var stats) || !stats.TookPart) { return; }
        _coopStats[Math.Min(_coopStats.Keys.DefaultIfEmpty().Min(), 0) - 1] = stats;
    }

    private CoopStats? CoopPlayer(int character)
    {
        if (Campaign is null || CampaignPhase != 2 || character <= 0 || World.PlayerOfObject(character) is not { } player
            || !_records.TryGetValue(player.Client, out var record) || record.Object != character) { return null; }
        if (!_coopStats.TryGetValue(player.Client, out var stats))
        { stats = _coopStats[player.Client] = new CoopStats(record.Name); }
        stats.TookPart = true;
        if (record.Name.Length > 0) { stats.Name = record.Name; }
        return stats;
    }

    /// <summary>A character lost <paramref name="lost"/> health to <paramref name="attacker"/>.</summary>
    internal void RecordCoopDamage(int victim, int attacker, int lost)
    {
        if (lost <= 0) { return; }
        if (CoopPlayer(victim) is { } taken) { taken.DamageTaken += lost; }
        if (attacker != victim && CoopPlayer(attacker) is { } dealer) { dealer.DamageDealt += lost; }
    }

    /// <summary>A player's hero put <paramref name="coins"/> into the shared purse.</summary>
    internal void RecordCoopCoins(int character, long coins)
    {
        if (coins > 0 && CoopPlayer(character) is { } stats) { stats.Coins += coins; }
    }

    /// <summary>A player's hero died (a checkpoint revival is a death too).</summary>
    internal void RecordCoopDeath(int character)
    {
        if (CoopPlayer(character) is { } stats) { stats.Deaths++; }
    }

    private void AddCoopStatsPage(RegistryNode board)
    {
        if (_coopStats.Values.Count(stats => stats.TookPart) < 2) { return; }
        var page = Page(board, CoopStatsPage, "§LREMAKE_COOPSTATS");
        var players = new RegistryNode("PLAYERS", "");
        var place = 0;
        foreach (var (client, stats) in _coopStats)
        {
            if (!stats.TookPart) { continue; }
            var row = new RegistryNode("PLAYER", Number(place++));
            row.SetValue("CLIENT", Number(client));
            // Имя безымянного пустое: текст «Игрок N» клиент берёт из строк своего издания, не с сервера.
            row.SetValue("NAME", stats.Name);
            row.SetValue("DAMAGETAKEN", Number(stats.DamageTaken));
            row.SetValue("DAMAGEDEALT", Number(stats.DamageDealt));
            row.SetValue("COINS", Number(stats.Coins));
            row.SetValue("DEATHS", Number(stats.Deaths));
            players.Add(row);
        }
        page.Add(players);
    }
}
