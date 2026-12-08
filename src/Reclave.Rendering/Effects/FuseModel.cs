using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;

namespace Reclave.Rendering;

/// <summary>Fuse (GC:100FF250): несгоревшая часть пути, трёхгранный провод и двадцать искр у очага.</summary>
public sealed class FuseModel : ProceduralModel
{
    private readonly StripPoint[] _sparks = new StripPoint[100];
    private Vector3[] _centers = [];
    public override bool TakesCarrierTime => true;
    public override bool WantsCarrierPath => true;

    // The fuse object outlives its burn in the world, so both gates close at the
    // duration: past it the wire is burned, and the light must not flicker on at
    // the explosion point forever (the Kam-Zara in-house fuse).
    public override void RenderLights(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (animation.Time0 > 0 && animation.ClientData is IModelPath path && animation.Time0 < path.Duration && path.TryMatrix(animation.Time0, out var head))
            frame.Lights.Add(Flicker(animation, head.Translation, new Vector3(0.6f), new Vector3(0.2f), 45, 9));
    }

    protected override void OnCreate(string parameters)
    {
        AddSurface("FuseWire");
        AddSurface("FuseSparks");
    }

    public override Box3 Box(in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (animation.ClientData is not IModelPath path) return base.Box(animation);
        var world = path.Bounds;
        var inverse = PhysicsWorld.RigidInverse(matrix);
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var i = 0; i < 8; i++)
        {
            var p = Vector3.Transform(new Vector3((i & 1) == 0 ? world.Min.X : world.Max.X,
                (i & 2) == 0 ? world.Min.Y : world.Max.Y, (i & 4) == 0 ? world.Min.Z : world.Max.Z), inverse);
            min = Vector3.Min(min, p); max = Vector3.Max(max, p);
        }
        return new Box3(min, max);
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (animation.ClientData is not IModelPath path || path.KeyCount == 0 || path.Duration <= 0
            || animation.Time0 < 0 || animation.Time0 >= path.Duration) return;
        var count = Centers(path, animation.Time0);
        var wire = frame.Materials.Surface("FuseWire");
        frame.Geometry.Begin(wire, new DrawPriority(true, wire?.DrawOrder ?? 0, matrix.Translation), animation.Time0);
        Tube(frame.Geometry, _centers.AsSpan(0, count));
        if (animation.Time0 == 0 || !path.TryMatrix(animation.Time0, out var head)) return;
        var sparkCount = Sparks(animation, head.Translation, _sparks);
        var sparks = frame.Materials.Surface("FuseSparks");
        frame.Geometry.Begin(sparks, new DrawPriority(true, sparks?.DrawOrder ?? 0, head.Translation), animation.Time0);
        frame.Geometry.Strips(_sparks.AsSpan(0, sparkCount), Matrix4x4.Identity, StripFlags.None);
    }

    internal int Centers(IModelPath path, float time)
    {
        var segments = checked(path.KeyCount * 6);
        if (_centers.Length < segments + 2) _centers = new Vector3[segments + 2];
        var step = (float)(path.Duration / (double)segments);
        if (step <= 0 || !float.IsFinite(step)) return 0;
        var count = 0;
        for (var t = path.Duration; t > time + step * 0.5 && count <= segments; t = (float)(t - (double)step))
        {
            if (path.TryMatrix(t, out var m)) _centers[count++] = m.Translation;
        }
        if (count > 0 && path.TryMatrix(time, out var last)) _centers[count++] = last.Translation;
        return count;
    }

    internal static void Tube(DynamicGeometry geometry, ReadOnlySpan<Vector3> centers)
    {
        if (centers.Length < 2) return;
        var first = geometry.Reserve(centers.Length * 4);
        var normal = Vector3.UnitZ;
        void Ring(Vector3 center, Vector3 y, Vector3 z, float v)
        {
            for (var side = 0; side <= 3; side++)
            {
                var u = (float)(side * (double)0.33333334f);
                var angle = side * (double)0.33333334f * 2 * Math.PI;
                var cos = (float)(Math.Cos(angle) * 0.7f);
                var sin = Math.Sin(angle) * 0.7f;
                var offset = y * cos;
                var p = new Vector3((float)(z.X * sin) + (center.X + offset.X),
                    (float)(z.Y * sin) + (center.Y + offset.Y), (float)(z.Z * sin) + (center.Z + offset.Z));
                geometry.Vertex(p, new Vector2(u, v), uint.MaxValue, normal);
            }
        }
        for (var i = 1; i < centers.Length; i++)
        {
            var direction = centers[i] - centers[i - 1];
            var y = Vector3.Cross(Vector3.UnitZ, direction);
            if (y.LengthSquared() < 1e-12f) y = Vector3.Cross(Vector3.UnitY, direction);
            if (y.LengthSquared() < 1e-12f) y = Vector3.UnitY;
            y = DynamicGeometry.Normalize87(y);
            var z = DynamicGeometry.Normalize87(Vector3.Cross(y, direction));
            if (z.LengthSquared() == 0) z = Vector3.UnitZ;
            if (i == 1) Ring(centers[0], y, z, 0);
            Ring(centers[i], y, z, i);
            for (var side = 0; side < 3; side++)
            {
                var a = first + (i - 1) * 4 + side;
                geometry.Triangle(a, a + 1, a + 5);
                geometry.Triangle(a, a + 4, a + 5);
            }
        }
    }

    internal static int Sparks(in ModelAnimation animation, Vector3 center, Span<StripPoint> points)
    {
        if (animation.Time0 == 0) return 0;
        var seed = (int)animation.Anim0;
        var n = 0;
        for (var i = 0; i < 20; i++)
        {
            var azimuth = MFloatRandom.GetRand(seed + 1) * 2 * Math.PI;
            var elevation = MFloatRandom.GetRand(seed) * 2 * Math.PI;
            var c = Math.Cos(elevation);
            var direction = new Vector3((float)(Math.Cos(azimuth) * c), (float)(Math.Sin(azimuth) * c), (float)Math.Sin(elevation));
            var phase = ((MFloatRandom.GetRand(seed + 2) * 0.1 + animation.Time0) % 0.1000000014901161) * 9.99999985098839;
            seed += 3;
            var distance = (float)(phase * 30);
            var color = ((uint)X87.Truncate((1 - phase) * 255) << 24) | 0xFFFFFF;
            for (var j = 0; j < 5; j++)
            {
                var v = j * 0.25;
                var d = Math.Max(0, distance - v * 10);
                var offset = new Vector3((float)(direction.X * d), (float)(direction.Y * d), (float)(direction.Z * d));
                points[n++] = new StripPoint(offset + center, color, (float)Math.Sin(v * Math.PI), (float)v, j == 0 ? StripPoint.Break : 0);
            }
        }
        return n;
    }
}
