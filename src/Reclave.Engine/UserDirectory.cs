namespace Reclave.Engine;

/// <summary>The user's own folder of the remake: settings, saves, logs and the install found last.</summary>
public static class UserDirectory
{
    /// <summary>
    /// <c>%LOCALAPPDATA%\Reclave</c> on Windows, <c>~/.local/share/Reclave</c> (or under
    /// <c>XDG_DATA_HOME</c>) on Linux. The folder may be missing yet, whoever writes there creates it:
    /// the default option gives an empty path for a missing <c>~/.local/share</c>, and the files would
    /// go to the current folder.
    /// </summary>
    public static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Reclave");
}
