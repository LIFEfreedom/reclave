using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;

namespace Reclave.Rendering;

/// <summary>
/// The original's CXR_Model_WaterTile (GameClasses.dll, classes "WaterTile" and "WaterTile2", one code
/// with two parsers; analysis/work/stage57/research-models.md §3): a rectangle of water or lava whose
/// height is the sum of three waves, h = Σ A_k · sin 2π(x·U_k + y·V_k + Xw·U_k/sizeX + Yw·V_k/sizeY −
/// t·T_k·2/3), with the phase taken from the world position of the tile so that neighbours of one size
/// join. The grid (1012E8B0) is denser near the camera, each edge by its own distance, and its columns
/// and rows run between the edges' divisions so that tiles meet along shared edges. Drawn with its
/// surface (WATERTILE3 without one) in the version <see cref="SurfaceMaterial"/> picks.
/// Касательные для environment cube/NV20/Fresnel считаются здесь по 1012E8B0; env-программы подключает SurfaceMaterial (#78). Поставляемые материалы
/// не используют reflection/refraction aliases; версия без доступной карты пропускается.
/// A lit version takes the scene's lights; the tile's physics
/// medium is unused by the data (no tile has PHYSMODEL), so the remake has none.
/// </summary>
public sealed class WaterTileModel : ProceduralModel
{
    /// <summary>The surface a tile takes without one (1012DF00).</summary>
    public const string DefaultSurface = "WATERTILE3";

    private const int MaxGrid = 64;

    private readonly bool _second;
    private SurfaceMaterial? _material;
    private IProceduralMaterials? _materials;
    private readonly FlickerLight[] _lights = new FlickerLight[3];

    // [18] [19], [22] [23], [24] [25], [26] [27], [28] [29], [68…70], [71…73] of the constructor (asm 462062).
    private Vector2 _size = new(512, 512);
    private Vector2 _texture = new(1, 1);
    private Vector2 _frequency = new(2, 2);
    private Vector2 _most = new(12, 12);
    private Vector2 _least = new(4, 4);
    private Vector3 _amplitude = new(15, 4.95f, 3);
    private static readonly Vector3 Speeds = new(0.5f, -0.3f, 1);

    // OnPostCreate: [20] [21] the inverse size, [62…64] U, [65…67] V.
    private Vector2 _inverseSize;
    private Vector3 _u;
    private Vector3 _v;

    private WaterTileModel(bool second) => _second = second;

    /// <summary>The tile's surface by name.</summary>
    public string SurfaceName { get; private set; } = "";

    /// <summary>"WaterTile:size,amp,surface,grid,maxgrid,freq" (10130610).</summary>
    public static WaterTileModel First() => new(second: false);

    /// <summary>"WaterTile2:surface,amp,sizeX,sizeY,texU,texV,freqX,freqY,gridX,gridY,maxX,maxY" (10130940).</summary>
    public static WaterTileModel Second() => new(second: true);

    /// <summary>The vertices across and along the grid of the last frame (for tests and the meter).</summary>
    internal (int Columns, int Rows) LastGrid { get; private set; }

    public override float BoundRadius(in ModelAnimation animation) =>
        MathF.Sqrt((_size.X * 0.5f * _size.X * 0.5f) + (_size.Y * 0.5f * _size.Y * 0.5f) + (48 * 48));

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (!ReferenceEquals(_materials, frame.Materials))
        {
            _materials = frame.Materials;
            _material = frame.Materials.Surface(SurfaceName);
        }

        if (_material is null)
        {
            return;
        }

        // Priority 15 for a transparent version of the surface, else 0, both before the transparent
        // effects of the frame (16 − depth / far).
        // A lit version (flag 1) takes the light of the scene around the tile into its vertices
        // (10166360, 1016C2B0 diffuse, 1016D550 specular). The scene's light list comes with step 8
        // Запечённый свет берётся пробой в каждой вершине сетки (решения, п. 23): плитка в 2048
        // единиц с одной пробой в центре чернела целиком, когда центр попадал в тёмную точку
        // дерева (лава Outland_Wastes); цвет центра остаётся только для мира без пробы.
        var color = 0xFFFFFFFFu;
        if ((_material.Surface.Flags & SurfaceFlags.Lighting) != 0 && frame.Light is { } light)
        {
            var c = light(matrix.Translation);
            color = 0xFF000000u | (Channel(c.X) << 16) | (Channel(c.Y) << 8) | Channel(c.Z);
        }

