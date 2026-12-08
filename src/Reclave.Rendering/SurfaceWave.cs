using Microsoft.Xna.Framework;
using Reclave.Engine;
using Reclave.Formats.Surfaces;

namespace Reclave.Rendering;

/// <summary>MXR10029BC0: Wave над исходными вершинами VB, до матрицы модели.</summary>
public readonly record struct SurfaceWave(float Amplitude, float AngularSpeed, Vector3 InversePeriods, int Components, float Time)
{
    public static bool IsWave(LayerOperation operation) => operation.Kind == 0
        && operation.Name.Equals("Wave", StringComparison.OrdinalIgnoreCase);

    public static SurfaceWave From(LayerOperation operation, LayerOperation? next, float blend, float time)
    {
        float P(int index, float fallback)
        {
            if (index >= operation.Parameters.Count) return fallback;
            var value = operation.Parameters[index];
            return next is not null && next.Parameters.Count == operation.Parameters.Count
                ? MathHelper.Lerp(value, next.Parameters[index], blend) : value;
        }
        static float Inverse(float value) => value == 0 ? 0 : (float)(1.0 / value);
        var x = P(2, 64);
        var y = P(3, x);
        var z = P(4, y);
        return new SurfaceWave(P(0, 32), (float)(P(1, 1) * Math.Tau),
            new Vector3(Inverse(x), Inverse(y), Inverse(z)), operation.Components, time);
    }

    /// <summary>Положение маскируется xyz; поправка нормали оригинала вычисляется по всем трём производным.</summary>
    public LayerVertex Apply(in LayerVertex vertex)
    {
        var p = vertex.Position;
        var n = vertex.Normal;
        var k = InversePeriods;
        // Время оборачивается через 20000 секунд, частота округляется во float до умножения.
        var time = Time - (20000.0 * Math.Truncate(0.00005 * Time));
        var phase = (((p.Z * (double)k.Z) + (p.Y * (double)k.Y) + (p.X * (double)k.X))
            + (AngularSpeed * time)) * 10430.37835047045;
        // fistp использует игровой FPU control word 0x027F: ближайшее чётное, не trunc.
        var rounded = Math.Round(phase, MidpointRounding.ToEven);
        // При переполнении fistp пишет integer indefinite 0x80000000, не насыщает до int.MaxValue.
        var index = rounded >= int.MinValue && rounded <= int.MaxValue ? (int)rounded : int.MinValue;
        var high = (ushort)index >> 8;
        var low = (byte)index * 0.00390625;
        var table = MFloatRandom.Sine;
        var sin = table[high] + ((table[(byte)(high + 1)] - (double)table[high]) * low);
        var cosBase = table[(byte)(high + 64)];
        var cos = cosBase + ((table[(byte)(high + 65)] - (double)cosBase) * low);
        var displacement = sin * Amplitude;
        var position = new Vector3(
            (Components & 1) != 0 ? (float)((displacement * n.X) + p.X) : p.X,
            (Components & 2) != 0 ? (float)((displacement * n.Y) + p.Y) : p.Y,
            (Components & 4) != 0 ? (float)((displacement * n.Z) + p.Z) : p.Z);
        var amplitude = Amplitude;
        double Derivative(float inverse)
        {
            var d = cos * inverse * amplitude;
            var x = (float)(d * n.X);
            var y = (float)(d * n.Y);
            var z = (float)(d * n.Z);
            return z + (double)y + x;
        }
        // Для Z три произведения остаются на стеке x87, в отличие от float scratch для X/Y.
        var dz = cos * k.Z * amplitude;
        var normal = new Vector3((float)(n.X - Derivative(k.X)), (float)(n.Y - Derivative(k.Y)),
            (float)(n.Z - (((dz * n.Z) + (dz * n.Y)) + (dz * n.X))));
        var length = Math.Sqrt((normal.Z * (double)normal.Z) + (normal.Y * (double)normal.Y) + (normal.X * (double)normal.X));
        if (length != 0) normal = new Vector3((float)(normal.X * (1.0 / length)), (float)(normal.Y * (1.0 / length)), (float)(normal.Z * (1.0 / length)));
        return new LayerVertex(position, normal, vertex.Texel, vertex.Lightmap, vertex.Color, vertex.Specular, vertex.Tangent, vertex.Binormal);
    }

    /// <summary>Консервативный радиус смещения по всем версиям/кадрам, включая переключение OPTIONS.</summary>
    public static float Padding(Surface surface)
    {
        var maximum = 0f;
        foreach (var version in surface.Versions())
        foreach (var sequence in version.Sequences)
        foreach (var frame in sequence.KeyFrames)
        {
            var total = 0f;
            foreach (var layer in frame.Layers)
            foreach (var operation in layer.Operations)
            {
                if (IsWave(operation) && (operation.Components & 7) != 0)
                    total += Math.Abs(operation.Parameters.Count > 0 ? operation.Parameters[0] : 32);
            }
            maximum = Math.Max(maximum, total);
        }
        return maximum;
    }
}
