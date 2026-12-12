using System.Diagnostics;
using System.Net;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Protocol;
using Reclave.Server;
using Reclave.Transport.LiteNetLib;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The dedicated server (#25) in this process on a synthetic world, its players over real UDP on the
/// loopback address, as UdpTests run them: the game's clients (its schema hash) get in and the LAN
/// search finds the server by its name; two players join, play, leave and join again; the console and
/// rcon change the world with and without players and pause it; without players it does not tick;
/// a quit says goodbye to every player and ends the loop; between frames it waits instead of
/// spinning; and nothing of the client, graphics or sound loads with it.
/// </summary>
[Collection(UdpCollection.Name)]
public class DedicatedServerTests
{
    private const string Password = "secret";

    [Fact]
    public void TheGamesClientsTakeTheServerAndTheLanSearchFindsItByName()
    {
        Assert.Equal(Desktop.DesktopGame.Schema, DedicatedServer.Schema);
        using var server = Make(new ServerNetworkOptions { ServerName = "Test box" }, out _, out _);
        server.Start("Synthetic", TestWorld.Level());
        using var search = new LanDiscovery();
        Assert.True(search.Ask(ServerInfo.Request(), new IPEndPoint(IPAddress.Loopback, server.Port)));
        Assert.True(Until(server, [], () =>
        {
            search.Poll();
            return search.Answers.Count > 0;
        }), "no answer to the LAN search");
        Assert.True(ServerInfo.TryReadSchema(search.Answers[0].Answer, out var schema));
        Assert.Equal(Desktop.DesktopGame.Schema, schema);
        var info = ServerInfo.Read(search.Answers[0].Answer);
        Assert.Equal(("Test box", "Synthetic", 0), (info.Name, info.World, info.Clients));

        using var game = new Joined(server.Port, "game", Desktop.DesktopGame.Schema);
        using var other = new Joined(server.Port, "other", Desktop.DesktopGame.Schema ^ 1);
        Assert.True(Until(server, [game, other], () => game.InGame && other.Session.State == SessionState.Closed),
            $"{game.Session.State} {game.Session.CloseReason}; {other.Session.State}");
        Assert.Contains("another version", other.Session.CloseReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TwoPlayersJoinPlayLeaveAndJoinAgain()
    {
        using var server = Make(new ServerNetworkOptions { Interest = InterestMode.All }, out _, out _);
        server.Start("Synthetic", TestWorld.Level());
        var watch = Stopwatch.StartNew();

        // Nobody has loaded the world: it waits, paused, and does not tick.
        Frames(server, [], 0.3);
        Assert.Equal(0, server.World.Tick);
        Assert.True(server.World.PausedForLoading);
        Assert.Equal(DedicatedServer.LongestWait, server.NextWait());

        var first = Join(server, "first");
        var second = Join(server, "second", first);
        try
        {
            Frames(server, [first, second], 0.5);
            // The clock gives no more ticks than real time, over the whole run.
            Assert.InRange(server.World.Tick, 1, watch.Elapsed.TotalSeconds / TickTime.Seconds + 1);
            AssertSame(server, first);
            AssertSame(server, second);

            first.Session.Disconnect("Quit.");
            first.Dispose();
            Assert.True(Until(server, [second], () => server.Network.Sessions.Count == 1), "the server keeps the player that left");
            Assert.Equal("second", Assert.Single(server.Network.Sessions).Name);

            first = Join(server, "first", second);
            Frames(server, [first, second], 0.2);
            Assert.Equal(["first", "second"], server.Network.Sessions.Select(session => session.Name).Order(StringComparer.Ordinal));
            AssertSame(server, first);
            AssertSame(server, second);
        }
        finally
        {
            first.Dispose();
            second.Dispose();
        }
    }

    // ReviewV12 C12-10: the handler of a closing terminal waited for an event already disposed.
    [Fact]
    public void ASignalAfterTheServerWentNeitherThrowsNorWaits()
    {
        var server = Make(new ServerNetworkOptions(), out _, out _);
        server.Dispose();
        server.Post("quit");
        Assert.True(server.WaitStopped(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void TheConsoleAndRconChangeTheWorldWithAndWithoutPlayersAndPauseIt()
    {
        using var server = Make(new ServerNetworkOptions { RconPassword = Password }, out var output, out var files);
        files.AddWorld("First.xw", TestBsp.RoomWorld());
        files.AddWorld("Second.xw", TestBsp.RoomWorld());
        server.Start("First");

        // Without players: the console's map changes it, and the new world waits for a player too.
        server.Post("map Nowhere");
        server.Post("map Second");
        Frames(server, [], 0.2);
        Assert.Contains("No world 'Nowhere'.", output);
        Assert.Contains("Changing the world to Second.", output);
        Assert.Equal(("Second", 2, 0), (server.World.WorldName, server.World.WorldNumber, server.World.Tick));
        Assert.True(server.World.PausedForLoading);

        using var player = Join(server, "player");
        var heard = new List<string>();
        player.Session.ConsoleOutput = heard.Add;
        Assert.True(Until(server, [player], () => player.World.ServerTick > 0), "the world does not tick with a player in");

        // With a player: rcon's map, the player loads the new world and plays on.
        player.Session.Command(Password, "map First");
        Assert.True(Until(server, [player], () => server.World.WorldName == "First" && player.InGame
            && player.World.WorldNumber == server.World.WorldNumber && player.World.ServerTick > 0 && !server.World.Paused),
            $"{server.World.WorldName} {player.Session.State} {player.World.WorldNumber}/{server.World.WorldNumber}");
        Assert.Contains("Changing the world to First.", heard);

        // rcon pauses; the console's pause toggles it back; the player hears both.
        player.Session.Command(Password, "pause 1");
        Assert.True(Until(server, [player], () => player.Session.ServerPaused), "rcon's pause");
        var paused = server.World.Tick;
        Frames(server, [player], 0.2);
        Assert.Equal(paused, server.World.Tick);
        server.Post("pause");
        Assert.True(Until(server, [player], () => !player.Session.ServerPaused && server.World.Tick > paused), "the console's pause");
        Assert.Contains("The server runs.", output);

        // As PowerShell pipes it: a byte order mark first.
        server.Post("﻿status ");
        Frames(server, [player], 0);
        Assert.Contains(output, line => line.StartsWith("World First, tick ", StringComparison.Ordinal) && line.EndsWith("1 players.", StringComparison.Ordinal));
        Assert.Contains(output, line => line.Contains("'player' InGame", StringComparison.Ordinal));
    }

    [Fact]
    public void AQuitSaysGoodbyeToEveryPlayerAndEndsTheLoop()
    {
        // The loop on a thread of its own, as reclave-server runs it; the player on this one, with
        // files of its own, as a client process has.
        var server = Make(new ServerNetworkOptions(), out var output, out _);
        server.Start("Synthetic", TestWorld.Level());
        var loop = new Thread(server.Run) { IsBackground = true, Name = "Dedicated server" };
        loop.Start();
        try
        {
            using var player = new Joined(server.Port, "player", DedicatedServer.Schema, TestWorld.Files());
            var watch = Stopwatch.StartNew();
            Assert.True(Wait(player, () => player.InGame && player.World.ServerTick >= 10), $"{player.Session.State} {player.Session.CloseReason} at tick {player.World.ServerTick}");
            var ticked = player.World.ServerTick;
            Assert.True(ticked <= watch.Elapsed.TotalSeconds / TickTime.Seconds + 1, $"{ticked} ticks in {watch.Elapsed.TotalSeconds:0.00} s");

            server.Post("quit");
            Assert.True(Wait(player, () => player.Session.State == SessionState.Closed), $"{player.Session.State}");
            Assert.Equal("Server: " + DedicatedServer.QuitReason, player.Session.CloseReason);
            Assert.True(server.WaitStopped(TimeSpan.FromSeconds(10)));
            Assert.True(loop.Join(TimeSpan.FromSeconds(10)));
            Assert.Equal(["Quitting.", "Client 0 closed: The host quit.", "The server is down."], output.TakeLast(3));
        }
        finally
        {
            server.Post("quit");
            loop.Join(TimeSpan.FromSeconds(10));
            server.Dispose();
        }
    }

    [Fact]
    public void BetweenFramesTheServerWaitsForTheNextTick()
    {
        using var server = Make(new ServerNetworkOptions(), out _, out _);
        server.Start("Synthetic", TestWorld.Level());
        Assert.Equal(DedicatedServer.LongestWait, server.NextWait());
        using var player = new Joined(server.Port, "player", DedicatedServer.Schema);
        Assert.True(Until(server, [player], () => server.Network.Sessions.Count == 1), "no session");
        // On its way in a session moves a step a frame: frames come every millisecond.
        Assert.Equal(DedicatedServer.LoadingWait, server.NextWait());
        Assert.True(Until(server, [player], () => player.InGame && !server.World.Paused), "not in the game");
        server.Frame(0.03);
        Assert.InRange(server.NextWait(), DedicatedServer.LoadingWait, DedicatedServer.LongestWait);
        Assert.True(server.NextWait() < DedicatedServer.LongestWait);
        server.Post("pause 1");
        server.Frame(0);
        Assert.Equal(DedicatedServer.LongestWait, server.NextWait());
    }

    [Fact]
    public void NothingOfTheClientGraphicsOrSoundLoadsWithTheServer()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<System.Reflection.Assembly>([typeof(DedicatedServer).Assembly]);
        while (pending.TryPop(out var assembly))
        {
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (seen.Add(reference.Name!) && reference.Name!.StartsWith("Reclave.", StringComparison.Ordinal))
                {
                    pending.Push(System.Reflection.Assembly.Load(reference));
                }
            }
        }

        Assert.DoesNotContain(seen, name => name.StartsWith("MonoGame", StringComparison.Ordinal) || name.Contains("NVorbis", StringComparison.Ordinal));
        Assert.DoesNotContain(seen, name => name is "Reclave.Engine.Client" or "Reclave.Game.Client" or "Reclave.Rendering" or "Reclave.Audio" or "Reclave.Media");
        Assert.Contains("Reclave.Game.Server", seen);
        Assert.Contains("Reclave.Transport.LiteNetLib", seen);
    }

    [Fact]
    public void TheServerIsSetForNativeAotAndCiPublishesAndStartsIt()
    {
        // Rule 5, as for the game's exe: publish-time trim and AOT warnings stay visible. A test publishes
        // nothing (minutes of native build); the CI publish job does, and starts the exe (review V9, muse-8).
        var ci = File.ReadAllText(Path.Combine(RuleTests.RepositoryRoot(), ".github", "workflows", "ci.yml"));
        Assert.Contains("./.github/publish-checked.ps1 src/Reclave.Server publish-server", ci, StringComparison.Ordinal);
        Assert.Contains("& publish-server/reclave-server.exe --help", ci, StringComparison.Ordinal);
        Assert.Contains("& publish-server/reclave-server.exe --game $env:RUNNER_TEMP", ci, StringComparison.Ordinal);
        var project = RuleTests.Evaluate(Path.Combine(RuleTests.RepositoryRoot(), "src", "Reclave.Server", "Reclave.Server.csproj"));
        Assert.True(RuleTests.IsTrue(project, "PublishAot"), "the server does not publish with NativeAOT");
        Assert.True(RuleTests.AnalyzersOn(project), "the server's analyzers are off");
        Assert.Empty(RuleTests.TrimSuppressions(project));
        // ReviewV9 I9-4: the server ships no MonoGame, so it keeps no trim or AOT code as a warning.
        Assert.Empty(RuleTests.TrimToleration(project, exe: false));
        Assert.True(RuleTests.IsTrue(project, "TreatWarningsAsErrors"), "the server does not treat warnings as errors");
    }

    [Fact]
    public void TheCommandLineReadsTheServersKeys()
    {
        var options = DedicatedOptions.Parse(["--game", @"D:\Games\Enclave", "--world", "Ark_Moor_L", "--host", "192.168.1.5:28001", "--name", "LAN party", "--rcon-password", "pw", "--cheats-remote"]);
        Assert.Equal((@"D:\Games\Enclave", "Ark_Moor_L", "192.168.1.5:28001", "LAN party", "pw", true),
            (options.GameDirectory, options.World, options.Host.ToString(), options.ServerName, options.RconPassword, options.CheatsRemote));
        var defaults = DedicatedOptions.Parse([]);
        Assert.Equal(("Csd01", IPAddress.Any, LiteNetLibOptions.DefaultPort, null, false), (defaults.World, defaults.Host.Address, defaults.Host.Port, defaults.RconPassword, defaults.CheatsRemote));
        Assert.EndsWith("'s server", defaults.ServerName, StringComparison.Ordinal);
        Assert.Equal(new IPEndPoint(IPAddress.Any, 28005), DedicatedOptions.ParseHost("28005"));
        Assert.Equal(new IPEndPoint(IPAddress.IPv6Loopback, LiteNetLibOptions.DefaultPort), DedicatedOptions.ParseHost("[::1]"));
        Assert.Throws<HelpRequestedException>(() => DedicatedOptions.Parse(["-h"]));
        Assert.Throws<ArgumentException>(() => DedicatedOptions.Parse(["--host", "70000"]));
        Assert.Throws<ArgumentException>(() => DedicatedOptions.Parse(["--host"]));
        Assert.Throws<ArgumentException>(() => DedicatedOptions.Parse(["--name", new string('x', DedicatedOptions.MaxNameLength + 1)]));
        Assert.Contains("Unknown argument '--cheats'", Assert.Throws<ArgumentException>(() => DedicatedOptions.Parse(["--cheats", "--world", "Csd01"])).Message, StringComparison.Ordinal);
        Assert.Contains("--world needs a value", Assert.Throws<ArgumentException>(() => DedicatedOptions.Parse(["--world"])).Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => DedicatedOptions.Parse(["--rcon-password", ""]));
    }

    [Fact]
    public void TheInstallNeedsWorldsAndTheRegistryButNoTexturesOrWaves()
    {
        var root = Directory.CreateTempSubdirectory("reclave-server-install");
        try
        {
            var rejected = new List<string>();
            Assert.Null(ServerInstall.Find(root.FullName, null, null, rejected));
            Assert.Contains("Worlds", Assert.Single(rejected), StringComparison.Ordinal);
            Directory.CreateDirectory(Path.Combine(root.FullName, "Sbz1", "Worlds"));
            Directory.CreateDirectory(Path.Combine(root.FullName, "Sbz1", "registry"));
            Assert.Equal([Path.Combine("Sbz1", "registry", "Sv.xrg")], ServerInstall.MissingPieces(root.FullName));
            File.WriteAllText(Path.Combine(root.FullName, "Sbz1", "registry", "Sv.xrg"), "");

            // No CompiledTextures.xtc, no Waves_*.xwc: the server reads neither.
            Assert.Empty(ServerInstall.MissingPieces(root.FullName));
            Assert.Equal(root.FullName, ServerInstall.Find(null, root.FullName, null, rejected));
            var saved = Path.Combine(root.FullName, "game-path.txt");
            File.WriteAllText(saved, root.FullName + Environment.NewLine);
            Assert.Equal(root.FullName, ServerInstall.Find(null, null, saved, rejected));
            Assert.Equal(root.FullName, ServerInstall.Find(Path.Combine(root.FullName, "Enclave.exe"), null, null, rejected));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static DedicatedServer Make(ServerNetworkOptions options, out List<string> output, out ResourceManager files)
    {
        var lines = new List<string>();
        output = lines;
        files = TestWorld.Files();
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { Seed = 1 }) { Log = line => { lock (lines) { lines.Add(line); } } };
        return new DedicatedServer(world, options, new IPEndPoint(IPAddress.Loopback, 0), line => { lock (lines) { lines.Add(line); } });
    }

    // A player in the game; the one before it is in, so the session numbers follow the order.
    private static Joined Join(DedicatedServer server, string name, params Joined[] others)
    {
        var player = new Joined(server.Port, name, DedicatedServer.Schema, server.World.Files);
        Assert.True(Until(server, [player, .. others], () => player.InGame && player.World.WorldNumber == server.World.WorldNumber),
            $"{name}: {player.Session.State} {player.Session.CloseReason}");
        return player;
    }

    private static void AssertSame(DedicatedServer server, Joined player)
    {
        Assert.True(Until(server, [player], () => player.World.ServerTick == server.World.Tick, ticks: false), $"{player.World.ServerTick} of {server.World.Tick}");
        TestWorld.AssertSame(server.World, player.World, server.Network.Sessions.Single(session => session.Name == player.Name).Player);
    }

    // Frames in real time for a while.
    private static void Frames(DedicatedServer server, Joined[] players, double seconds) =>
        Until(server, players, () => false, seconds);

    // Frames in real time, a millisecond apart, until done or the time is up (false then).
    private static bool Until(DedicatedServer server, Joined[] players, Func<bool> done, double seconds = 30, bool ticks = true)
    {
        var watch = Stopwatch.StartNew();
        var last = 0.0;
        do
        {
            var now = watch.Elapsed.TotalSeconds;
            server.Frame(ticks ? now - last : 0);
            last = now;
            foreach (var player in players)
            {
                player.Frame();
            }

            if (done())
            {
                return true;
            }

            Thread.Sleep(1);
        }
        while (watch.Elapsed.TotalSeconds < seconds);
        return false;
    }

    // A player against a server running on its own thread.
    private static bool Wait(Joined player, Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            if (watch.Elapsed.TotalSeconds > 30) { return false; }
            player.Frame();
            Thread.Sleep(1);
        }

        return true;
    }

    /// <summary>A player of its own socket, as a client process has, joining as the game's client does.</summary>
    private sealed class Joined : IDisposable
    {
        private readonly LiteNetLibConnector _connector;
        private readonly LocalClock _clock = new();
        private bool _disposed;

        public Joined(int port, string name, ulong schema, ResourceManager? files = null)
        {
            Name = name;
            _connector = new LiteNetLibConnector(new IPEndPoint(IPAddress.Loopback, port));
            World = new ClientWorld(TestWorld.ClientClasses(), files ?? TestWorld.Files());
            Session = new ServerSession(_connector.Connection, World, new ClientSessionOptions
            {
                Variables = [new KeyValuePair<string, string>("NAME", name)],
                Build = "tests",
                Schema = schema,
            });
            Session.Start();
        }

        public string Name { get; }

        public ClientWorld World { get; }

        public ServerSession Session { get; }

        public bool InGame => Session.State == SessionState.InGame;

        public void Frame()
        {
            if (_disposed) { return; }
            _connector.Poll();
            Session.SendControls();
            Session.ReceiveAll(_clock);
        }

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true;
            Session.Dispose();
            _connector.Dispose();
        }
    }
}
