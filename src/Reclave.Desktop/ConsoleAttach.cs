using System.Runtime.InteropServices;

namespace Reclave.Desktop;

/// <summary>A WinExe starts without a console: when a CLI outcome is certain, attach the
/// parent console, so --help, --find and parse errors land where the exe was started
/// from. The log opens only with the game (ReviewV6 #271), never for a CLI branch.</summary>
internal static partial class ConsoleAttach
{

    /// <summary>What Ensure must do for a pair of standard handles: borrow the parent
    /// console when a stream has no sink of its own, and keep the sinks the user chose.</summary>
    internal readonly record struct AttachPlan(bool Attach, bool KeepOutput, bool KeepError);

    /// <summary>The attach decision for a pair of handle types. Pure. ReviewV6 #272 (D6-2):
    /// a stream with no handle (Unknown) or the NUL device (Null) sinks nothing, so the
    /// console is borrowed when either stream is one of those - mixed redirection used to
    /// lose the other stream's text entirely. A file, a pipe or NUL the user asked for is
    /// a chosen sink: the attach must not steal it, its handle is restored afterwards.</summary>
    internal static AttachPlan Decide(StdHandleType output, StdHandleType error, bool hasWindow) => new(
        !hasWindow && (output is StdHandleType.Unknown or StdHandleType.Null || error is StdHandleType.Unknown or StdHandleType.Null),
        output is StdHandleType.Disk or StdHandleType.Pipe or StdHandleType.Null,
        error is StdHandleType.Disk or StdHandleType.Pipe or StdHandleType.Null);

    /// <summary>True when the console (or a redirection) can take text; false when there is no console at all and the caller should show a box.</summary>
    /// <remarks>Only the OS reads live here; every decision is in the overloads below,
    /// which the tests drive (ReviewV6 #290: this overload used to hold the branches
    /// and no test ran it). DesktopCliTests run it for real through reclave.exe.</remarks>
    internal static bool Ensure() =>
        !OperatingSystem.IsWindows()
        || Ensure(Decide(HostLog.StandardHandleType(StdOutputHandle), HostLog.StandardHandleType(StdErrorHandle), HasWindow()), HasWindow(),
            static () => AttachConsole(AttachParentProcess));

    // The seam tests drive: the attach attempt is the only OS call they replace.
    internal static bool Ensure(AttachPlan plan, bool hasWindow, Func<bool> attach) =>
        Ensure(plan, hasWindow, attach, RegisterCancelRestore, UseUtf8Console);

    /// <summary>What happens before any attach: a process that already has a console only
    /// registers the Ctrl+C restore; chosen sinks that need no attach get the UTF-8 writers.</summary>
    internal static bool Ensure(AttachPlan plan, bool hasWindow, Func<bool> attach, Action registerCancel, Action useUtf8)
    {
        if (!plan.Attach && hasWindow) { registerCancel(); return true; }
        // ReviewV6 #290 (#272 rest): no attach is needed, but a chosen sink is a
        // file - the writers must speak UTF-8 to it, as the attach path makes
        // them, not the parent console's ANSI page (a redirected --bogus used
        // to land in CP1251 while redirected --help landed in UTF-8).
        if (!plan.Attach && (plan.KeepOutput || plan.KeepError)) { useUtf8(); return true; }
        return Ensure(plan, attach, registerCancel);
    }

    internal static bool Ensure(AttachPlan plan, Func<bool> attach, Action registerCancel) =>
        Ensure(plan, attach, registerCancel, UseChosenSinks);

