using System.Reflection;
using System.Runtime.InteropServices;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.DataFiles;
using Reclave.Game.Server;
using Reclave.Server;

// The dedicated server (#25): reclave-server [options]; see DedicatedOptions.Usage.
DedicatedOptions options;
try
{
    options = DedicatedOptions.Parse(args);
}
catch (HelpRequestedException)
{
    Console.WriteLine(DedicatedOptions.Usage);
    return 0;
}
catch (ArgumentException e)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}

var version = typeof(DedicatedServer).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
Console.WriteLine($"Reclave dedicated server {version}");

var rejected = new List<string>();
var game = ServerInstall.Find(options.GameDirectory, rejected);
if (game is null)
{
    foreach (var line in rejected)
    {
        Console.Error.WriteLine("game data: rejected " + line);
    }

    Console.Error.WriteLine("No Enclave install found. Point to its folder (the one containing Sbz1): reclave-server --game <Enclave folder> or set RECLAVE_GAME.");
    return 1;
}

Console.WriteLine("game data: " + game);
var files = new ResourceManager(DataPath.Find(game, "Sbz1")!) { Log = Console.WriteLine };
if (files.GetWorld(options.World) is null)
{
    Console.Error.WriteLine($"No world '{options.World}' under {Path.Combine(game, "Sbz1", "Worlds")}.");
    return 1;
}

var classes = new ServerClassRegistry();
GameServerClasses.Register(classes);
var world = new ServerWorld(classes, files) { Log = Console.WriteLine };
DedicatedServer server;
try
{
    server = new DedicatedServer(world, DedicatedServer.NetworkOptions(options), options.Host, Console.WriteLine);
}
catch (Exception e) when (e is System.Net.Sockets.SocketException or InvalidOperationException)
{
    // A busy port: LiteNetLib logs the bind failure itself.
    Console.Error.WriteLine($"Cannot listen on UDP {options.Host}: {e.Message} Is another server on that port? Use --host <port>.");
    return 1;
}

using (server)
{
    Console.WriteLine($"'{options.ServerName}'; rcon {(options.RconPassword is null ? "off" : "on")}; cheats for players {(options.CheatsRemote ? "on" : "off")}.");

    // Ctrl+C and Ctrl+Break quit through the server's own thread; a closing console window or a
    // system shutdown gives only seconds, so those wait for the goodbyes before they let it go.
    using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Quit);
    using var breakKey = PosixSignalRegistration.Create(PosixSignal.SIGQUIT, Quit);
    using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, QuitAndWait);
    using var hangUp = PosixSignalRegistration.Create(PosixSignal.SIGHUP, QuitAndWait);

    // The console: a line a command. Without a console (stdin closed or empty) the reader just ends.
    var console = new Thread(() =>
    {
        try
        {
            while (Console.In.ReadLine() is { } line)
            {
                server.Post(line);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
        }
    })
    { IsBackground = true, Name = "Console" };
    console.Start();

    try
    {
        server.Start(options.World);
        server.Run();
    }
    catch (Exception e)
    {
        // A broken world, a failure inside a tick: the players still hear that the host quit.
        Console.Error.WriteLine(e);
        server.Shutdown();
        return 1;
    }

    return 0;

    void Quit(PosixSignalContext context)
    {
        context.Cancel = true;
        server.Post("quit");
    }

    void QuitAndWait(PosixSignalContext context)
    {
        Quit(context);
        server.WaitStopped(TimeSpan.FromSeconds(4));
    }
}
