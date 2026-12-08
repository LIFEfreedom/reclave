using System.Numerics;

namespace Reclave.Game.Server.AI;

/// <summary>Числовые операции GC:100A17F0, 100A2810, 100A2880, 100A8E60.</summary>
public static class AiPerception
{
    public static double DistanceSquared(Vector3 a, Vector3 b)
    { var x = (double)a.X - b.X; var y = (double)a.Y - b.Y; var z = (double)a.Z - b.Z; return (z * z + y * y) + x * x; }
    public static double Angle(Vector3 from, Vector3 to, float heading, bool wrap = true)
    {
        var x = to.X - from.X; var y = to.Y - from.Y;
        var length = Math.Sqrt((double)y * y + (double)x * x);
        var nx = length == 0 ? 0 : (float)(x / length);
        var ny = length == 0 ? 0 : (float)(y / length);
        var angle = Math.Acos(Math.Clamp(nx, -1, 1));
        if (ny > 0) { angle = -angle; }
        var result = angle * 0.15915494309189535 - heading;
        if (wrap)
        { result -= Math.Truncate(result); if (result < -.5) { result++; } else if (result > .5) { result--; } }
        return result;
    }
    public static bool Awareness(Vector3 own, Vector3 target, float range) => DistanceSquared(own, target) < (double)range * range;
    // ReviewV4 #242 (#180): the lazy inputs take a caller state and static delegates, so the
    // AI tick does not build a closure per call; the Func overloads are the same checks for
    // tests and xdfdump.
    public static bool Sight(Vector3 own, Vector3 target, Vector3 eye, float heading, float range, int sight, float fov,
        bool alerted, double visibility, Func<double> random, Func<bool> los)
        => Sight(own, target, eye, heading, range, sight, fov, alerted, visibility, (Random: random, Los: los),
            static s => s.Random(), static s => s.Los());
    public static bool Sight<TState>(Vector3 own, Vector3 target, Vector3 eye, float heading, float range, int sight, float fov,
        bool alerted, double visibility, TState state, Func<TState, double> random, Func<TState, bool> los)
    {
        var distance = DistanceSquared(own, target); var storedDistance = (float)distance;
        if (distance >= (double)range * range) { return false; }
        var visible = (float)visibility;
        if (visible < 1 && storedDistance >= (double)visible * range * visible * range) { return false; }
        var chance = 100d * sight * sight / storedDistance * (alerted ? 1 : .5) * visible;
        if (chance <= random(state)) { return false; }
        return Math.Abs(Angle(eye, target, heading)) * 2 < fov && los(state);
    }
    public static bool Hearing(int tick, int hearing, float range, Vector3 own, Vector3 target, float ownMotionSquared,
        float targetMotionSquared, bool waiting, bool crouching, Func<bool> wall, Func<double> random)
        => Hearing(tick, hearing, range, own, target, ownMotionSquared, targetMotionSquared, waiting, crouching,
            (Wall: wall, Random: random), static s => s.Wall(), static s => s.Random());
    public static bool Hearing<TState>(int tick, int hearing, float range, Vector3 own, Vector3 target, float ownMotionSquared,
        float targetMotionSquared, bool waiting, bool crouching, TState state, Func<TState, bool> wall, Func<TState, double> random)
    {
        if (tick % (11 - hearing / 10) != 0) { return false; }
        var radius = hearing * AiKnowledge.Noise(targetMotionSquared, waiting, crouching)
            * (ownMotionSquared < 1 ? 1 : ownMotionSquared < 16 ? .75f : .25f);
        var distance = Math.Sqrt(DistanceSquared(own, target)); var storedDistance = (float)distance;
        if (distance >= radius || storedDistance >= range) { return false; }
        if (wall(state)) { radius *= .5f; if (storedDistance > radius) { return false; } }
        var ratio = (float)(((double)radius - storedDistance) / radius);
        return (double)ratio * ratio * .5 > random(state);
    }
    public static bool Attacking(bool active, bool detected, bool melee, Vector3 own, Vector3 target, float heading, Func<bool> los)
        => Attacking(active, detected, melee, own, target, heading, los, static los => los());
    public static bool Attacking<TState>(bool active, bool detected, bool melee, Vector3 own, Vector3 target, float heading,
        TState state, Func<TState, bool> los)
    {
        if (!active || !detected) { return false; }
        if (melee) { return DistanceSquared(own, target) < 10000 && Math.Abs(Angle(target, own, heading)) < .15000001; }
        var delta = target - own; var distance = Math.Sqrt((double)delta.X * delta.X + (double)delta.Y * delta.Y);
        var x = (float)((float)Math.Cos(heading * 2d * Math.PI) * distance + delta.X);
        var y = (float)-Math.Sin(heading * 2d * Math.PI) * distance + delta.Y;
        return x * (double)x + y * y < 2304 && los(state);
    }
    public static double MovementFactor(Vector3 own, Vector3 ownPrevious, Vector3 target, Vector3 targetPrevious,
        float baseSpeed, int mode, bool waiting, bool stealth, ref float ownSpeed)
    {
        if (mode == 0) { mode = 255; }
        var result = 1f;
        if ((mode & 3) != 0)
        {
            var bearing = (float)Angle(own, target, 0, false);
            double Difference(float direction)
            { var d = (double)bearing - direction; var r = Math.Abs(d - Math.Truncate(d)); return r > .5 ? 1 - r : r; }
            if ((mode & 2) != 0)
            {
                if (ownSpeed == -1) { ownSpeed = (float)Math.Sqrt(DistanceSquared(own, ownPrevious)); }
                var squared = ownSpeed * ownSpeed;
                if (squared > 1)
                {
                    var direction = (float)Angle(ownPrevious, own, 0, false);
                    result = (float)(1 - Math.Min(1, squared / ((double)baseSpeed * baseSpeed)) * Math.Sin(Difference(direction) * 2 * Math.PI) * .75);
                }
            }
            if ((mode & 1) != 0)
            {
                var squared = DistanceSquared(targetPrevious, target);
                if (squared > 1)
                {
                    var direction = (float)Angle(targetPrevious, target, 0, false);
                    result = (float)((1 - Math.Min(1, (float)squared / ((double)baseSpeed * baseSpeed)) * Math.Sin(Difference(direction) * 2 * Math.PI)) * result);
                }
            }
        }
        return (mode & 4) != 0 ? result * Math.Min(1, AiKnowledge.Visibility((float)DistanceSquared(own, ownPrevious),
            (float)DistanceSquared(target, targetPrevious), waiting, stealth)) : result;
    }
    public static Vector3 TracePoints(IEnumerable<Vector3> points, int target, Func<Vector3, (bool Hit, int Object)> trace)
        => TracePoints(points.ToArray(), target, trace, static (trace, point) => trace(point));
    public static Vector3 TracePoints<TState>(ReadOnlySpan<Vector3> points, int target, TState state,
        Func<TState, Vector3, (bool Hit, int Object)> trace)
    {
        foreach (var point in points) { var hit = trace(state, point); if (hit.Hit && hit.Object == target) { return point; } }
        return new(float.MaxValue);
    }
}
