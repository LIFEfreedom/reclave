using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Registry;

namespace Reclave.Rendering;

/// <summary>
/// The original's CXR_Model_Electric (GameClasses.dll, class "Electric": creation 100F8550, frame
/// 100F9180 → 100F8D70, noise 100F8770, halving 100F8B00, point 100F88E0): a bolt of 33 points along the
/// model's −X, anim1 / 10 long, made by halving each segment five times with the middle pushed out by
/// noise — its distance from the axis, its angle about the axis and the strip's width — and drawn as a
/// strip (<see cref="DynamicGeometry.Strips"/>) in the surface of the parameter string. The string is
/// "surface,a,b" (Electric1, a unused, b the noise's speed, 0 → 1). The bolt fades in and out over
/// 0.25 s; its alpha and colour are COLORS0's (0 for white). Every noise draws its numbers from anim0
/// on, so a carrier's bolt is the same on every client.
/// </summary>
public sealed class ElectricModel : ProceduralModel
{
    /// <summary>The surface without a parameter string.</summary>
    public const string DefaultSurface = "Electric1";

    private const int Capacity = 50;
    private const int Depth = 5;
    private const int Octaves = 8;

    // unk_101FF46C, unk_101FF48C, unk_101FF4AC: the weights of the octaves of the three noises.
    private static readonly float[] DistanceWeights = [8, 6, 0, 0, 1, 1, 1, 1];
    private static readonly float[] AngleWeights = [4, 4, 1, 0.5f, 0.1f, 0, 0, 0];
    private static readonly float[] WidthWeights = [4, 4, 0, 4, 0, 0, 0, 0];

    private readonly StripPoint[] _points = new StripPoint[Capacity];
    private SurfaceMaterial? _material;
    private IProceduralMaterials? _materials;

    public string Surface { get; private set; } = DefaultSurface;

    /// <summary>+220: the speed of the noise.</summary>
    public float Speed { get; private set; } = 1;

    public override float BoundRadius(in ModelAnimation animation) => Math.Abs((float)(animation.Anim1 * (double)0.1f));

    public override Box3 Box(in ModelAnimation animation)
    {
        var r = BoundRadius(animation);
        return new Box3(new Vector3(-r), new Vector3(r));
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var count = Points(animation, _points);
        if (count == 0)
        {
            return;
        }

        if (!ReferenceEquals(_materials, frame.Materials))
        {
            _materials = frame.Materials;
            _material = frame.Materials.Surface(Surface);
        }

        var geometry = frame.Geometry;
        geometry.Begin(_material, new DrawPriority(true, _material?.DrawOrder ?? 0, matrix.Translation), animation.Time0);
        geometry.Strips(_points.AsSpan(0, count), matrix, StripFlags.None);
    }

    protected override void OnCreate(string parameters)
    {
        float a = 0, b = 0;
        if (parameters.Length > 0)
        {
            var parts = parameters.Split(',');
            Surface = parts[0];
            b = parts.Length > 2 ? ObjectPlacement.ParseFloat(parts[2]) : 0;
            a = parts.Length > 1 ? ObjectPlacement.ParseFloat(parts[1]) : 0;
        }

        Speed = b == 0 ? 1 : b;
        _ = a;
        AddSurface(Surface);
    }

    /// <summary>100F8D70: the model-space points of the bolt of a frame; gives their number.</summary>
    internal int Points(in ModelAnimation animation, Span<StripPoint> points)
    {
        var bolt = new Bolt(this, animation, points);
        return bolt.Build();
    }

