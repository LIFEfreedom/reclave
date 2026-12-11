using System.Globalization;
using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Game.Client;

/// <summary>
/// Начало новой игры по оригиналу (analysis/engine/gui.md §Новая игра): <c>CMWnd_P3SelectDifficulty</c> —
/// три плашки поверх роликов <c>GUI_Difficulty_1/2</c>; <c>CMWnd_P3NewGame</c> — имя на резной панели с
/// кольцами-клавишами, затем в том же окне выбор Света или Тьмы на половинах экрана.
/// </summary>
public sealed partial class FrontendWindow
{
    private const string DarkSecret = "imevil";
    // GW:1003A5C0: символ добавляется, пока ширина «§Z22»+имя не больше 120; 24 — предел каталога ремейка.
    private const float NameWidthLimit = 120;
    private const int NameLengthLimit = 24;
    private static readonly Vector4 FullScreen = new(0, 0, 640, 480);
    private int _darkSecretPosition, _sidePressed = -1;
    private bool _darkSecret, _nameTyped;
    private RegistryNode? _choiceFocus;

    public DifficultyAnimation? DifficultyAnimation { get; private set; }
    public NewGameAnimation? NewGameAnimation { get; private set; }
    /// <summary>Ширина строки шрифта Clairvaux в пикселях окна; без неё действует только предел каталога.</summary>
    public Func<string, float>? MeasureName { get; set; }
    /// <summary>Тьму можно выбрать: она открыта навсегда или в этом окне набран секрет <c>imevil</c>.</summary>
    public bool DarkCampaignAllowed => DarkCampaignUnlocked || _darkSecret;
    /// <summary>Окно принимает символы клавиатуры: имя на стадии ввода, секрет на выборе кампании.</summary>
    public bool AcceptsName => NewGameAnimation is { Current: NewGameAnimation.Stage.Typing or NewGameAnimation.Stage.Campaign } && !DialogOpen;
    private bool NewGameFlow => DifficultyAnimation is not null || NewGameAnimation is not null;

    private void OpenSelectDifficulty() => DifficultyAnimation = new DifficultyAnimation(
        [.. DifficultyButtons().Select(button => button.GetValue("TEXTURE")).OfType<string>().Where(t => t.Length > 0).Select(t => "*VIDEO_" + t)]);

    private void OpenNewGame()
    {
        NewGameAnimation = new NewGameAnimation();
        _darkSecret = false; _darkSecretPosition = 0; _nameTyped = false; _sidePressed = -1;
        foreach (var button in _data!.FindAll("WINDOW"))
        {
            if (button.GetValue("TPKC") is not { } code) { continue; }
            button.SetValue("ID", code == "1" ? "KEY_" + (button.GetValue("TPK") ?? "") : "EDIT_" + code);
        }
    }

    private IEnumerable<RegistryNode> DifficultyButtons() =>
        _data?.FindAll("WINDOW").Where(w => w.GetValue("ID")?.ToUpperInvariant() is "EASY" or "MEDIUM" or "HARD") ?? [];

    private IEnumerable<RegistryNode> NewGameButtons() =>
        _data?.FindAll("WINDOW").Where(w => w.GetValue("TPKC") is not null && w.GetValue("RGN") is not null) ?? [];

    /// <summary>Конец выхода <c>GUI_Difficulty_2</c> (состояние 1): <c>cg_menu "NEWGAME"</c> с новым именем по умолчанию.</summary>
    private void FinishDifficulty() { RefreshSaves?.Invoke(); SaveName = UniqueSaveName(); Open("NEWGAME"); }

    private FrontendAction? SelectDifficulty(string id)
    {
        Difficulty = id == "EASY" ? 0 : id == "HARD" ? 2 : 1;
        if (DifficultyAnimation is { } difficulty) { if (difficulty.BeginExit()) { CancelPointer(); } return null; }
        FinishDifficulty();
        return null;
    }

    /// <summary>
    /// GW:10047640 (228): вход перематывается к последнему кадру, в выборе — выход, на выходе — сразу NEWGAME.
    /// Ввод имени (GW:1003A5C0, 28) — «Готово»; на выборе кампании — подтверждение стороны.
    /// </summary>
    private FrontendAction? ConfirmChoice()
    {
        if (DifficultyAnimation is { } difficulty)
        {
            if (difficulty.Exiting) { FinishDifficulty(); return null; }
            if (!difficulty.Ready) { difficulty.Skip(); _lastInput = _seconds; FocusChoice(silent: true); return null; }
            return _gui?.Activate() is { } action ? Resolve(action) : null;
        }
        if (NewGameAnimation is not { Ready: true } game) { return null; }
        if (game.Current == NewGameAnimation.Stage.Typing) { FinishName(); }
        else { game.Choose(_seconds); }
        return null;
    }

