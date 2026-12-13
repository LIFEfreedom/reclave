using System.Globalization;
using System.Numerics;
using System.Reflection;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Game.Client;

public readonly record struct FrontendAction(string Command, string Argument = "");
/// <summary>Слот сохранения; <see cref="Broken"/> — файл не прочитан или не прошёл CRC (FILESTATUS 1, GW:10034400).</summary>
public readonly record struct CampaignSaveEntry(string Name, string Path, string Campaign, int Difficulty, int Gold,
    string Date = "", string Time = "", int Level = 0, bool DarkUnlocked = false, bool Original = false, DateTime ModifiedUtc = default,
    string LastChallenge = "", bool Broken = false);

/// <summary>Локальные окна перед игрой и поверх неё; действия хоста отделены от окон и их данных.</summary>
public sealed partial class FrontendWindow(RegistryNode windows, TextLocalization text, Func<IReadOnlyList<string>>? creditsText = null)
{
    private int _secretPosition;
    private const string Secret = "ihavethepower";

    /// <summary>GW10029590: ASCII клавиши; ошибка сбрасывает всю последовательность.</summary>
    public void ScanKey(char key)
    {
        if (Name != "GAMEMENU_CAMPAIGN" || DialogOpen || InfoScreenOpen || !char.IsAscii(key)) { return; }
        _secretPosition = key == Secret[_secretPosition] ? _secretPosition + 1 : 0;
        if (_secretPosition != Secret.Length) { return; }
        _secretPosition = 0;
        if (_data?.GetValue("SCRIPT_SECRET1") is { Length: > 0 } script)
        { Resolve(new GuiAction("", script)); }
    }

    /// <summary>Потеря фокуса не позволяет продолжить частично набранный секрет.</summary>
    public void CancelSecret() => _secretPosition = 0;

    private GuiWindow? _gui;
    private GuiWindow? _dialog;
    private double _dialogOpened;
    private string _dialogQuestion = "§LMENU_EXIT_Q";
    private FrontendAction _dialogYes = new("credits", "CREDITS_MENU");
    private PlayerPreferences _preferences = new();
    private double _bindingWarningUntil = -1;
    public bool InfoScreenOpen => _bindingWarningUntil >= 0 || SavingOptions;
    public string BindingCapture { get; private set; } = "";

    /// <summary>
    /// Последним играли с геймпада (своё у ремейка, decisions.md 70): BINDINGS показывает его раскладку,
    /// меню паузы — подсказки кнопок из <c>ABUTTONHELP</c>/<c>BBUTTONHELP</c>.
    /// </summary>
    public bool GamePadActive
    {
        get => _gamePadActive;
        set
        {
            if (_gamePadActive == value) { return; }
            _gamePadActive = value;
            if (Name == "BINDINGS" && _data is not null && _gui is not null)
            {
                if (BindingCapture.Length > 0) { Status = text.Format(PressKeyStatus); }
                RefreshBindings();
            }
        }
    }
    private bool _gamePadActive;
    private string PressKeyStatus => _gamePadActive ? "§LREMAKE_PRESSPADBUTTON" : "§LREMAKE_PRESSKEY";

    public void SetPreferences(PlayerPreferences preferences)
    { _preferences = preferences; if (Name == "BINDINGS") { RefreshBindings(); } else if (Name == "OPTIONS") { RefreshOptions(); } }
    public string ActiveWindow => InfoScreenOpen ? "INFOSCREEN" : _dialog is null ? Name : "DIALOG";
    public bool DialogOpen => _dialog is not null;
    public bool DialogReady => _dialog is not null && _seconds - _dialogOpened >= 0.20000000298023224;
    public string DialogFocus => _dialog?.Focus ?? "";
    public string Focus => _gui?.Focus ?? "";
    private RegistryNode? _data;
    private IReadOnlyList<CampaignSaveEntry> _saves = [];
    private string _saveError = "";
    public bool DarkCampaignUnlocked => _preferences.DarkCampaignUnlocked || _saves.Any(save => save.DarkUnlocked);
    private bool _playing;
    private string _back = "MENU";
    public string Name { get; private set; } = "";
    public string SaveName { get; private set; } = "Game";
    public int Difficulty { get; private set; } = 1;
    public string Error { get; set; } = "";
    /// <summary>
    /// Текст ключа на языке издания — для строк, которые выставляет игра (ошибки меню, видео). Шрифт
    /// английского издания без кириллицы, поэтому видимый текст никогда не пишется литералом.
    /// </summary>
    public string Format(string key, params string[] parameters) => text.Format(key, parameters);

    /// <summary>What went wrong, in words the edition's font can draw.</summary>
    public string Reason(Exception error) => text.Reason(error);
    public string Status { get; set; } = "";
    /// <summary>ReviewV2 №164: гость кампании (--connect); ему недоступны главное меню и действия ведущего.</summary>
    public bool IsGuest { get; set; }

    /// <summary>The host's game is open to others over UDP.</summary>
    public bool IsNetworkHost { get; set; }
    /// <summary>
    /// The campaign being chosen is a cooperative one: the host opens it to others when it starts, not
    /// before (ReviewV10 C-6). Back in the main menu it is not.
    /// </summary>
    public bool HostingCoop { get; set; }
    /// <summary>The arena's window selectclass can be opened again: GAMEMENU gets «Change hero» (decisions.md 44).</summary>
    public bool ArenaLoadout { get; set; }
    public bool CapturesInput => _gui is not null;
    public bool MenuMusic => CapturesInput && !_playing && Scroller is null;
    public CreditsScroller? Scroller { get; private set; }
    public string CreditsMusic { get; private set; } = "";
    private IReadOnlyList<string>? _creditsLines;
    private int _campaignCreditsScene = -1;
    private int _campaignMenuSequence;
    private int _filmStep;
    private double _seconds, _lastInput = -1;
    public bool MovieLoop => Name == "LOGO" && _filmStep == 1;
    public bool Cinematic => Name is "INTRO" or "LOGO";
    public MainMenuAnimation? MenuAnimation { get; private set; }
    public BindingsAnimation? BindingsAnimation { get; private set; }
    public OptionsAnimation? OptionsAnimation { get; private set; }
    public bool AnimationReady => (MenuAnimation?.Ready ?? true) && (BindingsAnimation?.Ready ?? true) && (OptionsAnimation?.Ready ?? true)
        && (LoadAnimation?.Ready ?? true) && (DifficultyAnimation?.Ready ?? true) && (NewGameAnimation?.Ready ?? true);
    public IReadOnlyList<MenuVideo> MenuVideos => MenuAnimation?.Videos ?? BindingsAnimation?.Videos ?? OptionsAnimation?.Videos ?? LoadAnimation?.Videos
        ?? DifficultyAnimation?.Videos ?? NewGameAnimation?.Videos ?? [];
    /// <summary>Есть сохранение, которое можно продолжить (испорченные не считаются).</summary>
    public bool HasLoadableSave => _saves.Any(save => !save.Broken);
    private readonly Queue<string> _sounds = [];
    public string? TakeSound() => _sounds.TryDequeue(out var sound) ? sound : NewGameAnimation?.TakeSound();

