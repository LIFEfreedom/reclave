using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;

namespace Reclave.Rendering;

/// <summary>
/// The original's CXR_Model_LeafDripper (GameClasses.dll, class "LeafDripper": creation 10101EB0, frame
/// 101020C0 → 10102110, leaf 10102610, quad 10102A50; analysis/work/stage57/research-leaf-dust-sprite-electric.md):
/// leaves falling from a rectangle of X × Y at the model, Z below it, swaying by the effects' noise and
/// turning. COLORS3 packs X (bits 31…21), Y (20…10) and Z (9…0); ANIMATTR0 / 255 is the chance a slot
/// drops a leaf each half second; there are X · Y / 4096 slots, a leaf lives Z / 35 + 7 seconds, fading
/// in over 2 and out over 5. Each leaf is a rhombus 10 long and 10 wide, its sides bent 2.5 up, in the
/// surface of the parameter string (Leaf01 without one), both sides drawn; at most 512 a frame.
/// </summary>
public sealed class LeafDripperModel : ProceduralModel
{
    /// <summary>The surface without a parameter string (10101EB0).</summary>
    public const string DefaultSurface = "Leaf01";

    private const int MaxLeaves = 512;
    private const float FadeIn = 2;
    private const float FadeOut = 5;
    private const float Cycle = 0.5f;
    private const float Spread = 50;
    private const float Sway = 30;
    private const float NoiseFrequency = 0.1f;
    private const float NoiseShift = 50;

    private SurfaceMaterial? _material;
    private IProceduralMaterials? _materials;

    public string Surface { get; private set; } = DefaultSurface;

    /// <summary>The leaves drawn and passed over in the last frame (the original counts both towards 512).</summary>
    internal int LastLeaves { get; private set; }

    public override float BoundRadius(in ModelAnimation animation)
    {
        var (x, y, z) = Extent(animation.Colors3);
        return Math.Max(x, y) + z;
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (!ReferenceEquals(_materials, frame.Materials))
        {
            _materials = frame.Materials;
            _material = frame.Materials.Surface(Surface);
        }

        var geometry = frame.Geometry;
        geometry.Begin(_material, new DrawPriority(true, _material?.DrawOrder ?? 0, matrix.Translation), animation.Time0);
        Build(geometry, animation, matrix);
    }

    protected override void OnCreate(string parameters)
    {
        if (parameters.Length > 0)
        {
            Surface = parameters;
        }

        AddSurface(Surface);
    }

    // COLORS3: X (31…21), Y (20…10), Z (9…0).
    private static (float X, float Y, float Z) Extent(uint colors3) =>
        ((colors3 >> 21) & 0x7FF, (colors3 >> 10) & 0x7FF, colors3 & 0x3FF);

    /// <summary>10102110: the leaves of a frame into the open batch of <paramref name="geometry"/>, in the world.</summary>
    internal void Build(DynamicGeometry geometry, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var time = animation.Time0;
        var seed = (int)animation.Anim0;
        var (x, y, z) = Extent(animation.Colors3);
        var chance = (float)(animation.Attribute0 * 0.0039215689f);
        var slots = X87.Truncate(y * (double)x * 0.00024414062f);
        var life = (float)((z * (double)0.028571429f) + FadeOut + FadeIn);
        var cycles = X87.Cell((float)(life / (double)Cycle)) + 1;
        var cycle = X87.Cell((float)(time / (double)Cycle));
        var leaf = new Leaf(geometry, time, life, z);
        for (var i = 0; i < slots; i++)
        {
            var c = seed + (i * cycles);
            var local = new Vector3((float)((MFloatRandom.GetRand(c) - 0.5) * x), (float)((MFloatRandom.GetRand(c + 1) - 0.5) * y), 0);
            var p = Vector3.Transform(local, matrix);
            var index = c + 2 + cycle;
            for (var k = 0; k < cycles; k++)
            {
                if (MFloatRandom.GetRand(index) < chance)
                {
                    leaf.Draw(p, (float)(time - ((cycle - k) * (double)Cycle)), index);
                }

                index--;
            }
        }

        LastLeaves = leaf.Count;
    }

    // 10102610 and 10102A50. A value: one is made in every frame of every dripper.
    private struct Leaf(DynamicGeometry geometry, float time, float life, float drop)
    {
        public int Count { get; private set; }