    /// <summary>Назад: ввод имени — к сложности, выбор кампании — снова к имени (оригинал открывает NEWGAME заново).</summary>
    private void BackNewGame()
    {
        if (NewGameAnimation is { Current: NewGameAnimation.Stage.Campaign, Leaving: false }) { Open("NEWGAME"); }
        else if (NewGameAnimation is { Current: NewGameAnimation.Stage.Typing }) { Open("SELECTDIFFICULTY"); }
    }

    private void NavigateChoice(int direction, bool horizontal)
    {
        Activity(_seconds);
        if (!AnimationReady || direction == 0 || _gui is null) { return; }
        if (NewGameAnimation is { Current: NewGameAnimation.Stage.Campaign } game)
        { if (horizontal) { game.SelectSide(direction > 0); } return; }
        if (DifficultyAnimation is not null && horizontal) { return; }
        // Ближайшая кнопка по направлению: шаг по оси плюс двойной сдвиг поперёк (клавиши стоят сеткой).
        var from = Center(_gui.FocusedBounds);
        var buttons = DifficultyAnimation is not null ? DifficultyButtons() : NewGameButtons();
        string? target = null; var best = float.MaxValue;
        foreach (var button in buttons)
        {
            if (button.GetValue("ID") is not { Length: > 0 } id || Region(button) is not { } bounds) { continue; }
            var offset = Center(bounds) - from;
            var along = horizontal ? offset.X : offset.Y;
            var across = horizontal ? offset.Y : offset.X;
            if (along * direction <= 1) { continue; }
            var score = Math.Abs(along) + Math.Abs(across) * 2;
            if (score < best) { best = score; target = id; }
        }
        if (target is not null) { _gui.SetFocus(target); FocusChoice(); }
    }

    private void HoverChoice(Vector2 point)
    {
        if (!AnimationReady || _gui is null) { return; }
        // Выбор стороны мышью — удобство ремейка: оригинал меняет её только ←/→.
        if (NewGameAnimation is { Current: NewGameAnimation.Stage.Campaign } game) { game.SelectSide(point.X >= 320); return; }
        _gui.Hover(point, keepFocus: true); FocusChoice();
    }

    /// <summary>
    /// Нажатие плашки сложности сразу выбирает её, нажатие половины экрана — сторону (в оригинале мышь
    /// лишь ставит DIFFICULTY и не выбирает кампанию; Р15).
    /// </summary>
    private FrontendAction? PointerChoice(Vector2 point, bool down)
    {
        if (!AnimationReady || _gui is null) { _sidePressed = -1; return null; }
        if (NewGameAnimation is { Current: NewGameAnimation.Stage.Campaign } game)
        {
            var side = point.X >= 320 ? 1 : 0;
            if (down) { _sidePressed = side; game.SelectSide(side == 1); return null; }
            var pressed = _sidePressed; _sidePressed = -1;
            if (pressed == side) { game.Choose(_seconds); }
            return null;
        }
        var action = _gui.Pointer(point, down); FocusChoice();
        return action is { } clicked ? Resolve(clicked) : null;
    }

    /// <summary>Смена фокуса: <c>menu_select</c> в выборе сложности и на стадии ввода имени.</summary>
    private void FocusChoice(bool silent = false)
    {
        var focus = _gui?.FocusedWindow;
        if (ReferenceEquals(focus, _choiceFocus)) { return; }
        _choiceFocus = focus;
        if (!silent && focus is not null && (DifficultyAnimation is { Ready: true } || NewGameAnimation is { Current: NewGameAnimation.Stage.Typing }))
        { _sounds.Enqueue("menu_select"); }
    }

    /// <summary>Нажатие клавиши панели: TPKC 1 — символ, 2 — пробел, 3 — стереть, 4 — очистить, 5 — готово.</summary>
    private void PressNameKey(string id)
    {
        if (NewGameAnimation is not { Current: NewGameAnimation.Stage.Typing }) { return; }
        if (id.StartsWith("KEY_", StringComparison.Ordinal) && id.Length == 5) { AppendName(id[4], physical: false); }
        else if (id == "EDIT_2") { AppendName(' ', physical: false); }
        else if (id == "EDIT_3") { EraseName(); }
        else if (id == "EDIT_4") { _sounds.Enqueue("menu_ok"); SaveName = ""; }
        else if (id == "EDIT_5") { FinishName(); }
    }

