using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Rendering;

/// <summary>
/// The original's CXR_Model_Sphere (GameClasses.dll, class "Sphere": keys 10120B60, defaults 101211F0,
/// post-processing 10121100, frame 10121500, vertex 10120530, mesh 10121AC0;
/// analysis/work/stage57/research-spheres-butterfly-orphan.md): a sphere of SEG rings and SID sides with
/// a surface, its radius, texture coordinates and colour wavering by the effects' noise of a phase that
/// depends on the vertex's direction, the whole turned by noise and speeds (RO0…RO3), scaled (SCL) and,
/// without worldrot, turned with the model — but only when it turns or scales at all (the original's
/// quirk: a plain sphere ignores the model's rotation). Fades in and out over FT seconds; flags:
/// clampcolors, bendnormals, fadepoles, postscale, shade, flatshade, worldrot, cullsort, fadeedges.
/// cullsort draws a second copy with the triangles turned over 0.02 later; flatshade gives each
/// triangle its own vertices with the face's normal (the remake's normal; the original's 100E7ED0 is not
/// ported, only IceShield uses it); shade draws only debug lines in the original and nothing here.
/// </summary>
public sealed class SphereModel : ProceduralModel
{
    private readonly bool _expand;
    private float _duration = 3;
    private float _surfacePriority;

    public SphereModel() { }

    // ExpandSphere использует подтверждённую общую сетку и численные помощники Sphere.
    internal SphereModel(bool expand)
    {
        _expand = expand;
        if (expand) _radius0 = 10;
    }

    internal float GrowingRadius(float time) => (float)(((_radius1 - (double)_radius0) / _duration) * time + _radius0);
    /// <summary>The FLG names in bit order (off_102012E8).</summary>
    public static readonly ImmutableArray<string> FlagNames =
        ["clampcolors", "bendnormals", "fadepoles", "postscale", "shade", "flatshade", "worldrot", "cullsort", "fadeedges"];

    /// <summary>The most rings and sides a name may ask for (docs/decisions.md, 67): the game has 20.</summary>
    public const int MaxParts = 128;

    private const int ClampColors = 1;
    private const int BendNormals = 2;
    private const int FadePoles = 4;
    private const int PostScale = 8;
    private const int FlatShade = 0x20;
    private const int WorldRotation = 0x40;
    private const int CullSort = 0x80;
    private const int FadeEdges = 0x100;

    private SurfaceMaterial? _material;
    private IProceduralMaterials? _materials;
    private Vertex[] _vertices = [];
    private Vector3[] _bentNormals = [];
    private readonly FlickerLight[] _lights = new FlickerLight[2];

    public string Surface { get; private set; } = "";

    public int Segments { get; private set; } = 10;

    public int Sides { get; private set; } = 10;

    // RA0…RA3, LOF, WOF, RO3, RO0, RO1, RO2, SCL, TX0…TX3, CO0…CO3, PTH, FLG.
    private float _radius0 = 100;
    private float _radius1 = 100;
    private float _radiusPhase;
    private float _radiusTime;
    private Vector3 _localOffset;
    private Vector3 _worldOffset;
    private Vector3 _turn;
    private Vector3 _turnSpeed;
    private Vector3 _turnNoise;
    private float _turnNoiseRate;
    private Vector3 _scale = Vector3.One;
    private Vector2 _texOffset;
    private Vector2 _texScale = Vector2.One;
    private Vector2 _texNoise;
    private Vector2 _texNoiseRate;
    private Vector4 _color0 = new(255, 255, 255, 255);
    private Vector4 _color1;
    private float _colorPhase;
    private float _colorTime;
    private float _poleThreshold = 0.9f;
    private int _flags = 5;

    private readonly record struct Vertex(Vector3 Position, Vector3 Normal, Vector2 Uv, uint Color);

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (!ReferenceEquals(_materials, frame.Materials))
        {
            _materials = frame.Materials;
            _material = frame.Materials.Surface(Surface);
        }

