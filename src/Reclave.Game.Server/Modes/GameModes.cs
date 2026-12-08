using System.Collections.Immutable;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server;

/// <summary>A mode the host starts: the game it was asked for, the class of the game object and the keys it reads.</summary>
public sealed record GameMode(string Game, string GameClass, RegistryNode Keys)
{
    /// <summary>The server's options for this mode: the class and keys of the game object.</summary>
    public ServerOptions Options(ServerOptions? options = null) =>
        (options ?? new ServerOptions()) with { GameClass = GameClass, GameKeys = Keys };
}

/// <summary>
/// The choice of a network mode as the original makes it (multiplayer.md §Выбор и создание объекта
/// игры): the server reads Sv.xrg, then Sv&lt;game&gt;.xrg, takes its GAMECLASS — a class
/// (P3TeamDM) or a template (EnclaveDM → P3DM) — and the game object reads the keys of
/// both files. The original's <c>map</c> always starts TeamDM; the remake names the game itself
/// (the host's <c>--mode</c>, decisions.md). The shipped data cannot play (NORESPAWN = 1, the limits
/// commented out, no win conditions), so a key no file has gets the remake's default
/// (<see cref="Defaults"/>, decisions.md, «Выбрано пользователем»).
/// </summary>
public static class GameModes
{
    /// <summary>
    /// The games the remake starts: Sv&lt;game&gt;.xrg. Not CTF: the original's CWObject_P3CTF is an empty
    /// stub without flags, captures or characters, and the owner chose to keep DM and TeamDM only
    /// (2026-11-12, decisions.md).
    /// </summary>
    public static readonly ImmutableArray<string> Games = ["DM", "TeamDM"];

    // Keys of Sv*.xrg for the server and the host, not the game object; the remake does not listen to
    // cheats and rcon_password from them at all (docs/architecture.md §Сервер).
    private static bool ServerKey(string key) =>
        key.ToUpperInvariant() is "CHEATS" or "ALWAYSCHEATS" or "RCON_PASSWORD" or "GAMECLASS" or "__GAMECLASS" or "GAMENAME" or "SPAWNMASK";

