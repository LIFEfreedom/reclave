using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Reclave.Formats.Registry;

namespace Reclave.Game.Client;

public readonly record struct VideoMode(int Width, int Height, int RefreshRate);

public sealed partial class FrontendWindow
{
    private readonly record struct Option(int Id, string Label, int Maximum);
    private readonly record struct OptionGroup(string Label, ImmutableArray<Option> Values);
    // GW10040320: шесть категорий PC-меню; Display/Display mode добавлены ремейком.
    // Седьмая категория «Remake» — своя у ремейка (#37), в P3Wnd её нет: переключатели, которых нет
    // в оригинале. Строится тем же кодом, что исходные; подписи не из таблиц игры — английские.
    private static readonly ImmutableArray<OptionGroup> OptionGroups =
    [
        new("§LMENU_OPTCONTROLLER", [new(1, "§LMENU_CONTROLLERTYPE", 0), new(2, "§LMENU_DEFAULTBINDING", 0), new(23, "§LMENU_MOUSESENS", 20), new(6, "§LMENU_INVERTYAXIS", 1)]),
        new("§LMENU_VIDEO", [new(28, "Display", 0), new(29, "Display mode", 2), new(13, "§LMENU_VMODE", 0), new(14, "§LMENU_REFRESHRATE", 0), new(25, "§LMENU_VSYNC", 1), new(7, "§LMENU_BRIGHTNESS", 10)]),
        new("§LMENU_GRAPHICS", [new(18, "§LMENU_WALLMARKS", 1), new(19, "§LMENU_CHARSHADOWS", 2), new(20, "§LMENU_CHARLOD", 10), new(21, "§LMENU_CURVEDSURFLOD", 10), new(22, "§LMENU_COMPLEXSURF", 1)]),
        new("§LMENU_TEXTURES", [new(15, "§LMENU_WORLDTEXTURERES", 3), new(16, "§LMENU_CHARTEXTURERES", 3), new(26, "§LMENU_ANISOTROPHIC", 0)]),
        new("§LMENU_SOUND", [new(4, "§LMENU_SOUNDVOLUME", 10), new(5, "§LMENU_MUSICVOLUME", 10), new(27, "§LMENU_3DSOUND", 1)]),
        new("§LMENU_GAME", [new(8, "§LMENU_BLOOD", 1), new(9, "§LOPTIONS_DAMAGE", 1), new(10, "§LOPTIONS_SUBTITLES", 1)]),
        new("Remake", [new(30, "Level flares", 1), new(31, "Ally highlight", 1), new(32, "Magic glow", 1),
            new(33, "Pad look speed", 20), new(35, "Pad dead zone", 10), new(34, "Pad invert Y", 1)]),
    ];
    private int _optionsGroup, _maxAnisotropy;
    private bool _editingOptions;
    private VideoMode[] _videoModes = [];
    public int OptionsGroup => _optionsGroup;
    public bool EditingOptions => Name == "OPTIONS" && _editingOptions;
    public VideoMode SelectedVideoMode { get; private set; }

