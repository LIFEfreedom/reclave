using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Registry;

namespace Reclave.Rendering;

/// <summary>GC:100F97A0/100F9C90: частицы кольца, отдельные от позднего CXR_Model_Particles.</summary>
public sealed class ExpandRingModel : ProceduralModel
{
    private readonly float[] _move = [0, 0, 0, 0, 0, 100];
    private readonly float[] _size = [10, 10, 10, 10, 0];
    private readonly float[] _rotation = [0, 0, 0, 0, 0];
    private readonly float[] _alpha = [1, 1, 0, 0, 0];
    private readonly List<SpritePoint> _points = [];
    private string _surface = "DotParticle";
    private float _drawOrder = .5f, _life = 3, _lifeNoise, _offset, _offsetNoise, _velocity, _velocityNoise, _slowdown;
    private Vector3 _acceleration, _accelerationNoise, _rotate, _rotateOffset;
    private float _spreadA = 1, _spreadB = 1, _angleA, _angleB, _angleRateA, _angleRateB;
    private float _ringDuration = 3, _radius0 = 10, _radius1 = 100, _sizeScale = 1;
    private float _fadeIn, _fadeStill = 1, _emitProbability = 1, _cell = 0.01f, _cellSpread = 1, _emitStop;
    private int _perCell = 1, _maxParticles = 500, _flags;
    private uint _color = uint.MaxValue;
    private bool _noHistory;

    public override IModelInstance? CreateInstance(in ModelInstanceRequest request) =>
        (_flags & 4) == 0 ? new TrailHistory((float)((_life + _lifeNoise * 0.5) * (double)0.06111111f)) : null;

    public override Box3 Box(in ModelAnimation animation)
    {
        var age = Math.Max(_life + _lifeNoise * 0.5f, 0);
        var birth = Math.Max(_emitStop, animation.Time0);
        var ring = Math.Max(Math.Abs(_radius0), Math.Abs(_radius0 + (_radius1 - _radius0) * birth / _ringDuration));
        var move = 0f;
        var size = 0f;
        for (var i = 0; i < 4; i++)
        {
            move = Math.Max(move, Math.Abs(_move[i]));
            size = Math.Max(size, Math.Abs(_size[i]));
        }
        var radius = ring + Math.Abs(_offset) + Math.Abs(_offsetNoise) * 0.5f + (Math.Abs(_velocity) + Math.Abs(_velocityNoise) * 0.5f) * age
            + (_acceleration.Length() + _accelerationNoise.Length() * 1.5f) * age * age
            + move * MathF.Sqrt(3) + size * Math.Max(1, Math.Abs(_sizeScale));
        var box = new Box3(new Vector3(-radius), new Vector3(radius));
        return box;
    }

    public override Box3 Box(in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var box = Box(animation);
        if (animation.Instance is not TrailHistory history) return box;
        var bounds = history.Box(matrix, 0);
        return new Box3(box.Min + bounds.Min, box.Max + bounds.Max);
    }

    protected override void OnCreate(string parameters)
    {
        EvaluateKeys(parameters);
        AddSurface(_surface);
        _move[4] = (float)(_move[4] * 0.1);
        _size[4] = (float)(_size[4] * 0.1);
        _rotation[4] = (float)(_rotation[4] * 0.1);
    }

