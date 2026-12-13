using System.Globalization;
using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Game.Client;

public sealed partial class FrontendWindow
{
    /// <summary>
    /// Подсказки кнопок A/B окна в фокусе, пока последним играли с геймпада (своё у ремейка, decisions.md 70).
    /// Раскладка — <c>GW:100E37E0</c> по блоку <c>PAD_BUTTON_DESCRIPTOR</c> из <c>GUI\P3Wnd</c>: значок 32×32 цвета
    /// 0xFF7F7F7F, текст Clairvaux цвета 0xFFDDDDDD; текст A кончается на X своей позиции, текст B начинается с неё.
    /// В PC-сборке оригинал их не рисует: в данных подсказки есть у меню паузы, а у клиентских окон закомментированы.
    /// </summary>
    private void RenderPadHints(IOverlaySink sink)
    {
        if (!_gamePadActive || _dialog is not null || InfoScreenOpen || _gui?.FocusedWindow is not { } focused) { return; }
        // P3MainMenuIconButton съедает ABUTTONHELP/BBUTTONHELP при разборе (gui.md, «Похоже на ошибки»).
        if (focused.GetValue("CLASSNAME") == "P3MainMenuIconButton" || windows.Find("PAD_BUTTON_DESCRIPTOR") is not { } pad) { return; }
        Hint(sink, pad, focused.GetValue("ABUTTONHELP"), 'A', right: true);
        Hint(sink, pad, focused.GetValue("BBUTTONHELP"), 'B', right: false);
    }

    private void Hint(IOverlaySink sink, RegistryNode pad, string? help, char button, bool right)
    {
        if (string.IsNullOrEmpty(help)) { return; }
        var prefix = button.ToString();
        if (pad.GetValue(prefix + "ICONSURFACE") is { Length: > 0 } icon && Point(pad, prefix + "ICONPOSITION") is { } at)
        { sink.Image(icon, new Vector4(at.X, at.Y, 32, 32), 0xFF7F7F7F, new Vector4(0, 0, 32, 32)); }
        if (Point(pad, prefix + "TEXTPOSITION") is not { } position) { return; }
        var label = text.Format((pad.GetValue(prefix + "TEXTCONFIG") ?? "") + help);
        var width = sink.TextWidth("Clairvaux", label, 20, 640);
        sink.Text("Clairvaux", label, new Vector2(right ? position.X - width : position.X, position.Y), 20, 0xFFDDDDDD,
            Math.Max(width + 1, 1), centered: false, outline: false);
    }

    // "x, y" блока PAD_BUTTON_DESCRIPTOR.
    private static Vector2? Point(RegistryNode pad, string key)
    {
        var parts = pad.GetValue(key)?.Split(',', StringSplitOptions.TrimEntries);
        return parts is [var x, var y] && float.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var px)
            && float.TryParse(y, NumberStyles.Float, CultureInfo.InvariantCulture, out var py) ? new Vector2(px, py) : null;
    }
}
