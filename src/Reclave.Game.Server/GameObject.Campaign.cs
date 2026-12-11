using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Videos;
using Reclave.Game.Characters;
using Reclave.Game.Server.Rpg;

namespace Reclave.Game.Server;

public sealed partial class GameObject
{
    public CampaignProgress? Campaign { get; private set; }
    public byte CampaignPhase { get; private set; }
    public string? CampaignSavePath { get; set; }
    private RegistryNode? _mission;
    private RegistryNode? _campaignCutscene;
    private readonly Queue<string> _campaignCutscenes = [];
    private byte _cutsceneReturn;
    private int _campaignCutsceneStart, _campaignCutsceneEnd, _campaignResultTick;
    private int _campaignScene;
    private int _campaignCutsceneCredits, _campaignCreditsKind, _campaignCreditsScene;
    private uint _campaignSpecialAwards;
    private string _campaignMusic = "enclavemain;";
    private Matrix4x4? _campaignResultCamera;
    // Remake: a line for every screen of the coop campaign (a player has left), shown until the tick.
    // The client gets a key of the remake's strings and its parameter, not the text: each player reads
    // it in the language and the font of their own edition.
    private string _campaignNotice = "";
    private string _campaignNoticeName = "";
    private int _campaignNoticeUntil;
    private const int CampaignNoticeTicks = 200;

    private void CampaignPlayerLeft(PlayerRecord left)
    {
        if (Campaign is null) { return; }
        _campaignNotice = left.Name.Length > 0 ? "§LREMAKE_PLAYERLEFT" : "§LREMAKE_SOMEPLAYERLEFT";
        _campaignNoticeName = left.Name;
        _campaignNoticeUntil = World.Tick + CampaignNoticeTicks;
    }

    public void StartCampaign(CampaignDefinition definition, string name, int difficulty) =>
        LoadCampaign(new CampaignProgress(definition, definition.NewGame(name, difficulty)));

    public void LoadCampaign(CampaignProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        if (!World.Files.HasWorld("Campaign")) { throw new InvalidDataException("Нет мира Campaign."); }
        Campaign = progress;
        _equipment = null;
        foreach (var record in _records.Values) { PrepareCampaignPlayer(record); record.EquipmentReady = false; }
        AutoAimEnabled = progress.Difficulty == 0;
        _mission = null; _campaignCutscene = null; _campaignCutscenes.Clear();
        _campaignScoreboard = null;
        _campaignSaveError = "";
        _campaignResultCamera = null;
        ResetCoopStats();
        ResetChallengeCounters();
        _campaignCutsceneCredits = _campaignCreditsKind = _campaignCreditsScene = 0;
        CampaignPhase = 5;
        _campaignMusic = "enclavemain;";
        World.RequestWorldChange("Campaign");
        PublishCampaign();
    }

    public bool SelectCampaignChallenge(int client, string id)
    {
        if (!CampaignHost(client) || CampaignPhase != 5 || Campaign is not { } campaign) { return false; }
        var choices = campaign.Characters(id);
        var character = choices.FirstOrDefault(c => c.Equals(campaign.LastCharacter, StringComparison.OrdinalIgnoreCase)) ?? (choices.Count > 0 ? choices[0] : null);
        if (character is null || !campaign.Select(id, character)) { return false; }
        _mission = campaign.Definition.Challenge(id, character)!;
        foreach (var record in _records.Values) { PrepareCampaignPlayer(record); record.EquipmentReady = false; }
        _campaignSpecialAwards = 0;
        _campaignSaveError = "";
        ResetCoopStats();
        // The ending credits are over: one who joins from here on does not get them over the mission.
        _campaignCreditsKind = _campaignCreditsScene = 0;
        _campaignCutscenes.Clear();
        if (_mission.GetValue("TYPE")?.Equals("cutscene", StringComparison.OrdinalIgnoreCase) == true)
        { _campaignCutscenes.Enqueue(id); _cutsceneReturn = 5; }
        else { QueueCampaignCutscenes(_mission.GetValue("CUTSCENE_SELECT")); _cutsceneReturn = 8; }
        PlayCampaignCutscene();
        return true;
    }

