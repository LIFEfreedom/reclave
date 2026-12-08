using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Formats.Registry;

namespace Reclave.Diagnostics;

/// <summary>
/// Стенд проверки оружия: стрелок в точке стенда, цель — на заданном расстоянии по +X. Точка стенда
/// берётся от старта игрока хоста, а тот за время проверки ходит по уровню и может встать на неё:
/// PlaceAt тогда отказывает, и цель молча оставалась там, где была. Стенд переносится на первый
/// свободный сдвиг; null — ни один сдвиг не свободен.
/// </summary>
internal static class WeaponStand
{
    /// <summary>Ограничивающая коробка проверяется по размерам коробки или сферы исходного снаряда.</summary>
    public static float BombRadius(TemplateLibrary templates, string? name)
    {
        var node = new RegistryNode("bomb", ""); node.Add(new("CLASSNAME", name ?? ""));
        var primitive = templates.Evaluate(node).GetValue("PHYSPRIM0");
        // Трассируемый снаряд (например, огненная бутылка) не создаёт объёмную физику.
        if (string.IsNullOrWhiteSpace(primitive)) { return 0; }
        var fields = primitive.Split(',');
        if (fields.Length < 4 || !(fields[0].Equals("box", StringComparison.OrdinalIgnoreCase)
            || fields[0].Equals("sphere", StringComparison.OrdinalIgnoreCase)))
        { throw new InvalidOperationException("Bomb stand requires a box or sphere primitive: " + name); }
        return Math.Max(ObjectPlacement.ParseFloat(fields[1]), Math.Max(ObjectPlacement.ParseFloat(fields[2]), ObjectPlacement.ParseFloat(fields[3])));
    }

    /// <summary>Контакт BOX–BOX с информацией требует перекрытия меньше единицы, не погружения в цель.</summary>
    public static float ContactDistance(in PhysicsState target, float radius) => target.SizeX + radius - 0.5f;

    private static readonly Vector3[] Shifts =
    [
        Vector3.Zero,
        new(0, -64, 0), new(0, 64, 0), new(-64, 0, 0), new(64, 0, 0),
        new(0, -128, 0), new(0, 128, 0), new(-128, 0, 0), new(128, 0, 0),
        new(0, 0, 64), new(0, 0, 128),
    ];

    /// <summary>
    /// Ставит стрелка в <paramref name="origin"/> (или в первый свободный сдвиг) и цель — на
    /// <paramref name="distance"/> по +X от него; отрицательный <paramref name="target"/> — только
    /// стрелка (цель мертва). Возвращает точку стрелка или null.
    /// </summary>
    public static Vector3? Place(PhysicsWorld physics, int actor, int target, Vector3 origin, float distance, float targetHeight = 0,
        Vector3 muzzleOffset = default, float muzzleRadius = 0)
    {
        foreach (var shift in Shifts)
        {
            var at = origin + shift;
            if (muzzleRadius > 0 && !MuzzleIsFree(physics, actor, at + muzzleOffset, muzzleRadius)) { continue; }
            if (physics.PlaceAt(actor, at) && (target < 0 || physics.PlaceAt(target, at + new Vector3(distance, 0, targetHeight))))
            {
                return at;
            }
        }

        physics.PlaceAt(actor, origin);
        return null;
    }

    /// <summary>Ghost-стрелок может стоять внутри геометрии; реальная коробка бомбы там не создаётся.</summary>
    public static bool MuzzleIsFree(PhysicsWorld physics, int actor, Vector3 point, float radius)
    {
        var state = PhysicsState.Default;
        state.SetPrimitive(PrimitiveType.Box, new Vector3(radius));
        state.Collision = CollisionFlags.Projectile;
        state.Intersection = CollisionFlags.World | CollisionFlags.PhysModel | CollisionFlags.PhysObject;
        var matrix = Matrix4x4.CreateTranslation(point);
        var hit = CollisionInfo.Create();
        return !physics.IntersectState(-1, state, matrix, matrix, actor, ref hit);
    }
}
