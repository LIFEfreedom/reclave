using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Protocol;
using Reclave.Transport.LiteNetLib;
using Xunit;
using Xunit.Abstractions;

namespace Reclave.Engine.Tests;

/// <summary>
/// #1 (owner's answer of 2026-11-12): the end-to-end check of packet loss over real UDP. The server's
/// LiteNetLib listener and real LiteNetLib clients talk through a relay on the loopback address that
/// drops a share of datagrams both ways (seeded), holds a few back so later ones overtake them and
/// sends a few twice. LiteNetLib's reliable ordered channel resends what was lost, so the protocol
/// sees a link that stalls now and then and loses nothing: the clients reach the game and stay in it,
/// their worlds match the server at their tick, chat comes whole and in order, digests match without
/// a resync. The loss model of <c>LinkConditioner</c> (NetworkTests) checks the clock and the queue
/// against a stalling link; this checks LiteNetLib's resends under the same protocol.
/// </summary>
[Collection(UdpCollection.Name)]
public partial class UdpLossTests(ITestOutputHelper output)
{
    // Every wait gives up after this: a dead link fails the test, it never hangs it.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData(1, 101)]
    [InlineData(3, 103)]
    [InlineData(5, 105)]
    public void ClientsThroughALossyRelayPlayOnAndMatchTheServer(int percent, int seed)
    {
        using var harness = new Harness(0, new ServerNetworkOptions { DigestInterval = 5 });
        var listener = new LiteNetLibListener(0, IPAddress.Loopback, new LiteNetLibOptions { MaxIncomingMessage = ClientRules.MaxMessage });
        harness.Network.AddListener(listener);
        using var relay = new LossyUdpRelay(new IPEndPoint(IPAddress.Loopback, listener.Port), new RelayProfile(percent / 100.0, Late: 0.02, Twice: 0.01), seed);
        var connectors = new List<LiteNetLibConnector>();
        var watch = Stopwatch.StartNew();
        try
        {
            var snapshots = new Dictionary<int, Dictionary<int, NetworkTests.Copy>>();
            var heard = new Dictionary<ServerSession, List<string>>();
            var said = new Dictionary<string, List<string>>();
            var names = new Dictionary<ServerSession, string>();
            var clock = new LocalClock();
            var compared = 0;

            ServerSession Join(string name)
            {
                var connector = new LiteNetLibConnector(relay.Open());
                connectors.Add(connector);
                var session = new ServerSession(connector.Connection, new ClientWorld(TestWorld.ClientClasses(), TestWorld.Files()),
                    new ClientSessionOptions { Variables = [new KeyValuePair<string, string>("NAME", name)], Build = "tests" });
                var lines = new List<string>();
                heard[session] = lines;
                names[session] = name;
                said[name] = [];
                session.ConsoleOutput = line =>
                {
                    if (ChatLine().IsMatch(line))
                    {
                        lines.Add(line);
                    }
                };
                session.Start();
                harness.Clients.Add(session);
                return session;
            }

            string Report() =>
                $"{percent} %, {watch.Elapsed.TotalSeconds:0.0} s, server at {harness.World.Tick}; "
                + string.Join("; ", harness.Clients.Select(client => $"{client.World.ServerTick} {client.State} {client.CloseReason}"))
                + " / " + string.Join("; ", harness.Network.Sessions.Select(session => $"{session.Name} {session.State} {session.CloseReason} resyncs {session.Resyncs} digests {session.DigestsMatched}"))
                + " / " + relay.Stats;

            // One host frame: the server reads, ticks when asked, sends; the clients apply what came.
            // No client ever closes: a link that died fails the test at once, with what everyone has.
            void Step(bool tick)
            {
                Assert.Null(relay.Failure);
                harness.Network.ReceiveAll();
                if (tick)
                {
                    harness.World.Simulate();
                    snapshots[harness.World.Tick] = NetworkTests.Snapshot(harness.World);
                }

                harness.Network.SendUpdates();
                foreach (var client in harness.Clients)
                {
                    client.ReceiveAll(clock);
                    Assert.True(client.State != SessionState.Closed, $"a client closed: {Report()}");
                    if (client.State == SessionState.InGame && snapshots.TryGetValue(client.World.ServerTick, out var expected))
                    {
                        NetworkTests.Compare(expected, client.World);
                        compared++;
                    }
                }

                Thread.Sleep(1);
            }

            void Until(Func<bool> done, bool tick, string what)
            {
                var wait = Stopwatch.StartNew();
                while (!done())
                {
                    Assert.True(wait.Elapsed < Patience, $"{what} took over {Patience.TotalSeconds} s: {Report()}");
                    Step(tick);
                }
            }

            void Chat(int tick)
            {
                for (var i = 0; i < harness.Clients.Count; i++)
                {
                    // One line in 16 ticks a client, under the server's credit of one in ten.
                    var client = harness.Clients[i];
                    if (client.State == SessionState.InGame && (tick + (5 * i)) % 16 == 0)
                    {
                        var lines = said[names[client]];
                        var line = $"line {lines.Count}";
                        lines.Add($"{names[client]}: {line}");
                        client.Say(line);
                    }
                }
            }

            void Ticks(int count)
            {
                for (var tick = 0; tick < count; tick++)
                {
                    Chat(tick);
                    Step(true);
                }
            }

            // Two clients from the start; the world waits for them, as a host's first world does.
            Join("a");
            Join("b");
            Until(() => harness.Clients.All(client => client.State == SessionState.InGame), false, "entering the game");
            Ticks(60);

            // One more joins a running game: the whole world comes to it through the same losses.
            var late = Join("late");
            var tickAtJoin = harness.World.Tick;
            Until(() => late.State == SessionState.InGame, true, "the late client's entering");
            var lateFrom = said.ToDictionary(pair => pair.Key, pair => pair.Value.Count);
            Ticks(120);

            // No more ticks: everything sent arrives, every digest asked for is answered.
            Until(() => harness.Clients.All(client => client.World.ServerTick == harness.World.Tick)
                && harness.Clients.All(client => heard[client].Count >= Expected(client).Count)
                && harness.Network.Sessions.All(session => session.DigestsMatched > 0), false, "catching up");

            List<string> Expected(ServerSession client) => client == late
                ? [.. said.SelectMany(pair => pair.Value.Skip(lateFrom[pair.Key]))]
                : [.. said.Values.SelectMany(lines => lines)];

            output.WriteLine($"{Report()}; the late client joined at tick {tickAtJoin}, {compared} copies compared");
            Assert.All(harness.Clients, client => Assert.Equal(SessionState.InGame, client.State));
            Assert.Equal(3, harness.Network.Sessions.Count);
            Assert.All(harness.Clients, client => TestWorld.AssertSame(harness.World, client.World));
            Assert.True(compared > 300, $"{compared} copies compared");

            // Chat is reliable and ordered: everyone hears every line once, in the server's one order;
            // the late client hears a tail of it, with everything said after it entered.
            var order = heard[harness.Clients[0]];
            Assert.Equal(order, heard[harness.Clients[1]]);
            Assert.Equal(order.TakeLast(heard[late].Count), heard[late]);
            foreach (var client in harness.Clients)
            {
                foreach (var (speaker, lines) in said)
                {
                    var from = heard[client].Where(line => line.StartsWith(speaker + ":", StringComparison.Ordinal)).ToList();
                    Assert.Equal(lines.Skip(lines.Count - from.Count), from);
                }

                Assert.Superset(Expected(client).ToHashSet(), heard[client].ToHashSet());
            }

            Assert.All(said.Values, lines => Assert.True(lines.Count >= 3, $"{lines.Count} lines said"));

            // The digests found nothing to mend: the reliable channel lost nothing on the way.
            Assert.All(harness.Network.Sessions, session => Assert.Equal(0, session.Resyncs));
            Assert.All(harness.Network.Sessions, session => Assert.True(session.DigestsMatched > 0, $"{session.Name}: no digest matched"));

            // The relay did spoil the link both ways. The seeds make it certain: at 1 % the first loss
            // towards the server is the 29th datagram of the first route, towards the clients the 9th
            // of the second; the connection and the world's loading alone take more.
            Assert.Null(relay.Failure);
            Assert.True(relay.Dropped(toServer: true) > 0 && relay.Dropped(toServer: false) > 0, relay.Stats);
        }
        finally
        {
            foreach (var connector in connectors)
            {
                connector.Dispose();
            }
        }
    }

