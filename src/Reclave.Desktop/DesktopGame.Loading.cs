using System.Diagnostics;
using Microsoft.Xna.Framework;

namespace Reclave.Desktop;

internal sealed partial class DesktopGame
{
    private readonly Stopwatch _loadingClock = Stopwatch.StartNew();
    private double _loadingFrameAt = -1;

    private bool DrawLoadingScreen()
    {
        if (_campaignWindow is null || _client is null || _session is null) { return false; }
        _campaignWindow.Synchronize(_client.Registry, _session.ClientId, CampaignWorldReady(), _client.WorldNumber);
        if (_campaignWindow.Phase is not (9 or 12)) { return false; }
        GraphicsDevice.Clear(Color.Black);
        _renderer!.Overlay.Begin();
        _campaignWindow.Render(_client.Registry, _renderer.Overlay, (float)_loadingClock.Elapsed.TotalSeconds);
        return true;
    }

    // Precache выполняется на потоке GraphicsDevice: обновляем только GUI между загрузками ресурсов.
    private void PresentLoadingScreen()
    {
        var now = _loadingClock.Elapsed.TotalSeconds;
        if (now - _loadingFrameAt < 1.0 / 30) { return; }
        _loadingFrameAt = now;
        var corrected = _displayColor!.Begin(_preferences.DeviceBrightness, _preferences.Overbright);
        bool drawn;
        try { drawn = DrawLoadingScreen(); }
        finally { if (corrected) { _displayColor.End(); } }
        if (drawn)
        {
            GraphicsDevice.Present();
            if (_options.Screenshot is not null)
            { Console.WriteLine($"Загрузка GUI: фаза {_campaignWindow!.Phase}; время {_loadingClock.Elapsed.TotalSeconds:F3}."); }
        }
    }
}
