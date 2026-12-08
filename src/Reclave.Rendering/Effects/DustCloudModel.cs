using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;

namespace Reclave.Rendering;

/// <summary>
/// The original's CXR_Model_DustCloud (GameClasses.dll, class "DustCloud": creation 100F7760, frame
/// 100F7690 → 100F7590, puff 100F7260): ten puffs of the texture DustCloud1 blended by alpha, without
/// depth writes, until the carrier's duration. Puff k takes its numbers from anim0 + k: it starts up to
/// 0.1 s late, lives a share of the duration, spreads out from the model in the plane facing the
/// camera, grows and wavers in turning, its alpha falling with age and between 200 and 300 of depth.
/// anim1 is the size, COLORS0 the colour. The original also prints its time, duration and size to the
/// console every frame; the remake does not.
/// </summary>
public sealed class DustCloudModel : ProceduralModel
{
    /// <summary>The puffs' texture (100F7760).</summary>
    public const string Texture = "DustCloud1";

    private const int MaxPuffs = 10;

    private readonly SpritePoint[] _puffs = new SpritePoint[MaxPuffs];
    private SurfaceMaterial? _material;
    private IProceduralMaterials? _materials;

    // 100F7590 sets the radius to the size · 2/3 when it draws.
    public override float BoundRadius(in ModelAnimation animation) => (float)(animation.Anim1 * (double)0.66666669f);

    public override Box3 Box(in ModelAnimation animation)
    {
        var r = Math.Abs(BoundRadius(animation));
        return new Box3(new Vector3(-r), new Vector3(r));
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var count = Puffs(frame.View, animation, matrix, _puffs);
        if (count == 0)
        {
            return;
        }

        if (!ReferenceEquals(_materials, frame.Materials))
        {
            _materials = frame.Materials;
            _material = frame.Materials.Texture(Texture, (RasterMode)1);
        }

        var geometry = frame.Geometry;
        geometry.Begin(_material, DrawPriority.TransparentAt(matrix.Translation), animation.Time0);
        geometry.Sprites(_puffs.AsSpan(0, count), matrix, SpriteFlags.Rotate);
    }

    protected override void OnCreate(string parameters) => AddTexture(Texture);

    /// <summary>100F7590: the model-space puffs of a frame; gives their number.</summary>
    internal static int Puffs(in GeometryView view, in ModelAnimation animation, in Matrix4x4 matrix, Span<SpritePoint> puffs)
    {
        var time = animation.Time0;
        var duration = animation.Time1;
        if (time > duration)
        {
            return 0;
        }

        // The model × world-to-camera product's +0, +16, +40 and +56.
        var m0 = (float)Dot(matrix.M11, matrix.M12, matrix.M13, view.Right);
        var m4 = (float)Dot(matrix.M21, matrix.M22, matrix.M23, view.Right);
        var m10 = (float)Dot(matrix.M31, matrix.M32, matrix.M33, view.Forward);
        var origin = matrix.Translation;
        var eye = view.Eye;
        var depth = (float)((((double)origin.X - eye.X) * view.Forward.X) + (((double)origin.Y - eye.Y) * view.Forward.Y) + (((double)origin.Z - eye.Z) * view.Forward.Z));
        var size = (float)animation.Anim1;
        var count = 0;
        for (var k = 0; k < MaxPuffs; k++)
        {
            if (Puff(time, duration, size, animation.Colors0, animation.Anim0 + k, m0, m4, m10, depth, out puffs[count]))
            {
                count++;
            }
        }

        return count;
    }

    // 100F7260.
    private static bool Puff(float time, float duration, float size, uint color, int c, float m0, float m4, float m10, float depth, out SpritePoint puff)
    {
        puff = default;
        var age = (float)(time - (MFloatRandom.GetRand(c) * (double)0.1f));
        var life = (float)((MFloatRandom.GetRand(c + 1) + 1.0) * 0.5 * duration);
        if (age < 0 || age > life)
        {
            return false;
        }

        var x = age / (double)life;
        var xf = (float)x;
        var x2 = (float)(x * xf);
        var rest = (1.0 - xf) * (1.0 - xf);
        var q4 = (float)(rest * rest);
        var a10 = Math.Abs((double)m10);
        var c3 = (float)(a10 * (float)a10 * (float)a10);
        var a0 = (float)Math.Abs(m0);
        var a4 = (float)Math.Abs(m4);
        var spread = (float)(MFloatRandom.GetRand(c + 2) * (size * 0.5));
        var alpha = (float)((MFloatRandom.GetRand(c + 3) + 1.0) * 0.5 * ((1.0 - x2) * 0.40000001f));
        if (depth > 200)
        {
            alpha = (float)((1.0 - ((depth - 200.0) * 0.0099999998f)) * alpha);
        }

        if (alpha <= 0 || depth < 0)
        {
            return false;
        }

        var kk = (float)(1.0 - (float)a10);
        var dx = (float)((MFloatRandom.GetRand(c + 4) - 0.5) * (1.0 - ((a4 + 1.0) * 0.5 * kk)));
        var dy = (float)((MFloatRandom.GetRand(c + 5) - 0.5) * (1.0 - ((a0 + 1.0) * 0.5 * kk)));
        var length = Math.Sqrt((dy * (double)dy) + (dx * (double)dx));
        if (length != 0)
        {
            // 100161C0: times 1 / length in the x87's double.
            var inverse = 1.0 / length;
            dx = (float)(dx * inverse);
            dy = (float)(dy * inverse);
        }

        var grow = (MFloatRandom.GetRand(c + 6) + 1.0) * 0.5 * ((Math.Sin(xf * (double)3.1415927f) + 1.0) * 0.5) * ((c3 * 0.5) + 1.0) * size;
        var q8 = (float)(q4 * (double)q4);
        var g = (float)((1.0 - q8 + x2) * 0.5);
        var angle = (float)((MFloatRandom.GetRand(c + 7) - 0.5) * xf * 18.849556f);
        var rotation = (float)((MFloatRandom.GetRand(c + 8) * Math.Sin(angle) * q4 * 0.40000001f) + 0.5);
        var a = (uint)X87.Truncate((color >> 24) * (double)alpha);
        puff = new SpritePoint(
            new Vector3((float)(dx * (double)spread * g), (float)(dy * (double)spread * g), (float)(grow * (double)0.1f)),
            rotation,
            (float)grow,
            (color & 0xFFFFFF) | (a << 24));
        return true;
    }

    private static double Dot(float x, float y, float z, Vector3 axis) => (x * (double)axis.X) + (y * (double)axis.Y) + (z * (double)axis.Z);
}