    /// <summary>Клиент может двигать только допустимый экран; результаты миссии не задаются GUI.</summary>
    public bool AdvanceCampaign(int client, int expectedPhase)
    {
        if (Campaign is null || expectedPhase != CampaignPhase) { return false; }
        if (CampaignPhase == 8) { return ReadyCampaignPlayer(client); }
        if (!CampaignHost(client)) { return false; }
        switch (CampaignPhase)
        {
            case 6 when _campaignCutsceneEnd >= 0 && World.Tick - _campaignCutsceneStart >= 20:
                if (_campaignCutsceneEnd > 0)
                {
                    return _records.Values.Select(r => World[r.Object]).OfType<CharacterObject>()
                        .Any(RequestCutsceneSkip);
                }
                CompleteCampaignCutscene(); return true;
            case 12:
                if (_mission?.GetValue("MAP") is not { Length: > 0 } map || World.Files.GetWorld(map) is null) { return false; }
                Campaign.MarkStarted(_mission.Key);
                CampaignPhase = 9;
                _campaignMusic = (_mission.GetValue("MUSIC_ATMOSPHERE") ?? "") + ";" + (_mission.GetValue("MUSIC_BATTLE") ?? "");
                World.SpawnMask = Campaign.Difficulty > 1 ? 4 : 1;
                World.RequestWorldChange(map);
                PublishCampaign(); return true;
            case 9:
                if (World.PausedForLoading || World.RequestedWorld is not null
                    || !World.WorldName.Equals(_mission?.GetValue("MAP"), StringComparison.OrdinalIgnoreCase)) { return false; }
                CampaignPhase = 2; State.GameMode = 2; LevelResult = null; LevelResultTick = -1;
                LevelResultReason = "";
                ResetChallengeCounters();
                _campaignSpecialAwards = 0;
                _campaignScoreboard = null;
                _campaignResultCamera = null;
                // Decision 27: a mission starts with an empty shared purse, as a
                // fresh hero's purse used to.
                SetPartyCoins(0);
                // GC10046705: начало миссии заменяет зрителей брифинга выбранными героями.
                foreach (var record in _records.Values.ToArray()) { Spawn(record.Client); }
                StartCoopStats();
                SetCampaignFrozen(false);
                World.Send(Index, new ObjectMessage(GameMessages.Fade, -2000));
                PublishCampaign(); return true;
            case 10:
                _campaignCutscenes.Clear(); _cutsceneReturn = 5;
                if (LevelResult == 1) { QueueCampaignCutscenes(_mission?.GetValue("CUTSCENE_WIN")); }
                PlayCampaignCutscene(); return true;
            default: return false;
        }
    }

    private bool CampaignHost(int client) => _records.Count > 0 && client == _records.Keys.Min() && World.PlayerOf(client) is not null;

