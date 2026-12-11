using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Characters;
using Reclave.Game.Server.AI;

namespace Reclave.Game.Server;

/// <summary>
/// The game object <c>__GAMECONTROL__</c> (CWObject_Game → P3DM → GameCampaign,
/// analysis/gameplay/game.md, multiplayer.md §Смерть, возрождение, очки): a record per client; for
/// a client that entered the game a character from the template of its MODEL
/// (<see cref="DefaultCharacter"/> without one) on a player start one unit up, in the client's
/// player slot and with the flags 0x120 for that client — 0x100 sends it the character's velocity,
/// 0x20 marks the character its own (GameClasses.dll 10050830, 100509B0); a dead character asking to
/// appear (0x12F) marks its record, and the game's own tick gives it a new one in place of the old
/// body (10050F90). The world keeps it through world changes, so the records live on;
/// every client's character comes again with its next 0x12. The campaign — challenges, equipment,
/// briefings, saves — is stage 6.
/// </summary>
public sealed partial class GameObject : ServerObject<GameState>
{
    /// <summary>Первый сценарный 0x128 текущего мира; переход кампании выполняется на этапе 6.</summary>
    public int? LevelResult { get; private set; }
    public int LevelResultTick { get; private set; } = -1;
    public string LevelResultReason { get; private set; } = "";
    /// <summary>The character a client without MODEL plays (User.cfg's MODEL=Player_Paladin).</summary>
    public const string DefaultCharacter = "Player_Paladin";

    /// <summary>The flags a player's character has for its client (0x20 + 0x100).</summary>
    public const ObjectFlags OwnFlags = ObjectFlags.HighPrecision | ObjectFlags.SendVelocity;

    private readonly Dictionary<int, PlayerRecord> _records = [];

    /// <summary>The records of the clients, by client.</summary>
    public IReadOnlyDictionary<int, PlayerRecord> Records => _records;

    // Shared party gold (owner decision 2026-10-28, decision 27): in a campaign
    // mission every player's hero reads and writes this one purse - during play
    // (each hero's HUD shows it) and on the mission-end screen alike.
    internal int PartyCoins { get; private set; }

    internal void SetPartyCoins(int value)
    {
        PartyCoins = value;
        foreach (var record in _records.Values)
        { if (World[record.Object] is CharacterObject hero) { hero.State.HudCoins = value; } }
    }

    /// <summary>Помощь прицела (10151F80): выключена до привязки к сложности кампании на этапе 6.</summary>
    public bool AutoAimEnabled { get; set; }
    public bool DamageIndication { get; set; } = true;
    /// <summary>GC10040B65: строки волн SURVIVAL_ENEMIES; состав волны разделён знаком +.</summary>
    public IReadOnlyList<string> SurvivalWaves { get; private set; } = [];

    private int _cutsceneEnd;
    private int _cutsceneFade;
    private ObjectReference _cutsceneCamera;
    private int _cutsceneClient = -1;
    private ObjectReference _cutsceneSkipSource = ObjectReference.None;

    internal bool RequestCutsceneSkip(CharacterObject actor)
    {
        if (World.Paused || State.GameMode is not (2 or 6) || _cutsceneSkipSource != ObjectReference.None
            || World.PlayerOfObject(actor.Index) is not { Client: >= 0 } player
            || !_records.TryGetValue(player.Client, out var record) || record.Object != actor.Index
            || !ValidCutscene(actor) || World.Tick > int.MaxValue - 8) { return false; }
        _cutsceneSkipSource = World.Reference(actor.Index);
        actor.ScheduleCutsceneSkip();
        World.Send(Index, new ObjectMessage(GameMessages.Fade, 300));
        World.Log?.Invoke($"Пропуск сцены: клиент={player.Client}, запрос={World.Tick}, перемотка={actor.CutsceneSkipTick}.");
        return true;
    }

    private bool ValidCutscene(CharacterObject actor) => !actor.IsDestroyed
        && (CampaignPhase == 6 && _campaignCutsceneEnd > 0
            || (actor.Core.Flags & CharacterFlags.CutsceneCamera) != 0
                && (actor.State.CutsceneTarget == 0 || World[actor.State.CutsceneTarget] is { IsDestroyed: false } camera
                    && camera.Generation == actor.State.CutsceneGeneration));