    public static FrontendWindow Load(ResourceManager files) => new(
        RegistryText.Load(files.FindFile(@"Gui\P3Wnd.xrg") ?? throw new InvalidDataException("Нет P3Wnd.xrg.")),
        TextLocalization.Load(files), () => Reclave.Formats.Videos.CreditsText.Load(
            files.FindFile("GameWorld.dll") ?? throw new InvalidDataException("Нет GameWorld.dll для PC-титров.")));

    /// <summary>
    /// Игра перечитывает каталог и зовёт <see cref="SetSaves"/>. Окно само просит об этом там, где решает по
    /// списку: каталог меняется, пока меню закрыто (ReviewV10 C-3).
    /// </summary>
    public Action? RefreshSaves { get; set; }
    public void SetSaves(IReadOnlyList<CampaignSaveEntry> saves, string error = "")
    {
        _saves = saves; _saveError = error;
        // GW:10034E00 перечитывает список, не трогая видео, выбор и фокус кнопок.
        if (LoadAnimation is not null) { BuildLoadList(); if (!DialogOpen) { Error = error; } }
    }
    public void SynchronizeCampaignCredits(ClientRegistry registry)
    {
        var menu = registry.GetInt(0, "CAMPAIGNMENU");
        if (menu == 0) { _campaignMenuSequence = 0; }
        else if (menu != _campaignMenuSequence && registry.GetInt(0, "CAMPAIGNPHASE") == 5)
        { if (!IsGuest) { Open("MENU"); } _campaignMenuSequence = menu; }
        var kind = registry.GetInt(0, "MAINMENU_ENDCREDITS");
        if (kind == 0)
        {
            // The host went on to another mission: a guest still at the credits goes with him.
            if (_campaignCreditsScene > 0 && IsGuest && Scroller is not null) { Close(); }
            _campaignCreditsScene = -1; return;
        }
        var scene = registry.GetInt(0, "ENDCREDITSSCENE");
        if (kind is not (1 or 2) || scene <= 0 || scene == _campaignCreditsScene || registry.GetInt(0, "CAMPAIGNPHASE") == 6) { return; }
        Open(kind == 1 ? "CREDITS_LIGHT" : "CREDITS_DARK");
        _campaignCreditsScene = scene;
    }
    public void CancelPointer() { _gui?.CancelPointer(); _dialog?.CancelPointer(); }
    public void Activity(double now) => _lastInput = now;
    /// <summary>Стрелки следуют расположению выбора: ряды главного меню, горизонтальный диалог, вертикальный список.</summary>
    public FrontendAction? Navigate(int direction, bool horizontal)
    {
        if (DialogOpen)
        { if (horizontal) { MoveFocus(direction); } return null; }
        if (LoadAnimation is not null) { NavigateLoad(direction, horizontal); return null; }
        if (NewGameFlow) { NavigateChoice(direction, horizontal); return null; }
        if (MenuAnimation is not null) { NavigateMainMenu(direction, horizontal); return null; }
        if (horizontal) { return AdjustOption(direction); }
        MoveFocus(direction); return null;
    }

    private void NavigateMainMenu(int direction, bool horizontal)
    {
        Activity(_seconds);
        if (!AnimationReady || InfoScreenOpen || BindingCapture.Length > 0 || direction == 0 || _gui is null) { return; }
        // Два логических ряда: Continue/NewGame/LoadGame и Options/Exit.
        var focus = _gui.Focus;
        var target = horizontal ? (focus, direction > 0) switch
        {
            ("Continue", true) or ("LoadGame", false) => "NewGame",
            ("NewGame", false) => "Continue",
            ("NewGame", true) => "LoadGame",
            ("Options", true) => "Exit",
            ("Exit", false) => "Options",
            _ => focus,
        } : focus switch
        {
            "Continue" or "NewGame" => "Options",
            "LoadGame" => "Exit",
            _ => "NewGame",
        };
        _gui.SetFocus(target); FocusMenu();
    }

