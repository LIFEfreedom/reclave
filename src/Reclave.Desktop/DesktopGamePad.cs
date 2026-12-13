using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Reclave.Game.Client;

namespace Reclave.Desktop;

/// <summary>Адаптер PC-геймпада к именованным GUI-кодам MSystem, без Xbox-протокола.</summary>
internal static class DesktopGamePad
{
    // MSystem CScanKey::ms_ScanCodeNames: GUI_UP..CANCEL E0..E5, GUI_BUTTON2/3 E6/E7, START E8, BACK E9.
    private static readonly int[] GuiCodes = [224, 225, 226, 227, 228, 229, 230, 231, 232, 233];

    public static IEnumerable<int> GuiPresses(GamePadState state, GamePadState previous)
    {
        foreach (var code in GuiCodes)
        { if (GuiDown(state, code) && !GuiDown(previous, code)) { yield return code; } }
    }

    /// <summary>Открыто окно, которым управляют кнопки GUI: меню, экран кампании или выбор героя арены.</summary>
    public static bool Menu(FrontendWindow frontend, CampaignWindow? campaign, ArenaLoadoutWindow? arena) =>
        frontend.CapturesInput || campaign?.CapturesInput == true || arena?.Visible == true;

    /// <summary>Клавиша, которой GUI-код пада нажимает меню; вне меню действуют только Start и Back.</summary>
    /// <param name="code">GUI-код из <see cref="GuiPresses"/>.</param>
    /// <param name="menu">Открыто окно с GUI-управлением.</param>
    /// <param name="capture">Поле BINDINGS ждёт кнопку: она уходит в назначение, отменяют только Start и Back.</param>
    public static Keys? GuiKey(int code, bool menu, bool capture = false) => capture
        ? code is 232 or 233 ? Keys.Escape : null
        : code switch
        {
            224 when menu => Keys.Up, 225 when menu => Keys.Down, 226 when menu => Keys.Left, 227 when menu => Keys.Right,
            228 when menu => Keys.Enter, 229 when menu => Keys.Escape,
            // GW:100361E0: GUI_BUTTON2 окна загрузки — то же, что Delete; на экране снаряжения Delete продаёт.
            230 when menu => Keys.Delete,
            // Своё у ремейка: Y покупает на экране снаряжения, как Space.
            231 when menu => Keys.Space,
            232 => menu ? Keys.Enter : Keys.Escape, 233 => Keys.Escape, _ => null,
        };

    private static bool GuiDown(GamePadState state, int code) => state.IsConnected && code switch
    {
        224 => state.IsButtonDown(Buttons.DPadUp) || state.ThumbSticks.Left.Y > 0.5f,
        225 => state.IsButtonDown(Buttons.DPadDown) || state.ThumbSticks.Left.Y < -0.5f,
        226 => state.IsButtonDown(Buttons.DPadLeft) || state.ThumbSticks.Left.X < -0.5f,
        227 => state.IsButtonDown(Buttons.DPadRight) || state.ThumbSticks.Left.X > 0.5f,
        228 => state.IsButtonDown(Buttons.A), 229 => state.IsButtonDown(Buttons.B),
        230 => state.IsButtonDown(Buttons.X), 231 => state.IsButtonDown(Buttons.Y),
        232 => state.IsButtonDown(Buttons.Start), 233 => state.IsButtonDown(Buttons.Back), _ => false,
    };

    /// <summary>Кнопка из <see cref="Engine.PlayerPreferences.PadButtons"/> нажата (курок — дальше четверти хода).</summary>
    public static bool Down(GamePadState state, string button) => state.IsConnected && button switch
    {
        "PAD_A" => state.IsButtonDown(Buttons.A), "PAD_B" => state.IsButtonDown(Buttons.B),
        "PAD_X" => state.IsButtonDown(Buttons.X), "PAD_Y" => state.IsButtonDown(Buttons.Y),
        "PAD_LB" => state.IsButtonDown(Buttons.LeftShoulder), "PAD_RB" => state.IsButtonDown(Buttons.RightShoulder),
        "PAD_LT" => state.Triggers.Left > 0.25f, "PAD_RT" => state.Triggers.Right > 0.25f,
        "PAD_LS" => state.IsButtonDown(Buttons.LeftStick), "PAD_RS" => state.IsButtonDown(Buttons.RightStick),
        "PAD_DPADUP" => state.IsButtonDown(Buttons.DPadUp), "PAD_DPADDOWN" => state.IsButtonDown(Buttons.DPadDown),
        "PAD_DPADLEFT" => state.IsButtonDown(Buttons.DPadLeft), "PAD_DPADRIGHT" => state.IsButtonDown(Buttons.DPadRight),
        _ => false,
    };