    internal bool BeginCutsceneTimeLeap(CharacterObject actor)
    {
        if (World.Reference(actor.Index) != _cutsceneSkipSource || State.GameMode is not (2 or 6) || !ValidCutscene(actor))
        { CancelCutsceneSkip(actor); return false; }
        // GC:10133EE0/1014B890: отрицательная камера завершается после затемнения без timeleap.
        if (actor.State.CutsceneTarget == 0 && !(CampaignPhase == 6 && _campaignCutsceneEnd > 0))
        { EndInGameCutscene(); return false; }
        State.TimeLeap = true;
        World.Log?.Invoke($"Перемотка сцены: начало, такт={World.Tick}.");
        return true;
    }

    internal void CancelCutsceneSkip(CharacterObject actor, bool restoreFade = false)
    {
        if (new ObjectReference(actor.Index, actor.Generation) != _cutsceneSkipSource) { return; }
        if (State.TimeLeap) { World.Log?.Invoke($"Перемотка сцены: окончание, такт={World.Tick}."); }
        _cutsceneSkipSource = ObjectReference.None;
        State.TimeLeap = false;
        if (restoreFade && State.GameMode == 2) { World.Send(Index, new ObjectMessage(GameMessages.Fade, -500)); }
    }

    private void ResetCutsceneSkip()
    {
        foreach (var record in _records.Values) { World.Send(record.Object, new ObjectMessage(GameMessages.ResetCutsceneSkip)); }
        _cutsceneSkipSource = ObjectReference.None;
        State.TimeLeap = false;
    }

    internal void SetInGameCutsceneWindow(CharacterObject actor, bool active)
    {
        if (World.PlayerOfObject(actor.Index) is not { } player) { return; }
        if (CampaignPhase == 6 && _campaignCutsceneEnd > 0)
        {
            if (active) { PublishCampaign(actor.State.CutsceneTarget, actor.State.CutsceneGeneration); }
            return;
        }
        if (active || player.Registry.Get(ClientRegistry.Main, "WINDOW") == "ingame_cutscene")
        { player.Registry.Set(ClientRegistry.Main, "WINDOW", active ? "ingame_cutscene" : ""); }
    }

    internal bool EndInGameCutscene(CharacterObject? source = null)
    {
        if (State.GameMode != 2) { return false; }
        ResetCutsceneSkip();
        _cutsceneEnd = 0;
        var actors = World.Players.Where(p => p is not null).Select(p => World[p!.Object]).OfType<CharacterObject>().ToList();
        if (source is not null && !actors.Contains(source)) { actors.Add(source); }
        foreach (var actor in actors)
        {
            if (!actor.InCutscene) { continue; }
            World.Send(actor.Index, new ObjectMessage(GameMessages.SetCharacterFlags, 0,
                (int)(CharacterFlags.Immobile | CharacterFlags.Hidden)));
            SetInGameCutsceneWindow(actor, false);
            if (World.PlayerOfObject(actor.Index) is { } player) { SetCutscene(player, 0); }
            else { World.Send(actor.Index, new ObjectMessage(GameMessages.CutsceneCamera)); }
        }
        AiWorld.Of(World).ScriptOnly = false;
        World.Send(Index, new ObjectMessage(GameMessages.Fade, -500));
        return true;
    }

    // A scene ends by a record to the hero it plays for, $activator: with his body gone it reaches
    // nobody, and the NPCs, which a scene holds still, stayed so for the rest of the level (decisions.md
    // 62; ReviewV11 W11-2). Another player's scene goes on and ends by its own record.
    private void EndCutsceneOfLeaver(CharacterObject leaver)
    {
        foreach (var player in World.Players)
        {
            if (player is not null && player.Object != leaver.Index && World[player.Object] is CharacterObject { InCutscene: true }) { return; }
        }
        EndInGameCutscene(leaver);
    }

