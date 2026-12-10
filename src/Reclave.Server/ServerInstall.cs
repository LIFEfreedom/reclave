using Reclave.Engine;
using Reclave.Formats.DataFiles;

namespace Reclave.Server;

/// <summary>
/// Where the dedicated server finds the original install (#25). It needs only what the server side
/// reads - the worlds and the registry (templates, Sv.xrg) -, not the textures or the sound waves the
/// game's check asks for: Engine, Engine.Server, Game and Game.Server open neither. It does not search
/// the Steam and GOG registries the way the game does: --game, RECLAVE_GAME, the folder the game
/// saved when it found the install, then the current and the server's own folders.
/// </summary>
internal static class ServerInstall
{
    /// <summary>The environment variable naming the install, as the game reads it.</summary>
    public const string EnvironmentVariable = "RECLAVE_GAME";

    /// <summary>The install to run on and what each rejected candidate missed; null when none has the data.</summary>
    public static string? Find(string? explicitDirectory, List<string> rejected) =>
        Find(explicitDirectory, Environment.GetEnvironmentVariable(EnvironmentVariable), SavedPathFile(), rejected);

    internal static string? Find(string? explicitDirectory, string? environmentDirectory, string? savedPathFile, List<string> rejected)
    {
        IEnumerable<string?> candidates = string.IsNullOrWhiteSpace(explicitDirectory)
            ? [environmentDirectory, ReadSaved(savedPathFile), Environment.CurrentDirectory, AppContext.BaseDirectory]
            : [explicitDirectory];
        foreach (var raw in candidates)
        {
            if (string.IsNullOrWhiteSpace(raw)) { continue; }
            var candidate = Normalize(raw);
            var missing = MissingPieces(candidate);
            if (missing.Count == 0) { return Path.GetFullPath(candidate); }
            rejected.Add($"'{candidate}': missing {string.Join(", ", missing)}");
        }

        return null;
    }

    /// <summary>What a candidate misses of the server's data: Sbz1\Worlds and Sbz1\registry\Sv.xrg.</summary>
    public static IReadOnlyList<string> MissingPieces(string directory)
    {
        if (!Directory.Exists(directory)) { return ["<directory>"]; }
        try
        {
            var sbz1 = DataPath.Find(directory, "Sbz1") ?? Path.Combine(directory, "Sbz1");
            var missing = new List<string>();
            if (!Directory.Exists(DataPath.Find(sbz1, "Worlds"))) { missing.Add(Path.Combine("Sbz1", "Worlds")); }
            if (!File.Exists(DataPath.Find(sbz1, @"registry\Sv.xrg"))) { missing.Add(Path.Combine("Sbz1", "registry", "Sv.xrg")); }
            return missing;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ["<unreadable>"];
        }
    }

    // A path may name the game's executable: its folder is the install.
    private static string Normalize(string path)
    {
        path = path.Trim().Trim('"');
        return path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(path) ?? path : path;
    }

    // The file the game (Desktop's GameLocator) writes the install it found into.
    private static string SavedPathFile() => Path.Combine(UserDirectory.Root, "game-path.txt");

    private static string? ReadSaved(string? savedPathFile)
    {
        if (savedPathFile is null) { return null; }
        try
        {
            return File.Exists(savedPathFile) ? File.ReadAllText(savedPathFile).Trim() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
