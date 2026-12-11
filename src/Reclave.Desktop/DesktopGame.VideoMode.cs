using System.Globalization;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Reclave.Game.Client;
using Reclave.Engine;

namespace Reclave.Desktop;

internal sealed partial class DesktopGame
{
    private readonly record struct VideoState(int Width, int Height, bool FullScreen, bool HardwareModeSwitch,
        Point Position, int Display, DisplayModes.SdlMode Mode, Point WindowedSize);
    private VideoState? _videoRollback;
    private long _videoConfirmationStarted;
    private bool _savedVideoModeApplied;
    private Point _windowedSize = new(1280, 720);
    private GraphicsDeviceManager GraphicsManager => (GraphicsDeviceManager)Services.GetService(typeof(IGraphicsDeviceManager))!;

    private void ApplyVideoMode()
    {
        if (_videoRollback is not null) { return; }
        CaptureVideoState();
        try
        {
            SetDeviceVideoMode(_frontend!.SelectedVideoMode, _frontend.SelectedDisplay, _frontend.SelectedDisplayMode);
            _videoConfirmationStarted = Stopwatch.GetTimestamp();
            _frontend.BeginVideoModeConfirmation(_now);
        }
        catch (Exception e)
        {
            RestoreVideoMode(); _frontend!.RejectVideoMode();
            _frontend.Error = _frontend.Format("§LREMAKE_VIDEOMODEFAILED", _frontend.Reason(e));
            Console.WriteLine("Видеорежим не применён: " + e.Message);
        }
    }

    private void CaptureVideoState()
    {
        var manager = GraphicsManager;
        var buffer = GraphicsDevice.PresentationParameters;
        _videoRollback = new(buffer.BackBufferWidth, buffer.BackBufferHeight, manager.IsFullScreen,
            manager.HardwareModeSwitch, Window.Position, DisplayModes.DisplayIndex(Window.Handle),
            DisplayModes.WindowMode(Window.Handle), _windowedSize);
    }

    /// <summary>
    /// Размер backbuffer: у эксклюзивного режима свой, без рамки — весь экран, а оконный от выбранного
    /// режима не зависит и лишь помещается между панелями рабочего стола.
    /// </summary>
    internal static Point VideoSize(VideoMode mode, WindowDisplayMode output, Point windowed, DisplayModes.SdlBounds bounds) => output switch
    {
        WindowDisplayMode.Windowed => new(Math.Min(windowed.X, Math.Max(1, bounds.Width - 32)), Math.Min(windowed.Y, Math.Max(1, bounds.Height - 64))),
        WindowDisplayMode.Borderless => new(bounds.Width, bounds.Height),
        _ => new(mode.Width, mode.Height),
    };

    /// <summary>Сохранённый режим, если он есть у дисплея; иначе режим рабочего стола.</summary>
    internal static VideoMode SavedMode(string? setting, VideoDisplay display)
    {
        if (setting is null) { return display.DesktopMode; }
        var values = setting.Split(' ').Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray();
        var saved = new VideoMode(values[0], values[1], values[3]);
        if (display.Modes.Contains(saved)) { return saved; }
        Console.WriteLine("Сохранённый видеорежим недоступен: " + setting);
        return display.DesktopMode;
    }

    private void SetDeviceVideoMode(VideoMode mode, int display, WindowDisplayMode output)
    {
        var manager = GraphicsManager;
        if (!manager.IsFullScreen) { _windowedSize = new Point(Window.ClientBounds.Width, Window.ClientBounds.Height); }
        if (manager.IsFullScreen) { manager.IsFullScreen = false; manager.ApplyChanges(); }
        var bounds = DisplayModes.Bounds(display, usable: output == WindowDisplayMode.Windowed);
        var (width, height) = VideoSize(mode, output, _windowedSize, bounds);
        manager.PreferredBackBufferWidth = width; manager.PreferredBackBufferHeight = height; manager.ApplyChanges();
        Window.Position = new Point(bounds.X + (bounds.Width - width) / 2, bounds.Y + (bounds.Height - height) / 2);
        if (output == WindowDisplayMode.Fullscreen) { DisplayModes.Select(Window.Handle, mode); }
        manager.HardwareModeSwitch = output == WindowDisplayMode.Fullscreen;
        manager.IsFullScreen = output != WindowDisplayMode.Windowed; manager.ApplyChanges();
        if (DisplayModes.DisplayIndex(Window.Handle) != display
            || GraphicsDevice.PresentationParameters.BackBufferWidth != width
            || GraphicsDevice.PresentationParameters.BackBufferHeight != height)
        { throw new InvalidOperationException("Устройство не приняло выбранный дисплей или размер backbuffer."); }
        if (output == WindowDisplayMode.Fullscreen)
        {
            DisplayModes.Read(Window.Handle, out var actual);
            if (actual != mode) { throw new InvalidOperationException($"Дисплей не принял {mode.Width}x{mode.Height}@{mode.RefreshRate}."); }
        }
        Console.WriteLine($"Видеорежим применён: display={display + 1}, {output}, backbuffer {width}x{height}.");
    }

