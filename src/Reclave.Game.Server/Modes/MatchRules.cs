using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Characters;
using Reclave.Game.Server.AI;

namespace Reclave.Game.Server;

/// <summary>The match state, the byte +332 of CWObject_P3 (GameClasses.dll 10053BF0).</summary>
public enum MatchState : byte
{
    /// <summary>The match restarts: slot 74 resets the scores, slot 71 starts a countdown at once.</summary>
    Reset = 0,

    /// <summary>The players appear frozen until ROUNDCOUNTDOWN passes (slot 71 → slot 72).</summary>
    Countdown = 1,

    /// <summary>The round goes on until slot 79 says it is over (slot 73).</summary>
    Playing = 2,

    /// <summary>The round is over; ROUNDRESTARTDELAY later a new countdown starts, scores stay.</summary>
    RoundOver = 3,

    /// <summary>The match is over: everyone is a SpectatorIntermission until the restart (slot 76).</summary>
    Intermission = 4,
}

/// <summary>The flags of a record, +76 of CP3Char (multiplayer.md §Запись игрока CP3Char).</summary>
[Flags]
public enum MatchFlags
{
    None = 0,

    /// <summary>The hit sound went to this player in this tick.</summary>
    HitSound = 1,

    /// <summary>Dead without a respawn until the next countdown (NORESPAWN).</summary>
    Eliminated = 2,

    /// <summary>A spectator by choice (ENTERSPECTATOR, <c>cmd2 spectator</c>).</summary>
    Spectator = 4,

    /// <summary>Looks around from an info_intermission until it joins the game.</summary>
    Overview = 8,
}

/// <summary>
/// The rules of the network modes, CWObject_P3 (analysis/gameplay/multiplayer.md §Режимы игры):
/// the records of the players, the match and its rounds with a countdown, the death until the round
/// ends, respawns, spectators, the limits of time and score and the chat. The game object
/// (<see cref="GameObject"/>) of the classes P3DM and P3TeamDM hands it the slots of the
/// original's vtable; the campaign never has one. Times are seconds, as the original's doubles,
/// and grow by 0.05 a tick the same way, so a limit falls on the original's tick.
/// </summary>
internal abstract partial class MatchRules
{
    private int _intermissionStart = -1;

    protected MatchRules(GameObject game) => Game = game;

    public GameObject Game { get; }

    protected ServerWorld World => Game.World;

    /// <summary>The name the scoreboard shows the mode by (SCORE_DM, SCORE_TDM).</summary>
    public abstract string Mode { get; }

    // Keys (CWObject_P3::OnEvalKey 10052500; defaults of OnCreate 10056650).
    /// <summary>SELFFIRE: the filter's, as slot 84 has it; a character's own blow never gets that far (decisions.md 41).</summary>
    public bool SelfFire { get; set; }
    public string HurtSound { get; set; } = "";
    public bool EnterSpectator { get; set; }
    public bool EnterIntermission { get; set; }
    public string EnterWindow { get; set; } = "";
    public bool NoRespawn { get; set; } = true;
    public bool AllInvulnerable { get; set; }
    public double TimeLimit { get; set; }
    public double RestartDelay { get; set; } = 15;
    public double RoundTimeLimit { get; set; }
    public double RoundCountdown { get; set; } = 5;
    public double RoundRestartDelay { get; set; } = 5;

    /// <summary>The limit of the score, +576: frags in DM, won rounds in TeamDM. The original has no key for it; the remake's is SCORELIMIT.</summary>
    public int ScoreLimit { get; set; }

    public MatchState State { get; private set; }

    /// <summary>Seconds of the match (+552).</summary>
    public double MatchTime { get; private set; }

    /// <summary>Seconds of the round (+584); while it is over, the limit plus the time since.</summary>
    public double RoundTime { get; private set; }

    /// <summary>Who reached the score limit (+492): a record's place in DM, a team's in TeamDM; −1 for none.</summary>
    public int Winner { get; protected set; } = -1;