    /// <summary>
    /// Opens a game by its Sv&lt;game&gt;.xrg (DM or TeamDM, any case). <paramref name="overrides"/>
    /// replace keys last (the host's <c>--mode-key</c>).
    /// </summary>
    public static GameMode Load(ResourceManager files, string game, IEnumerable<KeyValuePair<string, string>>? overrides = null)
    {
        var name = Games.FirstOrDefault(g => g.Equals(game, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"No game '{game}': {string.Join(", ", Games)}.", nameof(game));
        var common = Read(files, "Sv.xrg");
        var own = Read(files, $"Sv{name}.xrg");
        return Make(files.Templates, name, common, own, overrides);
    }

    /// <summary>The mode from the two registries as parsed (tests, synthetic data).</summary>
    public static GameMode Make(TemplateLibrary templates, string game, RegistryNode common, RegistryNode own,
        IEnumerable<KeyValuePair<string, string>>? overrides = null)
    {
        var gameClass = own.GetValue("GAMECLASS") ?? common.GetValue("GAMECLASS") ?? "SorcAdv";
        var keys = new RegistryNode("__GAMECONTROL__", "");
        var className = gameClass;
        if (MatchClass(gameClass) is null)
        {
            // GW:100B6DF0: a template's objects; the game object is its class with the template's keys.
            var template = templates.Find(gameClass)
                ?? throw new InvalidDataException($"Could not find a class or template named {gameClass}. Unable to create game object: {game}.");
            className = template.GetValue("CLASSNAME") ?? "";
            if (MatchClass(className) is null)
            { throw new InvalidDataException($"The template {gameClass} of the game {game} makes '{className}', no game class of the modes."); }
            foreach (var key in template.Children)
            { if (!key.Key.Equals("CLASSNAME", StringComparison.OrdinalIgnoreCase)) { keys.Add(key.Clone()); } }
        }

        foreach (var registry in (RegistryNode[])[common, own])
        {
            foreach (var key in registry.Children)
            { if (key.Children.Count == 0 && !ServerKey(key.Key)) { keys.Add(new RegistryNode(key.Key, key.Value)); } }
        }

        var given = overrides?.ToList() ?? [];
        var known = keys.Clone();
        foreach (var (key, value) in given) { known.Add(new RegistryNode(key, value)); }
        foreach (var (key, value) in Defaults(className!, known)) { keys.Add(new RegistryNode(key, value)); }
        foreach (var (key, value) in given) { keys.Add(new RegistryNode(key, value)); }
        return new GameMode(game, MatchClass(className!)!, keys);
    }

    /// <summary>
    /// The remake's keys for what no file says (decisions.md, «Выбрано пользователем»): the time limits
    /// Sv.xrg has commented out (timelimit 1800; roundtimelimit 3000 for TeamDM only, 0 for DM, whose
    /// rounds never end before the match); DM respawns (norespawn 0) and ends at 20 frags; TeamDM keeps the death until the round ends, and each fixed team wins a round
    /// by wiping the others out (TEAMWIPEOUT), the match at 5 rounds. A key any file has stays.
    /// </summary>
    public static IEnumerable<KeyValuePair<string, string>> Defaults(string className, RegistryNode keys)
    {
        bool Has(string key) => keys.Children.Any(k => k.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        List<KeyValuePair<string, string>> defaults = [];
        void Add(string key, string value) { if (!Has(key)) { defaults.Add(new(key, value)); } }
        Add("TIMELIMIT", "1800");
        switch (MatchClass(className))
        {
            case "P3DM":
                // 2026-11-29, владелец: в DM нет раундов, которые кончались бы раньше матча (30 мин), —
                // таймер раунда в 50 мин только висел вторым под таймером матча. ROUNDTIMELIMIT 0:
                // раунд сам не кончается, HUD рисует один таймер (отсчёт от лимита не зависит, Р15).
                Add("ROUNDTIMELIMIT", "0");
                Add("NORESPAWN", "0");
                Add("SCORELIMIT", "20");
                break;
            case "P3TeamDM":
                Add("ROUNDTIMELIMIT", "3000");
                Add("SCORELIMIT", "5");
                var fixedTeams = keys.Children.LastOrDefault(k => k.Key.Equals("FIXEDTEAMS", StringComparison.OrdinalIgnoreCase)) is { } f && KeyFlags.Number(f.Value) != 0;
                var count = keys.Children.LastOrDefault(k => k.Key.Equals("NUMFIXEDTEAMS", StringComparison.OrdinalIgnoreCase)) is { } n
                    ? Math.Clamp(KeyFlags.Number(n.Value), 2, 4) : 2;
                var anyCondition = keys.Children.Any(k => k.Key.StartsWith("TEAM_", StringComparison.OrdinalIgnoreCase)
                    && k.Key.Contains("_WINCONDITION", StringComparison.OrdinalIgnoreCase));
                if (fixedTeams && !anyCondition)
                {
                    foreach (var team in ((string[])["LIGHT", "DARK", "GREEN", "YELLOW"]).Take(count))
                    { defaults.Add(new($"TEAM_{team}_WINCONDITION0", "TEAMWIPEOUT")); }
                }

                break;
        }

        return defaults;
    }

    /// <summary>The class of the modes a name means, in its registered spelling; null for any other.</summary>
    public static string? MatchClass(string name) => name.ToUpperInvariant() switch
    {
        "P3DM" => "P3DM",
        "P3TEAMDM" => "P3TeamDM",
        _ => null,
    };

    private static RegistryNode Read(ResourceManager files, string file) =>
        files.FindFile(Path.Combine("Registry", file)) is { } path ? RegistryText.Load(path)
            : throw new FileNotFoundException($"No Registry\\{file} in the install.", file);
}
