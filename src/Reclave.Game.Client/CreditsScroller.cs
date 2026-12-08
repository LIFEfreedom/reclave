using System.Globalization;
using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Formats.Fonts;

namespace Reclave.Game.Client;

/// <summary>Часы P3MenuScroller: ожидания, скорость 480/SCROLL_TIME, видео и скрипты перехода.</summary>
public sealed class CreditsScroller
{
    private readonly RegistryNode _data;
    private readonly IReadOnlyList<string> _lines;
    private readonly float[] _lineOffsets;
    private readonly Vector2[] _shadow;
    private readonly double _before, _after, _scroll, _body, _fade;
    private double _started = -1, _videoEnded = -1;
    public double Seconds { get; private set; }
    public string Movie => _data.GetValue("SCROLL_BG_IS_BINK") == "1" ? _data.GetValue("SCROLL_BG_NAME") ?? "" : "";
    public string Music { get; }
    public bool PlayMovie => Seconds >= _before;
    public bool AllowSkip => _data.GetValue("SCROLL_ALLOW_SKIP") != "0";
    public string CancelScript => _data.GetValue("SCROLL_CANCEL_SCRIPT") ?? "";
    public string ExitScript => _data.GetValue("SCROLL_EXIT_SCRIPT") ?? "";
    public float TextY => (float)(480 - Math.Max(0, Seconds - _before) * 480 / _scroll);

    public CreditsScroller(RegistryNode data, IReadOnlyList<string> lines)
    {
        _data = data; _lines = lines;
        _before = Number("SCROLL_TIME_WAIT_BEFORE", 1); _after = Number("SCROLL_TIME_WAIT_AFTER", 1);
        _scroll = Math.Max(0.01, Number("SCROLL_TIME", 8)); _fade = Number("SCROLL_FADE_TIME", 1);
        _lineOffsets = new float[lines.Count + 1];
        var size = (float)Number("SCROLL_FONT_SIZE", 26);
        var spacing = (float)Number("SCROLL_SPACING", 0);
        for (var i = 0; i < lines.Count; i++) { _lineOffsets[i + 1] = _lineOffsets[i] + FontLayout.FormattedHeight(lines[i], size) + spacing; }
        _body = _scroll * (1 + _lineOffsets[^1] / 480);
        _shadow = ShadowOffsets(data.GetValue("SCROLL_TEXT_SHADOW"), (float)Number("SCROLL_TEXT_SHADOW_THICKNESS", 1));
        var start = (data.GetValue("SCROLL_START_SCRIPT") ?? "").Split(';', StringSplitOptions.TrimEntries);
        Music = start.FirstOrDefault(s => s.StartsWith("stream_play ", StringComparison.OrdinalIgnoreCase)) is { } play
            ? play[12..].Split(',')[0].Trim().Trim('"') : "";
    }

    public bool Update(double now, bool movieComplete)
    {
        if (_started < 0) { _started = now; }
        Seconds = Math.Max(0, now - _started);
        if (Movie.Length == 0) { return Seconds >= _before + _body + _after; }
        // SCROLL_TIME=1 у Bink означает начальный интервал; оригинал продлевает его до EOF.
        if (movieComplete && PlayMovie && _videoEnded < 0) { _videoEnded = Seconds; }
        return _videoEnded >= 0 && Seconds >= _videoEnded + _after;
    }

    public void Render(IOverlaySink sink, float borderY)
    {
        sink.Rectangle(new Vector4(0, 0, 640, 480), 0xFF000000);
        var bg = _data.GetValue("SCROLL_BG_NAME") ?? "";
        var color = Color("SCROLL_BG_COLOR", 0xFF808080);
        var opacity = _fade > 0 ? Math.Clamp((Seconds - _before + _fade) / _fade, 0, 1) : 1;
        var end = Movie.Length == 0 ? _before + _body : _videoEnded;
        if (end >= 0 && _fade > 0) { opacity *= Math.Clamp(1 - (Seconds - end) / _fade, 0, 1); }
        color = WithAlpha(color, opacity);
        if (Movie.Length > 0)
        {
            var size = sink.SurfaceSize("*VIDEO_" + bg);
            sink.Surface("*VIDEO_" + bg, VideoLayout.Fit((int)size.X, (int)size.Y, (int)(480 * sink.AspectRatio), 480, borderY), color, 0);
        }
        else if (bg.Length > 0 && BackgroundRegion() is var (target, source)) { sink.Image(bg, target, color, source); }
        // GW1004F180 знает только SCROLL_FONT_NAME; *SCROLL_FONT "SYSTEM" окон CREDITS_PC_STARBREEZE_*
        // игнорируется, и они идут Clairvaux, как в оригинале (решение пользователя 2026-11-29).
        var font = _data.GetValue("SCROLL_FONT_NAME") ?? "Clairvaux";
        if (font == "SYSTEM") { font = "Minifont2"; }
        var sizeText = (float)Number("SCROLL_FONT_SIZE", 26);
        var textColor = WithAlpha(Color("SCROLL_FONT_COLOR", 0xFFFFFFFF), opacity);
        var shadowColor = WithAlpha(0xFF000000, opacity);
        var centered = _data.GetValue("SCROLL_FONT_ALIGNMENT") == "CENTER";
        var x = (float)Number("SCROLL_OFFSET", 5);
        for (var i = 0; i < _lines.Count; i++)
        {
            var y = TextY + _lineOffsets[i];
            if (y + _lineOffsets[i + 1] - _lineOffsets[i] <= 0 || y >= 480 || _lines[i].Length == 0) { continue; }
            // GW1004FB70: сначала чёрные копии по флагам SCROLL_TEXT_SHADOW со сдвигом на толщину, затем строка;
            // общего контура у скроллера нет.
            foreach (var offset in _shadow)
            { sink.Text(font, _lines[i], new Vector2(x, y) + offset, sizeText, shadowColor, 640, centered, outline: false); }
            sink.Text(font, _lines[i], new Vector2(x, y), sizeText, textColor, 640, centered, outline: false);
        }
    }