    /// <summary>The records in the order of their places (+17080); a place freed by a leaver is taken again.</summary>
    public IEnumerable<PlayerRecord> Records => Game.RecordTable.Values.OrderBy(record => record.Place);

    /// <summary>The records by frags, best first, the earlier on a tie (slot 87, 10056D10).</summary>
    public IReadOnlyList<PlayerRecord> Ranking =>
        [.. Records.Select((record, order) => (record, order)).OrderByDescending(p => p.record.Frags).ThenBy(p => p.order).Select(p => p.record)];

    public static MatchRules? For(GameObject game, string className) => className.ToUpperInvariant() switch
    {
        "P3DM" => new DeathmatchRules(game),
        "P3TEAMDM" => new TeamDeathmatchRules(game),
        _ => null,
    };

    /// <summary>Slot 16: a key of the server registry or of a Game_Settings; false passes it to the game object.</summary>
    public virtual bool EvalKey(string key, RegistryNode node)
    {
        var value = node.Value;
        switch (key)
        {
            case "SELFFIRE": SelfFire = KeyFlags.Number(value) != 0; return true;
            case "SND_HURTPLAYER": HurtSound = value; return true;
            case "ENTERSPECTATOR": EnterSpectator = KeyFlags.Number(value) != 0; return true;
            case "ENTERINTERMISSION": EnterIntermission = KeyFlags.Number(value) != 0; return true;
            case "ENTERWINDOW": EnterWindow = value; return true;
            case "NORESPAWN": NoRespawn = KeyFlags.Number(value) != 0; return true;
            case "ALLINVURNABLE": AllInvulnerable = KeyFlags.Number(value) != 0; return true;
            case "TIMELIMIT": TimeLimit = KeyFlags.Number(value); return true;
            case "RESTARTDELAY": RestartDelay = KeyFlags.Number(value); return true;
            case "ROUNDTIMELIMIT": RoundTimeLimit = KeyFlags.Number(value); return true;
            case "ROUNDCOUNTDOWN": RoundCountdown = KeyFlags.Number(value); return true;
            case "ROUNDRESTARTDELAY": RoundRestartDelay = KeyFlags.Number(value); return true;
            case "SCORELIMIT": ScoreLimit = Math.Max(0, KeyFlags.Number(value)); return true;
            // Read and never used by the original (multiplayer.md §Ключи правил).
            case "LOCKEDCHASECAM" or "TKPUNISH" or "TKREPORT" or "TKKICKCOUNT" or "JOINROUNDTIMELIMIT"
                or "ROUNDUPGRADETIMELIMIT" or "ROUNDUPGRADEWINDOW" or "FANTASYNAMEGEN":
                return true;
            case "AI_NUMPURSUITS" or "AI_NUMMELEE":
                AiWorld.Of(World).Configure(key, value); return true;
            case "SCRIPT_TEST" or "SCRIPT_TEST2":
                // The developers' test scripts of the template EnclaveDM: the remake runs no scripts.
                World.Log?.Invoke($"(CWObject_P3::OnEvalKey) {key}: the remake runs no test scripts.");
                return true;
            default: return false;
        }
    }

    /// <summary>The keys are read (the server registry at creation, a Game_Settings later).</summary>
    public virtual void FinishKeys() { }

    // ---- The match (slots 27, 70–80) ----