    public void SetVideoModes(IEnumerable<VideoMode> modes, VideoMode current, int maxAnisotropy)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxAnisotropy);
        var catalog = SortVideoModes(modes);
        if (catalog.Any(mode => mode.Width <= 0 || mode.Height <= 0 || mode.RefreshRate < 0))
        { throw new ArgumentException("Недопустимый видеорежим.", nameof(modes)); }
        if (catalog.Length > 0 && !catalog.Contains(current)) { throw new ArgumentException("Текущий режим отсутствует в каталоге.", nameof(current)); }
        if (VideoModeConfirmationOpen || _videoModeApplyRequested) { throw new InvalidOperationException("Идёт смена видеорежима."); }
        _videoModes = catalog; SelectedVideoMode = current; _appliedVideoMode = current; _maxAnisotropy = maxAnisotropy;
        if (Name == "OPTIONS") { RefreshOptions(); }
    }

    private static VideoMode[] SortVideoModes(IEnumerable<VideoMode> modes) => modes.Distinct()
        .OrderBy(mode => mode.Width).ThenBy(mode => mode.Height).ThenBy(mode => mode.RefreshRate).ToArray();

    private void BuildOptions()
    {
        // Удаляем только дочерние окна клона: исходный P3Wnd не меняется.
        for (var i = _data!.Children.Count - 1; i >= 0; i--)
        { if (_data.Children[i].Key.Equals("WINDOW", StringComparison.OrdinalIgnoreCase)) { _data.RemoveAt(i); } }
        // GW10042F30/byte101784D8: исходный заголовок§Z24, Y21.
        AddButton("OPTIONS_TITLE", "§Z24§LMENU_OPTIONS", new Vector4(0, 21, 640, 30));
        var title = _data.Children[^1]; title.SetValue("CLASSNAME", "P3Text");
        title.SetValue("STYLE", "NOCLIPPING"); title.SetValue("TEXTSTYLE", "TEXT_CENTER,TEXT_SHADOW");
        for (var i = 0; i < OptionGroups.Length; i++)
        {
            var label = OptionGroups[i].Label;
            // R15: русская таблица ошибочно называет «Графикой» и группу MENU_VIDEO, повторяя MENU_GRAPHICS.
            if (i == 1 && text.Format(label) == text.Format(OptionGroups[2].Label)) { label = "§LREMAKE_VIDEO"; }
            AddOptionNode("OPTION_GROUP_" + i.ToString(CultureInfo.InvariantCulture), label, new Vector4(40, 84 + 55 * i, 129, 20), !_editingOptions);
        }
        var values = OptionGroups[_optionsGroup].Values;
        for (var i = 0; i < values.Length; i++)
        {
            var option = values[i]; var y = 86 + 55 * i;
            AddOptionNode(OptionId(option.Id), option.Label, new Vector4(238, y, 189, 20), _editingOptions);
            if (option.Id is 13 or 14 or 25 or 28 && !OptionEnabled(option.Id)) { DisableOptionNode(); }
            AddOptionNode("OPTION_VALUE_" + option.Id.ToString(CultureInfo.InvariantCulture),
                IsSlider(option.Id) ? "" : OptionText(option.Id), new Vector4(436, OptionsAnimation.ValueY(i) + 6, 160, 20), false);
            var valueNode = _data.Children[^1];
            valueNode.SetValue("TEXT", IsSlider(option.Id) ? "" : "§Z18" + OptionText(option.Id));
            valueNode.SetValue("TEXTSTYLE", "TEXT_CENTER,TEXT_SHADOW");
            if (option.Id is 13 or 14 or 25 or 28 && !OptionEnabled(option.Id)) { DisableOptionNode(); }
        }
        // R15: локальная кнопка возврата совмещена с нижней рамкой GUI_Options_01A.
        AddOptionNode("BACK", "§LMENU_BACK", new Vector4(220, 420, 200, 28), true);
    }

    private void DisableOptionNode()
    {
        var node = _data!.Children[^1];
        node.SetValue("STATUS", "INACTIVE"); node.SetValue("TEXTCOLOR_BG", "0xFF888888");
    }

    private void AddOptionNode(string id, string label, Vector4 bounds, bool button)
    {
        AddButton(id, "§Z16" + label, bounds);
        var node = _data!.Children[^1];
        node.SetValue("CLASSNAME", button ? "P3OptionButton" : "P3Text");
        node.SetValue("TEXTSTYLE", "TEXT_CENTER,TEXT_CENTERY,TEXT_SHADOW");
        node.SetValue("STYLE", "NOCLIPPING,HIDDENFOCUS");
        node.SetValue("TEXTCOLOR_BG", "0xFFB4C8FA"); node.SetValue("TEXTCOLOR_HL", "0xFFF5D7BE");
    }

    private static string OptionId(int id) => id switch
    { 1 => "OPTION_BINDINGS", 2 => "OPTION_DEFAULTBINDING", _ => "OPTION_" + id.ToString(CultureInfo.InvariantCulture) };

    // GW10040320: COption kind0 рисуется маркером, kind1/2 — числом/строкой.
    private static bool IsSlider(int id) => id is 23 or 7 or 20 or 21 or 15 or 16 or 4 or 5 or 33 or 35;

    private void FocusOptionValues()
    {
        if (OptionsAnimation is not { } animation) { return; }
        var sliders = new List<Vector4>(); var arrowRow = -1;
        var values = OptionGroups[_optionsGroup].Values;
        for (var i = 0; i < values.Length; i++)
        {
            var option = values[i];
            if (IsSlider(option.Id))
            {
                var value = _preferences.OptionValue(option.Id, _maxAnisotropy);
                sliders.Add(new Vector4((int)(448 + value / (double)option.Maximum * 102), OptionsAnimation.ValueY(i), 32, 32));
            }
            if (_editingOptions && _gui?.Focus == OptionId(option.Id) && option.Id is not (1 or 2)
                && OptionEnabled(option.Id)) { arrowRow = i; }
        }
        animation.Values(sliders, arrowRow);
    }

    private string OptionText(int id)
    {
        if (id is 1 or 2) { return ""; }
        if (id == 28) { return _displays.FirstOrDefault(display => display.Index == SelectedDisplay)?.Name ?? "—"; }
        if (id == 29) { return SelectedDisplayMode.ToString(); }
        if (id == 13) { return _videoModes.Length == 0 ? "—" : string.Create(CultureInfo.InvariantCulture, $"{SelectedVideoMode.Width}x{SelectedVideoMode.Height}"); }
        if (id == 14) { return _videoModes.Length == 0 ? "—" : SelectedVideoMode.RefreshRate.ToString(CultureInfo.InvariantCulture); }
        var value = _preferences.OptionValue(id, _maxAnisotropy);
        if (id == 19) { return value switch { 0 => "§LMENU_OFF", 1 => "§LMENU_PLAYER", _ => "§LMENU_ALL" }; }
        if (id is 6 or 8 or 9 or 34) { return value == 0 ? "§LMENU_OFF_DESACTIVE" : "§LMENU_ON_ACTIVE"; }
        if (id is 10 or 18 or 22 or 25 or 27 or 30 or 31 or 32) { return value == 0 ? "§LMENU_OFF" : "§LMENU_ON"; }
        return value.ToString(CultureInfo.InvariantCulture);
    }

    private void RefreshOptions(string? focus = null)
    {
        focus ??= _gui?.Focus; CancelPointer(); BuildOptions(); _gui = new GuiWindow(_data!);
        if (focus is null || !_gui.SetFocus(focus)) { _gui.MoveFocus(1); }
        FocusMenu();
    }

    private void PreviewOptionsGroup()
    {
        if (Name != "OPTIONS" || _editingOptions || _gui?.Focus is not { } focus || !focus.StartsWith("OPTION_GROUP_", StringComparison.Ordinal)) { return; }
        if (int.TryParse(focus.AsSpan(13), NumberStyles.None, CultureInfo.InvariantCulture, out var group) && group != _optionsGroup)
        { _optionsGroup = group; RefreshOptions(focus); }
    }

    private FrontendAction? SelectOption(string id)
    {
        if (!_editingOptions && id.StartsWith("OPTION_GROUP_", StringComparison.Ordinal)
            && int.TryParse(id.AsSpan(13), NumberStyles.None, CultureInfo.InvariantCulture, out var group) && group >= 0 && group < OptionGroups.Length)
        {
            _optionsGroup = group; _editingOptions = true;
            RefreshOptions(OptionId(OptionGroups[group].Values[0].Id)); _sounds.Enqueue("menu_ok");
        }
        return null;
    }

    public FrontendAction? AdjustOption(int direction)
    {
        if (Name != "OPTIONS" || !_editingOptions || !AnimationReady || DialogOpen || InfoScreenOpen || direction == 0) { return null; }
        var option = OptionGroups[_optionsGroup].Values.FirstOrDefault(value => OptionId(value.Id) == _gui?.Focus);
        if (option.Id is 0 or 1 or 2 || !OptionEnabled(option.Id)) { return null; }
        direction = Math.Sign(direction);
        if (option.Id is 28 or 29) { return AdjustDisplay(option.Id, direction); }
        if (option.Id is 13 or 14)
        {
            if (_videoModes.Length == 0) { return null; }
            var previous = SelectedVideoMode;
            if (option.Id == 13)
            {
                var resolutions = _videoModes.Select(mode => (mode.Width, mode.Height)).Distinct().ToArray();
                var index = Array.IndexOf(resolutions, (SelectedVideoMode.Width, SelectedVideoMode.Height));
                var selected = resolutions[Math.Clamp(index + direction, 0, resolutions.Length - 1)];
                SelectedVideoMode = _videoModes.First(mode => (mode.Width, mode.Height) == selected);
            }
            else
            {
                var modes = _videoModes.Where(mode => mode.Width == SelectedVideoMode.Width && mode.Height == SelectedVideoMode.Height).ToArray();
                var index = Array.IndexOf(modes, SelectedVideoMode);
                SelectedVideoMode = modes[Math.Clamp(index + direction, 0, modes.Length - 1)];
            }
            if (SelectedVideoMode == previous) { return null; }
            RefreshOptions(); _sounds.Enqueue("menu_select");
            return new FrontendAction("videomode");
        }
        var maximum = option.Id == 26 ? _maxAnisotropy : option.Maximum;
        var current = _preferences.OptionValue(option.Id, _maxAnisotropy);
        // Скорость обзора пада (33) не опускается до нуля: вид перестал бы поворачиваться.
        var next = Math.Clamp(current + direction, option.Id == 33 ? 1 : 0, maximum);
        if (next == current) { return null; }
        _preferences.SetOption(option.Id, next, _maxAnisotropy); RefreshOptions(); _sounds.Enqueue("menu_select");
        return new FrontendAction("option", option.Id.ToString(CultureInfo.InvariantCulture));
    }
}
