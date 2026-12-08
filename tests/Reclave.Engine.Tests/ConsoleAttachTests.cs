using Reclave.Desktop;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(HostLogCollection.Name)]
public sealed class ConsoleAttachTests
{

    // ReviewV6 #272 (D6-2): the decision is a pure function of the handle-type pair -
    // a stream that sinks nothing (Unknown, Null) borrows the console even when the
    // other stream is redirected, and a chosen sink is kept across the attach.
    [Theory]
    [InlineData(StdHandleType.Null, StdHandleType.Null, false, true, true, true)]
    [InlineData(StdHandleType.Disk, StdHandleType.Null, false, true, true, true)]
    [InlineData(StdHandleType.Null, StdHandleType.Pipe, false, true, true, true)]
    [InlineData(StdHandleType.Disk, StdHandleType.Disk, false, false, true, true)]
    [InlineData(StdHandleType.Char, StdHandleType.Char, false, false, false, false)]
    [InlineData(StdHandleType.Char, StdHandleType.Char, true, false, false, false)]
    [InlineData(StdHandleType.Unknown, StdHandleType.Unknown, false, true, false, false)]
    [InlineData(StdHandleType.Disk, StdHandleType.Unknown, false, true, true, false)]
    [InlineData(StdHandleType.Unknown, StdHandleType.Pipe, false, true, false, true)]
    public void AttachPlanDependsOnBothHandleTypes(StdHandleType output, StdHandleType error, bool hasWindow,
        bool attach, bool keepOutput, bool keepError)
    {
        var plan = ConsoleAttach.Decide(output, error, hasWindow);
        Assert.Equal(attach, plan.Attach);
        Assert.Equal(keepOutput, plan.KeepOutput);
        Assert.Equal(keepError, plan.KeepError);
    }

    [Fact]
    public void CliBranchRestoresTheCodePageOnEveryExit()
    {
        // ReviewV6 #273 (D6-3): success, failure and exception all hand the borrowed
        // code page back - Ctrl+C goes through the CancelKeyPress handler Ensure
        // registers after the attach (ReviewV7 D7-3) to the same restore.
        var restores = 0;
        Assert.Equal(7, ConsoleAttach.RunCli(() => 7, () => restores++));
        Assert.Equal(1, restores);
        Assert.Throws<InvalidOperationException>(() =>
            ConsoleAttach.RunCli(() => throw new InvalidOperationException(), () => restores++));
        Assert.Equal(2, restores);
    }
    [Fact]
    public void EnsureWithAttachLeavesTheLogToTheGame()
    {
        // ReviewV6 #272 (D6-2) seam, ReviewV7 D7-5: after a (simulated) attach the CLI
        // text goes to the console writers only - the log opens with the game (#271),
        // and the dead Reattach tee no longer pretends otherwise.
        var directory = Path.Combine(Path.GetTempPath(), "enclave-hostlog-" + Guid.NewGuid());
        var originalOut = Console.Out;
        var originalError = Console.Error;
        var originalEncoding = Console.OutputEncoding;
        var mark = "ensure-" + Guid.NewGuid();
        try
        {
            HostLog.Begin(directory);
            var plan = ConsoleAttach.Decide(StdHandleType.Unknown, StdHandleType.Unknown, false);
            Assert.True(ConsoleAttach.Ensure(plan, false, static () => true));
            Console.WriteLine(mark);
            HostLog.End();
            Assert.DoesNotContain(mark, File.ReadAllText(Directory.GetFiles(directory, "*.log").Single()));
        }
        finally
        {
            HostLog.End();
            Console.SetOut(originalOut);
            Console.SetError(originalError);
            Console.OutputEncoding = originalEncoding;
            if (Directory.Exists(directory)) { Directory.Delete(directory, true); }
        }
    }

    [Fact]
    public void EnsureHandsTextToTheChosenSinkWhenAttachFails()
    {
        // Review V8 D8-1: a console-less parent (IDE, scheduler) - the attach fails.
        // A redirected stream must still get the text: false here silenced --help > o.txt,
        // because a redirection also rules the box out. Only with no sink at all is
        // the answer no, and then the box is the one channel left.
        var chosen = new List<ConsoleAttach.AttachPlan>();
        var diskOut = ConsoleAttach.Decide(StdHandleType.Disk, StdHandleType.Unknown, false);
        Assert.True(ConsoleAttach.Ensure(diskOut, static () => false, static () => { }, chosen.Add));
        var pipeError = ConsoleAttach.Decide(StdHandleType.Unknown, StdHandleType.Pipe, false);
        Assert.True(ConsoleAttach.Ensure(pipeError, static () => false, static () => { }, chosen.Add));
        Assert.Equal([diskOut, pipeError], chosen);

        chosen.Clear();
        var nothing = ConsoleAttach.Decide(StdHandleType.Unknown, StdHandleType.Unknown, false);
        Assert.False(ConsoleAttach.Ensure(nothing, static () => false, static () => { }, chosen.Add));
        Assert.Empty(chosen);
    }

