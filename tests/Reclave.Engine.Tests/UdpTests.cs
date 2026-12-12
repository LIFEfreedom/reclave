using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Protocol;
using Reclave.Transport;
using Reclave.Transport.LiteNetLib;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The UDP transport (the stage 4 network plan, step 2) on the loopback address, ports chosen by
/// the system: messages of any size come whole and in order both ways; a full reliable queue refuses
/// and takes again once it drains; a close reaches the other side, after what was sent before it; a
/// peer that dies without a word times out; a peer without the key, or a message over the limit,
/// gets nowhere; the LAN search is answered a few times a second at most. Over it the protocol runs as over the queue: a refusal comes before
/// the close, and clients — one from the start, one later — match the server at their tick.
/// </summary>
[Collection(UdpCollection.Name)]
public class UdpTests
{
    [Fact]
    public void MessagesOfAnySizeComeWholeAndInOrderBothWays()
    {
        using var pair = new Pair();
        var sizes = Sizes(new Random(4), 1500);
        Exchange(pair, pair.Server, pair.Client, sizes);
        Exchange(pair, pair.Client, pair.Server, sizes);
        // No upper wall-clock bound: Exchange above already proves every byte arrived in order.
    }

    [Fact]
    public void AFullQueueRefusesAndTakesAgainOnceItDrains()
    {
        using var pair = new Pair();
        var big = Message(0, 256 << 10);
        Assert.True(pair.Server.TrySend(big));
        var sent = 1;
        while (sent < 50 && pair.Server.TrySend(Message(sent, 256 << 10)))
        {
            sent++;
        }

        Assert.True(sent < 50, "the queue took 50 messages of 256 KB without draining");
        var received = Receive(pair, pair.Client, sent, () => { });
        Assert.Equal(sent, received.Count);
        Assert.True(Wait(pair, () => pair.Server.TrySend(Message(sent, 256 << 10))), "the drained queue takes nothing");
        Assert.Single(Receive(pair, pair.Client, 1, () => { }));
    }

    [Fact]
    public void ACloseComesAfterWhatWasSentBeforeIt()
    {
        // The server refuses and closes at once (Reject, then Dispose): the message still arrives.
        using var pair = new Pair();
        Assert.True(pair.Server.TrySend(Message(7, 100 << 10)));
        pair.Server.Dispose();
        Assert.Equal(LinkState.Closed, pair.Server.State);
        var received = Receive(pair, pair.Client, 1, () => { });
        Assert.Equal(7, BinaryPrimitives.ReadInt32LittleEndian(Assert.Single(received)));
        Assert.True(Wait(pair, () => pair.Client.State == LinkState.Closed), $"the client is {pair.Client.State}");
        Assert.False(pair.Client.TrySend(Message(8, 10)));
    }

    [Fact]
    public void TheClientsCloseReachesTheServer()
    {
        using var pair = new Pair();
        pair.Client.Dispose();
        Assert.True(Wait(pair, () => pair.Server.State == LinkState.Closed), $"the server's end is {pair.Server.State}");
    }

    [Fact]
    public void APeerThatDiesWithoutAWordTimesOut()
    {
        using var pair = new Pair(new LiteNetLibOptions { DisconnectTimeout = 500 });
        pair.Connector.Abandon();
        var watch = Stopwatch.StartNew();
        Assert.True(Wait(pair, () => pair.Server.State == LinkState.TimedOut), $"the server's end is {pair.Server.State}");
        // No upper wall-clock bound: under load the timeout may fire late, never early.
        Assert.True(watch.Elapsed.TotalSeconds >= 0.3, $"timed out after {watch.Elapsed.TotalSeconds} s");
    }

    [Fact]
    public void APeerWithoutTheKeyGetsNoConnection()
    {
        using var listener = new LiteNetLibListener(0, IPAddress.Loopback);
        using var connector = new LiteNetLibConnector(new IPEndPoint(IPAddress.Loopback, listener.Port), new LiteNetLibOptions { Key = "Another game" });
        var client = connector.Connection;
        var watch = Stopwatch.StartNew();
        while (client.State == LinkState.Connecting && watch.Elapsed.TotalSeconds < 30)
        {
            listener.Poll();
            connector.Poll();
            Thread.Sleep(1);
        }

        Assert.Equal(LinkState.Closed, client.State);
        Assert.False(listener.TryAccept(out _));
    }