    /// <summary>The game's tick (slot 27, 100585A0), before the records.</summary>
    public void Refresh()
    {
        MatchTime += 0.05;
        if (State == MatchState.Reset) { ResetMatch(); StartCountdown(); }
        switch (State)
        {
            case MatchState.Countdown:
                // Р15: the original counts the countdown only while ROUNDTIMELIMIT ≠ 0, so a countdown
                // with no round limit froze the players for good (Sv.xrg sets roundcountdown 0 for it).
                RoundTime += 0.05;
                if (RoundTime >= RoundCountdown) { StartRound(); }
                break;
            case MatchState.RoundOver:
                RoundTime += 0.05;
                if (RoundTime > RoundRestartDelay + RoundTimeLimit) { StartCountdown(); }
                break;
            default:
                if (RoundTimeLimit != 0) { RoundTime += 0.05; }
                break;
        }

        // Р15: the original waits until TIMELIMIT + RESTARTDELAY of the match's time, so a match won by
        // its score limit early stood in the intermission until the time limit would have run out.
        if (State == MatchState.Intermission && World.Tick - _intermissionStart > RestartDelay * 20) { SetState(MatchState.Reset); }
        CheckRules();
        foreach (var record in Records.ToList()) { RefreshRecord(record); }
    }

    // Slot 80 (10053370): a round over ends; a match over goes to the intermission.
    private void CheckRules()
    {
        if (State == MatchState.Playing && RoundOver()) { EndRound(); }
        if (State is MatchState.Playing or MatchState.Countdown && MatchOver()) { StartIntermission(); }
    }

    /// <summary>Slot 78 (10051010): only with TIMELIMIT: the time ran out or the score limit is reached.</summary>
    protected bool MatchOver() => TimeLimit > 0 && (MatchTime > TimeLimit || ScoreLimitReached());

    /// <summary>Slot 77: P3 has none; P3DM — exactly one player reached the limit.</summary>
    protected virtual bool ScoreLimitReached() => false;

    /// <summary>Slot 79 (10051050): the round's time ran out.</summary>
    protected virtual bool RoundOver() => RoundTimeLimit > 0 && RoundTime > RoundTimeLimit;

    /// <summary>Slot 74 (100532F0): frags and deaths to zero, everyone appears anew.</summary>
    protected virtual void ResetMatch()
    {
        foreach (var record in Records) { record.Frags = 0; record.Deaths = 0; record.RespawnRequested = true; }
        Winner = -1;
        MatchTime = 0;
        RoundTime = 0;
    }

    /// <summary>Slot 71 (10056AC0): the dead come back, everyone appears frozen.</summary>
    protected virtual void StartCountdown()
    {
        World.SendConsole(-1, "(CWObject_P3::OnRoundStartCountdown)");
        foreach (var record in Records) { record.Flags &= ~MatchFlags.Eliminated; record.RespawnRequested = true; }
        SetCharacterFlags(null, CharacterFlags.Immobile, 0);
        SetState(MatchState.Countdown);
        RoundTime = 0;
    }

    // Slot 72 (10056BB0).
    private void StartRound()
    {
        World.SendConsole(-1, "(CWObject_P3::OnRoundStart)");
        SetCharacterFlags(null, 0, CharacterFlags.Immobile);
        SetState(MatchState.Playing);
        RoundTime = 0;
    }

    /// <summary>Slot 73 (10056C50): the characters drop a cutscene skip (0x140), the round's time stands at its limit.</summary>
    public void EndRound()
    {
        foreach (var record in Records)
        { if (World[record.Object] is CharacterObject) { World.Send(record.Object, new ObjectMessage(GameMessages.ResetCutsceneSkip)); } }
        World.SendConsole(-1, "(CWObject_P3::OnRoundEnded)");
        SetState(MatchState.RoundOver);
        RoundTime = RoundTimeLimit;
    }

    // Slot 76 (10056CF0).
    private void StartIntermission()
    {
        SetState(MatchState.Intermission);
        foreach (var record in Records) { record.RespawnRequested = true; }
    }

    private void SetState(MatchState state)
    {
        if (state == MatchState.Intermission && State != MatchState.Intermission) { _intermissionStart = World.Tick; }
        State = state;
    }

