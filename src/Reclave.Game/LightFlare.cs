using System.Numerics;
using Reclave.Engine;

namespace Reclave.Game;

/// <summary>
/// The flare of a level light (<c>light</c>, GameClasses.dll 1002CDA0 keys, 1002A2E0 core,
/// 1002D400 client): the server keeps the light with its FLARE model in slot 0 and its core carries
/// what the client needs to set the flare's animation state every frame from the camera — the light's
/// colour in m_Data[0] (0xFFRRGGBB, a quarter of the key's 0…1023), LIGHT_FLARE in m_Data[3],
/// FLARESIZE in the low half of m_Data[4] (FLARESIZE2 in the high one), FLARERANGE in m_Data[5],
/// FLAREDEPTHOFFSET in m_Data[6], LIGHT_FLAGS in the flags' high half, the direction in the
/// matrix's X axis.
/// </summary>
public static class LightFlare
{
    /// <summary>LIGHT_FLAGS 0x2 (LIGHT_FLARE): the light has a flare.</summary>
    public const ObjectFlags Flare = (ObjectFlags)0x20000;

    /// <summary>LIGHT_FLAGS 0x10 (LIGHT_FLAREDIRECTIONAL): seen only in front of its X axis, fading to the side.</summary>
    public const ObjectFlags Directional = (ObjectFlags)0x100000;

    /// <summary>LIGHT_FLAGS 0x200 (LIGHT_FLAREABSOLUTE): grey of the intensity instead of the light's colour.</summary>
    public const ObjectFlags Absolute = (ObjectFlags)0x2000000;

    /// <summary>
    /// The flare's animation state from a camera at <paramref name="camera"/> (1002D400): none when the
    /// light has no flare, the camera is behind a directional one or farther than FLARERANGE.
    /// anim0 = FLARESIZE · 64 / max(distance, 1), anim1 = FLARERANGE, COLORS0 = the colour times
    /// (1 − (1 − cos)²) · LIGHT_FLARE (cos 1 for an undirected one; each byte at most 255, alpha 255),
    /// COLORS1 = FLAREDEPTHOFFSET.
    /// </summary>
    public static bool TryAnimation(in ObjectCore core, in Matrix4x4 world, Vector3 camera, out FlareAnimation animation)
    {
        animation = default;
        if ((core.Flags & Flare) == 0)
        {
            return false;
        }

        var delta = camera - world.Translation;
        var distance = delta.Length();
        var along = distance;
        if ((core.Flags & Directional) != 0)
        {
            along = Vector3.Dot(delta, new Vector3(world.M11, world.M12, world.M13));
            if (along < 0)
            {
                return false;
            }
        }

        var range = (float)core.Data5;
        if (distance > range)
        {
            return false;
        }

        var size = (ushort)core.Data4 / MathF.Max(distance, 1) * 64;
        var side = distance > 0 ? 1 - (along / distance) : 0;
        var intensity = (1 - (side * side)) * core.Data3;
        uint color;
        if ((core.Flags & Absolute) != 0)
        {
            var grey = Byte(intensity);
            color = 0xFF000000u | (grey << 16) | (grey << 8) | grey;
        }
        else
        {
            var light = unchecked((uint)core.Data0);
            color = 0xFF000000u | (Byte(((light >> 16) & 0xFF) * (4f / 255) * intensity) << 16)
                | (Byte(((light >> 8) & 0xFF) * (4f / 255) * intensity) << 8) | Byte((light & 0xFF) * (4f / 255) * intensity);
        }

        animation = new FlareAnimation(unchecked((short)(long)size), unchecked((short)(long)range), color, unchecked((uint)core.Data6));
        return true;
    }

    // (u64) of the product, at most 255; nothing below 0.
    private static uint Byte(float value) => value <= 0 ? 0 : (uint)Math.Min(255, (long)value);
}

/// <summary>A flare's animation state for one frame: anim0, anim1, COLORS0 and COLORS1.</summary>
public readonly record struct FlareAnimation(short Anim0, short Anim1, uint Colors0, uint Colors1);
