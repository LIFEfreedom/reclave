using System.Numerics;

namespace Reclave.Rendering;

/// <summary>Список вида MXR:100DB0E0: первые 32 видимых источника; лишние теряются.</summary>
public sealed class DynamicLights
{
    public const int Capacity = 32;
    private readonly FlickerLight[] _lights = new FlickerLight[Capacity];
    public ReadOnlySpan<FlickerLight> Sources => _lights.AsSpan(0, Count);
    public int Count { get; private set; }
    public bool Enabled { get; set; } = true;
    public Func<Vector3, float, bool>? Visible { get; init; }

    public void Clear() => Count = 0;

    public void Add(in FlickerLight light, bool force = false)
    {
        if ((!Enabled && !force) || Count == Capacity || light.Radius <= 0 || !float.IsFinite(light.Radius)
            || !float.IsFinite(light.Position.LengthSquared()) || !float.IsFinite(light.Color.LengthSquared())
            || (Visible is { } visible && !visible(light.Position, light.Radius))) return;
        _lights[Count++] = light with { Color = Vector3.Clamp(light.Color, Vector3.Zero, Vector3.One) };
    }

    /// <summary>CopyAndCull 100DA320: заменяется первая запись с меньшим приоритетом.</summary>
    public int Select(Vector3 center, float radius, Span<FlickerLight> result)
    {
        var count = 0;
        foreach (var light in Sources)
        {
            var distance = Vector3.Distance(light.Position, center);
            if (distance >= radius + light.Radius) continue;
            if (count < result.Length) result[count++] = light;
            else
            {
                var priority = Priority(light, distance);
                for (var i = 0; i < count; i++)
                {
                    if (Priority(result[i], Vector3.Distance(result[i].Position, center)) >= priority) continue;
                    result[i] = light;
                    break;
                }
            }
        }
        return count;
    }

    private static float Priority(in FlickerLight light, float distance) =>
        (light.Color.X + 2 * light.Color.Y + light.Color.Z) * (1 - Math.Min(distance, light.Radius) / light.Radius);

    /// <summary>ExpAttn_NdotL для мира; линейный Light_Point для вершин XMD.</summary>
    internal static Vector3 Diffuse(in FlickerLight light, Vector3 position, Vector3 normal, bool world)
    {
        var delta = light.Position - position;
        var squared = delta.LengthSquared();
        if (squared >= light.Radius * light.Radius || squared <= 1e-12f) return Vector3.Zero;
        var distance = MathF.Sqrt(squared);
        var cosine = Math.Max(0, Vector3.Dot(normal, delta / distance));
        var attenuation = world ? 2 * MathF.Exp(-5.75f * squared / (light.Radius * light.Radius)) : 1 - distance / light.Radius;
        return Vector3.Clamp(light.Color * (cosine * attenuation), Vector3.Zero, Vector3.One);
    }
}
