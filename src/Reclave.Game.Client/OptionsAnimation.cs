using System.Numerics;
using Reclave.Engine.Client;

namespace Reclave.Game.Client;

/// <summary>GW10042F30: OPTIONS состояния2→3 (intro) и4→5 (outro).</summary>
public sealed class OptionsAnimation
{
    private int _version;
    private Vector4 _focusBounds;
    private Vector4? _categoryBounds;
    private IReadOnlyList<Vector4> _sliders = [];
    private int _arrowRow = -1;
    public MenuVideo Background { get; private set; } = new("*VIDEO_GUI_Options_01A", 0, Sound: true);
    public bool Ready { get; private set; }
    public bool Exiting { get; private set; }
    public string Target { get; private set; } = "";
    public MenuVideo? FocusVideo { get; private set; }
    public MenuVideo? CategoryVideo { get; private set; }
    public MenuVideo? SliderVideo { get; private set; }
    public MenuVideo? LeftArrow { get; private set; }
    public MenuVideo? RightArrow { get; private set; }
    public IReadOnlyList<MenuVideo> Videos
    {
        get
        {
            var videos = new List<MenuVideo> { Background };
            foreach (var video in new MenuVideo?[] { FocusVideo, CategoryVideo, SliderVideo, LeftArrow, RightArrow })
            { if (video is { } present) { videos.Add(present); } }
            return videos;
        }
    }

    public void Values(IReadOnlyList<Vector4> sliders, int arrowRow)
    {
        _sliders = Ready && !Exiting ? sliders : [];
        if (_sliders.Count == 0) { SliderVideo = null; }
        else if (SliderVideo is null) { SliderVideo = new MenuVideo("*VIDEO_GUI_Options_M", ++_version); }
        if (!Ready || Exiting || arrowRow < 0)
        { _arrowRow = -1; LeftArrow = null; RightArrow = null; }
        else if (arrowRow != _arrowRow)
        {
            _arrowRow = arrowRow;
            LeftArrow = new MenuVideo($"*VIDEO_GUI_Options_A{arrowRow + 1}A", ++_version);
            RightArrow = new MenuVideo($"*VIDEO_GUI_Options_A{arrowRow + 1}B", ++_version);
        }
    }

    public void Focus(Vector4 bounds, bool category, bool visible, Vector4? selectedCategory)
    {
        _focusBounds = bounds; _categoryBounds = selectedCategory;
        var surface = Ready && !Exiting && visible ? category ? "*VIDEO_GUI_OptFocus_1B" : "*VIDEO_GUI_OptFocus_2" : null;
        if (surface is null) { FocusVideo = null; }
        else if (FocusVideo?.Surface != surface) { FocusVideo = new MenuVideo(surface, ++_version); }
        if (!Ready || Exiting || selectedCategory is null) { CategoryVideo = null; }
        else if (CategoryVideo is null) { CategoryVideo = new MenuVideo("*VIDEO_GUI_OptFocus_1A", ++_version); }
    }

    public bool BeginExit(string target)
    {
        if (!Ready || Exiting) { return false; }
        Target = target; Ready = false; Exiting = true;
        FocusVideo = null; CategoryVideo = null;
        Values([], -1);
        Background = new MenuVideo("*VIDEO_GUI_Options_01B", ++_version, Sound: true);
        return true;
    }

    public bool Complete(MenuVideo video)
    {
        if (video != Background) { return false; }
        if (Exiting) { return true; }
        Ready = true; return false;
    }

    public void Render(IOverlaySink sink, float time, double lastInput)
    {
        sink.Rectangle(new Vector4(0, 0, 640, 480), 0xFF000000);
        var frame = sink.SurfaceSize(Background.Surface);
        sink.Image(Background.Surface, new Vector4(0, 0, 640, 480), 0xFF7F7F7F,
            new Vector4(0, 0, frame.X, Math.Min(480, frame.Y)));
        if (!Ready) { return; }
        // 10042F30: стрелки рисуются до маркеров. Маркер на концах шкалы (X448/550)
        // заходит на стрелки (X440/560) и должен оставаться поверх них.
        if (LeftArrow is { } left && RightArrow is { } right)
        {
            var y = ValueY(_arrowRow);
            sink.Image(left.Surface, new Vector4(440, y, 32, 32), 0xFF7F7F7F);
            sink.Image(right.Surface, new Vector4(560, y, 32, 32), 0xFF7F7F7F);
        }
        if (SliderVideo is { } marker)
        { foreach (var slider in _sliders) { sink.Image(marker.Surface, slider, 0xFF7F7F7F); } }
        // GW1003DB40: выбранная категория остаётся подсвеченной во время изменения значений.
        if (CategoryVideo is { } selected && _categoryBounds is { } category)
        { sink.Image(selected.Surface, new Vector4(category.X - 8, category.Y - 8, 264, 72), 0xFF7F7F7F, new Vector4(0, 0, 264, 72)); }
        if (FocusVideo is { } focus)
        {
            // GW1003D950: локальные края (x0,y0,x1,y1) — категория (-8,-9,256,64), значение (-14,-8,256,64);
            // X — значение по [esp+10h], Y — ebp (порядок аргументов +5Ch/+70h, как у стрелок 440,y).
            // Общая фаза от последнего ввода.
            var isCategory = focus.Surface.EndsWith("1B", StringComparison.Ordinal);
            var x = isCategory ? -8 : -14; var y = isCategory ? -9 : -8;
            var width = Math.Max(256, _focusBounds.Z) - x; var height = 64 - y;
            var alpha = (uint)Math.Clamp((int)(Math.Sin((time - lastInput) * 5 + 1.57) * 64 + 128), 0, 255);
            sink.AdditiveImage(focus.Surface, new Vector4(_focusBounds.X + x, _focusBounds.Y + y, width, height),
                alpha << 24 | 0xFFFFFF, new Vector4(0, 0, width, height));
        }
    }

    /// <summary>GW1003D2F0: Y для шести строк значений, не индекс категории.</summary>
    public static int ValueY(int row) => row switch
    { 0 => 82, 1 => 135, 2 => 190, 3 => 244, 4 => 300, 5 => 353, _ => throw new ArgumentOutOfRangeException(nameof(row)) };
}
