using System.Numerics;

namespace Reclave.Audio;

/// <summary>MS100926A0: программное затухание; DS3D: отдельный спад последних 30% радиуса.</summary>
public readonly record struct SoundPlacement(float Gain, float Pan, bool Native3D, Vector3 Offset)
{
    /// <summary>GW100D2D60: точка отрезка, ближайшая к камере при запуске голоса.</summary>
    public static Vector3 SegmentPoint(Vector3 position, Vector3 direction, Vector3 listener)
    {
        // x87 хранит промежуточные суммы в double, параметр проекции — в float.
        var length2 = (double)direction.X * direction.X + (double)direction.Y * direction.Y + (double)direction.Z * direction.Z;
        var dot = ((double)listener.X - position.X) * direction.X + ((double)listener.Z - position.Z) * direction.Z
            + ((double)listener.Y - position.Y) * direction.Y;
        var t = length2 > 0 ? Math.Clamp((float)(dot / length2), 0, 1) : 0;
        return new((float)(position.X + (double)direction.X * t), (float)(position.Y + (double)direction.Y * t),
            (float)(position.Z + (double)direction.Z * t));
    }

    public static SoundPlacement Calculate(Vector3 offset, Vector3 right, float min, float max, bool positioned, bool mono, bool sound3D)
    {
        var distance = offset.Length();
        if (sound3D && positioned && mono)
        {
            var tail = max > 0 ? Math.Clamp((max - distance) / (.3f * max), 0, 1) : distance == 0 ? 1 : 0;
            // OpenAL inverse-distance использует reference distance 1; нормируем на исходный min.
            return new(tail, 0, true, offset / Math.Max(1, min));
        }
        var gain = sound3D ? .6f : 1;
        var pan = 0f;
        if (positioned)
        {
            if (distance > max) { gain = 0; }
            else if (distance > min)
            {
                var fall = 1 - ((distance - min) / Math.Max(1, max - min));
                gain *= fall * fall;
            }
            if (distance > 0) { pan = Vector3.Dot(offset, right) / Math.Max(distance, min); }
        }
        return new(gain, Math.Clamp(pan, -.5f, .5f), false, offset);
    }
}