    [Fact]
    public void TheRelayDropsItsShareOfDatagramsAndPassesTheRest()
    {
        // The relay itself: a seeded share is lost, the rest arrives once and in order.
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var relay = new LossyUdpRelay((IPEndPoint)server.Client.LocalEndPoint!, new RelayProfile(0.1, Late: 0, Twice: 0), 7);
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var entry = relay.Open();
        const int Sent = 400;
        var arrived = new List<int>();
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < Sent; i++)
        {
            // One at a time, so no socket's buffer overflows and every loss is the relay's.
            client.Send(BitConverter.GetBytes(i), 4, entry);
            while (arrived.Count + relay.Dropped(toServer: true) <= i)
            {
                Assert.True(watch.Elapsed < Patience, $"{i} of {Sent}: {relay.Stats}");
                Assert.Null(relay.Failure);
                if (server.Available > 0)
                {
                    IPEndPoint? from = null;
                    arrived.Add(BitConverter.ToInt32(server.Receive(ref from)));
                }
                else
                {
                    Thread.Sleep(0);
                }
            }
        }

        Assert.Null(relay.Failure);
        Assert.Equal(Sent, arrived.Count + relay.Dropped(toServer: true));
        Assert.InRange(relay.Dropped(toServer: true), 20, 70);
        Assert.Equal(arrived.Order(), arrived);
        Assert.Equal(arrived.Distinct().Count(), arrived.Count);
    }

    [GeneratedRegex(@"^(a|b|late): line \d+$")]
    private static partial Regex ChatLine();
}

