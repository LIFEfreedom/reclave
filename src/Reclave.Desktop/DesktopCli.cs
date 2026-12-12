using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Reclave.Protocol;
using Reclave.Transport.LiteNetLib;

namespace Reclave.Desktop;

/// <summary>Which arguments end in a console answer (--help, --find, a parse error) and
/// which start the game, and the one place the parent console is borrowed. ReviewV6 #286
/// (#241 rest): this used to be top-level code in Program.cs, where a test could not see
/// an attach slipped in for every launch; Program now only calls <see cref="TryAnswer"/>,
/// and the tests drive it through <see cref="IHost"/> - a game launch never attaches,
/// each CLI answer attaches exactly once.</summary>
internal static class DesktopCli
{
    /// <summary>The OS side of a CLI answer: the attach, the writers and the boxes.</summary>
    internal interface IHost
    {
        /// <summary>Borrows the parent console (<see cref="ConsoleAttach.Ensure()"/>); false when nothing can take text.</summary>
        bool Attach();

        /// <summary>Hands the borrowed code page back.</summary>
        void RestoreCodePage();

        /// <summary>Writes the usage to stdout; the exit code.</summary>
        int PrintUsage();

        /// <summary>The usage in a box, for a launch with no console at all.</summary>
        void ShowUsageBox();

        /// <summary>The LAN search; the exit code.</summary>
        int Find(double seconds);

        /// <summary>A parse error to stderr.</summary>
        void WriteError(string message);

        /// <summary>A parse error in a box.</summary>
        void ShowBox(string message);
    }

    /// <summary>True when the arguments end in a console answer, with its exit code;
    /// false with the parsed options when the game starts - the console stays untouched then.</summary>
    internal static bool TryAnswer(string[] args, IHost host, out int exitCode, [NotNullWhen(false)] out DesktopOptions? options)
    {
        try
        {
            options = DesktopOptions.Parse(args);
        }
        catch (HelpRequestedException)
        {
            options = null;
            // ReviewV3 I-10: без консоли GUI-процесс молчит — тогда окно вместо консоли.
            // ReviewV4 #241: the console is borrowed only now that a CLI outcome is certain.
            if (!host.Attach()) { host.ShowUsageBox(); exitCode = 0; return true; }
            exitCode = ConsoleAttach.RunCli(host.PrintUsage, host.RestoreCodePage);
            return true;
        }
        catch (Exception e) when (e is ArgumentException or FormatException)
        {
            options = null;
            // ReviewV6 #286 (D6-9): with a console taking the text a modal box only blocks
            // scripts - it stays for the console-less launch, where it is the only channel.
            var attached = host.Attach();
            exitCode = ConsoleAttach.RunCli(() =>
            {
                host.WriteError(e.Message);
                if (!attached) { host.ShowBox(e.Message); }
                return 2;
            }, host.RestoreCodePage);
            return true;
        }

        if (options.Find is { } seconds)
        {
            host.Attach();
            exitCode = ConsoleAttach.RunCli(() => host.Find(seconds), host.RestoreCodePage);
            options = null;
            return true;
        }

        exitCode = 0;
        return false;
    }

    /// <summary>The real console, writers and boxes.</summary>
    internal sealed class ConsoleHost : IHost
    {
        public bool Attach() => ConsoleAttach.Ensure();

        public void RestoreCodePage() => ConsoleAttach.RestoreCodePage();

        public int PrintUsage()
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            Console.WriteLine(DesktopOptions.Usage);
            return 0;
        }

        public void ShowUsageBox() => HostLog.ShowFullBox(DesktopOptions.Usage);

        public int Find(double seconds)
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            return Search(seconds);
        }

        public void WriteError(string message) => HostLog.WriteErrorLine(message);

        public void ShowBox(string message) => HostLog.ShowBox(message);
    }

    // The LAN search (the window «Multiplayer» has its own): a broadcast to the game's port, the answers for
    // a while, one line a server.
    private static int Search(double seconds)
    {
        using var search = new LanDiscovery();
        search.Broadcast(ServerInfo.Request());
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < seconds)
        {
            Thread.Sleep(20);
            search.Poll();
        }

        Report(search.Answers, DesktopGame.Schema, Console.Out);
        return 0;
    }

    // One line a server; a broken answer is named, but it is no game found (review V9, muse-9).
    internal static int Report(IEnumerable<(System.Net.IPEndPoint From, byte[] Answer)> answers, ulong ownSchema, TextWriter output)
    {
        var found = 0;
        foreach (var (from, answer) in answers.DistinctBy(item => item.From.ToString()))
        {
            if (!ServerInfo.TryReadSchema(answer, out var schema))
            {
                continue;
            }

            if (schema != ownSchema)
            {
                found++;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{from,-24} another version of the game (schema {schema:X16})"));
                continue;
            }

            try
            {
                var info = ServerInfo.Read(answer);
                found++;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{from,-24} {info.Name} - {info.GameType} - {info.World} - {info.Clients}/{info.MaxClients} players"));
            }
            catch (ProtocolException e)
            {
                output.WriteLine($"{from,-24} a broken answer: {e.Message}");
            }
        }

        output.WriteLine(found == 0 ? "No games found." : $"{found} found.");
        return found;
    }
}