    public void MoveFocus(int direction)
    {
        Activity(_seconds);
        if (InfoScreenOpen || BindingCapture.Length > 0 || TextEditing) { return; }
        if (_dialog is { } dialog) { if (DialogReady) { dialog.MoveFocus(direction); } return; }
        if (!AnimationReady) { return; } _gui?.MoveFocus(direction); PreviewOptionsGroup(); FocusMenu(); FocusChoice();
    }
    public void Hover(Vector2 point)
    {
        if (InfoScreenOpen || BindingCapture.Length > 0) { return; }
        if (_dialog is { } dialog) { if (DialogReady) { dialog.Hover(point, keepFocus: true); } return; }
        if (LoadAnimation is not null) { HoverLoad(point); return; }
        if (NewGameFlow) { HoverChoice(point); return; }
        if (Name == "BINDINGS") { if (AnimationReady) { _gui?.Hover(point, keepFocus: true); FocusMenu(); } return; }
        if (Name == "OPTIONS") { if (AnimationReady) { _gui?.Hover(point, keepFocus: true); PreviewOptionsGroup(); FocusMenu(); } return; }
        if (Name == MultiplayerWindow) { if (AnimationReady && !TextEditing) { _gui?.Hover(point, keepFocus: true); FocusMenu(); } return; }
        if (MenuAnimation is { Ready: false }) { return; }
        if (MenuAnimation is { } menu)
        {
            var hover = MainMenuAnimation.HitsMultiplayer(point);
            if (hover && !menu.MultiplayerHover) { _sounds.Enqueue("menu_select"); }
            menu.MultiplayerHover = hover;
        }
        _gui?.Hover(point, keepFocus: Name == "MENU"); FocusMenu();
    }
    private void FocusMenu()
    {
        BindingsAnimation?.Focus(_gui?.FocusedWindow, _gui?.FocusedBounds ?? Vector4.Zero, BindingCapture.Length > 0);
        if (Name == MultiplayerWindow && OptionsAnimation is { } multiplayer)
        {
            var focus = _gui?.Focus ?? "";
            multiplayer.Focus(_gui?.FocusedBounds ?? Vector4.Zero, MultiplayerCategory(focus),
                focus.StartsWith("MP_", StringComparison.Ordinal) || focus == "BACK", MultiplayerSelectedCategory());
            multiplayer.Values([], -1);
            return;
        }
        OptionsAnimation?.Focus(_gui?.FocusedBounds ?? Vector4.Zero,
            _gui?.Focus?.StartsWith("OPTION_GROUP_", StringComparison.Ordinal) == true,
            // «Назад» — кнопка ремейка (Р15), в оригинале её нет; без рамки фокус на ней не виден.
            _gui?.Focus is { } focused && (focused.StartsWith("OPTION_", StringComparison.Ordinal) || focused == "BACK"),
            _editingOptions ? new Vector4(40, 84 + 55 * _optionsGroup, 129, 20) : null);
        FocusOptionValues();
        if (MenuAnimation is not { Ready: true } menu) { return; }
        var button = _gui?.FocusedWindow;
        if (button is not null && !ReferenceEquals(button, _menuFocus)) { _sounds.Enqueue("menu_select"); }
        _menuFocus = button; menu.Focus(button);
    }
    private RegistryNode? _menuFocus;
    public FrontendAction? Pointer(Vector2 point, bool down)
    {
        if (InfoScreenOpen || BindingCapture.Length > 0) { return null; }
        if (_dialog is { } dialog)
        { return DialogReady && dialog.Pointer(point, down) is { } answer ? AnswerDialog(answer.Id) : null; }
        if (LoadAnimation is not null) { return PointerLoad(point, down); }
        if (NewGameFlow) { return PointerChoice(point, down); }
        if (!AnimationReady) { return null; }
        // Кнопка «Мультиплеер» вне дерева окна: её нажимает только мышь (нажатие и отпускание над ней).
        if (MenuAnimation is { Ready: true } && (down ? MainMenuAnimation.HitsMultiplayer(point) : _multiplayerPressed))
        {
            if (down) { _multiplayerPressed = true; return null; }
            _multiplayerPressed = false;
            if (MainMenuAnimation.HitsMultiplayer(point)) { OpenMultiplayer(); }
            return null;
        }
        _multiplayerPressed = false;
        var action = _gui?.Pointer(point, down); FocusMenu();
        return action is { } clicked ? Resolve(clicked) : null;
    }
    private bool _multiplayerPressed;
    public FrontendAction? Confirm()
    {
        Activity(_seconds);
        if (InfoScreenOpen) { if (!SavingOptions) { DismissBindingWarning(); } return null; }
        if (BindingCapture.Length > 0) { return null; }
        if (_dialog is { } dialog) { return DialogReady && dialog.Activate() is { } answer ? AnswerDialog(answer.Id) : null; }
        if (LoadAnimation is not null) { return ConfirmLoad(); }
        if (NewGameFlow) { return ConfirmChoice(); }
        if (Name == "INGAME_BRIEFING") { Back(); return null; }
        if (Name == "INTRO") { NextIntroFilm(); return null; }
        if (Name == "LOGO") { Open("MENU"); return null; }
        if (MenuAnimation is { Exiting: true } menu) { menu.SkipContinue(_seconds); return null; }
        if (!AnimationReady) { return null; }
        if (TextEditing) { return CommitEditing(); }
        return Scroller is { AllowSkip: true } scroller ? RunScrollerScript(scroller.ExitScript)
            : _gui?.Activate() is { } action ? Resolve(action) : null;
    }
    public FrontendAction? Cancel()
    {
        if (InfoScreenOpen) { if (!SavingOptions) { DismissBindingWarning(); } return null; }
        if (BindingCapture.Length > 0) { BindingCapture = ""; Status = ""; RefreshBindings(); _sounds.Enqueue("gui_error"); return null; }
        if (_dialog is not null) { return AnswerDialog("No"); } if (Cinematic) { return Confirm(); }
        // GW:10047640: 229/233 возвращают в MENU из любого состояния выбора сложности.
        if (DifficultyAnimation is not null) { Open(_back); return null; }
        if (!AnimationReady) { return null; } if (Scroller is { } scroller) { return RunScrollerScript(scroller.CancelScript); }
        if (_mpConnecting) { return CancelConnecting(); }
        Back(); return null;
    }
    public FrontendAction? Update(double now, bool movieComplete = false)
    {
        _seconds = now;
        if (MenuAnimation?.Update(now) is { } skipped) { return Resolve(skipped, playOutro: false); }
        // Затемнение выбора кампании закончилось: хост начинает игру или окно покажет его ошибку.
        if (NewGameAnimation?.Update(now) is { } campaign) { return StartNewGame(campaign); }
        if (VideoModeConfirmationOpen && now >= _videoModeConfirmationUntil) { return AnswerDialog("No"); }
        if (_videoModeApplyRequested)
        { _videoModeApplyRequested = false; return new FrontendAction("applyvideomode"); }
        // GW10047BA0/1004A020: уведомление исчезает строго после одной секунды.
        if (_bindingWarningUntil >= 0 && now > _bindingWarningUntil) { _bindingWarningUntil = -1; }
        if (SavingOptions && !_optionsSaveRequested && now > _optionsSavingUntil)
        { _optionsSaveRequested = true; return new FrontendAction("saveoptions"); }
        if (Name == "MENU" && _dialog is null && MenuAnimation is not { Ready: false })
        {
            if (_lastInput < 0) { _lastInput = now; }
            if (now - _lastInput > 30) { Open("LOGO"); }
        }
        if (Scroller?.Update(now, movieComplete) != true) { return null; }
        if (Name == "INTRO") { NextIntroFilm(); return null; }
        if (Name == "LOGO") { _filmStep = 1; SetFilm("Gui_Logo_02"); return null; }
        return RunScrollerScript(Scroller.ExitScript);
    }

