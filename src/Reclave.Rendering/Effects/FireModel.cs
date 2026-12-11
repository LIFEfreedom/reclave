using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Surfaces;

namespace Reclave.Rendering;

/// <summary>
/// The original's CXR_Model_Fire (GameClasses.dll, class "Fire"; analysis/work/stage57/research-models.md
/// §1): tongues of flame, each a ribbon of three points rising from a base point by smooth noise of
/// the time, drawn with the texture INFERNO0 added by its alpha. Everything comes from the carrier's
/// state — the string after "Fire:" is not read. ANIMATTR0 is the number of tongues (0 → 15, none above
/// 85), ANIMATTR1 the first seed, anim0's bytes the size of the rectangle the bases lie in, anim1's
/// low byte the height and its high byte the half width (0 → 8), COLORS3's two low bytes the least and
/// greatest heights instead (the bases then fill the rectangle's ellipse, highest in the middle) and
/// COLORS0…2 the colours of the base, the middle and the tip. The frame is 10125A00 with its tongue
/// 10125740, in the order and precision of the original's x87 code; the light (10124030, COLORS3 bit
/// 0x10000) is <see cref="RenderLights"/>.
/// </summary>
public class FireModel : ProceduralModel
{
    /// <summary>The flames' texture (10123C50).</summary>
    public const string Texture = "INFERNO0";

    // 3 · tongues > 256 draws nothing.
    private const int MaxPoints = 256;

    private const float NoiseRate = 1.2f;
    private const float WidthStep = 0.31f;

    private readonly RibbonPoint[] _points = new RibbonPoint[MaxPoints];
    private SurfaceMaterial? _material;
    private IProceduralMaterials? _materials;

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var count = Tongues(frame.View, animation, matrix, _points);
        if (count == 0)
        {
            return;
        }

        if (!ReferenceEquals(_materials, frame.Materials))
        {
            _materials = frame.Materials;
            _material = frame.Materials.Texture(Texture, (RasterMode)5);
        }