    /// <summary>Диагностический вход CUTSCENE_CAMERATARGET; не запускает кампанию этапа 6.</summary>
    public bool StartCutscene(string cameraName, float seconds, float fadeSeconds = 2, int client = -1)
    {
        if (World.FindRandom(cameraName) is not { } camera || !float.IsFinite(seconds) || seconds <= 0
            || Math.Ceiling((double)seconds * 20) > int.MaxValue - World.Tick || !float.IsFinite(fadeSeconds) || fadeSeconds < 0) { return false; }
        EndCutscene();
        _cutsceneCamera = World.Reference(camera.Index);
        _cutsceneClient = client;
        _cutsceneEnd = World.Tick + (int)Math.Ceiling(seconds * 20);
        _cutsceneFade = (int)Math.Min(Math.Ceiling((double)fadeSeconds * 20), _cutsceneEnd - World.Tick);
        foreach (var player in World.Players)
        { if (player is not null && (client < 0 || player.Client == client)) { SetCutscene(player, camera.Index); } }
        var activator = World.Players.FirstOrDefault(p => p is not null && (client < 0 || p.Client == client))?.Object ?? -1;
        World.Send(camera.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: activator));
        return true;
    }

    private void SetCutscene(Player player, int camera)
    {
        player.Registry.Set(ClientRegistry.Main, ClientRegistry.ForceCameraTarget, camera);
        player.Registry.Set(ClientRegistry.Main, ClientRegistry.ForceCameraGeneration, camera > 0 ? World[camera]?.Generation ?? 0 : 0);
        World.Send(player.Object, new ObjectMessage(GameMessages.CutsceneCamera, camera));
    }

    private void EndCutscene()
    {
        if (_cutsceneEnd == 0) { return; }
        foreach (var player in World.Players)
        {
            if (player is not null && player.Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraTarget) == _cutsceneCamera.Index
                && player.Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraGeneration) == _cutsceneCamera.Generation)
            { SetCutscene(player, 0); }
        }
        _cutsceneEnd = 0;
        ResetCutsceneSkip();
        if (State.GameMode == 2) { World.Send(Index, new ObjectMessage(GameMessages.Fade, -500)); }
    }
    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (Match?.EvalKey(key, node) == true) { return true; }
        if (key == "SURVIVAL_ENEMIES")
        { SetSurvivalWaves(node.Value); return true; }
        if (key == "GAME_DAMAGEINDICATION") { DamageIndication = KeyFlags.Number(node.Value) != 0; return true; }
        if (key is "AI_NUMPURSUITS" or "AI_NUMMELEE" or "CHAR_AI" or "CHAR_MOVE" or "AI_SCRIPTONLY")
        { AiWorld.Of(World).Configure(key, node.Value); return true; }
        return base.OnEvalKey(key, node);
    }

    internal void FinishSettings() => OnFinishEvalKeys();

    protected override int OnMessage(in ObjectMessage message)
    {
        if (Match is { } match && MatchMessage(match, message) is { } answer) { return answer; }
        switch (message.Code)
        {
            case ObjectMessages.ClientGameCommand when message.Data is string command:
                return CampaignCommand(message.Param0, command) ? 1 : 0;
            case GameMessages.PossessionRequest: return RequestPossession(message) ? 1 : 0;
            case GameMessages.CharacterKilled:
                if (CampaignPhase == 2 && message.Param0 < 0 && MissionFlag("ENEMYCOUNT"))
                { CampaignEnemyKills++; PublishCampaign(); }
                return 1;
            case 0x128:
                if (Campaign is not null && CampaignPhase != 2) { return 0; }
                if (LevelResult is null)
                {
                    LevelResult = message.Param0; LevelResultTick = World.Tick;
                    LevelResultReason = message.Param0 == 3 ? "§LGAME_CAMP_FLED" : message.Data as string ?? "";
                    var sender = World[message.Sender];
                    World.Log?.Invoke($"Результат уровня {World.WorldName}: 0x128;{message.Param0}, отправитель={message.Sender}, TARGETNAME={sender?.Name ?? "<нет>"}, шаблон={sender?.TemplateName ?? "<нет>"}, класс={sender?.ClassName ?? "<нет>"}, такт={World.Tick}.");
                    ResetCutsceneSkip();
                    EndCampaignChallenge();
                }
                return 1;
            case 0x129 when Campaign is not null && CampaignPhase == 2 && message.Param0 is >= 0 and < 32:
                _campaignSpecialAwards |= 1u << message.Param0; return 1;
            case 0x139:
                if (Campaign is not null && CampaignPhase != 2 && !MissionFlag("FORCEMAXGOLD"))
                { State.CoinLimit = (int)Math.Clamp((long)State.CoinLimit + message.Param0, 0, int.MaxValue); }
                return State.CoinLimit;
            case ObjectMessages.WorldLoaded:
                if (Campaign is null) { State.GameMode = 2; }
                CampaignWorldLoaded(); return 1;
            case GameMessages.DiagnosticCutscene when message.Data is CutsceneRequest request:
                if (request.Scripted)
                {
                    if (World.FindRandom(request.Target) is not { } sceneCamera) { return 0; }
                    var scenePlayer = World.Players.FirstOrDefault(p => p is not null && (request.Client < 0 || p.Client == request.Client));
                    if (scenePlayer is null) { return 0; }
                    World.Send(sceneCamera.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: scenePlayer.Object));
                }
                else if (!StartCutscene(request.Target, request.Seconds, request.FadeSeconds, request.Client)) { return 0; }
                if (!request.Scripted && request.StartObject.Length > 0)
                {
                    var startPlayer = World.Players.FirstOrDefault(p => p is not null && (request.Client < 0 || p.Client == request.Client));
                    World.Send(request.StartObject, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: startPlayer?.Object ?? -1));
                }
                return 1;
            case GameMessages.Fade:
                State.FadeFrom = message.Param0 < 0 ? 0xFF000000 : State.Color(World.Tick);
                State.FadeTo = message.Param0 < 0 ? 0 : 0xFF000000;
                State.FadeStart = World.Tick;
                State.FadeMilliseconds = (int)Math.Min(int.MaxValue, Math.Abs((long)message.Param0));
                return 1;
            case GameMessages.FadeColor: return unchecked((int)State.Color(World.Tick));
            case 317: return State.CoinLimit;
            case 133: return State.GameMode;
            case ObjectMessages.ClientConnected:
                _records[message.Param0] = new PlayerRecord(message.Param0);
                Update(message.Param0);
                if (CampaignPhase == 8) { RefreshEquipmentWait(); }
                return 1;
            case ObjectMessages.ClientVariables:
                Update(message.Param0);
                return 1;
            case ObjectMessages.Chat when message.Data is string text:
                // The campaign has no teams: every client hears it.
                World.SendConsole(-1, $"{(_records.TryGetValue(message.Param0, out var speaker) ? speaker.Name : "?")}: {text}");
                return 1;
            case ObjectMessages.ClientEntered:
                if (_records.TryGetValue(message.Param0, out var entered)) { entered.Entered = true; }
                Spawn(message.Param0);
                // One who enters the mission late takes part in its statistics from here.
                if (entered is not null) { CoopPlayer(entered.Object); }
                if (CampaignPhase == 8) { RefreshEquipmentWait(); }
                return 1;
            case ObjectMessages.ClientLeft:
                _possessions.Remove(message.Param0);
                if (_records.Remove(message.Param0, out var left))
                {
                    CampaignPlayerLeft(left);
                    if (World[left.Object] is { } body)
                    {
                        if (body is CharacterObject { InCutscene: true } actor) { EndCutsceneOfLeaver(actor); }
                        if (body is CharacterObject hero) { KeepMissionItems(hero); }
                        World.Destroy(body.Index);
                    }
                    LeaveCoopStats(message.Param0);
                }
                FinishCampaignEquipment(); PublishCampaign();
                if (CampaignPhase == 8) { RefreshEquipmentWait(); }
                return 1;
            case GameMessages.RespawnRequest:
                if (Campaign is not null) { return 0; }
                // 10058E40: only the record of player P0 is marked; the character comes in the game's
                // tick, so a request sent from inside the players' pass leaves the slots alone.
                foreach (var record in _records.Values)
                {
                    if (World.PlayerOf(record.Client) is { } player && player.Slot == message.Param0)
                    {
                        record.RespawnRequested = true;
                    }
                }

                return 1;
            case GameMessages.DamageFilter:
                return message.Param0;
            case ObjectMessages.WorldClosing:
                ResetCutsceneSkip();
                _possessions.Clear();
                LevelResult = null; LevelResultTick = -1;
                LevelResultReason = "";
                State = default; _cutsceneEnd = 0; _cutsceneCamera = ObjectReference.None;
                _campaignResultCamera = null;
                AiWorld.Of(World).Reset();
                // Вариант героя задаёт волны до размещения Game_Settings нового мира.
                SetSurvivalWaves(CampaignPhase == 9 ? _mission?.GetValue("SURVIVAL_ENEMIES") : null);
                ResetChallengeCounters();
                foreach (var record in _records.Values)
                {
                    record.Object = 0;
                    record.Entered = false;
                    record.Checkpoint = ObjectReference.None;
                    record.PreviousHost = ObjectReference.None;
                }

                return 1;
            default:
                return base.OnMessage(message);
        }
    }

    // The game's tick for each client (10050F90): a character asked for appears now; one that waits
    // for a place near its start tries it again (#7).
    protected override void OnRefresh()
    {
        if (Match is { } match) { RefreshMatch(match); return; }
        var campaignWorld = World.WorldNumber;
        RefreshCampaign();
        CheckEquipmentDeadline();
        if (World.WorldNumber != campaignWorld) { return; }
        if (World.RequestedWorld is not null) { return; }
        RefreshPossessions();
        foreach (var record in _records.Values.ToList())
        {
            // A blow held for a player's block lands on time even while its client's frames stall
            // (decisions.md, «Выбрано пользователем» 20).
            if (World[record.Object] is CharacterObject orbiting)
            { orbiting.RefreshCutsceneStart(); orbiting.RefreshCutsceneOrbit(); orbiting.SettleHeldBlows(); }
        }
        if (_cutsceneSkipSource != ObjectReference.None && (World[World.Resolve(_cutsceneSkipSource)] is not CharacterObject pending
            || State.GameMode is not (2 or 6) || !ValidCutscene(pending))) { ResetCutsceneSkip(); }
        if (World[World.Resolve(_cutsceneSkipSource)] is CharacterObject skipping) { skipping.RefreshCutsceneSkip(); }
        if (_cutsceneEnd > 0)
        {
            if (World.Resolve(_cutsceneCamera) < 0 || World.Tick >= _cutsceneEnd)
            {
                EndCutscene();
            }
            else if (_cutsceneSkipSource == ObjectReference.None && _cutsceneFade > 0 && World.Tick >= _cutsceneEnd - _cutsceneFade)
            { World.Send(Index, new ObjectMessage(GameMessages.Fade, _cutsceneFade * 50)); _cutsceneFade = 0; }
        }
        foreach (var record in _records.Values.ToList())
        {
            if (record.RespawnRequested)
            {
                record.RespawnRequested = false;
                Spawn(record.Client);
            }
            else if (World[record.Object] is CharacterObject { IsWaitingForPlace: true } waiting)
            {
                waiting.TryPlace();
            }
        }
    }

    // 0x14: NAME and MODEL as the client sent them; a MODEL that is no player's character — a
    // template Player_… of a playable class — gets the default one: a client could otherwise put
    // anything in the world (the stage 4 network plan, step 5).
    private void Update(int client)
    {
        if (_records.TryGetValue(client, out var record) && World.PlayerOf(client) is { } player)
        {
            record.Name = player.Variables.GetValueOrDefault("NAME") ?? "";
            record.Character = PlayableModel(client, player.Variables.GetValueOrDefault("MODEL"));
        }
    }

    // A template named Player_… whose chain of templates ends in a class players may play.
    private bool Playable(string model)
    {
        if (!model.StartsWith("Player_", StringComparison.OrdinalIgnoreCase) || World.Templates.Find(model) is null)
        {
            return false;
        }

        var keys = new Formats.Registry.RegistryNode(model, "");
        keys.SetValue("CLASSNAME", model);
        return World.Classes.IsPlayable(World.Templates.Chain(keys)[^1]);
    }

    // RespawnChar (slot 50, 10050830): the slot's object goes first (GW:100B92E0 destroys it), then
    // the template on a player start (slot 90, 10053520 — a random one, one up), created for the slot
    // (Player_SpawnObject, GW:100B9100) and made the slot's. False — no body was made.
    private bool Spawn(int client)
    {
        // Remake: a client still loading the world gets no body (decisions.md 64; ReviewV11 I11-1).
        if (!_records.TryGetValue(client, out var record) || !record.Entered || World.PlayerOf(client) is not { } player)
        {
            return false;
        }

        record.RespawnRequested = false;
        if (World[player.Object] is { IsDestroyed: false } old && old.Index != ServerWorld.GameObjectIndex)
        {
            World.Destroy(old.Index);
        }

        var starts = World.Objects.Where(obj => obj.ClassName.Equals("Info_Player_Start", StringComparison.OrdinalIgnoreCase) && !obj.IsDestroyed).ToList();
        var at = starts.Count == 0 ? Matrix4x4.Identity : World.WorldMatrix(starts[World.Random(starts.Count)].Index);
        if ((Campaign is null || CampaignPhase == 2) && EnginePathObject.EntryPastGuardianTrap(World) is { } pastTrap) { at = pastTrap; }
        at.Translation += Vector3.UnitZ;
        PrepareCampaignPlayer(record);
        var template = Campaign is null || CampaignPhase is 2 or 8
            || CampaignPhase == 6 && _campaignCutscene?.Find("CUTSCENE_SPAWNCHARACTER") is not null ? record.Character
            : CampaignPhase == 5 ? "SpectatorIntermission" : "Spectator";
        if (CampaignPhase == 5 && World.FindRandom("map") is { } mapCamera)
        { at = World.WorldMatrix(mapCamera.Index); at.Translation += Vector3.UnitZ; }
        if (CampaignPhase == 10)
        {
            // Р15: после очистки стартов нет, а точка камеры может лежать вплотную к BSP.
            // Сохранившийся примитив героя уже занимает свободное место; вид задаёт реестр камеры.
            if (_records.Values.Select(r => World[r.Object]).OfType<CharacterObject>().FirstOrDefault(c => !c.IsSpectator) is { } survivor)
            { at = World.WorldMatrix(survivor.Index); at.Translation += survivor.Core.Physics.Offset; }
            else if (_campaignResultCamera is { } resultCamera) { at = resultCamera; }
        }
        var index = World.Create(template, at, parameters: [player.Slot]);
        if (index < 0)
        {
            World.Log?.Invoke($"(CWObject_Game::RespawnChar) Unable to spawn '{template}' for client {client.ToString(CultureInfo.InvariantCulture)}.");
            return false;
        }

        record.Object = index;
        World.SetPlayerObject(player.Slot, index);
        player.SetFlagsOf(index, OwnFlags);
        CampaignSpawned(record);
        if (Campaign is not null) { ShowOwnCampaignHeroes(); }
        if (_cutsceneEnd > World.Tick && (_cutsceneClient < 0 || _cutsceneClient == client)
            && World.Resolve(_cutsceneCamera) is var camera and > 0) { SetCutscene(player, camera); }
        return true;
    }
}

