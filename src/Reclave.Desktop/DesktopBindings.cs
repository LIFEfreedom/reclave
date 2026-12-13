using Microsoft.Xna.Framework.Input;
using Reclave.Engine;
using Reclave.Engine.Client;

namespace Reclave.Desktop;

/// <summary>Настраиваемые PC-действия; удержание и фронт нажатия используют одни назначения.</summary>
internal static class DesktopBindings
{
    public static bool CanBind(string token)
    {
        if (token.Length == 0 || !char.IsAsciiLetter(token[0])) { return false; }
        if (token is "MOUSE1" or "MOUSE2" or "MOUSE3" or "MOUSE4" or "MOUSEWHEELUP" or "MOUSEWHEELDOWN") { return true; }
        return Key(token) is { } key && key is not (Keys.None or Keys.Escape or Keys.Enter or Keys.Up or Keys.Down or Keys.Left or Keys.Right
            or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown or Keys.Insert or Keys.RightControl or Keys.RightAlt
            or Keys.LeftWindows or Keys.RightWindows or Keys.Apps or Keys.PrintScreen or Keys.Pause);
    }

    public static string? Capture(KeyboardState keys, KeyboardState previousKeys, MouseState mouse, MouseState previousMouse)
    {
        foreach (var key in keys.GetPressedKeys())
        {
            var token = key.ToString().ToUpperInvariant();
            if (!previousKeys.IsKeyDown(key) && CanBind(token)) { return token; }
        }
        if (mouse.LeftButton == ButtonState.Pressed && previousMouse.LeftButton == ButtonState.Released) { return "MOUSE1"; }
        if (mouse.RightButton == ButtonState.Pressed && previousMouse.RightButton == ButtonState.Released) { return "MOUSE2"; }
        if (mouse.MiddleButton == ButtonState.Pressed && previousMouse.MiddleButton == ButtonState.Released) { return "MOUSE3"; }
        if (mouse.XButton1 == ButtonState.Pressed && previousMouse.XButton1 == ButtonState.Released) { return "MOUSE4"; }
        return mouse.ScrollWheelValue > previousMouse.ScrollWheelValue ? "MOUSEWHEELUP"
            : mouse.ScrollWheelValue < previousMouse.ScrollWheelValue ? "MOUSEWHEELDOWN" : null;
    }

    /// <returns>Фронт команды переключения камеры; сама камера принадлежит клиенту хоста.</returns>
    public static bool Update(PlayerPreferences preferences, ControlInput input, KeyboardState keys, KeyboardState previousKeys,
        MouseState mouse, MouseState previousMouse, double now, GamePadState pad = default, GamePadState previousPad = default)
    {
        bool Held(string action, bool previous = false) => Down(preferences.Binding(action), previous ? previousKeys : keys,
            previous ? previousMouse : mouse, previous ? 0 : mouse.ScrollWheelValue - previousMouse.ScrollWheelValue)
            || DesktopGamePad.Down(previous ? previousPad : pad, preferences.PadBinding(action));
        bool Pressed(string action) => Held(action) && !Held(action, previous: true);
        float Axis(string plus, string minus) => (Held(plus) ? 1 : 0) - (Held(minus) ? 1 : 0);
        input.SetMove(new System.Numerics.Vector3(Axis("KB_MOVE_FWD", "KB_MOVE_BWD") + (pad.IsConnected ? pad.ThumbSticks.Left.Y : 0),
            Axis("KB_MOVE_LEFT", "KB_MOVE_RIGHT") - (pad.IsConnected ? pad.ThumbSticks.Left.X : 0), Held("KB_JUMP") ? 1 : 0));
        Hold(ControlButtons.Jump, Held("KB_JUMP")); Hold(ControlButtons.Crouch, Held("KB_CROUCH"));
        Hold(ControlButtons.Attack, Held("KB_WEAPON_USE")); Hold(ControlButtons.Attack2, Held("KB_ITEM_USE"));
        if (Pressed("KB_DRINK_POTION")) { input.ActivateItem(now, "0x106"); }
        if (Pressed("KB_WEAPON_NEXT")) { input.Command(now, ControlCommands.NextWeapon); }
        if (Pressed("KB_WEAPON_PREV")) { input.Command(now, ControlCommands.PreviousWeapon); }
        if (Pressed("KB_ITEM_NEXT")) { input.Command(now, ControlCommands.NextItem); }
        if (Pressed("KB_ITEM_PREV")) { input.Command(now, ControlCommands.PreviousItem); }
        return Pressed("KB_CYCLECAMERA");

        void Hold(ControlButtons button, bool held) { if (held) { input.Press(button); } else { input.Release(button); } }
    }

    private static bool Down(string token, KeyboardState keys, MouseState mouse, int wheel) => token switch
    {
        "MOUSE1" => mouse.LeftButton == ButtonState.Pressed,
        "MOUSE2" => mouse.RightButton == ButtonState.Pressed,
        "MOUSE3" => mouse.MiddleButton == ButtonState.Pressed,
        "MOUSE4" => mouse.XButton1 == ButtonState.Pressed,
        "MOUSEWHEELUP" => wheel > 0,
        "MOUSEWHEELDOWN" => wheel < 0,
        _ => Key(token) is { } key && key != Keys.None && keys.IsKeyDown(key),
    };

    private static Keys? Key(string token)
    {
        token = token.ToUpperInvariant() switch
        {
            "ESC" => "Escape", "CTRL" or "LCTRL" => "LeftControl", "RCTRL" => "RightControl",
            "SHIFT" or "LSHIFT" => "LeftShift", "RSHIFT" => "RightShift", "ALT" or "LALT" => "LeftAlt", "RALT" => "RightAlt",
            _ => token,
        };
        return Enum.TryParse<Keys>(token, ignoreCase: true, out var key) && Enum.IsDefined(key) ? key : null;
    }
}
