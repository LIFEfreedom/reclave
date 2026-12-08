using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;

namespace Reclave.Rendering;

/// <summary>FlameTounge/IceTounge (101288F0/10128C60): три шумовые пряди вдоль X носителя.</summary>
public sealed class TongueModel(bool ice = false) : ProceduralModel
{
    private readonly RibbonPoint[] _points = new RibbonPoint[255];
    private readonly string _texture = ice ? "BLIZZARD" : "INFERNO0";
    private IProceduralMaterials? _materials;
    private SurfaceMaterial? _material;

    protected override void OnCreate(string parameters) => AddTexture(_texture);

    public override Box3 Box(in ModelAnimation animation) =>
        new(new Vector3(-16, -16, -16), new Vector3(Math.Max(0, (int)animation.Anim0) + 24, 16, 16));

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var count = Points(animation, _points);
        if (count == 0) return;
        if (!ReferenceEquals(_materials, frame.Materials))
        {
            _materials = frame.Materials;
            _material = frame.Materials.Texture(_texture, (RasterMode)5);
        }
        frame.Geometry.Begin(_material, DrawPriority.TransparentAt(matrix.Translation), animation.Time0);
        frame.Geometry.Ribbon(_points.AsSpan(0, count), matrix, fadeAlongView: false);
    }

    internal static int Points(in ModelAnimation animation, Span<RibbonPoint> points)
    {
        var time = animation.Time0;
        var noiseTime = (float)(time * 3.0);
        var weights = CatmullRom((float)(noiseTime - (double)X87.Cell(noiseTime)));
        var total = Math.Min(255, 1 - X87.Truncate(animation.Anim0 * -0.0625));
        var tail = animation.Time1 == 0 ? 0 : total * (double)time / animation.Time1;
        var first = X87.Truncate(tail);
        var tailAlpha = X87.Truncate(255 - (tail - first) * 255);
        var head = animation.Attribute0 == 0 ? total : Math.Min(total, total * (double)time / animation.Attribute0);
        var last = X87.Truncate(head);
        var headAlpha = X87.Truncate((head - last) * 255);
        if (first < 0 || last - first < 3 || (last - first) * 3 > points.Length) return 0;
        var rgb = animation.Colors0 & 0xFFFFFF;
        var seed = (int)animation.Anim1;
        var count = 0;
        for (var strand = 0; strand < 3; strand++)
        {
            var scroll = (float)((MFloatRandom.GetRand(seed) * 0.5 - 3) * time);
            var v = (float)(MFloatRandom.GetRand(seed) + (double)scroll);
            seed += 2;
            for (var i = first; i < last; i++)
            {
                var index = i * 5 + strand * 20;
                var sideways = (float)((SmoothRandom(weights, index, noiseTime) - 0.5) * 8);
                var x = (float)((SmoothRandom(weights, index, noiseTime) - 0.5) * 16 + i * 16);
                var color = 0xFF000000u;
                if (i == first || i == last - 1) color = 0;
                if (i == first + 1) color = unchecked((uint)tailAlpha * (color >> 8)) & 0xFF000000;
                if (i == last - 2) color = unchecked((uint)headAlpha * (color >> 8)) & 0xFF000000;
                // Три координаты шума повторяются; вычисляемая оригиналом альфа не используется.
                var width = SmoothRandom(weights, index + 4, noiseTime);
                points[count++] = new RibbonPoint(new Vector3(x, sideways, sideways), rgb | color, (float)(width + width + 6), v);
            }
        }
        return count;
    }
}