        var geometry = frame.Geometry;
        geometry.Begin(_material, new DrawPriority(false, _material.Transparent ? 15 : 0, matrix.Translation), animation.Time0);
        var lit = (_material.Surface.Flags & SurfaceFlags.Lighting) != 0;
        var count = lit && (_material.Surface.Flags & SurfaceFlags.NoDynamicLight) == 0
            ? frame.Lights.Select(matrix.Translation, BoundRadius(animation), _lights) : 0;
        Build(geometry, frame.View, animation.Time0, matrix, color, _lights.AsSpan(0, count), lit,
            lit ? frame.ModelLight : null);
    }

    protected override void OnCreate(string parameters)
    {
        var fields = parameters.Split(',');
        string Field(int i) => i < fields.Length ? fields[i] : "";
        bool Has(int i, out float value)
        {
            var text = Field(i);
            value = text.Length > 0 ? ObjectPlacement.ParseFloat(text) : 0;
            return text.Length > 0;
        }

        void Amplitude(float amplitude) => _amplitude = new Vector3(amplitude, (float)(0.33000001f * (double)amplitude), (float)(amplitude * (double)0.2f));

        float value;
        if (!_second)
        {
            if (Has(0, out value))
            {
                _size = new Vector2(value);
            }

            if (Has(1, out value))
            {
                Amplitude(value);
            }

            if (Field(2).Length > 0)
            {
                SurfaceName = Field(2).Trim();
            }

            if (Has(3, out value))
            {
                _least = new Vector2(value);
            }

            if (_least == Vector2.Zero)
            {
                _least = new Vector2(4);
            }

            if (Has(4, out value))
            {
                _most = new Vector2(value);
            }

            if (_most == Vector2.Zero)
            {
                _most = new Vector2(12);
            }

            if (Has(5, out value))
            {
                _frequency = new Vector2(value);
            }
        }
        else
        {
            if (Field(0).Length > 0)
            {
                SurfaceName = Field(0).Trim();
            }

            if (Has(1, out value))
            {
                Amplitude(value);
            }

            if (Has(2, out value))
            {
                _size.X = value;
            }

            if (Has(3, out value))
            {
                _size.Y = value;
            }

            if (Has(4, out value))
            {
                _texture.X = value;
            }

            if (Has(5, out value))
            {
                _texture.Y = value;
            }

            if (Has(6, out value))
            {
                _frequency.X = value;
            }

            if (Has(7, out value))
            {
                _frequency.Y = value;
            }

            if (Has(8, out value))
            {
                _least.X = value;
            }

            if (Has(9, out value))
            {
                _least.Y = value;
            }

            if (Has(10, out value))
            {
                _most.X = value;
            }

            if (Has(11, out value))
            {
                _most.Y = value;
            }

            // Only X is checked for 0.
            if (_least.X == 0)
            {
                _least = new Vector2(4);
            }

            if (_most.X == 0)
            {
                _most = new Vector2(12);
            }
        }

        PostCreate();
    }

    // 1012DF00.
    private void PostCreate()
    {
        _inverseSize = new Vector2(1 / _size.X, 1 / _size.Y);
        _least = Vector2.Clamp(_least, new Vector2(2), new Vector2(MaxGrid));
        _most = Vector2.Min(Vector2.Max(_most, _least), new Vector2(MaxGrid));
        _u = new Vector3(_frequency.X * 0.1f, _frequency.X * 0.64999998f, _frequency.X * -0.69f);
        _v = new Vector3(_frequency.Y * 0.89999998f, _frequency.Y * -1.78f, _frequency.Y * 3.3000002f);
        if (SurfaceName.Length == 0)
        {
            SurfaceName = DefaultSurface;
        }

        Radius = BoundRadius(new ModelAnimation());
        AddSurface(SurfaceName);
    }

    /// <summary>1012E8B0's grid and waves into the open batch of <paramref name="geometry"/>, in the world.</summary>
    internal void Build(DynamicGeometry geometry, in GeometryView view, float time, in Matrix4x4 matrix, uint color = 0xFFFFFFFF,
        ReadOnlySpan<FlickerLight> lights = default, bool lighting = false, Func<Vector3, Reclave.Formats.Worlds.BspLightSample>? modelLight = null)
    {
        // The density of each edge by its middle's distance from the eye beyond the tile's radius in
        // the plane (and 32 up): bottom (y = −sy/2), top, right (x = +sx/2), left.
        var half = _size * 0.5f;
        var reach = (float)Math.Sqrt((half.Y * (double)half.Y) + (half.X * (double)half.X) + 1024.0);
        var eye = view.Eye;
        var bottom = Density(_most.X, _least.X, Beyond(new Vector3(0, -half.Y, 0), matrix, eye, reach));
        var top = Density(_most.X, _least.X, Beyond(new Vector3(0, half.Y, 0), matrix, eye, reach));
        var right = Density(_most.Y, _least.Y, Beyond(new Vector3(half.X, 0, 0), matrix, eye, reach));
        var left = Density(_most.Y, _least.Y, Beyond(new Vector3(-half.X, 0, 0), matrix, eye, reach));

        // τ = −t · 20 / 30; the phase's constant part from the tile's world position.
        var origin = matrix.Translation;
        var tau = time * -20.0 * 0.033333335f;
        var c0 = (float)((origin.X * (double)_u.X * _inverseSize.X) + (_v.X * (double)_inverseSize.Y * origin.Y) + (tau * Speeds.X));
        var c1 = (float)((origin.X * (double)_u.Y * _inverseSize.X) + (_v.Y * (double)_inverseSize.Y * origin.Y) + (tau * Speeds.Y));
        var c2 = (float)((origin.X * (double)_u.Z * _inverseSize.X) + (_v.Z * (double)_inverseSize.Y * origin.Y) + (tau * Speeds.Z));

        var stepBottom = 1 / bottom;
        var stepTop = 1 / top;
        var stepRight = 1 / right;
        var stepLeft = 1 / left;
        var columns = X87.Fistp((float)(Math.Max(bottom, top) - 0.001f - 0.5f)) + 2;
        var rows = X87.Fistp((float)(Math.Max(right, left) - 0.001f - 0.5f)) + 2;
        LastGrid = (columns, rows);

        var first = geometry.Reserve(columns * rows);
        float a = 0, b = 0;
        for (var i = 0; i < columns; i++)
        {
            var ba = (double)b - a;
            float d = 0, c = 0;
            for (var j = 0; j < rows; j++)
            {
                double dc = d - c;
                var x = ((ba * c) + a) / (1.0 - (dc * ba));
                var y = (dc * x) + c;
                var (sin0, cos0) = Wave((y * _v.X) + (x * _u.X) + c0);
                var (sin1, cos1) = Wave((y * _v.Y) + (x * _u.Y) + c1);
                var (sin2, cos2) = Wave((y * _v.Z) + (x * _u.Z) + c2);
                var height = (float)((sin2 * (double)_amplitude.Z) + (sin1 * (double)_amplitude.Y) + (sin0 * (double)_amplitude.X));
                var local = new Vector3((float)((x - 0.5) * _size.X), (float)((y - 0.5) * _size.Y), height);
                var dx = (float)(((_u.Z * (double)cos2 * _amplitude.Z) + (_u.Y * (double)cos1 * _amplitude.Y) + (_u.X * (double)_amplitude.X * cos0)) * (2 * Math.PI) * _inverseSize.X);
                var dy = (float)(((_v.Z * (double)cos2 * _amplitude.Z) + (_v.Y * (double)cos1 * _amplitude.Y) + (_v.X * (double)_amplitude.X * cos0)) * (2 * Math.PI) * _inverseSize.Y);
                var inverse = 1 / MathF.Sqrt((dy * dy) + (dx * dx) + 1);
                var normal = Vector3.TransformNormal(new Vector3(-dx * inverse, -dy * inverse, inverse), matrix);
                var uv = new Vector2((float)(x * _texture.X), (float)(y * _texture.Y));
                var position = Vector3.Transform(local, matrix);
                var diffuse = color;
                uint? specular = null;
                if (lighting)
                {
                    var light = modelLight is { } probe ? LightProbe.Diffuse(probe(position), normal)
                        : new Vector3((color >> 16) & 255, (color >> 8) & 255, color & 255) / 255;
                    var spec = Vector3.Zero;
                    foreach (var source in lights)
                    {
                        light += DynamicLights.Diffuse(source, position, normal, world: false) * (256f / 255);
                        spec += Specular(source, position, normal, view.Eye);
                    }
                    diffuse = Pack(light);
                    specular = Pack(spec);
                }
                // 1012E8B0: независимая нормировка двух касательных, до матрицы модели.
                var tangent = Vector3.TransformNormal(Vector3.Normalize(new Vector3(0, 1, dx)), matrix);
                var binormal = Vector3.TransformNormal(Vector3.Normalize(new Vector3(1, 0, dy)), matrix);
                geometry.Vertex(position, uv, diffuse, normal, specular, tangent, binormal);
                d = Clamp01(d + stepRight);
                c = Clamp01(c + stepLeft);
            }

            a = Clamp01(a + stepBottom);
            b = Clamp01(b + stepTop);
        }

        // Vertex (i, j) is first + i·rows + j here (columns outer); the original's strips run along
        // the rows: (i, j), (i, j + 1) for each i — as triangles with the strip's alternating order.
        for (var j = 0; j < rows - 1; j++)
        {
            for (var i = 0; i < columns - 1; i++)
            {
                var p = first + (i * rows) + j;
                var q = p + rows;
                geometry.Triangle(p, p + 1, q);
                geometry.Triangle(q, p + 1, q + 1);
            }
        }
    }

    // The MFloat sine table at the phase in turns: (float)((p + p)·π), × 65536/2π as a float, fistp; the high
    // byte of the 16 bits an entry, the low byte the interpolation; cosine 64 entries on.
    private static (float Sin, float Cos) Wave(double phase)
    {
        var angle = (float)((phase + phase) * Math.PI);
        var index = X87.Fistp((float)(angle * (double)10430.378f)) & 0xFFFF;
        var high = index >> 8;
        var low = (float)(index & 0xFF);
        var table = MFloatRandom.Sine;
        var s0 = table[high];
        var c0 = table[(high + 64) & 0xFF];
        var sin = (float)(((table[(high + 1) & 0xFF] - (double)s0) * low * 0.00390625) + s0);
        var cos = (float)(((table[(high + 65) & 0xFF] - (double)c0) * low * 0.00390625) + c0);
        return (sin, cos);
    }

    private static float Beyond(Vector3 local, in Matrix4x4 matrix, Vector3 eye, float reach) =>
        Math.Max(0, Vector3.Distance(Vector3.Transform(local, matrix), eye) - reach);

    private static float Density(float most, float least, float beyond) => Math.Max(least, most - 1 - (beyond * 0.015625f));

    private static uint Channel(float light) => (uint)Math.Clamp(light * 255, 0, 255);

    private static uint Pack(Vector3 color) => 0xFF000000 | Channel(color.X) << 16 | Channel(color.Y) << 8 | Channel(color.Z);

    /// <summary>1016D550: отражённый луч взгляда, pow4 и линейное затухание, сила 1,5.</summary>
    internal static Vector3 Specular(in FlickerLight light, Vector3 position, Vector3 normal, Vector3 eye)
    {
        var delta = light.Position - position;
        var distance = delta.Length();
        var incident = position - eye;
        if (distance <= 1e-6f || distance >= light.Radius || incident.LengthSquared() <= 1e-12f) return Vector3.Zero;
        var reflected = Vector3.Normalize(Vector3.Reflect(incident, normal));
        var cosine = Math.Max(0, Vector3.Dot(reflected, delta / distance));
        return light.Color * (cosine * cosine * cosine * cosine * (1 - distance / light.Radius) * 1.5f * (256f / 255));
    }

    private static float Clamp01(float x) => (float)((Math.Abs(x) - Math.Abs(x - 1.0) + 1.0) * 0.5);
}