    protected override void OnEvaluateKey(in ProceduralModelParameter parameter)
    {
        var key = parameter.Key;
        var value = ObjectPlacement.ParseFloat(parameter.Value);
        if (key == "AL0") { _alpha[0] = _alpha[1] = value; return; }
        if (key == "AL1") { _alpha[2] = _alpha[3] = value; return; }
        if (key.Length == 3 && key[2] is >= '0' and <= '5')
        {
            var block = key[..2] switch { "MV" => _move, "SZ" => _size, "RT" => _rotation, "AL" => _alpha, _ => null };
            if (block is not null && key[2] - '0' < block.Length) { block[key[2] - '0'] = value; return; }
        }
        switch (key)
        {
            case "SU": case "SURFACE":
                var parts = parameter.Value.Split('#'); _surface = parts[0]; _drawOrder = parts.Length > 1 ? ObjectPlacement.ParseFloat(parts[1]) * 0.01f : 0; break;
            case "MP": case "MAXPARTICLES": _maxParticles = Math.Min((int)value, ParticleParameters.MostParticles); break;
            case "DU": case "DURATION": _life = value; break;
            case "DUN": case "DURATIONNOISE": _lifeNoise = value; break;
            case "OF": case "OFFSET": _offset = value; break;
            case "OFN": case "OFFSETNOISE": _offsetNoise = value; break;
            case "VE": case "VELOCITY": _velocity = value; break;
            case "VEN": case "VELOCITYNOISE": _velocityNoise = value; break;
            case "SD": case "SLOWDOWNPOWER": _slowdown = value; break;
            case "AX": case "ACCELERATION": _acceleration = ObjectPlacement.ParseVector(parameter.Value); break;
            case "AXN": case "ACCELERATIONNOISE": _accelerationNoise = ObjectPlacement.ParseVector(parameter.Value); break;
            case "SPA": case "SPREADA": _spreadA = value; break;
            case "SPB": case "SPREADB": _spreadB = value; break;
            case "OFA": case "OFFSETA": _angleA = value; break;
            case "OFB": case "OFFSETB": _angleB = value; break;
            case "DOFA": case "OFFSETCHANGEA": _angleRateA = value; break;
            case "DOFB": case "OFFSETCHANGEB": _angleRateB = value; break;
            case "MOVE": Array.Fill(_move, value, 0, 4); break;
            case "SIZE": Array.Fill(_size, value, 0, 4); break;
            case "ROT": Array.Fill(_rotation, value, 0, 4); break;
            case "ALPHA": Array.Fill(_alpha, value, 0, 4); break;
            case "FI": case "FADEINTIME": _fadeIn = value; break;
            case "FS": case "FADESTILLTHRES": _fadeStill = value; break;
            case "CO": case "COLOR":
                var color = ParticleParameters.ParseColor(parameter.Value, new Vector4(255));
                _color = ((uint)color.W << 24) | ((uint)color.X << 16) | ((uint)color.Y << 8) | (uint)color.Z; break;
            case "EP": case "EMISSIONPROBABILITY": _emitProbability = value; break;
            case "TC": case "TIMECELLDURATION": _cell = value; break;
            case "PP": case "PARTICLESPERTIMECELL": _perCell = (int)value; break;
            case "TCS": case "TIMECELLSPREAD": _cellSpread = value; break;
            case "ES": case "EMISSIONSTOP": _emitStop = value; break;
            case "RI0": _ringDuration = value; break;
            case "RI1": _radius0 = value; break;
            case "RI2": _radius1 = value; break;
            case "RI3": _rotate = ObjectPlacement.ParseVector(parameter.Value); break;
            case "RI4": _rotateOffset = ObjectPlacement.ParseVector(parameter.Value); break;
            case "RI5": _sizeScale = value; break;
            case "FL": case "FLAGS":
                _flags = KeyFlags.Parse(parameter.Value, ["fadestill", "slowdown", "nohistory", "quads", "applyduration"]); break;
        }
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        Simulate(animation, matrix);
        if (_points.Count == 0) return;
        var material = frame.Materials.Surface(_surface);
        frame.Geometry.Begin(material, new DrawPriority(true, 0.5f + _drawOrder + (material?.DrawOrder ?? 0), matrix.Translation), animation.Time0);
        // У старого класса настоящий sin/cos, без таблицы позднего рендерера спрайтов.
        foreach (var point in _points)
        {
            var c = Math.Cos(point.Rotation); var s = Math.Sin(point.Rotation); var half = point.Size * 0.5;
            var x = frame.View.Right; var y = -frame.View.Up;
            var a = new Vector3((float)((c * x.X - s * y.X) * half), (float)((c * x.Y - s * y.Y) * half), (float)((c * x.Z - s * y.Z) * half));
            var b = new Vector3((float)((s * x.X + c * y.X) * half), (float)((s * x.Y + c * y.Y) * half), (float)((s * x.Z + c * y.Z) * half));
            var p = point.Position;
            if ((_flags & 8) != 0) frame.Geometry.Quad(p - a - b, p + a - b, p + a + b, p - a + b, point.Color);
            else
            {
                var first = frame.Geometry.Reserve(3);
                frame.Geometry.Vertex(p - a - b, Vector2.Zero, point.Color);
                frame.Geometry.Vertex(p + a * 3 - b, new Vector2(2, 0), point.Color);
                frame.Geometry.Vertex(p - a + b * 3, new Vector2(0, 2), point.Color);
                frame.Geometry.Triangle(first, first + 1, first + 2);
            }
        }
    }

