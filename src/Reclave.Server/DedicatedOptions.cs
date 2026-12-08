using System.Globalization;
using System.Net;
using Reclave.Transport.LiteNetLib;

namespace Reclave.Server;

/// <summary>Thrown when --help or -h asks for usage instead of a server.</summary>
internal sealed class HelpRequestedException : Exception;

/// <summary>The dedicated server's command line (#25); see <see cref="Usage"/>.</summary>
internal sealed class DedicatedOptions
{
    /// <summary>The longest server name the LAN search shows.</summary>
    public const int MaxNameLength = 64;

    public const string Usage = """
        usage: reclave-server [--game <Enclave dir>] [--world <name>] [--host [address:]port]
                              [--name <server name>] [--rcon-password <password>] [--cheats-remote]
               reclave-server --help | -h
          --game           the original install, the folder containing Sbz1 (default: --game, then
                           RECLAVE_GAME, then the folder the game (reclave) found last, then the
                           current folder and the server's own); the server reads Sbz1\Worlds and
                           Sbz1\registry, never the textures or the sound waves
          --world          the world to start with, a file of Sbz1\Worlds (default Csd01)
          --host           listen on this UDP port (default 28000) of every interface, or of the one
                           address given; Windows asks to let it through the firewall the first time
          --name           the server's name in the LAN search (default: "<machine>'s server")
          --rcon-password  let players run `map` and `pause` on this server with this password
          --cheats-remote  cheat commands work for the players (no one is trusted here: there is no
                           player of the host's own)
          --help, -h       print this help and exit
        The server runs the world with no window, graphics or sound; players join with
        reclave --connect <address[:port]>. Until a player has loaded a world it waits, paused.
        console (stdin): map <world>, pause [0|1], status, quit. Ctrl+C quits too; every player
        hears "The host quit." first.
        """;

    public string? GameDirectory { get; private set; }

    public string World { get; private set; } = "Csd01";

    public IPEndPoint Host { get; private set; } = new(IPAddress.Any, LiteNetLibOptions.DefaultPort);

    public string ServerName { get; private set; } = Environment.MachineName + "'s server";

    public string? RconPassword { get; private set; }

    public bool CheatsRemote { get; private set; }

    public static DedicatedOptions Parse(IReadOnlyList<string> args)
    {
        var options = new DedicatedOptions();
        for (var i = 0; i < args.Count; i++)
        {
            var key = args[i];
            switch (key)
            {
                case "--help" or "-h":
                    throw new HelpRequestedException();
                case "--cheats-remote":
                    options.CheatsRemote = true;
                    continue;
                case "--game" or "--world" or "--host" or "--name" or "--rcon-password":
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{key}'. See --help.");
            }

            if (i + 1 >= args.Count)
            {
                throw new ArgumentException($"{key} needs a value.");
            }

            var value = args[++i];
            switch (key)
            {
                case "--game":
                    options.GameDirectory = value;
                    break;
                case "--world":
                    if (string.IsNullOrWhiteSpace(value)) { throw new ArgumentException("--world needs a world's name."); }
                    options.World = value.Trim();
                    break;
                case "--host":
                    options.Host = ParseHost(value);
                    break;
                case "--name":
                    var name = value.Trim();
                    if (name.Length == 0 || name.Length > MaxNameLength || name.Any(char.IsControl))
                    {
                        throw new ArgumentException($"--name: 1 to {MaxNameLength} printable characters.");
                    }

                    options.ServerName = name;
                    break;
                case "--rcon-password":
                    if (value.Length == 0) { throw new ArgumentException("--rcon-password needs a password; leave the key out to keep rcon off."); }
                    options.RconPassword = value;
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{key}'. See --help.");
            }
        }

        return options;
    }

    // A port alone, or an address and a port (IPv6 in brackets): `28001`, `192.168.1.5:28001`, `[::1]:28001`.
    internal static IPEndPoint ParseHost(string value)
    {
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var port))
        {
            return new IPEndPoint(IPAddress.Any, CheckPort(port, value));
        }

        if (IPEndPoint.TryParse(value, out var endpoint))
        {
            return endpoint.Port == 0 ? new IPEndPoint(endpoint.Address, LiteNetLibOptions.DefaultPort) : endpoint;
        }

        throw new ArgumentException($"--host: '{value}' is no port and no address[:port].");
    }

    private static int CheckPort(int port, string value) =>
        port is >= 1 and <= 65535 ? port : throw new ArgumentException($"--host: '{value}' - a port is 1 to 65535.");
}