        var count = Build(frame.View, animation, matrix);
        if (_expand && (_flags & BendNormals) != 0 && (_flags & FlatShade) == 0) Bend(count);
        if (_expand && (_flags & (0x10 | FlatShade)) != 0)
        {
            var lights = _material is { } material && (material.Surface.Flags & Reclave.Formats.Surfaces.SurfaceFlags.NoDynamicLight) != 0
                ? 0 : frame.Lights.Select(matrix.Translation, BoundRadius(animation), _lights);
            var modelLight = frame.ModelLight?.Invoke(matrix.Translation);
            for (var i = 0; i < count; i++)
            {
                var v = _vertices[i];
                var light = modelLight is { } baked ? LightProbe.Diffuse(baked, v.Normal) : frame.Light?.Invoke(v.Position) ?? Vector3.One;
                for (var j = 0; j < lights; j++)
                    light += DynamicLights.Diffuse(_lights[j], v.Position, v.Normal, world: false) * (2 * 256f / 255);
                _vertices[i] = v with { Color = Lit(v.Color, light) };
            }
        }
        var geometry = frame.Geometry;
        var point = matrix.Translation;
        var priority = _expand ? _surfacePriority : 0;
        geometry.Begin(_material, new DrawPriority(true, priority + ((_flags & CullSort) != 0 ? -0.0099999998f : 0), point), animation.Time0);
        Emit(geometry, count, reversed: false);
        if ((_flags & CullSort) != 0)
        {
            geometry.Begin(_material, new DrawPriority(true, priority + 0.0099999998f, point), animation.Time0);
            Emit(geometry, count, reversed: true);
        }
    }

    protected override void OnCreate(string parameters)
    {
        EvaluateKeys(parameters);
        if (_expand) _surfacePriority += 0.5f;

        // 10121100.
        _turnSpeed *= 0.1f;
        _turnNoise *= 0.1f;
        _turnNoiseRate *= 0.1f;
        _texNoise *= 0.1f;
        _texNoiseRate *= 0.1f;
        _colorTime *= 0.1f;
        Radius = _radius1;
        AddSurface(Surface);
    }

    protected override void OnEvaluateKey(in ProceduralModelParameter parameter)
    {
        var value = parameter.Value;
        switch (parameter.Key)
        {
            case "SU":
                var separator = value.AsSpan().IndexOfAny(' ', '#');
                Surface = separator < 0 ? value : value[..separator];
                if (_expand)
                {
                    var hash = value.IndexOf('#');
                    _surfacePriority = hash < 0 ? 0 : Float(value[(hash + 1)..]) * 0.01f;
                }
                break;
            case "SEG": Segments = Math.Min(KeyFlags.Number(value), MaxParts); break;
            case "SID": Sides = Math.Min(KeyFlags.Number(value), MaxParts); break;
            case "RA0": _radius0 = Float(value); break;
            case "RA1": _radius1 = Float(value); break;
            case "DU" when _expand: _duration = Float(value); break;
            case "RA2": _radiusPhase = Float(value); break;
            case "RA3": _radiusTime = Float(value); break;
            case "LOF": _localOffset = ObjectPlacement.ParseVector(value); break;
            case "WOF": _worldOffset = ObjectPlacement.ParseVector(value); break;
            case "RO0": _turnSpeed = ObjectPlacement.ParseVector(value); break;
            case "RO1": _turnNoise = ObjectPlacement.ParseVector(value); break;
            case "RO2": _turnNoiseRate = Float(value); break;
            case "RO3": _turn = ObjectPlacement.ParseVector(value); break;
            case "SCL": _scale = ObjectPlacement.ParseVector(value); break;
            case "TX0": _texOffset = Vector2Of(value); break;
            case "TX1": _texScale = Vector2Of(value); break;
            case "TX2": _texNoise = Vector2Of(value); break;
            case "TX3": _texNoiseRate = Vector2Of(value); break;
            case "CO0": _color0 = ParticleParameters.ParseColor(value, _color0); break;
            case "CO1": _color1 = ParticleParameters.ParseColor(value, _color1); break;
            case "CO2": _colorPhase = Float(value); break;
            case "CO3": _colorTime = Float(value); break;
            case "FT": FadeTime = Float(value); break;
            case "FLG": _flags = KeyFlags.Parse(value, FlagNames); break;
            case "PTH": _poleThreshold = Float(value); break;
        }
    }

    // 10121500 and 10121AC0 into _vertices; gives their number.
    private int Build(in GeometryView view, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var time = animation.Time0;
        if (_expand && (_duration <= 0 || time < 0 || time > _duration)) return 0;
        var fade = _expand ? (float)(Fade(animation) * (1 - time / (double)_duration)) : FadeOf(animation);
        var seed = (int)animation.Anim0;

        // The sphere's rotation (+4448), row vectors as the original's.
        var m = Matrix4x4.Identity;
        var turned = false;
        if (_turnSpeed != Vector3.Zero || _turn != Vector3.Zero || _turnNoise != Vector3.Zero)
        {
            turned = true;
            float TurnPhase(int i) => (float)(_expand
                ? (MFloatRandom.GetRand(i) * 100.0 + time) * _turnNoiseRate
                : _turnNoiseRate * (double)time + MFloatRandom.GetRand(i) * 100.0);
            var z = (float)(((Noise(TurnPhase(seed)) - 0.5) * _turnNoise.Z) + (_turnSpeed.Z * (double)time) + _turn.Z);
            TurnZ(ref m, z);
            var y = (float)(((Noise(TurnPhase(seed + 1)) - 0.5) * _turnNoise.Y) + (_turnSpeed.Y * (double)time) + _turn.Y);
            TurnY(ref m, y);
            var x = (float)(((Noise(TurnPhase(seed + 2)) - 0.5) * _turnNoise.X) + (_turnSpeed.X * (double)time) + _turn.X);
            TurnX(ref m, x);
            seed += 3;
        }

        if (_scale != Vector3.One)
        {
            turned = true;
            if ((_flags & PostScale) == 0)
            {
                m.M11 *= _scale.X; m.M12 *= _scale.X; m.M13 *= _scale.X;
                m.M21 *= _scale.Y; m.M22 *= _scale.Y; m.M23 *= _scale.Y;
                m.M31 *= _scale.Z; m.M32 *= _scale.Z; m.M33 *= _scale.Z;
            }
            else
            {
                m.M11 *= _scale.X; m.M21 *= _scale.X; m.M31 *= _scale.X;
                m.M12 *= _scale.Y; m.M22 *= _scale.Y; m.M32 *= _scale.Y;
                m.M13 *= _scale.Z; m.M23 *= _scale.Z; m.M33 *= _scale.Z;
            }
        }

        if ((_flags & WorldRotation) == 0)
        {
            var rotation = matrix with { M41 = 0, M42 = 0, M43 = 0 };
            m *= rotation;
        }

        // The normals' matrix (+4512): the inverse transpose, its rows made orthonormal.
        var normals = Matrix4x4.Invert(m with { M41 = 0, M42 = 0, M43 = 0, M44 = 1 }, out var inverse) ? Matrix4x4.Transpose(inverse) : Matrix4x4.Identity;
        var r0 = Vector3.Normalize(new Vector3(normals.M11, normals.M12, normals.M13));
        var r2 = Vector3.Normalize(Vector3.Cross(r0, new Vector3(normals.M21, normals.M22, normals.M23)));
        var r1 = Vector3.Cross(r2, r0);
        var normalMatrix = new Matrix4x4(r0.X, r0.Y, r0.Z, 0, r1.X, r1.Y, r1.Z, 0, r2.X, r2.Y, r2.Z, 0, 0, 0, 0, 1);

        var context = new VertexContext(this, time, fade, seed, turned, m, normalMatrix, matrix.Translation + _worldOffset, view.Forward);
        var sides = Sides;
        var segments = Segments;
        var count = sides + ((segments - 1) * (sides + 1)) + sides;
        if (sides <= 0 || segments < 2)
        {
            return 0;
        }

        if (_vertices.Length < count)
        {
            _vertices = new Vertex[count];
        }

        var n = 0;
        for (var i = 0; i < sides; i++)
        {
            _vertices[n++] = context.Vertex(new Vector3(0, 0, 1), new Vector2((float)((i + 0.5) / sides), 0));
        }

        for (var k = 1; k < segments; k++)
        {
            var v = (float)(k / (double)segments);
            var theta = (_expand ? k / (double)segments : v) * Math.PI;
            var cosTheta = (float)Math.Cos(theta);
            var sinTheta = (float)Math.Sin(theta);
            for (var j = 0; j <= sides; j++)
            {
                var u = j / (double)sides;
                var phi = (float)(Math.PI * 2 * u);
                var dx = (float)(Math.Cos(Math.PI * 2 * u) * sinTheta);
                var dy = (float)(Math.Sin(phi) * sinTheta);
                _vertices[n++] = context.Vertex(new Vector3(dx, dy, cosTheta), new Vector2((float)u, v));
            }
        }

        for (var i = 0; i < sides; i++)
        {
            _vertices[n++] = context.Vertex(new Vector3(0, 0, -1), new Vector2((float)((i + 0.5) / sides), 1));
        }

        return n;
    }

    // 10121AC0's triangles over the vertices; turned over for cullsort's second copy; flatshade unshares them.
    private void Emit(DynamicGeometry geometry, int count, bool reversed)
    {
        if (count == 0)
        {
            return;
        }

        var sides = Sides;
        var segments = Segments;
        var flat = (_flags & FlatShade) != 0;
        var first = flat ? 0 : geometry.Reserve(count);
        if (!flat)
        {
            for (var i = 0; i < count; i++)
            {
                var v = _vertices[i];
                geometry.Vertex(v.Position, v.Uv, v.Color, v.Normal);
            }
        }

        void Triangle(int a, int b, int c)
        {
            if (reversed)
            {
                (b, c) = (c, b);
            }

            if (!flat)
            {
                geometry.Triangle(first + a, first + b, first + c);
                return;
            }

            var va = _vertices[a];
            var vb = _vertices[b];
            var vc = _vertices[c];
            var normal = Vector3.Cross(vb.Position - va.Position, vc.Position - va.Position);
            normal = normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.UnitZ;
            var at = geometry.Reserve(3);
            geometry.Vertex(va.Position, va.Uv, va.Color, normal);
            geometry.Vertex(vb.Position, vb.Uv, vb.Color, normal);
            geometry.Vertex(vc.Position, vc.Uv, vc.Color, normal);
            geometry.Triangle(at, at + 1, at + 2);
        }

        for (var i = 0; i < sides; i++)
        {
            Triangle(i, sides + i + 1, sides + i);
        }

        for (var row = 0; row < segments - 2; row++)
        {
            for (var c = 0; c < sides; c++)
            {
                var a = c + sides + (row * (sides + 1));
                var b = a + sides + 2;
                Triangle(a, a + 1, b);
                Triangle(b, b - 1, a);
            }
        }

        var bottom = (sides + 1) * (segments - 2);
        for (var j = 0; j < sides; j++)
        {
            Triangle(j + bottom + sides, j + bottom + sides + 1, bottom + (2 * sides) + j + 1);
        }
    }

    // 100E7CA0: сумма ненормализованных нормалей граней, затем нормализация каждой вершины.
    private void Bend(int count)
    {
        if (count == 0) return;
        if (_bentNormals.Length < count) _bentNormals = new Vector3[count];
        _bentNormals.AsSpan(0, count).Clear();
        void Add(int a, int b, int c)
        {
            var normal = Vector3.Cross(_vertices[b].Position - _vertices[a].Position, _vertices[c].Position - _vertices[a].Position);
            _bentNormals[a] += normal; _bentNormals[b] += normal; _bentNormals[c] += normal;
        }
        for (var i = 0; i < Sides; i++) Add(i, Sides + i + 1, Sides + i);
        for (var row = 0; row < Segments - 2; row++)
        {
            for (var side = 0; side < Sides; side++)
            {
                var a = side + Sides + row * (Sides + 1);
                var b = a + Sides + 2;
                Add(a, a + 1, b); Add(b, b - 1, a);
            }
        }
        var bottom = (Sides + 1) * (Segments - 2);
        for (var i = 0; i < Sides; i++) Add(i + bottom + Sides, i + bottom + Sides + 1, bottom + 2 * Sides + i + 1);
        for (var i = 0; i < count; i++) _vertices[i] = _vertices[i] with { Normal = DynamicGeometry.Normalize87(_bentNormals[i]) };
    }

    // 10121500: the smaller of the fade in from time0 and out before time1 over FT; 0 at time 0.
    private float FadeOf(in ModelAnimation animation)
    {
        var time = animation.Time0;
        var duration = animation.Time1;
        var fadeTime = FadeTime;
        var left = duration - time;
        var fadeIn = time <= 0 ? 0 : time >= fadeTime ? 1 : time / fadeTime;
        float fadeOut;
        if (duration <= 0)
        {
            fadeOut = 1;
        }
        else if (left <= 0)
        {
            fadeOut = 0;
        }
        else
        {
            fadeOut = left >= fadeTime ? 1 : left / fadeTime;
        }

        return Math.Min(fadeIn, fadeOut);
    }

    private readonly record struct VertexContext(SphereModel Sphere, float Time, float Fade, int Seed, bool Turned, Matrix4x4 Rotation, Matrix4x4 Normals, Vector3 Origin, Vector3 Forward)
    {
        // 10120530.
        public Vertex Vertex(Vector3 direction, Vector2 uv)
        {
            var s = Sphere;
            var phase = (float)(Noise((float)((direction.X * 0.029999999) + 1.0)) + (double)Noise((float)((direction.Y * 0.050000001) + 1.0)) + Noise((float)((direction.Z * 0.07) + 1.0)));
            var r = s._expand ? ((s._radius1 - (double)s._radius0) / s._duration) * Time + s._radius0
                : (Noise((float)((s._radiusTime * (double)Time) + (phase * (double)s._radiusPhase))) * (double)(s._radius1 - s._radius0)) + s._radius0;
            var local = new Vector3((float)(direction.X * r), (float)(direction.Y * r), (float)(direction.Z * r));
            var u = uv.X + s._texOffset.X;
            var v = (float)(uv.Y + (double)s._texOffset.Y);
            var phaseU = s._expand ? (MFloatRandom.GetRand(Seed) + (double)Time + phase) * s._texNoiseRate.X : s._texNoiseRate.X * (double)Time + MFloatRandom.GetRand(Seed) + phase;
            var phaseV = s._expand ? (MFloatRandom.GetRand(Seed + 1) + (double)Time + phase) * s._texNoiseRate.Y : s._texNoiseRate.Y * (double)Time + MFloatRandom.GetRand(Seed + 1) + phase;
            u = (float)((Noise((float)phaseU) * (double)s._texNoise.X) + u);
            var nv = Noise((float)phaseV) * (double)s._texNoise.Y;
            u *= s._texScale.X;
            v = (float)((nv + v) * s._texScale.Y);

            var colorPhase = s._expand ? (phase * (double)s._colorPhase + Time) * s._colorTime : s._colorTime * (double)Time + phase * (double)s._colorPhase;
            var n = Noise((float)colorPhase) - 0.5;
            var red = (float)((n * s._color1.X) + s._color0.X);
            var green = (float)((n * s._color1.Y) + s._color0.Y);
            var blue = (float)((n * s._color1.Z) + s._color0.Z);
            double alpha = (float)((n * s._color1.W) + s._color0.W);
            var flags = s._flags;
            if ((flags & ClampColors) != 0)
            {
                red = Math.Clamp(red, 0, 255);
                green = Math.Clamp(green, 0, 255);
                blue = Math.Clamp(blue, 0, 255);
                alpha = Math.Clamp(alpha, 0, 255);
            }

            if ((flags & FadePoles) != 0)
            {
                var pole = Math.Abs(direction.Z);
                if (pole > s._poleThreshold)
                {
                    alpha *= 1 - ((pole - s._poleThreshold) / (1.0 - s._poleThreshold));
                }
            }

            var a = (float)(alpha * Fade);
            local += s._localOffset;
            var normal = direction;
            if (Turned)
            {
                local = Vector3.Transform(local, Rotation);
                if ((flags & BendNormals) == 0)
                {
                    normal = Vector3.TransformNormal(direction, Normals);
                }
            }

            if ((flags & FadeEdges) != 0)
            {
                var edge = Math.Max(0, Math.Abs(Vector3.Dot(normal, Forward)) - 0.1);
                a = (float)(edge * a * 1.1111112f);
            }

            var color = (Channel(a) << 24) | (Channel(red) << 16) | (Channel(green) << 8) | Channel(blue);
            return new Vertex(local + Origin, normal, new Vector2(u, v), color);
        }

        // __ftol2, at most 255; below 0 the integer wraps as the original's packing does.
        private static uint Channel(float value) => (uint)Math.Min(X87.Truncate(value), 255) & 0xFF;
    }

    private static float Noise(float x) => NoiseTables.Effect(x);

    // 100E85C0: умножение каналов света с делителем 256, включая альфу света 255.
    private static uint Lit(uint color, Vector3 light)
    {
        static uint Channel(uint c, float l) => (c * (uint)Math.Clamp(X87.Truncate(l * 255), 0, 255)) >> 8;
        return (((color >> 24) * 255 >> 8) << 24) | (Channel((color >> 16) & 255, light.X) << 16)
            | (Channel((color >> 8) & 255, light.Y) << 8) | Channel(color & 255, light.Z);
    }

    private static float Float(string value) => ObjectPlacement.ParseFloat(value);

    private static Vector2 Vector2Of(string value)
    {
        var v = ObjectPlacement.ParseVector(value);
        return new Vector2(v.X, v.Y);
    }

    // 1002F310, 1002F280, 1002F1F0: each row of the rotation turned about Z, Y, X by turns.
    private static void TurnZ(ref Matrix4x4 m, float turns)
    {
        var (s, c) = SinCos(turns);
        (m.M11, m.M12) = ((float)((c * m.M11) + (s * m.M12)), (float)((c * m.M12) - (s * m.M11)));
        (m.M21, m.M22) = ((float)((s * m.M22) + (c * m.M21)), (float)((c * m.M22) - (s * m.M21)));
        (m.M31, m.M32) = ((float)((c * m.M31) + (s * m.M32)), (float)((c * m.M32) - (s * m.M31)));
    }

    private static void TurnY(ref Matrix4x4 m, float turns)
    {
        var (s, c) = SinCos(turns);
        s = -s;
        (m.M11, m.M13) = ((float)((c * m.M11) + (s * m.M13)), (float)((c * m.M13) - (s * m.M11)));
        (m.M21, m.M23) = ((float)((s * m.M23) + (c * m.M21)), (float)((c * m.M23) - (s * m.M21)));
        (m.M31, m.M33) = ((float)((c * m.M31) + (s * m.M33)), (float)((c * m.M33) - (s * m.M31)));
    }

    private static void TurnX(ref Matrix4x4 m, float turns)
    {
        var (s, c) = SinCos(turns);
        (m.M12, m.M13) = ((float)((c * m.M12) + (s * m.M13)), (float)((c * m.M13) - (s * m.M12)));
        (m.M22, m.M23) = ((float)((c * m.M22) + (s * m.M23)), (float)((c * m.M23) - (s * m.M22)));
        (m.M32, m.M33) = ((float)((c * m.M32) + (s * m.M33)), (float)((c * m.M33) - (s * m.M32)));
    }

    private static (double Sin, double Cos) SinCos(float turns)
    {
        var angle = turns * (double)6.2831855f;
        return ((float)Math.Sin(angle), Math.Cos(angle));
    }
}