        public void Draw(Vector3 p, float age, int c)
        {
            var end = new Vector3((float)(((MFloatRandom.GetRand(c) - 0.5) * Spread) + p.X), (float)(((MFloatRandom.GetRand(c + 1) - 0.5) * Spread) + p.Y), p.Z - drop);
            var start = new Vector3((float)(((MFloatRandom.GetRand(c + 2) - 0.5) * Spread) + p.X), (float)(((MFloatRandom.GetRand(c + 3) - 0.5) * Spread) + p.Y), p.Z);
            double f;
            double fade;
            if (age < FadeIn)
            {
                f = 0;
                fade = age * (1 / FadeIn);
            }
            else if (life - age >= FadeOut)
            {
                f = (age - FadeIn) / (double)(life - FadeIn - FadeOut);
                fade = 1;
            }
            else
            {
                f = 1;
                fade = (float)(life - age) * (double)(1 / FadeOut);
            }

            var faded = (float)Math.Clamp(fade, 0, 1);
            var g = 1 - f;
            var position = new Vector3(
                (float)((float)(g * start.X) + (double)(float)(f * end.X)),
                (float)((float)(g * start.Y) + (double)(float)(f * end.Y)),
                (float)((f * end.Z) + (float)(g * p.Z)));
            var sway = Math.Min((float)(Math.Sin(f * Math.PI) * (faded * 4.0)), 1f);
            var w = (float)(sway * 2.0);
            var iw = (float)(1.0 - w);
            var n0 = Noise(c + 4);
            var n1 = Noise(c + 5);
            var n2 = Noise(c + 6);
            var n3 = Noise(c + 7);
            position = new Vector3(
                (float)(position.X + (n0 * (double)Sway * sway)),
                (float)(position.Y + (n1 * (double)Sway * sway)),
                (float)(position.Z + (n2 * (double)Sway * sway)));
            var q = new Quaternion(
                (float)((MFloatRandom.GetRand(c + 8) * (double)iw) + (n2 * (double)w)),
                (float)((MFloatRandom.GetRand(c + 9) * (double)iw) + (n3 * (double)w)),
                (float)((MFloatRandom.GetRand(c + 10) * (double)iw) + (n0 * (double)w)),
                (float)(1 + (MFloatRandom.GetRand(c + 11) * (double)iw) + (n1 * (double)w)));
            var length = q.Length();
            if (length != 0)
            {
                q = new Quaternion(q.X / length, q.Y / length, q.Z / length, q.W / length);
            }

            Quad(position, q, faded);
        }

        // N(c) − 0.5 of the effects' noise at (R(c) · 50 + time) · 0.1.
        private float Noise(int c)
        {
            var v = X87.Fistp((float)((((MFloatRandom.GetRand(c) * (double)NoiseShift) + time) * NoiseFrequency) * 260865.0));
            var table = NoiseTables.Effects;
            var i = (v >> 8) & (table.Length - 1);
            var a = (double)table[i];
            var value = a + ((table[(i + 1) & (table.Length - 1)] - a) * (v & 255) * 0.0039215689f);
            return (float)(value - 0.5);
        }

        private void Quad(Vector3 p, Quaternion q, float fade)
        {
            if (Count++ >= MaxLeaves)
            {
                return;
            }

            float x = q.X, y = q.Y, z = q.Z, w = q.W;
            var a = new Vector3(1 - (2 * ((y * y) + (z * z))), 2 * ((x * y) + (z * w)), 2 * ((x * z) - (y * w)));
            var b = new Vector3(2 * ((x * y) - (z * w)), 1 - (2 * ((x * x) + (z * z))), 2 * ((y * z) + (x * w)));
            var c = new Vector3(2 * ((x * z) + (y * w)), 2 * ((y * z) - (x * w)), 1 - (2 * ((x * x) + (y * y))));
            var alpha = (uint)X87.Fistp((float)(fade * 255.0));
            var color = (alpha << 24) + 0xFFFFFF;
            var halfA = a * 10 * 0.5f;
            var halfB = b * 10 * 0.5f;
            var bend = c * 2.5f;
            var first = geometry.Reserve(4);
            geometry.Vertex(p - halfA, new Vector2(0, 0), color);
            geometry.Vertex(p + halfB + bend, new Vector2(1, 0), color);
            geometry.Vertex(p - halfB + bend, new Vector2(0, 1), color);
            geometry.Vertex(p + halfA, new Vector2(1, 1), color);
            geometry.Triangle(first, first + 1, first + 3);
            geometry.Triangle(first, first + 3, first + 2);
        }
    }
}