    /// <summary>Slot 41 (10051FB0): 0x1000 to one record's character or to everyone's.</summary>
    protected void SetCharacterFlags(PlayerRecord? record, ObjectFlags set, ObjectFlags clear)
    {
        foreach (var each in record is null ? Records : [record])
        {
            if (World[each.Object] is CharacterObject { IsSpectator: false })
            { World.Send(each.Object, new ObjectMessage(GameMessages.SetCharacterFlags, (int)set, (int)clear)); }
        }
    }

    // ---- The records (slots 30, 50, 61, 69, 88, 90, 91) ----

    /// <summary>0x10: a new record in overview (flag 8), with its gold at zero (slots 67, 95).</summary>
    public void Connected(int client)
    {
        var place = 0;
        while (Game.RecordTable.Values.Any(r => r.Place == place)) { place++; }
        var record = new PlayerRecord(client) { Place = place, Name = "Noname", Flags = MatchFlags.Overview };
        Game.RecordTable[client] = record;
        SetGold(record, 0);
        // The remake's network sends no 0x14 with 0x10: the variables of the Hello are read now.
        Variables(client);
    }

    /// <summary>0x11 (10058E40): the record goes, its character with it.</summary>
    public void Left(int client)
    {
        if (!Game.RecordTable.Remove(client, out var record)) { return; }
        World.SendConsole(-1, $"{record.Name} disconnected with {Number(record.Frags)} frags.");
        if (World[record.Object] is { } body && body.Index != ServerWorld.GameObjectIndex) { World.Destroy(body.Index); }
        RecordsChanged();
    }

    /// <summary>A record went: the rules recount what depends on the records (TeamDM's teams).</summary>
    protected virtual void RecordsChanged() { }

    /// <summary>0x14 (10058E40): NAME, TEAM (Light) and MODEL of the client.</summary>
    public void Variables(int client)
    {
        if (!Game.RecordTable.TryGetValue(client, out var record) || World.PlayerOf(client) is not { } player) { return; }
        var name = player.Variables.GetValueOrDefault("NAME") is { Length: > 0 } given ? given : "Player";
        if (name != record.Name)
        {
            // Р15: the original prints the new name through %d - a number - when the record had none.
            World.SendConsole(-1, record.Name is "" or "Noname" ? $"{name} connected." : $"{record.Name} changed name to {name}.");
            record.Name = name;
        }

        // A character chosen in the window stays: MODEL is only for a client without one.
        if (record.Loadout is null) { record.Character = Game.PlayableModel(client, player.Variables.GetValueOrDefault("MODEL")); }
        // Р15: the original compares TEAM with the record's team, which a fixed team renames ("dark" →
        // "Dark"), so every later 0x14 changed the team again: zero frags and a respawn. The remake
        // acts when the client's TEAM changes.
        var team = player.Variables.GetValueOrDefault("TEAM") is { Length: > 0 } teamName ? teamName : "Light";
        if (!team.Equals(record.TeamRequest, StringComparison.Ordinal)) { record.TeamRequest = team; ChangeTeam(record, team); }
    }

    /// <summary>0x12, slot 61 (10050E10): flags of ENTERSPECTATOR and ENTERINTERMISSION, a character, the window.</summary>
    public void Entered(int client)
    {
        if (!Game.RecordTable.TryGetValue(client, out var record)) { return; }
        if (World.PlayerOf(client) is not { } player)
        {
            World.Log?.Invoke("WARNING: (OnMessage) Client does not have a player-object.");
            return;
        }

        record.Entered = true;
        if (EnterSpectator) { record.Flags |= MatchFlags.Spectator; }
        if (EnterIntermission) { record.Flags |= MatchFlags.Overview; }
        if (World[player.Object] is null) { Respawn(record); }
        World.SendConsole(-1, $"{record.Name} entered this realm.");

        // A client that shows the window (SELECTCLASS 1) stays in the overview until its choice comes
        // (decisions.md 44). Any other enters as the window's «Enter game» would have it, cmd2
        // spectator 0 and cmd joingame (decisions.md 42).
        if (OpenWindow(record)) { return; }
        Command(record, "SPECTATOR", "0");
        Command(record, "JOINGAME", "");
    }