    /// <summary>
    /// GW:1003A5C0: латиница, цифры и пробел; пробел клавиатуры — лишь после первого набранного символа.
    /// Символ отмечает свою клавишу фокусом и частицей, даже если имя уже не вмещает его. Пробел в начале
    /// имени ремейк не принимает и с панели: каталог сохранения его обрезал бы.
    /// </summary>
    private void AppendName(char c, bool physical)
    {
        if (c == ' ' ? SaveName.Length == 0 || physical && !_nameTyped : !char.IsAsciiLetterOrDigit(c)) { return; }
        _nameTyped = true;
        _sounds.Enqueue("menu_ok");
        if (NewGameButtons().FirstOrDefault(button => c == ' ' ? button.GetValue("TPKC") == "2"
                : button.GetValue("TPKC") == "1" && button.GetValue("TPK") is { Length: 1 } key && char.ToUpperInvariant(key[0]) == char.ToUpperInvariant(c)) is { } pressed
            && pressed.GetValue("ID") is { } id && Region(pressed) is { } bounds)
        {
            _gui?.SetFocus(id); FocusChoice(silent: true);
            NewGameAnimation?.Particle(new Vector2(bounds.X, bounds.Y));
        }
        if (SaveName.Length >= NameLengthLimit || (MeasureName?.Invoke("§Z22" + SaveName) ?? 0) > NameWidthLimit) { return; }
        SaveName += c;
    }

    private void EraseName() { _sounds.Enqueue("menu_ok"); if (SaveName.Length > 0) { SaveName = SaveName[..^1]; } }

    /// <summary>GW:1003B630: пустое имя — <c>gui_error</c>; занятое — вопрос о перезаписи; иначе выбор кампании.</summary>
    private void FinishName()
    {
        _sounds.Enqueue("menu_ok");
        if (SaveName.Trim().Length == 0) { _sounds.Enqueue("gui_error"); return; }
        RefreshSaves?.Invoke();
        _overwriteName = null;
        if (SaveExists(SaveName)) { AskToOverwrite(); return; }
        BeginCampaignChoice();
    }

    // Имя, которое игрок согласился перезаписать.
    private string? _overwriteName;

    private void AskToOverwrite() =>
        OpenDialog("§LMENU_NEWGAME_GAMEEXISTS§p0" + SaveName.Trim() + "§pq", new FrontendAction("overwritegame"));

    /// <summary>
    /// Сторона выбрана. Пока её выбирали, имя мог занять второй экземпляр игры: тогда вопрос о перезаписи
    /// задаётся здесь, «Нет» оставляет на выборе стороны (X-10).
    /// </summary>
    private FrontendAction? StartNewGame(string campaign)
    {
        RefreshSaves?.Invoke();
        if (SaveExists(SaveName) && _overwriteName != SaveName.Trim()) { AskToOverwrite(); return null; }
        return new FrontendAction("new", campaign);
    }

    private void BeginCampaignChoice()
    {
        if (NewGameAnimation is not { } game) { return; }
        _gui?.CancelPointer(); _sidePressed = -1; _darkSecretPosition = 0;
        game.BeginCampaign(darkLocked: !DarkCampaignAllowed);
    }

    /// <summary>Выбор стороны маршрутом или тестом: CAMPAIGN_LIGHT / CAMPAIGN_DARK.</summary>
    private void SelectCampaign(string id)
    {
        if (NewGameAnimation is not { Current: NewGameAnimation.Stage.Campaign } game) { return; }
        game.SelectSide(id == "CAMPAIGN_DARK");
        game.Choose(_seconds);
    }

    /// <summary>
    /// Символ клавиатуры окна NEWGAME: '\b' стирает последний, '\x7f' (Delete) очищает имя. На выборе
    /// кампании символы набирают секрет <c>imevil</c>: он открывает Тьму в этом окне и начинает выбор заново.
    /// </summary>
    private void TypeNewGame(char c)
    {
        if (NewGameAnimation is not { Ready: true } game || DialogOpen || InfoScreenOpen) { return; }
        Activity(_seconds);
        if (game.Current == NewGameAnimation.Stage.Campaign)
        {
            var key = char.ToLowerInvariant(c);
            _darkSecretPosition = key == DarkSecret[_darkSecretPosition] ? _darkSecretPosition + 1 : key == DarkSecret[0] ? 1 : 0;
            if (_darkSecretPosition < DarkSecret.Length) { return; }
            _darkSecretPosition = 0; _darkSecret = true;
            if (game.DarkLocked) { BeginCampaignChoice(); }
            return;
        }
        if (c == '\b') { EraseName(); }
        else if (c == '\x7f') { _sounds.Enqueue("menu_ok"); SaveName = ""; }
        else { AppendName(c, physical: true); }
    }

