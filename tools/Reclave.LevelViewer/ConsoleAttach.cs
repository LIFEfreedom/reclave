using System.Runtime.InteropServices;

namespace Reclave.LevelViewer;

/// <summary>A WinExe starts without a console: attach the parent one before any Console use, so --help and parse errors land where the exe was started from.</summary>
internal static partial class ConsoleAttach
{
    // ReviewV6 #286 (#241 rest): the same attach rule as the game's ConsoleAttach -
    // the copies had diverged (this one attached whenever no handle was a file or
    // pipe, stole NUL, and lost the stream that had no sink). Kept in step by hand:
    // a stream that sinks nothing (Unknown, Null) borrows the parent console, a
    // chosen sink (Disk, Pipe, Null) is restored after the attach, and after a
    // failed attach a stream with no sink shares the chosen one, in UTF-8.
    internal enum HandleKind { Unknown, Disk, Char, Pipe, Null }

    internal readonly record struct AttachPlan(bool Attach, bool KeepOutput, bool KeepError);

    internal static AttachPlan Decide(HandleKind output, HandleKind error, bool hasWindow) => new(
        !hasWindow && (output is HandleKind.Unknown or HandleKind.Null || error is HandleKind.Unknown or HandleKind.Null),
        output is HandleKind.Disk or HandleKind.Pipe or HandleKind.Null,
        error is HandleKind.Disk or HandleKind.Pipe or HandleKind.Null);

    internal static HandleKind Classify(nint handle)
    {
        var fileType = GetFileType(handle);
        if (fileType == 2 && !GetConsoleMode(handle, out _)) { return HandleKind.Null; }
        return fileType switch
        {
            1 => HandleKind.Disk,
            2 => HandleKind.Char,
            3 => HandleKind.Pipe,
            _ => HandleKind.Unknown,
        };
    }

    /// <summary>True when the console (or a redirection) can take text; false when there is no console at all and the caller should show a box.</summary>
    internal static bool Ensure()
    {
        if (!OperatingSystem.IsWindows()) { return true; }
        var plan = Decide(Classify(GetStdHandle(-11)), Classify(GetStdHandle(-12)), GetConsoleWindow() != 0);
        if (!plan.Attach)
        {
            if (GetConsoleWindow() == 0 && (plan.KeepOutput || plan.KeepError)) { UseUtf8Writers(plan); }
            return true;
        }

        var output = plan.KeepOutput ? GetStdHandle(-11) : 0;
        var error = plan.KeepError ? GetStdHandle(-12) : 0;
        if (!AttachConsole(AttachParentProcess))
        {
            if (!plan.KeepOutput && !plan.KeepError) { return false; }
            UseUtf8Writers(plan);
            return true;
        }

        if (plan.KeepOutput) { SetStdHandle(-11, output); }
        if (plan.KeepError) { SetStdHandle(-12, error); }
        _priorOutputCodePage = GetConsoleOutputCP();
        UseUtf8Writers(new AttachPlan(true, true, true));
        return true;
    }

    // Both writers in UTF-8; a stream the plan keeps nothing for shares the chosen one.
    private static void UseUtf8Writers(AttachPlan plan)
    {
        var encoding = new System.Text.UTF8Encoding(false);
        Console.OutputEncoding = encoding;
        var output = plan.KeepOutput ? Console.OpenStandardOutput() : Console.OpenStandardError();
        var error = plan.KeepError ? Console.OpenStandardError() : Console.OpenStandardOutput();
        Console.SetOut(new StreamWriter(output, encoding) { AutoFlush = true });
        Console.SetError(new StreamWriter(error, encoding) { AutoFlush = true });
    }

    private static uint _priorOutputCodePage;

    /// <summary>Hands the parent console its code page back (mirrors the game).</summary>
    internal static void RestoreCodePage()
    {
        if (_priorOutputCodePage != 0) { SetConsoleOutputCP(_priorOutputCodePage); _priorOutputCodePage = 0; }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetConsoleOutputCP")]
    private static partial uint GetConsoleOutputCP();

    [LibraryImport("kernel32.dll", EntryPoint = "SetConsoleOutputCP", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleOutputCP(uint codePage);

    /// <summary>The usage text itself goes into the box; there is no HostLog here.</summary>
    internal static void ShowBox(string text)
    {
        if (!OperatingSystem.IsWindows()) { return; }
        if (Environment.GetEnvironmentVariable("RECLAVE_NO_MESSAGEBOX") == "1") { return; }
        MessageBox(0, text, "LevelViewer", 0x40);
    }

    private const int AttachParentProcess = -1;

    [LibraryImport("kernel32.dll")]
    private static partial nint GetConsoleWindow();

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint GetFileType(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetStdHandle(int handle, nint value);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint handle, out uint mode);

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBox(nint window, string text, string caption, uint type);
}
