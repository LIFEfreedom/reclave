using System.Globalization;
using System.Numerics;
using Reclave.Engine.Client;

namespace Reclave.Game.Client;

/// <summary>
/// Окно загрузки — <c>CMWnd_P3LoadGame</c> (GW:10034970…100361E0, analysis/engine/gui.md §Окно загрузки):
/// слева список имён по 10 строк, справа сведения о выбранной игре, внизу «Удалить» и «Загрузить».
/// </summary>
public sealed partial class FrontendWindow
{
    private const int LoadRows = 10;
    private static readonly Vector4 LoadList = new(128, 157, 138, 260);
    // Области мыши у двух кнопок — удобство ремейка: в оригинале они только подсказки к клавишам.
    private static readonly Vector4 DeleteHit = new(15, 430, 185, 36);
    private static readonly Vector4 LoadHit = new(440, 430, 184, 36);
    private List<CampaignSaveEntry> _loadList = [];
    private int _loadIndex, _loadRow;
    private bool _loadDelete;
    private int _loadPressed = -3;
    public LoadGameAnimation? LoadAnimation { get; private set; }
    /// <summary>Выбранная строка списка (абсолютная), −1 у пустого списка.</summary>
    public int LoadSelection => _loadList.Count == 0 ? -1 : _loadIndex;
    public string LoadSelectedName => _loadList.Count == 0 ? "" : _loadList[_loadIndex].Name;
    public bool LoadDeleteFocused => _loadDelete;
    public IReadOnlyList<string> LoadNames => [.. _loadList.Select(save => save.Name)];

    private void OpenLoadGame()
    {
        LoadAnimation = new LoadGameAnimation();
        _loadIndex = 0; _loadRow = 0; _loadDelete = false; _loadPressed = -3;
        BuildLoadList();
        Error = _saveError;
    }

    /// <summary>
    /// GW:10034E00: имена каталогов <c>SAVE\*.</c> по <c>strcmp</c>. У ремейка у имени бывают копии
    /// (установка, новая игра с тем же именем) — показывается одна, свежая и читаемая, если такая есть.
    /// </summary>
    private void BuildLoadList()
    {
        _loadList = [.. _saves.GroupBy(save => save.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderBy(save => save.Broken).ThenByDescending(save => save.ModifiedUtc).First())
            .OrderBy(save => save.Name, StringComparer.Ordinal)];
        if (_loadList.Count == 0) { _loadIndex = 0; _loadRow = 0; return; }
        if (_loadIndex >= _loadList.Count) { _loadIndex = _loadList.Count - 1; }
        // A shorter list moves the page up as far as it fills its ten rows (review V9, C9-7): it began
        // where it was before and left empty rows below, the names above it out of sight.
        _loadRow = Math.Clamp(_loadRow, Math.Max(0, _loadIndex - Math.Max(0, _loadList.Count - LoadRows)), Math.Min(_loadIndex, LoadRows - 1));
    }

    private bool LoadReady => LoadAnimation is { Ready: true } && _dialog is null;

    /// <summary>GW:100361E0: ↑/↓ — строка с переходом через край, ←/→ — фокус «Удалить»/«Загрузить».</summary>
    private void NavigateLoad(int direction, bool horizontal)
    {
        Activity(_seconds);
        if (!LoadReady || direction == 0) { return; }
        if (horizontal) { _loadDelete = direction < 0; return; }
        if (_loadList.Count == 0) { return; }
        var previous = _loadIndex;
        if (direction < 0)
        {
            if (_loadIndex > 0) { _loadIndex--; _loadRow = Math.Max(0, _loadRow - 1); }
            else { _loadIndex = _loadList.Count - 1; _loadRow = Math.Min(_loadList.Count - 1, LoadRows - 1); }
        }
        else if (_loadIndex < _loadList.Count - 1) { _loadIndex++; _loadRow = Math.Min(LoadRows - 1, _loadRow + 1); }
        else { _loadIndex = 0; _loadRow = 0; }
        if (_loadIndex != previous) { _sounds.Enqueue("menu_select"); }
    }

    private void SelectLoadRow(int row)
    {
        var index = _loadIndex - _loadRow + row;
        if (row < 0 || row >= LoadRows || index < 0 || index >= _loadList.Count || index == _loadIndex) { return; }
        _loadIndex = index; _loadRow = row; _sounds.Enqueue("menu_select");
    }

    private FrontendAction? ConfirmLoad()
    {
        if (LoadAnimation is not { } load) { return null; }
        if (load.Exiting) { return FinishLoad(); }
        if (!load.Ready) { load.Skip(_seconds); return null; }
        if (_loadDelete) { RequestDelete(); return null; }
        return BeginLoad();
    }

