using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;

namespace Reclave.Rendering;

/// <summary>
/// The random tables of the ParticleSystem presets (GameClasses.dll 10130380, flt_1021EA60 and
/// dword_1021E260): 512 floats rand()·(float)3.0518509e−5 and 512 bytes of the next rand() · that ·
/// 255, truncated, drawn alternately. The original fills them from the CRT rand of GameClasses the
/// first time a preset is made — whatever the session had drawn before; Р15, row 6: the remake fills
/// them from rand's initial seed 1, so the picture is the same every time.
/// </summary>
public static class ParticleSystemTables
{
    // flt_101A8988, 0x38000100.
    private const int FactorBits = 0x38000100;

    /// <summary>flt_1021EA60: numbers in [0, 1].</summary>
    public static readonly ImmutableArray<float> Floats = Make().Floats;

    /// <summary>dword_1021E260: numbers 0…255.</summary>
    public static readonly ImmutableArray<int> Bytes = Make().Bytes;

    private static (ImmutableArray<float> Floats, ImmutableArray<int> Bytes) Make()
    {
        var factor = (double)BitConverter.Int32BitsToSingle(FactorBits);
        var floats = ImmutableArray.CreateBuilder<float>(512);
        var bytes = ImmutableArray.CreateBuilder<int>(512);
        var x = 1u;
        int Rand()
        {
            x = unchecked((x * 214013) + 2531011);
            return (int)((x >> 16) & 0x7FFF);
        }

        for (var i = 0; i < 512; i++)
        {
            floats.Add((float)(Rand() * factor));
            bytes.Add((int)(Rand() * factor * 255.0));
        }

        return (floats.MoveToImmutable(), bytes.MoveToImmutable());
    }
}

/// <summary>
/// The base of the ParticleSystem presets (CXR_Model_ParticleSystem, GameClasses.dll 10130380,
/// drawing 1012B580): sprites of the texture P_Soft1 in raster mode 5, without depth writes, at the
/// transparent priority of the model. The original also fades them by a fog volume at the model's
/// point (+31, none drawn at 255); the remake draws the volumes (<see cref="FogVolumes"/>) without
/// this fade: it is 0.
/// </summary>
public abstract class ParticleSystemModel : ProceduralModel
{
    /// <summary>The presets' texture.</summary>
    public const string Texture = "P_Soft1";

    private SurfaceMaterial? _material;
    private IProceduralMaterials? _materials;

    // +31: the fog volume's alpha at the model, not taken from the volumes.
    private protected const int Fog = 0;

    /// <summary>
    /// The box the frustum check uses: the original's slot 14 gives the presets none (10165320); the
    /// remake's is where their sprites can reach (Р15, row 10: culling only).
    /// </summary>
    protected abstract float Reach { get; }

    public override Box3 Box(in ModelAnimation animation) => new(new Vector3(-Reach), new Vector3(Reach));

    protected override void OnCreate(string parameters) => AddTexture(Texture);

    /// <summary>Opens the frame's batch with the presets' material.</summary>
    private protected DynamicGeometry Begin(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (!ReferenceEquals(_materials, frame.Materials))
        {
            _materials = frame.Materials;
            _material = frame.Materials.Texture(Texture, (RasterMode)5);
        }

        var geometry = frame.Geometry;
        geometry.Begin(_material, DrawPriority.TransparentAt(matrix.Translation), animation.Time0);
        return geometry;
    }

    // The MFloat sine table read at a 16-bit index of a turn (fistp first).
    private protected static (float Sin, float Cos) Table(int index)
    {
        var high = (index & 0xFFFF) >> 8;
        var low = (double)(index & 0xFF);
        var table = MFloatRandom.Sine;
        var sin = (float)(((table[(high + 1) & 0xFF] - (double)table[high]) * low * 0.00390625) + table[high]);
        var cosBase = (double)table[(high + 64) & 0xFF];
        var cos = (float)(((table[(high + 65) & 0xFF] - cosBase) * low * 0.00390625) + cosBase);
        return (sin, cos);
    }

    // __ftol2: truncation toward zero.
    private protected static long Truncate(double value) => (long)value;
}

