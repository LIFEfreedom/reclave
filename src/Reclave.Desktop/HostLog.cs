using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;

namespace Reclave.Desktop;

/// <summary>What GetFileType saw on a standard handle: only a log file or a pipe takes the text instead of the box;
/// a NUL device is CHAR with no console behind it - silent with no console, still a box with one.</summary>
public enum StdHandleType
{
    Unknown = 0,
    Disk = 1,
    Char = 2,
    Pipe = 3,
    Null = 4,
}

/// <summary>Fatal errors of the windowless host: a log file duplicating the console, and a message box.</summary>
internal static partial class HostLog
{
    /// <summary>Full path of this run's log, empty when logging stays on the console only.</summary>
    internal static string LogPath { get; private set; } = "";

    private static readonly object Gate = new();
    private static StreamWriter? _file;
    private static TextWriter? _consoleOut;
    private static TextWriter? _consoleError;

    /// <summary>Opens this run's log in the directory and duplicates the console into it.</summary>
    internal static void Begin(string directory)
    {
        try
        {
            System.IO.Directory.CreateDirectory(directory);
            Rotate(directory);
            var stamp = DateTime.Now;
            for (var attempt = 0; attempt < 100; attempt++)
            {
                var name = attempt == 0
                    ? $"reclave-{stamp:yyyyMMdd-HHmmss}.log"
                    : $"reclave-{stamp:yyyyMMdd-HHmmss}-{attempt}.log";
                var path = Path.Combine(directory, name);
                try
                {
                    _file = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
                    LogPath = path;
                    break;
                }
                catch (IOException) when (attempt < 99)
                {
                }
            }

            if (_file is null) { return; }
            _consoleOut = Console.Out;
            _consoleError = Console.Error;
            // Each console stream keeps its own tee: error text must stay on stderr,
            // only duplicated into the file (stage59-play.ps1 keeps game.err.log apart).
            Console.SetOut(new TeeWriter(_consoleOut, _file));
            Console.SetError(new TeeWriter(_consoleError, _file));
            WriteLine($"reclave {stamp:yyyy-MM-dd HH:mm:ss}: {Environment.ProcessPath ?? "reclave"}");
            WriteLine($"log: {LogPath}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _file = null;
            LogPath = "";
        }
    }

    /// <summary>Closes this run's log and gives the console back; tests use it to clean up.</summary>
    internal static void End()
    {
        lock (Gate)
        {
            try { _file?.Flush(); _file?.Dispose(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
            { /* The log is already dead; cleanup must not throw. */ }
            finally { _file = null; }
            if (_consoleOut is not null) { Console.SetOut(_consoleOut); _consoleOut = null; }
            if (_consoleError is not null) { Console.SetError(_consoleError); _consoleError = null; }
            LogPath = "";
        }
    }

    /// <summary>Keeps the ten newest logs; a broken directory never stops the startup.</summary>
    internal static void Rotate(string directory)
    {
        foreach (var old in new DirectoryInfo(directory).GetFiles("reclave-*.log").OrderByDescending(file => file.CreationTimeUtc).Skip(10))
        {
            try { old.Delete(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    // No Gate here: the tee already locks it, and the console's own lock comes first —
    // taking Gate before the console would invert the order plain Console.WriteLine
    // takes and can deadlock a crash handler against a game thread mid-line.
    internal static void WriteLine(string? message) => Console.WriteLine(message);

    /// <summary>Fatal text: stderr, so the session err log gets it; the file tee duplicates it.
    /// Same locking as WriteLine above.</summary>
    internal static void WriteErrorLine(string? message) => Console.Error.WriteLine(message);

    /// <summary>A fatal startup error: the full message goes to the log, the first line into a message box.</summary>
    internal static void ShowBox(string message, nint owner = 0)
    {
        // ReviewV3 №191: автоматизация не ждёт клика — при перенаправлении выводов в файл или канал окна нет.
        if (ShouldShowBox()) { Box(owner, BoxText(message)); }
    }

    /// <summary>The full text (a --help box) instead of the first line, same rules.</summary>
    internal static void ShowFullBox(string message, nint owner = 0)
    {
        if (ShouldShowBox()) { Box(owner, FullBoxText(message)); }
    }

    private static void Box(nint owner, string text)
    {
        if (OperatingSystem.IsWindows()) { MessageBox(owner, text, "Reclave", MessageBoxFlags); return; }
        // SDL's own window needs neither its initialization nor a window of the game.
        try { _ = ShowSimpleMessageBox(MbIconError, "Reclave", text, 0); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { }
    }

    /// <summary>Whether a fatal error may pop a message box: on Windows with no opt-out, no log
    /// file or pipe taking the text, and a console behind the process — or no console at all
    /// (a GUI launch leaves NULL handles behind, which read as redirected). Elsewhere see the
    /// overload without handles.</summary>
    internal static bool ShouldShowBox()
    {
        var optOut = Environment.GetEnvironmentVariable("RECLAVE_NO_MESSAGEBOX");
        return OperatingSystem.IsWindows()
            ? ShouldShowBox(HandleType(StdOutputHandle), HandleType(StdErrorHandle), optOut, ConsoleAttach.HasWindow())
            : ShouldShowBox(optOut, terminal: !Console.IsInputRedirected || !Console.IsOutputRedirected || !Console.IsErrorRedirected,
                display: OperatingSystem.IsMacOS() || Set("DISPLAY") || Set("WAYLAND_DISPLAY"));

        static bool Set(string variable) => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(variable));
    }

    /// <summary>The rule outside Windows (ReviewV12 C12-9): a desktop launcher sends the output to the
    /// session's log, a file or a pipe alike, so the box goes by the terminal - any of the three streams
    /// on one means somebody reads the text there - and by a display to show it on.</summary>
    internal static bool ShouldShowBox(string? noMessageBox, bool terminal, bool display) => noMessageBox != "1" && !terminal && display;

    /// <summary>Whether a fatal error may pop a message box: the opt-out and a log file, a pipe
    /// or NUL with no console behind the process never pop one. With a console behind the
    /// process the box joins the text there; with no console at all (Unknown handles) the
    /// box is the only thing the user sees.</summary>
    internal static bool ShouldShowBox(StdHandleType output, StdHandleType error, string? noMessageBox, bool hasConsole) =>
        noMessageBox != "1"
        && output is not (StdHandleType.Disk or StdHandleType.Pipe)
        && error is not (StdHandleType.Disk or StdHandleType.Pipe)
        && (output is not StdHandleType.Null || hasConsole)
        && (error is not StdHandleType.Null || hasConsole)
        && (hasConsole || output == StdHandleType.Unknown || error == StdHandleType.Unknown);

    /// <summary>Whether a standard handle already takes text: only a log file or a pipe
    /// does. A NULL handle (a GUI launch) reads as redirected to .NET but is neither -
    /// the parent console behind it is the text sink, reached by attaching. NUL keeps no
    /// text either, so it never counts here; the box rule above still stays silent for it
    /// with no console behind the process.</summary>
    internal static bool HandleTakesText(StdHandleType type) => type is StdHandleType.Disk or StdHandleType.Pipe;

    internal static bool StandardHandleTakesText(int handle) => HandleTakesText(HandleType(handle));

    internal static StdHandleType StandardHandleType(int handle) => HandleType(handle);

    internal static StdHandleType TypeOfHandle(nint handle) => ClassifyHandle(handle);

    private static StdHandleType HandleType(int handle) => ClassifyHandle(GetStdHandle(handle));

    private static StdHandleType ClassifyHandle(nint std)
    {
        // ReviewV5 #263 (D5-5): NUL is CHAR with no console behind it - GetConsoleMode
        // tells it apart from the real console. Unreachable off Windows: there every
        // handle stays what GetFileType said, as before.
        var fileType = GetFileType(std);
        if (fileType == 2 && OperatingSystem.IsWindows() && !GetConsoleMode(std, out _)) { return StdHandleType.Null; }
        return fileType switch
        {
            1 => StdHandleType.Disk,
            2 => StdHandleType.Char,
            3 => StdHandleType.Pipe,
            _ => StdHandleType.Unknown,
        };
    }

    /// <summary>The box shows the first line and where the full message went.</summary>
    internal static string BoxText(string message)
    {
        var head = message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? message;
        return WithLogPath(head);
    }

    /// <summary>The whole message for a box, with the log path when the log took it.</summary>
    internal static string FullBoxText(string message) => WithLogPath(message);

    private static string WithLogPath(string text) =>
        LogPath.Length > 0 ? text + "\n\nЖурнал: " + LogPath : text;

    // ReviewV4 #249 D4-8: a fatal box must come above a fullscreen game window,
    // which owns no console to flash — error icon, foreground, topmost.
    private const uint MbIconError = 0x10;
    private const uint MbSetForeground = 0x10000;
    private const uint MbTopmost = 0x40000;
    internal const uint MessageBoxFlags = MbIconError | MbSetForeground | MbTopmost;

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBox(nint window, string text, string caption, uint type);

    // SDL_MESSAGEBOX_ERROR has the same value as MB_ICONERROR.
    [LibraryImport("SDL2", EntryPoint = "SDL_ShowSimpleMessageBox", StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static partial int ShowSimpleMessageBox(uint flags, string title, string message, nint window);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint GetFileType(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint handle, out uint mode);

    private const int StdOutputHandle = -11;
    private const int StdErrorHandle = -12;

    private sealed class TeeWriter(TextWriter console, StreamWriter file) : TextWriter
    {
        public override Encoding Encoding => console.Encoding;

        // ReviewV4 #249 D4-7: a file failure (a full disk) must not break console
        // output — the file goes silent, the console keeps working.
        private bool _fileDead;

        public override void Write(char value)
        {
            lock (Gate) { console.Write(value); WriteFile(file => file.Write(value)); }
        }

        public override void Write(string? value)
        {
            lock (Gate) { console.Write(value); WriteFile(file => file.Write(value)); }
        }

        public override void WriteLine(string? value)
        {
            lock (Gate) { console.WriteLine(value); WriteFile(file => file.WriteLine(value)); }
        }

        public override void Flush()
        {
            lock (Gate) { console.Flush(); WriteFile(static file => file.Flush()); }
        }

        private void WriteFile(Action<StreamWriter> write)
        {
            if (_fileDead) { return; }
            try { write(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
            { _fileDead = true; }
        }

        [SuppressMessage("Microsoft.Design", "CA1063:ImplementIDisposableCorrectly", Justification = "The console and the log outlive the game; neither is owned here.")]
        protected override void Dispose(bool disposing) { }
    }
}