    /// <summary>Первая кнопка, нажатая в этом кадре, — для назначения на экране BINDINGS.</summary>
    public static string? Capture(GamePadState state, GamePadState previous)
    {
        foreach (var button in CaptureOrder)
        { if (Down(state, button) && !Down(previous, button)) { return button; } }
        return null;
    }

    private static readonly string[] CaptureOrder =
    [
        "PAD_A", "PAD_B", "PAD_X", "PAD_Y", "PAD_LB", "PAD_RB", "PAD_LT", "PAD_RT", "PAD_LS", "PAD_RS",
        "PAD_DPADUP", "PAD_DPADDOWN", "PAD_DPADLEFT", "PAD_DPADRIGHT",
    ];

    /// <summary>
    /// Мёртвая зона по каждой оси отдельно, как прежний <c>GamePadDeadZone.IndependentAxes</c>, но с порогом
    /// из настроек: внутри зоны 0, снаружи ход растягивается обратно на 0…1.
    /// </summary>
    public static GamePadState ApplyDeadZone(GamePadState state, float zone)
    {
        if (!state.IsConnected) { return state; }
        zone = Math.Clamp(zone, 0, 0.95f);
        float Axis(float value) => Math.Abs(value) <= zone ? 0 : Math.Sign(value) * (Math.Abs(value) - zone) / (1 - zone);
        Vector2 Stick(Vector2 stick) => new(Axis(stick.X), Axis(stick.Y));
        return new GamePadState(new GamePadThumbSticks(Stick(state.ThumbSticks.Left), Stick(state.ThumbSticks.Right)),
            state.Triggers, state.Buttons, state.DPad);
    }

    /// <summary>
    /// Поворот вида правым стиком за <paramref name="elapsed"/> секунд; скорость 10 — прежние 1500 в секунду.
    /// <see cref="Engine.Client.ControlInput.Look"/> умножает на скорость мыши (её чувствительность и инверсию),
    /// поэтому она делится обратно: у пада свои скорость и инверсия, как в <c>CampaignPlayRoute</c>.
    /// </summary>
    public static System.Numerics.Vector2 Look(GamePadState state, double elapsed, int speed, bool invertY, float mouseSpeedX, float mouseSpeedY)
    {
        if (!state.IsConnected || mouseSpeedX == 0 || mouseSpeedY == 0) { return System.Numerics.Vector2.Zero; }
        var scale = (float)elapsed * 150 * speed * 0.0005f;
        return new(state.ThumbSticks.Right.X * scale / mouseSpeedX, (invertY ? 1 : -1) * state.ThumbSticks.Right.Y * scale / mouseSpeedY);
    }

    /// <summary>
    /// Последнее устройство ввода: новое нажатие или отклонение пада делает его активным, новая клавиша,
    /// кнопка мыши, колесо или движение свободного курсора — возвращают клавиатуру. Без событий ничего не меняется.
    /// </summary>
    public static bool ActiveDevice(bool padActive, GamePadState pad, GamePadState previousPad, KeyboardState keys,
        KeyboardState previousKeys, MouseState mouse, MouseState previousMouse, bool pointerFree)
    {
        if (keys.GetPressedKeys().Any(previousKeys.IsKeyUp)
            || mouse.LeftButton == ButtonState.Pressed && previousMouse.LeftButton == ButtonState.Released
            || mouse.RightButton == ButtonState.Pressed && previousMouse.RightButton == ButtonState.Released
            || mouse.MiddleButton == ButtonState.Pressed && previousMouse.MiddleButton == ButtonState.Released
            || mouse.ScrollWheelValue != previousMouse.ScrollWheelValue
            || pointerFree && (mouse.X != previousMouse.X || mouse.Y != previousMouse.Y)) { return false; }
        return padActive || !Neutral(pad) && !pad.Equals(previousPad);
    }

    public static bool Neutral(GamePadState state) => !state.IsConnected
        || state.ThumbSticks.Left == default && state.ThumbSticks.Right == default && state.Triggers.Left == 0 && state.Triggers.Right == 0
        && new[] { Buttons.A, Buttons.B, Buttons.X, Buttons.Y, Buttons.Start, Buttons.Back,
            Buttons.LeftShoulder, Buttons.RightShoulder, Buttons.LeftStick, Buttons.RightStick,
            Buttons.DPadUp, Buttons.DPadDown, Buttons.DPadLeft, Buttons.DPadRight }.All(state.IsButtonUp);
}
