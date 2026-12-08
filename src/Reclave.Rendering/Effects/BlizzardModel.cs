using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;

namespace Reclave.Rendering;

/// <summary>GC:10129220/10128FD0: спираль метели и пятьдесят коротких молний.</summary>
public sealed class BlizzardModel : ProceduralModel
{
    private readonly RibbonPoint[] _ribbon = new RibbonPoint[80];
    private readonly RayPoint[] _rays = new RayPoint[50];
    private readonly FlickerLight[] _lights = new FlickerLight[2];

    protected override void OnCreate(string parameters)
    {
        Radius = 128;
        FadeTime = 0.5f;
        AddTexture("BLIZZARD");
        AddTexture("LIGHTNING2");
    }

    public override Box3 Box(in ModelAnimation animation) => new(new Vector3(-208, -208, -48), new Vector3(208, 208, 224));

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var fade = Fade(animation);
        if (fade <= 0) return;
        var count = Lightning(animation.Time0, fade, Color(frame, matrix.Translation + new Vector3(0, 0, 50), 0xC0C0FF), _rays);
        frame.Geometry.Begin(frame.Materials.Texture("LIGHTNING2", (RasterMode)5), DrawPriority.TransparentAt(matrix.Translation), animation.Time0);
        frame.Geometry.Rays(_rays.AsSpan(0, count), matrix);
        if (fade * 200 < 10) return;
        count = Spiral(animation.Time0, fade, Color(frame, matrix.Translation + new Vector3(0, 0, 98), 0xA0A0FF), _ribbon);
        frame.Geometry.Begin(frame.Materials.Texture("BLIZZARD", (RasterMode)5), DrawPriority.TransparentAt(matrix.Translation), animation.Time0);
        frame.Geometry.Ribbon(_ribbon.AsSpan(0, count), matrix, fadeAlongView: true);
    }

    private uint Color(ProceduralFrame frame, Vector3 position, uint bias)
    {
        if (frame.Light is null) return bias;
        var light = frame.Light(position);
        var count = frame.Lights.Select(position, Radius, _lights);
        for (var i = 0; i < count; i++)
            light += _lights[i].Color * Math.Max(0, 1 - Vector3.Distance(position, _lights[i].Position) / _lights[i].Radius);
        static uint Channel(float value, uint factor) => (uint)Math.Clamp((int)(value * 255), 0, 255) * factor >> 8;
        return (Channel(light.X, (bias >> 16) & 255) << 16) | (Channel(light.Y, (bias >> 8) & 255) << 8) | Channel(light.Z, bias & 255);
    }

    internal static int Lightning(float time, float fade, uint rgb, Span<RayPoint> points)
    {
        var phase = (float)(50.0 * time * (double)3.3333333f);
        var cell = X87.Cell(phase) + 1;
        var fraction = (float)((phase - (double)cell) * 0.019999999552965164);
        for (var i = 0; i < 50; i++)
        {
            var seed = 4 * (i + cell);
            var value = 1 - i * (double)0.02f + fraction;
            var v = (float)value;
            var alpha = unchecked((uint)X87.Truncate((v - value * v) * fade * 1020));
            var color = rgb | (alpha << 24);
            var position = new Vector3((float)((MFloatRandom.GetRand(seed) - 0.5) * 160), (float)((MFloatRandom.GetRand(seed + 1) - 0.5) * 160), (float)(140 - v * 140.0));
            points[i] = new RayPoint(position, new Vector3(0, 0, -16), 2, color, color);
        }
        return 50;
    }

    internal static int Spiral(float time, float fade, uint rgb, Span<RibbonPoint> points)
    {
        var angle = (float)(2.5132742f * (double)time);
        var halfTime = (float)(time * 0.5);
        var radius = 160f;
        var width = 48f;
        var strength = (float)(fade * 200.0);
        for (var i = 0; i < 80; i++)
        {
            var sample = X87.Fistp(angle * 10430.37835047045);
            var position = new Vector3((float)(Sine(sample) * radius), (float)(Sine(sample + 16384) * radius), (float)((MFloatRandom.GetRand(i) - 0.5) * 56 + 120));
            var alpha = unchecked((uint)X87.Truncate(i * (double)strength * 0.0125 + 55));
            points[i] = new RibbonPoint(position, rgb | (alpha << 24), width, (float)(i * 0.2));
            var next = X87.Fistp((i * (double)0.1f + halfTime) * 10430.37835047045);
            angle = (float)(Sine(next) * (double)0.1f + angle + (double)0.62831855f);
            radius = (float)(radius - 2.0);
            width = (float)(width - (double)0.075f);
        }
        return 80;
    }

    private static double Sine(int phase)
    {
        var index = (phase >> 8) & 255;
        var a = MFloatRandom.Sine[index];
        return ((MFloatRandom.Sine[(index + 1) & 255] - (double)a) * (phase & 255) * 0.00390625) + a;
    }
}