    [Fact]
    public void AMessageOverTheLimitClosesTheConnection()
    {
        using var pair = new Pair(new LiteNetLibOptions { MaxMessage = 1000 }, new LiteNetLibOptions());
        Assert.True(pair.Client.TrySend(Message(1, 900)));
        Assert.True(pair.Client.TrySend(Message(2, 2000)));
        var received = new List<int>();
        Assert.True(Wait(pair, () =>
        {
            received.AddRange(Drain(pair.Server));
            return pair.Server.State == LinkState.Closed;
        }), $"the server's end is {pair.Server.State}");
        Assert.Equal([1], received);
        Assert.True(Wait(pair, () => pair.Client.State == LinkState.Closed), $"the client is {pair.Client.State}");
    }

    // ReviewV12 F12-4: such a message threw out of the sender's frame.
    [Fact]
    public void AMessageTooLongToSendClosesTheConnection()
    {
        using var pair = new Pair(new LiteNetLibOptions { MaxMessage = 1000 }, new LiteNetLibOptions());
        Assert.True(pair.Server.TrySend(Message(1, 1000)));
        Assert.Equal(Message(1, 1000), Assert.Single(Receive(pair, pair.Client, 1, () => { })));
        Assert.False(pair.Server.TrySend(Message(2, 9000)));
        Assert.Equal(LinkState.Closed, pair.Server.State);
        Assert.True(Wait(pair, () => pair.Client.State == LinkState.Closed), $"the client is {pair.Client.State}");
    }

    [Fact]
    public void AListenersIncomingLimitHoldsTheClientAndLetsItsOwnLongMessagesGo()
    {
        // #23 (variant C): the listener takes no message longer than its incoming limit - it is
        // not queued for the host, the connection closes - while its own long messages still go,
        // as a server's message of a world's loading does.
        using var pair = new Pair(new LiteNetLibOptions { MaxIncomingMessage = 1000 }, new LiteNetLibOptions());
        Assert.True(pair.Server.TrySend(Message(5, 256 << 10)));
        Assert.Equal(Message(5, 256 << 10), Assert.Single(Receive(pair, pair.Client, 1, () => { })));
        Assert.True(pair.Client.TrySend(Message(1, 1000)));
        Assert.True(pair.Client.TrySend(Message(2, 1001)));
        Assert.True(pair.Client.TrySend(Message(3, 10)));
        var received = new List<int>();
        Assert.True(Wait(pair, () =>
        {
            received.AddRange(Drain(pair.Server));
            return pair.Server.State == LinkState.Closed;
        }), $"the server's end is {pair.Server.State}");
        received.AddRange(Drain(pair.Server));
        Assert.Equal([1], received);
        Assert.True(Wait(pair, () => pair.Client.State == LinkState.Closed), $"the client is {pair.Client.State}");
    }