    /// <summary>
    /// GW:10046F70: фон-ролик цветом 0xFF808080; в выборе — подписи §Z22 0x80FFFFFF в TEXTPOS/TEXTSIZE
    /// кнопки (по центру) и у фокуса пульсирующая рамка <c>*VIDEO_</c>+TEXTURE в режиме 5.
    /// </summary>
    private void RenderSelectDifficulty(IOverlaySink sink, DifficultyAnimation difficulty, float time)
    {
        sink.Rectangle(FullScreen, 0xFF000000);
        Video(sink, difficulty.Background.Surface, FullScreen, 0xFF808080);
        if (!difficulty.Ready) { return; }
        var focus = _gui?.FocusedWindow;
        foreach (var button in DifficultyButtons())
        {
            if (Region(button) is not { } bounds) { continue; }
            if (ReferenceEquals(button, focus) && button.GetValue("TEXTURE") is { Length: > 0 } texture)
            {
                var surface = "*VIDEO_" + texture; var frame = sink.SurfaceSize(surface);
                sink.AdditiveImage(surface, bounds, DifficultyAnimation.FocusAlpha(time) << 24 | 0xFFFFFF, new Vector4(0, 0, frame.X, frame.Y));
            }
            var offset = Pair(button.GetValue("TEXTPOS")) ?? Vector2.Zero;
            var size = Pair(button.GetValue("TEXTSIZE")) ?? new Vector2(bounds.Z, bounds.W);
            var label = text.Format(button.GetValue("TEXT") ?? "");
            var height = sink.TextHeight("Clairvaux", label, 22, size.X);
            sink.Text("Clairvaux", label, new Vector2(bounds.X + offset.X + size.X / 2, bounds.Y + offset.Y + Math.Max(0, (size.Y - height) / 2)),
                22, 0x80FFFFFF, size.X, centered: true, outline: false);
        }
    }

    /// <summary>
    /// GW:1003BE00: фон-ролик и видео выбранной половины (256×480 на 320×480) цветом 0xFF7F7F7F. Ввод имени —
    /// буквы в кольцах, свечение фокуса, частицы, имя на Y 364 с мигающим курсором и подсказка на Y 429;
    /// выбор — §LMENU_CHOOSEEPISODE на Y 295 и название кампании на Y 369; подтверждение гасит экран за 0,4 с.
    /// </summary>
    private void RenderNewGame(IOverlaySink sink, NewGameAnimation game, float time)
    {
        sink.Rectangle(FullScreen, 0xFF000000);
        Video(sink, game.Background.Surface, FullScreen, 0xFF7F7F7F);
        if (game.Side is { } side) { Video(sink, side.Surface, new Vector4(game.SideDark ? 320 : 0, 0, 320, 480), 0xFF7F7F7F); }
        if (game.Current == NewGameAnimation.Stage.Typing)
        {
            RenderNameKeys(sink, time);
            foreach (var (surface, at) in game.Particles)
            {
                // GW:1003BE00: 128×256 от (x−46, y−46) при масштабе текстуры 0.5, режим 4.
                var frame = sink.SurfaceSize(surface);
                sink.AdditiveImage(surface, new Vector4(at.X - 46, at.Y - 46, 128, 256), 0xFF7F7F7F, new Vector4(0, 0, frame.X, frame.Y));
            }
            var name = "§Z22" + SaveName;
            sink.Text("Clairvaux", name, new Vector2(320, 364), 22, GuiWindow.BindingTextColor(time * 2, 1000, 2), 640, centered: true, outline: false);
            if ((int)(time * 10) % 6 > 2)
            {
                var width = sink.TextWidth("Clairvaux", name, 22, 640);
                var height = sink.TextHeight("Clairvaux", name, 22, 640);
                sink.Rectangle(new Vector4(width / 2 + 322, 367, 1, Math.Max(0, height - 6)), 0xFF808080);
            }
            sink.Text("Clairvaux", text.Format("§Z22§LMENU_ENTERNAME"), new Vector2(320, 429), 22,
                GuiWindow.BindingTextColor(time * 2, 1001, 2), 640, centered: true, outline: false);
        }
        else if (game.Current == NewGameAnimation.Stage.Campaign)
        {
            sink.Text("Clairvaux", text.Format("§Z22§LMENU_CHOOSEEPISODE"), new Vector2(320, 295), 22,
                GuiWindow.BindingTextColor(time * 2, 1002, 2), 640, centered: true, outline: false);
            sink.Text("Clairvaux", text.Format(game.SideDark ? "§Z22§LMENU_CAMPAIGNDARK" : "§Z22§LMENU_CAMPAIGNLIGHT"), new Vector2(320, 369), 22,
                GuiWindow.BindingTextColor(time * 2, 1001, 2), 640, centered: true, outline: false);
        }
        if (game.FadeAlpha(_seconds) is var fade and > 0) { sink.Rectangle(FullScreen, (uint)(fade * 255) << 24); }
    }

