using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;

namespace Reclave.Rendering;

/// <summary>GC:100FFD00: искры бомбы, двадцать полос по пять точек с периодом 0,2 с.</summary>
public sealed class FuseSparksModel : ProceduralModel
{
    private readonly StripPoint[] _points = new StripPoint[100];

    protected override void OnCreate(string parameters)
    {
        Radius = 100;
        AddSurface("FuseSparks");
    }

    public override void RenderLights(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (animation.Time0 > 0)
            frame.Lights.Add(Flicker(animation, matrix.Translation, new Vector3(0.6f, 0.6f, 0.3f), new Vector3(0.1f), 30, 15));
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (animation.Time0 <= 0 || animation.Time1 <= 0 || animation.Time0 > animation.Time1) return;
        var count = Sparks(animation, matrix.Translation, _points);
        var surface = frame.Materials.Surface("FuseSparks");
        frame.Geometry.Begin(surface, new DrawPriority(true, surface?.DrawOrder ?? 0, matrix.Translation), animation.Time0);
        frame.Geometry.Strips(_points.AsSpan(0, count), Matrix4x4.Identity, StripFlags.None);
    }

    internal static int Sparks(in ModelAnimation animation, Vector3 center, Span<StripPoint> points)
    {
        if (animation.Time0 == 0) return 0;
        var seed = (int)animation.Anim0;
        var count = 0;
        for (var i = 0; i < 20; i++)
        {
            var azimuth = MFloatRandom.GetRand(seed + 1) * 2 * Math.PI;
            var elevation = MFloatRandom.GetRand(seed) * 2 * Math.PI;
            var c = Math.Cos(elevation);
            var direction = new Vector3((float)(Math.Cos(azimuth) * c), (float)(Math.Sin(azimuth) * c), (float)Math.Sin(elevation));
            var phase = ((MFloatRandom.GetRand(seed + 2) * 0.2 + animation.Time0) % 0.2000000029802322) * 4.999999925494195;
            seed += 3;
            var distance = (float)(phase * 10);
            var color = ((uint)X87.Truncate((1 - phase) * 255) << 24) | 0xFFFFFF;
            for (var j = 0; j < 5; j++)
            {
                var v = j * 0.25;
                var d = Math.Max(0, distance - v * 5);
                var offset = new Vector3((float)(direction.X * d), (float)(direction.Y * d), (float)(direction.Z * d));
                points[count++] = new StripPoint(offset + center, color, (float)Math.Sin(v * Math.PI), (float)v, j == 0 ? StripPoint.Break : 0);
            }
        }
        return count;
    }
}