    private ref struct Bolt
    {
        private readonly Span<StripPoint> _points;
        private readonly float _time;
        private readonly float _length;
        private readonly float _width;
        private readonly float _distanceRate;
        private readonly float _angleRate;
        private readonly float _widthRate;
        private readonly uint _rgb;
        private readonly int _alpha;
        private int _seed;
        private int _count;
        private int _room;

        public Bolt(ElectricModel model, in ModelAnimation animation, Span<StripPoint> points)
        {
            _points = points;
            _time = animation.Time0;
            var length = animation.Anim1 * (double)0.1f;
            _length = (float)length;
            _width = (float)((length * 0.050000001f) + 40);
            _distanceRate = (float)(model.Speed * (double)0.75f);
            _angleRate = (float)(model.Speed * (double)0.1f);
            _widthRate = (float)(model.Speed * 0.5);
            var color = animation.Colors0 == 0 ? uint.MaxValue : animation.Colors0;
            _rgb = color & 0xFFFFFF;
            var duration = animation.Time1;
            var left = (float)(duration - _time);
            double fadeIn = _time <= 0 ? 0 : _time >= 0.25 ? 1 : _time * 4.0;
            double fadeOut = duration > 0 && left <= 0 ? 0 : duration > 0 && left < 0.25 ? left * 4.0 : 1;
            _alpha = X87.Truncate((color >> 24) * Math.Min(fadeIn, fadeOut));
            _seed = animation.Anim0;
            _count = 0;
            _room = Math.Min(Capacity, points.Length);
        }

        public int Build()
        {
            if (_room <= 0)
            {
                return 0;
            }

            var e = (float)((Noise(AngleWeights, _angleRate) * 0.5) - 0.25);
            var a0 = (float)((Noise(AngleWeights, _angleRate) * 0.5) + e - 0.25);
            var a1 = (float)((Noise(AngleWeights, _angleRate) * 0.5) + e - 0.25);
            Add(0, 0, a0, 0, 0);
            Halve(new Vector4(0, 0, a0, 0), new Vector4(1, 0, a1, 0), new Vector3(0.050000001f, 0.30000001f, 0.5f), 1);
            Add(1, 0, a1, 0, 0);
            return _count;
        }

        // 100F8770: eight octaves of sines of the MFloat numbers from the counter, weighted.
        private double Noise(float[] weights, float rate)
        {
            var x = (float)(rate * (double)_time);
            float sum = 0, total = 0, amplitude = 0.5f, period = 1;
            for (var i = 0; i < Octaves; i++)
            {
                var s = _seed;
                _seed += 2;
                var ra = MFloatRandom.GetRand(s + 1);
                var value = MFloatRandom.GetRand(s) + (ra * (double)0.5f * x);
                var weight = weights[i];
                var v = Math.Clamp(Math.Sin((value + x) / period * 6.2831855f) * weight, -1, 1);
                weight = Math.Min(weight, 1);
                sum = (float)((v * amplitude) + sum);
                total = (float)((weight * (double)amplitude) + total);
                amplitude *= 0.5f;
                period *= 0.5f;
            }

            return total == 0 ? 0.5 : ((sum / (double)total) + 1) * 0.5;
        }

        // 100F8B00: the middle of p0 and p1 (t, distance, angle, width) pushed by noise, then each half.
        private void Halve(Vector4 p0, Vector4 p1, Vector3 amplitude, int level)
        {
            if (level > Depth)
            {
                return;
            }

            var d1 = (float)((Noise(DistanceWeights, _distanceRate) - 0.5) * 2);
            var o1 = (float)(Shape(d1) * amplitude.X);
            var d2 = (float)((Noise(AngleWeights, _angleRate) - 0.5) * 2);
            var o2 = (float)(Shape(d2) * amplitude.Y);
            var d3 = (float)((Noise(WidthWeights, _widthRate) - 0.5) * 2);
            var m = new Vector4(
                (float)((p1.X + (double)p0.X) * 0.5),
                (float)(((p1.Y + (double)p0.Y) * 0.5) + o1),
                (float)(((p1.Z + (double)p0.Z) * 0.5) + o2),
                (float)((Shape(d3) * amplitude.Z) + ((p1.W + (double)p0.W) * 0.5)));
            var seed = _seed;
            if (_room <= 0)
            {
                Add(m.X, m.Y, m.Z, m.W, 1);
            }
            else
            {
                var half = amplitude * 0.5f;
                Halve(p0, m, half, level + 1);
                Add(m.X, m.Y, m.Z, m.W, 1);
                _seed = seed + 1;
                Halve(m, p1, half, level + 1);
            }

            _seed = seed + 2;
        }

        // 100F88E0: the point at t along −X, the distance r from the axis at the angle (turns) about it.
        private void Add(float t, float r, float angle, float w, float alpha)
        {
            if (_count >= _points.Length)
            {
                return;
            }

            var theta = angle * (double)6.2831855f;
            var sin = Math.Sin(theta);
            var cos = Math.Cos(theta);
            var l = _length;

            // The axes −X, Z and Y (+156, +168, +180) with their zeros, as the original sums them.
            var v14 = (float)(sin * 0.0);
            var v16 = (float)(sin * 1.0);
            var v8 = sin * 0.0;
            var v19 = (float)(cos * 0.0);
            var v20 = (float)(cos * 1.0);
            var v22 = (float)((cos * 0.0) + v14);
            var v24 = (float)(v19 + (double)v16);
            var v25 = (float)(v24 * (double)r);
            var v26 = (float)((v20 + v8) * r);
            var v10 = v22 * (double)r * l;
            var v28 = (float)(v26 * (double)l);
            var v21 = (float)(t * 0.0);
            var v23 = (float)(t * -1.0 * l);
            var v27 = (float)(v21 * (double)l);
            var x = (float)(v23 + v10);
            var y = (float)((t * 0.0 * l) + (v25 * (double)l));
            var z = (float)(v27 + (double)v28);
            var color = _rgb | ((uint)X87.Truncate(_alpha * (double)alpha) << 24);
            var width = (float)(((Math.Sin(t * Math.PI) * 0.6000000238418579) + 0.4000000059604645) * (((w + 1.0) * w * 0.2f) + 0.60000002f) * _width);
            var v = (float)(w * (double)w * 0.5 * 4);
            _points[_count++] = new StripPoint(new Vector3(x, y, z), color, width, v, 0);
            _room--;
        }

        // 100F86D0 with its shape 0: the value clamped to [−1, 1].
        private static double Shape(float d) => Math.Clamp(d, -1, 1);
    }
}