    [Fact]
    public void AClientsMessageOverTheServersRuleClosesOnlyItsSessionOverUdp()
    {
        // #23: the host's listener takes the server's rule (ClientRules.MaxMessage) as its incoming
        // limit. A client that sends one byte more loses its own session; another client plays on
        // and matches the server.
        using var harness = new Harness(0);
        var log = new List<string>();
        harness.World.Log = log.Add;
        var listener = new LiteNetLibListener(0, IPAddress.Loopback, new LiteNetLibOptions { MaxIncomingMessage = ClientRules.MaxMessage });
        harness.Network.AddListener(listener);
        var connectors = new List<LiteNetLibConnector>();
        try
        {
            ServerSession Join(string name)
            {
                var connector = new LiteNetLibConnector(new IPEndPoint(IPAddress.Loopback, listener.Port));
                connectors.Add(connector);
                var session = new ServerSession(connector.Connection, new ClientWorld(TestWorld.ClientClasses(), TestWorld.Files()),
                    new ClientSessionOptions { Variables = [new KeyValuePair<string, string>("NAME", name)], Build = "tests" });
                session.Start();
                harness.Clients.Add(session);
                return session;
            }

            bool Until(Func<bool> done, int ticks)
            {
                var watch = Stopwatch.StartNew();
                while (!done())
                {
                    if (watch.Elapsed.TotalSeconds > 30) { return false; }
                    harness.Frame(ticks);
                    Thread.Sleep(1);
                }

                return true;
            }

            var good = Join("good");
            var bad = Join("bad");
            Assert.True(Until(() => good.State == SessionState.InGame && bad.State == SessionState.InGame, 0), $"{good.State} {good.CloseReason}, {bad.State} {bad.CloseReason}");
            Assert.True(connectors[1].Connection.TrySend(new byte[ClientRules.MaxMessage + 1]));
            Assert.True(Until(() => bad.State == SessionState.Closed && harness.Network.Sessions.All(session => session.Name != "bad"), 1),
                $"{bad.State} / " + string.Join("; ", harness.Network.Sessions.Select(session => $"{session.Name} {session.State} {session.CloseReason}")));
            // The transport closed it before the server read the message: no protocol error, which
            // the server's own rule would have given after taking a copy of the message.
            var closed = Assert.Single(log, line => line.Contains("closed:", StringComparison.Ordinal));
            Assert.EndsWith("closed: Connection closed.", closed, StringComparison.Ordinal);
            for (var frame = 0; frame < 40; frame++)
            {
                harness.Frame();
                Thread.Sleep(1);
            }

            Assert.True(Until(() => good.World.ServerTick == harness.World.Tick, 0), $"{good.State} {good.CloseReason} at {good.World.ServerTick} of {harness.World.Tick}");
            Assert.Equal(SessionState.InGame, good.State);
            Assert.Equal("good", Assert.Single(harness.Network.Sessions).Name);
            TestWorld.AssertSame(harness.World, good.World);
        }
        finally
        {
            foreach (var connector in connectors) { connector.Dispose(); }
        }
    }

    [Theory]
    [InlineData(10, 1 << 20, 1)]
    [InlineData(4096, 1000, 300)]
    public void APeerThatSendsMoreThanTheHostTakesIsClosed(int messages, int bytes, int size)
    {
        // #101: LiteNetLib's thread takes what arrives whether the host reads or not; past the
        // connection's queue the connection closes, and what came before can still be read.
        using var pair = new Pair(new LiteNetLibOptions { MaxQueuedMessages = messages, MaxQueuedBytes = bytes, MaxMessage = 300 });
        var kept = Math.Min(messages, bytes / size);
        for (var i = 0; i < kept + 5; i++)
        {
            Assert.True(pair.Client.TrySend(Message(i, size)));
        }

        Assert.True(Wait(pair, () => pair.Server.State == LinkState.Closed), $"the server's end is {pair.Server.State}");
        Assert.Equal(Enumerable.Range(0, kept), Drain(pair.Server));
        Assert.True(Wait(pair, () => pair.Client.State == LinkState.Closed), $"the client is {pair.Client.State}");
    }

    [Fact]
    public void TheLanSearchIsAnsweredAFewTimesASecondAtMost()
    {
        // A forged request gets no flood back: past the second's answers the rest go unanswered.
        // ReviewV9: the asks all come from one address, so the default share of an address (4) was the
        // limit the test held, and the search keeps one answer an address since muse-7. The share is
        // past the second's answers now, and the answers are counted where they are made.
        var answered = 0;
        using var listener = new LiteNetLibListener(0, IPAddress.Loopback, new LiteNetLibOptions { AnswersPerSecond = 5, AnswersPerSource = 100 })
        {
            Answer = _ => { Interlocked.Increment(ref answered); return [42]; },
        };
        using var search = new LanDiscovery();
        var server = new IPEndPoint(IPAddress.Loopback, listener.Port);
        for (var i = 0; i < 30; i++)
        {
            Assert.True(search.Ask([1], server));
        }

        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 0.5)
        {
            listener.Poll();
            search.Poll();
            Thread.Sleep(1);
        }

