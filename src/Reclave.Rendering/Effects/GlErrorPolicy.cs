using System.Globalization;
using System.Text;

namespace Reclave.Rendering;

/// <summary>
/// Очередь ошибок GL: чужие ошибки очищаются до своих вызовов, а своя ошибка гасит только вспышку
/// (R6: MonoGame в Release ошибки GL не проверяет, поэтому устаревшая чужая ошибка не должна
/// вылетать из проверки глубины бликов).
/// </summary>
internal sealed class GlErrorPolicy(Func<uint> getError)
{
    /// <summary>Сколько чужих ошибок за раз очищается из очереди GL.</summary>
    public const int MaxDrainedErrors = 16;

    private bool _staleReported;
    private bool _ownReported;

    /// <summary>Куда уходят коды чужих ошибок GL и своя ошибка чтения глубины, по разу.</summary>
    public Action<string>? Log { get; set; }

    /// <summary>Очищает чужие ошибки из очереди GL и один раз пишет их коды в журнал.</summary>
    public void DrainStale()
    {
        Span<uint> codes = stackalloc uint[MaxDrainedErrors];
        var count = 0;
        uint code;
        while (count < codes.Length && (code = getError()) != 0)
        {
            codes[count++] = code;
        }

        if (count == 0 || _staleReported)
        {
            return;
        }

        _staleReported = true;
        Log?.Invoke($"OpenGL ReadDepth: пропущены чужие ошибки ({count}): {GlCodes(codes[..count])}; очередь очищена.");
    }

    /// <summary>Своя ошибка после своих вызовов: вспышка считается невидимой, в журнал пишется один раз.</summary>
    public bool OwnFailed(uint error)
    {
        if (error == 0)
        {
            return false;
        }

        if (!_ownReported)
        {
            _ownReported = true;
            Log?.Invoke($"OpenGL ReadDepth: ошибка 0x{error:X}; вспышка считается невидимой.");
        }

        return true;
    }

    private static string GlCodes(ReadOnlySpan<uint> codes)
    {
        var builder = new StringBuilder();
        for (var index = 0; index < codes.Length; index++)
        {
            if (index > 0)
            {
                builder.Append(", ");
            }

            builder.Append(CultureInfo.InvariantCulture, $"0x{codes[index]:X}");
        }

        return builder.ToString();
    }
}