    internal IReadOnlyList<SpritePoint> Simulate(in ModelAnimation animation, in Matrix4x4 matrix)
    {
        _points.Clear();
        var time = animation.Time0;
        if (_cell <= 0 || _ringDuration == 0 || ((_flags & 16) != 0 && time > _ringDuration)) return _points;
        var history = animation.Instance as TrailHistory;
        if (history is null) _noHistory = true;
        history?.Push(matrix, time, 0);
        var fade = _fadeIn <= 0 ? 1f : Math.Min(1, Math.Min(time / _fadeIn, animation.Time1 <= 0 ? 1 : (animation.Time1 - time) / _fadeIn));
        // GC:1003BFD0: not below 0, or the tick after the end is drawn at full alpha (ReviewV12 R12-5).
        fade = Math.Max(0, fade);
        if ((_flags & 16) != 0) fade *= 1 - time / _ringDuration;
        var count = X87.Cell((float)((_life + _lifeNoise * 0.5) / _cell)) + 2;
        var last = X87.Cell((float)(time / (double)_cell));
        // Not more births than a Particles system goes through (docs/decisions.md, 67).
        var births = _perCell > 0 ? ParticleParameters.MostBirths : 0;
        for (var c = 0; c < count && births > 0; c++)
        {
            for (var j = 0; j < _perCell && births > 0; j++, births--)
            {
                var seed = last + animation.Anim0 - c + j * 100;
                if (MFloatRandom.GetRand(seed) > _emitProbability) continue;
                var age = (float)(time - (last - c) * (double)_cell - MFloatRandom.GetRand(seed + 1) * (double)_cellSpread * _cell);
                var birth = time - (double)age;
                if (birth < 0 || (_emitStop != 0 && birth >= _emitStop)) continue;
                seed += 2;
                var point = Particle(time, age, ref seed, fade, matrix, _noHistory ? null : history);
                if (point.HasValue && _points.Count < _maxParticles) _points.Add(point.Value);
            }
        }
        return _points;
    }