    private void NextIntroFilm()
    {
        if (_filmStep == 0) { _filmStep = 1; SetFilm("SBZ"); }
        else { Open("LOGO"); }
    }

    private void SetFilm(string movie) => Scroller = new CreditsScroller(RegistryText.Parse(
        "*SCROLL_BG_IS_BINK 1 *SCROLL_BG_NAME " + movie + " *SCROLL_TIME_WAIT_BEFORE 0 *SCROLL_TIME_WAIT_AFTER 0 *SCROLL_FADE_TIME 0"), []);

    public bool OpenPause(bool campaign, int phase, bool worldReady)
    {
        if (CapturesInput || !worldReady || (campaign ? phase != 2 : phase is not (0 or 2))) { return false; }
        _playing = true;
        _back = campaign ? "GAMEMENU_CAMPAIGN" : "GAMEMENU";
        Open(_back);
        return true;
    }

    public void Close() { HostingCoop = false; CancelSecret(); CancelPointer(); ResetMultiplayer(); _multiplayerPressed = false; _bindingWarningUntil = -1; _optionsSavingUntil = -1; _optionsSaveRequested = false; _optionsSaveFailed = false; _videoModeConfirmationUntil = -1; _videoModeApplyRequested = false; ResetVideoSelection(); BindingCapture = ""; _gui = null; _dialog = null; _data = null; MenuAnimation = null; BindingsAnimation = null; OptionsAnimation = null; LoadAnimation = null; DifficultyAnimation = null; NewGameAnimation = null; _choiceFocus = null; Scroller = null; CreditsMusic = ""; Name = ""; Error = ""; }

    public void Back()
    {
        if (DialogOpen) { return; }
        if (InfoScreenOpen) { if (!SavingOptions) { DismissBindingWarning(); } return; }
        if (!AnimationReady) { return; }
        if (Name == "OPTIONS" && _editingOptions)
        {
            _editingOptions = false; RefreshOptions("OPTION_GROUP_" + _optionsGroup.ToString(CultureInfo.InvariantCulture));
            // GW1003E520/1003E0C0/1003E200: применить выбранный режим при отмене.
            _videoModeApplyRequested = VideoSettingsChanged;
            return;
        }
        if (Name == "OPTIONS" && OptionsAnimation is not null)
        { if (!_videoModeApplyRequested) { BeginOptionsSave(); } return; }
        if (Name == MultiplayerWindow) { MultiplayerBack(); return; }
        if (Name == "BINDINGS")
        {
            if (!AnimationReady) { return; }
            // GW100304F0: пустой CKeyBind сбрасывает запрос выхода, outro не начинается.
            if (!_preferences.BindingsComplete)
            { CancelPointer(); _bindingWarningUntil = _seconds + 1; return; }
            if (BindingsAnimation is { } bindings)
            { if (bindings.BeginExit()) { CancelPointer(); _sounds.Enqueue("menu_ok"); } return; }
            Open("OPTIONS");
        }
        else if (Name is "GAMEMENU_CAMPAIGN" or "GAMEMENU") { Close(); }
        // ReviewV2 №164: запасной выход гостя из MENU, если он туда всё же попал.
        else if (Name == "MENU" && IsGuest) { Close(); }
        else if (Name == "NEWGAME" && NewGameAnimation is not null) { BackNewGame(); }
        else { Open(Name == "NEWGAME" ? "SELECTDIFFICULTY" : _back); }
    }