    /// <summary>
    /// GW1004F180: UP присваивает 1 (сбрасывая названные раньше), остальные направления добавляют биты
    /// UPRIGHT 2, RIGHT 4, DOWNRIGHT 8, DOWN 0x10, DOWNLEFT 0x20, LEFT 0x40, UPLEFT 0x80; ALL — 255.
    /// 1004FB70 рисует их в этом порядке на SCROLL_TEXT_SHADOW_THICKNESS (по умолчанию 1).
    /// </summary>
    private static Vector2[] ShadowOffsets(string? directions, float thickness)
    {
        var flags = 0;
        foreach (var token in (directions ?? "").Split(',', StringSplitOptions.TrimEntries))
        {
            switch (token.ToUpperInvariant())
            {
                case "UP": flags = 1; break;
                case "UPRIGHT": flags |= 2; break;
                case "RIGHT": flags |= 4; break;
                case "DOWNRIGHT": flags |= 8; break;
                case "DOWN": flags |= 0x10; break;
                case "DOWNLEFT": flags |= 0x20; break;
                case "LEFT": flags |= 0x40; break;
                case "UPLEFT": flags |= 0x80; break;
                case "ALL": flags = 0xFF; break;
            }
        }
        Vector2[] directionsByBit = [new(0, -1), new(1, -1), new(1, 0), new(1, 1), new(0, 1), new(-1, 1), new(-1, 0), new(-1, -1)];
        return Enumerable.Range(0, 8).Where(bit => (flags & (1 << bit)) != 0).Select(bit => directionsByBit[bit] * thickness).ToArray();
    }

    /// <summary>
    /// GW10050D60: текстура заливает окно 640×480 под экранным SCROLL_BG_CLIP (по умолчанию 0,0,640,480);
    /// +92 ставит её начало в SCROLL_BG_ORIGO, +96 задаёт SCROLL_BG_SCALE как тексели на пиксель.
    /// Так 512×384 GUI_EndCredsSbz со scale 0.8 занимает весь экран.
    /// </summary>
    private (Vector4 Target, Vector4 Source)? BackgroundRegion()
    {
        var clip = Numbers("SCROLL_BG_CLIP", 4) is { } c ? c : [0, 0, 640, 480];
        var origo = Numbers("SCROLL_BG_ORIGO", 2) is { } o ? o : [0, 0];
        var sx = Number("SCROLL_BG_SCALE_X", 1); var sy = Number("SCROLL_BG_SCALE_Y", 1);
        var x0 = Math.Max(0, Math.Min(clip[0], clip[2])); var y0 = Math.Max(0, Math.Min(clip[1], clip[3]));
        var x1 = Math.Min(640, Math.Max(clip[0], clip[2])); var y1 = Math.Min(480, Math.Max(clip[1], clip[3]));
        if (x1 <= x0 || y1 <= y0 || sx <= 0 || sy <= 0) { return null; }
        return (new Vector4((float)x0, (float)y0, (float)(x1 - x0), (float)(y1 - y0)),
            new Vector4((float)((x0 - origo[0]) * sx), (float)((y0 - origo[1]) * sy), (float)((x1 - x0) * sx), (float)((y1 - y0) * sy)));
    }

    private double[]? Numbers(string key, int count)
    {
        var parts = (_data.GetValue(key) ?? "").Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != count) { return null; }
        var values = new double[count];
        for (var i = 0; i < count; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) || !double.IsFinite(values[i])) { return null; }
        }
        return values;
    }

    private double Number(string key, double fallback) => double.TryParse(_data.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
        && double.IsFinite(n) && n >= 0 ? n : fallback;
    private uint Color(string key, uint fallback) => uint.TryParse((_data.GetValue(key) ?? "").Replace("0x", "", StringComparison.OrdinalIgnoreCase),
        NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var color) ? color : fallback;
    private static uint WithAlpha(uint color, double opacity) => (color & 0xFFFFFF) | ((uint)((color >> 24) * opacity) << 24);
}
