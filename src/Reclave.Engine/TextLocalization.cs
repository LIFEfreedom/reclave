using System.Text;
using Reclave.Formats.Registry;

namespace Reclave.Engine;

/// <summary>Строковая таблица установленного языка и исходные подстановки §L/§p.</summary>
public sealed class TextLocalization
{
    private readonly Dictionary<string, string> _strings = new(StringComparer.OrdinalIgnoreCase);
    private const string Cp1251High = "ЂЃ‚ѓ„…†‡€‰Љ‹ЊЌЋЏђ‘’“”•–—\u0098™љ›њќћџ ЎўЈ¤Ґ¦§Ё©Є«¬\u00ad®Ї°±Ііґµ¶·ё№є»јЅѕї";

    // ReviewV9 C9-2: the Russian edition writes its text in CP1251 read as Latin-1; every other one
    // writes real Latin-1, whose accented letters the decoding turned into Cyrillic ("Zurück" → "Zurьck").
    private readonly bool _cp1251;

    /// <param name="strings">The string table: key and text.</param>
    /// <param name="cp1251">Whether the text is the Russian edition's CP1251 read as Latin-1 (the default, as the shipped install).</param>
    /// <param name="language">The edition's language for <see cref="RemakeStrings"/>; by default Russian for CP1251, else English.</param>
    public TextLocalization(IEnumerable<KeyValuePair<string, string>> strings, bool cp1251 = true, string? language = null)
    {
        _cp1251 = cp1251;
        Language = language ?? (cp1251 ? RemakeStrings.Russian : RemakeStrings.English);
        foreach (var (key, value) in strings) { _strings[key] = Decode(value); }
    }

    public static TextLocalization Load(ResourceManager files)
    {
        var strings = new List<KeyValuePair<string, string>>();
        var cp1251 = true;
        string? language = null;
        if (files.FindFile("P3.xrg") is { } config)
        {
            var paths = RegistryText.Load(config).GetValue("STRINGTABLES") ?? "";
            var tables = paths.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (tables.Length > 0) { cp1251 = tables.Any(IsRussianTable); language = RemakeStrings.LanguageOf(tables[0]); }
            foreach (var relative in tables)
            {
                if (files.FindFile(relative) is not { } path) { continue; }
                Add(RegistryText.Load(path), strings);
            }
        }
        return new TextLocalization(strings, cp1251, language);
    }

    /// <summary>The edition's language (<see cref="RemakeStrings.English"/>, Russian or German) for the remake's own strings.</summary>
    public string Language { get; }

    /// <summary>The edition's string table names its language: <c>Registry\StringTable_Rus.txt</c> in the Russian one.</summary>
    internal static bool IsRussianTable(string path) =>
        Path.GetFileNameWithoutExtension(path.Replace('\\', '/').Split('/')[^1]).EndsWith("_Rus", StringComparison.OrdinalIgnoreCase);

    private string Decode(string value) => _cp1251 ? DecodeLegacy(value) : value;

    /// <summary>Латинское представление CP1251 переводится один раз, настоящий Unicode сохраняется.</summary>
    public static string DecodeLegacy(string value)
    {
        if (!value.Any(c => c is >= '\u00c0' and <= '\u00ff') || value.Any(c => c > 255)) { return value; }
        return string.Create(value.Length, value, static (result, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                var c = source[i];
                result[i] = c >= 192 ? (char)(1040 + c - 192) : c >= 128 ? Cp1251High[c - 128] : c;
            }
        });
    }

    /// <summary>
    /// The text of an error for the screen. Exceptions speak Russian, and the system's own may speak the
    /// language of Windows, while the font of the other editions has no Cyrillic: a message it cannot draw
    /// becomes a pointer to the log.
    /// </summary>
    public string Reason(Exception error) => error is RemakeException known ? Format("§L" + known.Key, known.Parameters) : Reason(error.Message);

    /// <inheritdoc cref="Reason(Exception)"/>
    public string Reason(string message) => Language == RemakeStrings.Russian || !message.Any(c => c is >= '\u0400' and <= '\u04ff')
        ? message : Format("§LREMAKE_SEELOG");

    public string Format(string value, params string[] parameters)
    {
        value = Decode(value);
        var first = value.IndexOf("§p", StringComparison.Ordinal);
        var inline = new List<string>();
        if (first >= 0 && first + 2 < value.Length
            && (value.IndexOf("§pq", first + 2, StringComparison.Ordinal) >= 0 || !char.IsAsciiDigit(value[first + 2])))
        {
            var cursor = first;
            var indexed = value[first + 2] == '0';
            while (cursor < value.Length && value.AsSpan(cursor).StartsWith("§p", StringComparison.Ordinal))
            {
                if (value.AsSpan(cursor).StartsWith("§pq", StringComparison.Ordinal)) { cursor += 3; break; }
                var next = value.IndexOf("§p", cursor + 2, StringComparison.Ordinal);
                var start = cursor + 2;
                var index = inline.Count;
                if (indexed && start < value.Length && char.IsAsciiDigit(value[start])) { index = value[start++] - '0'; }
                while (inline.Count <= index) { inline.Add(""); }
                inline[index] = Format(value[start..(next < 0 ? value.Length : next)]);
                cursor = next < 0 ? value.Length : next;
            }
            value = value[..first] + value[cursor..];
            parameters = [.. inline];
        }

        var output = new StringBuilder();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != '§' || i + 1 >= value.Length) { output.Append(value[i]); continue; }
            if (value[i + 1] == 'L')
            {
                var end = i + 2;
                while (end < value.Length && value[end] != '§' && value[end] != ' ') { end++; }
                var key = value[(i + 2)..end];
                // The remake's windows (multiplayer) fall back to its own table; the game's key wins.
                var replacement = _strings.GetValueOrDefault(key) ?? RemakeStrings.Find(Language, key) ?? key;
                output.Append(SubstituteParameters(replacement, parameters));
                i = end - 1;
            }
            else if (value[i + 1] == 'p' && i + 2 < value.Length && char.IsAsciiDigit(value[i + 2]))
            {
                var index = value[i + 2] - '0';
                if (index < parameters.Length) { output.Append(parameters[index]); }
                i += 2;
            }
            else if (value.AsSpan(i).StartsWith("§pq", StringComparison.Ordinal)) { i += 2; }
            else { output.Append(value[i]); }
        }
        return output.ToString();
    }

    private static string SubstituteParameters(string value, string[] parameters)
    {
        var result = new StringBuilder();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '§' && i + 2 < value.Length && value[i + 1] == 'p' && char.IsAsciiDigit(value[i + 2]))
            {
                var index = value[i + 2] - '0';
                if (index < parameters.Length) { result.Append(parameters[index]); }
                i += 2;
            }
            else { result.Append(value[i]); }
        }
        return result.ToString();
    }

    private static void Add(RegistryNode node, List<KeyValuePair<string, string>> strings)
    {
        foreach (var child in node.Children)
        {
            if (child.Children.Count == 0) { strings.Add(new(child.Key, child.Value)); }
            else { Add(child, strings); }
        }
    }
}