    public void Open(string name)
    {
        CancelSecret();
        name = name.ToUpperInvariant();
        // «Мультиплеер» — окно ремейка на основе окна настроек: тот же класс, фон и видео.
        var source = name == MultiplayerWindow ? "OPTIONS" : name;
        _data = windows.FindAll("WINDOW").FirstOrDefault(w => w.Value.Equals(source, StringComparison.OrdinalIgnoreCase))?.Clone();
        if (_data is null) { throw new InvalidDataException("Неизвестное меню: " + name); }
        if (name != Name || name != MultiplayerWindow) { ResetMultiplayer(); }
        if (name is "MENU" or MultiplayerWindow) { HostingCoop = false; }
        _multiplayerPressed = false;
        Name = name; Error = ""; _lastInput = -1; _filmStep = 0; _bindingWarningUntil = -1;
        _optionsSavingUntil = -1; _optionsSaveRequested = false; _optionsSaveFailed = false;
        _videoModeConfirmationUntil = -1; _videoModeApplyRequested = false; ResetVideoSelection();
        BindingCapture = "";
        _dialog = null;
        MenuAnimation = name == "MENU" && _data.GetValue("CLASSNAME") == "P3MainMenu" ? new MainMenuAnimation() : null;
        BindingsAnimation = name == "BINDINGS" && _data.GetValue("BACKGROUND_INTROBINK") is { Length: > 0 }
            ? new BindingsAnimation(_data) : null;
        OptionsAnimation = name is "OPTIONS" or MultiplayerWindow && _data.GetValue("CLASSNAME") == "P3MenuOptions" ? new OptionsAnimation() : null;
        LoadAnimation = null;
        DifficultyAnimation = null;
        NewGameAnimation = null;
        _menuFocus = null;
        // Вход не через игру (титры, отмена кооператива) раньше оставлял список прежним.
        if (name is "MENU" or "LOADGAME" or MultiplayerWindow) { RefreshSaves?.Invoke(); }
        if (MenuAnimation is not null)
        {
            foreach (var button in _data.FindAll("WINDOW").Where(w => w.GetValue("ID") is null))
            {
                if (button.GetValue("ICON_SURFACE") == "*VIDEO_Gui_Main_A-01") { button.SetValue("ID", "NewGame"); }
                else if (button.GetValue("ICON_SURFACE") == "*VIDEO_Gui_Main_A-02") { button.SetValue("ID", "Options"); }
            }
        }
        Scroller = null;
        if (name == "MENU") { _playing = false; _back = "MENU"; CreditsMusic = ""; }
        if (name is "INTRO" or "LOGO") { CreditsMusic = ""; SetFilm(name == "INTRO" ? "Swing_logo" : "Gui_Logo_01"); }
        if ((_data.GetValue("CLASSNAME") ?? "").StartsWith("P3MenuScroller", StringComparison.Ordinal))
        {
            IReadOnlyList<string> lines = [];
            if (_data.GetValue("CLASSNAME") == "P3MenuScrollerPC")
            {
                try { lines = _creditsLines ??= creditsText?.Invoke() ?? []; }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
                { Error = text.Format("§LREMAKE_NOCREDITS"); }
            }
            Scroller = new CreditsScroller(_data, lines);
            if (Scroller.Music.Length > 0) { CreditsMusic = Scroller.Music; }
        }
        if (name == "LOADGAME") { OpenLoadGame(); }
        else if (name == "OPTIONS") { _editingOptions = false; _optionsGroup = 0; BuildOptions(); }
        else if (name == MultiplayerWindow) { BuildMultiplayer(); }
        else if (name == "BINDINGS") { PrepareBindings(); }
        else if (name == "SELECTDIFFICULTY") { OpenSelectDifficulty(); }
        else if (name == "NEWGAME") { OpenNewGame(); }
        else if (name == "INGAME_BRIEFING")
        { AddButton("BACK", "§LMENU_BACK", new Vector4(245, 430, 150, 30)); }
        else if (name == "GAMEMENU" && ArenaLoadout)
        {
            // First, in the style of the window's own buttons; the seven rows go 26 apart from 236 (the
            // original's six went 30 apart from 240) to stay under the title and inside the frame.
            AddButton("CHANGEHERO", "§Z20§LREMAKE_CHANGEHERO", new Vector4(210, 0, 220, 25));
            var added = _data.FindAll("WINDOW").Last();
            added.SetValue("TEXTCOLOR_BG", "0xffffffff"); added.SetValue("NO_PAINT_BACKGROUND", "1");
            var buttons = _data.FindAll("WINDOW").Where(w => w.GetValue("CLASSNAME") == "P3Button")
                .OrderBy(w => w == added ? -1 : int.Parse(w.GetValue("RGN")!.Split(',')[1].Trim(), CultureInfo.InvariantCulture)).ToList();
            for (var i = 0; i < buttons.Count; i++)
            { buttons[i].SetValue("RGN", string.Create(CultureInfo.InvariantCulture, $"210,{236 + i * 26},220,25")); }
        }
        _gui = new GuiWindow(_data);
        if (name == "MENU") { _gui.SetFocus(HasLoadableSave ? "Continue" : "NewGame"); }
        if (name == MultiplayerWindow) { _gui.SetFocus("MP_HOST"); }
        if (_gui.Focus.Length == 0) { _gui.MoveFocus(1); }
        _choiceFocus = _gui.FocusedWindow;
        FocusMenu();
    }

    public FrontendAction? Select(string id)
    {
        if (InfoScreenOpen || BindingCapture.Length > 0) { return null; }
        if (_dialog is { } dialog)
        { return DialogReady && dialog.SetFocus(id) ? AnswerDialog(id) : null; }
        if (!AnimationReady) { return null; }
        Activity(_seconds);
        if (MenuAnimation is not null) { _gui?.SetFocus(id); FocusMenu(); }
        var button = _data?.FindAll("WINDOW").FirstOrDefault(w => w.GetValue("ID")?.Equals(id, StringComparison.OrdinalIgnoreCase) == true);
        if (Name == "OPTIONS" && button is null) { return null; }
        if (Name == "OPTIONS" && _gui?.SetFocus(id) != true) { return null; }
        if (Name == "OPTIONS") { FocusMenu(); }
        return Resolve(new GuiAction(id, button?.GetValue("SCRIPT_PRESSED") ?? "", button?.GetValue("P3COMMAND") ?? ""));
    }

    public FrontendAction? CompleteMenuVideo(MenuVideo video, double now)
    {
        if (DifficultyAnimation is { } difficulty)
        {
            var difficultyReady = difficulty.Ready;
            if (difficulty.Complete(video)) { FinishDifficulty(); }
            else if (!difficultyReady && difficulty.Ready) { _lastInput = now; FocusChoice(silent: true); }
            return null;
        }
        if (NewGameAnimation is { } newGame) { newGame.Complete(video); return null; }
        if (LoadAnimation is { } load)
        {
            var loadReady = load.Ready;
            if (load.Complete(video, now)) { return FinishLoad(); }
            if (!loadReady && load.Ready) { _lastInput = now; }
            return null;
        }
        if (OptionsAnimation is { } options)
        {
            var optionsReady = options.Ready;
            if (options.Complete(video)) { Open(options.Target); }
            else { if (!optionsReady && options.Ready) { _lastInput = now; } FocusMenu(); }
            return null;
        }
        if (BindingsAnimation is { } bindings)
        { if (bindings.Complete(video)) { Open("OPTIONS"); } else { FocusMenu(); } return null; }
        if (MenuAnimation is not { } menu) { return null; }
        var ready = menu.Ready;
        var action = menu.Complete(video, now);
        if (!ready && menu.Ready) { _lastInput = now; if (action is null) { FocusMenu(); } }
        return action is { } pending ? Resolve(pending, playOutro: false) : null;
    }