/// <summary>
/// CXR_Model_Particles_TorchFire (GameClasses.dll 1012B7B0): flames of up to 120 triangle sprites, more
/// the nearer the camera, in six layers of decreasing size; each flame rises and narrows by a curve
/// of its cell of the time (×10), turns about the axis by the table and fades as it rises. anim0's low
/// byte picks the axis the flames rise along (1: X, 2: Y, else Z — then by the curve's full height),
/// bit 0x100 turns them over.
/// </summary>
public sealed class ParticlesTorchFireModel : ParticleSystemModel
{
    private const double AngleToIndex = 10430.37835047045;

    private static ReadOnlySpan<float> Layers => [14, 8, 5, 2, 1.5f, 1];

    private readonly SpritePoint[] _sprites = new SpritePoint[120];

    protected override float Reach => 48;

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var time = (float)(animation.Time0 * 10.0);
        var axis = (ushort)animation.Anim0 & 0xFF;
        var down = (animation.Anim0 & 0x100) != 0;
        var depth = frame.View.Depth(matrix.Translation);
        var count = 20;
        if (depth < 256)
        {
            count = 40;
        }

        foreach (var near in (ReadOnlySpan<float>)[128, 96, 64, 48])
        {
            if (depth < near)
            {
                count += 20;
            }
        }

        var floats = ParticleSystemTables.Floats;
        var bytes = ParticleSystemTables.Bytes;
        var index = 80;
        var drawn = 0;
        var remaining = count;
        for (var layer = 0; remaining > 0; layer++)
        {
            var n = Math.Min(remaining, 20);
            var size = Layers[layer] * 1.5f;
            var phase = (float)(((6.0 * layer) + time) * 256.0);
            var turn = (float)(time * 0.037037037);
            for (var k = 0; k < n; k++)
            {
                var cell = ((ushort)ParticlesModel.Fistp(phase) + (16 * (ushort)bytes[index & 0x1FF])) & 0xFFF;
                var x = cell * 0.00390625;
                var height = (float)(((0.125 * x) + 0.5) * x);
                var bend = (float)((height + (double)height) / (height + 2.0) * (floats[(index + 1) & 0x1FF] + 1.0));
                var (bendSin, _) = Table(ParticlesModel.Fistp(bend * AngleToIndex));
                var rest = (float)(32.0 - height);
                var radius = (float)(bendSin * (rest * 0.09375));
                var angle = (float)((floats[(index + 2) & 0x1FF] * 6.0) + turn);
                var (sin, cos) = Table(ParticlesModel.Fistp(((height * (double)height * 0.0099999998) + angle) * AngleToIndex));
                var across = (float)(sin * (double)radius);
                var along = (float)(cos * (double)radius);
                var alpha = (int)((Truncate(Math.Max(rest, 0) * 8.0) * (255 - Fog)) >> 8);
                var rise = (float)(height * (down ? -0.80000001 : 0.80000001));
                var position = axis switch
                {
                    1 => new Vector3(rise, along, across),
                    2 => new Vector3(across, rise, along),
                    _ => new Vector3(across, along, height),
                };

                _sprites[drawn++] = new SpritePoint(position, 0, size, Color(bytes[(index + 3) & 0x1FF], alpha));
                index += 4;
            }

            remaining -= n;
        }

        var geometry = Begin(frame, animation, matrix);
        geometry.Sprites(_sprites.AsSpan(0, drawn), matrix, SpriteFlags.Triangles);
        geometry.CountParticles(drawn);
    }

    // 1012B7B0's packing of a flame's colour from a table byte and its alpha.
    private static uint Color(int b, int alpha) => unchecked((uint)(
        (b >> 2) + ((255 - b) >> 3) + (((255 - b) << 11) & (int)0xFFFF0000)
        + (((b & ~3) + (2 * ((b & ~1) + ((b + (alpha << 8)) << 9)))) << 6)));
}

