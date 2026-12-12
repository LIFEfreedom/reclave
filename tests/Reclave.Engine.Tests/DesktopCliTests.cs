using System.Diagnostics;
using System.Text;
using Reclave.Desktop;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>ReviewV6 #286 (D6-10, D6-11) and #290 (#272 rest): the CLI branches of the real
/// reclave.exe with both streams piped. ConsoleAttach.Ensure() itself runs here - its unit
/// tests drive the overloads below it - and HostLog.Begin must not run before a CLI
/// branch: its two header lines used to open every redirected --help, and every CLI run
/// pushed a game log out of the rotation. A game launch is never started here: it would
/// write the user's own log folder.</summary>
public sealed class DesktopCliTests
{
    [Fact]
    public void TheLanSearchCountsNoBrokenAnswerAsAGame()
    {
        // ReviewV9 muse-9: an answer of this version that does not read was counted as found.
        var good = new Reclave.Protocol.ServerInfo(7, "Game", "Campaign", "Csd01", 1, 4).ToBytes();
        var other = new Reclave.Protocol.ServerInfo(8, "Old", "Campaign", "Csd01", 1, 4).ToBytes();
        var broken = good[..^3];
        var output = new StringWriter();

        var found = DesktopCli.Report(
            [(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 1), good), (new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 2), other),
             (new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 3), broken)],
            7,
            output);

        Assert.Equal(2, found);
        Assert.Contains("a broken answer", output.ToString(), StringComparison.Ordinal);
        Assert.EndsWith("2 found." + Environment.NewLine, output.ToString(), StringComparison.Ordinal);
    }

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    [Fact]
    public void PipedHelpIsTheUsageAloneInUtf8()
    {
        if (!OperatingSystem.IsWindows()) { return; }
        var (code, output, error) = Run("--help");
        Assert.Equal(0, code);
        Assert.Equal(DesktopOptions.Usage + Environment.NewLine, StrictUtf8.GetString(output));
        Assert.Empty(error);
    }

    [Fact]
    public void PipedParseErrorGoesToStderrInUtf8()
    {
        // Pipes on both streams: no attach, the writers still switch to UTF-8 - without
        // that the Cyrillic usage landed in the ANSI page (ReviewV8 D8-3).
        if (!OperatingSystem.IsWindows()) { return; }
        var (code, output, error) = Run("--bogus");
        Assert.Equal(2, code);
        Assert.Empty(output);
        Assert.Equal(DesktopOptions.Usage + Environment.NewLine, StrictUtf8.GetString(error));
    }

    // ReviewV6 #286 (#241 rest): the dispatch behind Program.cs. A game launch must leave
    // the console alone - an Ensure() for every launch survived while the dispatch was
    // top-level code - and each CLI answer borrows it exactly once.
    [Theory]
    [InlineData]
    [InlineData("--world", "ENCLAVE1")]
    [InlineData("--menu")]
    [InlineData("--connect", "127.0.0.1:28001")]
    public void GameLaunchNeverAttaches(params string[] args)
    {
        var host = new RecordingHost(attaches: true);
        Assert.False(DesktopCli.TryAnswer(args, host, out _, out var options));
        Assert.NotNull(options);
        Assert.Empty(host.Steps);
    }

    [Theory]
    [InlineData(true, "attach usage restore")]
    [InlineData(false, "attach usage-box")]
    public void HelpAttachesOnce(bool attaches, string steps)
    {
        var host = new RecordingHost(attaches);
        Assert.True(DesktopCli.TryAnswer(["--help"], host, out var code, out var options));
        Assert.Equal(0, code);
        Assert.Null(options);
        Assert.Equal(steps, string.Join(' ', host.Steps));
    }

    [Theory]
    [InlineData(true, "attach error restore")]
    [InlineData(false, "attach error box restore")]
    public void ParseErrorAttachesOnce(bool attaches, string steps)
    {
        var host = new RecordingHost(attaches);
        Assert.True(DesktopCli.TryAnswer(["--bogus"], host, out var code, out _));
        Assert.Equal(2, code);
        Assert.Equal(steps, string.Join(' ', host.Steps));
    }

    [Fact]
    public void FindAttachesOnce()
    {
        var host = new RecordingHost(attaches: true);
        Assert.True(DesktopCli.TryAnswer(["--find", "0.5"], host, out var code, out var options));
        Assert.Equal(7, code);
        Assert.Null(options);
        Assert.Equal("attach find:0.5 restore", string.Join(' ', host.Steps));
    }

    [Fact]
    public void ProgramLeavesTheConsoleToDesktopCli()
    {
        // The other half of the mutant: an Ensure() put back at the top of Program.cs
        // would never reach TryAnswer, so the entry point must not name the console at all.
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Reclave.slnx"))) { directory = directory.Parent; }
        Assert.NotNull(directory);
        var program = File.ReadAllText(Path.Combine(directory.FullName, "src", "Reclave.Desktop", "Program.cs"));
        Assert.Contains("DesktopCli.TryAnswer(", program);
        Assert.DoesNotContain("ConsoleAttach", program);
    }

    private sealed class RecordingHost(bool attaches) : DesktopCli.IHost
    {
        public List<string> Steps { get; } = [];
        public bool Attach() { Steps.Add("attach"); return attaches; }
        public void RestoreCodePage() => Steps.Add("restore");
        public int PrintUsage() { Steps.Add("usage"); return 0; }
        public void ShowUsageBox() => Steps.Add("usage-box");
        public int Find(double seconds) { Steps.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"find:{seconds}")); return 7; }
        public void WriteError(string message) => Steps.Add("error");
        public void ShowBox(string message) => Steps.Add("box");
    }

    private static (int Code, byte[] Output, byte[] Error) Run(string arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "reclave.exe"), arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.Environment["RECLAVE_NO_MESSAGEBOX"] = "1";
        using var process = Process.Start(start)!;
        using var output = new MemoryStream();
        using var error = new MemoryStream();
        var reads = Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(output), process.StandardError.BaseStream.CopyToAsync(error));
        if (!process.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            process.Kill();
            Assert.Fail($"reclave {arguments} did not exit");
        }
        Assert.True(reads.Wait(TimeSpan.FromSeconds(10)));
        return (process.ExitCode, output.ToArray(), error.ToArray());
    }
}
