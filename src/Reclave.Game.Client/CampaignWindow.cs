using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Game.Client;

/// <summary>Начальный оконный слой кампании: данные установки и подтверждённый реестр, без серверных объектов.</summary>
public sealed partial class CampaignWindow(CampaignDefinition definition, RegistryNode windows, TextLocalization text)
{
    private CampaignProgress? _progress;
    private RegistryNode? _window;
    private int _stateVersion = -1;
    private int _selection;
    private int _itemSelection;
    private int _itemFirst;
    private bool _worldReady = true;
    private bool _loadingInfoSent;
    private string _windowName = "";
    private int _scene;
    private int _scoreboardVersion = -1;
    private int _equipmentVersion = -1;
    private string _resultSequence = "";

    // The server's reply to a scoreboard request, split again only when the reply changes (review V9, C9-6).
    private string? _replyText;
    private string[]? _reply;
    private int _scoreboardPage;
    public IReadOnlyList<RegistryNode> ScoreboardPages { get; private set; } = [];
    public int ScoreboardPage => _scoreboardPage;
    public int Phase { get; private set; }
    /// <summary>Локация и игровой HUD видны только в самой миссии (2), её завершении (3) и внутриигровом ролике (6); экраны кампании до входа на карту рисуются без мира.</summary>
    public bool ShowsGameWorld => Phase is 2 or 3 or 6;
    public int CutsceneSequence => _scene;
    public bool CapturesInput => _window is not null;
    public bool CanAdvance { get; private set; }
    public IReadOnlyList<RegistryNode> Choices { get; private set; } = [];
    public string SelectedChallenge => Choices.Count > 0 ? Choices[_selection].Key : "";
    /// <summary>The server's catalog with the equipment commands it has not answered yet laid over it.</summary>
    public IReadOnlyList<RegistryNode> Equipment { get; private set; } = [];
    public bool EquipmentReady { get; private set; }
    /// <summary>Remake, coop: the other players the equipment phase still waits for (the server's count).</summary>
    public int EquipmentOthersWaiting { get; private set; }
    /// <summary>Remake, coop: the server's line for every screen (a player has left), empty without one.</summary>
    public string Notice { get; private set; } = "";
    /// <summary>
    /// The server's line in this edition's language: a key of the remake's strings and the name of the
    /// player. The edition's font may have no other alphabet, so the server never sends the text.
    /// </summary>
    public static string NoticeText(ClientRegistry registry, TextLocalization text) =>
        registry.Get(ClientRegistry.Main, "CAMPAIGNNOTICE") is { Length: > 0 } notice
            ? text.Format(notice, registry.Get(ClientRegistry.Main, "CAMPAIGNNOTICENAME") ?? "") : "";
    /// <summary>Not a server command: the window asks the game to leave the network game for the «Мультиплеер» window.</summary>
    public const string LeaveGameCommand = "!leavegame";
    /// <summary>The hero, with the unanswered nextcharacter/prevcharacter already applied.</summary>
    public string Character { get; private set; } = "";
    public int FreeGold { get; private set; }

    public static CampaignWindow Load(ResourceManager files) => new(
        CampaignDefinition.Load(files.FindFile(@"Registry\Campaign.xrg") ?? throw new InvalidDataException("Нет Campaign.xrg.")),
        RegistryText.Load(files.FindFile(@"Gui\P3Inv0.xrg") ?? throw new InvalidDataException("Нет P3Inv0.xrg.")),
        TextLocalization.Load(files));

