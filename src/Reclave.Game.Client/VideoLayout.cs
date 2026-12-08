using System.Numerics;

namespace Reclave.Game.Client;

/// <summary>Пропорции пикселей видео сохраняются после масштабирования виртуального GUI 640×480.</summary>
public static class VideoLayout
{
    public static Vector4 Fit(int width, int height, int viewportWidth, int viewportHeight, float borderY = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewportWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(viewportHeight);
        if (!float.IsFinite(borderY)) { throw new ArgumentOutOfRangeException(nameof(borderY)); }
        var screen = (float)viewportWidth / viewportHeight;
        var movie = (float)width / height;
        var wide = screen > 1.5f;
        // GW10063F10: VID_BORDERY уменьшает изображение вдвое слабее на широком экране.
        var scale = 1 - Math.Clamp(borderY, 0, 1) * (wide ? 0.5f : 1);
        var w = 640f * Math.Min(1, movie / screen) * scale;
        var h = 480f * Math.Min(1, screen / movie) * scale;
        return new Vector4((640 - w) / 2, (480 - h) * (wide ? 0.5f : 0.4f), w, h);
    }
}