    /// <summary>GW:100340F0: испорченное или отсутствующее сохранение — <c>gui_error</c>; иначе выход и загрузка.</summary>
    private FrontendAction? BeginLoad()
    {
        if (_loadList.Count == 0 || _loadList[_loadIndex].Broken) { _sounds.Enqueue("gui_error"); return null; }
        _sounds.Enqueue("menu_ok");
        LoadAnimation!.BeginExit(new FrontendAction("load", _loadList[_loadIndex].Path));
        CancelPointer();
        return null;
    }

    /// <summary>
    /// GW:100361E0: Delete/«Удалить» — DIALOG <c>§LMENU_DELETEGAME_Q</c>. Хост стирает локальные копии и
    /// скрывает сохранения установки, не меняя их файлов; пустой список отвечает <c>gui_error</c>.
    /// </summary>
    public void RequestDelete()
    {
        Activity(_seconds);
        if (!LoadReady) { return; }
        if (_loadList.Count == 0) { _sounds.Enqueue("gui_error"); return; }
        OpenDialog("§LMENU_DELETEGAME_Q", new FrontendAction("delete", _loadList[_loadIndex].Name));
    }

    private FrontendAction? FinishLoad()
    {
        var action = LoadAnimation!.Pending;
        // Хост закрывает меню при успехе; при ошибке окно открывается заново и показывает её.
        Open("LOADGAME");
        return action;
    }

    private void HoverLoad(Vector2 point)
    {
        if (!LoadReady) { return; }
        if (LoadRow(point) is { } row) { SelectLoadRow(row); }
        else if (Contains(DeleteHit, point)) { _loadDelete = true; }
        else if (Contains(LoadHit, point)) { _loadDelete = false; }
    }

    /// <summary>Нажатие строки (P3LoadGameList3 → 100340F0) сразу загружает её; кнопки — удобство ремейка.</summary>
    private FrontendAction? PointerLoad(Vector2 point, bool down)
    {
        if (!LoadReady) { _loadPressed = -3; return null; }
        var target = LoadRow(point) ?? (Contains(DeleteHit, point) ? -1 : Contains(LoadHit, point) ? -2 : -3);
        if (down) { _loadPressed = target; HoverLoad(point); return null; }
        var pressed = _loadPressed; _loadPressed = -3;
        if (pressed == -3 || pressed != target) { return null; }
        if (pressed == -1) { _loadDelete = true; RequestDelete(); return null; }
        _loadDelete = false;
        if (pressed >= 0) { SelectLoadRow(pressed); }
        return BeginLoad();
    }

    private int? LoadRow(Vector2 point)
    {
        if (!Contains(LoadList, point)) { return null; }
        var row = (int)((point.Y - LoadList.Y) / (LoadList.W / LoadRows));
        return _loadIndex - _loadRow + row < _loadList.Count ? row : null;
    }

    private static bool Contains(Vector4 b, Vector2 p) => p.X >= b.X && p.Y >= b.Y && p.X < b.X + b.Z && p.Y < b.Y + b.W;

    private void RenderLoadGame(IOverlaySink sink, LoadGameAnimation load, float time)
    {
        // GW:10035720: видео окна на весь экран с масштабом UV 0.8 (512 → 640) и цветом 0xFF7F7F7F.
        sink.Rectangle(new Vector4(0, 0, 640, 480), 0xFF000000);
        var frame = sink.SurfaceSize(load.Background.Surface);
        sink.Image(load.Background.Surface, new Vector4(0, 0, 640, 480), 0xFF7F7F7F, new Vector4(0, 0, frame.X, Math.Min(480, frame.Y)));
        if (!load.Ready) { return; }
        RenderLoadPanel(sink, time);
        var alpha = load.GlowAlpha(time);
        var glow = sink.SurfaceSize(LoadGameAnimation.GlowSurface);
        sink.AdditiveImage(LoadGameAnimation.GlowSurface, new Vector4(0, 0, 640, 480), alpha << 24 | 0xFFFFFF,
            new Vector4(0, 0, glow.X, Math.Min(480, glow.Y)));
        // У пада удаляет X (GUI_BUTTON2 в GW:100361E0), а B — выход; значок следует за кнопкой.
        RenderLoadButton(sink, "§LMENU_DELETEGAME", _gamePadActive ? "GUI_Button_X_32" : "GUI_Button_B_32", 15, 433, 50, right: false, _loadDelete);
        RenderLoadButton(sink, "§LMENU_LOADGAME", "GUI_Button_A_32", 592, 433, 590, right: true, !_loadDelete);
        RenderLoadList(sink, time);
    }