    private SpritePoint? Particle(float time, float age, ref int seed, float fade, in Matrix4x4 matrix, TrailHistory? history)
    {
        var life = (float)((MFloatRandom.GetRand(seed++) - 0.5) * _lifeNoise + _life);
        if (age < 0 || age > life) return null;
        var t = (float)(age / (double)life);
        var ringAngle = MFloatRandom.GetRand(seed++);
        var ringRadius = (float)((_radius1 - (double)_radius0) * ((time - (double)age) / _ringDuration) + _radius0);
        var a = (float)((time - (double)age) * _angleRateA + (MFloatRandom.GetRand(seed++) - 0.5) * _spreadA + _angleA + ringAngle);
        var b = (float)((time - (double)age) * _angleRateB + (MFloatRandom.GetRand(seed++) - 0.5) * _spreadB + _angleB);
        var offset = (float)((MFloatRandom.GetRand(seed++) - 0.5) * _offsetNoise + _offset);
        var velocity = (float)((MFloatRandom.GetRand(seed++) - 0.5) * _velocityNoise + _velocity);
        var noise = MFloatRandom.GetRand(seed++) - 0.5;
        var acceleration = _acceleration + _accelerationNoise * (float)noise;
        if ((_flags & 2) != 0 && age > 0)
        {
            var power = 1 + 1.0 / _slowdown;
            velocity = (float)((t - Math.Pow(t, power) / power) / age * velocity);
        }
        var noiseTime = (float)(MFloatRandom.GetRand(seed++) * 100.0 + time);
        var p = Direction(ringAngle, 0) * ringRadius + Direction(a, b) * (float)(velocity * (double)age + offset);
        p += Move(noiseTime, t, ref seed);
        var rotation = Scalar(_rotation, noiseTime, t);
        var size = Scalar(_size, noiseTime, t);
        var alpha = Scalar(_alpha, noiseTime, t);
        size = (float)(((_sizeScale - 1.0) / _ringDuration * (time - (double)age) + 1) * size);
        var emitter = matrix;
        var distance = 0f;
        if (history is not null && !history.TrySample((float)(time - (double)age), out emitter, out distance, out _)) return null;
        var turns = _rotate * time + _rotateOffset;
        if (turns != Vector3.Zero) emitter = Turn(LightningSphereModel.Rotation(turns), emitter);
        p = Vector3.Transform(p, emitter) + acceleration * (float)(age * (double)age);
        double strength = alpha * (double)fade;
        if (age < _fadeIn) strength *= age / (double)_fadeIn;
        if ((_flags & 1) != 0 && distance < _fadeStill) strength *= distance / (double)_fadeStill;
        var color = (_color & 0xFFFFFF) | (unchecked((uint)X87.Truncate((_color >> 24) * strength)) << 24);
        return new SpritePoint(p, rotation, size, color);
    }

    /// <summary>
    /// Поворот эмиттера <paramref name="emitter"/> вращением <paramref name="turn"/>: обычное
    /// произведение turn · emitter. Оригинал (1001E7C0) пишет произведение поверх матрицы эмиттера
    /// строка за строкой, и следующие строки считаются уже по изменённым — кольцо с RI3/RI4
    /// деформируется. Ремейк этого не повторяет: решение владельца 2026-11-12 по №39 после
    /// сравнения обоих вариантов (docs/decisions.md, «Отличия от оригинала»).
    /// </summary>
    internal static Matrix4x4 Turn(in Matrix4x4 turn, in Matrix4x4 emitter) => turn * emitter;

    private Vector3 Move(float time, float t, ref int seed)
    {
        var min = (float)((_move[2] - (double)_move[0]) * t + _move[0]);
        var range = (float)((_move[3] - (double)_move[1]) * t + _move[1] - min);
        float Sample(int index) => (float)(NoiseTables.Effect((float)((MFloatRandom.GetRand(index) * (double)_move[5] + time) * _move[4])) * range + min);
        var result = new Vector3(Sample(seed), Sample(seed + 1), Sample(seed + 2));
        seed += 3;
        return result;
    }

    private static float Scalar(float[] block, float time, float t)
    {
        var noise = NoiseTables.Effect((float)(time * (double)block[4]));
        var min = (block[2] - (double)block[0]) * t + block[0];
        return (float)(noise * ((block[3] - (double)block[1]) * t + block[1] - min) + min);
    }

    private static Vector3 Direction(float a, float b)
    {
        var azimuth = a * (2 * Math.PI); var elevation = b * (2 * Math.PI); var c = Math.Cos(elevation);
        return new Vector3((float)(Math.Cos(azimuth) * c), (float)(Math.Sin(azimuth) * c), (float)Math.Sin(elevation));
    }
}
