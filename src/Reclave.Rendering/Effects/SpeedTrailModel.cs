using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Registry;

namespace Reclave.Rendering;

/// <summary>SpeedTrail, GC:1011FD00/1011FEC0/10120180: 40 выборок истории движения.</summary>
public sealed class SpeedTrailModel : ProceduralModel
{
    public static readonly ImmutableArray<string> FlagNames = ["alignfade", "tailfade", "speedfade", "texfit", "texlock"];
    private readonly StripPoint[] _points = new StripPoint[40];
    public string Surface { get; private set; } = "FuseSparks";
    public float Duration { get; private set; } = 2;
    public float Width { get; private set; } = 5;
    public int Flags { get; private set; }

    public override IModelInstance CreateInstance(in ModelInstanceRequest request) => new TrailHistory(Duration * 0.06666667f);
    public override Box3 Box(in ModelAnimation animation, in Matrix4x4 matrix) =>
        animation.Instance is TrailHistory history ? history.Box(matrix, Width) : base.Box(animation);

    protected override void OnCreate(string parameters)
    {
        EvaluateKeys(parameters);
        AddSurface(Surface);
    }

    protected override void OnEvaluateKey(in ProceduralModelParameter parameter)
    {
        switch (parameter.Key)
        {
            case "SURFACE" or "0": Surface = parameter.Value; break;
            case "DURATION" or "1": Duration = ObjectPlacement.ParseFloat(parameter.Value); break;
            case "WIDTH" or "2": Width = ObjectPlacement.ParseFloat(parameter.Value); break;
            case "FLAGS" or "3": Flags = KeyFlags.Parse(parameter.Value, FlagNames); break;
        }
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (animation.Instance is not TrailHistory history)
        {
            return;
        }

        history.Push(matrix, animation.Time0, animation.Colors3);
        var count = Points(animation, history, _points);
        var material = frame.Materials.Surface(Surface);
        frame.Geometry.Begin(material, new DrawPriority(true, material?.DrawOrder ?? 0, matrix.Translation), animation.Time0);
        frame.Geometry.Strips(_points.AsSpan(0, count), Matrix4x4.Identity, (Flags & 1) != 0 ? StripFlags.AlignFade : StripFlags.None);
    }

    internal int Points(in ModelAnimation animation, TrailHistory history, Span<StripPoint> points)
    {
        var count = 0;
        for (var i = 0; i < 40; i++)
        {
            var s = (float)(i * 0.025);
            var time = (float)(animation.Time0 - (Math.Min(Duration, (double)animation.Time0) * s));
            if (!history.TrySample(time, out var matrix, out var distance, out _))
            {
                return 0;
            }

            var alpha = (Flags & 2) != 0 ? (float)(1 - (double)s) : 1;
            if (i is 0 or 39) alpha = 0;
            if ((Flags & 4) != 0 && distance < 10) alpha = (float)(distance * (double)alpha * 0.1);
            var color = ((uint)X87.Truncate(alpha * 255.0) << 24) | 0xFFFFFF;
            var v = (Flags & 8) != 0 ? (float)(time / (double)Duration) : time;
            if (!float.IsFinite(v)) return 0;
            points[count++] = new StripPoint(matrix.Translation, color, Width, v, i == 0 ? StripPoint.Break : 0);
        }

        return count;
    }
}
