using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;

namespace Reclave.Rendering;

/// <summary>GC:100FE300: атлас огня и дыма, вспышка и короткие следы обломков.</summary>
public sealed class ExplosionModel : ProceduralModel
{
    private readonly SpritePoint[] _points = new SpritePoint[450];
    private readonly float[] _phases = new float[450];
    private readonly Vector3[] _trails = new Vector3[100];
    private readonly float[] _times = new float[10];
    private readonly float[] _curves = new float[9];
    private static readonly Vector2[] RadiusKeys = [new(0, 0), new(.05f, .4f), new(.1f, .7f), new(.2f, 1), new(.5f, 1.5f), new(1, 2)];
    private static readonly Vector2[] SizeKeys = [new(0, 0), new(.05f, .4f), new(.1f, .7f), new(.2f, .95f), new(.5f, 1.2f), new(1, 1.5f)];
    private static readonly Vector2[] AlphaKeys = [new(0, 1), new(.4f, .6f), new(.6f, .25f), new(.8f, .1f), new(1, 0)];
    private static readonly Vector2[] AlphaSpreadKeys = [new(.8f, .3f), new(1, 0)];
    private static readonly Vector2[] DebrisAlphaKeys = [new(0, 1), new(.6f, .4f), new(1, 0)];
    private static readonly Vector2[] FlashSizeKeys = [new(0, 0), new(.5f, 1), new(1, 0)];
    private static readonly Vector2[] FlashAlphaKeys = [new(0, 1), new(.5f, .8f), new(1, 0)];

    protected override void OnCreate(string parameters)
    {
        AddSurface("ExplosionFlash");
        AddSurface("ExplosionFire");
        AddSurface("ExplosionSmoke");
    }

