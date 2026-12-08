using System.Diagnostics.CodeAnalysis;

namespace Reclave.LevelViewer;

/// <summary>What the viewer's arguments end in: a console answer (--help, a parse error, a
/// missing install or world) or the window, and the one place the parent console is
/// borrowed. ReviewV6 #286 (#241 rest), as the game's DesktopCli: this used to be
/// top-level code in Program.cs, where an attach for every launch went unseen; the tests
/// drive it through <see cref="IHost"/> - opening the window never attaches, each console
/// answer attaches exactly once.</summary>
internal static class ViewerCli
{
    /// <summary>The OS side of a console answer: the attach, the writers and the box.</summary>
    internal interface IHost
    {
        /// <summary>Borrows the parent console (<see cref="ConsoleAttach.Ensure"/>); false when nothing can take text.</summary>
        bool Attach();

        /// <summary>Hands the borrowed code page back.</summary>
        void RestoreCodePage();

        /// <summary>A line to stdout.</summary>
        void WriteLine(string text);

        /// <summary>A line to stderr.</summary>
        void WriteError(string text);

        /// <summary>The text in a box, for a launch with no console at all.</summary>
        void ShowBox(string text);
    }

    /// <summary>What the window opens with: the options aimed at the start world, and the levels to cycle through.</summary>
    internal sealed record Launch(ViewerOptions Options, IReadOnlyList<string> Worlds);

    /// <summary>True when the arguments end in a console answer, with its exit code; false
    /// with the launch when the window opens - the console stays untouched then.</summary>
    internal static bool TryAnswer(string[] args, IHost host, out int exitCode, [NotNullWhen(false)] out Launch? launch)
    {
        launch = null;
        ViewerOptions options;
        try
        {
            options = ViewerOptions.Parse(args);
        }
        catch (HelpRequestedException)
        {
            // ReviewV3 I-10: без консоли GUI-процесс молчит — тогда окно вместо консоли.
            // ReviewV6 #286 (#241 rest): the console is borrowed only now that a CLI outcome
            // is certain, and the code page is handed back - as the game does (the copies
            // had diverged: this one attached at startup and never restored).
            if (!host.Attach()) { host.ShowBox(ViewerOptions.Usage); exitCode = 0; return true; }
            host.WriteLine(ViewerOptions.Usage);
            host.RestoreCodePage();
            exitCode = 0;
            return true;
        }
        catch (Exception e) when (e is ArgumentException or FormatException)
        {
            var attached = host.Attach();
            if (!attached) { host.ShowBox(e.Message); }
            host.WriteError(e.Message);
            host.RestoreCodePage();
            exitCode = 2;
            return true;
        }

        // The viewer runs only on an original install: everything it shows is read from there.
        var worldsDirectory = Path.Combine(options.GameDirectory, "Sbz1", "Worlds");
        if (!File.Exists(Path.Combine(options.GameDirectory, "Sbz1", "CompiledTextures.xtc")) || !Directory.Exists(worldsDirectory))
        {
            exitCode = Fail(host, $"No Enclave install at '{options.GameDirectory}' (expected Sbz1\\CompiledTextures.xtc and Sbz1\\Worlds). Use --game.");
            return true;
        }

        var start = File.Exists(options.World)
            ? Path.GetFullPath(options.World)
            : Directory.EnumerateFiles(worldsDirectory, "*.xw", SearchOption.AllDirectories)
                .Order(StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(path => string.Equals(Path.GetFileNameWithoutExtension(path), options.World, StringComparison.OrdinalIgnoreCase));
        if (start is null)
        {
            exitCode = Fail(host, $"No world '{options.World}' under {worldsDirectory}.");
            return true;
        }

        // Явно открытый ресурс не добавляется в список уровней для переключения.
        var worlds = Directory.EnumerateFiles(worldsDirectory, "*.xw", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        launch = new Launch(options.WithWorld(start), worlds);
        exitCode = 0;
        return false;
    }

    // ReviewV7 D7-6: a failure before the window opens still has to reach the user -
    // the borrowed console when there is one, the box when there is not (mirrors the game).
    private static int Fail(IHost host, string message)
    {
        if (host.Attach()) { host.WriteError(message); }
        else { host.ShowBox(message); }
        host.RestoreCodePage();
        return 1;
    }

    /// <summary>The real console, writers and box.</summary>
    internal sealed class ConsoleHost : IHost
    {
        public bool Attach() => ConsoleAttach.Ensure();

        public void RestoreCodePage() => ConsoleAttach.RestoreCodePage();

        public void WriteLine(string text) => Console.WriteLine(text);

        public void WriteError(string text) => Console.Error.WriteLine(text);

        public void ShowBox(string text) => ConsoleAttach.ShowBox(text);
    }
}