/// <summary>What the relay does to each datagram: lose it, hold it back 5–40 ms, or send it twice.</summary>
internal sealed record RelayProfile(double Loss, double Late, double Twice);

/// <summary>
/// A UDP relay on the loopback address between LiteNetLib clients and a server (#1). Every client gets
/// a socket that it connects to and a socket of its own towards the server, so the server sees one
/// address per client, as with clients of their own. A thread of its own forwards both ways and loses,
/// holds back or doubles datagrams by <see cref="RelayProfile"/>, with a seeded random per route and
/// direction; it waits on the sockets, not on the test's frames, so a slow test does not slow the link.
/// </summary>
internal sealed class LossyUdpRelay : IDisposable
{
    // Windows reports an ICMP port unreachable of an earlier send as a reset on the next receive.
    private const int SioUdpConnectionReset = -1744830452;

    private readonly IPEndPoint _server;
    private readonly RelayProfile _profile;
    private readonly int _seed;
    private readonly List<Route> _routes = [];
    private readonly List<(long Due, Socket Socket, byte[] Data, EndPoint To)> _held = [];
    private readonly Thread _thread;
    private readonly long[] _dropped = new long[2], _forwarded = new long[2], _late = new long[2], _twice = new long[2];
    private volatile bool _stop;

    public LossyUdpRelay(IPEndPoint server, RelayProfile profile, int seed)
    {
        _server = server;
        _profile = profile;
        _seed = seed;
        _thread = new Thread(Run) { IsBackground = true, Name = "Lossy UDP relay" };
        _thread.Start();
    }

    /// <summary>What stopped the relay's thread, if anything did.</summary>
    public Exception? Failure { get; private set; }

    public string Stats
    {
        get
        {
            lock (_routes)
            {
                return $"to the server {_forwarded[1]} passed, {_dropped[1]} lost, {_late[1]} late, {_twice[1]} twice; "
                    + $"to the clients {_forwarded[0]} passed, {_dropped[0]} lost, {_late[0]} late, {_twice[0]} twice";
            }
        }
    }

    /// <summary>Datagrams lost on the way to the server, or to the clients.</summary>
    public long Dropped(bool toServer)
    {
        lock (_routes)
        {
            return _dropped[toServer ? 1 : 0];
        }
    }

