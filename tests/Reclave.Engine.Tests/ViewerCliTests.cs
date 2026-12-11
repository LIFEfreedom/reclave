using Reclave.LevelViewer;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>ReviewV6 #286 (#241 rest): the level viewer's dispatch behind its Program.cs, as
/// DesktopCliTests do for the game - opening the window must leave the console alone, each
/// console answer borrows it exactly once. The install is a stand-in of empty files with the
/// original layout, nothing read from a real one.</summary>
public sealed class ViewerCliTests : IDisposable
{
    private readonly string _game = Directory.CreateTempSubdirectory("enclave-viewer-").FullName;

    public void Dispose() => Directory.Delete(_game, true);

    [Fact]
    public void OpeningTheWindowNeverAttaches()
    {
        Directory.CreateDirectory(Path.Combine(_game, "Sbz1", "Worlds"));
        File.WriteAllBytes(Path.Combine(_game, "Sbz1", "CompiledTextures.xtc"), []);
        File.WriteAllBytes(Path.Combine(_game, "Sbz1", "Worlds", "Alpha.xw"), []);
        var host = new RecordingHost(attaches: true);
        Assert.False(ViewerCli.TryAnswer(["--game", _game, "--world", "Alpha"], host, out _, out var launch));
        Assert.NotNull(launch);
        Assert.Equal(Path.Combine(_game, "Sbz1", "Worlds", "Alpha.xw"), launch.Options.World);
        Assert.Empty(host.Steps);
    }

    [Theory]
    [InlineData(true, 0, "attach out restore", "--help")]
    [InlineData(false, 0, "attach box", "--help")]
    [InlineData(true, 2, "attach error restore", "--bogus")]
    [InlineData(false, 2, "attach box error restore", "--bogus")]
    public void ConsoleAnswerAttachesOnce(bool attaches, int expected, string steps, string argument)
    {
        var host = new RecordingHost(attaches);
        Assert.True(ViewerCli.TryAnswer([argument], host, out var code, out var launch));
        Assert.Equal(expected, code);
        Assert.Null(launch);
        Assert.Equal(steps, string.Join(' ', host.Steps));
    }

    // ReviewV12 R12-8.
    [Theory]
    [InlineData("--time", "Infinity")]
    [InlineData("--time", "1e99")]
    [InlineData("--detail", "NaN")]
    [InlineData("--camera", "0,0,NaN,0,0")]
    public void ANumberMustBeFinite(string option, string value)
    {
        var host = new RecordingHost(attaches: true);
        Assert.True(ViewerCli.TryAnswer([option, value], host, out var code, out _));
        Assert.Equal(2, code);
    }

    [Theory]
    [InlineData(true, "attach error restore")]
    [InlineData(false, "attach box restore")]
    public void MissingInstallOrWorldAttachesOnce(bool attaches, string steps)
    {
        // ReviewV7 D7-6: a failure before the window opens is a console answer too.
        var host = new RecordingHost(attaches);
        Assert.True(ViewerCli.TryAnswer(["--game", _game], host, out var code, out _));
        Assert.Equal(1, code);
        Assert.Equal(steps, string.Join(' ', host.Steps));

        Directory.CreateDirectory(Path.Combine(_game, "Sbz1", "Worlds"));
        File.WriteAllBytes(Path.Combine(_game, "Sbz1", "CompiledTextures.xtc"), []);
        host = new RecordingHost(attaches);
        Assert.True(ViewerCli.TryAnswer(["--game", _game, "--world", "Missing"], host, out code, out _));
        Assert.Equal(1, code);
        Assert.Equal(steps, string.Join(' ', host.Steps));
    }

    [Fact]
    public void ProgramLeavesTheConsoleToViewerCli()
    {
        // An Ensure() put back at the top of Program.cs would never reach TryAnswer.
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Reclave.slnx"))) { directory = directory.Parent; }
        Assert.NotNull(directory);
        var program = File.ReadAllText(Path.Combine(directory.FullName, "tools", "Reclave.LevelViewer", "Program.cs"));
        Assert.Contains("ViewerCli.TryAnswer(", program);
        Assert.DoesNotContain("ConsoleAttach", program);
    }

    private sealed class RecordingHost(bool attaches) : ViewerCli.IHost
    {
        public List<string> Steps { get; } = [];
        public bool Attach() { Steps.Add("attach"); return attaches; }
        public void RestoreCodePage() => Steps.Add("restore");
        public void WriteLine(string text) => Steps.Add("out");
        public void WriteError(string text) => Steps.Add("error");
        public void ShowBox(string text) => Steps.Add("box");
    }
}