    /// <summary>
    /// P3NewGameButton (GW:1003A0B0/1003AA90): символ TPK §Z22 по центру кнопки цветом 10049A50 с фазой его
    /// кода; у «Готово» при пустом имени цвет вдвое темнее; у фокуса — кольцо <c>Gui_NewTP_F1</c> (широкие
    /// плашки — <c>F2</c>) от (x−6, y−6) в режиме 5. У плашек управления TPK в данных пуст, а подписи
    /// <c>§LMENU_NG*</c> закомментированы: ремейк возвращает их (Р15), уменьшая кегль под ширину плашки,
    /// и даёт плашкам продолговатое свечение вместо узкого кольца оригинала.
    /// </summary>
    private void RenderNameKeys(IOverlaySink sink, float time)
    {
        var focus = _gui?.FocusedWindow;
        foreach (var button in NewGameButtons())
        {
            if (Region(button) is not { } bounds) { continue; }
            var code = button.GetValue("TPKC");
            if (ReferenceEquals(button, focus))
            {
                var surface = code == "1" ? NewGameAnimation.SmallFocusSurface : NewGameAnimation.WideFocusSurface;
                var frame = sink.SurfaceSize(surface);
                sink.AdditiveImage(surface, new Vector4(bounds.X - 6, bounds.Y - 6, frame.X, frame.Y),
                    DifficultyAnimation.FocusAlpha(time) << 24 | 0xFFFFFF, new Vector4(0, 0, frame.X, frame.Y));
            }
            var key = button.GetValue("TPK") is { Length: > 0 } own ? own : PlateLabel(code);
            if (key is null) { continue; }
            var size = 22;
            var label = text.Format("§Z22" + key);
            var width = sink.TextWidth("Clairvaux", label, size, 640);
            if (width > bounds.Z - 6)
            {
                size = Math.Max(10, (int)(size * (bounds.Z - 6) / width));
                label = text.Format("§Z" + size.ToString("00", CultureInfo.InvariantCulture) + key);
            }
            var height = sink.TextHeight("Clairvaux", label, size, 640);
            var color = GuiWindow.BindingTextColor(time * 2, key[0], 2);
            if (code == "5" && SaveName.Length == 0) { color = color & 0xFF000000 | color >> 1 & 0x7F7F7F; }
            sink.Text("Clairvaux", label, new Vector2(bounds.X + bounds.Z / 2, bounds.Y + Math.Max(0, (bounds.W - height) / 2)), size,
                color, 640, centered: true, outline: false);
        }
    }

    /// <summary>Подписи плашек управления из закомментированных строк окна NEWGAME в P3Wnd.xrg.</summary>
    private static string? PlateLabel(string? code) => code switch
    {
        "2" => "§LMENU_NGSPACE",
        "3" => "§LMENU_NGDEL",
        "4" => "§LMENU_NGCLEAR",
        "5" => "§LMENU_NGDONE",
        _ => null,
    };

    /// <summary>Кадр ролика на области: UV по ширине кадра и 480 строкам (масштаб 0.8, хвост до 512 отрезан).</summary>
    private static void Video(IOverlaySink sink, string surface, Vector4 bounds, uint color)
    {
        var frame = sink.SurfaceSize(surface);
        sink.Image(surface, bounds, color, new Vector4(0, 0, frame.X, Math.Min(480, frame.Y)));
    }

    private static Vector2 Center(Vector4 bounds) => new(bounds.X + bounds.Z / 2, bounds.Y + bounds.W / 2);

    private static Vector4? Region(RegistryNode button) =>
        Numbers(button.GetValue("RGN"), 4) is { } n ? new Vector4(n[0], n[1], n[2], n[3]) : null;

    private static Vector2? Pair(string? value) => Numbers(value, 2) is { } n ? new Vector2(n[0], n[1]) : null;

    private static float[]? Numbers(string? value, int count)
    {
        var words = value?.Split(',', StringSplitOptions.TrimEntries);
        if (words is null || words.Length != count) { return null; }
        var numbers = new float[count];
        for (var i = 0; i < count; i++)
        { if (!float.TryParse(words[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])) { return null; } }
        return numbers;
    }
}