    /// <summary>Slot 69 (10050F90): a record asked to appear does now.</summary>
    protected virtual void RefreshRecord(PlayerRecord record)
    {
        record.Flags &= ~MatchFlags.HitSound;
        if (record.RespawnRequested) { Respawn(record); }
        else if (World[record.Object] is CharacterObject { IsWaitingForPlace: true } waiting) { waiting.TryPlace(); }
    }

    /// <summary>
    /// RespawnChar (slot 50, 10050830): the record's character goes and the template of slot 91
    /// appears where slot 90 says, made the client's; a character in the countdown stands frozen
    /// (slot 92).
    /// </summary>
    public void Respawn(PlayerRecord record)
    {
        record.RespawnRequested = false;
        // A record whose client has not entered the game yet gets its character with 0x12.
        if (!record.Entered) { return; }
        if (World.PlayerOf(record.Client) is not { } player)
        {
            World.Log?.Invoke("WARNING: (RespawnChar) Client does not have a player-object.");
            return;
        }

        var at = SpawnPosition(record);
        var previous = ObjectReference.None;
        var previousBody = World[player.Object] as CharacterObject;
        if (World[player.Object] is { IsDestroyed: false } old && old.Index != ServerWorld.GameObjectIndex)
        {
            previous = World.Reference(old.Index);
            World.Destroy(old.Index);
        }
        var template = Template(record);
        var index = World.Create(template, at, parameters: [player.Slot]);
        if (index < 0)
        {
            World.Log?.Invoke($"(CWObject_P3::RespawnChar) Unable to spawn '{template}' for client {Number(record.Client)}.");
            record.Object = 0;
            return;
        }

        record.Object = index;
        World.SetPlayerObject(player.Slot, index);
        player.SetFlagsOf(index, GameObject.OwnFlags);
        // The old body's shots and effects still fly: their hits and kills are this record's.
        World.PassOwned(previous, index);
        if (previousBody is not null && World[index] is CharacterObject body) { body.TakeCompanions(previousBody); }
        if (World[index] is CharacterObject { IsSpectator: false })
        {
            // The remake gives every player's character the team −4, an enemy of all: the original
            // left the template's TEAM, and two characters of one team never hurt each other, so the
            // modes' players of one side could not fight (decisions.md, «Отличия от оригинала»). Who
            // is whose ally is the damage filter's matter (slot 84), as the original meant.
            World.Send(index, new ObjectMessage(GameMessages.SetTeam, -4));
            if (record.Loadout is { } choice) { Game.GrantArenaEquipment(record, choice); }
            if (State == MatchState.Countdown) { SetCharacterFlags(record, CharacterFlags.Immobile, 0); }
        }
    }

    /// <summary>Slot 91 (100536E0): the intermission and the overview watch, the dead and spectators look on.</summary>
    protected virtual string Template(PlayerRecord record) =>
        State == MatchState.Intermission || (record.Flags & MatchFlags.Overview) != 0 ? "SpectatorIntermission"
        : (record.Flags & (MatchFlags.Eliminated | MatchFlags.Spectator)) != 0 ? "Spectator"
        : record.Character.Length > 0 ? record.Character : "Player";

    /// <summary>
    /// Slot 90 (10053520): the eliminated stays where it died; the overview looks from a random
    /// info_intermission; anyone else stands on an info_player_start, one unit up. The original took a
    /// random one unchecked, so two players could appear in one spot; the remake (owner, 2026-11-29)
    /// takes, of several starts, one farthest from the other players in play (a random one of equals).
    /// </summary>
    protected virtual Matrix4x4 SpawnPosition(PlayerRecord record)
    {
        if ((record.Flags & MatchFlags.Eliminated) != 0 && World[record.Object] is { IsDestroyed: false } body)
        { return World.WorldMatrix(body.Index); }
        var start = (record.Flags & MatchFlags.Overview) != 0 ? Random("Info_Intermission") : null;
        start ??= FarthestStart(record) ?? Random("Info_Player_Start");
        if (start is null) { return Matrix4x4.Identity; }
        var at = World.WorldMatrix(start.Index);
        at.Translation += Vector3.UnitZ;
        return at;
    }

