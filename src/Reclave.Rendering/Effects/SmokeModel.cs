using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Surfaces;

namespace Reclave.Rendering;

/// <summary>
/// The original's CXR_Model_Smoke (GameClasses.dll, class "Smoke", creation 10123B90, frame 10125260;
/// analysis/work/stage57/research-models.md §2): puffs of the texture SMOKE01 blended by their alpha,
/// each living a cycle of its own speed — rising φ² · rise straight up in the world, drifting
/// (1 − (1 − φ)²) · drift along the model's X, spreading and turning, growing to three times its size
/// and fading in and out by 6.5 · φ · (1 − φ)². The number of puffs falls with the distance (4096 /
/// depth, between anim0's two bytes), the last one fading in by the fraction. The state packs the
/// parameters (signed shifts, as the original's movsx/sar): anim0 = puffs most·256 + least (0 → 30, 10;
/// also the seed), anim1 = size·256 + spread (0 → 40, 20), COLORS0 the colour, COLORS1 =
/// rise·65536 + drift (none → 64, 20), COLORS2 = noise amplitude·65536 + frequency (none → 0, 4),
/// COLORS3 the speed in 1/256 cycles per second (none → 0.25). With noise the puff's X and Y are set,
/// not added — rise and drift along them are lost, as in the original. No time fade: only the fog's.
/// </summary>
public sealed class SmokeModel : ProceduralModel
{
    /// <summary>The puffs' texture (10123B90).</summary>
    public const string Texture = "SMOKE01";

    private const int MaxPuffs = 128;

    private readonly SpritePoint[] _puffs = new SpritePoint[MaxPuffs];
    private SurfaceMaterial? _material;
    private IProceduralMaterials? _materials;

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

    protected override void OnCreate(string parameters)
    {
        Radius = 256;
        AddTexture(Texture);
    }

    /// <summary>10125260 up to the sprites: the model-space puffs of a frame; gives their number.</summary>
    internal static int Puffs(in GeometryView view, in ModelAnimation animation, in Matrix4x4 matrix, Span<SpritePoint> puffs)
    {
        var anim0 = animation.Anim0;
        var most = anim0 != 0 ? anim0 >> 8 : 30;
        var least = anim0 != 0 ? (byte)anim0 : 10;
        var anim1 = animation.Anim1;
        float size = anim1 != 0 ? anim1 >> 8 : 40;
        float spread = anim1 != 0 ? (byte)anim1 : 20;
        var colors1 = animation.Colors1;
        float rise = colors1 == uint.MaxValue ? 64 : (int)colors1 >> 16;
        float drift = colors1 == uint.MaxValue ? 20 : (ushort)colors1;
        var colors2 = animation.Colors2;
        float noise = colors2 == uint.MaxValue ? 0 : (int)colors2 >> 16;
        float noiseRate = colors2 == uint.MaxValue ? 4 : (ushort)colors2;
        var speed = animation.Colors3 == uint.MaxValue ? 0.25f : (float)((int)animation.Colors3 * 0.00390625);

        var time = (float)(animation.Time0 + 100.0);
        var weights = CatmullRom((float)(time - (double)X87.Cell(time)));

        // The level of detail by the depth of the model's origin (+56 of model × world-to-camera).
        var depth = DepthOf(view, matrix.Translation);
        var q = 4096.0 / depth;
        var count = X87.Truncate(q);
        var last = (float)(q - count);
        if (count > most)
        {
            count = most;
            last = 1;
        }

        if (count <= least)
        {
            count = least;
            last = 1;
        }

        if (count > MaxPuffs)
        {
            count = MaxPuffs;
        }

        // The world's Z in the model's axes: the third row of the transposed rotation.
        var up = new Vector3(matrix.M13, matrix.M23, matrix.M33);
        var fog = (float)FogFactor(view, matrix.Translation);
        var color = animation.Colors0;
        var alphaScale = (float)(byte)(color >> 24);
        var seed = (int)anim0;
        var noiseX = anim0 + 200;
        var noiseY = anim0 + 400;
        for (var i = 0; i < count; i++)
        {
            var cycle = (float)((MFloatRandom.GetRand(seed) + 1.0) * time * speed);
            var phase = (float)(cycle - (double)X87.Cell(cycle));
            double phase2 = phase * (double)phase;
            var upY = (float)(up.Y * phase2);
            var upZ = (float)(up.Z * phase2);
            var x = (float)(up.X * phase2 * rise);
            var y = (float)(upY * (double)rise);
            var z = (float)(upZ * (double)rise);
            var rest = 1.0 - phase;
            var remaining = (float)rest;
            x = (float)(((1.0 - (rest * rest)) * drift) + x);
            var rotation = (float)((MFloatRandom.GetRand(seed + 1) - 0.5) * phase * phase);
            var noiseTime = (float)((phase * (double)noiseRate) + time);
            if (noise > 0)
            {
                weights = CatmullRom((float)(noiseTime - (double)X87.Cell(noiseTime)));
                x = (float)((SmoothRandom(weights, noiseX, noiseTime) - 0.5) * phase * noise);
                y = (float)((SmoothRandom(weights, noiseY, noiseTime) - 0.5) * phase * noise);
            }

            x = (float)(((MFloatRandom.GetRand(seed + 2) - 0.5) * phase * spread) + x);
            y = (float)(((MFloatRandom.GetRand(seed + 3) - 0.5) * phase * spread) + y);
            seed += 4;

            double r2 = remaining * (double)remaining;
            var alpha = (6.5 * r2) - (r2 * remaining * 6.5);
            if (i == count - 1)
            {
                alpha *= last;
            }

            var a = Math.Min(X87.Truncate(alpha * fog * alphaScale), 255);
            var argb = ((uint)a << 24) | (color & 0xFFFFFF);
            puffs[i] = new SpritePoint(new Vector3(x, y, z), rotation, (float)((phase + (double)phase + 1.0) * size), argb);
        }

        return count;
    }

    // The depth of a world point in the camera, as the model × world-to-camera product's +56 gives it.
    private static double DepthOf(in GeometryView view, Vector3 point)
    {
        var eye = view.Eye;
        var forward = view.Forward;
        return (((double)point.X - eye.X) * forward.X) + (((double)point.Y - eye.Y) * forward.Y) + (((double)point.Z - eye.Z) * forward.Z);
    }
}