    // Откат идёт и после ошибки, и при закрытии игры: его собственный отказ не должен ни уронить меню,
    // ни пропустить прощание с сетью и остановку звука (ReviewV12 C12-2).
    private void RestoreVideoMode()
    {
        if (_videoRollback is not { } previous) { return; }
        try { RestoreVideoMode(previous); }
        catch (Exception e)
        {
            _videoRollback = null;
            if (_frontend is { } frontend) { frontend.Error = frontend.Format("§LREMAKE_VIDEOMODEFAILED", frontend.Reason(e)); }
            Console.WriteLine("Видеорежим не восстановлен: " + e.Message);
        }
    }

    private void RestoreVideoMode(in VideoState previous)
    {
        var manager = GraphicsManager;
        manager.IsFullScreen = false; manager.ApplyChanges();
        var bounds = DisplayModes.Bounds(previous.Display);
        Window.Position = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        DisplayModes.Restore(Window.Handle, previous.Mode);
        manager.PreferredBackBufferWidth = previous.Width; manager.PreferredBackBufferHeight = previous.Height;
        manager.HardwareModeSwitch = previous.HardwareModeSwitch; manager.IsFullScreen = previous.FullScreen;
        // Position устанавливаем до fullscreen: в MonoGame его getter в fullscreen возвращает(0,0).
        Window.Position = previous.FullScreen
            ? new Point(bounds.X + (bounds.Width - previous.Width) / 2, bounds.Y + (bounds.Height - previous.Height) / 2)
            : previous.Position;
        manager.ApplyChanges();
        if (!previous.FullScreen) { Window.Position = previous.Position; }
        _windowedSize = previous.WindowedSize;
        _videoRollback = null;
        Console.WriteLine($"Видеорежим восстановлен: окно {previous.Width}x{previous.Height}; fullscreen={previous.FullScreen}.");
    }

    private void KeepVideoMode()
    {
        var mode = _frontend!.SelectedVideoMode;
        _preferences.SetVideoMode(mode.Width, mode.Height, mode.RefreshRate);
        _preferences.SetDisplay(_frontend.SelectedDisplay, _frontend.SelectedDisplayMode);
        _videoRollback = null;
        _preferences.Save(_preferencesPath);
        Console.WriteLine("Видеорежим подтверждён и сохранён: " + _preferences.VideoMode);
    }

    private void ApplySavedVideoMode()
    {
        var displays = DisplayModes.Displays();
        var display = displays.FirstOrDefault(value => value.Index == _preferences.DisplayIndex)
            ?? displays.First(value => value.Index == DisplayModes.DisplayIndex(Window.Handle));
        var output = _preferences.DisplayMode ?? (_preferences.VideoMode is null ? WindowDisplayMode.Windowed : WindowDisplayMode.Fullscreen);
        var mode = SavedMode(_preferences.VideoMode, display);
        if (_preferences.VideoMode is null && _preferences.DisplayMode is null && _preferences.DisplayIndex is null) { return; }
        CaptureVideoState();
        try { SetDeviceVideoMode(mode, display.Index, output); }
        catch (Exception e)
        {
            RestoreVideoMode(); _frontend!.Error = _frontend.Format("§LREMAKE_SAVEDVIDEOMODEFAILED", _frontend.Reason(e));
            Console.WriteLine("Сохранённый видеорежим не применён: " + e.Message); return;
        }
        _videoRollback = null;
        _frontend!.SetDisplays(displays, display.Index, output);
        _frontend.SetVideoModes(display.Modes, mode, GraphicsMeasurement.MaximumAnisotropy());
    }
}