/// <summary>What the game object knows of a client (CP3Char, 92 bytes): its name, character and object.</summary>
public sealed class PlayerRecord(int client)
{
    public bool EquipmentReady { get; internal set; }
    /// <summary>ReviewV4 #228 (W5-2): when this record's own equipment wait began (-1: not waiting).</summary>
    public int EquipmentWaitStart { get; internal set; } = -1;
    /// <summary>The model the hero had before the departure video hid him (equip_fadecharacter 0).</summary>
    internal int FadedModel { get; set; }
    /// <summary>How many equipment commands of the client the game object has taken, published as EQUIPCOMMANDS.</summary>
    public int EquipmentCommands { get; internal set; }
    public ObjectReference Checkpoint { get; internal set; } = ObjectReference.None;
    /// <summary>Прежнее тело для $previoushost, с поколением слота.</summary>
    public ObjectReference PreviousHost { get; internal set; } = ObjectReference.None;
    public int Client { get; } = client;

    public string Name { get; set; } = "";

    /// <summary>The template the client's character is made from.</summary>
    public string Character { get; set; } = GameObject.DefaultCharacter;

    /// <summary>The arena's choice in the window selectclass (decisions.md 44); null — the client's MODEL.</summary>
    public ArenaChoice? Loadout { get; internal set; }

