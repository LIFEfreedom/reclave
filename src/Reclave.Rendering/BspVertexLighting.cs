using System.Numerics;
using Reclave.Formats.Worlds;

namespace Reclave.Rendering;

/// <summary>What one hardware light of the vertex pipeline is (CRC_Light types 0, 2 and 3 of RndrD3D8).</summary>
public enum VertexLightKind
{
    Point = 0,
    Parallel = 2,
    Ambient = 3,
}

/// <summary>
/// One hardware light: a point light's position and 1/range, a parallel light's vector; the colour
/// as the device takes it, bytes / 255.
/// </summary>
public readonly record struct VertexLight(VertexLightKind Kind, Vector3 Vector, float InverseRange, Vector3 Color);

/// <summary>
/// How the original lights a BSP model it draws without lightmaps (LIGHTINGMODE, ANIMATTR0 &gt; 0;
/// analysis/engine/client.md §LIGHTINGMODE): MXR.dll 1006B690 picks the dynamic lights that reach the
/// model — up to 32 for a model with lightmaps, 2 for one without, by the priority of 100DA320 —,
/// 100DB510 appends the world's light tree at the model's origin as a light of type 4, 100E8A80 turns
/// the list into device lights in its order (the tree light into a parallel and an ambient one) and
/// RndrD3D8 (10026280, the vertex pipeline D3D\vp.xrg) uses the first eight. The vertex colour is
/// the sum, clamped: a point light <c>c·max(0, N·L̂·max(0, 1 − d/r))</c>, a parallel one
/// <c>c·(N·D)</c> without a clamp of its own, an ambient one <c>c</c>.
/// </summary>
public static class BspVertexLighting
{
    /// <summary>Lights the vertex pipeline takes (RndrD3D8 10026280: at most eight).</summary>
    public const int DeviceLights = 8;

    /// <summary>Dynamic lights 1006B690 gathers for a model with lightmaps.</summary>
    public const int DynamicWithLightmaps = 32;

    /// <summary>Dynamic lights 1006B690 gathers for a model without lightmaps.</summary>
    public const int DynamicWithoutLightmaps = 2;

    /// <summary>The engine's light scale, variable 11, which the client sets to 0.5 (GameWorld.dll).</summary>
    public const float LightScale = 0.5f;

    /// <summary>
    /// The device lights of a model lit by <paramref name="dynamic"/> (as the selection left them, in
    /// the model's space) and the light tree's <paramref name="tree"/> (its direction in the model's
    /// space): the dynamic ones first, then the tree's parallel and ambient lights, the first
    /// <see cref="DeviceLights"/> of them. Returns how many it wrote.
    /// </summary>
    public static int Build(ReadOnlySpan<FlickerLight> dynamic, in BspLightSample tree, Span<VertexLight> result)
    {
        var count = 0;
        foreach (var light in dynamic)
        {
            if (count == result.Length || count == DeviceLights) return count;
            // The light's own byte colour (+44) as it is: the remake keeps it as bytes / 255 already.
            result[count++] = new VertexLight(VertexLightKind.Point, light.Position, 1 / light.Radius, light.Color);
        }

        var (parallel, ambient) = Tree(tree);
        if (count < Math.Min(result.Length, DeviceLights)) result[count++] = new VertexLight(VertexLightKind.Parallel, tree.Direction, 0, parallel);
        if (count < Math.Min(result.Length, DeviceLights)) result[count++] = new VertexLight(VertexLightKind.Ambient, default, 0, ambient);
        return count;
    }

    /// <summary>
    /// 100E8A80 for a light of type 4: with m the largest float channel and w the tree's ambient
    /// share, the scale s is <see cref="LightScale"/>, or 1.5 / (2·m·(2w + 1)) when 2·m·(2w + 1)·s
    /// passes 1.5; the parallel colour is the byte colour scaled by s and then by 2, the ambient one
    /// scaled by clamp(4·s·w, 0, 1), every byte truncated and held at 255 (100BCC00).
    /// </summary>
    public static (Vector3 Parallel, Vector3 Ambient) Tree(in BspLightSample tree)
    {
        var bytes = Bytes(tree.Color);
        var largest = Math.Max(tree.Color.X, Math.Max(tree.Color.Y, tree.Color.Z));
        var share = (tree.Intensity * 2) + 1.0;
        var peak = (largest * share * LightScale) + (largest * share * LightScale);
        var scale = peak > 1.5 ? LightScale / peak * 1.5 : LightScale;
        var ambient = scale * tree.Intensity * 4;
        ambient = (Math.Abs(ambient) - Math.Abs(ambient - 1) + 1) * 0.5;
        return (Byte(Scale(Scale(bytes, scale), 2)), Byte(Scale(bytes, ambient)));
    }

    /// <summary>The vertex colour of the lights at a vertex (the pipeline's diffuse, clamped).</summary>
    public static Vector3 Shade(ReadOnlySpan<VertexLight> lights, Vector3 position, Vector3 normal, bool dynamic = true)
    {
        var sum = Vector3.Zero;
        foreach (var light in lights)
        {
            switch (light.Kind)
            {
                case VertexLightKind.Point when dynamic:
                    var delta = light.Vector - position;
                    var distance = delta.Length();
                    var attenuation = Math.Max(0, 1 - (distance * light.InverseRange));
                    sum += light.Color * Math.Max(0, Vector3.Dot(normal, delta / Math.Max(distance, 1e-6f)) * attenuation);
                    break;
                case VertexLightKind.Parallel:
                    sum += light.Color * Vector3.Dot(normal, light.Vector);
                    break;
                case VertexLightKind.Ambient:
                    sum += light.Color;
                    break;
            }
        }

        return Vector3.Clamp(sum, Vector3.Zero, Vector3.One);
    }

    // 100DB510: each float channel times 255, truncated, held at 255.
    private static Vector3 Bytes(Vector3 color) => new(Truncate(color.X * 255.0), Truncate(color.Y * 255.0), Truncate(color.Z * 255.0));

    private static Vector3 Scale(Vector3 bytes, double scale) =>
        new(Truncate(bytes.X * scale), Truncate(bytes.Y * scale), Truncate(bytes.Z * scale));

    private static float Truncate(double value) => (float)Math.Clamp(Math.Truncate(value), 0, 255);

    private static Vector3 Byte(Vector3 bytes) => bytes / 255f;
}
