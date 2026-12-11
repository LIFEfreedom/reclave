using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Server;
using Reclave.Protocol;
using Reclave.Transport.LiteNetLib;

namespace Reclave.Server;

/// <summary>
/// The dedicated server (#25; docs/architecture.md §Хост и кадр): the game's host without a client of
/// its own, a window, graphics or sound - the world, its sessions and a UDP listener. A frame is the
/// host's frame without the client (Р11): the console's commands, <see cref="ServerNetwork.ReceiveAll"/>,
/// the ticks the <see cref="HostClock"/> gives - an update after every one, a world change or a pause
/// ending them, timeleap as fast as the host runs it -, then <see cref="ServerNetwork.SendUpdates"/>.
/// Between frames it waits for the next tick instead of spinning: one frame a millisecond only while a
/// session is on its way in (Hello, the world's loading go a step a frame). Everything here runs on
/// the thread that calls <see cref="Run"/> or <see cref="Frame"/>; other threads (the console, Ctrl+C)
/// only <see cref="Post"/> commands.
/// </summary>
internal sealed class DedicatedServer : IDisposable
{
    /// <summary>The longest wait between frames: the listeners are polled at least this often.</summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(TickTime.Seconds);

    /// <summary>The wait between frames while a session is on its way in.</summary>
    public static readonly TimeSpan LoadingWait = TimeSpan.FromMilliseconds(1);

    /// <summary>Ticks timeleap runs in one frame at most, as the game's host does.</summary>
    public const int TimeLeapTicks = 256;

    /// <summary>What every player hears when the server goes, as from the game's host.</summary>
    public const string QuitReason = "The host quit.";

    private readonly ConcurrentQueue<string> _commands = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly ManualResetEventSlim _stopped = new(false);
    private readonly HostClock _clock = new();
    private readonly LiteNetLibListener _udp;
    private readonly Action<string> _output;
    private volatile bool _quit;
    private bool _shut;

    /// <summary>
    /// A server on <paramref name="world"/>, listening on <paramref name="endpoint"/> (port 0 - one the
    /// system picks); its answer to a LAN search names it by <see cref="ServerNetworkOptions.ServerName"/>.
    /// </summary>
    public DedicatedServer(ServerWorld world, ServerNetworkOptions options, IPEndPoint endpoint, Action<string> output)
    {
        World = world;
        _output = output;
        Network = new ServerNetwork(world, options with { Schema = Schema, Cheats = false });
        try
        {
            _udp = new LiteNetLibListener(endpoint.Port, endpoint.Address.Equals(IPAddress.Any) ? null : endpoint.Address,
                new LiteNetLibOptions { MaxIncomingMessage = ClientRules.MaxMessage }) { Answer = Network.Answer };
        }
        catch
        {
            Network.Dispose();
            throw;
        }

        // No trusted listener: no player is the host's own, so --cheats has no one to work for.
        Network.AddListener(_udp);
    }

    /// <summary>
    /// The schema hash said in Hello (protocol 6): the server's side and the client's, as the game's
    /// host combines them - so the game's clients and this server take each other.
    /// </summary>
    public static ulong Schema => SchemaHash.Combine(Game.Server.WireSchema.Hash, Game.Client.WireSchema.Hash);

    public ServerWorld World { get; }

    public ServerNetwork Network { get; }

    /// <summary>The UDP port the server listens on.</summary>
    public int Port => _udp.Port;

    /// <summary>Whether a quit was asked for (the console's `quit`, Ctrl+C).</summary>
    public bool Quitting => _quit;

    /// <summary>The settings of the server's side of the protocol from the command line.</summary>
    public static ServerNetworkOptions NetworkOptions(DedicatedOptions options) => new()
    {
        ServerName = options.ServerName,
        Schema = Schema,
        CheatsRemote = options.CheatsRemote,
        RconPassword = options.RconPassword,
    };

    /// <summary>Opens the first world, as `map` does; it waits, paused, until a player has loaded it.</summary>
    public void Start(string world, IReadOnlyList<RegistryNode>? objects = null)
    {
        World.ChangeWorld(world, objects);
        _output(string.Create(CultureInfo.InvariantCulture, $"World {World.WorldName}; UDP port {Port}; waiting for players."));
    }

    /// <summary>A console command for the server's thread: map, pause, status, quit. Any thread may post.</summary>
    public void Post(string command)
    {
        _commands.Enqueue(command);
        try
        {
            _wake.Set();
        }
        catch (ObjectDisposedException)
        {
            // The console's last line after the server went: nobody runs it.
        }
    }

    /// <summary>
    /// Frames until a quit, then the goodbyes (<see cref="Shutdown"/>). Between frames it waits as
    /// <see cref="NextWait"/> says, or until a command comes.
    /// </summary>
    public void Run()
    {
        try
        {
            var time = Stopwatch.StartNew();
            var last = time.Elapsed.TotalSeconds;
            while (!_quit)
            {
                var now = time.Elapsed.TotalSeconds;
                Frame(now - last);
                last = now;
                if (!_quit)
                {
                    _wake.WaitOne(NextWait());
                }
            }
        }
        finally
        {
            Shutdown();
            _stopped.Set();
        }
    }