    /// <summary>
    /// The choices it may still make. In TeamDM a change of the side is a line for all and a new body, so
    /// they are limited as chat is, not as the equipment screen's commands are (decisions.md 63).
    /// </summary>
    internal MessageCredit LoadoutCredit { get; } = new(ClientRules.TextBurst, ClientRules.TextTicks);

    /// <summary>
    /// The client entered the current world (0x12): only then does the record get a character.
    /// </summary>
    public bool Entered { get; internal set; }

    /// <summary>The client's character, 0 for none.</summary>
    public int Object { get; set; }

    /// <summary>A dead character asked to appear again (+76 &amp; 0x10): the game's next tick brings it.</summary>
    public bool RespawnRequested { get; set; }

    // The fields of the network modes (MatchRules); the campaign leaves them alone.

    /// <summary>The record's place in the list (+32): the first one free when it was made.</summary>
    public int Place { get; internal set; }

    /// <summary>The team's name (+16) and its place among the teams (+40, −1 for none).</summary>
    public string Team { get; internal set; } = "";
    public int TeamIndex { get; internal set; } = -1;

    /// <summary>The client's last TEAM, the one asked for.</summary>
    internal string? TeamRequest { get; set; }

    public int Frags { get; internal set; }
    public int Deaths { get; internal set; }

    /// <summary>The gold of the modes (+52), the client's GOLD.</summary>
    public int Gold { get; internal set; }

    public MatchFlags Flags { get; internal set; }
}
