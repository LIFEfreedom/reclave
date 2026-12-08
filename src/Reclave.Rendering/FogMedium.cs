using System.Numerics;
using Reclave.Formats.Surfaces;

namespace Reclave.Rendering;

/// <summary>
/// The fog of a fog medium (MEDIUMS with the fog flag) as the BSP fog of the original reads it
/// (WBSPFog.cpp; analysis/engine/fog-volumes.md): a layer whose thickness is 1 on
/// <see cref="Plane"/> and below it and falls linearly to 0 one attenuation above it, so
/// <c>thickness(p) = 1 − (n·p + d) · <see cref="InverseAttenuation"/></c>; <see cref="Density"/> scales
/// how much of it a unit of path holds, <see cref="Color"/> (ARGB) is what it shows. A
/// <see cref="Clip"/> medium (clipfog) counts only the path inside its own volume, an
/// <see cref="Additive"/> one (addfog) adds its colour instead of blending it.
/// </summary>
public readonly record struct FogMedium(Vector4 Plane, float Density, float InverseAttenuation, uint Color, bool Clip, bool Additive)
{
    private const float Inverse255 = 0.0039215689f;

    /// <summary>MEDIUM_FOGPLANE, MEDIUM_FOGDENSITY, 1 / MEDIUM_FOGATTENUATION (as stored), MEDIUM_FOGCOLOR and the flags.</summary>
    public static FogMedium From(in MediumDescription medium) => new(
        medium.FogPlane,
        medium.FogDensity,
        medium.FogAttenuation,
        medium.FogColor,
        (medium.Flags & (uint)MediumFlags.ClipFog) != 0,
        (medium.Flags & (uint)MediumFlags.AddFog) != 0);

    /// <summary>Height over the fog plane in attenuations: 0 on the plane, 1 at the top of the layer.</summary>
    public float Height(Vector3 point) =>
        ((Plane.X * point.X) + (Plane.Y * point.Y) + (Plane.Z * point.Z) + Plane.W) * InverseAttenuation;

    /// <summary>How thick the fog is at the point, unclamped: 1 − <see cref="Height"/>.</summary>
    public float Thickness(Vector3 point) => 1 - Height(point);

    /// <summary>
    /// The fog along the path from <paramref name="start"/> (a vertex) to <paramref name="end"/> (the eye,
    /// or the end of a piece of path): an end above the top of the layer moves down the path to the top
    /// (MXR.dll 100B7D80, and the linearnhf vertex program of D3D/vp.xrg alike), then the path's length
    /// times the mean of the thickness at both ends, clamped to [0, 1], times the density over 512.
    /// It is the texture coordinate the fog table is read at.
    /// </summary>
    public float Amount(Vector3 start, Vector3 end)
    {
        var startHeight = Height(start);
        var endHeight = Height(end);
        if (endHeight > 1)
        {
            var span = endHeight - startHeight;
            if (MathF.Abs(span) > 0.001f)
            {
                end = start + ((end - start) * ((1 - startHeight) / span));
            }
        }

        var length = Vector3.Distance(start, end);
        var mean = (Math.Clamp(Thickness(start), 0, 1) + Math.Clamp(Thickness(end), 0, 1)) * 0.5f;
        return length * mean * (Density * (1 / 512f));
    }

    /// <summary>
    /// The fog of a piece of path as the software fog stores it (100B7D80): the amount clamped to
    /// [0, 1] and cut to a byte in alpha, the medium's colour in RGB.
    /// </summary>
    public uint PathColor(Vector3 start, Vector3 end)
    {
        var alpha = (uint)(int)(Math.Clamp(Amount(start, end), 0, 1) * 255);
        return (alpha << 24) | (Color & 0xFFFFFF);
    }

    /// <summary>
    /// Two pieces of fog one after the other (100B6C40): <paramref name="vertexSide"/> nearer the vertex,
    /// <paramref name="eyeSide"/> nearer the eye. Each colour channel steps from the vertex side's toward
    /// the eye side's by at most the eye side's alpha, the alphas add up to 255; an eye side of alpha 0
    /// leaves the vertex side, one of alpha 255 replaces it.
    /// </summary>
    public static uint Combine(uint vertexSide, uint eyeSide)
    {
        var step = (int)(eyeSide >> 24);
        if (step == 0)
        {
            return vertexSide;
        }

        if (step == 255)
        {
            return eyeSide;
        }

        static int Channel(uint from, uint to, int shift, int step)
        {
            var a = (int)((from >> shift) & 0xFF);
            var difference = (int)((to >> shift) & 0xFF) - a;
            return a + Math.Clamp(difference, -step, step);
        }

        var alpha = Math.Min(255, (int)(vertexSide >> 24) + step);
        return ((uint)alpha << 24) | ((uint)Channel(vertexSide, eyeSide, 16, step) << 16) |
            ((uint)Channel(vertexSide, eyeSide, 8, step) << 8) | (uint)Channel(vertexSide, eyeSide, 0, step);
    }

    /// <summary>
    /// Where the software fog reads the fog table for a stored alpha (100B6F50): the centre of the
    /// alpha's place among the table's <paramref name="width"/> texels.
    /// </summary>
    public static float TableCoordinate(uint alpha, int width) =>
        ((alpha * Inverse255 * (width - 1)) + 0.5f) * (1f / width);
}
