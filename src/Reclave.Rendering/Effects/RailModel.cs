using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Surfaces;

namespace Reclave.Rendering;

/// <summary>Rail (GC:101285D0): три шумовые пряди луча вдоль +X, длина задаётся Anim0.</summary>
public sealed class RailModel : ProceduralModel
{
    public const string Texture = "B_TRAIL01";
    private readonly RibbonPoint[] _points = new RibbonPoint[255];

    public override void RenderLights(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix) =>
        frame.Lights.Add(Flicker(animation, matrix.Translation, new Vector3(0.8f), new Vector3(0.2f), 128, 0));

    protected override void OnCreate(string parameters)
    {
        Radius = 512;
        FadeTime = 0.2f;
        AddTexture(Texture);
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (Fade(animation, 0.5f) * (animation.Colors0 * 2.3283064e-10) <= 0) return;
        var material = frame.Materials.Texture(Texture, RasterMode.AlphaAdd);
        for (var strand = 0; strand < 3; strand++)
        {
            var count = Points(animation, strand, _points);
            frame.Geometry.Begin(material, DrawPriority.TransparentAt(matrix.Translation), animation.Time0);
            frame.Geometry.Ribbon(_points.AsSpan(0, count), matrix, fadeAlongView: false);
        }
    }

    internal static int Points(in ModelAnimation animation, int strand, Span<RibbonPoint> points)
    {
        var count = Math.Clamp(X87.Truncate(animation.Anim0 * 0.125), 0, 255);
        var amplitude = (float)((animation.Time0 + 1.0) * 3 + strand);
        var seed = animation.Anim0 + strand * 1000;
        for (var i = 0; i < count; i++)
        {
            var beta = Math.Clamp((float)((animation.Time0 - i * 0.0020000001) * 3), 0, 1);
            var alpha = (float)((beta - beta * (double)beta) * 4 * 255);
            var color = (animation.Colors0 & 0xFFFFFF) | ((uint)X87.Truncate(alpha) << 24);
            if (i == 0 || i == count - 1) color &= 0xFFFFFF;
            var phase = (float)(i * (double)0.2f);
            var cell = X87.Truncate(phase);
            var r = MFloatRandom.GetRand(seed + cell);
            var noise = (MFloatRandom.GetRand(seed + cell + 1) - (double)r) * (phase - (double)cell) + r;
            var angle = (float)(noise * 2 * Math.PI);
            // Прямой FISTP при штатном CW: ближайшее чётное, в отличие от __ftol2.
            var index = (int)Math.Round(angle * 10430.37835047045);
            var high = (ushort)index >> 8;
            var low = (byte)index * 0.00390625;
            var table = MFloatRandom.Sine;
            var sin = ((table[(byte)(high + 1)] - (double)table[high]) * low + table[high]) * amplitude;
            var cos = ((table[(byte)(high + 65)] - (double)table[(byte)(high + 64)]) * low + table[(byte)(high + 64)]) * amplitude;
            points[i] = new RibbonPoint(new Vector3(i * 8, (float)sin, (float)cos), color, 2, 0);
        }
        return count;
    }
}
