using System.Numerics;

namespace Reclave.Game.Server.AI;

/// <summary>Условия огня Dragon: GC:100943D0, 100942B0, 1006FE20.</summary>
public static class AiDragonRules
{
    public static Vector2 AimAngles(Vector3 origin, Vector3 muzzle, Vector3 point)
    {
        var delta = point - origin;
        var length = Math.Sqrt((double)delta.X * delta.X + (double)delta.Y * delta.Y + (double)delta.Z * delta.Z);
        return new(length == 0 ? 0 : (float)(Math.Asin(Math.Clamp(delta.Z / length, -1, 1)) * .1591549430918953),
            (float)AiPerception.Angle(muzzle, point, 0, false));
    }
    public static (float Minimum, float Maximum) Range(int weapon) => weapon == 19 ? (1000, 1600) : (0, 1000);
    private static double HorizontalDot(Vector3 forward, Vector3 delta)
    {
        var a = Math.Sqrt((double)forward.X * forward.X + (double)forward.Y * forward.Y);
        var b = Math.Sqrt((double)delta.X * delta.X + (double)delta.Y * delta.Y);
        if (a == 0 || b == 0) { return 0; }
        // Нормализованные компоненты оригинал сохраняет в float до скалярного произведения.
        var ax = (float)(forward.X / a); var ay = (float)(forward.Y / a);
        var bx = (float)(delta.X / b); var by = (float)(delta.Y / b);
        return (double)ax * bx + (double)ay * by;
    }
    public static bool InRange(int weapon, Vector3 forward, Vector3 delta)
    {
        var (minimum, maximum) = Range(weapon);
        var squared = (float)((double)delta.X * delta.X + (double)delta.Y * delta.Y + (double)delta.Z * delta.Z);
        return squared > (double)minimum * minimum && squared < (double)maximum * maximum
            && HorizontalDot(forward, delta) > .89999998f;
    }
    public static int Rating(int weapon, Vector3 forward, Vector3 delta, int wait, int cooldown = 0)
        => wait != 0 || cooldown > 0 || !InRange(weapon, forward, delta) ? 0
            : Math.Min(100, (int)((HorizontalDot(forward, delta) - .89999998f) * 333.39999f));
    public static bool FlightGate(Vector3 pathForward, Vector3 delta)
    {
        var length = (float)Math.Sqrt((double)delta.X * delta.X + (double)delta.Y * delta.Y + (double)delta.Z * delta.Z);
        if (length == 0) { return false; }
        var angle = Math.Asin(Math.Clamp((double)delta.Z / length, -1, 1)) * .1591549430918953;
        return angle > -.2 && angle < .050000001f && HorizontalDot(pathForward, delta) > .69999999f;
    }
}
