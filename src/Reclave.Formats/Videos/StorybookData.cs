using System.Globalization;
using Reclave.Formats.Registry;

namespace Reclave.Formats.Videos;

public readonly record struct StorybookSubtitle(string Key, double Start, double End);

/// <summary>Videos/*.xrg: фильм и интервалы строк; неиспользуемый оригиналом SOUND не запускается.</summary>
public sealed class StorybookData
{
    private readonly List<StorybookSubtitle> _subtitles = [];
    public string Video { get; }
    // GW10063F10: эти сторибуки запускаются отложенными окнами главного меню.
    public int CreditsKind => Video.Equals("End_Credits_L", StringComparison.OrdinalIgnoreCase) ? 1
        : Video.Equals("End_Credits_D", StringComparison.OrdinalIgnoreCase) ? 2 : 0;
    public string StringBase { get; }
    public IReadOnlyList<StorybookSubtitle> Subtitles => _subtitles;
    public bool RepairedDecimal { get; }

    public StorybookData(RegistryNode data)
    {
        data = data.Find("STORYBOOK") ?? data;
        Video = data.GetValue("VIDEO") ?? throw new InvalidDataException("В сторибуке нет VIDEO.");
        if (Video.Length == 0 || Video.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
        { throw new InvalidDataException("Неверное имя видео сторибука."); }
        StringBase = data.GetValue("STRBASE") ?? "";
        foreach (var node in data.Find("SUBTITLES")?.Children ?? [])
        {
            var times = node.Value.Split('|', StringSplitOptions.TrimEntries);
            if (times.Length != 2) { throw new InvalidDataException("Неверный интервал субтитра."); }
            var start = Time(times[0], out var repairedStart); var end = Time(times[1], out var repairedEnd);
            if (start < 0 || end < start || !int.TryParse(node.Key, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            { throw new InvalidDataException("Неверный ключ или порядок времени субтитра."); }
            RepairedDecimal |= repairedStart || repairedEnd;
            _subtitles.Add(new StorybookSubtitle(StringBase + node.Key, start, end));
        }
    }

    public IEnumerable<string> ActiveSubtitles(double seconds) => _subtitles.Where(s => seconds >= s.Start && seconds <= s.End).Select(s => s.Key);

    private static double Time(string text, out bool repaired)
    {
        // STD01, строка21: исходное "92 0" вместо 92.0; исправление данных, без записи в установку.
        repaired = false;
        if (text == "92 0") { text = "92.0"; repaired = true; }
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
        { throw new InvalidDataException("Неверное время субтитра."); }
        return value;
    }
}
