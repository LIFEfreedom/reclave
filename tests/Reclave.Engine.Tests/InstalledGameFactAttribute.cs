using Reclave.Desktop;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// A test that reads the installed game (RECLAVE_GAME or a Steam/GOG library). Without one the run names
/// it as skipped instead of passed (ReviewV11 T11-2).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class InstalledGameFactAttribute : FactAttribute
{
    // The saved path is the user's: a file in a folder of its own takes what the search would remember.
    private static readonly Lazy<string?> Found = new(() =>
    {
        var own = System.IO.Directory.CreateTempSubdirectory("reclave-locator-").FullName;
        try { return GameLocator.Find(null, Environment.GetEnvironmentVariable(GameLocator.EnvironmentVariable), Path.Combine(own, "game-path.txt")); }
        finally { System.IO.Directory.Delete(own, true); }
    });

    public InstalledGameFactAttribute()
    {
        if (Directory is null) { Skip = "The game is not installed here (RECLAVE_GAME, Steam or GOG)."; }
    }

    /// <summary>The game's folder, or null.</summary>
    public static string? Directory => Found.Value;
}