/// <summary>
/// CXR_Model_Particles_Explosion2 and Explosion2b (GameClasses.dll 1012D790, made by 10131570 and
/// 10131600): over two seconds (40 ticks of the time ×20), three layers of 20 sprites of a puff that
/// grows and rises along the world's up, then eight rings of 20 sprites spreading in the model's XY
/// plane, all fading; random numbers from the presets' table at anim0.
/// </summary>
public sealed class ParticlesExplosion2Model : ParticleSystemModel
{
    // +64…+76: the rings' spread, the puff's spread, the sprites' scale, the time the fade takes.
    private readonly float _ringSpread;
    private readonly float _puffSpread;
    private readonly float _scale;
    private readonly float _fadeTime;
    private readonly PointSprite[] _points = new PointSprite[20];

    private ParticlesExplosion2Model(float ringSpread, float puffSpread, float scale, float fadeTime) =>
        (_ringSpread, _puffSpread, _scale, _fadeTime) = (ringSpread, puffSpread, scale, fadeTime);

    private static ReadOnlySpan<float> RingSizes => [8, 6, 4, 3, 3, 3, 2, 2];

    protected override float Reach => 128;

    /// <summary>10131570: Particles_Explosion2.</summary>
    public static ParticlesExplosion2Model Explosion2() => new(12, 6, 1, 40);

    /// <summary>10131600: Particles_Explosion2b.</summary>
    public static ParticlesExplosion2Model Explosion2b() => new(36, 12, 3, 25);

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var time = (float)(animation.Time0 * 20.0);
        if (time > 40)
        {
            return;
        }

        // The world's up in the model's axes: the third row of the inverse matrix.
        var up = new Vector3(matrix.M13, matrix.M23, matrix.M33);
        var floats = ParticleSystemTables.Floats;
        var index = (int)animation.Anim0;
        var geometry = Begin(frame, animation, matrix);
        var drawn = 0;
        for (var layer = 0; layer < 3; layer++)
        {
            var part = time / (double)_fadeTime;
            var spread = (float)((Math.Sqrt(part) * _puffSpread * (layer + 1)) + 2.0);
            var fade = Math.Min(255.0 - (part * 255.0), 255) * 0.40000001;
            fade = Math.Max(fade, 0);
            var color = (uint)((((int)(Truncate(fade) * (255 - Fog)) >> 8) << 24) + 0x8080FF);
            for (var k = 0; k < 20; k++)
            {
                var r0 = floats[index & 0x1FF];
                var r1 = floats[(index + 1) & 0x1FF];
                var r2 = floats[(index + 2) & 0x1FF];
                var r3 = floats[(index + 3) & 0x1FF];
                index += 4;
                var z = (float)((r2 - 0.5) * spread);
                var lift = (r3 * 0.029999999 + 0.059999999) * time;
                var height = (float)((lift * lift) + (time * 0.02));
                _points[k] = new PointSprite(
                    new Vector3((float)((height * (double)up.X) + ((r0 - 0.5) * spread)), (float)((up.Y * (double)height) + ((r1 - 0.5) * spread)), (float)((up.Z * (double)height) + z)),
                    color);
            }

            var size = (float)(((time / (double)_fadeTime * 4.0) + 8.0) * _scale);
            geometry.PointSprites(_points, matrix, size, triangles: false);
            drawn += 20;
        }

        for (var ring = 0; ring < 8; ring++)
        {
            var since = (float)(time - (double)ring);
            var inverse = 1.0 / _fadeTime;
            var spread = (float)((Math.Sqrt(time * inverse) * ((ring * 0.1) + 1.0) * _ringSpread) + 2.0);
            var fade = Math.Max(255.0 - (inverse * since * 255.0), 0);
            var light = Math.Max(255.0 - (since * 8.0), 0);
            var alpha = ((int)(Truncate(fade) * (255 - Fog)) >> 8) << 24;
            for (var k = 0; k < 20; k++)
            {
                var angle = (floats[index & 0x1FF] + (double)floats[index & 0x1FF]) * Math.PI;
                var shade = Truncate(floats[(index + 1) & 0x1FF] * light);
                index += 2;
                _points[k] = new PointSprite(
                    new Vector3((float)(Math.Sin(angle) * spread), (float)(Math.Cos(angle) * spread), 0),
                    unchecked((uint)(shade + alpha + (16448 * (shade & ~3L)))));
            }

            geometry.PointSprites(_points, matrix, RingSizes[ring] * _scale, triangles: false);
            drawn += 20;
        }

        geometry.CountParticles(drawn);
    }
}