    /// <summary>GW:100336E0: X 390, §Z16-подписи голубые (10049A50, палитра 2), значения §Z18 золотые (палитра 1).</summary>
    private void RenderLoadPanel(IOverlaySink sink, float time)
    {
        if (_loadList.Count == 0) { return; }
        var save = _loadList[_loadIndex];
        var label = GuiWindow.BindingTextColor(time, 1, 2);
        var value = GuiWindow.BindingTextColor(time, 1, 1);
        void Line(string line, float y, uint color) =>
            sink.Text("Clairvaux", text.Format(line), new Vector2(390, y), 16, color, 132, centered: false);
        if (save.Broken)
        { Line("§Z16§LMENU_CONTENTLOADFAILED§p0" + save.Name + "§pq", 163, label); return; }
        Line("§Z18" + (save.Difficulty switch { 0 => "§LMENU_EASY", 2 => "§LMENU_HARD", _ => "§LMENU_MEDIUM" }), 163, label);
        // Картинка кампании — кусок однокадрового ролика под тем же масштабом 0.8: (400,310)–(500,450).
        if (save.Campaign.Equals("Light", StringComparison.OrdinalIgnoreCase) || save.Campaign.Equals("Dark", StringComparison.OrdinalIgnoreCase))
        {
            sink.Image(LoadGameAnimation.CampaignSurface(save.Campaign.Equals("Dark", StringComparison.OrdinalIgnoreCase)),
                new Vector4(400, 310, 100, 140), 0xFF7F7F7F, new Vector4(320, 310, 80, 140));
        }
        if (save.LastChallenge.Length > 0)
        {
            Line("§Z16§LMENU_LASTCHALLENGE", 180, label);
            Line("§Z18§LCHALLENGE_" + save.LastChallenge, 195, value);
        }
        if (save.Date.Length > 0 && save.Time.Length > 0)
        {
            Line("§Z16§LMENU_DATEANDTIME", 250, label);
            Line("§Z18" + save.Date, 265, value);
            Line("§Z18" + save.Time, 282, value);
        }
        Line(string.Create(CultureInfo.InvariantCulture, $"§Z16§LMENU_LEVEL {(long)save.Level + 1}"), 299, label);
        Line(string.Create(CultureInfo.InvariantCulture, $"§Z16§LMENU_GOLD {save.Gold}"), 314, label);
    }

    /// <summary>GW:10033080/100333B0: значок 32×32 (режим 5) и §Z20-подпись; фокус ярче.</summary>
    private void RenderLoadButton(IOverlaySink sink, string caption, string icon, float iconX, float iconY, float textX, bool right, bool focused)
    {
        sink.AdditiveImage(icon, new Vector4(iconX, iconY, 32, 32), focused ? 0xA0A0A080 : 0x70707000, new Vector4(0, 0, 32, 32));
        var label = text.Format("§Z20" + caption);
        var width = sink.TextWidth("Clairvaux", label, 20, 300);
        var height = sink.TextHeight("Clairvaux", label, 20, 300);
        // TEXT_CENTERY в высоте 25 от Y 436; у правой кнопки текст кончается на X 590.
        sink.Text("Clairvaux", label, new Vector2(right ? textX - width : textX, 436 + Math.Max(0, (25 - height) / 2)), 20,
            focused ? 0x80FFFFFFu : 0x30FFFFFFu, Math.Max(width + 1, 1), centered: false, outline: false);
    }

    /// <summary>
    /// GW:100353C0/10015BF0/10015DA0: m_LoadGameList (128,157) 138×260, 10 строк по 26; выбранная —
    /// белая полоса с альфой (sin 4t + 1)·6.4 + 15, текст §Z20 по центру цветом 0xC8D7F0.
    /// </summary>
    private void RenderLoadList(IOverlaySink sink, float time)
    {
        var height = LoadList.W / LoadRows;
        var top = _loadIndex - _loadRow;
        var color = GuiWindow.BindingTextColor(time, 1, 0) & 0xFF000000 | 0xC8D7F0;
        sink.Clip(LoadList);
        try
        {
            for (var row = 0; row < LoadRows && top + row < _loadList.Count; row++)
            {
                var bounds = new Vector4(LoadList.X, LoadList.Y + row * height, LoadList.Z, height);
                if (row == _loadRow)
                {
                    var alpha = (uint)Math.Min(255, (int)((Math.Sin(time * 4.0) + 1) * 128 * 0.050000001 + 15));
                    sink.AdditiveRectangle(bounds, alpha << 24 | 0xFFFFFF);
                }
                var label = "§Z20" + _loadList[top + row].Name;
                var size = sink.TextHeight("Clairvaux", label, 20, bounds.Z);
                sink.Text("Clairvaux", label, new Vector2(bounds.X + bounds.Z / 2, bounds.Y + Math.Max(0, (height - size) / 2)), 20,
                    color, bounds.Z, centered: true, outline: false);
            }
        }
        finally { sink.Clip(null); }
    }
}