    private FrontendAction? Resolve(GuiAction action, bool playOutro = true)
    {
        var id = action.Id.ToUpperInvariant();
        // GW1004BE60/1002B600: P3COMMAND заменяет SCRIPT_PRESSED, а не дополняет его.
        if (Name == "GAMEMENU_CAMPAIGN" && action.P3Command.Length > 0)
        {
            switch (action.P3Command)
            {
                case "1": OpenDialog("§LMENU_EXIT_R_Q", new FrontendAction("endchallenge", "2")); break;
                case "2": OpenDialog("§LMENU_EXIT_E_Q", new FrontendAction("endchallenge", "4")); break;
                // decisions.md 45: в кооперативе «Выход в меню» уходит из сетевой игры. Сервер принимает
                // quitcampaign только от ведущего и оставляет сессии открытыми (ReviewV10 C-10).
                case "3": OpenDialog("§LMENU_EXIT_Q_Q", new FrontendAction(IsGuest || IsNetworkHost ? "quittomenu" : "quitcampaign")); break;
                case "26": Close(); break;
                case "42": Open("OPTIONS"); break;
                case "4711":
                    if (_saves.Count > 0) { Open("LOADGAME"); }
                    else { Error = text.Format("§LREMAKE_NOSAVES"); _sounds.Enqueue("gui_error"); }
                    break;
            }
            return null;
        }
        if (Name == "BINDINGS" && _data?.FindAll("WINDOW").Any(w => w.GetValue("CLASSNAME") == "P3BindingEdit" && w.GetValue("ID") == id) == true)
        {
            BindingCapture = id; Error = ""; Status = text.Format(PressKeyStatus);
            _gui?.SetFocus(id); RefreshBindings(); _sounds.Enqueue("menu_ok"); return null;
        }
        if (playOutro && MenuAnimation is { Ready: true } menu)
        {
            var button = _data?.FindAll("WINDOW").FirstOrDefault(w => w.GetValue("ID")?.Equals(action.Id, StringComparison.OrdinalIgnoreCase) == true);
            if (id == "CONTINUE" && !HasLoadableSave || id == "LOADGAME" && _saves.Count == 0)
            { Error = text.Format("§LREMAKE_NOSAVES"); _sounds.Enqueue("gui_error"); return null; }
            _sounds.Enqueue("menu_ok");
            if (id == "EXIT") { OpenExitDialog(); return null; }
            if (button is not null && menu.BeginExit(action, button)) { _gui?.CancelPointer(); return null; }
        }
        if (Name == "SELECTDIFFICULTY" && id is "EASY" or "MEDIUM" or "HARD") { return SelectDifficulty(id); }
        if (Name == "NEWGAME")
        {
            if (id is "CAMPAIGN_LIGHT" or "CAMPAIGN_DARK") { SelectCampaign(id); } else { PressNameKey(id); }
            return null;
        }
        if (Name == MultiplayerWindow) { return SelectMultiplayer(id); }
        if (id == "CONTINUE") { return new FrontendAction("continue"); }
        if (id == "BACK") { Back(); return null; }
        if (Name == "GAMEMENU" && id == "CHANGEHERO") { Close(); return new FrontendAction("loadout"); }
        if (Name == "OPTIONS" && id == "OPTION_BINDINGS")
        { if (OptionsAnimation is { } options) { if (options.BeginExit("BINDINGS")) { CancelPointer(); _sounds.Enqueue("menu_ok"); } } else { Open("BINDINGS"); } return null; }
        if (Name == "OPTIONS" && id == "OPTION_DEFAULTBINDING") { OpenDialog("§LMENU_DEFAULTBINDING_Q", new FrontendAction("resetbindings")); return null; }
        if (Name == "OPTIONS") { return SelectOption(id); }
        var script = action.Script.Trim();
        if (Name == "CHEATMENU")
        {
            // Исполняем только две активные команды исходного окна, без общего интерпретатора.
            var commands = script.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            FrontendAction? cheat = commands.FirstOrDefault() switch
            {
                "cmd_forced giveall" => new FrontendAction("giveall"),
                "endchallenge 1" => new FrontendAction("endchallenge", "1"),
                _ => null,
            };
            if (cheat is not null)
            {
                if (commands.Length == 2 && commands[1].Equals("cg_menu \"\"", StringComparison.OrdinalIgnoreCase)) { Close(); }
                return cheat;
            }
        }
        if (script.StartsWith("cg_menu ", StringComparison.OrdinalIgnoreCase))
        {
            var target = script[8..].Trim().Trim('"');
            if (target.Length == 0) { Close(); }
            else if (target.StartsWith("CREDITS_", StringComparison.OrdinalIgnoreCase)) { return new FrontendAction("credits", target); }
            else { Open(target); }
        }
        else if (script.StartsWith("endchallenge ", StringComparison.OrdinalIgnoreCase))
        {
            var value = script[13..].Split(';')[0].Trim();
            if (value is "2" or "4") { return new FrontendAction("endchallenge", value); }
        }
        else if (script.StartsWith("showbriefing 1", StringComparison.OrdinalIgnoreCase)) { Open("INGAME_BRIEFING"); }
        else if (script.Equals("initcampaign 2", StringComparison.OrdinalIgnoreCase))
        {
            // «Выход в меню» матча уходит из сетевой игры (гость отключается, хост закрывает арену):
            // это решает хост; меню откроется после смены сети. Пауза кампании уходит так же: гость
            // кооператива отключается, хост закрывает кооператив; одиночная игра просто открывает MENU.
            if (Name is "GAMEMENU" or "GAMEMENU_CAMPAIGN") { return new FrontendAction("quittomenu"); }
            Open("MENU");
        }
        else if (script.Equals("quit", StringComparison.OrdinalIgnoreCase)) { return new FrontendAction("quit"); }
        return null;
    }

