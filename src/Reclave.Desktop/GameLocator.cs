using Microsoft.Win32;
using Reclave.Engine;
using Reclave.Formats.DataFiles;

namespace Reclave.Desktop;

/// <summary>
/// Finds the original Enclave install the way OpenNox finds Nox (opennox/libs datapath):
/// an explicit path first, then the environment, the path saved by the last find, the
/// current and binary directories, the Steam and GOG registries with their library lists,
/// the registry keys of the disc install, and static install guesses. On Linux and macOS the usual
/// Steam folders supply the library lists. A candidate counts only when it holds the game's data
/// (see <see cref="IsInstall"/>); the first one that does wins, is logged and is saved
/// for the next runs. Every rejected candidate is logged with what it misses, so a
/// broken install can be told from a missing one in the log.
/// </summary>
internal static class GameLocator
{
    /// <summary>The environment variable naming the install, checked before any search.</summary>
    internal const string EnvironmentVariable = "RECLAVE_GAME";

    private const string SteamAppId = "253980";
    private const string GogGameId = "1207658860";
    private const string InstallDirectoryName = "Enclave";

    /// <summary>
    /// The install to run on: <paramref name="explicitDirectory"/> (from --game) as given,
    /// unchecked, or the first candidate holding the game; null when none does.
    /// </summary>
    internal static string? Find(string? explicitDirectory) =>
        Find(explicitDirectory, Environment.GetEnvironmentVariable(EnvironmentVariable), SavedPathFile());

    internal static string? Find(string? explicitDirectory, string? environmentDirectory, string? savedPathFile)
    {
        if (!string.IsNullOrWhiteSpace(explicitDirectory)) { return Normalize(explicitDirectory); }
        var saved = savedPathFile is null ? null : ReadSaved(savedPathFile);
        foreach (var raw in Candidates(environmentDirectory, saved))
        {
            var candidate = Normalize(raw);
            if (candidate is null) { continue; }
            var missing = MissingPieces(candidate);
            if (missing.Count > 0)
            {
                HostLog.WriteLine($"game data: rejected '{candidate}': missing {string.Join(", ", missing)}");
                continue;
            }

            var found = Path.GetFullPath(candidate);
            HostLog.WriteLine($"game data: {found}");
            if (savedPathFile is not null) { WriteSaved(savedPathFile, found); }
            return found;
        }

        return null;
    }

    /// <summary>Whether a directory is an Enclave install: Sbz1 with its textures, worlds and sound waves.</summary>
    internal static bool IsInstall(string? directory) => MissingPieces(directory).Count == 0;