    public void Synchronize(ClientRegistry registry, int client, bool worldReady = true, int worldNumber = 0)
    {
        _worldReady = worldReady;
        _client = client;
        var previousPhase = Phase;
        var mapWorldChanged = _mapWorldNumber != worldNumber;
        _mapWorldNumber = worldNumber;
        var previouslyCanAdvance = CanAdvance;
        Phase = registry.GetInt(ClientRegistry.Main, "CAMPAIGNPHASE");
        _scene = registry.GetInt(ClientRegistry.Main, "CAMPAIGNSCENE");
        CanAdvance = client == registry.GetInt(ClientRegistry.Main, "CAMPAIGNHOST", -1);
        if (previousPhase != Phase || !previouslyCanAdvance && CanAdvance) { _loadingInfoSent = false; }
        if (Phase == 5 && (previousPhase != 5 || mapWorldChanged))
        { _mapVideoVersion++; MapVideoReady = MapVideoSeekEnd = false; _mapSkipStarted = -1; }
        if (Phase == 8 && (previousPhase != 8 || mapWorldChanged)) { ResetEquipmentScreen(); }
        if (_scoreboardVersion != registry.Version(ClientRegistry.Scoreboard))
        {
            _scoreboardVersion = registry.Version(ClientRegistry.Scoreboard);
            var board = registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD");
            var sequence = board?.GetValue("SEQUENCE") ?? "";
            if (sequence != _resultSequence) { _scoreboardPage = 0; _resultSequence = sequence; ResetScoreboard(); }
            _scoreboard = board?.Clone();
            ScoreboardPages = _scoreboard?.FindAll("PAGE").ToArray() ?? [];
            _scoreboardPage = Math.Clamp(_scoreboardPage, 0, Math.Max(0, ScoreboardPages.Count - 1));
        }
        if (Phase == 10 && previousPhase != 10) { ResetScoreboard(); }
        var replyText = registry.Get(ClientRegistry.Main, "CAMPAIGNACTIONREPLY");
        if (!ReferenceEquals(replyText, _replyText)) { _replyText = replyText; _reply = replyText?.Split(' '); }
        var reply = _reply;
        if (reply is { Length: 4 } && reply[1] == _resultSequence
            && int.TryParse(reply[2], NumberStyles.None, CultureInfo.InvariantCulture, out var request))
        { _scoreboardRequest = Math.Max(_scoreboardRequest, request); }
        var waitingBefore = EquipmentWaiting;
        EquipmentReady = registry.GetInt(0, "EQUIPMENTREADY") != 0;
        EquipmentOthersWaiting = registry.GetInt(0, "EQUIPMENTWAITING");
        Notice = NoticeText(registry, text);
        // Readiness forced by the server (a silent guest's deadline) leaves the selection for the
        // waiting screen, the list of the equipment with «Отменить».
        if (Phase == 8 && EquipmentReady && EquipmentScreen is CampaignEquipmentScreen.Items or CampaignEquipmentScreen.Ammo)
        { _ammoGroup = 0; EquipmentScreen = CampaignEquipmentScreen.Equipment; }
        else if (Phase == 8 && EquipmentReady && EquipmentScreen == CampaignEquipmentScreen.Character) { OpenEquipmentScreen(); }
        // A guest joined during the departure video: the mission waits for him, and so does the window.
        else if (Phase == 8 && EquipmentReady && EquipmentOthersWaiting > 0 && EquipmentScreen == CampaignEquipmentScreen.Outro)
        { _equipmentReadyQueued = false; EquipmentScreen = CampaignEquipmentScreen.Equipment; }
        EquipmentCharacterShown = registry.GetInt(0, "EQUIPCHARACTERSHOWN") != 0;
        // Ошибка прежней записи остаётся в реестре до удачной, поэтому ответ — новая неудача, а не сама ошибка (X-3).
        var saveFailures = registry.GetInt(0, "CAMPAIGNSAVEFAILURES");
        if (_equipmentReadySent && !EquipmentReady && saveFailures != _saveFailures)
        { EquipmentScreen = CampaignEquipmentScreen.Equipment; _equipmentReadySent = _equipmentReadyQueued = false; }
        _saveFailures = saveFailures;
        var serverCharacter = registry.Get(0, "CHARACTER") ?? "";
        var serverGold = registry.GetInt(0, "FREEGOLD");
        var changed = serverCharacter != _serverCharacter || serverGold != _serverFreeGold;
        _serverCharacter = serverCharacter; _serverFreeGold = serverGold;
        // ReviewV2 №174: клон снаряжения — только когда канал 3 прислал новые данные.
        if (_equipmentVersion != registry.Version(3))
        {
            _equipmentVersion = registry.Version(3);
            _serverEquipment = registry.Channel(3).Find("EQUIPMENT")?.Clone().Children ?? [];
            changed = true;
        }
        var predict = AcknowledgeEquipment(registry.GetInt(0, "EQUIPCOMMANDS")) | changed || previousPhase != Phase;
        var name = registry.Get(ClientRegistry.Main, "WINDOW") ?? "";
        if (name != _windowName)
        {
            _windowName = name;
            _window = null;
            var windowChildren = windows.Children;
            for (var i = 0; i < windowChildren.Count; i++)
            {
                var window = windowChildren[i];
                if (window.Key.Equals("WINDOW", StringComparison.OrdinalIgnoreCase)
                    && window.Value.Equals(name, StringComparison.OrdinalIgnoreCase)) { _window = window; break; }
            }
        }
        if (_stateVersion != registry.Version(2))
        {
            _stateVersion = registry.Version(2);
            var selected = SelectedChallenge;
            _progress = registry.Channel(2).Find("GAMESTATE") is { } state ? new CampaignProgress(definition, state) : null;
            Choices = _progress is null ? [] : [.. _progress.SaveState().Find("CAMPAIGN")!.Children
                .Select(c => definition.Challenge(c.Key)).OfType<RegistryNode>().Where(c => c.GetValue("HIDEFROMMAP") != "1")];
            _bonuses = _progress is null ? [] : Choices.Select(c => (c.Key, Bonus: _progress.Bonus(c.Key)))
                .Where(b => b.Bonus != CampaignBonus.None).ToDictionary(b => b.Key, b => b.Bonus, StringComparer.OrdinalIgnoreCase);
            var index = Choices.ToList().FindIndex(c => c.Key.Equals(selected.Length == 0 ? _progress?.LastChallenge : selected, StringComparison.OrdinalIgnoreCase));
            _selection = index >= 0 ? index : 0;
            predict = true;
        }
        if (predict) { PredictEquipment(); }
        // The waiting screen has one choice, «Отменить», in the row of «Войти в игру».
        if (EquipmentWaiting) { _equipmentRow = EquipmentTypes.Length; }
        // Readiness forced by the server finds the player pressing keys: «Отменить» waits as after «Войти в игру».
        if (EquipmentWaiting && !waitingBefore) { _equipmentWaitingSince = _scoreboardClock; }
        EnsureLayout();
    }

