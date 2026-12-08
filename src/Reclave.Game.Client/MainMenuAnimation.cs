using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Game.Client;

/// <summary>Ролик меню по имени поверхности; новая версия перезапускает его, SeekEnd начинает с последнего кадра.</summary>
public readonly record struct MenuVideo(string Surface, int Version, bool Loop = false, bool Sound = false, bool SeekEnd = false);

/// <summary>GW10039350/100379F0: фон до последнего кадра, A при фокусе, C при уходе, пульс G и E перед действием.</summary>
public sealed class MainMenuAnimation
{
    private sealed record Icon(RegistryNode Data, MenuVideo Video, bool Leaving, double GlowStarted = -1, MenuVideo? Held = null);
    private readonly Dictionary<string, Icon> _icons = [];
    private RegistryNode? _focus;
    private int _version;
    private GuiAction? _pending;
    private double _skipStarted = -1;
    public MenuVideo Background { get; private set; } = new("*VIDEO_Gui_MainA01", 0, Sound: true);
    public bool Ready { get; private set; }
    public bool Exiting => _pending is not null;
    public float VideoVolume(double now) => _skipStarted < 0 ? 1 : (float)(1 - Math.Clamp((now - _skipStarted) * 2.5, 0, 1));

    public void SkipContinue(double now)
    {
        if (_pending?.Id.Equals("Continue", StringComparison.OrdinalIgnoreCase) == true && _skipStarted < 0)
        { _skipStarted = now; }
    }

    public GuiAction? Update(double now)
    {
        if (_skipStarted < 0 || now - _skipStarted <= 0.4) { return null; }
        _skipStarted = -1; Ready = true;
        var action = _pending; _pending = null; return action;
    }
    public IReadOnlyList<MenuVideo> Videos => [Background, .. _icons.Values.SelectMany(i => i.Held is { } held ? new[] { held, i.Video } : [i.Video])];

    public void Focus(RegistryNode? button)
    {
        if (!Ready || Exiting || ReferenceEquals(button, _focus)) { return; }
        if (_focus is { } previous && previous.GetValue("ICON_SURFACE") is { } oldSurface)
        { _icons[oldSurface] = new Icon(previous, new MenuVideo(oldSurface + "C", ++_version), true); }
        _focus = button;
        if (button?.GetValue("ICON_SURFACE") is { } surface)
        { _icons[surface] = new Icon(button, new MenuVideo(surface, ++_version), false); }
    }

    public bool BeginExit(GuiAction action, RegistryNode button)
    {
        if (!Ready || Exiting || button.GetValue("OUTRO") is not { Length: > 0 } outro) { return false; }
        _pending = action; Ready = false; _icons.Clear();
        Background = new MenuVideo(outro, ++_version, Sound: true);
        return true;
    }

    public GuiAction? Complete(MenuVideo video, double now)
    {
        if (video.Loop) { return null; }
        if (video == Background)
        {
            if (_skipStarted >= 0) { return null; }
            Ready = true;
            var result = _pending; _pending = null;
            return result;
        }
        foreach (var (surface, icon) in _icons.ToArray())
        {
            if (video != icon.Video) { continue; }
            if (icon.Leaving) { _icons.Remove(surface); }
            else { _icons[surface] = icon with { Video = new MenuVideo(surface + "G", ++_version, Loop: true), GlowStarted = now, Held = icon.Video }; }
        }
        return null;
    }

    /// <summary>
    /// Кнопка «Мультиплеер» — своя у ремейка, вне стиля оригинала: справа от «Выхода» (351..479)
    /// на его высоте (316..444). Её нет в дереве окна, поэтому клавиатура её не выбирает — только мышь.
    /// </summary>
    public static readonly Vector4 MultiplayerBounds = new(492, 352, 136, 56);

    /// <summary>Курсор над кнопкой «Мультиплеер».</summary>
    public bool MultiplayerHover { get; set; }

    public static bool HitsMultiplayer(Vector2 point) => point.X >= MultiplayerBounds.X && point.Y >= MultiplayerBounds.Y
        && point.X < MultiplayerBounds.X + MultiplayerBounds.Z && point.Y < MultiplayerBounds.Y + MultiplayerBounds.W;

    private void RenderMultiplayer(IOverlaySink sink, TextLocalization text)
    {
        var bounds = MultiplayerBounds;
        var border = MultiplayerHover ? 0xFFF5D7BEu : 0xFF6E7896u;
        sink.Rectangle(bounds, MultiplayerHover ? 0xC0302418u : 0xA0101014u);
        sink.Rectangle(new Vector4(bounds.X, bounds.Y, bounds.Z, 1), border);
        sink.Rectangle(new Vector4(bounds.X, bounds.Y + bounds.W - 1, bounds.Z, 1), border);
        sink.Rectangle(new Vector4(bounds.X, bounds.Y, 1, bounds.W), border);
        sink.Rectangle(new Vector4(bounds.X + bounds.Z - 1, bounds.Y, 1, bounds.W), border);
        var center = bounds.X + bounds.Z / 2;
        sink.Text("Clairvaux", text.Format("§LREMAKE_MULTIPLAYER"), new Vector2(center, bounds.Y + 9), 18,
            MultiplayerHover ? 0xFFF5D7BEu : 0xFFB4C8FAu, bounds.Z - 4);
        sink.Text("Clairvaux", text.Format("§LREMAKE_ONLYMOUSE"), new Vector2(center, bounds.Y + 34), 12, 0xFF9098A8u, bounds.Z - 4);
    }

    public void Render(IOverlaySink sink, TextLocalization text, float time)
    {
        sink.Rectangle(new Vector4(0, 0, 640, 480), 0xFF000000);
        var frame = sink.SurfaceSize(Background.Surface);
        sink.Image(Background.Surface, new Vector4(0, 0, 640, 480), 0xFF7F7F7F,
            new Vector4(0, 0, frame.X, Math.Min(480, frame.Y)));
        foreach (var icon in _icons.Values)
        {
            var values = icon.Data.GetValue("RGN")!.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            var bounds = new Vector4(values[0], values[1], values[2], values[3]);
            if (icon.Held is { } held) { sink.Surface(held.Surface, bounds, 0xFF808080, time); }
            if (icon.GlowStarted < 0) { sink.Surface(icon.Video.Surface, bounds, 0xFF808080, time); }
            else
            {
                var glow = (uint)Math.Clamp((Math.Sin((time - icon.GlowStarted) * 5 + 4.71) + 1) * 128, 0, 255);
                // GW100379F0/10022440: обрезка(10,10,width,height), UV остаются привязаны к началу кнопки.
                var source = new Vector4(10, 10, bounds.Z - 10, bounds.W - 10);
                bounds += new Vector4(10, 10, -10, -10);
                sink.AdditiveImage(icon.Video.Surface, bounds, 0xFF000000 | glow * 0x010101, source);
            }
        }
        if (Ready) { RenderMultiplayer(sink, text); }
        if (Ready && _focus?.GetValue("DESCRIPTION") is { } description)
        { sink.Text("Clairvaux", text.Format(description), new Vector2(320, 293), 22, 0xFFFFFFFF); }
        if (_skipStarted >= 0)
        { sink.Rectangle(new Vector4(0, 0, 640, 480), (uint)((1 - VideoVolume(time)) * 255) << 24); }
    }
}
