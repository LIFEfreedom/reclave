using Reclave.Engine;

namespace Reclave.Game.Client;

public sealed record VideoDisplay(int Index, string Name, VideoMode DesktopMode, IReadOnlyList<VideoMode> Modes);

public sealed partial class FrontendWindow
{
    private VideoDisplay[] _displays = [];
    private int _appliedDisplay;
    private WindowDisplayMode _appliedDisplayMode = WindowDisplayMode.Fullscreen;
    public int SelectedDisplay { get; private set; }
    public WindowDisplayMode SelectedDisplayMode { get; private set; } = WindowDisplayMode.Fullscreen;
    private bool VideoSettingsChanged => SelectedVideoMode != _appliedVideoMode
        || SelectedDisplay != _appliedDisplay || SelectedDisplayMode != _appliedDisplayMode;

    public void SetDisplays(IEnumerable<VideoDisplay> displays, int current, WindowDisplayMode mode)
    {
        if (!Enum.IsDefined(mode)) { throw new ArgumentOutOfRangeException(nameof(mode)); }
        var catalog = displays.ToArray();
        if (catalog.Length == 0 || catalog.Any(display => display.Index < 0 || display.Modes.Count == 0
            || !display.Modes.Contains(display.DesktopMode)) || catalog.Select(display => display.Index).Distinct().Count() != catalog.Length)
        { throw new ArgumentException("Недопустимый каталог дисплеев.", nameof(displays)); }
        var selected = catalog.FirstOrDefault(display => display.Index == current)
            ?? throw new ArgumentOutOfRangeException(nameof(current));
        SetVideoModes(selected.Modes, selected.DesktopMode, _maxAnisotropy);
        _displays = catalog; SelectedDisplay = _appliedDisplay = current;
        SelectedDisplayMode = _appliedDisplayMode = mode;
        if (Name == "OPTIONS") { RefreshOptions(); }
    }

    private void AcceptVideoSelection()
    {
        _appliedVideoMode = SelectedVideoMode; _appliedDisplay = SelectedDisplay;
        _appliedDisplayMode = SelectedDisplayMode;
    }

    private void ResetVideoSelection()
    {
        SelectedVideoMode = _appliedVideoMode; SelectedDisplay = _appliedDisplay;
        SelectedDisplayMode = _appliedDisplayMode;
        if (_displays.FirstOrDefault(display => display.Index == SelectedDisplay) is { } display)
        { _videoModes = SortVideoModes(display.Modes); }
    }

    private bool OptionEnabled(int id) => id switch
    {
        13 => SelectedDisplayMode == WindowDisplayMode.Fullscreen && _videoModes.Length > 0,
        14 => SelectedDisplayMode != WindowDisplayMode.Windowed && _videoModes.Length > 0,
        25 => SelectedDisplayMode != WindowDisplayMode.Borderless,
        28 => _displays.Length > 1,
        26 => _maxAnisotropy > 0,
        _ => true,
    };

    private FrontendAction? AdjustDisplay(int id, int direction)
    {
        if (id == 28)
        {
            var index = Array.FindIndex(_displays, display => display.Index == SelectedDisplay);
            var next = _displays[Math.Clamp(index + direction, 0, _displays.Length - 1)];
            if (next.Index == SelectedDisplay) { return null; }
            SelectedDisplay = next.Index; _videoModes = SortVideoModes(next.Modes);
            if (!_videoModes.Contains(SelectedVideoMode)) { SelectedVideoMode = next.DesktopMode; }
        }
        else
        {
            var next = (WindowDisplayMode)Math.Clamp((int)SelectedDisplayMode + direction, 0, 2);
            if (next == SelectedDisplayMode) { return null; }
            SelectedDisplayMode = next;
        }
        RefreshOptions(); _sounds.Enqueue("menu_select");
        return new FrontendAction("videomode");
    }
}
