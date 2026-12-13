using System.Globalization;
using System.Text;

namespace Reclave.Engine;

public enum WindowDisplayMode { Windowed, Borderless, Fullscreen }

/// <summary>Локальные настройки ремейка; исходный User.cfg служит только начальным значением.</summary>
public sealed partial class PlayerPreferences
{
    private string? _originalDirectory;
    private readonly Dictionary<string, string> _bindings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["KB_MOVE_FWD"] = "W", ["KB_MOVE_BWD"] = "S", ["KB_MOVE_LEFT"] = "A", ["KB_MOVE_RIGHT"] = "D",
        ["KB_CROUCH"] = "C", ["KB_JUMP"] = "SPACE", ["KB_WEAPON_NEXT"] = "Q", ["KB_WEAPON_PREV"] = "Z",
        ["KB_WEAPON_USE"] = "MOUSE1", ["KB_ITEM_NEXT"] = "E", ["KB_ITEM_PREV"] = "X", ["KB_ITEM_USE"] = "MOUSE2",
        ["KB_DRINK_POTION"] = "F", ["KB_CYCLECAMERA"] = "G",
    };
    /// <summary>Куда жаловаться на нечитаемый файл; без него пропуск молчаливый.</summary>
    public Action<string>? Log { get; set; }

    public float SoundVolume { get; set; } = 1;
    public float MusicVolume { get; set; } = 0.7f;
    public float MouseSensitivity { get; set; } = 10;
    public bool InvertMouseY { get; set; }
    public bool SubtitlesOff { get; set; }
    public bool VSync { get; set; } = true;
    public bool SaveGame { get; set; } = true;
    public bool DarkCampaignUnlocked { get; set; }
    /// <summary>
    /// Вспышки уровней (страница «Remake», #37): своя настройка ремейка REMAKE_FLARES, по умолчанию
    /// включена. Исходная XR_FLARES (environment.cfg установки задаёт 0) не читается и не пишется:
    /// у оригинала вспышки не видны ни при каком её значении (decisions.md, «Отличия»).
    /// </summary>
    public bool Flares { get; set; } = true;

    /// <summary>
    /// Подсветка союзников за стенами (страница «Remake»): зелёный силуэт союзника-игрока там, где его
    /// заслоняет мир; только в мультиплеере (NPC не подсвечиваются). В оригинале её нет; своя настройка
    /// REMAKE_ALLYHIGHLIGHT, по умолчанию включена.
    /// </summary>
    public bool AllyHighlight { get; set; } = true;

    /// <summary>
    /// Свечение магии (страница «Remake», decisions.md 58): свет снарядов, лучей и щитов посохов. В
    /// оригинале его нет; своя настройка REMAKE_MAGICGLOW, по умолчанию включена.
    /// </summary>
    public bool MagicGlow { get; set; } = true;

    /// <summary>Предел имени игрока — как у сервера (ClientRules.MaxName).</summary>
    public const int MaxPlayerName = 32;

    /// <summary>
    /// Имя игрока окна «Мультиплеер» (REMAKE_PLAYERNAME); пусто, пока окно не открывали.
    /// Без «§»: текст окон разбирает его как код форматирования.
    /// </summary>
    public string PlayerName { get; private set; } = "";

    public void SetPlayerName(string name)
    {
        name = CleanPlayerName(name);
        if (name.Length == 0) { throw new ArgumentException("Имя игрока пусто.", nameof(name)); }
        PlayerName = name;
    }

    /// <summary>Убирает управляющие символы и «§», обрезает пробелы и длину до <see cref="MaxPlayerName"/>.</summary>
    public static string CleanPlayerName(string name)
    {
        var clean = new string(name.Where(c => !char.IsControl(c) && c != '§').ToArray()).Trim();
        return clean.Length > MaxPlayerName ? clean[..MaxPlayerName].TrimEnd() : clean;
    }

    /// <summary>UDP-порт арены по умолчанию — LiteNetLibOptions.DefaultPort транспорта.</summary>
    public const int DefaultHostPort = 28000;

    /// <summary>UDP-порт, на котором окно «Мультиплеер» открывает арену другим (REMAKE_HOSTPORT), 1–65535.</summary>
    public int HostPort { get; private set; } = DefaultHostPort;

    public void SetHostPort(int port)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        HostPort = port;
    }

    /// <summary>
    /// Первое открытие окна «Мультиплеер»: имя пользователя ОС, а если его нет — Player_NNNNN со
    /// случайными цифрами. Возвращает true, когда имя назначено (его надо сохранить).
    /// </summary>
    public bool EnsurePlayerName(Func<string?> userName, Random random)
    {
        if (PlayerName.Length > 0) { return false; }
        string? system;
        try { system = userName(); }
        catch (Exception e) when (e is InvalidOperationException or PlatformNotSupportedException or System.Security.SecurityException) { system = null; }
        var name = CleanPlayerName(system ?? "");
        PlayerName = name.Length > 0 ? name : "Player_" + random.Next(0, 100000).ToString("D5", CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>
    /// <c>vid_overbright</c>: усиление всего кадра в таблице гаммы (Enclave.exe 409A70, по умолчанию 2).
    /// Оригинал ставит его только в полноэкранном режиме, ремейк — всегда (decisions.md, «Отличия»).
    /// В меню его нет; задаётся строкой <c>VID_OVERBRIGHT</c> в User.cfg, от 1 до 4.
    /// </summary>
    public float Overbright { get; private set; } = DefaultOverbright;
    public const float DefaultOverbright = 2;
    public string? VideoMode { get; private set; }
    public int? DisplayIndex { get; private set; }
    public WindowDisplayMode? DisplayMode { get; private set; }
    public void SetDisplay(int index, WindowDisplayMode mode)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        if (!Enum.IsDefined(mode)) { throw new ArgumentOutOfRangeException(nameof(mode)); }
        DisplayIndex = index; DisplayMode = mode;
    }
    public void SetVideoMode(int width, int height, int refreshRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegative(refreshRate);
        VideoMode = FormattableString.Invariant($"{width} {height} 32 {refreshRate}");
    }
    public string Binding(string action) => _bindings.TryGetValue(action, out var key) ? key : "";
    public bool BindingsComplete => _bindings.Values.All(key => key.Length > 0);
    // ReviewV4 #242: the host asks this for every debug key every frame - a LINQ Contains
    // over Values boxed an enumerator per call; the concrete collection iterates free.
    public bool UsesBinding(string key)
    {
        var wanted = NormalizeKey(key);
        foreach (var used in _bindings.Values)
        {
            if (string.Equals(used, wanted, StringComparison.OrdinalIgnoreCase)) { return true; }
        }
        return false;
    }
    public PresentationSettings Presentation => new(SubtitlesOff: SubtitlesOff, DamageIndication: DamageIndication,
        MouseSensitivity: MouseSensitivity, InvertMouseY: InvertMouseY);

    public static PlayerPreferences Load(string path, string? originalDirectory = null, Action<string>? log = null)
    {
        var result = new PlayerPreferences { _originalDirectory = originalDirectory is null ? null : Path.GetFullPath(originalDirectory), Log = log };
        if (originalDirectory is not null && Formats.DataFiles.DataPath.Find(originalDirectory, "User.cfg") is { } original) { result.Read(original); }
        result.Read(path);
        (result._known, result._knownPath) = (result.Values(), Path.GetFullPath(path));
        return result;
    }

    /// <summary>1002EFA0: новое назначение снимает ту же клавишу с прежнего действия.</summary>
    public void SetBinding(string action, string key)
    {
        if (!_bindings.ContainsKey(action)) { throw new ArgumentException("Неизвестное действие управления.", nameof(action)); }
        key = NormalizeKey(key);
        if (!ValidKey(key)) { throw new ArgumentException("Недопустимое имя клавиши.", nameof(key)); }
        foreach (var other in _bindings.Keys.ToArray())
        {
            if (!other.Equals(action, StringComparison.OrdinalIgnoreCase) && key.Length > 0 && _bindings[other].Equals(key, StringComparison.OrdinalIgnoreCase))
            { _bindings[other] = ""; }
        }
        _bindings[action] = key;
    }

    public void ResetBindings()
    {
        var defaults = new PlayerPreferences();
        foreach (var pair in defaults._bindings) { _bindings[pair.Key] = pair.Value; }
        ResetPadBindings();
    }

    public void Save(string path)
    {
        path = Path.GetFullPath(path);
        if (_originalDirectory is { } original && (path.Equals(original, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(Path.TrimEndingDirectorySeparator(original) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
        { throw new ArgumentException("Настройки ремейка нельзя записывать в каталог оригинала."); }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var own = Values();
        var merged = Merge(own, path);
        try
        {
            File.WriteAllLines(temporary, merged.Select(pair => pair.Key + "=" + pair.Value), new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) { File.Delete(temporary); } }
        (_known, _knownPath) = (own, path);
    }

    /// <summary>Something differs from what was last read from the file or written to it.</summary>
    public bool Changed => _known is not { } known || Values() is var own && (own.Count != known.Count || own.Any(pair => known.GetValueOrDefault(pair.Key) != pair.Value));

    // What this copy of the game had when it last read or wrote the file, and that file.
    private Dictionary<string, string>? _known;
    private string? _knownPath;

    // ReviewV10 I-11: a second copy of the game writes the same file. Only what changed here since it was
    // read is written over it; the rest stays as the file has it now.
    private Dictionary<string, string> Merge(Dictionary<string, string> own, string path)
    {
        if (_known is not { } known || !path.Equals(_knownPath, StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) { return own; }
        var file = new PlayerPreferences { _originalDirectory = _originalDirectory };
        if (_originalDirectory is { } directory && Formats.DataFiles.DataPath.Find(directory, "User.cfg") is { } original) { file.Read(original); }
        if (!file.Read(path)) { return own; }
        var theirs = file.Values();
        return own.Keys.Union(theirs.Keys, StringComparer.OrdinalIgnoreCase)
            .Select(name => (Name: name, Value: (own.GetValueOrDefault(name) == known.GetValueOrDefault(name) ? theirs : own).GetValueOrDefault(name)))
            .Where(pair => pair.Value is not null)
            .ToDictionary(pair => pair.Name, pair => pair.Value!, StringComparer.OrdinalIgnoreCase);
    }

    // The lines of the file, by name.
    private Dictionary<string, string> Values()
    {
        var lines = new List<string>
        {
            "SND_VOLUMESFX=" + SoundVolume.ToString("R", CultureInfo.InvariantCulture),
            "SND_VOLUMEMUSIC=" + MusicVolume.ToString("R", CultureInfo.InvariantCulture),
            "MOUSESENS=" + MouseSensitivity.ToString("R", CultureInfo.InvariantCulture),
            "CONTROLLER_INVERTYAXIS=" + (InvertMouseY ? "1" : "0"),
            "SUBTITLES_OFF=" + (SubtitlesOff ? "1" : "0"), "VID_VSYNC=" + (VSync ? "1" : "0"),
            "SAVE_GAME=" + (SaveGame ? "1" : "0"),
            "CAMPAIGN_DARKCAMPAIGNUNLOCKED=" + (DarkCampaignUnlocked ? "1" : "0"),
            "REMAKE_FLARES=" + (Flares ? "1" : "0"),
            "REMAKE_ALLYHIGHLIGHT=" + (AllyHighlight ? "1" : "0"),
            "REMAKE_MAGICGLOW=" + (MagicGlow ? "1" : "0"),
        };
        if (PlayerName.Length > 0) { lines.Add("REMAKE_PLAYERNAME=" + PlayerName); }
        if (HostPort != DefaultHostPort) { lines.Add("REMAKE_HOSTPORT=" + HostPort.ToString(CultureInfo.InvariantCulture)); }
        if (VideoMode is { } mode) { lines.Add("VID_MODE=" + mode); }
        if (DisplayIndex is { } display) { lines.Add("VID_DISPLAY=" + display.ToString(CultureInfo.InvariantCulture)); }
        if (DisplayMode is { } output) { lines.Add("VID_DISPLAYMODE=" + output); }
        if (Overbright != DefaultOverbright) { lines.Add("VID_OVERBRIGHT=" + Overbright.ToString("R", CultureInfo.InvariantCulture)); }
        lines.AddRange(OptionLines());
        lines.AddRange(_bindings.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + pair.Value));
        lines.AddRange(PadLines());
        return lines.Select(line => line.Split('=', 2)).ToDictionary(pair => pair[0], pair => pair[1], StringComparer.OrdinalIgnoreCase);
    }

    // False when there is no file or it cannot be read.
    private bool Read(string path)
    {
        if (!File.Exists(path)) { return false; }
        // ReviewV2 №172: файл может стать нечитаемым между проверкой и чтением (блокировка,
        // права) — тогда настройки по умолчанию и запись в журнал, а не падение запуска.
        List<string> lines;
        try { lines = [.. File.ReadLines(path)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log?.Invoke($"Настройки не прочитаны: {path} ({e.Message}); используются значения по умолчанию.");
            return false;
        }
        foreach (var line in lines)
        {
            var separator = line.IndexOf('=');
            if (separator < 0) { continue; }
            var name = line[..separator].Trim().ToUpperInvariant();
            var contents = line[(separator + 1)..].Trim().Trim('"');
            if (name == "REMAKE_PLAYERNAME")
            {
                // Written as it is: quotes at its ends belong to the name (ReviewV10 F-5).
                var player = CleanPlayerName(line[(separator + 1)..]);
                if (player.Length > 0) { PlayerName = player; }
                continue;
            }
            if (name == "REMAKE_HOSTPORT")
            {
                if (int.TryParse(contents, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is >= 1 and <= 65535) { HostPort = port; }
                continue;
            }
            if (name == "VID_DISPLAY")
            {
                if (int.TryParse(contents, NumberStyles.None, CultureInfo.InvariantCulture, out var display)) { DisplayIndex = display; }
                continue;
            }
            if (name == "VID_DISPLAYMODE")
            {
                if (Enum.TryParse<WindowDisplayMode>(contents, true, out var output) && Enum.IsDefined(output)) { DisplayMode = output; }
                continue;
            }
            if (name == "VID_MODE")
            {
                var words = contents.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 4 && words.All(word => int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
                {
                    var values = words.Select(word => int.Parse(word, CultureInfo.InvariantCulture)).ToArray();
                    if (values[0] > 0 && values[1] > 0 && values[2] is >= 16 and <= 32)
                    { VideoMode = string.Join(' ', values); }
                }
                continue;
            }
            if (ReadPad(name, contents)) { continue; }
            if (_bindings.ContainsKey(name)) { contents = NormalizeKey(contents); if (ValidKey(contents)) { SetBinding(name, contents); } continue; }
            if (name == "XR_SURFOPTIONS")
            { if (int.TryParse(contents, NumberStyles.Integer, CultureInfo.InvariantCulture, out var flags)) { _surfaceOptions = flags; } continue; }
            if (!float.TryParse(contents, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !float.IsFinite(value)) { continue; }
            if (_optionVars.ContainsKey(name) || name == "R_PICMIP5") { ReadOption(name, value); continue; }
            switch (name)
            {
                case "SND_VOLUMESFX": SoundVolume = Math.Clamp(value, 0, 1); break;
                case "SND_VOLUMEMUSIC": MusicVolume = Math.Clamp(value, 0, 1); break;
                case "MOUSESENS": MouseSensitivity = Math.Clamp(value, 0, 20); break;
                case "CONTROLLER_INVERTYAXIS": InvertMouseY = value != 0; break;
                case "SUBTITLES_OFF": SubtitlesOff = value != 0; break;
                case "VID_VSYNC": VSync = value != 0; break;
                case "SAVE_GAME": SaveGame = value != 0; break;
                case "CAMPAIGN_DARKCAMPAIGNUNLOCKED": DarkCampaignUnlocked = value != 0; break;
                case "REMAKE_FLARES": Flares = value != 0; break;
                case "REMAKE_ALLYHIGHLIGHT": AllyHighlight = value != 0; break;
                case "REMAKE_MAGICGLOW": MagicGlow = value != 0; break;
                case "VID_OVERBRIGHT": Overbright = Math.Clamp(value, 1, 4); break;
            }
        }

        return true;
    }

    // ReviewV6 #287 (R6-4): UsesBinding runs per debug key per frame - cache the
    // normalization instead of upper-casing the same names every frame. The cache is
    // per instance (ReviewV6 1b80258) and keyed by the raw key for the instance's
    // life: normalization is a pure function of the key, so a binding change never
    // invalidates an entry (ReviewV7 R7-7).
    private readonly Dictionary<string, string> _normalizedKeys = [];

    private string NormalizeKey(string key)
    {
        if (_normalizedKeys.TryGetValue(key, out var cached)) { return cached; }
        var trimmed = key.Trim().ToUpperInvariant();
        var normalized = trimmed.Length == 1 && char.IsAsciiDigit(trimmed[0]) ? "D" + trimmed : trimmed switch
        {
            "CTRL" or "LCTRL" => "LEFTCONTROL", "RCTRL" => "RIGHTCONTROL", "SHIFT" or "LSHIFT" => "LEFTSHIFT",
            "RSHIFT" => "RIGHTSHIFT", "ALT" or "LALT" => "LEFTALT", "RALT" => "RIGHTALT", _ => trimmed,
        };
        _normalizedKeys[key] = normalized;
        return normalized;
    }

    private static bool ValidKey(string key) => key.Length <= 32 && (key.Length == 0 || char.IsAsciiLetter(key[0]))
        && key is not ("ESC" or "ESCAPE" or "ENTER" or "RETURN" or "NONE")
        && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}
