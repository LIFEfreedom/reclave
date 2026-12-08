using System.Numerics;

namespace Reclave.Game.Server.AI;

/// <summary>Общее движение Flyer/Dragon: GC:100845F0/10085160; автономные рельсы здесь не участвуют.</summary>
public static class AiFlyerRules
{
    public static Vector3 Movement(Vector3 own, Vector3 goal, Vector3 look, float speed, float limit)
    {
        var delta = goal - own;
        if (delta == Vector3.Zero || limit <= 0) { return Vector3.Zero; }
        var coefficient = Math.Clamp((speed == -1 || speed >= limit ? limit : speed) / limit, 0, 1);
        var yaw = (float)AiPerception.Angle(own, goal, look.Z, false);
        var length = (float)Math.Sqrt((double)delta.Z * delta.Z + (double)delta.Y * delta.Y + (double)delta.X * delta.X);
        var pitch = Math.Asin(Math.Clamp(delta.Z / (double)length, -1, 1)) * .1591549430918953;
        if (delta.X < 0) { pitch = .5 - pitch; }
        var vertical = (float)pitch;
        if (vertical > .25f) { vertical = .5f - vertical; }
        else if (vertical < -.25f) { vertical = -.5f - vertical; }
        var radians = (float)(((double)vertical - look.Y) * 2 * Math.PI);
        // Горизонтальные коэффициенты оригинала не умножаются на cos(pitch).
        return new((float)(AiWraithRules.Sine(yaw * 2d * Math.PI, true) * coefficient),
            (float)AiWraithRules.Sine(yaw * -2d * Math.PI) * coefficient,
            (float)AiWraithRules.Sine(radians) * coefficient);
    }

    public static Vector3 MovePoint(Vector3 own, Vector3 previous, Vector3 forward, Vector3 goal,
        float speed, float turn, int tick, ref int turns, ref Vector3 side)
    {
        if (AiWraithRules.InTurnCone(own, previous, forward, goal, turn))
        { turns = 0; side = new(float.MaxValue); return goal; }
        var heading = own - previous; heading.Z = 0;
        if (heading == Vector3.Zero) { heading = new(forward.X, forward.Y, 0); }
        heading = AiWraithRules.Normalise(heading);
        var normal = AiWraithRules.Normalise(new(heading.Y, -heading.X, 0));
        var correction = normal * .4f;
        static double Dot(Vector3 a, Vector3 b) => (double)a.Z * b.Z + (double)a.Y * b.Y + (double)a.X * b.X;
        if (turns <= 100)
        {
            turns++;
            if (Dot(goal - own, normal) < 0) { correction = -correction; }
        }
        else
        {
            if (side == new Vector3(float.MaxValue) || tick % 100 == 0)
            {
                if (Dot(goal - own, normal) < 0) { correction = -correction; normal = -normal; }
                var radius = (float)(speed * (double)speed * 2);
                var center = own + normal * radius;
                if (AiPerception.DistanceSquared(goal, center) < (double)radius * radius)
                { correction = -correction; normal = -normal; }
            }
            else if (Dot(normal, side) < 0) { correction = -correction; normal = -normal; }
            side = normal;
        }
        var vertical = Math.Clamp((goal.Z - own.Z) * .5f, -1, 1) * .2;
        var x = (heading.X + correction.X) * 1000f;
        var y = (float)((heading.Y + (double)correction.Y) * 1000);
        var z = (float)(heading.Z + correction.Z + vertical);
        return new(x + own.X, y + own.Y, (float)(z * 1000d + own.Z));
    }
}