    /// <summary>
    /// Of two or more starts, one whose nearest other player in play is farthest (the starts within a
    /// unit of the best are equals, one of them at random); null for fewer starts or nobody else in
    /// play — then the original's random start.
    /// </summary>
    private ServerObject? FarthestStart(PlayerRecord record)
    {
        var starts = World.Objects.Where(obj => !obj.IsDestroyed && obj.ClassName.Equals("Info_Player_Start", StringComparison.OrdinalIgnoreCase)).ToList();
        if (starts.Count < 2) { return null; }
        var others = Records.Where(other => other != record && other.Object != record.Object
                && World[other.Object] is CharacterObject { IsDestroyed: false, IsDead: false, IsSpectator: false })
            .Select(other => World.WorldMatrix(other.Object).Translation).ToList();
        if (others.Count == 0) { return null; }
        var distances = starts.Select(start =>
        {
            var at = World.WorldMatrix(start.Index).Translation;
            return others.Min(other => Vector3.Distance(at, other));
        }).ToList();
        var best = distances.Max();
        var equals = starts.Where((_, i) => distances[i] >= best - 1).ToList();
        return equals[World.Random(equals.Count)];
    }

    protected ServerObject? Random(string className)
    {
        var all = World.Objects.Where(obj => !obj.IsDestroyed && obj.ClassName.Equals(className, StringComparison.OrdinalIgnoreCase)).ToList();
        return all.Count == 0 ? null : all[World.Random(all.Count)];
    }

    /// <summary>Slot 88 (100511E0): no teams here — said once a record had one.</summary>
    public virtual void ChangeTeam(PlayerRecord record, string team)
    {
        if (record.Team.Length > 0) { World.SendConsole(record.Client, "This is not team-play."); }
        record.Team = team;
        World.PlayerOf(record.Client)?.Registry.Set(ClientRegistry.Main, "TEAM", -1);
    }

    // ---- Commands (slot 60, 10057BA0) ----

