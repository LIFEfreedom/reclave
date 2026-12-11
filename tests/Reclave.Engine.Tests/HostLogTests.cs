using System.Reflection;
using Reclave.Desktop;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(HostLogCollection.Name)]
public sealed class HostLogTests
{
    [Fact]
    public void BeginOpensADatedLogAndDuplicatesTheConsole()
    {
        var directory = Path.Combine(Path.GetTempPath(), "enclave-hostlog-" + Guid.NewGuid());
        string path;
        try
        {
            HostLog.Begin(directory);
            path = HostLog.LogPath;
            Assert.StartsWith(directory, path);
            Assert.EndsWith(".log", path);
            HostLog.WriteLine("hello log");
            HostLog.End();
            Assert.Contains("hello log", File.ReadAllText(path));
        }
        finally { HostLog.End(); Directory.Delete(directory, true); }
    }

    [Fact]
    public void HandleTypesAreClassified()
    {
        if (!OperatingSystem.IsWindows()) { return; }
        // ReviewV6 #286 (#263 rest): the Null mapping had no test - dropping it made
        // NUL look like a console and the attach stole the sink.
        Assert.Equal(StdHandleType.Unknown, HostLog.TypeOfHandle(0));
        var file = Path.GetTempFileName();
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read);
            Assert.Equal(StdHandleType.Disk, HostLog.TypeOfHandle(stream.SafeFileHandle.DangerousGetHandle()));
        }
        finally { File.Delete(file); }
        using (var pipe = new System.IO.Pipes.AnonymousPipeServerStream())
        {
            Assert.Equal(StdHandleType.Pipe, HostLog.TypeOfHandle(pipe.SafePipeHandle.DangerousGetHandle()));
        }
        using (var nul = new FileStream("NUL", FileMode.Open, FileAccess.Write))
        {
            Assert.Equal(StdHandleType.Null, HostLog.TypeOfHandle(nul.SafeFileHandle.DangerousGetHandle()));
        }
    }

    [Fact]
    public void HostLogHasNoDeadReattachPath()
    {
        // ReviewV7 D7-5: Reattach was dead in production - Ensure runs before Begin,
        // so _file was always null; the tee it rebuilt never carried CLI output.
        Assert.Null(typeof(HostLog).GetMethod("Reattach", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public));
    }
    [Fact]
    public void ErrorTextStaysOnTheErrorStream()
    {
        var directory = Path.Combine(Path.GetTempPath(), "enclave-hostlog-" + Guid.NewGuid());
        var outText = new StringWriter();
        var errorText = new StringWriter();
        var originalOut = Console.Out;
        var originalError = Console.Error;
        var outMark = "out-" + Guid.NewGuid();
        var errorMark = "err-" + Guid.NewGuid();
        try
        {
            Console.SetOut(outText);
            Console.SetError(errorText);
            HostLog.Begin(directory);
            Console.WriteLine(outMark);
            Console.Error.WriteLine(errorMark);
            HostLog.End();
            Assert.Contains(outMark, outText.ToString());
            Assert.DoesNotContain(errorMark, outText.ToString());
            Assert.Contains(errorMark, errorText.ToString());
            Assert.DoesNotContain(outMark, errorText.ToString());
            var log = File.ReadAllText(Directory.GetFiles(directory, "*.log").Single());
            Assert.Contains(outMark, log);
            Assert.Contains(errorMark, log);
        }
        finally
        {
            HostLog.End();
            Console.SetOut(originalOut);
            Console.SetError(originalError);
            if (Directory.Exists(directory)) { Directory.Delete(directory, true); }
        }
    }

    [Fact]
    public void FailTextGoesToTheErrorStream()
    {
        // ReviewV4 No.232, D4-2: fatal text (Fail, screenshot:) must land on stderr so the
        // session game.err.log gets it, while the file log still duplicates both streams.
        var directory = Path.Combine(Path.GetTempPath(), "enclave-hostlog-" + Guid.NewGuid());
        var outText = new StringWriter();
        var errorText = new StringWriter();
        var originalOut = Console.Out;
        var originalError = Console.Error;
        var mark = "fail-" + Guid.NewGuid();
        try
        {
            Console.SetOut(outText);
            Console.SetError(errorText);
            HostLog.Begin(directory);
            HostLog.WriteErrorLine(mark);
            HostLog.End();
            Assert.Contains(mark, errorText.ToString());
            Assert.DoesNotContain(mark, outText.ToString());
            var log = File.ReadAllText(Directory.GetFiles(directory, "*.log").Single());
            Assert.Contains(mark, log);
        }
        finally
        {
            HostLog.End();
            Console.SetOut(originalOut);
            Console.SetError(originalError);
            if (Directory.Exists(directory)) { Directory.Delete(directory, true); }
        }
    }

    [Fact]
    public void RedirectedConsoleNeverPopsTheErrorBox()
    {
        // ReviewV3 №191 + ReviewV5 #263 (D5-6): the call below used to read the ambient
        // testhost handles - red with a console behind the runner, vacuous without one.
        // The decision is pure: a file or a pipe on either stream never pops the box.
        Assert.False(HostLog.ShouldShowBox(StdHandleType.Pipe, StdHandleType.Pipe, null, false));
        Assert.False(HostLog.ShouldShowBox(StdHandleType.Disk, StdHandleType.Disk, null, true));
    }

    [Fact]
    public void MessageBoxOptOutNeverPopsTheErrorBox()
    {
        // ReviewV3 №191: RECLAVE_NO_MESSAGEBOX=1 давит окно при любом выводе.
        var previous = Environment.GetEnvironmentVariable("RECLAVE_NO_MESSAGEBOX");
        try
        {
            Environment.SetEnvironmentVariable("RECLAVE_NO_MESSAGEBOX", "1");
            Assert.False(HostLog.ShouldShowBox());
        }
        finally { Environment.SetEnvironmentVariable("RECLAVE_NO_MESSAGEBOX", previous); }
    }

    // ReviewV4 #225 (D4-1): a GUI launch leaves NULL handles behind and .NET reads those as
    // redirected, so a fatal error never reached the user. Only a file, a pipe or the opt-out
    // suppresses the box now; without a console only unknown handles still pop one.
    [Theory]
    [InlineData(StdHandleType.Unknown, StdHandleType.Unknown, null, false, true)]
    [InlineData(StdHandleType.Char, StdHandleType.Char, null, true, true)]
    [InlineData(StdHandleType.Unknown, StdHandleType.Char, null, true, true)]
    [InlineData(StdHandleType.Char, StdHandleType.Char, null, false, false)]
    [InlineData(StdHandleType.Disk, StdHandleType.Char, null, true, false)]
    [InlineData(StdHandleType.Char, StdHandleType.Pipe, null, false, false)]
    [InlineData(StdHandleType.Disk, StdHandleType.Disk, null, false, false)]
    [InlineData(StdHandleType.Unknown, StdHandleType.Unknown, "1", false, false)]
    [InlineData(StdHandleType.Char, StdHandleType.Char, "1", true, false)]
    [InlineData(StdHandleType.Char, StdHandleType.Disk, null, true, false)]
    [InlineData(StdHandleType.Pipe, StdHandleType.Char, null, true, false)]
    [InlineData(StdHandleType.Unknown, StdHandleType.Char, null, false, true)]
    [InlineData(StdHandleType.Char, StdHandleType.Unknown, null, false, true)]
    [InlineData(StdHandleType.Null, StdHandleType.Null, null, false, false)]
    [InlineData(StdHandleType.Null, StdHandleType.Null, null, true, true)]
    [InlineData(StdHandleType.Null, StdHandleType.Char, null, true, true)]
    [InlineData(StdHandleType.Char, StdHandleType.Null, null, true, true)]
    [InlineData(StdHandleType.Null, StdHandleType.Char, null, false, false)]
    [InlineData(StdHandleType.Char, StdHandleType.Null, null, false, false)]
    public void ShouldShowBoxDependsOnHandlesOptOutAndConsole(StdHandleType output, StdHandleType error, string? optOut, bool hasConsole, bool expected)
    {
        Assert.Equal(expected, HostLog.ShouldShowBox(output, error, optOut, hasConsole));
    }

    // ReviewV12 C12-9: started from the desktop on Linux, the game ended without a word.
    [Theory]
    [InlineData(null, false, true, true)]
    [InlineData(null, true, true, false)]
    [InlineData(null, false, false, false)]
    [InlineData("1", false, true, false)]
    public void OutsideWindowsTheBoxNeedsADisplayAndNoTerminal(string? optOut, bool terminal, bool display, bool expected) =>
        Assert.Equal(expected, HostLog.ShouldShowBox(optOut, terminal, display));

    [Theory]
    [InlineData(StdHandleType.Unknown, false)]
    [InlineData(StdHandleType.Disk, true)]
    [InlineData(StdHandleType.Char, false)]
    [InlineData(StdHandleType.Pipe, true)]
    [InlineData(StdHandleType.Null, false)]
    public void HandleTakesTextAcceptsOnlyDiskAndPipe(StdHandleType type, bool expected)
    {
        // ReviewV5 #253 (D5-1): a NULL/Unknown handle means a console launch behind it -
        // attach; only a log file or a pipe takes the text without attaching.
        Assert.Equal(expected, HostLog.HandleTakesText(type));
    }

    [Fact]
    public async Task ConsoleAndHostLogWriteInParallelWithoutStalling()
    {
        // ReviewV3 №187: единый порядок блокировок — параллельные записи не виснут.
        var directory = Path.Combine(Path.GetTempPath(), "enclave-hostlog-" + Guid.NewGuid());
        try
        {
            HostLog.Begin(directory);
            var plain = Task.Run(() => { for (var i = 0; i < 10000; i++) { Console.WriteLine("console-" + i); } });
            var logged = Task.Run(() => { for (var i = 0; i < 10000; i++) { HostLog.WriteLine("hostlog-" + i); } });
            await Task.WhenAll(plain, logged).WaitAsync(TimeSpan.FromSeconds(60));
            HostLog.End();
            Assert.Contains("hostlog-9999", await File.ReadAllTextAsync(Directory.GetFiles(directory, "*.log").Single()));
        }
        finally { HostLog.End(); if (Directory.Exists(directory)) { Directory.Delete(directory, true); } }
    }

    [Fact]
    public void RotateKeepsTheTenNewestLogs()
    {
        var directory = Path.Combine(Path.GetTempPath(), "enclave-hostlog-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            for (var i = 0; i < 12; i++)
            {
                var path = Path.Combine(directory, $"reclave-20200101-000000-{i}.log");
                File.WriteAllText(path, "old");
                File.SetCreationTimeUtc(path, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i));
            }

            HostLog.Rotate(directory);
            Assert.Equal(10, Directory.GetFiles(directory, "reclave-*.log").Length);
            Assert.False(File.Exists(Path.Combine(directory, "reclave-20200101-000000-0.log")));
            Assert.False(File.Exists(Path.Combine(directory, "reclave-20200101-000000-1.log")));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void BoxTextShowsTheFirstLineAndTheLogPath()
    {
        var text = HostLog.BoxText("first\nsecond");
        Assert.StartsWith("first", text);
        Assert.DoesNotContain("second", text);
    }

    [Fact]
    public void SuppressedBoxNeverThrows()
    {
        var previous = Environment.GetEnvironmentVariable("RECLAVE_NO_MESSAGEBOX");
        Environment.SetEnvironmentVariable("RECLAVE_NO_MESSAGEBOX", "1");
        try { HostLog.ShowBox("boom"); }
        finally { Environment.SetEnvironmentVariable("RECLAVE_NO_MESSAGEBOX", previous); }
    }

    [Fact]
    public void FullBoxTextKeepsEveryLine()
    {
        // ReviewV4 #249 D4-5: a --help box shows the whole usage, not one line.
        var text = HostLog.FullBoxText("first\nsecond");
        Assert.Contains("first", text);
        Assert.Contains("second", text);
    }

    [Fact]
    public void ErrorBoxStaysAboveTheGame()
    {
        // ReviewV4 #249 D4-8: MB_ICONERROR | MB_SETFOREGROUND | MB_TOPMOST, so a fatal
        // box in fullscreen does not hide behind the game looking hung.
        Assert.Equal(0x10u | 0x10000u | 0x40000u, HostLog.MessageBoxFlags);
    }

    [Fact]
    public void WindowOwnerFallsBackToNoOwnerForNoWindow()
    {
        // ReviewV5 #254 (D5-2): without an SDL window there is no HWND to own the box;
        // the box still shows on top (MB_TOPMOST), owned by nothing.
        Assert.Equal(0, DisplayModes.WindowOwner(0));
    }

    [Fact]
    public void DeadLogFileNeverBreaksConsoleWrites()
    {
        // ReviewV4 #249 D4-7: a full disk kills the file mid-run — a closed stream stands
        // in for the failed one. Console output and cleanup must survive it.
        var directory = Path.Combine(Path.GetTempPath(), "enclave-hostlog-" + Guid.NewGuid());
        try
        {
            HostLog.Begin(directory);
            var file = Assert.IsType<StreamWriter>(typeof(HostLog)
                .GetField("_file", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null));
            file.BaseStream.Close();
            var mark = "deadlog-" + Guid.NewGuid();
            var write = Record.Exception(() => { Console.WriteLine(mark); Console.WriteLine(mark); });
            Assert.Null(write);
            Assert.Null(Record.Exception(HostLog.End));
        }
        finally { HostLog.End(); if (Directory.Exists(directory)) { Directory.Delete(directory, true); } }
    }
}
