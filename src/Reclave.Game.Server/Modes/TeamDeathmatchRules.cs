using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server;

/// <summary>A team of TeamDM, CP3Team (92 bytes, GameClasses.dll 1005A630).</summary>
public sealed class MatchTeam(string name)
{
    public string Name { get; } = name;

    /// <summary>Rounds won (+16): the score of the team.</summary>
    public int Wins { get; internal set; }

    /// <summary>Records in the team (+24).</summary>
    public int Members { get; internal set; }

    /// <summary>Members in the round and not eliminated (+48), counted by the round's check.</summary>
    public int Alive { get; internal set; }

    /// <summary>
    /// ReviewV9 G9-2: members in the round — entered, neither spectators nor still in the overview —
    /// counted by the round's check. The original counted every record of the team.
    /// </summary>
    public int InRound { get; internal set; }

    public int StartGold { get; internal set; } = 5000;
    public int RoundGold { get; internal set; }
    public int RoundWinGold { get; internal set; }
    public int KillGold { get; internal set; }
    public int TeamKillGold { get; internal set; }

    /// <summary>The round's verdict for the team (+52, +60): VICTORY or DEFEAT, then why.</summary>
    public string[] Lines { get; } = ["", ""];

    public List<WinCondition> Conditions { get; } = [];
}

/// <summary>The kinds of a team's win condition (the table at GameClasses.dll 101DF704).</summary>
public enum WinConditionType
{
    None = 0,
    RoundTimeout = 1,
    KillChar = 2,
    ExitChar = 3,
    Exit = 4,
    TeamWipeout = 5,
}

/// <summary>A win condition, CP3Condition (52 bytes): <c>TEAM_&lt;team&gt;_WINCONDITION&lt;n&gt; "&lt;type&gt;,&lt;p1&gt;,…,&lt;p4&gt;"</c> (100502A0).</summary>
public sealed record WinCondition(WinConditionType Type, string P1 = "", string P2 = "", string P3 = "", string P4 = "")
{
    public static WinCondition Parse(string value)
    {
        var parts = value.Split(',');
        string Part(int i) => i < parts.Length ? parts[i].Trim() : "";
        var name = Part(0);
        var type = int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? (WinConditionType)number
            : name.ToUpperInvariant() switch
            {
                "ROUNDTIMEOUT" => WinConditionType.RoundTimeout,
                "KILLCHAR" => WinConditionType.KillChar,
                "EXITCHAR" => WinConditionType.ExitChar,
                "EXIT" => WinConditionType.Exit,
                "TEAMWIPEOUT" => WinConditionType.TeamWipeout,
                _ => WinConditionType.None,
            };
        return new WinCondition(type, Part(1), Part(2), Part(3), Part(4));
    }
}

/// <summary>
/// Team deathmatch, CWObject_P3TeamDM (multiplayer.md §Команды и условия победы): fixed teams
/// Light, Dark, Green, Yellow or teams by name, a round won by the first team whose condition
/// holds, gold by STARTGOLD/ROUNDGOLD/ROUNDWINGOLD/KILLGOLD/TEAMKILLGOLD, friendly fire by
/// FRIENDLYFIRE, team chat and the starts of the team's own (slot 90, 10055C70).
/// </summary>
internal class TeamDeathmatchRules(GameObject game) : DeathmatchRules(game)
{
    private readonly List<MatchTeam> _teams = [];
    private readonly List<RegistryNode> _pendingTeamKeys = [];
    private bool _teamsMade;

    public override string Mode => "TEAMDM";

    public IReadOnlyList<MatchTeam> Teams => _teams;

    public bool FixedTeams { get; private set; }
    public int FixedTeamCount { get; private set; } = 2;
    public bool InfoTeamSpawn { get; private set; }
    public bool FriendlyFire { get; private set; }

    public override bool EvalKey(string key, RegistryNode node)
    {
        switch (key)
        {
            // OnCreate (10057200) reads these from the server registry; the remake gets them with the keys.
            case "FIXEDTEAMS": FixedTeams = KeyFlags.Number(node.Value) != 0; return true;
            case "NUMFIXEDTEAMS": FixedTeamCount = Math.Clamp(KeyFlags.Number(node.Value), 2, 4); return true;
            case "INFOTEAMSPAWN": InfoTeamSpawn = KeyFlags.Number(node.Value) != 0; return true;
            case "FRIENDLYFIRE": FriendlyFire = KeyFlags.Number(node.Value) != 0; return true;
        }

        if (!key.StartsWith("TEAM_", StringComparison.Ordinal)) { return base.EvalKey(key, node); }

        // TEAM_<team>_<key> works on the teams there are; the fixed ones appear once the keys are read.
        if (!_teamsMade) { _pendingTeamKeys.Add(new RegistryNode(key, node.Value)); return true; }
        return TeamKey(key, node.Value) || base.EvalKey(key, node);
    }