        // Half a second is one window, five answers; a runner that stalls past it may see a second one.
        // Without the limit of the second all thirty would be answered.
        Assert.InRange(Volatile.Read(ref answered), 5, 10);
        Assert.Single(search.Answers);
    }

    [Fact]
    public void OneAskerDoesNotUseUpTheLanSearchsAnswers()
    {
        // #103: of the second's answers one address gets only a few; the others still find the
        // server, until the second's answers are used up; the next second starts afresh.
        var now = TimeSpan.Zero;
        var budget = new AnswerBudget(5, 2, () => now);
        var flooder = IPAddress.Parse("10.0.0.1");
        var taken = 0;
        for (var i = 0; i < 10; i++)
        {
            if (budget.Left(flooder))
            {
                budget.Take(flooder);
                taken++;
            }
        }

        Assert.Equal(2, taken);
        Assert.False(budget.Left(flooder.MapToIPv6()));
        foreach (var other in new[] { "10.0.0.2", "10.0.0.2", "10.0.0.3" })
        {
            Assert.True(budget.Left(IPAddress.Parse(other)));
            budget.Take(IPAddress.Parse(other));
        }

        Assert.False(budget.Left(IPAddress.Parse("10.0.0.4")));
        now += TimeSpan.FromSeconds(1);
        Assert.True(budget.Left(flooder));
    }

    [Fact]
    public void TheSearchKeepsOneAnswerAnAddressAndABoundedNumberOfAddresses()
    {
        // ReviewV9 muse-7, swe-3.
        using var search = new LanDiscovery();
        for (var i = 0; i < 3; i++) { search.Take(new IPEndPoint(IPAddress.Loopback, 5000), [(byte)i]); }
        Assert.Equal([2], Assert.Single(search.Answers).Answer);

        for (var port = 1; port <= LanDiscovery.MaxAnswers + 10; port++) { search.Take(new IPEndPoint(IPAddress.Parse("10.0.0.1"), port), [1]); }
        Assert.Equal(LanDiscovery.MaxAnswers, search.Answers.Count);
        search.Answers.Clear();
        search.Take(new IPEndPoint(IPAddress.Loopback, 5000), [3]);
        Assert.Single(search.Answers);
    }

    [Fact]
    public void AFloodingAskerGetsItsShareOfAnswersOnly()
    {
        var answered = 0;
        using var listener = new LiteNetLibListener(0, IPAddress.Loopback, new LiteNetLibOptions { AnswersPerSecond = 20, AnswersPerSource = 2 })
        {
            Answer = _ => { Interlocked.Increment(ref answered); return [42]; },
        };
        using var search = new LanDiscovery();
        var server = new IPEndPoint(IPAddress.Loopback, listener.Port);
        for (var i = 0; i < 30; i++)
        {
            Assert.True(search.Ask([1], server));
        }

        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 0.5)
        {
            listener.Poll();
            search.Poll();
            Thread.Sleep(1);
        }

        // Two a second; the requests may straddle the start of a second. The search keeps the last of them.
        Assert.InRange(Volatile.Read(ref answered), 1, 4);
        Assert.Single(search.Answers);
    }

    [Fact]
    public void ARefusalComesOverUdpBeforeTheClose()
    {
        using var harness = new Harness(0, new ServerNetworkOptions { MaxClients = 1 }, udp: true);
        var first = harness.Connect("first");
        var second = harness.Connect("second");
        Assert.True(harness.WaitFor(() => second.State == SessionState.Closed && first.State == SessionState.InGame), $"{first.State} {first.CloseReason}, {second.State} {second.CloseReason} / " + string.Join("; ", harness.Network.Sessions.Select(session => $"{session.State} {session.CloseReason}")));
        Assert.Contains("ServerFull", second.CloseReason, StringComparison.Ordinal);
    }

    [Fact]
    public void ALanSearchFindsTheServerWithTheClientsItHasNow()
    {
        // Asked directly on the loopback address: broadcasts on it are unreliable on Windows.
        using var harness = new Harness(0, new ServerNetworkOptions { Schema = 0x5EED, ServerName = "Test server" }, udp: true);
        harness.Connect("one", new ClientSessionOptions { Schema = 0x5EED });
        harness.Connect("two", new ClientSessionOptions { Schema = 0x5EED });
        harness.Load();
        using var search = new LanDiscovery();
        var server = new IPEndPoint(IPAddress.Loopback, harness.UdpPort);
        Assert.True(search.Ask([1, 2, 3, 4], server));
        Assert.True(search.Ask(ServerInfo.Request(), server));
        Assert.True(harness.WaitFor(() =>
        {
            search.Poll();
            return search.Answers.Count > 0;
        }), "no answer");

        // The bytes that were no request got nothing.
        for (var frame = 0; frame < 50; frame++)
        {
            harness.Frame(0);
            search.Poll();
            Thread.Sleep(1);
        }

        var (from, answer) = Assert.Single(search.Answers);
        Assert.Equal(harness.UdpPort, from.Port);
        Assert.True(ServerInfo.TryReadSchema(answer, out var schema));
        Assert.Equal(0x5EEDUL, schema);
        Assert.Equal(new ServerInfo(0x5EED, "Test server", "Campaign", "Synthetic", 2, 16), ServerInfo.Read(answer));

        // A client gone is gone from the answer too (the original's Cl never changed, Р15).
        harness.Clients[0].Disconnect("bye");
        Assert.True(harness.WaitFor(() => harness.Network.Sessions.Count == 1));
        search.Answers.Clear();
        search.Ask(ServerInfo.Request(), server);
        Assert.True(harness.WaitFor(() =>
        {
            search.Poll();
            return search.Answers.Count > 0;
        }), "no second answer");
        Assert.Equal(1, ServerInfo.Read(search.Answers[0].Answer).Clients);
    }

    [Fact]
    public void ClientsOverUdpMatchTheServerAtTheirTick()
    {
        // One client from the start, one five seconds on; the server ticks every frame, LiteNetLib's
        // thread delivers in its own time, the clients apply what came as it comes.
        using var harness = new Harness(1, udp: true);
        harness.Load();
        var snapshots = new Dictionary<int, Dictionary<int, NetworkTests.Copy>>();
        var compared = 0;
        var clock = new LocalClock();
        for (var frame = 0; frame < 300; frame++)
        {
            if (frame == 100)
            {
                harness.Connect("late");
            }

            harness.Network.ReceiveAll();
            harness.World.Simulate();
            snapshots[harness.World.Tick] = NetworkTests.Snapshot(harness.World);
            harness.Network.SendUpdates();
            foreach (var client in harness.Clients)
            {
                client.ReceiveAll(clock);
                if (client.State == SessionState.InGame && snapshots.TryGetValue(client.World.ServerTick, out var expected))
                {
                    NetworkTests.Compare(expected, client.World);
                    compared++;
                }
            }

            if (frame % 4 == 0)
            {
                Thread.Sleep(1);
            }
        }

        Assert.True(harness.WaitFor(() => harness.Clients.All(client => client.World.ServerTick == harness.World.Tick)), string.Join("; ", harness.Clients.Select(client => $"{client.State} {client.CloseReason} at {client.World.ServerTick} of {harness.World.Tick}, {client.QueuedUpdates} queued")) + " / " + string.Join("; ", harness.Network.Sessions.Select(session => $"{session.State} {session.CloseReason}")));
        Assert.All(harness.Clients, client => TestWorld.AssertSame(harness.World, client.World));
        Assert.True(compared > 300, $"{compared} copies compared");
    }

    // ReviewV7 N7-2: the listener's pending queue is bounded - past the bound a request
    // is refused at the door instead of queueing behind the per-tick accept limit.
    [Fact]
    public void PendingAcceptsStayBoundedWithoutServerNetwork()
    {
        using var listener = new LiteNetLibListener(0, IPAddress.Loopback, new LiteNetLibOptions { MaxPendingAccepts = 4 });
        var connectors = new List<LiteNetLibConnector>();
        try
        {
            for (var i = 0; i < 20; i++)
            { connectors.Add(new LiteNetLibConnector(new IPEndPoint(IPAddress.Loopback, listener.Port))); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 30 && connectors.Count(connector => connector.Connection.State == LinkState.Closed) < 16)
            {
                listener.Poll();
                foreach (var connector in connectors) { connector.Poll(); }
                Thread.Sleep(1);
            }
            var accepted = 0;
            while (listener.TryAccept(out _)) { accepted++; }
            Assert.Equal(4, accepted);
            Assert.Equal(16, connectors.Count(connector => connector.Connection.State == LinkState.Closed));
        }
        finally
        {
            foreach (var connector in connectors) { connector.Dispose(); }
        }
    }

    // ReviewV11 F11-2: a refused request whose sender never answers (its address is forged) got the
    // refusal again and again for ten seconds.
    [Fact]
    public void ARefusalIsOnePacket()
    {
        using var listener = new LiteNetLibListener(0, IPAddress.Loopback, new LiteNetLibOptions { Key = "another program" });
        using var ear = new System.Net.Sockets.UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var connector = new LiteNetLibConnector((IPEndPoint)ear.Client.LocalEndPoint!);
        ear.Client.ReceiveTimeout = 10_000;
        IPEndPoint? from = null;
        var request = ear.Receive(ref from);
        using var forged = new System.Net.Sockets.UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        forged.Send(request, new IPEndPoint(IPAddress.Loopback, listener.Port));
        var answers = 0;
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 2)
        {
            listener.Poll();
            while (forged.Available > 0) { forged.Receive(ref from); answers++; }
            Thread.Sleep(1);
        }

        Assert.Equal(1, answers);
    }

    // ReviewV6 #269: one address (many ports) must not fill the pending queue on its own.
    [Fact]
    public void PendingAcceptsPerAddressStayBounded()
    {
        using var listener = new LiteNetLibListener(0, IPAddress.Loopback, new LiteNetLibOptions { MaxPendingAccepts = 64, MaxPendingAcceptsPerAddress = 4 });
        var connectors = new List<LiteNetLibConnector>();
        try
        {
            for (var i = 0; i < 20; i++)
            { connectors.Add(new LiteNetLibConnector(new IPEndPoint(IPAddress.Loopback, listener.Port))); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 30 && connectors.Count(connector => connector.Connection.State == LinkState.Closed) < 16)
            {
                listener.Poll();
                foreach (var connector in connectors) { connector.Poll(); }
                Thread.Sleep(1);
            }
            // Door refusals land at once; the server's connected events land on later polls.
            var settle = Stopwatch.StartNew();
            while (settle.Elapsed.TotalSeconds < 5)
            {
                listener.Poll();
                foreach (var connector in connectors) { connector.Poll(); }
                Thread.Sleep(1);
            }
            var accepted = 0;
            while (listener.TryAccept(out _)) { accepted++; }
            Assert.Equal(4, accepted);
            Assert.Equal(16, connectors.Count(connector => connector.Connection.State == LinkState.Closed));
        }
        finally
        {
            foreach (var connector in connectors) { connector.Dispose(); }
        }
    }

    // ReviewV6 #269 (owner's decision of 2026-11-12, "close the door"): a foreign IPv6 host takes
    // any number of addresses in its /64, so the listener's share per address counts by the /64;
    // the server's own /64, link-local and unique-local neighbours and IPv4 count by the address.
    // Loopback sockets cannot send from many IPv6 addresses, so the door's decision is run directly.
    [Fact]
    public void PendingAcceptsOfForeignIpv6CountPerSlash64()
    {
        using var endpoint = new LiteNetLibEndpoint(new LiteNetLibOptions { MaxPendingAcceptsPerAddress = 4, LocalAddresses = [IPAddress.Parse("2001:db8:aaaa::1")] }, server: true);
        var peer = 0;
        int Admitted(IEnumerable<string> addresses)
        {
            var admitted = 0;
            foreach (var text in addresses)
            {
                var address = IPAddress.Parse(text);
                var group = endpoint.GroupOf(address);
                if (endpoint.Admits(group))
                {
                    endpoint.Hold(++peer, new IPEndPoint(address, 1000 + peer), group);
                    admitted++;
                }
            }

            return admitted;
        }

        // Twenty addresses of one /64 are one host: four places, the rest refused at the door.
        Assert.Equal(4, Admitted(Enumerable.Range(1, 20).Select(i => $"2001:db8:1:2::{i:x}")));
        Assert.Equal(0, Admitted(["2001:db8:1:2:ffff:ffff:ffff:ffff"]));
        // Twenty /64s are twenty hosts.
        Assert.Equal(20, Admitted(Enumerable.Range(1, 20).Select(i => $"2001:db8:1:{i + 0x100:x}::1")));
        // Neighbours in the server's own /64, link-local and unique-local hosts count one by one.
        Assert.Equal(20, Admitted(Enumerable.Range(1, 20).Select(i => $"2001:db8:aaaa::{i + 1:x}")));
        Assert.Equal(20, Admitted(Enumerable.Range(1, 20).Select(i => $"fe80::{i:x}")));
        Assert.Equal(20, Admitted(Enumerable.Range(1, 20).Select(i => $"fd00:1::{i:x}")));
        // IPv4 counts by the address, as before; its IPv4-mapped form is the same address.
        Assert.Equal(20, Admitted(Enumerable.Range(1, 20).Select(i => $"10.0.0.{i}")));
        Assert.Equal(4, Admitted(Enumerable.Repeat("10.0.1.1", 3).Concat(Enumerable.Repeat("::ffff:10.0.1.1", 5))));
    }

    // ReviewV6 #269: a peer that disconnects while still queued frees its place for the next one.
    [Fact]
    public void DisconnectedPendingAcceptFreesItsQueuePlace()
    {
        using var listener = new LiteNetLibListener(0, IPAddress.Loopback, new LiteNetLibOptions { MaxPendingAccepts = 2, MaxPendingAcceptsPerAddress = 16 });
        var connectors = new List<LiteNetLibConnector>();
        try
        {
            for (var i = 0; i < 2; i++)
            { connectors.Add(new LiteNetLibConnector(new IPEndPoint(IPAddress.Loopback, listener.Port))); }
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < 30 && connectors.Any(connector => connector.Connection.State != LinkState.Connected))
            {
                listener.Poll();
                foreach (var connector in connectors) { connector.Poll(); }
                Thread.Sleep(1);
            }
            Assert.All(connectors, connector => Assert.Equal(LinkState.Connected, connector.Connection.State));
            connectors[0].Dispose();
            connectors.RemoveAt(0);
            // Let the listener see the disconnect while both connections are still queued.
            watch.Restart();
            while (watch.Elapsed.TotalSeconds < 5)
            {
                listener.Poll();
                Thread.Sleep(1);
            }
            var late = new LiteNetLibConnector(new IPEndPoint(IPAddress.Loopback, listener.Port));
            connectors.Add(late);
            watch.Restart();
            while (watch.Elapsed.TotalSeconds < 30 && late.Connection.State != LinkState.Connected)
            {
                listener.Poll();
                late.Poll();
                Thread.Sleep(1);
            }
            Assert.Equal(LinkState.Connected, late.Connection.State);
            // The server's own connected event lands on later polls than the client's.
            var settle = Stopwatch.StartNew();
            while (settle.Elapsed.TotalSeconds < 5)
            {
                listener.Poll();
                late.Poll();
                Thread.Sleep(1);
            }
            var accepted = 0;
            while (listener.TryAccept(out _)) { accepted++; }
            Assert.Equal(2, accepted);
        }
        finally
        {
            foreach (var connector in connectors) { connector.Dispose(); }
        }
    }

    // ReviewV6 #269 (N6-2, the #233 plan item): analysis/engine/network.md says, from the IL of
    // LiteNetLib 2.1.4, that the server's peer and its connected event come on the ConnectRequest
    // alone, so a forged source that never sees the ConnectAccept still holds a pending accept
    // (and a Connecting session up to HelloWait). Checked by a run: a relay passes the client's
    // packets to the server from a socket of its own and drops everything the server answers.
    [Fact]
    public void AForgedSourceIsAcceptedWithoutAnsweringAnything()
    {
        using var listener = new LiteNetLibListener(0, IPAddress.Loopback);
        using var relay = new System.Net.Sockets.UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var forged = new System.Net.Sockets.UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var server = new IPEndPoint(IPAddress.Loopback, listener.Port);
        using var connector = new LiteNetLibConnector((IPEndPoint)relay.Client.LocalEndPoint!);
        var forwarded = 0;
        var dropped = 0;
        IConnection? accepted = null;
        var watch = Stopwatch.StartNew();
        while (accepted is null && watch.Elapsed.TotalSeconds < 10)
        {
            while (relay.Available > 0)
            {
                IPEndPoint? from = null;
                var packet = relay.Receive(ref from);
                forged.Send(packet, packet.Length, server);
                forwarded++;
            }

            listener.Poll();
            while (forged.Available > 0)
            {
                IPEndPoint? from = null;
                forged.Receive(ref from);
                dropped++;
            }

            connector.Poll();
            listener.TryAccept(out accepted);
            Thread.Sleep(1);
        }

        Assert.NotNull(accepted);
        Assert.Equal(forged.Client.LocalEndPoint, accepted.RemoteEndPoint);
        Assert.Equal(LinkState.Connected, accepted.State);
        // The client heard nothing back: the server took it on the request alone.
        Assert.Equal(LinkState.Connecting, connector.Connection.State);
        Assert.True(forwarded >= 1, $"forwarded {forwarded}, dropped {dropped}");
    }

    // Message `number` of `length` bytes: the number, then bytes that depend on it and their place.
    private static byte[] Message(int number, int length)
    {
        var message = new byte[Math.Max(4, length)];
        BinaryPrimitives.WriteInt32LittleEndian(message, number);
        for (var i = 4; i < message.Length; i++)
        {
            message[i] = (byte)(number + i);
        }

        return message;
    }

    // Mostly small messages, a few up to 256 KB.
    private static int[] Sizes(Random random, int count) =>
        [.. Enumerable.Range(0, count).Select(i => i % 150 == 0 ? random.Next(64 << 10, 256 << 10) : random.Next(1, 2000))];

    // Sends every message from `sender` as fast as it takes them, reading on the other end meanwhile;
    // everything comes, in order, byte for byte.
    private static void Exchange(Pair pair, IConnection sender, IConnection receiver, int[] sizes)
    {
        var next = 0;
        var received = Receive(pair, receiver, sizes.Length, () =>
        {
            while (next < sizes.Length && sender.TrySend(Message(next, sizes[next])))
            {
                next++;
            }
        });
        Assert.Equal(sizes.Length, received.Count);
        for (var i = 0; i < sizes.Length; i++)
        {
            Assert.Equal(Message(i, sizes[i]), received[i]);
        }
    }

    private static List<byte[]> Receive(Pair pair, IConnection receiver, int count, Action each)
    {
        var received = new List<byte[]>();
        var buffer = new ArrayBufferWriter<byte>();
        var watch = Stopwatch.StartNew();
        while (received.Count < count && watch.Elapsed.TotalSeconds < 20)
        {
            each();
            pair.Poll();
            while (receiver.TryReceive(buffer))
            {
                received.Add(buffer.WrittenSpan.ToArray());
                buffer.Clear();
            }

            Thread.Sleep(0);
        }

        return received;
    }

    private static List<int> Drain(IConnection receiver)
    {
        var numbers = new List<int>();
        var buffer = new ArrayBufferWriter<byte>();
        while (receiver.TryReceive(buffer))
        {
            numbers.Add(BinaryPrimitives.ReadInt32LittleEndian(buffer.WrittenSpan));
            buffer.Clear();
        }

        return numbers;
    }

    private static bool Wait(Pair pair, Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            if (watch.Elapsed.TotalSeconds > 30)
            {
                return false;
            }

            pair.Poll();
            Thread.Sleep(1);
        }

        return true;
    }

    // A listener and a connector on the loopback address, connected.
    private sealed class Pair : IDisposable
    {
        public Pair(LiteNetLibOptions? options = null, LiteNetLibOptions? connectorOptions = null)
        {
            Listener = new LiteNetLibListener(0, IPAddress.Loopback, options);
            Connector = new LiteNetLibConnector(new IPEndPoint(IPAddress.Loopback, Listener.Port), connectorOptions ?? options);
            Client = Connector.Connection;
            var watch = Stopwatch.StartNew();
            IConnection? server = null;
            while ((server is null || Client.State != LinkState.Connected) && watch.Elapsed.TotalSeconds < 30)
            {
                Poll();
                if (server is null && Listener.TryAccept(out var accepted))
                {
                    server = accepted;
                }

                Thread.Sleep(1);
            }

            Server = server ?? throw new InvalidOperationException("No connection over the loopback address.");
            Assert.Equal(LinkState.Connected, Client.State);
            Assert.Equal(LinkState.Connected, Server.State);
        }

        public LiteNetLibListener Listener { get; }

        public LiteNetLibConnector Connector { get; }

        public IConnection Client { get; }

        public IConnection Server { get; }

        public void Poll()
        {
            Listener.Poll();
            Connector.Poll();
        }

        public void Dispose()
        {
            Connector.Dispose();
            Listener.Dispose();
        }
    }
}
