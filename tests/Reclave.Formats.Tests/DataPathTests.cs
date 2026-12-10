using Reclave.Formats.DataFiles;
using Xunit;

namespace Reclave.Formats.Tests;

/// <summary>The install's files are found in whatever case it names them, on a case-sensitive disk too.</summary>
public sealed class DataPathTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "reclave-datapath-" + Guid.NewGuid().ToString("N")));

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public void FindMatchesEveryPartIgnoringCase()
    {
        var file = MakeFile("registry", "Tpl_Effects.XRG");
        var found = DataPath.Find(_root.FullName, @"Registry\tpl_effects.xrg");
        Assert.NotNull(found);
        Assert.Equal(file, found, ignoreCase: true);
        Assert.True(File.Exists(found));
        Assert.Equal(found, DataPath.Find(_root.FullName, "REGISTRY/TPL_EFFECTS.xrg"), ignoreCase: true);
        Assert.Null(DataPath.Find(_root.FullName, @"Registry\Other.xrg"));
        Assert.Null(DataPath.Find(Path.Combine(_root.FullName, "missing"), "Registry"));
    }

    [Theory]
    [InlineData(@"..\secret.txt")]
    [InlineData("registry/../../secret.txt")]
    [InlineData(@"C:\secret.txt")]
    public void FindNeverLeavesTheRoot(string path)
    {
        MakeFile("registry", "Sv.xrg");
        Assert.Null(DataPath.Find(_root.FullName, path));
    }

    [Fact]
    public void EnumerateFilesMatchesThePatternIgnoringCase()
    {
        MakeFile("Worlds", "Csd01.xw");
        MakeFile("Worlds", "Vatar.XW");
        MakeFile("Worlds", "Readme.txt");
        MakeFile(Path.Combine("Worlds", "Prefab"), "Ballista.XW");
        var worlds = Path.Combine(_root.FullName, "Worlds");
        Assert.Equal(["Csd01.xw", "Vatar.XW"], Names(DataPath.EnumerateFiles(worlds, "*.xw")));
        Assert.Equal(["Ballista.XW", "Csd01.xw", "Vatar.XW"], Names(DataPath.EnumerateFiles(worlds, "*.xw", recursive: true)));
    }

    private static string[] Names(IEnumerable<string> paths) =>
        paths.Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal).ToArray();

    private string MakeFile(string directory, string name)
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(_root.FullName, directory)).FullName, name);
        File.WriteAllText(path, "");
        return path;
    }
}
