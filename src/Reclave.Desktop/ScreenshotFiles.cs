using System.Globalization;

namespace Reclave.Desktop;

/// <summary>F12 screenshots: the Pictures\Reclave folder or --screenshots, with names that never repeat.</summary>
internal static class ScreenshotFiles
{
    /// <summary>Where F12 screenshots go: the override or Pictures\Reclave.</summary>
    internal static string Directory(string? overridePath)
    {
        if (overridePath is { Length: > 0 }) { return overridePath; }
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (pictures.Length == 0) { pictures = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); }
        return Path.Combine(pictures, "Reclave");
    }

    /// <summary>A name that never repeats within a stamp: milliseconds, then a counter.</summary>
    internal static string Name(DateTime stamp, int attempt) =>
        string.Create(CultureInfo.InvariantCulture, $"screenshot-{stamp:yyyyMMdd-HHmmss-fff}{(attempt == 0 ? "" : $"-{attempt}")}.png");

    /// <summary>Runs a screenshot save; on IO errors the partial file is deleted and false returns.</summary>
    internal static bool SaveSafely(string path, Action<string> save)
    {
        try { save(path); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            HostLog.WriteErrorLine($"screenshot: {e.Message}");
            try { if (File.Exists(path)) { File.Delete(path); } }
            catch (Exception delete) when (delete is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }

    /// <summary>Creates the folder and reserves a fresh path with an empty file; IO errors throw.</summary>
    internal static string Reserve(string? overridePath, DateTime stamp) =>
        Reserve(overridePath, stamp, static path => new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None));

    /// <summary>Reserve with the file creation as a seam: tests count the attempts.</summary>
    internal static string Reserve(string? overridePath, DateTime stamp, Func<string, Stream> create)
    {
        var directory = Directory(overridePath);
        System.IO.Directory.CreateDirectory(directory);
        for (var attempt = 0; ; attempt++)
        {
            var path = Path.Combine(directory, Name(stamp, attempt));
            try
            {
                using var _ = create(path);
                return path;
            }
            // ReviewV3 №189: повтор — только когда имя занято; переполнение диска,
            // длинный путь и прочие ошибки отказывают сразу, а не через 1000 попыток.
            catch (IOException) when (attempt < 1000 && File.Exists(path))
            {
            }
        }
    }
}
