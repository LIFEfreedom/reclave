using System.Globalization;

namespace Reclave.Engine;

/// <summary>Параметры представления этапа 5.6 из Sbz1/User.cfg; доли полос — VID_BORDERX/Y оригинала.</summary>
public sealed record PresentationSettings(bool SubtitlesOff = false, bool DamageIndication = true, float BorderX = 0, float BorderY = 0, uint BinkSoundtrack = 1,
    float MouseSensitivity = 10, bool InvertMouseY = false)
{
    /// <summary>Enclave.exe 004067B0: скорость мыши после option_update; целое смещение от середины шкалы.</summary>
    public float MouseSpeedX => 0.0005f + (int)(MouseSensitivity - 10) * 0.0000375f;
    public float MouseSpeedY => InvertMouseY ? -MouseSpeedX : MouseSpeedX;

    public static PresentationSettings Load(string directory)
    {
        var result = new PresentationSettings();
        var path = Path.Combine(directory, "User.cfg");
        if (!File.Exists(path)) { return result; }
        foreach (var line in File.ReadLines(path))
        {
            var separator = line.IndexOf('=');
            if (separator < 0 || !float.TryParse(line.AsSpan(separator + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !float.IsFinite(value)) { continue; }
            result = line[..separator].Trim().ToUpperInvariant() switch
            {
                "SUBTITLES_OFF" => result with { SubtitlesOff = value != 0 },
                "GAME_DAMAGEINDICATION" => result with { DamageIndication = value != 0 },
                "MOUSESENS" => result with { MouseSensitivity = Math.Clamp(value, 0, 20) },
                "CONTROLLER_INVERTYAXIS" => result with { InvertMouseY = value != 0 },
                "VID_BORDERX" => result with { BorderX = Math.Clamp(value, 0, 1) },
                "VID_BORDERY" => result with { BorderY = Math.Clamp(value, 0, 1) },
                "BINK_SOUNDTRACK" when value >= 0 && value < uint.MaxValue && value == MathF.Truncate(value) => result with { BinkSoundtrack = (uint)value },
                _ => result,
            };
        }
        return result;
    }
}
