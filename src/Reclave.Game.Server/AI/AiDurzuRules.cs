using System.Numerics;

namespace Reclave.Game.Server.AI;

public static class AiDurzuRules
{
    /// <summary>Время поверхностей тела поверженного Дурзу (GC:10081510): лава остыла.</summary>
    public const float DefeatedSurfaceTime = 5.99f;

    // GC:10081510: шкала (this+2644, с 1) догоняет здоровье/максимум·0,3 + 0,7 вниз не быстрее
    // 0,001 за такт, вверх — сразу; время поверхностей тела — (1 − (шкала − 0,7)·3,33…)·6, около 0
    // при полном здоровье и около 6 у порога поражения. Арифметика — double x87 с float-константами,
    // время берёт шкалу до округления во float. Максимум не ниже 1 — защита ремейка от пустого шаблона.
    public static (float Scale, float SurfaceTime) Cooling(float scale, int health, int maxHealth)
    {
        var target = (double)health / Math.Max(1, maxHealth) * .3f + .7f;
        var gap = (float)(scale - target);
        var next = scale - (double)(.001f >= gap ? gap : .001f);
        return ((float)next, (float)((1 - ((next - .7f) * 3.3333333f)) * 6));
    }

    // GC:100711A0: номер анимации также служит фазой выхода из жидкости.
    public static (int Animation, int Wait, bool Start, bool Stop, bool CheckMedium) LiquidStep(
        int animation, int wait, Vector3 position, Vector3 previous, int tick)
    {
        var next = animation; var start = false; var stop = false; var check = false;
        switch (animation)
        {
            case 125: if (--wait <= 0) { next = 126; start = true; } else { stop = true; } break;
            case 126: if (--wait <= 0) { next = position.Z <= previous.Z ? 129 : 128; start = true; } break;
            case 128: if (position.Z <= previous.Z) { next = 129; start = true; } break;
            case 129: if (--wait <= 0) { next = position.Z < previous.Z ? 130 : 131; start = true; } break;
            case 130: if (position.Z >= previous.Z) { next = 131; start = true; } break;
            case 131:
                if (--wait <= -10) { next = wait = 0; check = true; }
                stop = true; break;
            default:
                if (AiPerception.DistanceSquared(position, previous) < 4) { next = 125; start = stop = true; }
                else { check = tick % 10 == 0; }
                break;
        }
        return (next, wait, start, stop, check);
    }
    public static int QuakeRating(Vector3 delta, Vector3 forward, float minimum, float maximum)
    {
        var squared = AiPerception.DistanceSquared(Vector3.Zero, delta);
        return squared < (double)minimum * minimum || squared < (double)maximum * maximum
            && AiPerception.DistanceSquared(delta, forward * 200) < 250000 ? 100 : 0;
    }
    public static int WeaponClass(int spawns, int maximum, double squaredDistance)
        => spawns < (maximum < 0 ? 2 : maximum) ? 38 : squaredDistance >= 360000 ? 35 : 6;
    public static Vector3 Launch(Vector3 direction, float speed)
    {
        var length = Math.Sqrt((double)direction.X * direction.X + (double)direction.Y * direction.Y + (double)direction.Z * direction.Z);
        return length == 0 ? Vector3.Zero : new((float)(direction.X / length * speed), (float)(direction.Y / length * speed), (float)(direction.Z / length * speed));
    }
    // GC:10083E30: слабое наведение только внутри конуса; длина скорости не перенормируется.
    public static Vector3 Steer(Vector3 velocity, Vector3 delta)
    {
        var course = Launch(velocity, 1); var target = Launch(delta, 1);
        return (double)course.X * target.X + (double)course.Y * target.Y + (double)course.Z * target.Z > .89999998
            ? new((float)((double)target.X - course.X + velocity.X), (float)((double)target.Y - course.Y + velocity.Y), (float)((double)target.Z - course.Z + velocity.Z)) : velocity;
    }
    // GC:10083C10: полёт взрывается при d<200, но урон при ударе о среду действует до d<400.
    public static int ExplosionDamage(Vector3 delta)
    {
        var length = Math.Sqrt((double)delta.X * delta.X + (double)delta.Y * delta.Y + (double)delta.Z * delta.Z);
        return length < 400 ? (int)((float)Math.Min(1, 1 - (length - 100) * .0033333334f) * 500d) : 0;
    }
}
