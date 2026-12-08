using System.Globalization;
using System.Numerics;

namespace Reclave.Formats.Registry;

/// <summary>
/// The position keys of an object as GameWorld.dll reads and writes them: <c>ORIGIN</c>,
/// <c>ANGLE</c>, <c>ANGLES</c> and <c>ROTATION</c> (100D7170, 100D73E0; CWObject::OnEvalKey,
/// 100DE230, parses them the same way). Matrices take row vectors, p_world = p · M, as the
/// engine's and System.Numerics' do. See analysis/formats/level-objects.md.
/// </summary>
public static class ObjectPlacement
{
    private const float Epsilon = 0.00001f;

    /// <summary>
    /// The object's matrix. <c>ANGLE</c> (degrees about Z, a positive angle turns +X towards +Y)
    /// wins over <c>ANGLES</c>, which wins over <c>ROTATION</c>; <c>ORIGIN</c> is the translation.
    /// </summary>
    public static Matrix4x4 FromKeys(RegistryNode keys)
    {
        var matrix = Matrix4x4.Identity;
        if (keys.Find("ANGLE") is { } angle)
        {
            matrix = Matrix4x4.CreateRotationZ(ToRadians(ParseFloat(angle.Value)));
        }
        else if ((keys.Find("ANGLES") ?? keys.Find("ROTATION")) is { } angles)
        {
            matrix = Rotation(ParseVector(angles.Value));
        }

        if (keys.Find("ORIGIN") is { } origin)
        {
            matrix.Translation = ParseVector(origin.Value);
        }

        return matrix;
    }

    /// <summary>
    /// The rotation of <c>ANGLES</c>/<c>ROTATION</c> in degrees: Rx(x)·Ry(y)·Rz(z) with the engine's
    /// signs, so a positive Z angle turns +X towards −Y (the opposite of <c>ANGLE</c>).
    /// </summary>
    public static Matrix4x4 Rotation(Vector3 degrees) =>
        Matrix4x4.CreateRotationX(-ToRadians(degrees.X)) *
        Matrix4x4.CreateRotationY(-ToRadians(degrees.Y)) *
        Matrix4x4.CreateRotationZ(-ToRadians(degrees.Z));

    /// <summary>
    /// The <see cref="Rotation"/> angles of a rotation matrix, in degrees. Rx·Ry·Rz has
    /// M13 = sin y, M11 = cos y cos z, M12 = −cos y sin z, M23 = −sin x cos y, M33 = cos x cos y.
    /// </summary>
    public static Vector3 Angles(Matrix4x4 matrix)
    {
        if (MathF.Abs(matrix.M11) + MathF.Abs(matrix.M12) < Epsilon || MathF.Abs(matrix.M23) + MathF.Abs(matrix.M33) < Epsilon)
        {
            // Gimbal lock (cos y = 0): only a sum of x and z is defined; like the engine, x = 0.
            return new Vector3(0, matrix.M13 > 0 ? 90 : -90, ToDegrees(MathF.Atan2(matrix.M21, matrix.M22)));
        }

        var y = MathF.Atan2(matrix.M13, MathF.Sqrt(MathF.Abs(1 - (matrix.M13 * matrix.M13))));
        return new Vector3(ToDegrees(MathF.Atan2(-matrix.M23, matrix.M33)), ToDegrees(y), ToDegrees(MathF.Atan2(-matrix.M12, matrix.M11)));
    }

    /// <summary>
    /// A copy of the keys of an object whose matrix the engine changed (a template's nested object
    /// placed under its parent, 100D73E0): the first ANGLE and ANGLES are dropped, ORIGIN and
    /// ROTATION are set from the matrix.
    /// </summary>
    public static RegistryNode WithMatrix(RegistryNode keys, Matrix4x4 matrix)
    {
        var copy = keys.Clone();
        foreach (var key in (ReadOnlySpan<string>)["ANGLE", "ANGLES"])
        {
            if (copy.IndexOf(key) is var index and >= 0)
            {
                copy.RemoveAt(index);
            }
        }

        copy.SetValue("ORIGIN", FormatVector(matrix.Translation));
        copy.SetValue("ROTATION", FormatVector(Angles(matrix)));
        return copy;
    }

    /// <summary>
    /// A vector key as the engine parses it (100D7900): three numbers split by anything but digits,
    /// '-' and '.'; a missing number repeats the previous one, so "5" is (5, 5, 5).
    /// </summary>
    public static Vector3 ParseVector(string? text)
    {
        text ??= "";
        Span<float> values = stackalloc float[3];
        var last = 0f;
        var pos = 0;
        for (var i = 0; i < 3; i++)
        {
            while (pos < text.Length && text[pos] is not ('-' or '.' or (>= '0' and <= '9')))
            {
                pos++;
            }

            if (pos < text.Length)
            {
                last = Atof(text, pos);
            }

            values[i] = last;
            var digits = false;
            for (; pos < text.Length; pos++)
            {
                if (text[pos] is >= '0' and <= '9')
                {
                    digits = true;
                }
                else if (text[pos] != '.' && digits)
                {
                    break;
                }
            }
        }

        return new Vector3(values[0], values[1], values[2]);
    }

    /// <summary>A number key: C atof after leading white space, 0 when there is no number.</summary>
    public static float ParseFloat(string? text) => (float)ParseDouble(text);

    /// <summary>Числовой ключ в точности Val_fp64; округление float выполняет потребитель.</summary>
    public static double ParseDouble(string? text)
    {
        text ??= "";
        var pos = 0;
        while (pos < text.Length && char.IsWhiteSpace(text[pos]))
        {
            pos++;
        }

        return Atod(text, pos);
    }

    /// <summary>"x,y,z" in plain decimals: <see cref="ParseVector"/>, like the engine, stops a number at an exponent.</summary>
    public static string FormatVector(Vector3 v) =>
        string.Create(CultureInfo.InvariantCulture, $"{Format(v.X)},{Format(v.Y)},{Format(v.Z)}");

    // Rounding first and adding zero keep a tiny negative value from printing as "-0".
    private static string Format(float value) => (MathF.Round(value, 6) + 0f).ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>C atof from <paramref name="start"/>: sign, digits, fraction, exponent; 0 without digits.</summary>
    private static float Atof(string text, int start) => (float)Atod(text, start);

    private static double Atod(string text, int start)
    {
        var end = start;
        if (end < text.Length && text[end] is '-' or '+')
        {
            end++;
        }

        var mantissa = end;
        end = SkipDigits(text, end);
        if (end < text.Length && text[end] == '.')
        {
            end = SkipDigits(text, end + 1);
        }

        if (end - mantissa == 0 || (end - mantissa == 1 && text[mantissa] == '.'))
        {
            return 0f;
        }

        if (end < text.Length && text[end] is 'e' or 'E')
        {
            var exponent = end + 1;
            if (exponent < text.Length && text[exponent] is '-' or '+')
            {
                exponent++;
            }

            var digitsEnd = SkipDigits(text, exponent);
            if (digitsEnd > exponent)
            {
                end = digitsEnd;
            }
        }

        return double.Parse(text.AsSpan(start, end - start), NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static int SkipDigits(string text, int pos)
    {
        while (pos < text.Length && text[pos] is >= '0' and <= '9')
        {
            pos++;
        }

        return pos;
    }

    private static float ToRadians(float degrees) => degrees * (MathF.PI / 180f);

    private static float ToDegrees(float radians) => radians * (180f / MathF.PI);
}