    private bool CampaignCommand(int client, string text)
    {
        var parts = text.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || Campaign is null) { return false; }
        var argument = parts.Length > 1 ? parts[1].Trim('"') : "";
        var verb = parts[0].ToUpperInvariant();
        // Remake: the guest's equipment screen shows its own buys, sales and heroes before the server
        // answers; the count of taken commands, refused ones too, says which of them the answer holds.
        if ((verb is "EQUIP_BUY" or "EQUIP_SELL" || verb == "CMD" && (argument.Equals("nextcharacter", StringComparison.OrdinalIgnoreCase)
            || argument.Equals("prevcharacter", StringComparison.OrdinalIgnoreCase)))
            && _records.TryGetValue(client, out var commandRecord) && World.PlayerOf(client) is { } commandPlayer)
        { commandPlayer.Registry.Set(ClientRegistry.Main, "EQUIPCOMMANDS", ++commandRecord.EquipmentCommands); }
        switch (verb)
        {
            case "CHALLENGE": return SelectCampaignChallenge(client, argument);
            case "EQUIP_SELECTCHARACTER": return SelectCampaignCharacter(client, argument);
            case "EQUIP_FADECHARACTER": return FadeCampaignCharacter(client, argument);
            case "EQUIP_BUY": return BuyCampaignItem(client, argument);
            case "EQUIP_SELL": return SellCampaignItem(client, argument);
            case "CUTSCENE_NEXT" when CampaignPhase == 6 && int.TryParse(argument, NumberStyles.None, CultureInfo.InvariantCulture, out var scene)
                && scene == _campaignScene:
                if (World.Paused || World.PlayerOf(client) is null || !_records.TryGetValue(client, out var sceneRecord)
                    || _campaignCutsceneEnd < 0 || World.Tick - _campaignCutsceneStart < 20) { return false; }
                if (_campaignCutsceneEnd > 0)
                { return World[sceneRecord.Object] is CharacterObject actor && RequestCutsceneSkip(actor); }
                CompleteCampaignCutscene(); return true;
            case "GUI_NEXT": return CampaignGuiCommand(client, argument, previous: false);
            case "GUI_PREV": return CampaignGuiCommand(client, argument, previous: true);
            case "LOADINGINFORECEIVED": return AdvanceCampaign(client, 12);
            case "CMD" when argument.Equals("loadinginforeceived", StringComparison.OrdinalIgnoreCase):
                return AdvanceCampaign(client, 12);
            case "CMD" when argument.Equals("equipnext", StringComparison.OrdinalIgnoreCase):
                return ReadyCampaignPlayer(client);
            case "CMD" when argument.Equals("nextcharacter", StringComparison.OrdinalIgnoreCase):
                return CycleCampaignCharacter(client, 1);
            case "CMD" when argument.Equals("prevcharacter", StringComparison.OrdinalIgnoreCase):
                return CycleCampaignCharacter(client, -1);
            case "CAMPAIGN_SAVEGAME": return CampaignSaveCommand(client, argument);
            case "ENDCHALLENGE" when CampaignHost(client) && CampaignPhase == 2 && argument == "1"
                && World.PlayerOf(client) is { Cheats: true }:
                World.Send(Index, new ObjectMessage(0x128, 1)); return true;
            case "ENDCHALLENGE" when CampaignHost(client) && CampaignPhase == 2 && argument is "2" or "4":
                World.Send(Index, new ObjectMessage(0x128, argument == "2" ? 2 : 4)); return true;
            case "QUITCAMPAIGN" when argument.Length == 0: return QuitCampaign(client);
            default: return false;
        }
    }

    private bool QuitCampaign(int client)
    {
        if (!CampaignHost(client) || Campaign is null || CampaignPhase is not (2 or 5 or 6 or 8 or 9 or 10 or 12)) { return false; }
        if (CampaignPhase == 2)
        {
            Campaign.QuitToMenu = true;
            World.Send(Index, new ObjectMessage(0x128, 4)); return true;
        }
        if (!TrySaveCampaign()) { PublishCampaign(); return false; }
        EndCutscene();
        Campaign.QuitToMenu = true;
        _campaignResultSequence++;
        LoadCampaign(Campaign);
        return true;
    }

    private void QueueCampaignCutscenes(string? text)
    {
        foreach (var id in (text ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        { if (Campaign?.IsCompleted(id) != true) { _campaignCutscenes.Enqueue(id); } }
    }

    private void PlayCampaignCutscene()
    {
        if (Campaign is null) { return; }
        EndCutscene();
        if (_campaignCutscenes.TryDequeue(out var id))
        {
            _campaignCutscene = Campaign.Definition.Challenge(id) ?? throw new InvalidDataException($"Нет ролика {id}.");
            CampaignPhase = 6;
            _campaignScene = checked(_campaignScene + 1);
            _campaignCutsceneCredits = CreditsKind(_campaignCutscene);
            _campaignCutsceneStart = World.Tick; _campaignCutsceneEnd = 0;
            _campaignMusic = (_campaignCutscene.GetValue("MUSIC_ATMOSPHERE") ?? "") + ";" + (_campaignCutscene.GetValue("MUSIC_BATTLE") ?? "");
            if (_campaignCutscene.GetValue("MAP") is { Length: > 0 } map) { World.RequestWorldChange(map); }
            else { _campaignCutsceneStart = World.Tick; }
        }
        else
        {
            _campaignCutscene = null; CampaignPhase = _cutsceneReturn;
            _campaignCutsceneCredits = 0;
            _campaignMusic = "enclavemain;";
            World.SpawnMask = 1;
            World.RequestWorldChange("Campaign");
        }
        PublishCampaign();
    }

    private void CompleteCampaignCutscene()
    {
        if (Campaign is null || _campaignCutscene is null) { return; }
        World.Log?.Invoke($"Ролик кампании: окончание={_campaignCutscene.Key}, такт={World.Tick}, срок={_campaignCutsceneEnd}, перемотка={State.TimeLeap}.");
        if (_campaignCutsceneCredits != 0) { _campaignCreditsKind = _campaignCutsceneCredits; _campaignCreditsScene = _campaignScene; }
        Campaign.CompleteCutscene(_campaignCutscene.Key);
        PlayCampaignCutscene();
    }

    private int CreditsKind(RegistryNode cutscene)
    {
        var id = cutscene.GetValue("CUTSCENE_STORYBOOKID") ?? "";
        if (id.Length is 0 or > 64 || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-'))
            || World.Files.FindFile(@"Videos\" + id + ".xrg") is not { } path) { return 0; }
        try { return new StorybookData(RegistryText.Load(path)).CreditsKind; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { return 0; }
    }

    private void CampaignWorldLoaded()
    {
        if (Campaign is null) { return; }
        State.GameMode = CampaignPhase;
        if (CampaignPhase == 6 && _campaignCutscene is { } cutscene)
        {
            var seconds = ObjectPlacement.ParseFloat(cutscene.GetValue("CUTSCENE_LENGTH") ?? "0");
            _campaignCutsceneStart = World.Tick;
            if (float.IsFinite(seconds) && seconds > 0)
            {
                // WorldLoaded предшествует ClientEntered: тела/активатор появятся после загрузки клиентов.
                _campaignCutsceneEnd = -1;
            }
        }
        if (CampaignPhase == 9 && _mission?.GetValue("FORCEMAXGOLD") is { } limit) { State.CoinLimit = KeyFlags.Number(limit); }
        PublishCampaign();
    }

    private void RefreshCampaign()
    {
        if (Campaign is null) { return; }
        // The world's pause waits for those who load; who is still loading after it comes into the film.
        if (CampaignPhase == 6 && _campaignCutsceneEnd < 0 && _campaignCutscene is { } cutscene
            && !World.PausedForLoading && _records.Values.Any(r => r.Object > 0
                && World[r.Object] is CharacterObject { IsDestroyed: false }
                && World.PlayerOf(r.Client)?.Object == r.Object))
        {
            var seconds = ObjectPlacement.ParseFloat(cutscene.GetValue("CUTSCENE_LENGTH") ?? "0");
            _campaignCutsceneStart = World.Tick;
            _campaignCutsceneEnd = World.Tick + (int)Math.Ceiling(seconds * 20);
            World.Log?.Invoke($"Ролик кампании: начало={cutscene.Key}, мир={World.WorldName}, такт={World.Tick}, срок={_campaignCutsceneEnd}.");
            if (cutscene.GetValue("CUTSCENE_CAMERATARGET") is { Length: > 0 } camera)
            { StartCutscene(camera, seconds, ObjectPlacement.ParseFloat(cutscene.GetValue("CUTSCENE_FADEOUTDURATION") ?? "2")); }
        }
        // GC:1004CA65, состояние 5: карта снимает m_Data[2] — следующее снаряжение снова ждёт equip_fadecharacter 1.
        if (CampaignPhase == 5 && _equipCharacterShown) { _equipCharacterShown = false; PublishCampaign(); }
        if (_campaignNotice.Length > 0 && World.Tick >= _campaignNoticeUntil) { _campaignNotice = _campaignNoticeName = ""; PublishCampaign(); }
        SkipCampaignEquipment();
        if (CampaignPhase == 6 && _campaignCutsceneEnd > 0 && World.Tick >= _campaignCutsceneEnd)
        { CompleteCampaignCutscene(); return; }
        if (CampaignPhase == 2 && _records.Values.Any(r => World[r.Object] is CharacterObject { IsDead: true, IsSpectator: false }))
        { World.Send(Index, new ObjectMessage(0x128, -1)); }
        RefreshSurvival();
        if (CampaignPhase == 3 && World.Tick - _campaignResultTick >= 22)
        {
            // Р15: отказ записи не уничтожает миссию; повтор доступен через обычное меню.
            if (LevelResult == 4 && !TrySaveCampaign())
            {
                CampaignPhase = 2; LevelResult = null; LevelResultTick = -1;
                LevelResultReason = "";
                Campaign.QuitToMenu = false;
                SetCampaignFrozen(false);
                World.Send(Index, new ObjectMessage(GameMessages.Fade, -500));
                PublishCampaign(); return;
            }
            CleanupCampaignWorld();
            if (LevelResult == 2)
            {
                // GC1004C955: перезапуск проходит через загрузку и брифинг, без наград/табло.
                CampaignPhase = 12;
                PublishCampaign(); return;
            }
            if (LevelResult == 4)
            {
                if (Campaign.QuitToMenu) { _campaignResultSequence++; }
                _campaignCutscenes.Clear(); _campaignCutscene = null;
                CampaignPhase = 5; _campaignMusic = "enclavemain;"; World.SpawnMask = 1;
                World.RequestWorldChange("Campaign"); PublishCampaign(); return;
            }
            BuildCampaignScoreboard();
            CampaignPhase = 10;
            PublishCampaign();
        }
    }

    private void EndCampaignChallenge()
    {
        if (Campaign is null || CampaignPhase != 2) { return; }
        CampaignPhase = 3; _campaignResultTick = World.Tick;
        SetCampaignFrozen(true);
        World.Send(Index, new ObjectMessage(GameMessages.Fade, 1000));
        PublishCampaign();
    }

    private void CleanupCampaignWorld()
    {
        // GC1004C955: obj+36 bit0x10 — OBJECT_FLAGS PLAYER, не флаг записи клиента.
        _campaignResultCamera = World.FindRandomByClass("Info_Intermission") is { } camera ? World.WorldMatrix(camera.Index) : null;
        var objects = World.Objects.Where(o => !o.IsDestroyed).ToArray();
        var retained = objects.Where(o => o.Index == Index || o.ClassName.Equals("GameCampaign", StringComparison.OrdinalIgnoreCase)
            || o.ClassName.Equals("WorldSpawn", StringComparison.OrdinalIgnoreCase) || (o.Core.Collision & CollisionFlags.Player) != 0)
            .Select(o => o.Index).ToHashSet();
        // Удаление родителя в ремейке рекурсивное: сохранённое тело надо сначала снять с удаляемого носителя.
        foreach (var obj in objects.Where(o => retained.Contains(o.Index)))
        {
            for (var parent = (int)obj.Core.Parent; parent != 0; parent = World[parent]?.Core.Parent ?? 0)
            {
                if (!retained.Contains(parent)) { World.SetParent(obj.Index, 0); break; }
            }
        }
        foreach (var obj in objects) { if (!retained.Contains(obj.Index)) { World.Destroy(obj.Index); } }
        _possessions.Clear();
        foreach (var record in _records.Values)
        {
            record.Checkpoint = record.PreviousHost = ObjectReference.None;
            if (World[record.Object] is not { IsDestroyed: false })
            {
                record.Object = 0; record.RespawnRequested = true;
                if (World.PlayerOf(record.Client) is { } player) { World.SetPlayerObject(player.Slot, 0); }
            }
        }
    }

    private void SetCampaignFrozen(bool frozen)
    {
        foreach (var record in _records.Values)
        { World.Send(record.Object, new ObjectMessage(GameMessages.SetCharacterFlags, frozen ? (int)CharacterFlags.Immobile : 0, frozen ? 0 : (int)CharacterFlags.Immobile)); }
    }

    private void CampaignSpawned(PlayerRecord record)
    {
        if (Campaign is null) { return; }
        if (World[record.Object] is CharacterObject { IsSpectator: true })
        { PublishCampaign(); return; }
        GrantCampaignEquipment(record);
        // Coop (decisions.md 65): one who comes after the activation has the life the others were given.
        // A checkpoint whose life was spent is no longer active, so coming back does not give another.
        if (CampaignPhase == 2 && World.Objects.OfType<CheckpointObject>()
            .FirstOrDefault(checkpoint => checkpoint is { IsActive: true, IsDestroyed: false }) is { } active)
        { record.Checkpoint = World.Reference(active.Index); }
        World.Send(record.Object, new ObjectMessage(GameMessages.SetCharacterFlags,
            CampaignPhase == 2 ? 0 : (int)CharacterFlags.Immobile, CampaignPhase == 2 ? (int)CharacterFlags.Immobile : 0));
        PublishCampaign();
    }

    public void SaveCampaign()
    {
        if (Campaign is not null && CampaignSavePath is { Length: > 0 } path) { CampaignSave.Save(path, Campaign.SaveFileState(DateTime.Now)); }
    }

    // Coop (decisions.md 69): the keys and parts of a hero who leaves the mission stay in it, with the first
    // living hero or, when there is none, where the leaver stood.
    private void KeepMissionItems(CharacterObject leaver)
    {
        if (Campaign is null || CampaignPhase != 2) { return; }
        var heir = _records.Values.OrderBy(record => record.Client).Select(record => World[record.Object]).OfType<CharacterObject>()
            .FirstOrDefault(hero => hero is { IsDestroyed: false, IsDead: false, IsSpectator: false });
        foreach (var item in leaver.Rpg.Inventories.SelectMany(inventory => inventory.Items).OfType<RpgPickup>().ToArray())
        {
            leaver.Rpg.RemoveItem(item);
            if (heir is not null) { heir.TakeMissionItem(item); } else { leaver.PutOnGround(item); }
        }
    }

    internal void ActivateCheckpoint(CheckpointObject checkpoint)
    {
        foreach (var record in _records.Values)
        { if (World[record.Object] is CharacterObject { IsDead: false }) { record.Checkpoint = World.Reference(checkpoint.Index); } }
    }

    internal CheckpointObject? ConsumeCheckpoint(int character)
    {
        if (CampaignPhase != 2 || World.PlayerOfObject(character) is not { } player
            || !_records.TryGetValue(player.Client, out var record)
            || World[World.Resolve(record.Checkpoint)] is not CheckpointObject checkpoint) { return null; }
        record.Checkpoint = ObjectReference.None;
        return checkpoint;
    }

    private void PublishCampaign(int? sceneCamera = null, int sceneGeneration = 0)
    {
        if (Campaign is null) { return; }
        State.GameMode = CampaignPhase;
        var window = CampaignPhase switch { 5 => "selectchallenge", 6 => "cutscene", 8 => "equipcharacter", 9 => "briefing", 10 => "scoreboard", 12 => "briefing", _ => "" };
        // GC1003F285/100512C0: карта, снаряжение и камера результатов; без режима ролика.
        var camera = CampaignPhase switch
        {
            5 => World.FindRandom("map"),
            8 => World.FindRandom("player1"),
            _ => null,
        };
        if (CampaignPhase == 6)
        {
            if (_campaignCutsceneEnd > 0 && sceneCamera is null)
            {
                var current = World.Players.FirstOrDefault(p => p is not null
                    && p.Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraTarget) > 0);
                sceneCamera = current?.Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraTarget) ?? 0;
                sceneGeneration = current?.Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraGeneration) ?? 0;
            }
            if (_campaignCutsceneEnd <= 0 || sceneCamera is null || World[sceneCamera.Value] is not { IsDestroyed: false } target
                || target.Generation != sceneGeneration)
            { sceneCamera = 0; sceneGeneration = 0; }
        }
        foreach (var player in World.Players)
        {
            if (player is null) { continue; }
            if (sceneCamera is { } sharedCamera)
            {
                player.Registry.Set(ClientRegistry.Main, ClientRegistry.ForceCameraTarget, sharedCamera);
                player.Registry.Set(ClientRegistry.Main, ClientRegistry.ForceCameraGeneration, sceneGeneration);
            }
            var inGameScene = CampaignPhase == 2 && World[player.Object] is CharacterObject actor
                && (actor.Core.Flags & CharacterFlags.CutsceneCamera) != 0;
            player.Registry.Set(ClientRegistry.Main, "WINDOW", inGameScene ? "ingame_cutscene" : window);
            player.Registry.Set(ClientRegistry.Main, ClientRegistry.WindowCameraTarget, camera?.Index ?? 0);
            player.Registry.Set(ClientRegistry.Main, ClientRegistry.WindowCameraGeneration, camera?.Generation ?? 0);
            player.Registry.SetWindowCamera(CampaignPhase == 10 ? _campaignResultCamera : null);
            player.Registry.Set(ClientRegistry.Main, "CAMPAIGNPHASE", CampaignPhase);
            player.Registry.Set(ClientRegistry.Main, "EQUIPCHARACTERSHOWN", _equipCharacterShown ? 1 : 0);
            player.Registry.Set(ClientRegistry.Main, "CAMPAIGNSAVEERROR", _campaignSaveError);
            player.Registry.Set(ClientRegistry.Main, "CAMPAIGNSAVEFAILURES", _campaignSaveFailures);
            player.Registry.Set(ClientRegistry.Main, "CAMPAIGNNOTICE", _campaignNotice);
            player.Registry.Set(ClientRegistry.Main, "CAMPAIGNNOTICENAME", _campaignNoticeName);
            player.Registry.Set(ClientRegistry.Main, "CAMPAIGNMENU", CampaignPhase == 5 && Campaign.QuitToMenu ? _campaignResultSequence : 0);
            player.Registry.Set(ClientRegistry.Main, "CAMPAIGNHOST", _records.Count > 0 ? _records.Keys.Min() : -1);
            player.Registry.Set(ClientRegistry.Main, "MUSIC", _campaignMusic);
            player.Registry.Set(ClientRegistry.Main, "CHALLENGE", _mission?.Key ?? "");
            player.Registry.Set(ClientRegistry.Main, "STORYBOOK", _campaignCutscene?.GetValue("CUTSCENE_STORYBOOKID") ?? "");
            player.Registry.Set(ClientRegistry.Main, "CAMPAIGNSCENE", _campaignScene);
            player.Registry.Set(ClientRegistry.Main, "STORYBOOKSTART", _campaignCutsceneStart);
            player.Registry.Set(ClientRegistry.Main, "MAINMENU_ENDCREDITS", _campaignCreditsKind);
            player.Registry.Set(ClientRegistry.Main, "ENDCREDITSSCENE", _campaignCreditsScene);
            player.Registry.Set(ClientRegistry.Main, "CAMPAIGNRESULT", LevelResult ?? -1);
            player.Registry.Set(ClientRegistry.Main, "CAMPAIGNENEMYCOUNT", MissionFlag("ENEMYCOUNT") ? 1 : 0);
            player.Registry.Set(ClientRegistry.Main, "CAMPAIGNENEMYKILLS", CampaignEnemyKills);
            player.Registry.Set(ClientRegistry.Main, "CAMPAIGNSURVIVAL", IsSurvival ? 1 : 0);
            player.Registry.Set(ClientRegistry.Main, "SURVIVALWAVE", SurvivalWave);
            player.Registry.Set(ClientRegistry.Main, "SURVIVALDEFEATED", SurvivalDefeated);
            player.Registry.Set(ClientRegistry.Main, "GOLD", Campaign.Gold);
            PublishEquipment(player);
            // Полный прогресс отдельным деревом: оконный слой не получает ссылку на сервер.
            var channel = player.Registry.Channel(2);
            var state = Campaign.SaveState();
            var index = channel.IndexOf("GAMESTATE");
            if (index < 0) { channel.Add(state); } else { channel.SetChild(index, state); }
            player.Registry.Touch(2);
            var results = player.Registry.Channel(ClientRegistry.Scoreboard);
            while (results.Children.Count > 0) { results.RemoveAt(results.Children.Count - 1); }
            if (CampaignPhase == 10 && _campaignScoreboard is not null) { results.Add(_campaignScoreboard.Clone()); }
            player.Registry.Touch(ClientRegistry.Scoreboard);
        }
        ShowOwnCampaignHeroes();
    }
}
