using Microsoft.Xna.Framework.Input;

namespace Reclave.Desktop;

/// <summary>После потери фокуса ввод возобновляется только после отпускания устройств.</summary>
internal sealed class DesktopInputFocus
{
    private bool _releaseRequired;
    public bool Allow(bool active, KeyboardState keys, MouseState mouse, GamePadState pad)
    {
        if (!active) { _releaseRequired = true; return false; }
        if (_releaseRequired && keys.GetPressedKeyCount() == 0
            && mouse.LeftButton == ButtonState.Released && mouse.RightButton == ButtonState.Released
            && mouse.MiddleButton == ButtonState.Released && mouse.XButton1 == ButtonState.Released && mouse.XButton2 == ButtonState.Released
            && DesktopGamePad.Neutral(pad)) { _releaseRequired = false; }
        return !_releaseRequired;
    }
}