    public void MoveSelection(int direction)
    {
        _focusMode = false;
        if (Phase == 5) { MoveMapMission(direction); return; }
        if (Phase == 8) { MoveEquipmentSelection(direction); return; }
        if (Phase == 10 && ScoreboardPages.Count > 0)
        { SetScoreboardPage(Math.Clamp(_scoreboardPage + direction, 0, ScoreboardPages.Count - 1)); }
        if (Phase is 5 or 8)
        { EnsureLayout(); _gui?.SetFocus(Phase == 5 ? MapFocus : "item:" + SelectedItem); }
    }

    public string? ConfirmCommand()
    {
        if (!CapturesInput) { return null; }
        if (Phase == 5 && !MapVideoReady) { SkipMapIntro(); return null; }
        if (Phase == 12) { return null; }
        if (Phase is 9 or 12 && !_worldReady) { return null; }
        if (Phase == 10 && ScoreboardBusy) { return null; }
        if (Phase == 8) { return ConfirmEquipment(); }
        if (Phase == 5) { return CanAdvance && SelectedChallenge.Length > 0 ? "challenge " + SelectedChallenge : null; }
        if (_focusMode) { EnsureLayout(); return _gui?.Activate() is { } action ? Resolve(action) : null; }
        if (Phase == 10 && _scoreboardPage + 1 < ScoreboardPages.Count)
        { SetScoreboardPage(_scoreboardPage + 1); return null; }
        if (Phase == 6) { return "cutscene_next " + _scene.ToString(CultureInfo.InvariantCulture); }
        if (!CanAdvance) { return null; }
        if (Phase == 10 && ScoreboardPages.Count > 0) { BeginScoreboardContinue(); return null; }
        // Фаза передаётся обратно: запоздалое нажатие не продвигает следующий экран.
        return Phase is 6 or 8 or 9 or 10 or 12 ? "gui_next " + Phase.ToString(CultureInfo.InvariantCulture) : null;
    }

