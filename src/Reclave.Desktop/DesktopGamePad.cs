using Microsoft.Xna.Framework.Input;
using Reclave.Game.Client;

namespace Reclave.Desktop;

/// <summary>Адаптер PC-геймпада к именованным GUI-кодам MSystem, без Xbox-протокола.</summary>
internal static class DesktopGamePad
{
    // MSystem CScanKey::ms_ScanCodeNames: GUI_UP..CANCEL E0..E5, START E8, BACK E9.
    public static IEnumerable<int> GuiPresses(GamePadState state, GamePadState previous)
    {
        foreach (var code in new[] { 224, 225, 226, 227, 228, 229, 232, 233 })
        { if (GuiDown(state, code) && !GuiDown(previous, code)) { yield return code; } }
    }

    /// <summary>Открыто окно, которым управляют кнопки GUI: меню, экран кампании или выбор героя арены.</summary>
    public static bool Menu(FrontendWindow frontend, CampaignWindow? campaign, ArenaLoadoutWindow? arena) =>
        frontend.CapturesInput || campaign?.CapturesInput == true || arena?.Visible == true;

    public static Keys? GuiKey(int code, bool menu) => code switch
    {
        224 when menu => Keys.Up, 225 when menu => Keys.Down, 226 when menu => Keys.Left, 227 when menu => Keys.Right,
        228 when menu => Keys.Enter, 229 when menu => Keys.Escape,
        232 => menu ? Keys.Enter : Keys.Escape, 233 => Keys.Escape, _ => null,
    };

    private static bool GuiDown(GamePadState state, int code) => state.IsConnected && code switch
    {
        224 => state.IsButtonDown(Buttons.DPadUp) || state.ThumbSticks.Left.Y > 0.5f,
        225 => state.IsButtonDown(Buttons.DPadDown) || state.ThumbSticks.Left.Y < -0.5f,
        226 => state.IsButtonDown(Buttons.DPadLeft) || state.ThumbSticks.Left.X < -0.5f,
        227 => state.IsButtonDown(Buttons.DPadRight) || state.ThumbSticks.Left.X > 0.5f,
        228 => state.IsButtonDown(Buttons.A), 229 => state.IsButtonDown(Buttons.B),
        232 => state.IsButtonDown(Buttons.Start), 233 => state.IsButtonDown(Buttons.Back), _ => false,
    };

    public static bool Held(GamePadState state, string action) => state.IsConnected && action switch
    {
        "KB_JUMP" => state.IsButtonDown(Buttons.A), "KB_CROUCH" => state.IsButtonDown(Buttons.B),
        "KB_WEAPON_USE" => state.Triggers.Right > 0.25f, "KB_ITEM_USE" => state.Triggers.Left > 0.25f,
        "KB_DRINK_POTION" => state.IsButtonDown(Buttons.X), "KB_CYCLECAMERA" => state.IsButtonDown(Buttons.Y),
        "KB_WEAPON_NEXT" => state.IsButtonDown(Buttons.RightShoulder), "KB_WEAPON_PREV" => state.IsButtonDown(Buttons.LeftShoulder),
        "KB_ITEM_NEXT" => state.IsButtonDown(Buttons.DPadRight), "KB_ITEM_PREV" => state.IsButtonDown(Buttons.DPadLeft), _ => false,
    };

    public static bool Neutral(GamePadState state) => !state.IsConnected
        || state.ThumbSticks.Left == default && state.ThumbSticks.Right == default && state.Triggers.Left == 0 && state.Triggers.Right == 0
        && new[] { Buttons.A, Buttons.B, Buttons.X, Buttons.Y, Buttons.Start, Buttons.Back,
            Buttons.LeftShoulder, Buttons.RightShoulder, Buttons.LeftStick, Buttons.RightStick,
            Buttons.DPadUp, Buttons.DPadDown, Buttons.DPadLeft, Buttons.DPadRight }.All(state.IsButtonUp);
}
