namespace Reclave.Formats.DataFiles;

/// <summary>
/// Paths inside the original's install, matched ignoring case: the game was made on Windows, its data
/// names files as it likes (<c>Sky_Default.XRG</c>, <c>Csd08.XW</c>), and Linux tells the cases apart.
/// </summary>
public static class DataPath
{
    /// <summary>
    /// The file or directory at a path relative to <paramref name="root"/>, each part matched ignoring
    /// case, or null; a path that would leave the root — a part "." or "..", a drive — is none (names
    /// come from the server and from rcon).
    /// </summary>
    public static string? Find(string root, string relativePath)
    {
        var path = root;
        foreach (var part in relativePath.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part is "." or ".." || part.Contains(':', StringComparison.Ordinal))
            {
                return null;
            }

            var next = Path.Combine(path, part);
            if (!File.Exists(next) && !Directory.Exists(next))
            {
                next = Directory.Exists(path)
                    ? Directory.EnumerateFileSystemEntries(path).FirstOrDefault(entry => string.Equals(Path.GetFileName(entry), part, StringComparison.OrdinalIgnoreCase))
                    : null;
                if (next is null)
                {
                    return null;
                }
            }

            path = next;
        }

        return path;
    }

    /// <summary>
    /// The files of a directory that match a pattern, <c>*.xw</c> finding <c>.XW</c> on every system.
    /// Everything but the case is as in <see cref="Directory.EnumerateFiles(string, string)"/>.
    /// </summary>
    public static IEnumerable<string> EnumerateFiles(string directory, string pattern, bool recursive = false) =>
        Directory.EnumerateFiles(directory, pattern, new EnumerationOptions
        {
            MatchCasing = MatchCasing.CaseInsensitive,
            MatchType = MatchType.Win32,
            AttributesToSkip = 0,
            IgnoreInaccessible = false,
            RecurseSubdirectories = recursive,
        });
}