    public override void FinishKeys()
    {
        if (!_teamsMade)
        {
            _teamsMade = true;
            if (!FixedTeams) { InfoTeamSpawn = false; }
            if (FixedTeams)
            {
                foreach (var name in (string[])["Light", "Dark", "Green", "Yellow"])
                { if (_teams.Count < FixedTeamCount) { _teams.Add(new MatchTeam(name)); } }
            }
        }

        foreach (var pending in _pendingTeamKeys) { TeamKey(pending.Key, pending.Value); }
        _pendingTeamKeys.Clear();
    }

    // 100542D0 → 10057340.
    private bool TeamKey(string key, string value)
    {
        var rest = key["TEAM_".Length..];
        var split = rest.IndexOf('_', StringComparison.Ordinal);
        var name = split < 0 ? rest : rest[..split];
        var teamKey = split < 0 ? "" : rest[(split + 1)..];
        if (Team(name) is not { } team)
        {
            World.Log?.Invoke($"WARNING: (CWObject_P3TeamDM::OnEvalKey) Invalid team for TEAM_ key, {name}");
            return true;
        }

        switch (teamKey)
        {
            case "STARTGOLD": team.StartGold = KeyFlags.Number(value); return true;
            case "ROUNDGOLD": team.RoundGold = KeyFlags.Number(value); return true;
            case "ROUNDWINGOLD": team.RoundWinGold = KeyFlags.Number(value); return true;
            case "KILLGOLD": team.KillGold = KeyFlags.Number(value); return true;
            case "TEAMKILLGOLD": team.TeamKillGold = KeyFlags.Number(value); return true;
        }

        if (teamKey.StartsWith("WINCONDITION", StringComparison.Ordinal)) { team.Conditions.Add(WinCondition.Parse(value)); return true; }
        if (teamKey.StartsWith("CHAR", StringComparison.Ordinal))
        {
            // Bots (10052A80): a player under AI per key at every world load. No Sv*.xrg has the key,
            // and the remake has no bots in the modes yet.
            World.Log?.Invoke($"(CWObject_P3TeamDM::OnEvalKey) {key}: the remake has no bots in the modes.");
            return true;
        }

        return false;
    }