    /// <summary>Waits for <see cref="Run"/> to have said its goodbyes, at most <paramref name="timeout"/>.</summary>
    public bool WaitStopped(TimeSpan timeout)
    {
        try { return _stopped.Wait(timeout); }
        catch (ObjectDisposedException)
        {
            // A signal that came as the process was leaving: the server went before the wait began.
            return true;
        }
    }

    /// <summary>
    /// One frame after <paramref name="seconds"/> of real time: the posted commands, then what the
    /// clients sent, the ticks with an update after each, the updates. The ticks it ran.
    /// </summary>
    public int Frame(double seconds)
    {
        RunCommands();
        if (_quit)
        {
            return 0;
        }

        Network.ReceiveAll();
        var timeLeap = TimeLeap();
        var accelerated = timeLeap;
        var ticks = _clock.Advance(seconds, World.Paused || timeLeap);
        var ran = 0;
        for (var i = 0; i < ticks || timeLeap && i < TimeLeapTicks; i++)
        {
            var before = World.Tick;
            var changed = World.Simulate();
            ran += World.Tick != before ? 1 : 0;
            Network.SendUpdates();
            if (timeLeap)
            {
                Network.ReceiveAll();
            }

            timeLeap = TimeLeap();
            accelerated |= timeLeap;
            if (changed || World.Paused)
            {
                break;
            }
        }

        if (accelerated)
        {
            _clock.Advance(0, paused: true);
        }

        Network.SendUpdates();
        return ran;
    }

    /// <summary>
    /// How long to wait before the next frame: a millisecond while a session is on its way in, else
    /// until the next tick is due - and while paused, <see cref="LongestWait"/>, the listeners still
    /// polled.
    /// </summary>
    public TimeSpan NextWait()
    {
        var sessions = Network.Sessions;
        for (var i = 0; i < sessions.Count; i++)
        {
            if (sessions[i].State is SessionState.Connecting or SessionState.Loading or SessionState.Precaching)
            {
                return LoadingWait;
            }
        }

        if (World.Paused)
        {
            return LongestWait;
        }

        var wait = TimeSpan.FromSeconds(_clock.UntilNextTick);
        return wait < LoadingWait ? LoadingWait : wait > LongestWait ? LongestWait : wait;
    }

    /// <summary>
    /// The server goes: every player hears <see cref="QuitReason"/> after what waits for it, and the
    /// listener lets the goodbyes out before it closes. Once.
    /// </summary>
    public void Shutdown()
    {
        if (_shut)
        {
            return;
        }

        _shut = true;
        Network.Shutdown(QuitReason);
        Network.Dispose();
        _output("The server is down.");
    }

    public void Dispose()
    {
        Shutdown();
        _wake.Dispose();
        _stopped.Dispose();
    }

    private bool TimeLeap() => World[ServerWorld.GameObjectIndex] is GameObject { State.TimeLeap: true };

    private void RunCommands()
    {
        while (_commands.TryDequeue(out var line))
        {
            Command(line);
        }
    }

    // The console (#25): what the game's host does with keys, and rcon's commands.
    private void Command(string line)
    {
        // A pipe's writer may open the stream with a byte order mark (PowerShell's does): not part of a command.
        line = line.Trim().TrimStart('﻿');
        var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        switch (parts.FirstOrDefault()?.ToUpperInvariant())
        {
            case null:
                return;
            case "MAP" when parts.Length == 2:
                if (World.Files.GetWorld(parts[1]) is null)
                {
                    _output($"No world '{parts[1]}'.");
                    return;
                }

                _output($"Changing the world to {parts[1]}.");
                World.RequestWorldChange(parts[1]);
                return;
            case "PAUSE":
                World.PausedByHost = parts.Length == 2 ? parts[1] != "0" : !World.PausedByHost;
                _output(World.PausedByHost ? "The server is paused." : "The server runs.");
                return;
            case "STATUS":
                Status();
                return;
            case "QUIT" or "EXIT":
                _output("Quitting.");
                _quit = true;
                return;
            default:
                _output($"Unknown command '{line}': map <world>, pause [0|1], status, quit.");
                return;
        }
    }

    private void Status()
    {
        var pause = World.PausedByHost ? "paused" : World.PausedForLoading ? "waiting for a player to load" : "running";
        _output(string.Create(CultureInfo.InvariantCulture,
            $"World {World.WorldName}, tick {World.Tick}, {pause}; {World.Count} objects; UDP port {Port}; {Network.Sessions.Count} players."));
        foreach (var session in Network.Sessions)
        {
            _output(string.Create(CultureInfo.InvariantCulture,
                $"  {session.Id} '{ClientRules.Printable(session.Name, DedicatedOptions.MaxNameLength)}' {session.State} {session.Connection.RemoteEndPoint}, ping {session.Connection.RoundTrip.TotalMilliseconds:0} ms"));
        }
    }
}
