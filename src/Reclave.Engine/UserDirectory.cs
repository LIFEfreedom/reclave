namespace Reclave.Engine;

/// <summary>The user's own folder of the remake: settings, saves, logs and the install found last.</summary>
public static class UserDirectory
{
    /// <summary>
    /// <c>%LOCALAPPDATA%\Reclave</c> on Windows, <c>~/.local/share/Reclave</c> (or under
    /// <c>XDG_DATA_HOME</c>) on Linux. The folder may be missing yet, whoever writes there creates it:
    /// the default option gives an empty path for a missing <c>~/.local/share</c>, and the files would
    /// go to the current folder. A system that names no folder at all (a Linux service without HOME)
    /// gets one beside the program.
    /// </summary>
    public static string Root => Under(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify));

    /// <summary>The remake's folder under the system's one for the user's data, never relative.</summary>
    public static string Under(string folder) => Path.Combine(Path.IsPathFullyQualified(folder) ? folder : AppContext.BaseDirectory, "Reclave");
}