    /// <summary>What an install candidate misses: the Sbz1 pieces absent or unreadable in it.</summary>
    internal static IReadOnlyList<string> MissingPieces(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) { return ["<directory>"]; }
        try
        {
            var sbz1 = DataPath.Find(directory, "Sbz1") ?? Path.Combine(directory, "Sbz1");
            var missing = new List<string>();
            if (!File.Exists(DataPath.Find(sbz1, "CompiledTextures.xtc"))) { missing.Add(@"Sbz1\CompiledTextures.xtc"); }
            if (!Directory.Exists(DataPath.Find(sbz1, "Worlds"))) { missing.Add(@"Sbz1\Worlds"); }
            if (!Directory.Exists(sbz1) || !DataPath.EnumerateFiles(sbz1, "Waves_*.xwc").Any()) { missing.Add(@"Sbz1\Waves_*.xwc"); }
            return missing;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ["<unreadable>"];
        }
    }

    // A registry value or a --game path may name the executable: its directory is the install.
    internal static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) { return null; }
        // ReviewV9 I9-11: Windows reads "C:\Games\Enclave\" as C:\Games\Enclave" - the backslash escapes the
        // closing quote, which stays in the path. No folder name of Windows holds a quote; quotes around a
        // path pasted from Explorer go too.
        path = path.Trim().Trim('"').Trim();
        if (path.Length == 0) { return null; }
        return path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(path) : path;
    }

    internal static IEnumerable<string> Candidates(string? environmentDirectory, string? savedDirectory)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in OrderedCandidates(environmentDirectory, savedDirectory))
        {
            var normalized = Normalize(candidate);
            if (normalized is not null && seen.Add(normalized)) { yield return normalized; }
        }
    }

    private static IEnumerable<string> OrderedCandidates(string? environmentDirectory, string? savedDirectory)
    {
        yield return environmentDirectory ?? "";
        yield return savedDirectory ?? "";
        yield return Environment.CurrentDirectory;
        yield return AppContext.BaseDirectory;
        foreach (var candidate in SteamCandidates()) { yield return candidate; }
        foreach (var candidate in GogCandidates()) { yield return candidate; }
        foreach (var candidate in DiscCandidates()) { yield return candidate; }
        foreach (var candidate in StaticCandidates()) { yield return candidate; }
    }

    private static string SavedPathFile() => Path.Combine(UserDirectory.Root, "game-path.txt");

    private static string? ReadSaved(string savedPathFile)
    {
        try
        {
            var saved = File.ReadAllText(savedPathFile).Trim();
            return saved.Length > 0 ? saved : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void WriteSaved(string savedPathFile, string found)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(savedPathFile)!);
            File.WriteAllText(savedPathFile, found);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The save is a shortcut for the next run; losing it must not stop this one.
        }
    }

    // Steam roots, each with every library of its libraryfolders.vdf.
    private static IEnumerable<string> SteamCandidates()
    {
        foreach (var root in SteamRoots())
        {
            foreach (var library in SteamLibraries(root))
            {
                foreach (var candidate in SteamLibraryCandidates(library))
                {
                    yield return candidate;
                    if (OperatingSystem.IsWindows()) { continue; }
                    foreach (var nested in NestedInstalls(candidate)) { yield return nested; }
                }
            }
        }
    }

    private static IEnumerable<string> SteamRoots()
    {
        if (OperatingSystem.IsWindows())
        {
            yield return RegistryValue(RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath") ?? "";
            yield return RegistryValue(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath") ?? "";
            yield return RegistryValue(RegistryHive.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath") ?? "";
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam");
        }
        else if (OperatingSystem.IsLinux())
        {
            foreach (var root in LinuxSteamRoots(HomeDirectory())) { yield return root; }
        }
        else if (OperatingSystem.IsMacOS() && HomeDirectory() is { Length: > 0 } home)
        {
            yield return Path.Combine(home, "Library", "Application Support", "Steam");
        }
    }

    private static string HomeDirectory() => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Where Steam lives on Linux: the link it keeps to its folder, that folder, then the Flatpak and Snap packages.</summary>
    internal static IEnumerable<string> LinuxSteamRoots(string home)
    {
        if (home.Length == 0) { yield break; }
        yield return Path.Combine(home, ".steam", "steam");
        yield return Path.Combine(home, ".local", "share", "Steam");
        yield return Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam");
        yield return Path.Combine(home, "snap", "steam", "common", ".local", "share", "Steam");
    }

    /// <summary>
    /// The folders holding Sbz1 somewhere below a Steam game folder. Steam's Linux and macOS builds
    /// package the Windows game inside a Wine wrapper. The search skips links because a Wine prefix
    /// links its drive Z to the whole disk.
    /// </summary>
    internal static IReadOnlyList<string> NestedInstalls(string directory)
    {
        if (!Directory.Exists(directory)) { return []; }
        try
        {
            return Directory.EnumerateDirectories(directory, "Sbz1", new EnumerationOptions
                {
                    MatchCasing = MatchCasing.CaseInsensitive,
                    RecurseSubdirectories = true,
                    MaxRecursionDepth = 8,
                    AttributesToSkip = FileAttributes.ReparsePoint,
                })
                .Select(sbz1 => Path.GetDirectoryName(sbz1)!)
                .Where(install => !string.Equals(install, directory, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The libraries of one Steam root: the root itself, then libraryfolders.vdf.</summary>
    internal static IEnumerable<string> SteamLibraries(string steamRoot)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (seen.Add(steamRoot)) { yield return steamRoot; }
        string text;
        try { text = File.ReadAllText(Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var library in LibraryFolders(text))
        {
            if (seen.Add(library)) { yield return library; }
        }
    }

    /// <summary>
    /// The game in one library: appmanifest_253980.acf names its folder, Enclave when the
    /// manifest is missing or unreadable.
    /// </summary>
    internal static IEnumerable<string> SteamLibraryCandidates(string library)
    {
        var steamapps = Path.Combine(library, "steamapps");
        string? installDirectory = null;
        try { installDirectory = ManifestInstallDir(File.ReadAllText(Path.Combine(steamapps, $"appmanifest_{SteamAppId}.acf"))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (!string.IsNullOrWhiteSpace(installDirectory))
        {
            yield return Path.Combine(steamapps, "common", installDirectory);
        }

        yield return Path.Combine(steamapps, "common", InstallDirectoryName);
    }

    // GOG Galaxy and the offline installer record the game under its GOG id.
    private static IEnumerable<string> GogCandidates()
    {
        if (OperatingSystem.IsWindows())
        {
            foreach (var prefix in new[] { @"SOFTWARE\WOW6432Node\GOG.com", @"SOFTWARE\GOG.com" })
            {
                yield return RegistryValue(RegistryHive.LocalMachine, $@"{prefix}\Games\{GogGameId}", "PATH") ?? "";
                yield return RegistryValue(RegistryHive.LocalMachine, $@"{prefix}\Games\{GogGameId}", "WORKINGDIR") ?? "";
                var client = RegistryValue(RegistryHive.LocalMachine, $@"{prefix}\GalaxyClient\paths", "client");
                if (!string.IsNullOrWhiteSpace(client)) { yield return Path.Combine(client, "Games", InstallDirectoryName); }
            }
        }
    }

    // The 2007 Akella disc (InstallShield 6, 32-bit) writes the install under the developer's
    // key, its own publisher key and App Paths; a 64-bit Windows keeps them under WOW6432Node.
    private static IEnumerable<string> DiscCandidates()
    {
        if (OperatingSystem.IsWindows())
        {
            foreach (var prefix in new[] { @"SOFTWARE\WOW6432Node", "SOFTWARE" })
            {
                yield return RegistryValue(RegistryHive.LocalMachine, $@"{prefix}\Starbreeze\Enclave", "InstallPath") ?? "";
                yield return RegistryValue(RegistryHive.LocalMachine, $@"{prefix}\Akella Games\Enclave", "Path") ?? "";
                yield return RegistryValue(RegistryHive.LocalMachine, $@"{prefix}\Microsoft\Windows\CurrentVersion\App Paths\enclave.exe", "Path") ?? "";
            }
        }
    }

    private static IEnumerable<string> StaticCandidates()
    {
        if (!OperatingSystem.IsWindows())
        {
            // GOG's own installers and the Heroic launcher.
            if (HomeDirectory() is { Length: > 0 } home)
            {
                yield return Path.Combine(home, "GOG Games", InstallDirectoryName);
                yield return Path.Combine(home, "Games", "Heroic", InstallDirectoryName);
            }

            yield break;
        }

        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed) { continue; }
            yield return Path.Combine(drive.RootDirectory.FullName, "Program Files (x86)", "GOG Galaxy", "Games", InstallDirectoryName);
            yield return Path.Combine(drive.RootDirectory.FullName, "Program Files", "GOG Galaxy", "Games", InstallDirectoryName);
            yield return Path.Combine(drive.RootDirectory.FullName, "GOG Games", InstallDirectoryName);
        }
    }

    /// <summary>The library paths of libraryfolders.vdf: "path" values of the modern format, plain values of the old one.</summary>
    internal static IReadOnlyList<string> LibraryFolders(string text)
    {
        var tokens = Tokens(text);
        var libraries = new List<string>();
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            // A key with its value, or the name of a block: a value is never taken for a key.
            if (tokens[i] is "{" or "}" || tokens[i + 1] is "{" or "}") { continue; }
            if (tokens[i].Equals("path", StringComparison.OrdinalIgnoreCase)
                || tokens[i].All(char.IsDigit) && Path.IsPathFullyQualified(tokens[i + 1]))
            {
                libraries.Add(tokens[i + 1]);
            }

            i++;
        }

        return libraries;
    }

    /// <summary>The installdir value of an appmanifest .acf, or null.</summary>
    internal static string? ManifestInstallDir(string text)
    {
        var tokens = Tokens(text);
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (tokens[i].Equals("installdir", StringComparison.OrdinalIgnoreCase)) { return tokens[i + 1]; }
        }

        return null;
    }

    // Steam writes its paths with '/' at times; the file checks below accept both.
    private static string? RegistryValue(RegistryHive hive, string path, string name)
    {
        if (!OperatingSystem.IsWindows()) { return null; }
        try
        {
            using var key = RegistryKey.OpenBaseKey(hive, RegistryView.Default).OpenSubKey(path);
            return key?.GetValue(name) as string;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    // Quoted strings and braces of a Valve text file; \\ and \" inside quotes are unescaped.
    private static List<string> Tokens(string text)
    {
        var tokens = new List<string>();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '{' || text[i] == '}') { tokens.Add(text[i].ToString()); continue; }
            if (text[i] != '"') { continue; }
            var value = new System.Text.StringBuilder();
            for (i++; i < text.Length && text[i] != '"'; i++)
            {
                if (text[i] == '\\' && i + 1 < text.Length && (text[i + 1] == '\\' || text[i + 1] == '"')) { i++; }
                value.Append(text[i]);
            }

            tokens.Add(value.ToString());
        }

        return tokens;
    }
}