    /// <summary>Диагностический запуск открытого ролика, включая скрытые на карте финальные титры.</summary>
    public string? CutsceneCommand(string id) => CapturesInput && CanAdvance && Phase == 5 && _progress?.IsOpen(id) == true
        && definition.Challenge(id)?.GetValue("TYPE")?.Equals("cutscene", StringComparison.OrdinalIgnoreCase) == true
        ? "challenge " + id : null;

    public string? CharacterCommand(int direction) => CapturesInput && EquipmentInputReady && EquipmentScreen == CampaignEquipmentScreen.Character
        ? direction > 0 ? "cmd nextcharacter" : "cmd prevcharacter" : null;

    public string? ReadyCommand()
    {
        if (!CapturesInput || !EquipmentInputReady || EquipmentScreen == CampaignEquipmentScreen.Ammo) { return null; }
        if (EquipmentOthersWaiting > 0)
        {
            // Remake, coop: the others are still choosing. The hero stays, the window stays on the
            // equipment screen and waits; the departure video belongs to the one who starts the game.
            _ammoGroup = 0; EquipmentScreen = CampaignEquipmentScreen.Equipment;
            _equipmentReadyQueued = false; _equipmentReadySent = true; _equipmentReadySentAt = null; _equipmentWaitingSince = _scoreboardClock;
            _equipmentRow = EquipmentTypes.Length; _focusMode = false; CancelPointer(); EnsureLayout();
            return "cmd equipnext";
        }
        _departureVideo = new MenuVideo("*VIDEO_Gui_CharBird_02C", ++_equipmentVideoVersion, Sound: true);
        EquipmentScreen = CampaignEquipmentScreen.Outro; _equipmentReadyQueued = _equipmentReadySent = false;
        // GW:10059B60, «Начать игру»: герой пропадает до видео ухода — сервер обнуляет его модель 0.
        CancelPointer(); return "equip_fadecharacter 0";
    }

    public string? ItemCommand(bool buy)
    {
        if (!CapturesInput || !EquipmentInputReady || EquipmentScreen == CampaignEquipmentScreen.Character
            || _equipmentRow >= EquipmentTypes.Length || Equipment.Count == 0 || SelectedAmmoGroup) { return null; }
        var item = _itemSelection < 0 ? OwnedEquipment(CurrentEquipmentType) : Equipment[_itemSelection];
        if (item is null) { return null; }
        if (_itemSelection < 0) { buy = false; }
        if (item.GetValue(buy ? "AVAILABLE" : "OWNED") != "1") { return null; }
        if (buy && int.TryParse(item.GetValue("PRICE"), CultureInfo.InvariantCulture, out var price)
            && (long)FreeGold + (int.TryParse(OwnedEquipment(ItemType(item))?.GetValue("PRICE"), CultureInfo.InvariantCulture, out var oldPrice) ? oldPrice : 0) < price)
        { return null; }
        return (buy ? "equip_buy " : "equip_sell ") + item.Key;
    }

    // equipmentScene: the world seen through player1 on the equipment screen; the window lays it over its videos and under its text.
    public void Render(ClientRegistry registry, IOverlaySink sink, float time, Action<IOverlaySink>? equipmentScene = null)
    {
        RenderScreen(registry, sink, time, equipmentScene);
        if (Notice.Length > 0) { sink.Text("Clairvaux", Notice, new Vector2(320, 425), 16, 0xFFFFD27F, 600); }
    }

