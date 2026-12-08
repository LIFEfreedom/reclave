using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;

namespace Reclave.Rendering;

/// <summary>GC:101009D0: три оболочки бликов вокруг предмета, границы упакованы в COLORS0…2.</summary>
public sealed class Glimmer2Model : ProceduralModel
{
    private readonly SpritePoint[] _points = new SpritePoint[60];
    private string _surface = "Glimmer2";

    protected override void OnCreate(string parameters)
    {
        if (parameters.Length > 0) _surface = parameters;
        AddSurface(_surface);
    }

    public override Box3 Box(in ModelAnimation animation) => new(
        new Vector3((short)animation.Colors0, (short)animation.Colors1, (short)animation.Colors2),
        new Vector3((short)(animation.Colors0 >> 16), (short)(animation.Colors1 >> 16), (short)(animation.Colors2 >> 16)));

    public override float BoundRadius(in ModelAnimation animation)
    {
        var box = Box(animation);
        var extent = Vector3.Max(Vector3.Abs(box.Min), Vector3.Abs(box.Max));
        return Math.Max(extent.X, Math.Max(extent.Y, extent.Z));
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var distance = Vector3.Distance(frame.View.Eye, matrix.Translation);
        var count = Points(animation, distance, _points);
        if (count == 0) return;
        var material = frame.Materials.Surface(_surface);
        frame.Geometry.Begin(material, new DrawPriority(true, material?.DrawOrder ?? 0, matrix.Translation), animation.Time0);
        frame.Geometry.Sprites(_points.AsSpan(0, count), matrix, SpriteFlags.Rotate | (distance > 150 ? SpriteFlags.Triangles : SpriteFlags.None));
    }

    internal static int Points(in ModelAnimation animation, float distance, Span<SpritePoint> points)
    {
        if (distance > 1000) return 0;
        var layers = (float)(2.99 - (distance <= 200 ? distance * (double)0.01f : (distance - 200.0) * .00125 + 2));
        if (layers <= 0) return 0;
        var min = new Vector3((short)animation.Colors0, (short)animation.Colors1, (short)animation.Colors2);
        var max = new Vector3((short)(animation.Colors0 >> 16), (short)(animation.Colors1 >> 16), (short)(animation.Colors2 >> 16));
        var center = (min + max) * .5f;
        var extent = Vector3.Max(max - center, new Vector3(2));
        Span<float> axes = [extent.X, extent.Y, extent.Z];
        axes.Sort();
        var size = (float)Math.Min(Math.Sqrt(axes[2] * (double)axes[1]) * .25, 1.75);
        Span<int> phases = [Phase(animation.Time0, 9830.4004f), Phase(animation.Time0, 12451.84f), Phase(animation.Time0, 13995.868f),
            Phase(animation.Time0, 9673.1133f), Phase(animation.Time0, 13998.489f), Phase(animation.Time0, 7602.1758f), Phase(animation.Time0, 112459.77f)];
        ReadOnlySpan<int> increments = [12137, 15172, 27191, 11172, 9191, 22472, 45472];
        var scale = .5f;
        var bright = .15000001f;
        var background = .34999999f;
        var count = 0;
        while (layers > 0)
        {
            var next = (float)(layers - 1.0);
            var weight = Math.Abs((double)layers) - Math.Abs((double)next) + 1;
            var peak = (float)(bright * weight * 127.5);
            var baseline = (float)(background * weight * 127.5);
            for (var i = 0; i < 20; i++)
            {
                var sine = (float)Sine(phases[6]);
                var alphaPhase = (sine + 1.0) * .5;
                var square = alphaPhase * alphaPhase;
                var alpha = X87.Fistp((float)(square * square * peak + baseline));
                var position = new Vector3(
                    (float)((Sine(phases[1]) + Sine(phases[0])) * extent.X * scale + center.X),
                    (float)((Sine(phases[2]) + Sine(phases[3])) * extent.Y * scale + center.Y),
                    (float)((Sine(phases[5]) + Sine(phases[4])) * extent.Z * scale + center.Z));
                points[count++] = new SpritePoint(position, .125f, (float)((sine * 4.0 + 10) * size), ((uint)alpha << 24) | 0xFFFFFF);
                for (var j = 0; j < phases.Length; j++) phases[j] += increments[j];
            }
            size = (float)(size * .5);
            scale = (float)(scale * 1.4);
            bright = (float)Math.Min(bright + (double).44999999f, 1);
            background = (float)Math.Max(background - .2, 0);
            layers = next;
        }
        return count;
    }

    private static int Phase(float time, float rate) => X87.Fistp((float)(time * (double)rate));

    private static double Sine(int phase)
    {
        var index = (phase >> 8) & 255;
        var a = MFloatRandom.Sine[index];
        return (MFloatRandom.Sine[(index + 1) & 255] - (double)a) * (phase & 255) * .00390625 + a;
    }
}
