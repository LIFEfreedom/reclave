using Microsoft.Xna.Framework.Input;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Game;
using Reclave.Game.Client;

namespace Reclave.Desktop;

/// <summary>
/// The arena's window selectclass (decisions.md 44): the server opens it on entering by the client's
/// WINDOW, the pause menu's «Change hero» opens it again; the choice goes to the server as
/// <c>loadout</c>. The window takes the input and covers the game while it is open.
/// </summary>
internal sealed partial class DesktopGame
{
    private ArenaLoadoutWindow? _arena;
    private bool _arenaRead, _arenaAsked;
    private double _routeAttackUntil;

    private ArenaLoadoutWindow? ArenaWindow()
    {
        if (_arenaRead || _client?.Files is not { } files) { return _arena; }
        _arenaRead = true;
        try
        {
            if (files.FindFile(@"Registry\Campaign.xrg") is { } path)
            { _arena = new ArenaLoadoutWindow(new ArenaLoadouts(CampaignDefinition.Load(path), files.Templates, files.RpgTemplates), TextLocalization.Load(files)); }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        { Console.WriteLine("Выбор героя арены недоступен: " + e.Message); }
        return _arena;
    }

    /// <summary>The server's WINDOW opens the window once per asking; its finished choice goes to the server.</summary>
    private void UpdateArena(ClientWorld client, ServerSession session)
    {
        var asked = ArenaLoadouts.Window.Equals(client.Registry.Get(ClientRegistry.Main, "WINDOW"), StringComparison.OrdinalIgnoreCase);
        if (asked && !_arenaAsked && ArenaWindow() is { } window)
        {
            window.Open(entering: true);
            Console.WriteLine("Арена: выбор стороны и героя.");
        }
        _arenaAsked = asked;
        _menuRoute?.UpdateArena(_arena, _now);
        if (_arena?.TakeCommand() is { } command)
        {
            session.GameCommand(command);
            Console.WriteLine("Арена: " + command + ".");
        }
        _frontend!.ArenaLoadout = _options.Model is null && _arena?.Visible != true
            && client.Registry.Channel(ClientRegistry.Scoreboard).Find("MATCH") is not null && ArenaWindow() is not null;
    }

    /// <summary>«Change hero» of the pause menu: the choice comes into force at the next respawn.</summary>
    private void OpenArenaLoadout()
    {
        if (_client is not null && ArenaWindow() is { Visible: false } window) { window.Open(entering: false); }
    }

    private void ArenaInput(KeyboardState keys, MouseState mouse)
    {
        var window = _arena!;
        Release();
        if (!IsActive) { return; }
        var point = new System.Numerics.Vector2(mouse.X * 640f / GraphicsDevice.Viewport.Width, mouse.Y * 480f / GraphicsDevice.Viewport.Height);
        if (mouse.X != _previousMouse.X || mouse.Y != _previousMouse.Y) { window.Hover(point); }
        if (mouse.LeftButton != _previousMouse.LeftButton) { window.Pointer(point, mouse.LeftButton == ButtonState.Pressed); }
        if (mouse.ScrollWheelValue != _previousMouse.ScrollWheelValue) { window.Move(mouse.ScrollWheelValue > _previousMouse.ScrollWheelValue ? -1 : 1); }
        if (Pressed(keys, Keys.Up)) { window.Move(-1); }
        if (Pressed(keys, Keys.Down)) { window.Move(1); }
        if (Pressed(keys, Keys.Left)) { window.Horizontal(-1); }
        if (Pressed(keys, Keys.Right)) { window.Horizontal(1); }
        if (Pressed(keys, Keys.Enter)) { window.Confirm(); }
    }
}