    private void RenderScreen(ClientRegistry registry, IOverlaySink sink, float time, Action<IOverlaySink>? equipmentScene)
    {
        if (_window is null || _progress is null) { RenderSaveError(registry, sink); return; }
        // В исходном ingame_cutscene нет фона/виджетов; ускорители идут обычной командой управления.
        if (_windowName.Equals("ingame_cutscene", StringComparison.OrdinalIgnoreCase)) { return; }
        if (Phase == 6 && string.IsNullOrEmpty(registry.Get(0, "STORYBOOK"))) { return; }
        var campaign = definition.Campaign(_progress.Name)!;
        if (Phase == 5)
        {
            RenderMap(sink, time); EnsureLayout();
            if (MapVideoReady) { _gui?.Render(sink, text, time); RenderMapBonuses(sink, time); }
            RenderSaveError(registry, sink); return;
        }
        else if (Phase == 8) { RenderEquipment(registry, sink, time, equipmentScene); EnsureLayout(); return; }
        else if (Phase == 10 && ScoreboardPages.Count > 0) { RenderScoreboard(sink, time); }
        else
        {
            if (Phase is 9 or 12) { RenderBriefing(sink, campaign, Phase == 12 || !_worldReady ? time : null); }
            else { sink.Rectangle(new Vector4(0, 0, 640, 480), 0xC0000000); }
            var heading = Phase switch
            {
                6 => registry.Get(0, "STORYBOOK") ?? "",
                9 or 12 => "",
                10 => text.Format(registry.GetInt(0, "CAMPAIGNRESULT") == 1 ? "§LGAME_CAMP_MISSIONCOMPLETE" : "§LGAME_CAMP_MISSIONFAIL"),
                _ => "",
            };
            if (heading.Length > 0) { sink.Text("Clairvaux", heading, new Vector2(320, 180), 24, 0xFFFFFFFF); }
            if (Phase == 10)
            {
                var result = _progress.Result(_progress.LastChallenge);
                sink.Text("Clairvaux", text.Format("§LMENU_GOLD") + string.Create(CultureInfo.InvariantCulture, $" {result.Best}/{result.Maximum}"), new Vector2(320, 230), 20, 0xFFFFFFFF);
                if (registry.GetInt(0, "CAMPAIGNENEMYCOUNT") != 0)
                { sink.Text("Clairvaux", KillsText(registry.GetInt(0, "CAMPAIGNENEMYKILLS")), new Vector2(320, 270), 20, 0xFFFFFFFF); }
                else if (registry.GetInt(0, "CAMPAIGNSURVIVAL") != 0)
                { sink.Text("Clairvaux", KillsText(registry.GetInt(0, "SURVIVALDEFEATED")), new Vector2(320, 270), 20, 0xFFFFFFFF); }
            }
        }
        EnsureLayout();
        _gui?.Render(sink, text, time);
        if (Phase == 10 && ScoreboardPages.Count > 0) { RenderScoreboardTransition(sink, time); return; }
        sink.Text("Clairvaux", text.Format(campaign.GetValue("NAME") ?? _progress.Name), new Vector2(320, 14), 24, 0xFFFFFFFF);
        if (Phase is not (9 or 12))
        { sink.Text("Clairvaux", text.Format("§LMENU_GOLD") + " " + _progress.Gold.ToString(CultureInfo.InvariantCulture), new Vector2(554, 425), 18, 0xFFFFFFFF, 160); }
        var help = text.Format(Phase == 12 || Phase == 9 && !_worldReady ? "§LSTD_LOADING"
            : Phase == 9 ? CanAdvance ? "§LMENU_CONTINUE" : "§LREMAKE_WAITINGHOST"
            : Phase == 6 ? "§LREMAKE_SKIPSHAREDCUTSCENE"
            : CanAdvance ? (Phase == 5 ? "§LREMAKE_MAPHELP" : "§LREMAKE_ENTERCONTINUE") : "§LREMAKE_WAITINGHOSTCHOICE");
        if (Phase is 9 or 12)
        {
            var button = BriefingButton;
            var size = Phase == 9 && !CanAdvance ? 12 : 14;
            var height = sink.TextHeight("Clairvaux", help, size, button.Z);
            sink.Text("Clairvaux", help, new Vector2(button.X + button.Z / 2, button.Y + (button.W - height) / 2), size, 0xFFFFFFFF, button.Z);
        }
        else { sink.Text("Clairvaux", help, new Vector2(320, 458), 18, 0xFFFFFFFF); }
        RenderSaveError(registry, sink);
    }

    private void RenderSaveError(ClientRegistry registry, IOverlaySink sink)
    {
        if (Phase != 10 && registry.Get(0, "CAMPAIGNSAVEERROR") is { Length: > 0 } error)
        { sink.Text("Clairvaux", text.Format(error), new Vector2(320, 385), 14, 0xFFFF7777, 600); }
    }

    // Счётчик табло строкой оригинала «убито N врагов», для одного — её форма единственного числа.
    private string KillsText(int count) =>
        text.Format(count == 1 ? "§LGAME_CAMP_FRENZY_S" : "§LGAME_CAMP_FRENZY", count.ToString(CultureInfo.InvariantCulture));

}
