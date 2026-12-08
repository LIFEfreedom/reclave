using Reclave.Engine;
using Xunit;

namespace Reclave.Engine.Tests;

// ReviewV1 #102: ResourceManager loads a broken file as absent; the reason used to vanish in a
// silent catch, and a template include with no file vanished the same way.
public sealed class ResourceManagerLogTests : IDisposable
{
    private readonly string _sbz1 = Directory.CreateTempSubdirectory("reclave-resources-").FullName;

    public void Dispose() => Directory.Delete(_sbz1, true);

    [Fact]
    public void BrokenFileLoadsAsAbsentAndItsReasonReachesTheLog()
    {
        var anim = Directory.CreateDirectory(Path.Combine(_sbz1, "Anim")).FullName;
        File.WriteAllBytes(Path.Combine(anim, "broken.xsa"), [1, 2, 3, 4, 5, 6, 7, 8]);
        var lines = new List<string>();
        var files = new ResourceManager(_sbz1) { Log = lines.Add };

        Assert.Null(files.GetAnimationSet("broken"));
        Assert.Contains("Resource skipped", Assert.Single(lines), StringComparison.Ordinal);
        Assert.Null(new ResourceManager(_sbz1).GetAnimationSet("broken"));
    }

    [Fact]
    public void TemplateIncludeWithNoFileReachesTheLog()
    {
        var registry = Directory.CreateDirectory(Path.Combine(_sbz1, "registry")).FullName;
        File.WriteAllText(Path.Combine(registry, "Sv.xrg"), "*templates\n{\n    *include Gone.xrg\n}\n");
        var lines = new List<string>();
        var files = new ResourceManager(_sbz1) { Log = lines.Add };

        Assert.Equal(0, files.Templates.Count);
        Assert.Contains("Gone.xrg", Assert.Single(lines), StringComparison.Ordinal);
    }
}
