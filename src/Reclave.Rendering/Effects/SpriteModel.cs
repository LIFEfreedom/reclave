using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Rendering;

/// <summary>
/// The original's CXR_Model_Sprite (MXR.dll, class "Sprite": creation 10072480, drawing 10072610;
/// analysis/work/stage57/research-leaf-dust-sprite-electric.md §3): one quad facing the camera at the
/// model's place in the surface of "surface[,size]", 2 · anim0 across (the size, 128, when anim0 is 0)
/// growing by anim1 a second, turned by ANIMATTR0 + ANIMATTR1 · time turns, coloured COLORS0. It draws
/// at the fixed priority 15, before the transparent geometry sorted by depth. The original's box is a
/// quarter of the quad; the remake's is the quad (Р15 of part 5.7, row 10, culling only).
/// </summary>
public sealed class SpriteModel : ProceduralModel
{
    /// <summary>The size without anim0 (10072480).</summary>
    public const float DefaultSize = 128;

    private const float Priority = 15;

    private readonly SpritePoint[] _sprite = new SpritePoint[1];
    private SurfaceMaterial? _material;
    private IProceduralMaterials? _materials;

    public string Surface { get; private set; } = "";

    public float Size { get; private set; } = DefaultSize;

    // 10071BF0: anim0 · √½, 0 for anim0 0.
    public override float BoundRadius(in ModelAnimation animation) => (float)(animation.Anim0 * 0.70710678118655);

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (!ReferenceEquals(_materials, frame.Materials))
        {
            _materials = frame.Materials;
            _material = frame.Materials.Surface(Surface);
        }

        if (_material is null)
        {
            return;
        }

        _sprite[0] = Sprite(animation, Size);
        var geometry = frame.Geometry;
        geometry.Begin(_material, new DrawPriority(false, Priority, matrix.Translation), animation.Time0);
        geometry.Sprites(_sprite, Matrix4x4.CreateTranslation(matrix.Translation), SpriteFlags.Rotate);
    }

    protected override void OnCreate(string parameters)
    {
        var comma = parameters.IndexOf(',', StringComparison.Ordinal);
        Surface = comma < 0 ? parameters : parameters[..comma];
        if (comma >= 0 && comma + 1 < parameters.Length)
        {
            var rest = parameters[(comma + 1)..];
            var next = rest.IndexOf(',', StringComparison.Ordinal);
            Size = ObjectPlacement.ParseFloat(next < 0 ? rest : rest[..next]);
        }

        AddSurface(Surface);
    }

    /// <summary>10072610's one record, at the model's place (the record's position is the origin).</summary>
    internal static SpritePoint Sprite(in ModelAnimation animation, float size)
    {
        var across = animation.Anim0 + (double)animation.Anim0;
        if (across == 0)
        {
            across = size;
        }

        var time = animation.Time0;
        return new SpritePoint(
            Vector3.Zero,
            (float)((animation.Attribute1 * (double)time) + animation.Attribute0),
            (float)(across + (animation.Anim1 * (double)time)),
            animation.Colors0);
    }
}
