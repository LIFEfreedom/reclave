using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Client;

namespace Reclave.Desktop;

/// <summary>Каталог исходных и локальных сохранений; запись идёт только в локальные слоты, установка не меняется.</summary>
internal sealed class CampaignSaveCatalog(CampaignDefinition definition, string originalRoot, string localRoot)
{
    public string LocalRoot { get; } = Path.GetFullPath(localRoot);
    /// <summary>Ошибки каталогов; испорченное сохранение остаётся записью с <see cref="CampaignSaveEntry.Broken"/>.</summary>
    public string Error { get; private set; } = "";

    // Сохранения установки, «удалённые» в меню: ремейк их не стирает, а только не показывает.
    private string HiddenPath => Path.Combine(LocalRoot, "HiddenOriginalSaves.txt");
    private string OriginalPrefix => Path.TrimEndingDirectorySeparator(Path.GetFullPath(originalRoot)) + Path.DirectorySeparatorChar;

    public IReadOnlyList<CampaignSaveEntry> Read()
    {
        Error = "";
        List<CampaignSaveEntry> entries = [];
        var hidden = Hidden();
        foreach (var root in new[] { LocalRoot, Path.GetFullPath(originalRoot) }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root)) { continue; }
            var original = root.Equals(Path.GetFullPath(originalRoot), StringComparison.OrdinalIgnoreCase);
            try
            {
                foreach (var path in Slots(root).OrderByDescending(File.GetLastWriteTimeUtc))
                {
                    if (original && hidden.Contains(Path.GetFullPath(path))) { continue; }
                    try
                    {
                        if (new FileInfo(path).Length > 4 * 1024 * 1024) { throw new InvalidDataException("Сохранение слишком велико."); }
                        var progress = new CampaignProgress(definition, CampaignSave.Load(path));
                        var state = progress.SaveState();
                        var level = state.GetValue("Level") ?? "0";
                        if (!int.TryParse(level, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number))
                        { throw new InvalidDataException("Неверный уровень сохранения."); }
                        entries.Add(new CampaignSaveEntry(SlotName(path), Path.GetFullPath(path), progress.Name, progress.Difficulty, progress.Gold,
                            state.GetValue("Date") ?? "", state.GetValue("Time") ?? "", number, progress.DarkCampaignUnlocked,
                            original, File.GetLastWriteTimeUtc(path), progress.LastChallenge));
                    }
                    catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
                    {
                        // GW10034400: файл, не прошедший чтение или CRC, остаётся в списке (FILESTATUS 1).
                        Console.WriteLine("Каталог " + path + ": " + e.Message);
                        entries.Add(new CampaignSaveEntry(SlotName(path), Path.GetFullPath(path), "", 0, 0, Original: original,
                            ModifiedUtc: ModifiedUtc(path), Broken: true));
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error += (Error.Length == 0 ? "" : "\n") + e.Message; }
        }
        return [.. entries.OrderByDescending(entry => entry.ModifiedUtc).ThenBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// GW:100361E0/100ED290: «Удалить» стирает игру с этим именем. У имени бывают копии (слоты
    /// <c>Имя-&lt;GUID&gt;</c> прежних версий ремейка), удаляются все локальные. Сохранения установки ремейк не
    /// меняет: их пути записываются в локальный список скрытых, и меню их больше не показывает.
    /// </summary>
    public (int Deleted, int Hidden) Delete(string name)
    {
        var local = Path.TrimEndingDirectorySeparator(LocalRoot) + Path.DirectorySeparatorChar;
        if (local.StartsWith(OriginalPrefix, StringComparison.OrdinalIgnoreCase))
        { throw new ArgumentException("Каталог ремейка находится внутри исходных сохранений."); }
        var deleted = 0;
        if (Directory.Exists(LocalRoot))
        {
            foreach (var path in Slots(LocalRoot).Where(p => SlotName(p).Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray())
            {
                var full = Path.GetFullPath(path);
                if (!full.StartsWith(local, StringComparison.OrdinalIgnoreCase)) { continue; }
                File.Delete(full); deleted++;
                // Каталог слота удаляется, только если в нём больше ничего нет.
                if (Path.GetDirectoryName(full) is { } folder && !folder.Equals(Path.TrimEndingDirectorySeparator(LocalRoot), StringComparison.OrdinalIgnoreCase)
                    && !Directory.EnumerateFileSystemEntries(folder).Any())
                { Directory.Delete(folder); }
            }
        }
        string[] added = [];
        if (Directory.Exists(originalRoot))
        {
            var hidden = Hidden();
            added = [.. Slots(Path.GetFullPath(originalRoot)).Where(p => SlotName(p).Equals(name, StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFullPath).Where(hidden.Add)];
            if (added.Length > 0) { Directory.CreateDirectory(LocalRoot); File.AppendAllLines(HiddenPath, added); }
        }
        return (deleted, added.Length);
    }

    private HashSet<string> Hidden()
    {
        try { return new(File.Exists(HiddenPath) ? File.ReadAllLines(HiddenPath).Where(line => line.Length > 0) : [], StringComparer.OrdinalIgnoreCase); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { Console.WriteLine("Каталог " + HiddenPath + ": " + e.Message); return new(StringComparer.OrdinalIgnoreCase); }
    }

    private static IEnumerable<string> Slots(string root) =>
        Directory.EnumerateFiles(root).Where(p => Path.GetFileName(p).StartsWith("Current", StringComparison.OrdinalIgnoreCase)
                || Path.GetExtension(p).Equals(".xrg", StringComparison.OrdinalIgnoreCase))
            .Concat(Directory.EnumerateDirectories(root).Select(d => Path.Combine(d, "gamestate.xrg"))).Where(File.Exists);

    private static DateTime ModifiedUtc(string path)
    {
        try { return File.GetLastWriteTimeUtc(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return default; }
    }

    public static string SlotName(string path)
    {
        var name = Path.GetFileName(path).Equals("gamestate.xrg", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileName(Path.GetDirectoryName(path))! : Path.GetFileNameWithoutExtension(path);
        return name.Length > 33 && name[^33] == '-' && Guid.TryParseExact(name[^32..], "N", out _) ? name[..^33] : name;
    }

    /// <summary>
    /// Слот, куда пишет загруженная игра: <c>Save\&lt;имя&gt;</c>, как в оригинале (GW:100340F0). Локальный слот
    /// продолжается на месте; сохранение установки и старый слот ремейка <c>Имя-&lt;GUID&gt;</c> пишутся в него.
    /// Имя уже есть на диске, поэтому годится любое, и «Игра» русского издания тоже.
    /// </summary>
    public string LoadPath(string source) => SlotPath(SlotName(source).Trim());

    /// <summary>
    /// Слот <c>Save\&lt;имя&gt;\gamestate.xrg</c> локального каталога, как в оригинале. Одноимённую игру он
    /// перезаписывает: меню спрашивает об этом заранее.
    /// </summary>
    public string NewPath(string name)
    {
        name = name.Trim();
        if (name.Length is 0 or > 24 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not (' ' or '-' or '_')))
        { throw new ArgumentException("Имя игры должно содержать 1–24 латинских буквы, цифры, пробелы, '-' или '_'."); }
        return SlotPath(name);
    }

    private string SlotPath(string name)
    {
        // Имена устройств Windows (CON, NUL, COM1…) нельзя дать каталогу.
        var device = name.ToUpperInvariant();
        if (device is "CON" or "PRN" or "AUX" or "NUL" || device.Length == 4 && device[..3] is "COM" or "LPT" && device[3] is >= '1' and <= '9')
        { throw new ArgumentException("Имя «" + name + "» зарезервировано Windows."); }
        var destination = Path.GetFullPath(Path.Combine(LocalRoot, name, "gamestate.xrg"));
        // Имя из одних точек увело бы слот из его каталога.
        if (!Path.TrimEndingDirectorySeparator(LocalRoot).Equals(Path.GetDirectoryName(Path.GetDirectoryName(destination)), StringComparison.OrdinalIgnoreCase))
        { throw new ArgumentException("Имя «" + name + "» не годится для каталога."); }
        var original = Path.TrimEndingDirectorySeparator(Path.GetFullPath(originalRoot)) + Path.DirectorySeparatorChar;
        if (destination.StartsWith(original, StringComparison.OrdinalIgnoreCase)) { throw new ArgumentException("Каталог ремейка находится внутри исходных сохранений."); }
        return destination;
    }
}