    public void Render(IOverlaySink sink, float time)
    {
        if (_gui is null) { return; }
        if (MenuAnimation is { } menu)
        {
            menu.Render(sink, text, time);
            RenderDialog(sink, time);
            if (VersionLabel() is { } version) { sink.Text("Clairvaux", version, new Vector2(8, 464), 12, 0xFF808080, 200, centered: false); }
            if (Error.Length > 0) { sink.Text("Clairvaux", Error, new Vector2(320, 410), 14, 0xFFFF7777, 570); }
            return;
        }
        if (Scroller is { } scroller)
        {
            if (Name == "LOGO")
            {
                var name = "*VIDEO_" + scroller.Movie; var frame = sink.SurfaceSize(name);
                sink.Rectangle(new Vector4(0, 0, 640, 480), 0xFF000000);
                // GW10031CE0: UV по ширине кадра и 480 строкам; Gui_Logo_02 имеет служебный хвост до512.
                sink.Image(name, new Vector4(0, 0, 640, 480), 0xFF7F7F7F, new Vector4(0, 0, frame.X, Math.Min(480, frame.Y)));
            }
            else { scroller.Render(sink, CreditsBorderY); }
            if (MovieLoop && (int)(time * 8) % 6 > 2)
            { sink.Text("Clairvaux", text.Format("§LMENU_PRESSENTER"), new Vector2(320, 440), 28, 0xFFFFFFFF); }
            if (Error.Length > 0) { sink.Text("Clairvaux", Error, new Vector2(320, 440), 16, 0xFFFF7777, 570); }
            return;
        }
        if (DifficultyAnimation is { } difficulty)
        {
            RenderSelectDifficulty(sink, difficulty, time);
            if (Error.Length > 0) { sink.Text("Clairvaux", Error, new Vector2(320, 440), 14, 0xFFFF7777, 570); }
            return;
        }
        if (NewGameAnimation is { } newGame)
        {
            RenderNewGame(sink, newGame, time);
            RenderDialog(sink, time);
            if (Error.Length > 0) { sink.Text("Clairvaux", Error, new Vector2(320, 455), 14, 0xFFFF7777, 570); }
            return;
        }
        if (LoadAnimation is { } load)
        {
            RenderLoadGame(sink, load, time);
            RenderDialog(sink, time);
            if (Error.Length > 0) { sink.Text("Clairvaux", Error, new Vector2(320, 405), 14, 0xFFFF7777, 570); }
            return;
        }
        if (BindingsAnimation is { } bindings)
        { bindings.Render(sink); if (!bindings.Ready) { return; } }
        else if (OptionsAnimation is { } options)
        { options.Render(sink, time, _lastInput); if (!options.Ready) { return; } }
        else if (_data?.GetValue("CLASSNAME") == "P3GameMenu") { RenderPause(sink, time); }
        else if (Name != "INGAME_BRIEFING") { sink.Rectangle(new Vector4(0, 0, 640, 480), 0xFF10100D); }
        _gui.Render(sink, text, time);
        RenderPadHints(sink);
        RenderDialog(sink, time);
        if (InfoScreenOpen)
        {
            // GW1004A020/10020F60: центральная полоса, §Z22, центрирование со сдвигом Y=-25.
            GuiWindow.RenderInfoScreen(sink, text, SavingOptions ? "§LMENU_SAVINGOPTIONS" : "§LMENU_BINDING_INCOMPLETE", time);
        }
        if (Error.Length > 0) { sink.Text("Clairvaux", Error, new Vector2(320, Name == "BINDINGS" ? 460 : Name == MultiplayerWindow ? 396 : 410), Name == "BINDINGS" ? 12 : 14, 0xFFFF7777, Name == "BINDINGS" ? 620 : 570); }
        else if (Name is "OPTIONS" or MultiplayerWindow && Status.Length > 0) { sink.Text("Clairvaux", Status, new Vector2(320, Name == MultiplayerWindow ? 396 : 410), 14, 0xFFFFFFFF, 570); }
        else if (Name == "BINDINGS" && Status.Length > 0) { sink.Text("Clairvaux", Status, new Vector2(320, 460), 12, 0xFFFFFFFF, 570); }
    }