        var geometry = frame.Geometry;
        geometry.Begin(_material, DrawPriority.TransparentAt(matrix.Translation), animation.Time0);
        geometry.Ribbon(_points.AsSpan(0, count), Matrix4x4.Identity, fadeAlongView: true);
    }

    protected override void OnCreate(string parameters)
    {
        Radius = 128;
        FadeTime = 0.5f;
        AddTexture(Texture);
    }

    public override void RenderLights(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (animation.Colors3 != uint.MaxValue && (animation.Colors3 & 0x10000) != 0)
            frame.Lights.Add(Flicker(animation, matrix.Translation, new Vector3(1, 0.6f, 0), new Vector3(0.2f, 0.2f, 0), 128, 0));
    }

    /// <summary>
    /// 10125A00 up to the ribbon: the world-space points of the tongues of a frame into
    /// <paramref name="points"/>, three per tongue; gives their number, 0 when nothing is drawn.
    /// </summary>
    internal int Tongues(in GeometryView view, in ModelAnimation animation, in Matrix4x4 matrix, Span<RibbonPoint> points)
    {
        var tongues = X87.Truncate(animation.Attribute0);
        var seed = X87.Truncate(animation.Attribute1);

        // The rectangle's axes: anim0's bytes along the model's X and Y (each sum also adds the other
        // axes times 0, which changes nothing but the sign of a zero).
        double sizeX = (byte)animation.Anim0;
        double sizeY = (byte)(animation.Anim0 >> 8);
        var axisX = new Vector3((float)(sizeX * matrix.M11), (float)(sizeX * matrix.M12), (float)(sizeX * matrix.M13));
        var axisY = new Vector3((float)(sizeY * matrix.M21), (float)(sizeY * matrix.M22), (float)(sizeY * matrix.M23));
        var origin = matrix.Translation;

        var fadeTime = (float)Fade(animation);
        var fade = (float)(FogFactor(view, origin) * fadeTime);
        if (fade <= 0)
        {
            return 0;
        }

        // +108…+116: COLORS0 and COLORS2 without alpha; +100: COLORS1 with its alpha faded.
        var bottom = animation.Colors0 & 0xFFFFFF;
        var middle = FadeAlpha(animation.Colors1, fade);
        var top = animation.Colors2 & 0xFFFFFF;

        var halfWidth = (float)(byte)((ushort)animation.Anim1 >> 8);
        float least = (byte)animation.Anim1;
        var greatest = least;
        if (animation.Colors3 != uint.MaxValue)
        {
            least = (byte)animation.Colors3;
            greatest = (byte)(animation.Colors3 >> 8);
        }

        if (tongues == 0)
        {
            tongues = 15;
        }

        if (halfWidth == 0)
        {
            halfWidth = 8;
        }

        var time = animation.Time0;
        var noiseTime = (float)(time * (double)NoiseRate);
        var weights = CatmullRom((float)(noiseTime - (double)X87.Cell(noiseTime)));
        // 3 · tongues > 256, without the overflow that let a number from a world pass (ReviewV12 R12-4).
        if (tongues > MaxPoints / 3)
        {
            return 0;
        }

        var tongue = new Tongue(halfWidth, time, noiseTime, weights, bottom, middle, top);
        var range = greatest - least;
        var count = 0;
        for (var i = tongues; i > 0; i--)
        {
            var u = (float)(MFloatRandom.GetRand(seed) - 0.5);
            var v = (float)(MFloatRandom.GetRand(seed + 1) - 0.5);
            seed += 2;
            double u2 = u + (double)u;
            double v2 = v + (double)v;
            var height = (float)(((1 - Math.Sqrt((v2 * v2) + (u2 * u2))) * range) + least);
            if (height < least)
            {
                continue;
            }

            var x = (float)((double)(float)(axisX.X * (double)u) + origin.X + (axisY.X * (double)v));
            var y = (float)((double)(float)(origin.Y + (axisX.Y * (double)u)) + (axisY.Y * (double)v));
            var z = (float)((double)(float)(origin.Z + (axisX.Z * (double)u)) + (axisY.Z * (double)v));
            count = tongue.Points(new Vector3(x, y, z), height, ref seed, points, count);
        }

        return count;
    }

    // The colour's RGB with its alpha times the fade: the product is stored as a float and converted by
    // fistp(p − 0.5), whose high byte is the alpha — 0x80 (the integer indefinite) from 2^31 up.
    private static uint FadeAlpha(uint color, float fade)
    {
        var product = (float)(color * (double)fade);
        var integer = (uint)X87.Fistp(product - 0.5);
        return (integer & 0xFF000000) | (color & 0xFFFFFF);
    }

    /// <summary>10125740 with its first argument 0 (no direction), as Fire calls it.</summary>
    private readonly record struct Tongue(float HalfWidth, float Time, float NoiseTime, Vector4 Weights, uint Bottom, uint Middle, uint Top)
    {
        public int Points(Vector3 position, float height, ref int seed, Span<RibbonPoint> points, int count)
        {
            var scroll = (float)(((MFloatRandom.GetRand(seed + 1) * (double)0.2f) - 2.0) * Time);
            var v = (float)(MFloatRandom.GetRand(seed) + (double)scroll);
            seed += 2;
            var width = HalfWidth;
            var spread = HalfWidth * 0.5;
            for (var i = 0; i < 3; i++)
            {
                var color = i == 0 ? Bottom : i == 1 ? Middle : Top;
                points[count++] = new RibbonPoint(position, color, width, v);
                width = (float)(width - (HalfWidth * (double)WidthStep));
                var rise = (float)((SmoothRandom(Weights, seed, NoiseTime) - 0.5 + 1.0) * height);
                var sideways = (float)((SmoothRandom(Weights, seed + 1, NoiseTime) - 0.5) * spread);
                position.X = (float)(((SmoothRandom(Weights, seed + 2, NoiseTime) - 0.5) * spread) + position.X);
                position.Y = (float)(position.Y + (double)sideways);
                position.Z = (float)(position.Z + (double)rise);
                seed += 3;
            }

            return count;
        }
    }
}