    internal static bool Ensure(AttachPlan plan, Func<bool> attach, Action registerCancel, Action<AttachPlan> useSinks)
    {
        if (!plan.Attach) { return true; }
        var output = plan.KeepOutput && OperatingSystem.IsWindows() ? GetStdHandle(StdOutputHandle) : 0;
        var error = plan.KeepError && OperatingSystem.IsWindows() ? GetStdHandle(StdErrorHandle) : 0;
        // Review V8 D8-1..D8-3: a failed attach (a parent with no console: IDE, scheduler)
        // leaves a stream with no sink. Its text joins the sink the user did choose, in
        // UTF-8 like the rest: the caller cannot answer with a box, which a redirection
        // rules out (ReviewV3 No.191), and false would lose the text on either stream.
        if (!attach())
        {
            if (!plan.KeepOutput && !plan.KeepError) { return false; }
            useSinks(plan);
            return true;
        }

        // ReviewV7 D7-3: Ctrl+C hands the code page back only when the handler is
        // registered after the attach - Program used to subscribe before it and the
        // handler never ran, leaving the parent console in UTF-8.
        registerCancel();
        if (plan.KeepOutput && OperatingSystem.IsWindows()) { SetStdHandle(StdOutputHandle, output); }
        if (plan.KeepError && OperatingSystem.IsWindows()) { SetStdHandle(StdErrorHandle, error); }
        _priorOutputCodePage = OperatingSystem.IsWindows() ? GetConsoleOutputCP() : 0;
        UseUtf8Console();
        return true;
    }

    // Both console writers in UTF-8: borrowed consoles and redirected files alike.
    private static void UseUtf8Console() => UseUtf8Console(Console.OpenStandardOutput(), Console.OpenStandardError());

    internal static void UseUtf8Console(Stream output, Stream error)
    {
        var encoding = new System.Text.UTF8Encoding(false);
        Console.OutputEncoding = encoding;
        Console.SetOut(new StreamWriter(output, encoding) { AutoFlush = true });
        Console.SetError(new StreamWriter(error, encoding) { AutoFlush = true });
    }

    private static void UseChosenSinks(AttachPlan plan)
    {
        var (output, error) = ChosenSinks(plan, Console.OpenStandardOutput, Console.OpenStandardError);
        UseUtf8Console(output, error);
    }

    /// <summary>Which stream takes each writer's text after a failed attach: a stream
    /// the user redirected keeps its own, the other one shares it.</summary>
    internal static (Stream Output, Stream Error) ChosenSinks(AttachPlan plan, Func<Stream> output, Func<Stream> error) => (
        plan.KeepOutput ? output() : error(),
        plan.KeepError ? error() : output());

    /// <summary>Runs one CLI branch and restores the borrowed code page on every exit
    /// path - return, exception or a dying search (ReviewV6 #273, D6-3). The restore is
    /// a parameter so tests can watch it happen.</summary>
    internal static int RunCli(Func<int> branch, Action restore)
    {
        try { return branch(); }
        finally { restore(); }
    }

    private static bool _cancelRegistered;

    // Once per process: Ensure calls this after a successful attach, or at once when
    // the process already owns a console.
    internal static void RegisterCancelRestore()
    {
        if (_cancelRegistered) { return; }
        _cancelRegistered = true;
        Console.CancelKeyPress += CancelRestore(RestoreCodePage);
    }

    /// <summary>Whether the Ctrl+C restore is subscribed in this process (ReviewV6 #290, #273 rest).</summary>
    internal static bool CancelRestoreRegistered => _cancelRegistered;

    /// <summary>The Ctrl+C handler: hands the code page back and lets the process die as usual.</summary>
    internal static ConsoleCancelEventHandler CancelRestore(Action restore) => (_, _) => restore();

    private static uint _priorOutputCodePage;

    /// <summary>ReviewV4 #241: a CLI run that borrowed the parent console hands its code
    /// page back before exiting - the shell keeps the page it had.</summary>
    internal static void RestoreCodePage()
    {
        if (OperatingSystem.IsWindows() && _priorOutputCodePage != 0)
        {
            SetConsoleOutputCP(_priorOutputCodePage);
            _priorOutputCodePage = 0;
        }
    }

    /// <summary>Whether the process has a console window of its own or an attached one.</summary>
    internal static bool HasWindow() => OperatingSystem.IsWindows() && GetConsoleWindow() != 0;

    private const int AttachParentProcess = -1;
    private const int StdOutputHandle = -11;
    private const int StdErrorHandle = -12;

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetStdHandle(int handle, nint value);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetConsoleWindow();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetConsoleOutputCP();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleOutputCP(uint codePage);
}
