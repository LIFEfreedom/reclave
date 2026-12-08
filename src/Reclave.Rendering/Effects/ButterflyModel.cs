using System.Numerics;
using Reclave.Engine.Client;

namespace Reclave.Rendering;

/// <summary>
/// The original's CXR_Model_Butterfly (GameClasses.dll, class "Butterfly": creation 100EDD40, frame
/// 100EE340 → 100EDDC0; analysis/work/stage57/research-butterfly-spec.md): a body along X and two wings,
/// six vertices, both sides drawn, in the surface of the parameter string (Butterfly05 without one).
/// anim0 is the size S (the client's model_butterfly gives 10) and time0 the wings' phase: they rise by
/// 0.48 · π · time0 from flat. The colour is the light of the world at the model × 1.7 (the original's
/// lights and light volumes, 1016C2B0; the remake's <see cref="ProceduralFrame.Light"/> until №31),
/// alpha 255. The radius is written from S at every frame: √(h² + h² + S²) / 2, h = S / 2.
/// </summary>
public sealed class ButterflyModel : ProceduralModel
{
    /// <summary>The surface without a parameter string (100EDD40).</summary>
    public const string DefaultSurface = "Butterfly05";

    private const float LightScale = 1.7f;

    private SurfaceMaterial? _material;
    private IProceduralMaterials? _materials;

    public string Surface { get; private set; } = DefaultSurface;

    public override float BoundRadius(in ModelAnimation animation)
    {
        var size = (float)animation.Anim0;
        var half = size * 0.5f;
        return (float)(Math.Sqrt((half * (double)half) + (half * (double)half) + (size * (double)size)) * 0.5);
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (!ReferenceEquals(_materials, frame.Materials))
        {
            _materials = frame.Materials;
            _material = frame.Materials.Surface(Surface);
        }

        var light = frame.Light?.Invoke(matrix.Translation) ?? Vector3.One;
        var color = 0xFF000000u | (Channel(light.X) << 16) | (Channel(light.Y) << 8) | Channel(light.Z);
        var geometry = frame.Geometry;
        geometry.Begin(_material, new DrawPriority(_material?.Transparent ?? false, _material?.DrawOrder ?? 0, matrix.Translation), (int)animation.Time0);
        Build(geometry, animation, matrix, color);
    }

    protected override void OnCreate(string parameters)
    {
        if (parameters.Length > 0)
        {
            Surface = parameters;
        }

        AddSurface(Surface);
    }

    /// <summary>100EDDC0: the six vertices and four triangles at <paramref name="matrix"/>.</summary>
    internal static void Build(DynamicGeometry geometry, in ModelAnimation animation, in Matrix4x4 matrix, uint color)
    {
        var size = (float)animation.Anim0;
        var half = size * 0.5f;
        var angle = animation.Time0 * (double)0.47999999f * Math.PI;
        var c = (float)(Math.Cos(angle) * size * 0.5);
        var s = (float)(Math.Sin(angle) * half);
        var q = half * 0.5f;
        var first = geometry.Reserve(6);
        geometry.Vertex(Vector3.Transform(new Vector3(q, 0, 0), matrix), new Vector2(0, 0), color);
        geometry.Vertex(Vector3.Transform(new Vector3(q, c, s), matrix), new Vector2(1, 0), color);
        geometry.Vertex(Vector3.Transform(new Vector3(-q, c, s), matrix), new Vector2(1, 1), color);
        geometry.Vertex(Vector3.Transform(new Vector3(-q, 0, 0), matrix), new Vector2(0, 1), color);
        geometry.Vertex(Vector3.Transform(new Vector3(-q, -c, s), matrix), new Vector2(1, 1), color);
        geometry.Vertex(Vector3.Transform(new Vector3(q, -c, s), matrix), new Vector2(1, 0), color);
        geometry.Triangle(first, first + 1, first + 2);
        geometry.Triangle(first + 2, first + 3, first);
        geometry.Triangle(first, first + 3, first + 4);
        geometry.Triangle(first + 4, first + 5, first);
    }

    // The light × 1.7 clamped to 0…255 and truncated (SIMD_ConvertRGB).
    private static uint Channel(float light) => (uint)Math.Clamp(light * LightScale * 255, 0, 255);
}