    /// <summary>Версия сборки для угла главного меню: номер плюс короткий хеш коммита.</summary>
    private static string? VersionLabel()
    {
        var info = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(info)) { return null; }
        var plus = info.IndexOf('+');
        if (plus < 0) { return info.Trim(); }
        var hash = info[(plus + 1)..].Trim();
        return info[..plus].Trim() + "+" + hash[..Math.Min(7, hash.Length)];
    }

    public float CreditsBorderY { get; set; }
    private void RenderPause(IOverlaySink sink, float time)
    {
        // GW10029970: панель 512×512 в области 512×480 от (64,20) цветом 0xFF808080, заголовок §Z28 на Y=200.
        // Половинный цвет рассчитан на overbright ×2 всего кадра; белый тинт удваивал панель до засветки.
        // Затемнение мира — усиление контраста паузы ремейка.
        sink.Rectangle(new Vector4(0, 0, 640, 480), 0xC0000000);
        sink.Image("GUI_InGameMenu01", new Vector4(64, 20, 512, 480), 0xFF808080, new Vector4(0, 0, 512, 512));
        sink.Text("Clairvaux", text.Format("§LSTD_PAUSED"), new Vector2(320, 200), 28,
            GuiWindow.BindingTextColor(time * 2, 1, 1), 640, outline: false);
    }

    private void RenderDialog(IOverlaySink sink, float time)
    {
        if (!DialogReady || _dialog is not { } dialog) { return; }
        GuiWindow.RenderModalPanel(sink);
        var question = VideoModeConfirmationOpen
            ? text.Format("§LREMAKE_KEEPVIDEOMODETIMER", VideoModeConfirmationSeconds.ToString(CultureInfo.InvariantCulture))
            : text.Format(_dialogQuestion);
        var height = sink.TextHeight("Clairvaux", question, 22, 640);
        sink.Text("Clairvaux", question, new Vector2(320, Math.Min(215 - height / 2, 230 - height)), 22, 0x69B4C8FA, 640, outline: false);
        dialog.Render(sink, text, time);
    }

    private bool SaveExists(string name) => _saves.Any(save => save.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>GW:1003AC30: имя новой игры по умолчанию, к которому добавляется 1, 2… пока такая игра есть.</summary>
    private string UniqueSaveName()
    {
        // Оригинал берёт §LSTD_GAME («Игра»); имя каталога ремейка — латиница, поэтому основа «Game».
        var name = "Game";
        for (var i = 1; SaveExists(name); i++) { name = "Game" + i.ToString(System.Globalization.CultureInfo.InvariantCulture); }
        return name;
    }

    private void OpenExitDialog() => OpenDialog("§LMENU_EXIT_Q", new FrontendAction("credits", "CREDITS_MENU"));
    private void OpenDialog(string question, FrontendAction yes)
    {
        CancelSecret();
        var data = windows.FindAll("WINDOW").FirstOrDefault(w => w.Value.Equals("DIALOG", StringComparison.OrdinalIgnoreCase))?.Clone()
            ?? throw new InvalidDataException("Нет окна DIALOG.");
        _gui?.CancelPointer(); _dialog = new GuiWindow(data); _dialog.SetFocus("No"); _dialogOpened = _seconds;
        _dialogQuestion = question; _dialogYes = yes;
    }

    private FrontendAction? AnswerDialog(string id)
    {
        if (VideoModeConfirmationOpen && id.Equals("No", StringComparison.OrdinalIgnoreCase))
        { RejectVideoMode(); Activity(_seconds); return new FrontendAction("revertvideomode"); }
        if (id.Equals("Yes", StringComparison.OrdinalIgnoreCase))
        {
            if (VideoModeConfirmationOpen)
            { AcceptVideoSelection(); _videoModeConfirmationUntil = -1; }
            _dialog = null; _sounds.Enqueue("menu_ok");
            if (_dialogYes.Command == "resetbindings") { _preferences.ResetBindings(); return new FrontendAction("binding", "default"); }
            if (_dialogYes.Command == "overwritegame")
            {
                _overwriteName = SaveName.Trim();
                if (NewGameAnimation is { Current: NewGameAnimation.Stage.Campaign } chosen) { return new FrontendAction("new", chosen.PendingCampaign); }
                BeginCampaignChoice(); return null;
            }
            return _dialogYes;
        }
        if (id.Equals("No", StringComparison.OrdinalIgnoreCase))
        { _dialog?.CancelPointer(); _dialog = null; Activity(_seconds); }
        return null;
    }
    private FrontendAction? RunScrollerScript(string script)
    {
        foreach (var command in script.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (command.Equals("stream_stop 1", StringComparison.OrdinalIgnoreCase)) { CreditsMusic = ""; }
            else if (command.Equals("quit", StringComparison.OrdinalIgnoreCase)) { return new FrontendAction("quit"); }
            else if (command.StartsWith("cg_menu ", StringComparison.OrdinalIgnoreCase))
            {
                var target = command[8..].Trim().Trim('"');
                // The main menu is the host's; a guest goes back to the campaign.
                if (IsGuest && target.Equals("MENU", StringComparison.OrdinalIgnoreCase)) { Close(); continue; }
                if (target.Equals("MENU", StringComparison.OrdinalIgnoreCase) || target.StartsWith("CREDITS_", StringComparison.OrdinalIgnoreCase))
                {
                    try { Open(target); }
                    catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
                    { Error = text.Format("§LREMAKE_NOCREDITS"); }
                }
            }
        }
        return null;
    }

    public FrontendAction? CaptureBinding(string key)
    {
        if (InfoScreenOpen || BindingCapture.Length == 0 || key.Equals("ENTER", StringComparison.OrdinalIgnoreCase) || key.Equals("ESC", StringComparison.OrdinalIgnoreCase)) { return null; }
        var action = BindingCapture;
        BindingCapture = ""; Status = "";
        var pad = PlayerPreferences.PadButtons.Contains(key);
        // Ходьба у пада — левый стик: кнопку пада на неё не назначить, как неназначаемую клавишу у 1002F5C0.
        if (pad && !PlayerPreferences.PadBindable(action)) { RefreshBindings(); _sounds.Enqueue("gui_error"); return null; }
        try { if (pad) { _preferences.SetPadBinding(action, key); } else { _preferences.SetBinding(action, key); } }
        catch (ArgumentException e) { Error = e.Message; RefreshBindings(); _sounds.Enqueue("gui_error"); return null; }
        RefreshBindings(); _sounds.Enqueue("menu_ok");
        return new FrontendAction("binding", action);
    }

    private void PrepareBindings()
    {
        foreach (var field in _data!.FindAll("WINDOW").Where(w => w.GetValue("CLASSNAME") == "P3BindingEdit"))
        {
            var id = field.GetValue("ID") ?? "";
            // 1002EA50 сокращает подпись колеса; полное имя сохраняется в назначении.
            var key = _gamePadActive ? PadLabel(id) : _preferences.Binding(id) switch
            { "MOUSEWHEELUP" => "WHEEL UP", "MOUSEWHEELDOWN" => "WHEEL DN", var other => other };
            field.SetValue("TEXT", "§Z20" + (id == BindingCapture ? "..." : key.Length == 0 ? "—" : key));
        }
    }

    // Короткие подписи, чтобы уместиться в поле 137 точек, как WHEEL DN; ходьба — стик.
    private string PadLabel(string action) => !PlayerPreferences.PadBindable(action) ? "STICK" : _preferences.PadBinding(action) switch
    {
        "" => "",
        "PAD_DPADUP" => "D-UP", "PAD_DPADDOWN" => "D-DOWN", "PAD_DPADLEFT" => "D-LEFT", "PAD_DPADRIGHT" => "D-RIGHT",
        var button => button["PAD_".Length..],
    };

    private void DismissBindingWarning()
    { _bindingWarningUntil = -1; CancelPointer(); _sounds.Enqueue("menu_ok"); }

    private void RefreshBindings()
    {
        var focus = _gui?.Focus ?? "";
        CancelPointer(); PrepareBindings(); _gui = new GuiWindow(_data!); _gui.SetFocus(focus); FocusMenu();
    }

    private void AddButton(string id, string label, Vector4 rectangle)
    {
        var button = new RegistryNode("WINDOW", "");
        button.SetValue("CLASSNAME", "P3Button"); button.SetValue("ID", id); button.SetValue("TEXT", label);
        button.SetValue("RGN", string.Create(CultureInfo.InvariantCulture, $"{rectangle.X},{rectangle.Y},{rectangle.Z},{rectangle.W}"));
        if (label.Contains('\n')) { button.SetValue("TEXTSTYLE", "TEXT_CENTER"); button.SetValue("TEXTPOS", "0,2"); }
        _data!.Add(button);
    }
}