    /// <summary>A client's game command: joingame, spectator 0|1, gamestate (also as cmd/cmd2 lines).</summary>
    public bool Command(int client, string text)
    {
        if (!Game.RecordTable.TryGetValue(client, out var record)) { return false; }
        var parts = text.Trim().Split((char[])[' ', ','], 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) { return false; }
        if (parts[0].Equals("cmd", StringComparison.OrdinalIgnoreCase) || parts[0].Equals("cmd2", StringComparison.OrdinalIgnoreCase))
        {
            if (parts.Length < 2) { return false; }
            parts = parts[1].Split((char[])[' ', ','], 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        return Command(record, parts[0].ToUpperInvariant(), parts.Length > 1 ? parts[1].Trim('"') : "");
    }

    private bool Command(PlayerRecord record, string command, string argument)
    {
        switch (command)
        {
            case "JOINGAME":
                // 57: the overview ends; the record appears and its window closes.
                if ((record.Flags & MatchFlags.Overview) != 0)
                {
                    record.Flags &= ~MatchFlags.Overview;
                    record.RespawnRequested = true;
                    CloseWindow(record);
                }

                return true;
            case "SPECTATOR":
                // 59: a change of the spectator flag brings a respawn.
                var spectator = KeyFlags.Number(argument) != 0;
                if (spectator != ((record.Flags & MatchFlags.Spectator) != 0))
                {
                    record.Flags = spectator ? record.Flags | MatchFlags.Spectator : record.Flags & ~MatchFlags.Spectator;
                    record.RespawnRequested = true;
                    CloseWindow(record);
                }

                return true;
            case "LOADOUT":
                Choose(record, argument);
                return true;
            case "GAMESTATE":
                World.SendConsole(record.Client, "GAME STATE");
                World.SendConsole(record.Client, $"GameState: {Number((int)State)}");
                World.SendConsole(record.Client, string.Create(CultureInfo.InvariantCulture, $"MatchTime: {MatchTime:0} / {TimeLimit:0}"));
                World.SendConsole(record.Client, string.Create(CultureInfo.InvariantCulture, $"RoundTime: {RoundTime:0} / {RoundTimeLimit:0}"));
                return true;
            default:
                return false;
        }
    }

    private void CloseWindow(PlayerRecord record)
    {
        if (World.PlayerOf(record.Client) is { } player && player.Registry.Get(ClientRegistry.Main, "WINDOW") is { Length: > 0 })
        { player.Registry.Set(ClientRegistry.Main, "WINDOW", ""); }
    }

    // ---- Death, damage, chat (slots 54, 81–86) ----

    /// <summary>
    /// 0x12B, slot 83 (100533D0): outside the intermission the victim dies — without a respawn
    /// under NORESPAWN — and the killer scores (slot 82) or the victim loses a frag (slot 81).
    /// </summary>
    public void Killed(PlayerRecord? victim, PlayerRecord? killer)
    {
        if (State == MatchState.Intermission || victim is null) { return; }
        victim.Flags = NoRespawn ? victim.Flags | MatchFlags.Eliminated : victim.Flags & ~MatchFlags.Eliminated;
        victim.Deaths++;
        if (killer is not null && killer != victim) { Kill(killer, victim); }
        else { Suicide(victim); }
    }

    /// <summary>Slot 81 (10051080).</summary>
    protected virtual void Suicide(PlayerRecord victim)
    {
        victim.Frags--;
        DeathMessage(null, victim);
    }

    /// <summary>Slot 82 (100510A0).</summary>
    protected virtual void Kill(PlayerRecord killer, PlayerRecord victim)
    {
        killer.Frags++;
        DeathMessage(killer, victim);
    }

    /// <summary>Slot 85 (100510D0).</summary>
    protected void DeathMessage(PlayerRecord? killer, PlayerRecord victim) =>
        World.SendConsole(-1, killer is null ? $"{victim.Name} commit suicide." : $"{victim.Name} was killed by {killer.Name}.");

    /// <summary>ReviewV9 G9-1: whether two records play on one side; in deathmatch only a record with itself.</summary>
    public virtual bool Allies(PlayerRecord first, PlayerRecord second) => first == second;

    /// <summary>
    /// Ремейк: общая сторона записи для подсветки союзников клиентом, −1 — без союзников (в DM
    /// союзник только сам игрок). Записи с одной неотрицательной стороной — <see cref="Allies"/>.
    /// </summary>
    public virtual int AllySide(PlayerRecord record) => -1;

    /// <summary>
    /// Slot 84 (10053480): nothing under ALLINVURNABLE, between the rounds or after the match;
    /// oneself only with SELFFIRE; otherwise the damage as it is.
    /// </summary>
    public virtual int FilterDamage(PlayerRecord? attacker, PlayerRecord? victim, int damage)
    {
        if (AllInvulnerable || damage == 0 || State is MatchState.RoundOver or MatchState.Intermission) { return 0; }
        // ReviewV9 G9-3: "oneself" is a player's record hurting itself. Two parties without a record —
        // an NPC or the world hitting an NPC — were equal as null, and SELFFIRE 0 made NPCs unhurtable.
        if (attacker is not null && attacker == victim) { return SelfFire ? damage : 0; }
        if (HurtSound.Length > 0 && attacker is not null && (attacker.Flags & MatchFlags.HitSound) == 0)
        {
            // The original plays SND_HURTPLAYER to the attacker alone (Sound_Global); the remake has no
            // sound for one client yet, and no Sv*.xrg sets the key.
            attacker.Flags |= MatchFlags.HitSound;
        }

        return damage;
    }

    /// <summary>Slot 54 (10050D50): everyone hears.</summary>
    public virtual void Chat(PlayerRecord speaker, bool team, string text) => World.SendConsole(-1, $"{speaker.Name}: {text}");

    // ---- Gold (slots 95, 96) ----

    /// <summary>SetGold (100512E0): the record's gold and the client's GOLD.</summary>
    public void SetGold(PlayerRecord record, int gold)
    {
        record.Gold = gold;
        World.PlayerOf(record.Client)?.Registry.Set(ClientRegistry.Main, "GOLD", gold);
    }

    /// <summary>AddGold (10051330).</summary>
    public void AddGold(PlayerRecord record, int gold) => SetGold(record, (int)Math.Clamp((long)record.Gold + gold, int.MinValue, int.MaxValue));

    // ---- The scoreboard (slots 89, 98) ----

    /// <summary>
    /// What a client's scoreboard and HUD show (slots 89 and 98), as the node MATCH of its channel
    /// <see cref="ClientRegistry.Scoreboard"/>: the original wrote lines of text when the character
    /// asked (0x80 with the button scores); the remake keeps the data and the client lays it out
    /// (docs/architecture.md, «Реестр клиента»). The registry sends a channel only when it changed.
    /// </summary>
    public virtual void Publish()
    {
        foreach (var record in Records)
        {
            if (World.PlayerOf(record.Client) is not { } player) { continue; }
            var board = new RegistryNode("MATCH", "");
            board.SetValue("MODE", Mode);
            board.SetValue("STATE", Number((int)State));
            board.SetValue("SELF", Number(record.Place));
            if (TimeLimit > 0) { board.SetValue("TIMELEFT", Number((int)Math.Floor(Math.Max(0, TimeLimit - MatchTime)))); }
            if (RoundTimeLimit > 0 && State != MatchState.Intermission)
            { board.SetValue("ROUNDTIMELEFT", Number((int)Math.Floor(Math.Max(0, RoundTimeLimit - Math.Min(RoundTime, RoundTimeLimit))))); }
            if (ScoreLimit > 0) { board.SetValue("SCORELIMIT", Number(ScoreLimit)); }
            board.SetValue("WINNER", Number(Winner));
            PublishTeams(board, record);
            var players = new RegistryNode("PLAYERS", "");
            foreach (var each in Ranking)
            {
                var row = new RegistryNode(Number(each.Place), "");
                row.SetValue("NAME", each.Name);
                row.SetValue("TEAM", Number(each.TeamIndex));
                row.SetValue("FRAGS", Number(each.Frags));
                row.SetValue("DEATHS", Number(each.Deaths));
                row.SetValue("FLAGS", Number((int)(each.Flags & ~MatchFlags.HitSound)));
                row.SetValue("CONNECTING", each.Entered ? "0" : "1");
                players.Add(row);
            }

            board.Add(players);
            var channel = player.Registry.Channel(ClientRegistry.Scoreboard);
            var at = channel.IndexOf("MATCH");
            if (at >= 0)
            {
                if (Same(channel.Children[at], board)) { continue; }
                channel.SetChild(at, board);
            }
            else { channel.Add(board); }

            player.Registry.Touch(ClientRegistry.Scoreboard);
        }
    }

    /// <summary>The teams a client's board shows; none without teams.</summary>
    protected virtual void PublishTeams(RegistryNode board, PlayerRecord viewer) { }

    private static bool Same(RegistryNode a, RegistryNode b) =>
        a.Key == b.Key && a.Value == b.Value && a.Children.Count == b.Children.Count
        && a.Children.Zip(b.Children).All(pair => Same(pair.First, pair.Second));

    protected static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
