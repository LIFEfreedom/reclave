using Reclave.Formats.Skies;
using Microsoft.Xna.Framework;

namespace Reclave.Rendering;

/// <summary>A quad of the sky in camera-relative space; <see cref="Frame"/> picks a texture of a list (box faces).</summary>
public readonly record struct SkyQuad(Vector3 A, Vector3 B, Vector3 C, Vector3 D, Vector2 UvA, Vector2 UvB, Vector2 UvC, Vector2 UvD, int Frame);

/// <summary>
/// Geometry of the sky layer kinds, centred on the camera, following CXR_Model_Sky (MXR.dll; see
/// analysis/formats/sky.md): envbox 10074260, sky plane 10074F00, box 100739B0 with the cube
/// faces of 100749D0.
/// </summary>
public static class SkyGeometry
{
    /// <summary>Half size of the envbox and the box; any size works since the sky ignores depth.</summary>
    public const float BoxSize = 256f;

    // Cube faces as (forward, right, down) of 100749D0: face i shows texture i of the list.
    private static readonly (Vector3 Forward, Vector3 Right, Vector3 Down)[] Faces =
    [
        (Vector3.UnitX, -Vector3.UnitY, -Vector3.UnitZ),
        (-Vector3.UnitY, -Vector3.UnitX, -Vector3.UnitZ),
        (-Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ),
        (Vector3.UnitY, Vector3.UnitX, -Vector3.UnitZ),
        (Vector3.UnitZ, -Vector3.UnitY, Vector3.UnitX),
        (-Vector3.UnitZ, -Vector3.UnitY, -Vector3.UnitX),
    ];

    /// <summary>ReviewV2 №151: квады в буфер вызывающего (их не больше шести) — без итераторов и аллокаций на кадр.</summary>
    public static int Build(SkyLayerType type, SkyLayerKey key, float time, Span<SkyQuad> quads) => type switch
    {
        SkyLayerType.Box => Box(quads),
        SkyLayerType.EnvBox => EnvBox(key, quads),
        SkyLayerType.Sky => Plane(key, time, quads),
        _ => 0,
    };

    // Face i of the cube: forward·s + right·x + down·y for x, y in [-s, s], UV (x/s + 1)/2, (y/s + 1)/2.
    private static int Box(Span<SkyQuad> quads)
    {
        for (var i = 0; i < Faces.Length; i++)
        {
            quads[i] = Face(i, i, 1f, 0f);
        }
        return Faces.Length;
    }

    // The fill box: all six faces (flag 1: without the bottom); the texture repeats params[0] times.
    private static int EnvBox(SkyLayerKey key, Span<SkyQuad> quads)
    {
        var repeat = Math.Max(1f, MathF.Truncate(key.Parameters.X));
        var n = 0;
        for (var i = 0; i < Faces.Length; i++)
        {
            if ((key.Flags & 1) != 0 && i == 5)
            {
                continue;
            }

            quads[n++] = Face(i, 0, repeat, 0f);
        }
        return n;
    }

    // A square at height params[0] with half size params[1]; the texture spans it params[2] times and
    // scrolls by params[3] per second along both axes.
    private static int Plane(SkyLayerKey key, float time, Span<SkyQuad> quads)
    {
        var height = key.Parameters.X;
        var size = key.Parameters.Y;
        var repeat = key.Parameters.Z == 0 ? 1f : key.Parameters.Z;
        var scroll = key.Parameters.W * time;
        scroll -= MathF.Floor(scroll);
        quads[0] = new SkyQuad(
            new Vector3(-size, -size, height),
            new Vector3(size, -size, height),
            new Vector3(size, size, height),
            new Vector3(-size, size, height),
            new Vector2(scroll, scroll),
            new Vector2(repeat + scroll, scroll),
            new Vector2(repeat + scroll, repeat + scroll),
            new Vector2(scroll, repeat + scroll),
            0);
        return 1;
    }

    private static SkyQuad Face(int face, int frame, float repeat, float offset)
    {
        var (forward, right, down) = Faces[face];
        var centre = forward * BoxSize;
        var r = right * BoxSize;
        var d = down * BoxSize;
        return new SkyQuad(
            centre - r - d,
            centre + r - d,
            centre + r + d,
            centre - r + d,
            new Vector2(offset, offset),
            new Vector2(repeat + offset, offset),
            new Vector2(repeat + offset, repeat + offset),
            new Vector2(offset, repeat + offset),
            frame);
    }
}
