using Reclave.Desktop;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class GameLocatorTests
{
    [Fact]
    public void LibraryFoldersReadsModernPaths()
    {
        const string text = """
            "libraryfolders"
            {
                "0"
                {
                    "path"    "C:\\Program Files (x86)\\Steam"
                    "label"   "path"
                    "contentid" "1234567890"
                    "apps"    { "253980" "2260546173" }
                }
                "1"
                {
                    "path"    "E:\\SteamLibrary"
                }
            }
            """;
        Assert.Equal([@"C:\Program Files (x86)\Steam", @"E:\SteamLibrary"], GameLocator.LibraryFolders(text));
    }

    [Fact]
    public void LibraryFoldersReadsLegacyPlainPaths()
    {
        if (!OperatingSystem.IsWindows()) { return; }
        const string text = """
            "LibraryFolders"
            {
                "TimeNextStatsReport" "1700000000"
                "1" "D:\\Games\\SteamLib"
                "2" "not-a-path"
            }
            """;
        Assert.Equal([@"D:\Games\SteamLib"], GameLocator.LibraryFolders(text));
    }

    [Fact]
    public void ManifestInstallDirReadsTheGameFolder()
    {
        const string text = """
            "AppState"
            {
                "appid"    "253980"
                "name"     "Enclave"
                "installdir" "Enclave"
            }
            """;
        Assert.Equal("Enclave", GameLocator.ManifestInstallDir(text));
        Assert.Null(GameLocator.ManifestInstallDir("\"AppState\" { \"appid\" \"253980\" }"));
    }

    [Fact]
    public void InstallCheckNeedsTexturesWorldsAndWaves()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "reclave-locator-" + Guid.NewGuid().ToString("N")));
        try
        {
            Assert.False(GameLocator.IsInstall(root.FullName));
            var sbz1 = Directory.CreateDirectory(Path.Combine(root.FullName, "Sbz1"));
            File.WriteAllText(Path.Combine(sbz1.FullName, "CompiledTextures.xtc"), "");
            Directory.CreateDirectory(Path.Combine(sbz1.FullName, "Worlds"));
            Assert.False(GameLocator.IsInstall(root.FullName));
            File.WriteAllText(Path.Combine(sbz1.FullName, "Waves_1.xwc"), "");
            Assert.True(GameLocator.IsInstall(root.FullName));
            Assert.True(GameLocator.IsInstall(root.FullName + Path.DirectorySeparatorChar));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void SteamLibraryCandidatesPreferTheManifestFolder()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "reclave-steam-" + Guid.NewGuid().ToString("N")));
        try
        {
            var steamapps = Directory.CreateDirectory(Path.Combine(root.FullName, "steamapps"));
            File.WriteAllText(Path.Combine(steamapps.FullName, "appmanifest_253980.acf"),
                "\"AppState\"\n{\n\t\"installdir\"\t\t\"EnclaveHD\"\n}\n");
            Assert.Equal(
                [Path.Combine(steamapps.FullName, "common", "EnclaveHD"), Path.Combine(steamapps.FullName, "common", "Enclave")],
                GameLocator.SteamLibraryCandidates(root.FullName).ToArray());
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void InstallCheckIgnoresTheCaseOfNames()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "reclave-case-" + Guid.NewGuid().ToString("N")));
        try
        {
            var sbz1 = Directory.CreateDirectory(Path.Combine(root.FullName, "SBZ1"));
            File.WriteAllText(Path.Combine(sbz1.FullName, "compiledtextures.XTC"), "");
            Directory.CreateDirectory(Path.Combine(sbz1.FullName, "worlds"));
            File.WriteAllText(Path.Combine(sbz1.FullName, "waves_0.XWC"), "");
            Assert.Equal([], GameLocator.MissingPieces(root.FullName));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void LinuxSteamRootsCoverEveryPackage()
    {
        var home = Path.Combine(Path.GetTempPath(), "home");
        Assert.Equal(
            [
                Path.Combine(home, ".steam", "steam"),
                Path.Combine(home, ".local", "share", "Steam"),
                Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"),
                Path.Combine(home, "snap", "steam", "common", ".local", "share", "Steam"),
            ],
            GameLocator.LinuxSteamRoots(home));
        // No home directory: relative guesses would search the current folder.
        Assert.Empty(GameLocator.LinuxSteamRoots(""));
    }

    [Fact]
    public void MacSteamLibraryIsIncludedInDiscovery()
    {
        if (!OperatingSystem.IsMacOS()) { return; }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var steamLibrary = Path.Combine(home, "Library", "Application Support", "Steam");
        var install = Path.Combine(steamLibrary, "steamapps", "common", "Enclave");
        Assert.Contains(install, GameLocator.Candidates(null, null));
    }

    [Fact]
    public void AnInstallInsideAWinePrefixIsFound()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "reclave-wine-" + Guid.NewGuid().ToString("N")));
        try
        {
            Assert.Empty(GameLocator.NestedInstalls(Path.Combine(root.FullName, "missing")));
            Assert.Empty(GameLocator.NestedInstalls(root.FullName));
            var nested = MakeInstall(root, Path.Combine("prefix", "drive_c", "Games", "Enclave"));
            Assert.Equal([nested], GameLocator.NestedInstalls(root.FullName));
            // The folder itself is a candidate of its own already.
            Assert.Empty(GameLocator.NestedInstalls(nested));
            if (OperatingSystem.IsWindows()) { return; }
            // Wine links drive Z to the root of the disk: the search must not follow links.
            var outside = Directory.CreateDirectory(Path.Combine(root.FullName, "outside"));
            MakeInstall(outside, "Enclave");
            var game = Directory.CreateDirectory(Path.Combine(root.FullName, "game"));
            Directory.CreateSymbolicLink(Path.Combine(game.FullName, "z:"), outside.FullName);
            Assert.Empty(GameLocator.NestedInstalls(game.FullName));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void TheUserDirectoryIsNeverRelative()
    {
        // A missing ~/.local/share gives an empty path by default: the logs and the saves went to the current folder.
        Assert.True(Path.IsPathFullyQualified(UserDirectory.Root));
        Assert.Equal("Reclave", Path.GetFileName(UserDirectory.Root));

        // ReviewV12 E12-3: no HOME, no folder at all.
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Reclave"), UserDirectory.Under(""));
        Assert.Equal(Path.Combine(Path.GetTempPath(), "Reclave"), UserDirectory.Under(Path.GetTempPath()));
    }

    [Fact]
    public void MissingPiecesNameWhatAnInstallLacks()
    {
        Assert.Equal(["<directory>"], GameLocator.MissingPieces(@"X:\no\such\place"));
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "reclave-missing-" + Guid.NewGuid().ToString("N")));
        try
        {
            Assert.Equal([@"Sbz1\CompiledTextures.xtc", @"Sbz1\Worlds", @"Sbz1\Waves_*.xwc"], GameLocator.MissingPieces(root.FullName));
            Assert.Equal([], GameLocator.MissingPieces(MakeInstall(root, "full")));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void ExecutablePathsNormalizeToTheirDirectory()
    {
        if (!OperatingSystem.IsWindows()) { return; }
        Assert.Equal(@"C:\Games\Enclave", GameLocator.Normalize(@"C:\Games\Enclave\Enclave.exe"));
        Assert.Equal(@"C:\Games\Enclave", GameLocator.Normalize(@"C:\Games\Enclave"));
        Assert.Null(GameLocator.Normalize("  "));
        // ReviewV9 I9-11: the quote a closing backslash leaves, and quotes pasted around a path.
        Assert.Equal(@"C:\Games\Enclave", GameLocator.Normalize("C:\\Games\\Enclave\""));
        Assert.Equal(@"C:\Games\Enclave", GameLocator.Normalize("\"C:\\Games\\Enclave\""));
        Assert.Null(GameLocator.Normalize("\"\""));
        Assert.Equal(@"C:\Games\Enclave", GameLocator.Find(@"C:\Games\Enclave\Enclave.exe", "", null));
    }

    [Fact]
    public void SavedPathIsUsedAfterEnvironmentAndRewrittenOnFind()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "reclave-saved-" + Guid.NewGuid().ToString("N")));
        try
        {
            var savedFile = Path.Combine(root.FullName, "game-path.txt");
            var fromSaved = MakeInstall(root, "saved");
            File.WriteAllText(savedFile, fromSaved);
            Assert.Equal(Path.GetFullPath(fromSaved), GameLocator.Find(null, "", savedFile));
            var fromEnvironment = MakeInstall(root, "env");
            Assert.Equal(Path.GetFullPath(fromEnvironment), GameLocator.Find(null, fromEnvironment, savedFile));
            Assert.Equal(Path.GetFullPath(fromEnvironment), File.ReadAllText(savedFile));
            File.WriteAllText(savedFile, @"X:\gone\Enclave");
            Assert.Equal(Path.GetFullPath(fromEnvironment), GameLocator.Find(null, fromEnvironment, savedFile));
        }
        finally { root.Delete(recursive: true); }
    }

    private static string MakeInstall(DirectoryInfo root, string name)
    {
        var sbz1 = Directory.CreateDirectory(Path.Combine(root.FullName, name, "Sbz1"));
        File.WriteAllText(Path.Combine(sbz1.FullName, "CompiledTextures.xtc"), "");
        Directory.CreateDirectory(Path.Combine(sbz1.FullName, "Worlds"));
        File.WriteAllText(Path.Combine(sbz1.FullName, "Waves_1.xwc"), "");
        return Path.Combine(root.FullName, name);
    }

    [Fact]
    public void ExplicitGameDirectoryWinsUncheckedAndDefaultIsEmpty()
    {
        Assert.Equal(@"X:\Games\Enclave", GameLocator.Find(@"X:\Games\Enclave"));
        Assert.Null(DesktopOptions.Parse([]).GameDirectory);
        Assert.Equal("custom", DesktopOptions.Parse(["--game", "custom"]).GameDirectory);
    }
}
