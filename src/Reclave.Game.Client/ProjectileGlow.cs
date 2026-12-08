using System.Numerics;
using Reclave.Engine;
using Reclave.Formats.Registry;

namespace Reclave.Game.Client;

/// <summary>
/// The light of a staff's shot or shield, the remake's own (decisions.md 58; the original lights only
/// rockets and Spell_FireBolt): a model's colour as its hue — CO of Particles, CO0 of a Sphere —, the
/// strength and reach by its size — the largest of SZ0…SZ3, of RA0 and RA1. A model glows only by a
/// colour of its own: none without one (DarknessBlast), none that is dark (FireBall's smoke, the bone
/// shield) and none that is a grey tint of its surface (the darkness and mind shields, whose colour
/// is the texture's).
/// </summary>
public readonly record struct ProjectileGlow(Vector3 Color, float Radius, float Size)
{
    /// <summary>A shield's light: 0.6 of its hue, whatever its size, this far around the carrier.</summary>
    public const float ShieldRadius = 192;

    /// <summary>The colour of a shield's light.</summary>
    public Vector3 ShieldColor => Hue * 0.6f;

    /// <summary>The colour with its largest channel 1.</summary>
    public Vector3 Hue => Color / MathF.Max(Color.X, MathF.Max(Color.Y, Color.Z));

    /// <summary>The particle size the glow has its middle strength at: FireBall's fire.</summary>
    public const float ReferenceSize = 40;

    /// <summary>An instant beam's lights: one per this many units of its length, at most <see cref="MaxBeamLights"/>.</summary>
    public const float BeamSpacing = 128;

    public const int MaxBeamLights = 6;

    /// <summary>The faint colour of an instant beam's lights: 0.4 of the hue, whatever the particles' size.</summary>
    public Vector3 BeamColor => Hue * 0.4f;

    /// <summary>How many lights a beam of <paramref name="length"/> gets: ⌈length / 128⌉ within 1…6, none without length.</summary>
    public static int BeamLightCount(float length) =>
        length > 0 && float.IsFinite(length) ? Math.Clamp((int)MathF.Ceiling(length / BeamSpacing), 1, MaxBeamLights) : 0;

    /// <summary>The radius of each of <paramref name="count"/> lights along a beam: 0.75 of their spacing + 48, within 64…160.</summary>
    public static float BeamLightRadius(float length, int count) => Math.Clamp((0.75f * length / Math.Max(1, count)) + 48, 64, 160);

    /// <summary>A beam's light over its life: 1 − age / DURATION; 0.5 s without a DURATION.</summary>
    public static float BeamFade(float age, float duration) => Math.Clamp(1 - (age / (duration > 0 ? duration : 0.5f)), 0, 1);

    /// <summary>The glow of a full model resource name (<c>CTM:Particles:…</c>, <c>CTM:Sphere:…</c>), or none.</summary>
    public static ProjectileGlow? Of(string model)
    {
        var (className, parameters) = ProceduralModelParameters.Split(ResourceNames.Rest(model));
        var sphere = false;
        switch (className.Trim().ToLowerInvariant())
        {
            case "particles" or "particles2" or "particlesopt":
                break;
            case "sphere":
                sphere = true;
                break;
            default:
                return null;
        }

        Vector3? color = null;
        var surface = false;
        Span<float> sizes = sphere ? [0, 0, 0, 0] : [10, 10, 10, 10];
        foreach (var parameter in ProceduralModelParameters.Parse(parameters))
        {
            switch (parameter.Key)
            {
                case "SU": surface = parameter.Value.Length > 0; break;
                case "CO" when !sphere: color = Rgb(parameter.Value); break;
                case "CO0" when sphere: color = Rgb(parameter.Value); break;
                case "SZ0" or "SZ1" or "SZ2" or "SZ3" when !sphere: sizes[parameter.Key[2] - '0'] = ObjectPlacement.ParseFloat(parameter.Value); break;
                case "RA0" or "RA1" when sphere: sizes[parameter.Key[2] - '0'] = ObjectPlacement.ParseFloat(parameter.Value); break;
            }
        }

        if (color is not { } rgb)
        {
            return null;
        }

        // Dark, or a grey that only tints its surface: no colour of its own.
        var peak = MathF.Max(rgb.X, MathF.Max(rgb.Y, rgb.Z));
        var low = MathF.Min(rgb.X, MathF.Min(rgb.Y, rgb.Z));
        if (peak < 48 || (surface && (peak - low) / peak < 0.15f))
        {
            return null;
        }

        var size = MathF.Max(MathF.Max(sizes[0], sizes[1]), MathF.Max(sizes[2], sizes[3]));
        return For(rgb / peak, size);
    }

    /// <summary>
    /// The glow of a hue (its largest channel 1) for particles of <paramref name="size"/>: the strength
    /// size / 40 within 0.25…1.5, the colour 0.8 of the hue by it, the radius 64 + 2.5 · size.
    /// </summary>
    public static ProjectileGlow For(Vector3 hue, float size)
    {
        size = MathF.Max(0, size);
        var strength = Math.Clamp(size / ReferenceSize, 0.25f, 1.5f);
        return new ProjectileGlow(hue * (0.8f * strength), 64 + (2.5f * size), size);
    }

    // CO: "0x" an ARGB integer, else the numbers R G B (one number is grey).
    private static Vector3 Rgb(string value)
    {
        if (value.Contains("0x", StringComparison.OrdinalIgnoreCase))
        {
            var argb = (uint)KeyFlags.Number(value);
            return new Vector3((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        }

        var parts = value.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => Vector3.Zero,
            1 or 2 => new Vector3(ObjectPlacement.ParseFloat(parts[0])),
            _ => new Vector3(ObjectPlacement.ParseFloat(parts[0]), ObjectPlacement.ParseFloat(parts[1]), ObjectPlacement.ParseFloat(parts[2])),
        };
    }
}

/// <summary>
/// <see cref="ProjectileGlow.Of"/> once per model name, held by a client class's instance: the classes
/// are registered anew for every client, so no static state is shared (docs/architecture.md, rule 4).
/// </summary>
public sealed class ProjectileGlowCache
{
    private readonly Dictionary<string, ProjectileGlow?> _glows = new(StringComparer.Ordinal);

    public ProjectileGlow? Of(string model)
    {
        if (!_glows.TryGetValue(model, out var glow))
        {
            glow = ProjectileGlow.Of(model);
            _glows.Add(model, glow);
        }

        return glow;
    }

    /// <summary>Of the models in the slots of <paramref name="core"/>, the glow of the largest that has one.</summary>
    public ProjectileGlow? Largest(in ObjectCore core, MapResources resources)
    {
        ProjectileGlow? best = null;
        for (var slot = 0; slot < 3; slot++)
        {
            var model = core.Model(slot);
            if (model > 0 && Of(resources.NameOf(model)) is { } found && (best is null || found.Size > best.Value.Size))
            {
                best = found;
            }
        }

        return best;
    }
}
