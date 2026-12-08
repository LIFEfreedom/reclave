using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Game.Client;

/// <summary>GW100304F0/1002FBE0: intro/outro и однокадровые поверхности фокуса/редактирования.</summary>
public sealed class BindingsAnimation
{
    private readonly string _outro;
    private int _version;
    private Vector4 _focusBounds;
    public BindingsAnimation(RegistryNode window)
    {
        Background = new MenuVideo("*VIDEO_" + window.GetValue("BACKGROUND_INTROBINK"), 0, Sound: true);
        _outro = "*VIDEO_" + window.GetValue("BACKGROUND_OUTROBINK");
    }
    public MenuVideo Background { get; private set; }
    public MenuVideo? FocusVideo { get; private set; }
    public bool Ready { get; private set; }
    public bool Exiting { get; private set; }
    public IReadOnlyList<MenuVideo> Videos => FocusVideo is { } focus ? [Background, focus] : [Background];

    public void Focus(RegistryNode? field, Vector4 bounds, bool editing)
    {
        _focusBounds = bounds;
        var name = Ready && !Exiting ? field?.GetValue(editing ? "VIDEO_FOCUSEDIT" : "VIDEO_FOCUS") : null;
        if (string.IsNullOrEmpty(name)) { FocusVideo = null; return; }
        var surface = "*VIDEO_" + name;
        // Оба исходных файла содержат один кадр; перенос фокуса меняет размещение, не декодер.
        if (FocusVideo?.Surface != surface) { FocusVideo = new MenuVideo(surface, ++_version); }
    }

    public bool BeginExit()
    {
        if (!Ready || Exiting) { return false; }
        Ready = false; Exiting = true; FocusVideo = null;
        Background = new MenuVideo(_outro, ++_version, Sound: true);
        return true;
    }

    /// <returns>Окончание выходного ролика разрешает возврат в OPTIONS.</returns>
    public bool Complete(MenuVideo video)
    {
        if (video != Background) { return false; }
        if (Exiting) { return true; }
        Ready = true;
        return false;
    }

    public void Render(IOverlaySink sink)
    {
        sink.Rectangle(new Vector4(0, 0, 640, 480), 0xFF000000);
        var frame = sink.SurfaceSize(Background.Surface);
        sink.Image(Background.Surface, new Vector4(0, 0, 640, 480), 0xFF7F7F7F,
            new Vector4(0, 0, frame.X, Math.Min(480, frame.Y)));
        if (Ready && FocusVideo is { } focus)
        {
            // CRC_Util2D::v1C принимает края (-9,-8,128,32); v18 задаёт UV-масштаб128/ширина поля.
            sink.Image(focus.Surface, new Vector4(_focusBounds.X - 9, _focusBounds.Y - 8, 137, 40), 0xFFFFFFFF,
                new Vector4(0, 0, 137 * 128 / _focusBounds.Z, 40));
        }
    }
}