    [Theory]
    [InlineData(StdHandleType.Disk, StdHandleType.Unknown, "out", "out")]
    [InlineData(StdHandleType.Unknown, StdHandleType.Disk, "error", "error")]
    [InlineData(StdHandleType.Pipe, StdHandleType.Null, "out", "error")]
    public void AStreamWithNoSinkSharesTheChosenOne(StdHandleType output, StdHandleType error, string outputSink, string errorSink)
    {
        // Review V8 D8-2: --bogus > o.txt writes its error to stderr, which has no
        // sink - it must land in the file the user chose, not nowhere. The chosen
        // stream keeps its own text, so the sinks are never crossed.
        var outStream = new MemoryStream();
        var errorStream = new MemoryStream();
        var plan = ConsoleAttach.Decide(output, error, false);
        var (toOutput, toError) = ConsoleAttach.ChosenSinks(plan, () => outStream, () => errorStream);
        Assert.Same(outputSink == "out" ? outStream : errorStream, toOutput);
        Assert.Same(errorSink == "out" ? outStream : errorStream, toError);
    }

    [Fact]
    public void AFailedAttachMovesTheWritersToTheSink()
    {
        // The default seam, not a recorder: Ensure itself must reach the writers.
        var originalOut = Console.Out;
        var originalError = Console.Error;
        var originalEncoding = Console.OutputEncoding;
        try
        {
            var plan = ConsoleAttach.Decide(StdHandleType.Disk, StdHandleType.Unknown, false);
            Assert.True(ConsoleAttach.Ensure(plan, static () => false, static () => { }));
            Assert.NotSame(originalOut, Console.Out);
            Assert.NotSame(originalError, Console.Error);
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
            Console.OutputEncoding = originalEncoding;
        }
    }

    [Fact]
    public void ASharedSinkTakesBothWritersInUtf8()
    {
        // Review V8 D8-3: the failed-attach path must reach the UTF-8 writers. Without
        // them --bogus 2> e.txt with no console landed in the ANSI page (CP1251).
        var originalOut = Console.Out;
        var originalError = Console.Error;
        var originalEncoding = Console.OutputEncoding;
        var path = Path.Combine(Path.GetTempPath(), "enclave-sink-" + Guid.NewGuid() + ".txt");
        try
        {
            using (var sink = File.Create(path))
            {
                var plan = ConsoleAttach.Decide(StdHandleType.Disk, StdHandleType.Unknown, false);
                var (output, error) = ConsoleAttach.ChosenSinks(plan, () => sink, () => Stream.Null);
                ConsoleAttach.UseUtf8Console(output, error);
                Console.WriteLine("справка");
                Console.Error.WriteLine("ошибка");
                Console.Out.Flush();
                Console.Error.Flush();
            }

            Assert.Equal("справка\nошибка\n", File.ReadAllText(path, new System.Text.UTF8Encoding(false)).ReplaceLineEndings("\n"));
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
            Console.OutputEncoding = originalEncoding;
            File.Delete(path);
        }
    }

    [Fact]
    public void EnsureRegistersCancelRestoreOnlyAfterSuccessfulAttach()
    {
        // ReviewV7 D7-3: the Ctrl+C restore is registered after the attach, never
        // before it and never on a failed attach.
        var order = new List<string>();
        var plan = ConsoleAttach.Decide(StdHandleType.Unknown, StdHandleType.Unknown, false);
        Assert.True(ConsoleAttach.Ensure(plan, () => { order.Add("attach"); return true; }, () => order.Add("register")));
        Assert.Equal(["attach", "register"], order);
        order.Clear();
        _ = ConsoleAttach.Ensure(plan, () => { order.Add("attach"); return false; }, () => order.Add("register"));
        Assert.Equal(["attach"], order);
    }

    // ReviewV6 #290 (#272 rest): the branches of Ensure() before any attach had no test -
    // a process with its own console only registers the Ctrl+C restore, chosen sinks
    // that need no attach get the UTF-8 writers, NULL handles borrow the console.
    [Theory]
    [InlineData(StdHandleType.Char, StdHandleType.Char, true, "register", true)]
    [InlineData(StdHandleType.Pipe, StdHandleType.Pipe, false, "utf8", true)]
    [InlineData(StdHandleType.Disk, StdHandleType.Char, false, "utf8", true)]
    [InlineData(StdHandleType.Char, StdHandleType.Char, false, "", true)]
    [InlineData(StdHandleType.Unknown, StdHandleType.Unknown, false, "attach", false)]
    public void EnsureActsOnThePlanBeforeAnyAttach(StdHandleType output, StdHandleType error, bool hasWindow, string expected, bool result)
    {
        // The attach fails and no sink was chosen in the one attach case, so no
        // writer of this test process is touched.
        var steps = new List<string>();
        var plan = ConsoleAttach.Decide(output, error, hasWindow);
        Assert.Equal(result, ConsoleAttach.Ensure(plan, hasWindow, () => { steps.Add("attach"); return false; },
            () => steps.Add("register"), () => steps.Add("utf8")));
        Assert.Equal(expected, string.Join(",", steps));
    }

    [Fact]
    public void EnsureWithItsOwnConsoleRegistersTheRealCancelRestore()
    {
        // ReviewV6 #290 (#273 rest): Ensure -> RegisterCancelRestore was checked only
        // by a live Ctrl+C; an empty registration in the default chain now fails here.
        var plan = ConsoleAttach.Decide(StdHandleType.Char, StdHandleType.Char, true);
        Assert.True(ConsoleAttach.Ensure(plan, true, static () => throw new InvalidOperationException("no attach with a console")));
        Assert.True(ConsoleAttach.CancelRestoreRegistered);
    }

    [Fact]
    public void CancelHandlerRestoresTheCodePage()
    {
        // ReviewV6 #290 (#273 rest): the handler Ctrl+C runs hands the code page back.
        var restores = 0;
        ConsoleAttach.CancelRestore(() => restores++)(null, null!);
        Assert.Equal(1, restores);
    }
}