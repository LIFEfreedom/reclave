using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;

namespace Reclave.Rendering;

/// <summary>DynLight GC:100F78B0: шум позиции, цвета и радиуса, временной затвор.</summary>
public sealed class DynLightModel : ProceduralModel
{
    private float _timeScale = 1, _timeOffset, _duration, _fadeIn, _fadeOut, _positionRate, _colorRate, _radiusRate;
    private float _radius0, _radius1;
    private Vector3 _offset, _positionNoise;
    private Vector4 _color0 = new(255), _color1 = new(255);

    protected override void OnCreate(string parameters)
    {
        EvaluateKeys(parameters);
        _colorRate *= 0.1f;
        _radiusRate *= 0.1f;
        _color0 /= 255;
        _color1 /= 255;
    }

    protected override void OnEvaluateKey(in ProceduralModelParameter parameter)
    {
        var value = parameter.Value;
        var number = ObjectPlacement.ParseFloat(value);
        switch (parameter.Key)
        {
            case "TS": _timeScale = number; break;
            case "TO": _timeOffset = number; break;
            case "DU": _duration = number; break;
            case "FI": _fadeIn = number; break;
            case "FO": _fadeOut = number; break;
            case "LO": _offset = ObjectPlacement.ParseVector(value); break;
            case "PF": _positionNoise = ObjectPlacement.ParseVector(value); break;
            case "PFS": _positionRate = number; break;
            case "C0": _color0 = ParticleParameters.ParseColor(value, _color0); break;
            case "C1": _color1 = ParticleParameters.ParseColor(value, _color1); break;
            case "CFS": _colorRate = number; break;
            case "R0": _radius0 = number; break;
            case "R1": _radius1 = number; break;
            case "RFS": _radiusRate = number; break;
        }
    }

    public override void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix) { }

    public override void RenderLights(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix)
    {
        if (Source(animation, matrix) is { } source) frame.Lights.Add(source);
    }

    internal FlickerLight? Source(in ModelAnimation animation, in Matrix4x4 matrix)
    {
        var time = (_timeOffset + animation.Time0) * _timeScale;
        var duration = _duration == 0 ? animation.Time1 : animation.Time1 == 0 ? _duration : Math.Min(_duration, animation.Time1);
        var fadeIn = time <= 0 ? 0 : _fadeIn <= time ? 1 : time / _fadeIn;
        var remaining = duration - time;
        var fadeOut = duration <= 0 ? 1 : remaining <= 0 ? 0 : _fadeOut <= remaining ? 1 : remaining / _fadeOut;
        if (Math.Min(fadeIn, fadeOut) <= 0) return null;
        // FI/FO только открывают затвор, яркость при положительном fade не умножается.
        var seed = (int)animation.Anim0;
        var position = new Vector3(Noise(time * (double)_positionRate, seed) - 0.5f,
            Noise(time * (double)_positionRate, seed + 1) - 0.5f, Noise(time * (double)_positionRate, seed + 2) - 0.5f);
        position = Vector3.Transform(_offset + position * _positionNoise, matrix);
        var mix = Vector4.Lerp(_color0, _color1, Weighted(time, _colorRate, seed + 3));
        var multiplier = Rgba(animation.Colors0);
        var alpha = mix.W * multiplier.W * multiplier.W;
        var color = new Vector3(mix.X * multiplier.X, mix.Y * multiplier.Z, mix.Z * multiplier.Y) * alpha;
        var radius = _radius0 + (_radius1 - _radius0) * Weighted(time, _radiusRate, seed + 6);
        return color == Vector3.Zero || radius <= 0 ? null : new FlickerLight(position, color, radius);
    }

    private static float Noise(double time, int seed) => NoiseTables.Effect((float)(time + MFloatRandom.GetRand(seed)));
    private static float Weighted(float time, float rate, int seed) =>
        (float)(0.5 * Noise(rate * (double)time * 0.15000001f, seed)
            + 0.25 * Noise(rate * (double)time * 0.40000001f, seed + 1)
            + 0.25 * Noise(rate * (double)time, seed + 2));
    private static Vector4 Rgba(uint color) => new(((color >> 16) & 255) / 255f, ((color >> 8) & 255) / 255f,
        (color & 255) / 255f, (color >> 24) / 255f);
}
