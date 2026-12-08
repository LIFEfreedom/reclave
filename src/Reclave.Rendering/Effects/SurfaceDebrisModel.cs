using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;

namespace Reclave.Rendering;

/// <summary>GC:100F4F60: десять коротких искр по четыре точки после удара.</summary>
public sealed class SurfaceDebrisModel : ProceduralModel
{
    private readonly StripPoint[] _points = new StripPoint[40];
    protected override void OnCreate(string parameters) { Radius = 512; AddSurface("DebrisSparks01"); }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (animation.ClientData is not DebrisTrails || animation.Time0 < 0 || animation.Time0 * (double)3.3333333f > 1) return;
        var count = Sparks(animation, frame.View.Depth(matrix.Translation), _points);
        var material = frame.Materials.Surface("DebrisSparks01");
        frame.Geometry.Begin(material, new DrawPriority(true, material?.DrawOrder ?? 0, matrix.Translation), animation.Time0);
        frame.Geometry.Strips(_points.AsSpan(0, count), matrix, StripFlags.None);
    }

    internal static int Sparks(in ModelAnimation animation, float depth, Span<StripPoint> points)
    {
        var phase = (float)(animation.Time0 * (double)3.3333333f);
        var width = (float)(depth * (double)0.0033333334f + 0.5);
        var distance = (float)(phase * 30.0);
        var color = ((uint)X87.Truncate((1 - (double)phase) * 255) << 24) | 0xFFFFFF;
        var seed = (int)animation.Anim0;
        var count = 0;
        for (var i = 0; i < 10; i++)
        {
            var direction = new Vector3((float)(MFloatRandom.GetRand(seed++) - 0.2), (float)((MFloatRandom.GetRand(seed++) - 0.5) * (double)0.4f), (float)(MFloatRandom.GetRand(seed++) - 0.5));
            var length = Math.Sqrt((double)direction.X * direction.X + (double)direction.Y * direction.Y + (double)direction.Z * direction.Z);
            if (length > 0) direction *= (float)(1 / length);
            for (var j = 0; j < 4; j++)
            {
                var v = (float)(j * (double)0.33333334f);
                var d = Math.Max(0, distance - (MFloatRandom.GetRand(seed++) + 1.0) * 10 * v);
                var p = new Vector3((float)(direction.X * d), (float)(direction.Y * d), (float)(direction.Z * d));
                points[count++] = new StripPoint(p, color, (float)(Math.Sin(v * Math.PI) * width), j, j == 0 ? StripPoint.Break : 0);
            }
        }
        return count;
    }
}
