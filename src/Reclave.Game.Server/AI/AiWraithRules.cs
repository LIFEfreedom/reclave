using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;

namespace Reclave.Game.Server.AI;

/// <summary>Восприятие и геометрия Wraith: GC:100860E0/10086720/10086810/100869C0.</summary>
public static class AiWraithRules
{
    /// <summary>GC:100873C0/10065F40/10087450: повороты строк матрицы в долях полного оборота.</summary>
    public static Matrix4x4 RandomFlightFrame(Matrix4x4 matrix, float x, float y, float z)
    {
        var forward = new Vector3(matrix.M11, matrix.M12, matrix.M13);
        var side = new Vector3(matrix.M21, matrix.M22, matrix.M23);
        var up = new Vector3(matrix.M31, matrix.M32, matrix.M33);
        RotateRows(ref side, ref up, x, false);
        RotateRows(ref forward, ref up, y, true);
        RotateRows(ref forward, ref side, z, false);
        matrix.M11 = forward.X; matrix.M12 = forward.Y; matrix.M13 = forward.Z;
        matrix.M21 = side.X; matrix.M22 = side.Y; matrix.M23 = side.Z;
        matrix.M31 = up.X; matrix.M32 = up.Y; matrix.M33 = up.Z;
        return matrix;
    }
    private static void RotateRows(ref Vector3 first, ref Vector3 second, float turns, bool reverse)
    {
        var radians = (double)turns * 6.2831855f;
        var sine = (float)(Math.Sin(radians) * (reverse ? -1 : 1));
        var cosine = Math.Cos(radians);
        var next = new Vector3((float)(cosine * first.X + (double)sine * second.X),
            (float)(cosine * first.Y + (double)sine * second.Y), (float)(cosine * first.Z + (double)sine * second.Z));
        second = new((float)(cosine * second.X - (double)sine * first.X),
            (float)(cosine * second.Y - (double)sine * first.Y), (float)(cosine * second.Z - (double)sine * first.Z));
        first = next;
    }
    public static bool RetargetApproach(Vector3 own, Vector3 targetPosition, Vector3 targetPoint, Vector3 goal)
        => AiPerception.DistanceSquared(own, goal) < 64
            || AiPerception.DistanceSquared(goal, targetPoint) > AiPerception.DistanceSquared(own, targetPosition) * .040000003;
    public static bool DiveFinished(Vector3 own, Vector3 goal) => AiPerception.DistanceSquared(own, goal) < 256;
    public static bool Contains(Box3 box, Vector3 point)
        => point.X >= box.Min.X && point.X <= box.Max.X && point.Y >= box.Min.Y && point.Y <= box.Max.Y
            && point.Z >= box.Min.Z && point.Z <= box.Max.Z;
    /// <summary>GC:1008A5A0/1008B870: точки полусферы от оси к ободу.</summary>
    public static IEnumerable<Vector3> HalfSphere(Matrix4x4 matrix, float radius, float spacing)
    {
        if (radius <= 0 || !float.IsFinite(radius)) { yield return matrix.Translation; yield break; }
        yield return Vector3.Transform(new(radius, 0, 0), matrix);
        var increment = (float)(Math.Sqrt((double)spacing * spacing - (double)spacing * spacing * .25 / ((double)radius * radius)) / radius);
        if (!float.IsFinite(increment) || increment <= 0) { yield break; }
        var step = (float)Math.Min(spacing / (double)radius * 1.1, 2.1362829);
        // Р15: original +92 читался до инициализации. Для a5=.25 задана полная полусфера (sin(pi/2)=1).
        for (var ring = increment; ring <= 1; ring += increment)
        {
            var radial = ring * radius;
            var axial = (float)Math.Sqrt((double)radius * radius - (double)radial * radial);
            for (var angle = 0f; angle < 2 * Math.PI; angle += step)
            {
                var y = (float)(Sine(angle, true) * radial); var z = (float)(Sine(angle) * radial);
                yield return Vector3.Transform(new(axial, y, z), matrix);
            }
        }
    }
    public static bool Awareness(Vector3 own, Vector3 target, Vector3 motion, float range, bool waiting)
    {
        if (AiPerception.DistanceSquared(own, target) >= (double)range * range) { return false; }
        var length = Dot(motion, motion);
        return waiting || length < 0.010000001 || length > 16;
    }
    public static Vector3 Velocity(Vector3 own, Vector3 goal, float speed, float limit)
        => Normalise(goal - own) * (speed == -1 || speed >= limit ? limit : speed);
    public static Vector3 Direction(Vector3 own, Vector3 previous, Vector3 forward)
        => own == previous ? forward : Normalise(own - previous);
    public static bool InTurnCone(Vector3 own, Vector3 previous, Vector3 forward, Vector3 goal, float turn)
        => goal == own || Dot(Normalise(goal - own), Direction(own, previous, forward)) >= Sine(turn, cosine: true);
    public static bool TurnCircle(Vector3 own, Vector3 previous, Vector3 forward, Vector3 goal,
        float speed, float turn, out Vector3 center, out Vector3 axis)
    {
        center = axis = new(float.MaxValue);
        if (goal == own) { return false; }
        var heading = Direction(own, previous, forward);
        var towards = Normalise(goal - own);
        var dot = Dot(towards, heading);
        if (dot >= Sine(turn, cosine: true)) { return false; }
        var radius = (float)(speed / Sine(turn) * .5);
        Vector3 perpendicular;
        if ((float)dot <= -0.99000001)
        {
            perpendicular = heading.X != 0 ? new(-(heading.Z + heading.Y) / heading.X, 1, 1)
                : heading.Y != 0 ? new(1, (float)(-1d / heading.Y * heading.Z), 1) : Vector3.UnitX;
        }
        else
        {
            var projection = (float)dot;
            perpendicular = new((float)(towards.X - (double)heading.X * projection),
                towards.Y - heading.Y * projection, towards.Z - heading.Z * projection);
        }
        perpendicular = Normalise(perpendicular);
        center = CircleCenter(own, perpendicular, radius);
        if ((float)dot > -0.99000001 && AiPerception.DistanceSquared(center, goal) < (double)radius * radius)
        { perpendicular = -perpendicular; center = CircleCenter(own, perpendicular, radius); }
        axis = new((float)((double)heading.Y * perpendicular.Z - (double)heading.Z * perpendicular.Y),
            (float)((double)heading.Z * perpendicular.X - (double)heading.X * perpendicular.Z),
            (float)((double)heading.X * perpendicular.Y - (double)heading.Y * perpendicular.X));
        return true;
    }
    public static Vector3 TurnPoint(Vector3 own, Vector3 previous, Vector3 forward, Vector3 center, float turn)
    {
        var heading = Direction(own, previous, forward);
        var radial = Normalise(center - own);
        var dot = Dot(radial, heading);
        var perpendicular = Normalise(new((float)(radial.X - heading.X * dot),
            radial.Y - (float)(heading.Y * dot), radial.Z - (float)(heading.Z * dot)));
        var sine = Sine(turn);
        return new((float)((double)own.X + heading.X + perpendicular.X * sine),
            (float)((float)(own.Y + heading.Y) + perpendicular.Y * sine),
            (float)((float)(own.Z + heading.Z) + perpendicular.Z * sine));
    }
    private static Vector3 CircleCenter(Vector3 own, Vector3 perpendicular, float radius)
        => new((float)((double)perpendicular.X * radius + own.X),
            (float)((double)perpendicular.Y * radius + own.Y), perpendicular.Z * radius + own.Z);
    private static double Dot(Vector3 a, Vector3 b) => (double)a.Z * b.Z + (double)a.Y * b.Y + (double)a.X * b.X;
    internal static Vector3 Normalise(Vector3 value)
    {
        var length = Math.Sqrt(Dot(value, value));
        return length == 0 ? Vector3.Zero : new((float)(value.X / length), (float)(value.Y / length), (float)(value.Z / length));
    }
    internal static double Sine(double radians, bool cosine = false)
    {
        // fistp при игровом FPCW=0x27F округляет к ближайшему чётному; затем double-интерполяция.
        var encoded = (int)Math.Round(radians * 10430.378350470453);
        var index = ((encoded + (cosine ? 0x4000 : 0)) & 0xffff) >> 8;
        var first = MFloatRandom.Sine[index];
        var second = MFloatRandom.Sine[(index + 1) & 255];
        return first + ((double)second - first) * (encoded & 255) * .00390625;
    }
}
