using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Rendering;

/// <summary>InstantTrail (GC:10101630/101018B0): луч вдоль −X с сегментами и временным затуханием.</summary>
public sealed class InstantTrailModel : ProceduralModel
{
    public static readonly ImmutableArray<string> FlagNames = ["alignfade", "fadeedges"];
    private readonly StripPoint[] _points = new StripPoint[255];
    private float _repeatLength;
    private int _segments = 1;
    private float _segmentLength;
    private float _duration;
    private float _fadeIn;
    private float _fadeOut;
    public string Surface { get; private set; } = "";
    public float Width { get; private set; } = 20;
    public int Flags { get; private set; }

    protected override void OnCreate(string parameters)
    {
        EvaluateKeys(parameters);
        AddSurface(Surface);
    }

    protected override void OnEvaluateKey(in ProceduralModelParameter parameter)
    {
        var value = parameter.Value;
        switch (parameter.Key)
        {
            case "SURFACE": Surface = value; break;
            case "WIDTH": Width = ObjectPlacement.ParseFloat(value); break;
            case "TEXREPLEN": _repeatLength = ObjectPlacement.ParseFloat(value); break;
            case "SEGMENTS": _segments = KeyFlags.Number(value); _segmentLength = 0; break;
            case "SEGLEN": _segmentLength = KeyFlags.Number(value); _segments = 0; break;
            case "DURATION": _duration = ObjectPlacement.ParseFloat(value); break;
            case "FADEINTIME": _fadeIn = ObjectPlacement.ParseFloat(value); break;
            case "FADEOUTTIME": _fadeOut = ObjectPlacement.ParseFloat(value); break;
            case "FLAGS": Flags = KeyFlags.Parse(value, FlagNames); break;
        }
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var count = Points(animation, matrix, _points);
        var material = frame.Materials.Surface(Surface);
        frame.Geometry.Begin(material, new DrawPriority(true, material?.DrawOrder ?? 0, matrix.Translation), animation.Time0);
        frame.Geometry.Strips(_points.AsSpan(0, count), Matrix4x4.Identity, (Flags & 1) != 0 ? StripFlags.AlignFade : StripFlags.None);
    }

    internal int Points(in ModelAnimation animation, in Matrix4x4 matrix, Span<StripPoint> points)
    {
        var time = animation.Time0;
        var remaining = _duration - time;
        double fade = time <= 0 ? 0 : time >= _fadeIn ? 1 : time / (double)_fadeIn;
        if (_duration > 0) fade = Math.Min(fade, remaining <= 0 ? 0 : remaining >= _fadeOut ? 1 : remaining / (double)_fadeOut);
        if (fade == 0) return 0;
        var length = (float)(animation.Anim1 * 0.1);
        if (length == 0) return 0;
        var segments = _segmentLength > 0 ? X87.Truncate(length / (double)_segmentLength) : _segments;
        if ((Flags & 2) != 0) segments = Math.Max(segments, 4);
        // 101018B0 допускает 256 точек, но построитель полос 10172110 отвергает их.
        if (segments >= 255) return 0;
        var count = Math.Clamp(segments + 1, 0, 255);
        var repeat = _repeatLength == 0 ? length : _repeatLength;
        var axis = new Vector3(-matrix.M11, -matrix.M12, -matrix.M13);
        for (var i = 0; i < count; i++)
        {
            var t = (float)(i / (double)count);
            var point = (axis * length * (1 - t)) + matrix.Translation;
            var alpha = (Flags & 2) != 0 && (i == 0 || i == count - 1) ? 0 : fade;
            var color = ((uint)X87.Truncate(alpha * 255) << 24) | 0xFFFFFF;
            points[i] = new StripPoint(point, color, Width, (float)(t * (double)length / repeat), i == 0 ? StripPoint.Break : 0);
        }

        return count;
    }
}