    /// <summary>A new route to the server: the address a client connects to.</summary>
    public IPEndPoint Open()
    {
        var entry = Bind();
        var exit = Bind();
        lock (_routes)
        {
            var number = _routes.Count;
            _routes.Add(new Route(entry, exit, new Random(_seed * 16 + number * 2), new Random(_seed * 16 + number * 2 + 1)));
        }

        return (IPEndPoint)entry.LocalEndPoint!;
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join(TimeSpan.FromSeconds(10));
        lock (_routes)
        {
            foreach (var route in _routes)
            {
                route.Entry.Dispose();
                route.Exit.Dispose();
            }
        }
    }

    private static Socket Bind()
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        if (OperatingSystem.IsWindows())
        {
            socket.IOControl(SioUdpConnectionReset, [0, 0, 0, 0], null);
        }

        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return socket;
    }

    private void Run()
    {
        var buffer = new byte[1 << 16];
        var ready = new List<Socket>();
        var watch = Stopwatch.StartNew();
        try
        {
            while (!_stop)
            {
                Route[] routes;
                lock (_routes)
                {
                    routes = [.. _routes];
                }

                ready.Clear();
                foreach (var route in routes)
                {
                    ready.Add(route.Entry);
                    ready.Add(route.Exit);
                }

                if (ready.Count == 0)
                {
                    Thread.Sleep(1);
                    continue;
                }

                // A millisecond at most, so the datagrams held back go on time.
                Socket.Select(ready, null, null, 1000);
                foreach (var route in routes)
                {
                    Forward(route, toServer: true, buffer, watch.ElapsedMilliseconds);
                    Forward(route, toServer: false, buffer, watch.ElapsedMilliseconds);
                }

                Release(watch.ElapsedMilliseconds);
            }
        }
        catch (Exception e)
        {
            // An exception on this thread would end the test host; the test reads it instead.
            if (!_stop)
            {
                Failure = e;
            }
        }
    }

    private void Forward(Route route, bool toServer, byte[] buffer, long now)
    {
        var from = toServer ? route.Entry : route.Exit;
        var to = toServer ? route.Exit : route.Entry;
        var direction = toServer ? 1 : 0;
        while (from.Available > 0)
        {
            EndPoint source = new IPEndPoint(IPAddress.Any, 0);
            var length = from.ReceiveFrom(buffer, ref source);
            if (toServer)
            {
                route.Client = (IPEndPoint)source;
            }

            var destination = toServer ? _server : route.Client;
            if (destination is null)
            {
                continue;
            }

            var random = toServer ? route.ToServer : route.ToClient;
            var roll = random.NextDouble();
            var delay = random.Next(5, 41);
            lock (_routes)
            {
                if (roll < _profile.Loss)
                {
                    _dropped[direction]++;
                    continue;
                }

                _forwarded[direction]++;
                var data = buffer.AsSpan(0, length).ToArray();
                if (roll < _profile.Loss + _profile.Late)
                {
                    // Held back: what comes after it overtakes it.
                    _late[direction]++;
                    _held.Add((now + delay, to, data, destination));
                    continue;
                }

                to.SendTo(data, destination);
                if (roll < _profile.Loss + _profile.Late + _profile.Twice)
                {
                    _twice[direction]++;
                    to.SendTo(data, destination);
                }
            }
        }
    }

    private void Release(long now)
    {
        lock (_routes)
        {
            for (var i = _held.Count - 1; i >= 0; i--)
            {
                if (_held[i].Due <= now)
                {
                    _held[i].Socket.SendTo(_held[i].Data, _held[i].To);
                    _held.RemoveAt(i);
                }
            }
        }
    }

    private sealed class Route(Socket entry, Socket exit, Random toServer, Random toClient)
    {
        public Socket Entry { get; } = entry;

        public Socket Exit { get; } = exit;

        public Random ToServer { get; } = toServer;

        public Random ToClient { get; } = toClient;

        // The client's address, from its first datagram.
        public IPEndPoint? Client { get; set; }
    }
}