    /// <summary>A team by name, any case (10057830 without creating).</summary>
    public MatchTeam? Team(string name) => _teams.FirstOrDefault(team => team.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private MatchTeam? TeamOf(PlayerRecord record) => record.TeamIndex >= 0 && record.TeamIndex < _teams.Count ? _teams[record.TeamIndex] : null;

    // ---- The match ----

    protected override void ResetMatch()
    {
        base.ResetMatch();
        // Р15: the original kept the won rounds across a match's restart, so a match ended by the
        // score limit ended again at once, for good.
        foreach (var team in _teams) { team.Wins = 0; }
        foreach (var record in Records) { if (TeamOf(record) is { } team) { SetGold(record, team.StartGold); } }
    }

    protected override void StartCountdown()
    {
        base.StartCountdown();
        foreach (var team in _teams) { team.Lines[0] = team.Lines[1] = ""; }
        foreach (var record in Records) { if (TeamOf(record) is { } team) { AddGold(record, team.RoundGold); } }
    }

    protected override bool ScoreLimitReached()
    {
        if (ScoreLimit <= 0) { return false; }
        var reached = _teams.Where(team => team.Wins >= ScoreLimit).ToList();
        if (reached.Count != 1) { return false; }
        Winner = _teams.IndexOf(reached[0]);
        return true;
    }

    /// <summary>Slot 79 (100515F0): the first team with members whose condition holds wins; else the round's time.</summary>
    protected override bool RoundOver()
    {
        // ReviewV9 G9-2: a spectator (cmd2 spectator 1) or a record not yet in the game counted as
        // alive, so one player could keep their team's defeat off until ROUNDTIMELIMIT (3000 s).
        for (var i = 0; i < _teams.Count; i++)
        {
            var index = i;
            _teams[i].InRound = Records.Count(record => record.TeamIndex == index && InTheRound(record));
            _teams[i].Alive = Records.Count(record => record.TeamIndex == index && InTheRound(record) && (record.Flags & MatchFlags.Eliminated) == 0);
        }
        foreach (var team in _teams)
        {
            if (team.Members > 0 && ConditionHolds(team))
            {
                SetLines(team, 0, "§LGAME_ROUNDEND_VICTORY", "§LGAME_ROUNDEND_DEFEAT");
                team.Wins++;
                foreach (var record in Records) { if (TeamOf(record) == team) { AddGold(record, team.RoundWinGold); } }
                return true;
            }
        }

        return base.RoundOver();
    }

    private static bool InTheRound(PlayerRecord record) =>
        record.Entered && (record.Flags & (MatchFlags.Spectator | MatchFlags.Overview)) == 0;

    // Slots 106 and 107: a line for the team, another for the others.
    private void SetLines(MatchTeam team, int line, string winners, string others)
    {
        team.Lines[line] = winners;
        foreach (var other in _teams) { if (other != team) { other.Lines[line] = others; } }
    }

    /// <summary>Slot 108 (100547A0): the team's conditions in their order.</summary>
    private bool ConditionHolds(MatchTeam team)
    {
        var index = _teams.IndexOf(team);
        foreach (var condition in team.Conditions)
        {
            switch (condition.Type)
            {
                case WinConditionType.RoundTimeout when RoundTime > RoundTimeLimit:
                    Satisfied("ROUNDTIMEOUT", team);
                    SetLines(team, 1, "§LGAME_ROUNDEND_TIMEOUT0", "§LGAME_ROUNDEND_TIMEOUT1");
                    return true;
                case WinConditionType.KillChar when World.FindRandom(condition.P1) is { } target:
                    // Р15: a living target falls through to EXIT in the original, the target taken for a zone.
                    if (Game.RecordOfObject(target.Index) is { } victim)
                    {
                        if ((victim.Flags & MatchFlags.Eliminated) == 0) { break; }
                        SetLines(team, 1, Parameter("§LGAME_ROUNDEND_KILLCHAR0", victim.Name), Parameter("§LGAME_ROUNDEND_KILLCHAR1", victim.Name));
                        return true;
                    }

                    if (World.Send(target.Index, new ObjectMessage(GameMessages.IsDead)) != 1) { break; }
                    SetLines(team, 1, "§LGAME_ROUNDEND_KILLCHAR2", "§LGAME_ROUNDEND_KILLCHAR3");
                    return true;
                case WinConditionType.ExitChar:
                    if (InZone(condition.P1).FirstOrDefault(record => record.Name.Equals(condition.P2, StringComparison.OrdinalIgnoreCase)) is not { } escaped)
                    { break; }
                    // Р15: the original sent EXITCHAR0 to the losers as well.
                    SetLines(team, 1, Parameter("§LGAME_ROUNDEND_EXITCHAR0", escaped.Name), Parameter("§LGAME_ROUNDEND_EXITCHAR1", escaped.Name));
                    Satisfied("EXITCHAR", team);
                    return true;
                case WinConditionType.Exit:
                    if (!InZone(condition.P1).Any(record => record.TeamIndex == index)) { break; }
                    SetLines(team, 1, "§LGAME_ROUNDEND_EXIT0", "§LGAME_ROUNDEND_EXIT1");
                    Satisfied("EXIT", team);
                    return true;
                case WinConditionType.TeamWipeout when WipedOut(index):
                    SetLines(team, 1, "§LGAME_ROUNDEND_WIPEOUT0", "§LGAME_ROUNDEND_WIPEOUT1");
                    Satisfied("TEAMWIPEOUT", team);
                    return true;
            }
        }

        return false;
    }

    private void Satisfied(string name, MatchTeam team) => World.Log?.Invoke($"P3_CONDITION_{name} satisfied for team {team.Name}");

    /// <summary>
    /// TEAMWIPEOUT: no other team has a member left, nor a living character of another team. Р15:
    /// the original took the team's place from the condition's number, so a second team's
    /// condition won without looking at the characters; a player's character counts by its
    /// record's team (the remake gives players the team −4).
    /// </summary>
    private bool WipedOut(int index)
    {
        if (_teams.Where((team, i) => i != index).Any(team => team.Alive != 0)) { return false; }
        // Р15: wiping out nobody wins nothing — with every player in one team the original ended
        // each round at once with a victory, every ROUNDRESTARTDELAY. ReviewV9 G9-2: a team of
        // spectators only is nobody too.
        if (!_teams.Where((team, i) => i != index).Any(team => team.InRound > 0)) { return false; }
        foreach (var character in World.Objects.OfType<CharacterObject>())
        {
            if (character.IsDestroyed || character.IsDead || character.IsSpectator) { continue; }
            var team = Game.RecordOfObject(character.Index) is { } record ? record.TeamIndex : character.Team;
            if (team >= 0 && team != index) { return false; }
        }

        return true;
    }

    // The records whose characters touch the named zone's primitives: the zone's state, made to meet
    // characters (100547A0 sets the flag 0x20 on its copy), selects what intersects it.
    private List<PlayerRecord> InZone(string zoneName)
    {
        if (World.FindRandom(zoneName) is not { } zone) { return []; }
        var state = zone.Core.Physics;
        state.Collision = state.Intersection = CollisionFlags.Character;
        state.ExcludeObject = (short)zone.Index;
        var selection = World.Physics.PushEmptySelection();
        try
        {
            World.Physics.SelectIntersecting(selection, World.WorldMatrix(zone.Index), state);
            return [.. World.Physics.GetSelection(selection).Select(Game.RecordOfObject).OfType<PlayerRecord>()];
        }
        finally { World.Physics.PopSelection(); }
    }

    // ---- Death and damage ----

    protected override void Kill(PlayerRecord killer, PlayerRecord victim)
    {
        if (killer.TeamIndex != victim.TeamIndex)
        {
            // Slot 110 (10051830).
            killer.Frags++;
            if (TeamOf(killer) is { } team) { AddGold(killer, team.KillGold); }
            DeathMessage(killer, victim);
            return;
        }

        // Slot 111 (10051880). Р15: with two fixed teams the original paid the killer the other
        // team's TEAMKILLGOLD; the remake pays its own. The point to the enemy (slot 113) is empty.
        killer.Frags--;
        if (TeamOf(killer) is { } own) { AddGold(killer, own.TeamKillGold); }
        World.SendConsole(-1, Parameter(killer.TeamIndex >= 0 && FixedTeams && FixedTeamCount == 2 ? "§LGAME_TK0" : "§LGAME_TK1", killer.Name));
    }

    public override bool Allies(PlayerRecord first, PlayerRecord second) =>
        first == second || (first.TeamIndex >= 0 && first.TeamIndex == second.TeamIndex);

    public override int AllySide(PlayerRecord record) => record.TeamIndex;

    /// <summary>Slot 84 (10055C10): without FRIENDLYFIRE a team-mate takes nothing.</summary>
    public override int FilterDamage(PlayerRecord? attacker, PlayerRecord? victim, int damage) =>
        base.FilterDamage(attacker, victim,
            !FriendlyFire && attacker != victim && attacker is not null && victim is not null && attacker.TeamIndex == victim.TeamIndex ? 0 : damage);

    /// <summary>
    /// Slot 54 (10051390): the living hear the living and the dead the dead; say_team only the team.
    /// Р15: the original addressed a listener by its place in the records, not by its client.
    /// </summary>
    public override void Chat(PlayerRecord speaker, bool team, string text)
    {
        var heard = 0;
        foreach (var listener in Records)
        {
            if (((speaker.Flags ^ listener.Flags) & MatchFlags.Eliminated) != 0) { continue; }
            if (team && listener.TeamIndex != speaker.TeamIndex) { continue; }
            World.SendConsole(listener.Client, team ? $"({TeamOf(speaker)?.Name}) {speaker.Name}: {text}" : $"{speaker.Name}: {text}");
            heard++;
        }

        if (heard <= 1) { World.SendConsole(speaker.Client, "Nobody can hear you."); }
    }

    // ---- Teams and starts ----

    /// <summary>
    /// Slot 88 (10055080): with fixed teams the name goes by its first letter (R, B, G, Y — the old
    /// pair red/blue) and an unknown one means the first team; without them a team is made by name
    /// and an empty one goes. The record's frags go to zero, the client learns TEAM and TEAMICON,
    /// and the character appears anew.
    /// </summary>
    /// <summary>The side chosen in the window is the team: Light or Dark (decisions.md 44).</summary>
    protected override void ChooseSide(PlayerRecord record, string side)
    {
        if (side.Length > 0) { ChangeTeam(record, side); }
    }

    public override void ChangeTeam(PlayerRecord record, string team)
    {
        var name = team;
        if (FixedTeams && name.Length > 0)
        {
            name = char.ToUpperInvariant(name[0]) switch
            {
                'R' => "Red",
                'B' => "Blue",
                'G' when FixedTeamCount > 2 => "Green",
                'Y' when FixedTeamCount > 3 => "Yellow",
                _ => name,
            };
        }

        if (name.Equals(record.Team, StringComparison.Ordinal)) { return; }
        World.SendConsole(-1, record.Team.Length == 0 ? $"{record.Name} joined team {name}." : $"{record.Name} changed team from {record.Team} to {name}.");
        record.Team = name;
        record.Frags = 0;
        Recount();
        if (World.PlayerOf(record.Client) is { } player)
        {
            player.Registry.Set(ClientRegistry.Main, "TEAM", record.TeamIndex);
            player.Registry.Set(ClientRegistry.Main, "TEAMICON", "ICON_" + record.Team);
        }

        Respawn(record);
    }

    /// <summary>
    /// The members of the teams anew, an empty team made by name dropped, every record's place
    /// among the teams. Р15: the original counted only at a team change, so a team whose last player
    /// left still had members, and the others won by wiping out nobody.
    /// </summary>
    protected override void RecordsChanged() => Recount();

    private void Recount()
    {
        foreach (var each in _teams) { each.Members = 0; }
        foreach (var each in Records)
        {
            if (each.Team.Length == 0) { continue; }
            var found = Team(each.Team) ?? (FixedTeams ? _teams.FirstOrDefault() : Add(each.Team));
            if (found is null) { continue; }
            each.Team = found.Name;
            found.Members++;
        }

        if (!FixedTeams) { _teams.RemoveAll(each => each.Members == 0); }
        foreach (var each in Records)
        {
            each.TeamIndex = _teams.FindIndex(t => t.Name.Equals(each.Team, StringComparison.OrdinalIgnoreCase));
            if (each.TeamIndex < 0 && each.Team.Length > 0) { World.Log?.Invoke($"WARNING: Char {each.Name} was assigned team -1"); }
        }
    }

    private MatchTeam Add(string name)
    {
        var team = new MatchTeam(name);
        _teams.Add(team);
        return team;
    }

    /// <summary>
    /// Slot 90 (10055C70): a record in play takes the starts of its team in a random order and the
    /// first one free — no character in a box 13 × 13 × 32 above it; with every one taken the first
    /// of them, without any a random start of any team; the dead and the overview as in P3. A start
    /// without TEAM is Light's (team 0).
    /// </summary>
    protected override Matrix4x4 SpawnPosition(PlayerRecord record)
    {
        if ((record.Flags & (MatchFlags.Eliminated | MatchFlags.Overview)) != 0) { return base.SpawnPosition(record); }
        World.Log?.Invoke($"Looking for spawn-position for team {Number(record.TeamIndex)}, player {record.Name}");
        var starts = World.Objects.Where(obj => !obj.IsDestroyed && obj.ClassName.Equals("Info_Player_Start", StringComparison.OrdinalIgnoreCase)).ToList();
        if (starts.Count == 0)
        {
            World.Log?.Invoke("WARNING: No player start positions on map.");
            return base.SpawnPosition(record);
        }

        var chosen = World.WorldMatrix(starts[World.Random(starts.Count)].Index);
        chosen.Translation += Vector3.UnitZ;
        var own = starts.Where(start => Math.Max(0, start.Core.Data0) == record.TeamIndex).ToList();
        for (var i = 0; i < own.Count; i++)
        {
            var other = World.Random(own.Count);
            (own[i], own[other]) = (own[other], own[i]);
        }

        if (own.Count == 0) { return chosen; }
        chosen = World.WorldMatrix(own[0].Index);
        foreach (var start in own)
        {
            var at = World.WorldMatrix(start.Index);
            at.Translation += Vector3.UnitZ;
            // The record's own character goes before the new one appears (RespawnChar), so it takes no start.
            if (Game.StartFree(at, record.Object))
            {
                World.Log?.Invoke($"(CWObject_P3TeamDM::OnGetSpawnPosition) Spawn pos {Number(start.Index)} was selected");
                return at;
            }

            World.Log?.Invoke($"(CWObject_P3TeamDM::OnGetSpawnPosition) Spawn pos {Number(start.Index)} is occupied.");
        }

        return chosen;
    }

    // ---- The scoreboard (slot 89, 10055660) ----

    protected override void PublishTeams(RegistryNode board, PlayerRecord viewer)
    {
        var teams = new RegistryNode("TEAMS", "");
        for (var i = 0; i < _teams.Count; i++)
        {
            var row = new RegistryNode(Number(i), "");
            row.SetValue("NAME", _teams[i].Name);
            row.SetValue("SCORE", Number(_teams[i].Wins));
            row.SetValue("MEMBERS", Number(_teams[i].Members));
            teams.Add(row);
        }

        board.Add(teams);
        if (TeamOf(viewer) is { } own)
        {
            board.SetValue("LINE0", own.Lines[0]);
            board.SetValue("LINE1", own.Lines[1]);
        }

        board.SetValue("GOLD", Number(viewer.Gold));
    }

    protected static string Parameter(string text, string value) => text + "§p0" + value + "§pq";
}
