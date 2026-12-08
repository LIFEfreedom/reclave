using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;

namespace Reclave.Rendering;

/// <summary>GC:10129A80: четыре нити диагональных лучей с детализацией по глубине.</summary>
public sealed class LightningSphereModel : ProceduralModel
{
    private readonly RayPoint[] _points = new RayPoint[96];
    protected override void OnCreate(string parameters) => AddTexture("FLAME1");
    public override float BoundRadius(in ModelAnimation animation) => Math.Abs(animation.Anim0 == 0 ? 40 : animation.Anim0) + Math.Abs(animation.Anim1 == 0 ? 20 : animation.Anim1);
    public override Box3 Box(in ModelAnimation animation) => new(new Vector3(-BoundRadius(animation)), new Vector3(BoundRadius(animation)));

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var count = Points(animation, frame.View.Depth(matrix.Translation), _points);
        if (count == 0) return;
        frame.Geometry.Begin(frame.Materials.Texture("FLAME1", (Reclave.Formats.Surfaces.RasterMode)5), DrawPriority.TransparentAt(matrix.Translation), animation.Time0);
        frame.Geometry.Rays(_points.AsSpan(0, count), matrix);
    }

    internal static int Points(in ModelAnimation animation, float depth, Span<RayPoint> points)
    {
        if (depth <= 0) return 0;
        var lod = 4096.0 / depth;
        var rays = Math.Min(24, X87.Truncate(lod));
        if (rays <= 0 || rays * 4 > points.Length) return 0;
        var lastColor = lod >= 25 ? uint.MaxValue : ((uint)Math.Clamp(X87.Truncate((lod - rays) * 255), 0, 255) << 24) | 0xFFFFFF;
        var radius = animation.Anim0 == 0 ? 40 : animation.Anim0;
        var width = animation.Anim1 == 0 ? 20 : animation.Anim1;
        var count = 0;
        for (var strand = 0; strand < 4; strand++)
        {
            var seed = strand * 203;
            var direction = Diagonal(seed, (float)(animation.Time0 * 0.1));
            var rotation = Rotation(direction);
            seed += 3;
            for (var i = 0; i < rays; i++, seed += 3)
            {
                var delta = Vector3.TransformNormal(Diagonal(seed, radius), rotation);
                var color = i == rays - 1 ? lastColor : uint.MaxValue;
                points[count++] = new RayPoint(Vector3.Zero, delta, width, color, color);
            }
        }
        return count;
    }

    private static Vector3 Diagonal(int seed, float length)
    {
        // Р15, строка 7: все три вызова случайной таблицы имеют один индекс.
        var value = (float)(MFloatRandom.GetRand(seed) - 0.5);
        var scale = length / Math.Sqrt((double)value * value * 3);
        return new Vector3((float)(value * scale));
    }

    internal static Matrix4x4 Rotation(Vector3 turns)
    {
        // 1002F8B0: повороты X, Y, Z; синус хранится как float, косинус остаётся в x87.
        var m = Matrix4x4.Identity;
        var (s, c) = SinCos(turns.X);
        m.M22 = (float)c; m.M23 = (float)-s; m.M32 = (float)s; m.M33 = (float)c;
        (s, c) = SinCos(turns.Y); s = -s;
        (m.M11, m.M13) = ((float)(c * m.M11 + s * m.M13), (float)(c * m.M13 - s * m.M11));
        (m.M21, m.M23) = ((float)(c * m.M21 + s * m.M23), (float)(c * m.M23 - s * m.M21));
        (m.M31, m.M33) = ((float)(c * m.M31 + s * m.M33), (float)(c * m.M33 - s * m.M31));
        (s, c) = SinCos(turns.Z);
        (m.M11, m.M12) = ((float)(c * m.M11 + s * m.M12), (float)(c * m.M12 - s * m.M11));
        (m.M21, m.M22) = ((float)(c * m.M21 + s * m.M22), (float)(c * m.M22 - s * m.M21));
        (m.M31, m.M32) = ((float)(c * m.M31 + s * m.M32), (float)(c * m.M32 - s * m.M31));
        return m;
    }

    private static (double S, double C) SinCos(float turns)
    {
        var angle = turns * (double)6.2831855f;
        return ((float)Math.Sin(angle), Math.Cos(angle));
    }
}