    // As an int: Math.Abs throws for the least short, and a world or the host may send it.
    public override float BoundRadius(in ModelAnimation animation) => Math.Abs((int)animation.Anim1) * 2f;
    public override Box3 Box(in ModelAnimation animation) => new(new Vector3(-BoundRadius(animation)), new Vector3(BoundRadius(animation)));

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (animation.Time1 <= 0 || animation.Time0 < 0 || animation.Time0 >= animation.Time1) return;
        var time = WarpedTime(animation);
        Curves((float)((double)time / animation.Time1), _curves);
        var size = animation.Anim1 * .5f;
        var center = matrix.Translation + new Vector3(0, 0, (float)(size * (double).15f));
        var count = Puffs(animation, center, _curves, _points, _phases);
        var trailCount = Trails(animation, center, size, _trails, _times);
        count += Debris(animation, time, size, _curves[6], trailCount, _trails, _times, _points.AsSpan(count), _phases.AsSpan(count));
        DrawAtlas(frame, animation.Time0, center, count, fire: true);
        DrawAtlas(frame, animation.Time0, center, count, fire: false);
        frame.Geometry.Begin(frame.Materials.Surface("ExplosionFlash"), new DrawPriority(true, 9999, center), animation.Time0);
        Span<SpritePoint> flash = stackalloc SpritePoint[1];
        flash[0] = new SpritePoint(center, 0, (float)(_curves[7] * (double)size * 3), ((uint)X87.Truncate(_curves[8] * 178.5) << 24) | 0xFFFFFF);
        frame.Geometry.Sprites(flash, Matrix4x4.Identity, SpriteFlags.None);
    }

    private void DrawAtlas(ProceduralFrame frame, float time, Vector3 center, int count, bool fire)
    {
        var material = frame.Materials.Surface(fire ? "ExplosionFire" : "ExplosionSmoke");
        frame.Geometry.Begin(material, DrawPriority.TransparentAt(center), time);
        var right = frame.View.Right;
        var down = -frame.View.Up;
        for (var i = 0; i < count; i++)
        {
            var f = _phases[i];
            if (fire ? f >= .4f : f <= .3f) continue;
            var p = _points[i];
            var fade = fire ? f <= .2f ? 1 : 1 - (f - .2) * 5 : f >= .5f ? 1 : (f - (double).3f) * (double)5.0000005f;
            var alpha = (uint)Math.Clamp(X87.Truncate((p.Color >> 24) * fade), 0, 255);
            var color = (alpha << 24) | 0xFFFFFF;
            var s = (float)Math.Sin(p.Rotation);
            var c = (float)Math.Cos(p.Rotation);
            var a = (right * c - down * s) * (p.Size * .5f);
            var b = (right * s + down * c) * (p.Size * .5f);
            var cell = Math.Clamp(X87.Truncate(f * 31.0), 0, 31);
            var uv = new Vector2(cell % 4 * .25f, cell / 4 * .125f);
            frame.Geometry.Reserve(4);
            var first = frame.Geometry.Vertex(p.Position - a - b, uv, color, Vector3.Zero);
            frame.Geometry.Vertex(p.Position + a - b, uv + new Vector2(.25f, 0), color, Vector3.Zero);
            frame.Geometry.Vertex(p.Position + a + b, uv + new Vector2(.25f, .125f), color, Vector3.Zero);
            frame.Geometry.Vertex(p.Position - a + b, uv + new Vector2(0, .125f), color, Vector3.Zero);
            frame.Geometry.Triangle(first, first + 1, first + 2);
            frame.Geometry.Triangle(first, first + 2, first + 3);
        }
    }

    internal static float WarpedTime(in ModelAnimation animation)
    {
        var x = animation.Time0 / (double)animation.Time1;
        return (float)((x + 1 - (1 - x) * (1 - x)) * .5 * animation.Time1);
    }

    internal static void Curves(float x, Span<float> values)
    {
        values[0] = Curve(RadiusKeys, x, cubic: true);
        values[1] = (float)(.2f + x * (double)(.5f - .2f));
        values[2] = Curve(SizeKeys, x, cubic: true);
        values[3] = (float)(.3f + x * (double)(.4f - .3f));
        values[4] = Curve(AlphaKeys, x);
        values[5] = Curve(AlphaSpreadKeys, x);
        values[6] = Curve(DebrisAlphaKeys, (float)(x / (double).3f));
        var flash = (float)(x / (double).08f);
        values[7] = Curve(FlashSizeKeys, flash);
        values[8] = Curve(FlashAlphaKeys, flash);
    }

    private static float Curve(ReadOnlySpan<Vector2> keys, float x, bool cubic = false)
    {
        if (x <= keys[0].X) return keys[0].Y;
        if (x >= keys[^1].X) return keys[^1].Y;
        var i = 0;
        while (x > keys[i + 1].X) i++;
        var a = keys[i];
        var b = keys[i + 1];
        var t = (x - (double)a.X) / (b.X - (double)a.X);
        if (!cubic) return (float)(a.Y + t * (b.Y - (double)a.Y));
        var previous = i > 0 ? keys[i - 1] : new Vector2(2 * a.X - b.X, 2 * a.Y - b.Y);
        var next = i + 2 < keys.Length ? keys[i + 2] : new Vector2(2 * b.X - a.X, 2 * b.Y - a.Y);
        var dt = (float)(b.X - (double)a.X);
        var dv = (float)(b.Y - (double)a.Y);
        var m0 = .5 * (dt / (a.X - (double)previous.X) * dv + a.Y - previous.Y);
        var m1 = .5 * (dt / (next.X - (double)b.X) * dv + next.Y - b.Y);
        var t2 = (float)(t * t);
        var t3 = (float)(t * t * t);
        var twice = (float)(t3 * 2.0);
        var thrice = (float)(t2 * 3.0);
        return (float)(m0 * (t3 - 2 * (double)t2 + t) + m1 * (t3 - (double)t2) + (twice - (double)thrice + 1) * a.Y + (thrice - (double)twice) * b.Y);
    }

    internal static int Puffs(in ModelAnimation animation, Vector3 center, ReadOnlySpan<float> curves, Span<SpritePoint> points, Span<float> phases)
    {
        var e = (float)(WarpedTime(animation) / (double)animation.Time1);
        var size = animation.Anim1 * .5f;
        for (var i = 0; i < 50; i++)
        {
            var seed = animation.Anim0 + i;
            var azimuth = (float)(MFloatRandom.GetRand(seed + 1) * Math.Tau);
            var elevation = MFloatRandom.GetRand(seed) * .5 * Math.Tau;
            var direction = new Vector3((float)(Math.Cos(azimuth) * Math.Cos(elevation)), (float)(Math.Sin(azimuth) * Math.Cos(elevation)), (float)Math.Sin(elevation));
            seed += 2;
            var alpha = Math.Clamp((curves[4] - MFloatRandom.GetRand(seed++) * curves[5]) * (double).8f, 0, 1);
            var r = Math.Max(0, (2 * (MFloatRandom.GetRand(seed++) - .5) * curves[1] + curves[0]) * size * .5);
            var p = new Vector3((float)(direction.X * r), (float)(direction.Y * r), (float)(direction.Z * r)) + center;
            var scale = (float)Math.Max(0, (2 * (MFloatRandom.GetRand(seed++) - .5) * curves[3] + curves[2]) * size * (double).6f);
            var rate = (float)MFloatRandom.GetRand(seed + 1);
            var rotation = (float)((MFloatRandom.GetRand(seed) + (rate - .5) * e * (double).3f) * (double)6.2831855f);
            seed += 2;
            var f = Math.Clamp((MFloatRandom.GetRand(seed) - .5) * .5 + e, 0, 1);
            phases[i] = (float)(1 - (1 - f) * (1 - f));
            points[i] = new SpritePoint(p, rotation, scale, (uint)X87.Truncate(alpha * 255) << 24);
        }
        return 50;
    }

    internal static int Trails(in ModelAnimation animation, Vector3 center, float size, Span<Vector3> positions, Span<float> times)
    {
        var seed = (int)animation.Anim0;
        var count = X87.Truncate((MFloatRandom.GetRand(seed++) * .2 + (double).8f) * 10);
        var duration = animation.Time1 * (double).3f;
        var speed = (float)(size / duration * (double)2.6f);
        var step = (float)(duration * .1);
        var gravity = (float)(duration * .1 * (float)(size / duration * 2));
        times[0] = 0;
        for (var i = 1; i < 10; i++) times[i] = (float)(times[i - 1] + (double)step);
        for (var piece = 0; piece < count; piece++)
        {
            var azimuth = (float)MFloatRandom.GetRand(seed + 1);
            var elevation = (float)(MFloatRandom.GetRand(seed) * .5);
            seed += 2;
            var direction = new Vector3((float)(Math.Cos(azimuth * Math.Tau) * Math.Cos(elevation * Math.Tau)), (float)(Math.Sin(azimuth * Math.Tau) * Math.Cos(elevation * Math.Tau)), (float)Math.Sin(elevation * Math.Tau));
            var p = new Vector3((float)(direction.X * (double)size * (double).4f + center.X), (float)((float)(direction.Y * (double)size) * (double).4f + center.Y), (float)((float)(direction.Z * (double)size) * (double).4f + center.Z));
            var v = direction * speed;
            positions[piece * 10] = p;
            for (var i = 1; i < 10; i++)
            {
                p = new Vector3((float)(p.X + v.X * (double)step), (float)(p.Y + v.Y * (double)step), (float)(p.Z + v.Z * (double)step));
                positions[piece * 10 + i] = p;
                v.Z = (float)(v.Z - (double)gravity);
            }
        }
        return count;
    }

    internal static int Debris(in ModelAnimation animation, float time, float size, float alphaCurve, int pieces, ReadOnlySpan<Vector3> trails, ReadOnlySpan<float> times, Span<SpritePoint> points, Span<float> phases)
    {
        var seed = animation.Anim0 + 57;
        var count = 0;
        for (var i = 0; i < 40; i++)
        {
            var rotation = (float)MFloatRandom.GetRand(seed++);
            var random = MFloatRandom.GetRand(seed++);
            var rate = (float)(2 * (random - .5));
            var phase = (float)(i * .025);
            var age = (float)(time - (float)(i * .025 * .2));
            if (age < 0 || age > times[9]) continue;
            var sample = 0;
            while (age > times[sample + 1]) sample++;
            var f = (age - (double)times[sample]) / (times[sample + 1] - (double)times[sample]);
            var a = (float)Math.Clamp((1 - (double)phase) * alphaCurve * (1 - (double)phase) * (double).8f, 0, 1);
            for (var piece = 0; piece < pieces; piece++)
            {
                var p0 = trails[piece * 10 + sample];
                var p1 = trails[piece * 10 + sample + 1];
                var p = new Vector3((float)(p0.X + (float)((p1.X - (double)p0.X) * f)), (float)(p0.Y + (p1.Y - (double)p0.Y) * f), (float)(p0.Z + (float)((float)(p1.Z - (double)p0.Z) * f)));
                var scale = 2 * (MFloatRandom.GetRand(seed++) * (double).06f + .02) * (phase * (double).8f + (double).19999999f) * size;
                points[count] = new SpritePoint(p, (float)((age * (double)rate + rotation) * Math.Tau), (float)scale, ((uint)X87.Truncate(a * 255) << 24) | 0xFFFFFF);
                phases[count++] = phase;
            }
        }
        return count;
    }
}
