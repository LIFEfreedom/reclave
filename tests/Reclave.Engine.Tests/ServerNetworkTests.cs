using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats;
using Reclave.Protocol;
using Reclave.Transport;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>N1 (#126): зависшая загрузка не держит слот вечно, с одного адреса не больше лимита,
/// а отставший клиент не останавливает следующую смену мира.</summary>
public sealed class ServerNetworkTests
{
    private sealed class Fixture
    {
        public TimeSpan Now;
        public readonly ResourceManager Files = TestWorld.Files();
        public readonly ServerWorld World;
        public readonly ServerNetwork Network;
        public readonly LoopbackListener Listener = new();
        public readonly LocalClock Clock = new();

        public Fixture(TimeSpan loadTimeout, IPAddress? local = null, int maxConnecting = 256, Func<IReadOnlyList<IPAddress>>? hostAddresses = null)
        {
            World = new ServerWorld(TestWorld.ServerClasses(), Files, new ServerOptions { Seed = 1 });
            World.ChangeWorld("Synthetic", TestWorld.Level());
            Network = new ServerNetwork(World, new ServerNetworkOptions { Clock = () => Now, LoadTimeout = loadTimeout, MaxConnecting = maxConnecting, LocalAddresses = local is null ? [] : [local], HostAddresses = hostAddresses });
            Network.AddListener(Listener);
        }

        // ReviewV9 N9-2: the accept budget is a tick's by the clock, so a round of accepts is a tick on.
        public void ReceiveNextTick()
        {
            Now += TimeSpan.FromMilliseconds(50);
            Network.ReceiveAll();
        }

        public void Pump(ServerSession? full = null, IConnection? raw = null)
        {
            Network.ReceiveAll();
            World.Simulate();
            Network.SendUpdates();
            full?.ReceiveAll(Clock);
            if (raw is not null)
            {
                var sink = new ArrayBufferWriter<byte>();
                while (raw.TryReceive(sink))
                {
                    sink.Clear();
                }
            }
        }
    }

    private static IConnection StuckClient(Fixture fixture, string name)
    {
        var connection = fixture.Listener.Connect();
        RawHandshake.Welcome(connection, fixture.Network, new Hello(0, "tests", [new KeyValuePair<string, string>("NAME", name)]));
        return connection;
    }

    private static ServerSession FullClient(Fixture fixture, string name)
    {
        var client = new ServerSession(fixture.Listener.Connect(), new ClientWorld(TestWorld.ClientClasses(), fixture.Files),
            new ClientSessionOptions { Variables = [new KeyValuePair<string, string>("NAME", name)], Build = "tests" });
        client.Start();
        return client;
    }

    private static ClientSession ServerSession(Fixture fixture, string name) =>
        fixture.Network.Sessions.Single(session => session.Name == name);

    // ReviewV9 N9-1: Hello and the transport's ConnectRequest could be replayed from a forged source,
    // and Hello alone brought Welcome, the world and a place. A Hello whose sender never answers the
    // Challenge — it does not receive at the address it claims — gets that one small message and is
    // let go after HelloWait, never welcomed, never a player.
    [Fact]
    public void AHelloThatNeverAnswersTheChallengeGetsOnlyTheChallenge()
    {
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var forged = fixture.Listener.Connect();
        var hello = new NetWriter(256);
        new Hello(0, "tests", [new KeyValuePair<string, string>("NAME", "forged")]).Write(ref hello);
        Assert.True(forged.TrySend(hello.Written.ToArray()));
        var sent = new List<MessageType>();
        var bytes = 0;
        for (var frame = 0; frame < 20; frame++)
        {
            fixture.Pump();
            var sink = new ArrayBufferWriter<byte>();
            while (forged.TryReceive(sink))
            {
                bytes += sink.WrittenCount;
                var reader = new NetReader(sink.WrittenSpan);
                while (MessageFrame.TryRead(ref reader, out var type, out _)) { sent.Add(type); }
                sink.Clear();
            }
        }

        Assert.Equal([MessageType.Challenge], sent);
        Assert.InRange(bytes, 1, 32);
        var session = Assert.Single(fixture.Network.Sessions);
        Assert.Equal(SessionState.Connecting, session.State);
        Assert.Null(session.Player);
        Assert.DoesNotContain(fixture.World.Players, player => player is not null);

        fixture.Now += TimeSpan.FromSeconds(4);
        fixture.Pump();
        Assert.Equal(SessionState.Closed, session.State);
        Assert.Equal("No answer to the challenge in time.", session.CloseReason);
    }

    // ReviewV10 F-3: the answer was due 3 s after the accept, so a host whose frame (a world loading)
    // took longer refused the guest in the tick that read the Hello.
    [Fact]
    public void ALongFrameOfTheHostDoesNotRefuseTheHelloItHeldBack()
    {
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var guest = fixture.Listener.Connect();
        fixture.Pump();
        var session = Assert.Single(fixture.Network.Sessions);
        var hello = new NetWriter(256);
        new Hello(0, "tests", [new KeyValuePair<string, string>("NAME", "guest")]).Write(ref hello);
        Assert.True(guest.TrySend(hello.Written.ToArray()));
        fixture.Now += TimeSpan.FromSeconds(5);
        fixture.Pump();
        Assert.Equal(SessionState.Connecting, session.State);
        Assert.Null(session.CloseReason);

        fixture.Now += TimeSpan.FromSeconds(4);
        fixture.Pump();
        Assert.Equal("No answer to the challenge in time.", session.CloseReason);
    }

    [Fact]
    public void AWrongAnswerToTheChallengeClosesTheSession()
    {
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var connection = fixture.Listener.Connect();
        var hello = new NetWriter(256);
        new Hello(0, "tests", [new KeyValuePair<string, string>("NAME", "guesser")]).Write(ref hello);
        Assert.True(connection.TrySend(hello.Written.ToArray()));
        fixture.Network.ReceiveAll();
        fixture.Network.SendUpdates();
        var session = Assert.Single(fixture.Network.Sessions);
        var sink = new ArrayBufferWriter<byte>();
        Assert.True(connection.TryReceive(sink));
        var reader = new NetReader(sink.WrittenSpan);
        Assert.True(MessageFrame.TryRead(ref reader, out var type, out var data));
        Assert.Equal(MessageType.Challenge, type);
        var answer = new NetWriter(16);
        new ChallengeAnswer(unchecked(Challenge.Read(data).Value + 1)).Write(ref answer);
        Assert.True(connection.TrySend(answer.Written.ToArray()));
        fixture.Network.ReceiveAll();

        Assert.Equal(SessionState.Closed, session.State);
        Assert.Contains("Protocol error", session.CloseReason, StringComparison.Ordinal);
        Assert.Null(session.Player);
    }

    [Fact]
    public void StuckPrecachingClientIsClosedAfterLoadTimeout()
    {
        var fixture = new Fixture(TimeSpan.FromSeconds(5));
        var stuck = StuckClient(fixture, "stuck");
        for (var frame = 0; frame < 200 && ServerSession(fixture, "stuck").State != SessionState.Precaching; frame++)
        {
            fixture.Pump(raw: stuck);
        }

        Assert.Equal(SessionState.Precaching, ServerSession(fixture, "stuck").State);

        fixture.Now += TimeSpan.FromSeconds(6);
        fixture.Network.ReceiveAll();
        var refused = ServerSession(fixture, "stuck");
        Assert.Contains("did not finish loading", refused.CloseReason, StringComparison.Ordinal);

        fixture.Network.SendUpdates();
        Assert.Empty(fixture.Network.Sessions);

        // Слот свободен: новое подключение с того же адреса принимают.
        var next = StuckClient(fixture, "next");
        Assert.Single(fixture.Network.Sessions);
        Assert.Null(ServerSession(fixture, "next").CloseReason);
    }

    [Fact]
    public void HelloBuildWithControlCharactersIsCleanedInLog()
    {
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var lines = new List<string>();
        fixture.World.Log = lines.Add;
        var connection = fixture.Listener.Connect();
        var build = "\x1b[2J\n[Server] Client 0 'Admin' connected" + new string('x', 200);
        RawHandshake.Welcome(connection, fixture.Network, new Hello(0, build, [new KeyValuePair<string, string>("NAME", "spy")]));

        var line = Assert.Single(lines, line => line.Contains("connected"));
        Assert.DoesNotContain("\x1b", line, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", line, StringComparison.Ordinal);
        var logged = line.Substring(line.IndexOf("connected (", StringComparison.Ordinal) + "connected (".Length);
        Assert.True(logged.Length <= ClientRules.MaxBuild + 2, $"build echo too long: {logged.Length}");
    }

    [Fact]
    public void DisconnectReasonWithControlCharactersIsCleanedInLog()
    {
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var lines = new List<string>();
        fixture.World.Log = lines.Add;
        var connection = fixture.Listener.Connect();
        RawHandshake.Welcome(connection, fixture.Network, new Hello(0, "tests", [new KeyValuePair<string, string>("NAME", "quitter")]));
        var session = ServerSession(fixture, "quitter");
        var writer = new NetWriter(1024);
        var reason = "bye\x1b[2J\n\u00A7CF00" + new string('y', 200);
        new Disconnect(reason).Write(ref writer);
        Assert.True(connection.TrySend(writer.Written.ToArray()));
        fixture.Network.ReceiveAll();

        var line = Assert.Single(lines, line => line.Contains("closed"));
        Assert.DoesNotContain("\x1b", line, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", line, StringComparison.Ordinal);
        var logged = line.Substring(line.IndexOf("closed: ", StringComparison.Ordinal) + "closed: ".Length);
        Assert.True(logged.Length <= "Client left: ".Length + ClientRules.MaxText, $"reason too long: {logged.Length}");
        Assert.DoesNotContain("\x1b", session.CloseReason, StringComparison.Ordinal);
    }

    // ReviewV2 #130: engine markup (§C/§Z/§L) and line/paragraph separators never survive
    // player text; a lone § with no markup behind it stays literally.
    [Fact]
    public void PlayerTextMarkupIsStrippedWithoutChangingSizeOrColor()
    {
        Assert.Equal("Admin", ClientRules.Printable("§Z99§CF00Admin", ClientRules.MaxName));
        Assert.Equal("Hi", ClientRules.Printable("§LQUIT§cHi", ClientRules.MaxName));
        Assert.Equal("ab", ClientRules.Printable("a" + (char)8232 + "b" + (char)8233, ClientRules.MaxName));
        Assert.Equal("Admin", ClientRules.Printable("\u00A7\u200BCF00Admin", ClientRules.MaxName));
        Assert.Equal("Admin", ClientRules.Printable("\u00A7\u0001CF00Admin", ClientRules.MaxName));
        Assert.Equal("Admin", ClientRules.Printable("\u00A7\u00A7cCF00Admin", ClientRules.MaxName));
        Assert.Equal("Admin", ClientRules.Printable("\u00A7C F0Admin", ClientRules.MaxName));
        Assert.Equal("x", ClientRules.Printable("\u00A7C\u00A7z10FFFx", ClientRules.MaxName));
        Assert.Equal("Admin", ClientRules.Printable("§p1Admin", ClientRules.MaxName));
        Assert.Equal("Admin", ClientRules.Printable("§pqAdmin", ClientRules.MaxName));
        Assert.Equal("Admin", ClientRules.Printable("§§cp1Admin", ClientRules.MaxName));
        Assert.Equal("\u00A7x", ClientRules.Printable("\u00A7x", ClientRules.MaxName));
        Assert.Equal("abc\u00A7", ClientRules.Printable("abc\u00A7", ClientRules.MaxName));
        Assert.Equal("\u00A71x", ClientRules.Printable("\u00A71x", ClientRules.MaxName));
        Assert.Equal("\u00A7", ClientRules.Printable("\u00A7", ClientRules.MaxName));
        Assert.Equal("a \u00A7 b", ClientRules.Printable("a \u00A7 b", ClientRules.MaxName));
        Assert.Equal("\u00A7", ClientRules.Printable("\u00A7\u00A7c", ClientRules.MaxName));
        Assert.Equal("\u00A7", ClientRules.Printable("\u00A7\u00A7LQUIT", ClientRules.MaxName));
        // ReviewV6 #284 (#243 rest): the Z/z branches at the boundary - a dropped
        // sequence puts the emitted section sign next to the size digits ahead.
        Assert.Equal("X", ClientRules.Printable("§§C123Z45X", ClientRules.MaxName));
        Assert.Equal("X", ClientRules.Printable("§§C123z45X", ClientRules.MaxName));
        Assert.Equal("§Z00X", ClientRules.Printable("§§C123Z00X", ClientRules.MaxName));
        // ReviewV6 #284 (#243 rest): the same sequences straight in the text, with no removal
        // before them to collapse - "§Z99§CF00Admin" above passes even without SkipMarkup's Z
        // branch, because the §C removal collapses the boundary behind it.
        Assert.Equal("Admin", ClientRules.Printable("§Z99Admin", ClientRules.MaxName));
        Assert.Equal("Admin", ClientRules.Printable("§z45Admin", ClientRules.MaxName));
        Assert.Equal("§Z00Admin", ClientRules.Printable("§Z00Admin", ClientRules.MaxName));
    }

    // ReviewV5 N5-1: an §L token completed across a removal ends before its blank or section
    // sign, like SkipMarkup's. Run to the input end, it used to step past it, and the next
    // boundary stackalloc'd a negative window: "§§§cL" in a Disconnect killed the server.
    [Theory]
    [InlineData("\u00A7\u00A7\u00A7cL", "\u00A7")]
    [InlineData("x\u00A7\u00A7cLab cd", "x cd")]
    [InlineData("x\u00A7\u00A7cLab\u00A7c", "x")]
    public void MarkupLTokenAcrossARemovalKeepsItsStopAndTheInputEnd(string value, string expected) =>
        Assert.Equal(expected, ClientRules.Printable(value, ClientRules.MaxName));

    // ReviewV4 #223 (N4-1): nested markup shed one layer a pass, so one message stalled the
    // server tick for seconds. The strip is a single left-to-right pass now. Its time is held
    // against a plain text of the same length measured in the same run (a busy machine slows
    // both alike), the best of several runs each, so one preempted run decides nothing: one
    // layer a pass costs thousands of times the plain text, one pass a few times.
    [Fact]
    public void PrintableHandlesNestedMarkupInLinearTime()
    {
        var nested = new string('\u00A7', 21000) + new string('c', 21000);
        var plain = new string('c', nested.Length);
        ClientRules.Printable(nested, ClientRules.MaxText);
        ClientRules.Printable(plain, ClientRules.MaxText);
        var best = TimeSpan.MaxValue;
        var floor = TimeSpan.MaxValue;
        for (var run = 0; run < 7; run++)
        {
            var clock = Stopwatch.StartNew();
            ClientRules.Printable(plain, ClientRules.MaxText);
            floor = clock.Elapsed < floor ? clock.Elapsed : floor;
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            clock.Restart();
            var text = ClientRules.Printable(nested, ClientRules.MaxText);
            best = clock.Elapsed < best ? clock.Elapsed : best;
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Assert.Equal(string.Empty, text);
            Assert.True(allocated < 2 * 1024 * 1024, $"allocated {allocated} bytes");
        }

        Assert.True(best < floor * 20, $"took {best}, a plain text of the same length {floor}");
    }

    // ReviewV4 #223 (N4-1): an overlong reason used to run the markup strip over tens of
    // kilobytes on the server tick; it closes the session as a protocol error instead.
    [Fact]
    public void DisconnectWithAHugeReasonClosesTheSessionWithoutParsingMarkup()
    {
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var connection = fixture.Listener.Connect();
        var writer = new NetWriter(128 * 1024);
        new Disconnect(new string('\u00A7', 21000) + new string('c', 21000)).Write(ref writer);
        fixture.Network.ReceiveAll();
        var session = Assert.Single(fixture.Network.Sessions);
        Assert.True(connection.TrySend(writer.Written.ToArray()));
        fixture.Network.ReceiveAll();

        Assert.Equal(SessionState.Closed, session.State);
        Assert.Contains("Protocol error", session.CloseReason, StringComparison.Ordinal);
        Assert.Empty(fixture.Network.Sessions);
    }

    // #290 Linux/UDP: a game command that crossed a world change (a guest's click while the
    // host changes the map, cutscene_next when a video ends) reached a loading session and
    // closed it as a protocol error. It is dropped now; an overlong one still closes the session.
    [Fact]
    public void GameCommandOfALoadingSessionIsDroppedWithoutClosingIt()
    {
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var connection = fixture.Listener.Connect();
        RawHandshake.Welcome(connection, fixture.Network, new Hello(0, "tests", [new KeyValuePair<string, string>("NAME", "loader")]));
        var session = ServerSession(fixture, "loader");
        Assert.NotEqual(SessionState.InGame, session.State);

        var command = new NetWriter(256);
        new GameCommand("cutscene_next").Write(ref command);
        Assert.True(connection.TrySend(command.Written.ToArray()));
        fixture.Network.ReceiveAll();
        Assert.Null(session.CloseReason);
        Assert.NotEqual(SessionState.Closed, session.State);

        var overlong = new NetWriter(4096);
        new GameCommand(new string('x', ClientRules.MaxText + 1)).Write(ref overlong);
        Assert.True(connection.TrySend(overlong.Written.ToArray()));
        fixture.Network.ReceiveAll();
        Assert.Contains("Protocol error", session.CloseReason, StringComparison.Ordinal);
    }

    // ReviewV4 #223 (N4-1): variable values rode the markup strip with no length cap, like
    // chat before Talks; longer than MaxValue is a protocol error now.
    [Fact]
    public void ClientVariablesOverTheValueLimitCloseTheSession()
    {
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var connection = fixture.Listener.Connect();
        RawHandshake.Welcome(connection, fixture.Network, new Hello(0, "tests", [new KeyValuePair<string, string>("NAME", "chatter")]));
        var session = ServerSession(fixture, "chatter");

        var writer = new NetWriter(1024);
        new ClientVars([new KeyValuePair<string, string>("TEAM", new string('t', 300))]).Write(ref writer);
        Assert.True(connection.TrySend(writer.Written.ToArray()));
        fixture.Network.ReceiveAll();

        Assert.Equal(SessionState.Closed, session.State);
        Assert.Contains("Protocol error", session.CloseReason, StringComparison.Ordinal);
        Assert.Empty(fixture.Network.Sessions);
    }

    [Fact]
    public void FifthConnectionFromOneAddressIsRefused()
    {
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var connections = new List<IConnection>();
        for (var i = 0; i < 5; i++)
        {
            connections.Add(fixture.Listener.Connect());
        }

        fixture.Network.ReceiveAll();
        Assert.Equal(5, fixture.Network.Sessions.Count);
        Assert.Contains("address", fixture.Network.Sessions[^1].CloseReason, StringComparison.Ordinal);
        foreach (var session in fixture.Network.Sessions.Take(4))
        {
            Assert.Null(session.CloseReason);
        }

        fixture.Network.SendUpdates();
        Assert.Equal(4, fixture.Network.Sessions.Count);
    }

    [Fact]
    public void TrustedListenerIsExemptFromPerAddressLimit()
    {
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var trusted = new LoopbackListener();
        fixture.Network.AddListener(trusted, trusted: true);
        for (var i = 0; i < 5; i++)
        {
            trusted.Connect();
        }

        fixture.Network.ReceiveAll();
        Assert.Equal(5, fixture.Network.Sessions.Count);
        foreach (var session in fixture.Network.Sessions)
        {
            Assert.Null(session.CloseReason);
        }
    }

    private sealed class ScriptedListener(Queue<IConnection> pending) : IListener
    {
        public void Poll()
        {
        }

        public void Dispose()
        {
        }

        public bool TryAccept([NotNullWhen(true)] out IConnection? connection) => pending.TryDequeue(out connection);
    }

    [Fact]
    public void TheEventsASessionWaitsWithStopAtTheirBound()
    {
        // ReviewV9 muse-3: a session whose transport refuses kept every event until SendStall closed it.
        var type = typeof(Engine.Server.ServerNetwork);
        var append = type.GetMethod(PrivateMembers.ServerNetwork.Append, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.MakeGenericMethod(typeof(int));
        var pending = new List<int>();
        append.Invoke(null, [pending, new List<int> { 1, 2, 3 }, 5]);
        append.Invoke(null, [pending, new List<int> { 4, 5, 6, 7 }, 5]);
        append.Invoke(null, [pending, new List<int> { 8 }, 5]);

        Assert.Equal([1, 2, 3, 4, 5], pending);
        Assert.True((int)type.GetField(PrivateMembers.ServerNetwork.MaxPendingEvents, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)! > ushort.MaxValue);
    }

    private sealed class FakeConnection(IPEndPoint? remote) : IConnection
    {
        public int Id => 1;

        public LinkState State { get; private set; } = LinkState.Connected;

        public TimeSpan RoundTrip => TimeSpan.Zero;

        public IPEndPoint? RemoteEndPoint => remote;

        public bool TrySend(ReadOnlySpan<byte> message) => true;

        public bool TryReceive(IBufferWriter<byte> message) => false;

        public void Dispose() => State = LinkState.Closed;
    }

    [Fact]
    public void LoopbackAddressIsExemptFromPerAddressLimit()
    {
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>([
            new FakeConnection(new IPEndPoint(IPAddress.Loopback, 1001)),
            new FakeConnection(new IPEndPoint(IPAddress.Loopback, 1002)),
        ]);
        fixture.Network.AddListener(new ScriptedListener(pending));
        fixture.Network.ReceiveAll();
        fixture.Network.ReceiveAll();

        Assert.Equal(2, fixture.Network.Sessions.Count);
        foreach (var session in fixture.Network.Sessions)
        {
            Assert.Null(session.CloseReason);
        }
    }

    [Fact]
    public void AddressesFromOneSlash64ShareOneLimit()
    {
        // ReviewV3 №182: privacy-адреса одного хоста (/64) — один лимит.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        for (var i = 1; i <= 4; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("2001:db8::" + i), 1000 + i))); }
        pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("2001:db9::1"), 2001)));
        pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("2001:db8::5"), 1005)));
        fixture.Network.AddListener(new ScriptedListener(pending));
        fixture.Network.ReceiveAll();
        Assert.Equal(6, fixture.Network.Sessions.Count);
        // ReviewV5 #261 (N5-2): the /64 group keeps at most two silent sessions; the extras
        // supersede the oldest and the newcomer is admitted - a freed slot takes it.
        foreach (var session in fixture.Network.Sessions.Take(3))
        { Assert.Contains("Superseded", session.CloseReason, StringComparison.Ordinal); }
        Assert.Null(fixture.Network.Sessions[3].CloseReason);
        Assert.Null(fixture.Network.Sessions[4].CloseReason);
        Assert.Null(fixture.Network.Sessions[5].CloseReason);
    }

    [Fact]
    public void Ipv4MappedAndIpv4ShareOneLimit()
    {
        // ReviewV3 №182: ::ffff:10.0.0.5 и 10.0.0.5 — один лимит.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        for (var i = 1; i <= 4; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("::ffff:10.0.0.5"), 1000 + i))); }
        pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.0.5"), 2005)));
        fixture.Network.AddListener(new ScriptedListener(pending));
        fixture.Network.ReceiveAll();
        Assert.Equal(5, fixture.Network.Sessions.Count);
        // ReviewV5 #261 (N5-2): one address keeps at most two silent sessions; the extras
        // supersede the oldest and the newcomer is admitted - a freed slot takes it.
        foreach (var session in fixture.Network.Sessions.Take(3))
        { Assert.Contains("Superseded", session.CloseReason, StringComparison.Ordinal); }
        Assert.Null(fixture.Network.Sessions[3].CloseReason);
        Assert.Null(fixture.Network.Sessions[4].CloseReason);
    }

    [Fact]
    public void ConnectingSessionsDoNotConsumeClientSlots()
    {
        // ReviewV3 №182: 16 висящих Connecting не держат сервер полным для настоящего Hello.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        for (var i = 1; i <= 16; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.1." + i), 1000 + i))); }
        fixture.Network.AddListener(new ScriptedListener(pending));
        fixture.Network.ReceiveAll();
        Assert.Equal(16, fixture.Network.Sessions.Count);
        var real = StuckClient(fixture, "real");
        Assert.Null(ServerSession(fixture, "real").CloseReason);
        Assert.NotEqual(SessionState.Connecting, ServerSession(fixture, "real").State);
    }

    [Fact]
    public void AddressBurstEvictsOnlyItsOwnOldest()
    {
        // ReviewV6 #268 (N6-1): the newcomer is the 5th from its address - only that
        // address's own oldest yields; the global cap never sees the refused pile.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        for (var i = 1; i <= 28; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.3." + i), 1000 + i))); }
        for (var i = 1; i <= 4; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.9.9"), 2000 + i))); }
        pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.9.9"), 2005)));
        fixture.Network.AddListener(new ScriptedListener(pending));
        fixture.Network.ReceiveAll();
        Assert.Equal(33, fixture.Network.Sessions.Count);
        Assert.Null(fixture.Network.Sessions[0].CloseReason);
        Assert.Contains("Superseded", fixture.Network.Sessions[28].CloseReason, StringComparison.Ordinal);
        Assert.Contains("Superseded", fixture.Network.Sessions[29].CloseReason, StringComparison.Ordinal);
        Assert.Contains("Superseded", fixture.Network.Sessions[30].CloseReason, StringComparison.Ordinal);
        Assert.Null(fixture.Network.Sessions[^1].CloseReason);
    }

    [Fact]
    public void OldestSilentSessionYieldsToTheNewcomer()
    {
        // ReviewV4 No.233 (N4-2): three silent sessions from one address leave the first
        // superseded and the third accepted; the address never holds more than two live ones.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        for (var i = 1; i <= 3; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.9.7"), 3000 + i))); }
        fixture.Network.AddListener(new ScriptedListener(pending));
        fixture.Network.ReceiveAll();
        Assert.Equal(3, fixture.Network.Sessions.Count);
        Assert.Contains("Superseded", fixture.Network.Sessions[0].CloseReason, StringComparison.Ordinal);
        Assert.Null(fixture.Network.Sessions[1].CloseReason);
        Assert.Null(fixture.Network.Sessions[2].CloseReason);
    }

    [Fact]
    public void FloodFromOneAddressLeavesRoomForAnother()
    {
        // ReviewV4 No.233 (N4-2): forged ConnectRequests hold Connecting slots too, but one
        // address keeps at most two silent sessions, so a flood from one address cannot fill the
        // global pending cap against a real client from another.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        for (var i = 1; i <= 6; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.7.7"), 1000 + i))); }
        pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.8.8"), 2005)));
        fixture.Network.AddListener(new ScriptedListener(pending));
        fixture.Network.ReceiveAll();
        Assert.Equal(7, fixture.Network.Sessions.Count);
        Assert.Null(fixture.Network.Sessions[^1].CloseReason);
        Assert.Equal(4, fixture.Network.Sessions.Count(session => session.CloseReason is not null && session.CloseReason.Contains("Superseded", StringComparison.Ordinal)));
    }

    [Fact]
    public void BurstFromOneAddressDoesNotEvictWaitingClientFromAnother()
    {
        // ReviewV6 #268 (N6-1): refused sessions must not feed the global Connecting
        // count - a burst from one address used to evict a waiting client elsewhere.
        // ReviewV7 N7-3: a small cap through the options, so the burst actually reaches
        // it - at the raised cap of 256 the 41-request burst never did and the #268
        // mutants (counting the refused, the whole fix reverted) passed.
        var fixture = new Fixture(TimeSpan.FromMinutes(2), maxConnecting: 8);
        var pending = new Queue<IConnection>();
        pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.8.8"), 2005)));
        for (var i = 1; i <= 40; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.7.7"), 1000 + i))); }
        fixture.Network.AddListener(new ScriptedListener(pending));
        fixture.Network.ReceiveAll();
        Assert.Equal(41, fixture.Network.Sessions.Count);
        Assert.Null(fixture.Network.Sessions[0].CloseReason);
    }
    [Fact]
    public void BurstFromOneAddressEvictsOnlyItsOwnOldestAtTheGlobalCap()
    {
        // ReviewV6 #290 (#268 rest): the per-address eviction runs before the
        // global one. The foreign client is the oldest session overall, so a
        // global-first order would evict it and then the burst address's own
        // oldest too - two refusals for one arrival. Correct order: exactly
        // one refusal, the burst address's own oldest.
        var fixture = new Fixture(TimeSpan.FromMinutes(2), maxConnecting: 8);
        var pending = new Queue<IConnection>();
        pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.3.1"), 2005)));
        for (var i = 1; i <= 2; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.7.7"), 1000 + i))); }
        for (var i = 1; i <= 5; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.4." + i), 3000 + i))); }
        pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.7.7"), 1003)));
        fixture.Network.AddListener(new ScriptedListener(pending));
        fixture.Network.ReceiveAll();
        Assert.Equal(9, fixture.Network.Sessions.Count);
        Assert.Null(fixture.Network.Sessions[0].CloseReason);
        Assert.Contains("Superseded", fixture.Network.Sessions[1].CloseReason, StringComparison.Ordinal);
        Assert.All(fixture.Network.Sessions.Skip(2), session => Assert.Null(session.CloseReason));
    }

    [Fact]
    public void ArrivalOverItsAddressCapEvictsNobody()
    {
        // ReviewV6 #284 (N6-4, owner's decision of 2026-11-12): the address's cap is checked
        // before the global eviction. The global cap is full and the newcomer's address (the
        // loopback queue reports none and shares one key) already holds four sessions: the
        // newcomer is refused by its address's cap and the oldest silent session elsewhere
        // stays - before, it yielded first and the eviction bought nothing.
        var fixture = new Fixture(TimeSpan.FromMinutes(2), maxConnecting: 5);
        var pending = new Queue<IConnection>([new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.6.1"), 1001))]);
        fixture.Network.AddListener(new ScriptedListener(pending));
        fixture.Network.ReceiveAll();
        for (var i = 0; i < 4; i++) { fixture.Listener.Connect(); }
        fixture.Network.ReceiveAll();
        Assert.Equal(5, fixture.Network.Sessions.Count);
        Assert.All(fixture.Network.Sessions, session => Assert.Null(session.CloseReason));
        fixture.Listener.Connect();
        fixture.Network.ReceiveAll();
        Assert.Null(fixture.Network.Sessions[0].CloseReason);
        Assert.Contains("your address", fixture.Network.Sessions[^1].CloseReason, StringComparison.Ordinal);
        Assert.Single(fixture.Network.Sessions, session => session.CloseReason is not null);
    }

    [Fact]
    public void ArrivalAtItsAddressCapSupersedesItsOwnOldest()
    {
        // ReviewV6 #284 (N6-4): the address's own eviction comes before its total cap. Two
        // sessions past Hello and two silent ones fill the address's cap of four; the newcomer
        // is its third silent one, so the oldest silent one yields and the newcomer fits - an
        // address cap checked first would refuse the newcomer instead.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var address = IPAddress.Parse("10.0.8.1");
        var pending = new Queue<IConnection>();
        fixture.Network.AddListener(new ScriptedListener(pending));
        // One at a time: three silent at once would already make the oldest yield.
        for (var i = 0; i < 2; i++)
        {
            pending.Enqueue(new HelloConnection(new IPEndPoint(address, 1000 + i), $"player{i}"));
            fixture.Network.ReceiveAll();
            fixture.Network.SendUpdates();
            fixture.Network.ReceiveAll();
        }

        Assert.Equal(2, fixture.Network.Sessions.Count);
        Assert.All(fixture.Network.Sessions, session => Assert.NotEqual(SessionState.Connecting, session.State));
        for (var i = 0; i < 2; i++) { pending.Enqueue(new FakeConnection(new IPEndPoint(address, 2000 + i))); }
        fixture.Network.ReceiveAll();
        Assert.All(fixture.Network.Sessions, session => Assert.Null(session.CloseReason));
        pending.Enqueue(new FakeConnection(new IPEndPoint(address, 3000)));
        fixture.Network.ReceiveAll();
        Assert.Contains("Superseded", fixture.Network.Sessions[2].CloseReason, StringComparison.Ordinal);
        Assert.Null(fixture.Network.Sessions[^1].CloseReason);
        Assert.Single(fixture.Network.Sessions, session => session.CloseReason is not null);
    }

    // A peer with an address that says Hello once, answers the Challenge (ReviewV9 N9-1), then nothing.
    private sealed class HelloConnection(IPEndPoint remote, string name) : IConnection
    {
        private bool _said;
        private ulong? _challenge;

        public int Id => 1;

        public LinkState State { get; private set; } = LinkState.Connected;

        public TimeSpan RoundTrip => TimeSpan.Zero;

        public IPEndPoint? RemoteEndPoint => remote;

        public bool TrySend(ReadOnlySpan<byte> message)
        {
            var reader = new NetReader(message);
            while (MessageFrame.TryRead(ref reader, out var type, out var data))
            {
                if (type == MessageType.Challenge) { _challenge = Challenge.Read(data).Value; }
            }

            return true;
        }

        public bool TryReceive(IBufferWriter<byte> message)
        {
            var writer = new NetWriter(256);
            if (!_said)
            {
                _said = true;
                new Hello(0, "tests", [new KeyValuePair<string, string>("NAME", name)]).Write(ref writer);
            }
            else if (_challenge is { } value)
            {
                _challenge = null;
                new ChallengeAnswer(value).Write(ref writer);
            }
            else
            {
                return false;
            }

            message.Write(writer.Written);
            return true;
        }

        public void Dispose() => State = LinkState.Closed;
    }

    // A peer with an address that keeps sending: each message is frames of Controls without
    // records, harmless before Hello, frames * 6 bytes long (no frames - an empty message).
    private sealed class FloodConnection(IPEndPoint remote, int frames, int supply) : IConnection
    {
        public int Taken { get; private set; }

        public int Id => 1;

        public LinkState State { get; set; } = LinkState.Connected;

        public TimeSpan RoundTrip => TimeSpan.Zero;

        public IPEndPoint? RemoteEndPoint => remote;

        public bool TrySend(ReadOnlySpan<byte> message) => true;

        public bool TryReceive(IBufferWriter<byte> message)
        {
            if (Taken == supply) { return false; }
            Taken++;
            var span = message.GetSpan(frames * 6)[..(frames * 6)];
            for (var i = 0; i < frames; i++)
            {
                // Type, length 1 (little-endian), a count of 0 records.
                span[i * 6] = (byte)MessageType.Controls;
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(i * 6 + 1, 4), 1);
                span[i * 6 + 5] = 0;
            }

            message.Advance(frames * 6);
            return true;
        }

        public void Dispose() => State = LinkState.Closed;
    }

    [Fact]
    public void ASessionReadsATicksMessagesHoweverOftenTheServerReceives()
    {
        // ReviewV9 muse-1: Receive read a session's queue out every frame - with no budget for the
        // messages, only for the accepts. A tick reads 1024 messages or 256 KB of one session, the
        // rest waits for the next tick, and a link that closed is closed only once it is read out.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        fixture.Network.AddListener(new ScriptedListener(pending));
        var many = new FloodConnection(new IPEndPoint(IPAddress.Parse("10.5.0.1"), 1000), 0, 5000);
        var large = new FloodConnection(new IPEndPoint(IPAddress.Parse("10.5.0.2"), 1000), 1000, 5000);
        var closed = new FloodConnection(new IPEndPoint(IPAddress.Parse("10.5.0.3"), 1000), 0, 1500) { State = LinkState.Closed };
        pending.Enqueue(many);
        pending.Enqueue(large);
        pending.Enqueue(closed);

        fixture.Now = TimeSpan.FromMilliseconds(1000);
        for (var frame = 0; frame < 49; frame++)
        {
            fixture.Network.ReceiveAll();
            fixture.Now += TimeSpan.FromMilliseconds(1);
        }

        Assert.Equal(1024, many.Taken);
        Assert.Equal(44, large.Taken); // 43 * 6000 B is under 256 KB, the 44th begins under it
        Assert.Equal(1024, closed.Taken);
        var session = Assert.Single(fixture.Network.Sessions, session => session.Connection == closed);
        Assert.Null(session.CloseReason);

        fixture.Now = TimeSpan.FromMilliseconds(1050);
        fixture.Network.ReceiveAll();
        Assert.Equal(2048, many.Taken);
        Assert.Equal(88, large.Taken);
        Assert.Equal(1500, closed.Taken);
        Assert.Equal("Connection closed.", session.CloseReason);
    }

    [Fact]
    public void BurstAcceptIsBoundedAndCheapBeforeHello()
    {
        // ReviewV6 #270 (N6-3): one ReceiveAll takes at most MaxAcceptsPerTick
        // connections, and a pre-Hello session holds no ~350 KB mirror. The burst runs on
        // a few fresh servers and the cheapest counts: in the whole parallel suite a late
        // tier-up or first-touch work can land in a single measurement.
        var seen = new List<long>();
        for (var run = 0; run < AcceptRuns; run++)
        {
            var fixture = new Fixture(TimeSpan.FromMinutes(2));
            var pending = new Queue<IConnection>();
            for (var i = 1; i <= 400; i++)
            { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.1.0." + (i % 200 + 1)), 3000 + i))); }
            fixture.Network.AddListener(new ScriptedListener(pending));
            fixture.Network.ReceiveAll();
            Assert.Equal(64, fixture.Network.Sessions.Count);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var round = 0; round < 5; round++) { fixture.ReceiveNextTick(); }
            seen.Add(GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.Equal(384, fixture.Network.Sessions.Count);
        }
        Assert.True(seen.Min() < 4_000_000, $"pre-Hello accepts allocated at least {seen.Min()} bytes: [{string.Join(", ", seen)}]");
    }

    // Fresh servers an accept test measures; the cheapest run counts.
    private const int AcceptRuns = 4;
    [Fact]
    public void AcceptAtFullConnectingCapAllocatesLittleForIpv6()
    {
        // ReviewV7 N7-1: at the raised cap an accept used to recompute every session's
        // address key (address bytes, a new IPAddress, ToString, the host's own-address
        // scan) twice per accept - hundreds of KB per IPv6 accept. The key is computed
        // once, at accept; a settled accept allocates almost nothing. The cheapest of a few
        // fresh servers counts, as in the burst test above.
        var seen = new List<long>();
        for (var run = 0; run < AcceptRuns; run++)
        {
            var fixture = new Fixture(TimeSpan.FromMinutes(2));
            var pending = new Queue<IConnection>();
            for (var i = 1; i <= 272; i++)
            { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse($"2001:db8:{i:x}::1"), 3000 + i))); }
            fixture.Network.AddListener(new ScriptedListener(pending));
            for (var round = 0; round < 4; round++) { fixture.ReceiveNextTick(); }
            Assert.Equal(256, fixture.Network.Sessions.Count);
            fixture.Now += TimeSpan.FromMilliseconds(50);
            var before = GC.GetAllocatedBytesForCurrentThread();
            fixture.Network.ReceiveAll();
            seen.Add(GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.Equal(272, fixture.Network.Sessions.Count);
        }
        Assert.True(seen.Min() < 4096L * 16, $"16 accepts at the cap allocated at least {seen.Min()} bytes: [{string.Join(", ", seen)}]");
    }

    [Fact]
    public void ReusedSessionIdsStayUniqueAndTakeLowestFree()
    {
        // ReviewV7 N7-7: ids are unique and the smallest free one goes first, as before
        // the stack of #270 - the campaign host is the smallest session id.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        for (var i = 1; i <= 3; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.5." + i), 4000 + i))); }
        fixture.Network.AddListener(new ScriptedListener(pending));
        fixture.Network.ReceiveAll();
        Assert.Equal([0, 1, 2], fixture.Network.Sessions.Select(session => session.Id).ToArray());
        fixture.Network.Sessions[0].Connection.Dispose();
        fixture.Network.ReceiveAll();
        fixture.Network.Sessions.Single(session => session.Id == 2).Connection.Dispose();
        fixture.Network.ReceiveAll();
        Assert.Single(fixture.Network.Sessions);
        pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.5.9"), 4009)));
        pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.5.10"), 4010)));
        fixture.Network.ReceiveAll();
        Assert.Equal([1, 0, 2], fixture.Network.Sessions.Select(session => session.Id).ToArray());
        Assert.Equal(3, fixture.Network.Sessions.Select(session => session.Id).Distinct().Count());
    }

    [Fact]
    public void TrustedSessionIsNeverEvictedByTheGlobalCap()
    {
        // ReviewV6 #269 (N6-2): the global eviction skips trusted sessions - the
        // mutant without the Trusted check evicted the host's own session first.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var trusted = new Queue<IConnection>([new FakeConnection(new IPEndPoint(IPAddress.Parse("10.9.9.9"), 4001))]);
        fixture.Network.AddListener(new ScriptedListener(trusted), trusted: true);
        var flood = new Queue<IConnection>();
        for (var i = 1; i <= 300; i++)
        { flood.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.2." + (i / 250 + 1) + "." + (i % 250 + 1)), 5000 + i))); }
        fixture.Network.AddListener(new ScriptedListener(flood));
        for (var round = 0; round < 6; round++) { fixture.ReceiveNextTick(); }
        var host = fixture.Network.Sessions[0];
        Assert.True(host.Trusted);
        Assert.Null(host.CloseReason);
    }

    [Fact]
    public void FloodFromManyAddressesLeavesWaitingClientRoomAtRaisedCap()
    {
        // ReviewV6 #269 (N6-2): at the raised cap a waiting client survives a flood
        // that filled the old cap of 32 several times over.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.8.8"), 2005)));
        for (var i = 1; i <= 120; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.3." + (i / 250 + 1) + "." + (i % 250 + 1)), 6000 + i))); }
        fixture.Network.AddListener(new ScriptedListener(pending));
        for (var round = 0; round < 3; round++) { fixture.ReceiveNextTick(); }
        Assert.Equal(121, fixture.Network.Sessions.Count);
        Assert.Null(fixture.Network.Sessions[0].CloseReason);
    }
    [Fact]
    public void WaitingClientYieldsOnlyPastTheRaisedCap()
    {
        // ReviewV6 #269: the recorded boundary itself - a waiting client holds its place up to
        // MaxConnecting live silent sessions and yields to the first arrival past it. This pins
        // the 256 cap and the 64-a-tick spread the attack arithmetic in network.md rests on.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0.8.8"), 2005)));
        for (var i = 1; i <= 255; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.4." + (i / 250 + 1) + "." + (i % 250 + 1)), 7000 + i))); }
        fixture.Network.AddListener(new ScriptedListener(pending));
        for (var round = 0; round < 4; round++) { fixture.ReceiveNextTick(); }
        Assert.Equal(256, fixture.Network.Sessions.Count);
        Assert.Null(fixture.Network.Sessions[0].CloseReason);
        pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.4.9.9"), 7999)));
        fixture.ReceiveNextTick();
        Assert.Contains("Superseded", fixture.Network.Sessions[0].CloseReason, StringComparison.Ordinal);
    }

    [Fact]
    public void TheAcceptBudgetIsATicksHoweverOftenTheServerReceives()
    {
        // ReviewV9 N9-2: the dedicated server receives every millisecond while a session is on its
        // way in; 64 a ReceiveAll was 64 a millisecond, and the eviction boundary of network.md fell.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        fixture.Network.AddListener(new ScriptedListener(pending));
        for (var i = 0; i < 300; i++)
        {
            pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse($"10.1.{i >> 8}.{i & 255}"), 1000)));
        }

        int Taken() => fixture.Network.Sessions.Count(session => session.Connection is FakeConnection);

        fixture.Now = TimeSpan.FromMilliseconds(1000);
        for (var frame = 0; frame < 49; frame++)
        {
            fixture.Network.ReceiveAll();
            fixture.Now += TimeSpan.FromMilliseconds(1);
        }

        Assert.Equal(64, Taken());
        fixture.Now = TimeSpan.FromMilliseconds(1050);
        fixture.Network.ReceiveAll();
        fixture.Network.ReceiveAll();
        Assert.Equal(128, Taken());
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public void ClientsHelloOutrunsAFloodOfNewAddressesForThreeTicks(int helloTick, bool admitted)
    {
        // ReviewV6 #269 (N6-2): a flood that takes the whole accept budget - 64 new
        // addresses a tick, 1280 a second at 20 Hz - on a full cap of 256 evicts one
        // waiting session per arrival, oldest first. A client taken in the middle of a
        // tick has its Hello read if it comes within MaxConnecting / MaxAcceptsPerTick
        // - 1 = 3 ticks of its accept; on the 4th it is the oldest and yields. The
        // boundary recorded in analysis/engine/network.md (ReviewV6 #284/#269).
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        fixture.Network.AddListener(new ScriptedListener(pending));
        var next = 0;
        void Flood(int count)
        {
            for (var i = 0; i < count; i++)
            {
                next++;
                pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse($"10.{(next >> 16) & 255}.{(next >> 8) & 255}.{next & 255}"), 1000)));
            }
        }

        // A server tick of 50 ms: the arrivals of one tick share their accept time.
        void Tick()
        {
            fixture.Now += TimeSpan.FromMilliseconds(50);
            fixture.Network.ReceiveAll();
        }

        for (var tick = 0; tick < 4; tick++) { Flood(64); Tick(); }
        Assert.Equal(256, fixture.Network.Sessions.Count(session => session.State == SessionState.Connecting && session.CloseReason is null));

        // The client's own connection, queued among the flood like any other arrival.
        var door = new LoopbackListener();
        var client = door.Connect();
        Assert.True(door.TryAccept(out var taken));
        Flood(32);
        pending.Enqueue(taken);
        Flood(31);
        Tick();
        var session = fixture.Network.Sessions.Single(candidate => candidate.Connection == taken);
        Assert.Null(session.CloseReason);
        // ReviewV9 N9-1: the session leaves Connecting only on the answer to its Challenge, so the
        // boundary holds for that answer: Hello a tick before it, the answer on helloTick.
        for (var tick = 1; tick <= helloTick; tick++)
        {
            if (tick == helloTick - 1)
            {
                var writer = new NetWriter(256);
                new Hello(0, "tests", [new KeyValuePair<string, string>("NAME", "real")]).Write(ref writer);
                Assert.True(client.TrySend(writer.Written.ToArray()));
            }

            Flood(64);
            Tick();
            if (tick == helloTick - 1)
            {
                fixture.Network.SendUpdates();
                RawHandshake.Answer(client);
            }
        }

        if (admitted)
        {
            Assert.Null(session.CloseReason);
            Assert.Equal(SessionState.Loading, session.State);
        }
        else
        {
            Assert.Contains("Superseded", session.CloseReason, StringComparison.Ordinal);
        }
    }

    private static bool OwnAddressesExpired(TimeSpan now, TimeSpan readAt) =>
        (bool)typeof(ServerNetwork).GetMethod(PrivateMembers.ServerNetwork.OwnAddressesExpired, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, [now, readAt])!;

    [Fact]
    public void OwnAddressCacheExpiresAfterAMinute()
    {
        // ReviewV6 #284 (N6-5): the host's own addresses are re-read after a
        // minute - cached forever, a network change regrouped the server's LAN.
        // The forever-cache mutant answers false at every age.
        var readAt = TimeSpan.FromMinutes(5);
        Assert.False(OwnAddressesExpired(readAt + TimeSpan.FromSeconds(59), readAt));
        Assert.True(OwnAddressesExpired(readAt + TimeSpan.FromMinutes(1), readAt));
        Assert.True(OwnAddressesExpired(readAt + TimeSpan.FromHours(1), readAt));
    }

    [Fact]
    public void OwnAddressesAreReadAgainAfterAMinute()
    {
        // ReviewV6 #284 (N6-5), by behaviour: the server moved to another /64 (another
        // network, DHCP). Within the minute the old addresses still count and the new
        // neighbours share one /64 key; past it the host's addresses are read again and
        // the neighbours keep their full addresses. One read serves every accept in
        // between. Mutants: no expiry at the call (cached forever) or no read time
        // stored (a read per accept) - red.
        var own = IPAddress.Parse("2001:db8:1::99");
        var reads = 0;
        var fixture = new Fixture(TimeSpan.FromMinutes(2), hostAddresses: () => { reads++; return [own]; }) { Now = TimeSpan.FromMinutes(10) };
        var pending = new Queue<IConnection>();
        fixture.Network.AddListener(new ScriptedListener(pending));
        List<ClientSession> Arrive(string prefix, int first)
        {
            for (var i = first; i < first + 5; i++)
            { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse(prefix + i), 1000 + i))); }
            fixture.Network.ReceiveAll();
            return [.. fixture.Network.Sessions.TakeLast(5)];
        }

        Assert.All(Arrive("2001:db8:1::", 1), session => Assert.Null(session.CloseReason));
        Assert.Equal(1, reads);

        own = IPAddress.Parse("2001:db8:2::99");
        fixture.Now += TimeSpan.FromSeconds(30);
        var stale = Arrive("2001:db8:2::", 1);
        Assert.Equal(3, stale.Count(session => session.CloseReason?.Contains("Superseded", StringComparison.Ordinal) == true));
        Assert.Equal(1, reads);

        fixture.Now += TimeSpan.FromSeconds(31);
        Assert.All(Arrive("2001:db8:2::", 11), session => Assert.Null(session.CloseReason));
        Assert.Equal(2, reads);
    }

    [Fact]
    public void LinkLocalHostsDoNotShareOneLimit()
    {
        // ReviewV4 No.234 (N4-3): five players on link-local addresses (a LAN party) are five
        // different hosts, not one /64.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        for (var i = 1; i <= 5; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("fe80::" + i), 1000 + i))); }
        fixture.Network.AddListener(new ScriptedListener(pending));
        fixture.Network.ReceiveAll();
        Assert.Equal(5, fixture.Network.Sessions.Count);
        foreach (var session in fixture.Network.Sessions)
        { Assert.Null(session.CloseReason); }
    }

    [Fact]
    public void HostsInTheServersOwnSlash64KeepFullAddresses()
    {
        // ReviewV4 #234 (N4-3): the server's own /64 is its LAN - five neighbours are
        // five hosts. A foreign global /64 still shares one limit (the last two get in).
        var fixture = new Fixture(TimeSpan.FromMinutes(2), IPAddress.Parse("2001:db8:1::99"));
        var pending = new Queue<IConnection>();
        for (var i = 1; i <= 5; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("2001:db8:1::" + i), 1000 + i))); }
        fixture.Network.AddListener(new ScriptedListener(pending));
        fixture.Network.ReceiveAll();
        Assert.Equal(5, fixture.Network.Sessions.Count);
        foreach (var session in fixture.Network.Sessions)
        { Assert.Null(session.CloseReason); }
        var foreign = new Queue<IConnection>();
        for (var i = 1; i <= 5; i++)
        { foreign.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("2001:db8:2::" + i), 2000 + i))); }
        fixture.Network.AddListener(new ScriptedListener(foreign));
        fixture.Network.ReceiveAll();
        Assert.Equal(10, fixture.Network.Sessions.Count);
        // ReviewV5 #261 (N5-2): the foreign /64 evicts-then-recounts too.
        foreach (var session in fixture.Network.Sessions.Skip(5).Take(3))
        { Assert.Contains("Superseded", session.CloseReason, StringComparison.Ordinal); }
        Assert.Null(fixture.Network.Sessions[8].CloseReason);
        Assert.Null(fixture.Network.Sessions[9].CloseReason);
    }
    [Fact]
    public void UniqueLocalHostsDoNotShareOneLimit()
    {
        // ReviewV4 No.234 (N4-3): same for unique-local addresses (a routed LAN without
        // global addresses).
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        for (var i = 1; i <= 5; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("fd00::" + i), 1000 + i))); }
        fixture.Network.AddListener(new ScriptedListener(pending));
        fixture.Network.ReceiveAll();
        Assert.Equal(5, fixture.Network.Sessions.Count);
        foreach (var session in fixture.Network.Sessions)
        { Assert.Null(session.CloseReason); }
    }

    [Fact]
    public void PendingCapEvictsTheOldestForTheNewcomer()
    {
        // ReviewV3 No.182: hanging Connecting never exceed MaxConnecting for long
        // (256 since ReviewV6 #269; accepts spread over ticks by #270).
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        for (var i = 1; i <= 257; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10." + (i / 65536) + "." + (i / 256 % 256) + "." + (i % 256)), 1000 + i))); }
        fixture.Network.AddListener(new ScriptedListener(pending));
        for (var round = 0; round < 5; round++) { fixture.ReceiveNextTick(); }
        Assert.Equal(257, fixture.Network.Sessions.Count);
        // ReviewV4 #233: the arrival past the cap supersedes the oldest silent session and is
        // itself admitted - hanging ConnectRequests do not close the door.
        Assert.Contains("Superseded", fixture.Network.Sessions[0].CloseReason, StringComparison.Ordinal);
        foreach (var session in fixture.Network.Sessions.Skip(1))
        { Assert.Null(session.CloseReason); }
    }

    [Fact]
    public void FullPendingCapDoesNotBlockARealClient()
    {
        // ReviewV4 #233: a full cap of hanging Connecting sessions from different
        // addresses (256 since ReviewV6 #269), then a real client says Hello and
        // gets in; the oldest hanging session yielded.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        for (var i = 1; i <= 256; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10." + (i / 65536) + "." + (i / 256 % 256) + "." + (i % 256)), 1000 + i))); }
        fixture.Network.AddListener(new ScriptedListener(pending));
        for (var round = 0; round < 4; round++) { fixture.ReceiveNextTick(); }
        var oldest = fixture.Network.Sessions[0];
        fixture.Now += TimeSpan.FromMilliseconds(50);
        var real = StuckClient(fixture, "real");
        Assert.Null(ServerSession(fixture, "real").CloseReason);
        Assert.NotEqual(SessionState.Connecting, ServerSession(fixture, "real").State);
        Assert.Contains("Superseded", oldest.CloseReason, StringComparison.Ordinal);
    }
    [Fact]
    public void TrustedListenerIsExemptFromGlobalPendingCap()
    {
        // ReviewV4 No.245 (N4-5): a flood of forged Connecting sessions must not lock the
        // host's trusted listener out - the trusted newcomer is admitted past the global cap.
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var pending = new Queue<IConnection>();
        for (var i = 1; i <= 32; i++)
        { pending.Enqueue(new FakeConnection(new IPEndPoint(IPAddress.Parse("10.0." + (i / 256) + "." + (i % 256)), 1000 + i))); }
        fixture.Network.AddListener(new ScriptedListener(pending));
        var trusted = new LoopbackListener();
        fixture.Network.AddListener(trusted, trusted: true);
        trusted.Connect();
        fixture.Network.ReceiveAll();
        Assert.Equal(33, fixture.Network.Sessions.Count);
        foreach (var session in fixture.Network.Sessions.Take(32))
        { Assert.Null(session.CloseReason); }
        Assert.Null(fixture.Network.Sessions[^1].CloseReason);
    }

    // ReviewV3 №186: контейнеры применения обновления на клиенте переиспользуются между пакетами.
    [Fact]
    public void ClientApplyUpdateStaysWithinByteBudgetPerPacket()
    {
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var gamers = new ServerSession[2];
        for (var i = 0; i < gamers.Length; i++) { gamers[i] = FullClient(fixture, "gamer" + i); }
        for (var frame = 0; frame < 400 && gamers.Any(g => g.State != SessionState.InGame); frame++)
        {
            fixture.Now += TimeSpan.FromMilliseconds(50);
            fixture.Pump(null, null);
            foreach (var g in gamers) { g.ReceiveAll(fixture.Clock); }
        }
        foreach (var g in gamers) { Assert.Equal(SessionState.InGame, g.State); }
        for (var frame = 0; frame < 50; frame++)
        {
            fixture.Now += TimeSpan.FromMilliseconds(50);
            fixture.Pump(null, null);
            foreach (var g in gamers) { g.ReceiveAll(fixture.Clock); }
        }
        // The steady state, as in the replication test below: 8 windows of 25 ticks, the cheapest
        // counts - in the whole parallel suite a late tier-up can land in a single 200-tick sum.
        // Alone the windows read 224 236 258 228 719 263 224 236 B a packet (the world's own
        // events cost the dear ones); the old 200-tick average (328) against 750 let the rollback
        // of #186 through (new created/updated lists a packet: +226, cheapest 450). The limit
        // sits ~65 B over the cheapest window; revise it as the replication test says.
        const int limit = 290, windowTicks = 25, windows = 8;
        var perPacket = new long[windows];
        for (var window = 0; window < windows; window++)
        {
            long cli = 0;
            for (var frame = 0; frame < windowTicks; frame++)
            {
                fixture.Now += TimeSpan.FromMilliseconds(50);
                fixture.Pump(null, null);
                foreach (var g in gamers)
                {
                    var b0 = GC.GetAllocatedBytesForCurrentThread();
                    g.ReceiveAll(fixture.Clock);
                    cli += GC.GetAllocatedBytesForCurrentThread() - b0;
                }
            }
            perPacket[window] = cli / windowTicks / gamers.Length;
        }
        Assert.True(perPacket.Min() <= limit, $"per-client-packet cli: cheapest {perPacket.Min()} (limit {limit}); windows: {string.Join(", ", perPacket)}");
    }

    // ReviewV2 129: replication hot path (ReceiveAll + SendUpdates, 4 clients).
    [Fact]
    public void ServerReplicationBytesPerTickBelowFifth()
    {
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var gamers = new ServerSession[4];
        for (var i = 0; i < gamers.Length; i++) { gamers[i] = FullClient(fixture, "gamer" + i); }
        for (var frame = 0; frame < 400 && gamers.Any(g => g.State != SessionState.InGame); frame++)
        {
            fixture.Now += TimeSpan.FromMilliseconds(50);
            fixture.Pump(null, null);
            foreach (var g in gamers) { g.ReceiveAll(fixture.Clock); }
        }
        foreach (var g in gamers) { Assert.Equal(SessionState.InGame, g.State); }
        // ReviewV6 #284 (#242/#186 rest): the steady state is measured, not the average.
        // 24 windows of 25 ticks, the cheapest window counts. Alone the test settles at
        // send 312 B/tick (335 every third window), sim 404-774 by what the world does,
        // net 0; in the whole parallel suite the hot methods tier up late and some
        // windows run 50-300 B/tick higher (an average of 962 B/tick was seen) - the old
        // 200-tick average against 1000 came near a flake and still let either rollback
        // of #186 through. Each rollback adds 128 B/tick to the send phase of every
        // window (Take* copies into new lists, or the replicator's own waiting list
        // instead of _waitingRecords: send 440; both: 568), so the send limit sits
        // ~60 B over the steady 312; the total limit sits ~140 B over the steady 716-718
        // and guards the rest of the tick (sim). Revising them: when a deliberate change grows the snapshot or the tick,
        // run this test alone with both limits at 0 to read the windows from the
        // message, set each limit ~60 B over the new cheapest window in the same commit,
        // update the numbers here and check that both rollbacks still fail. Do not
        // shave production code to fit a stale number.
        const int sendLimit = 370, serverLimit = 860, windowTicks = 25, windows = 24;
        var seen = new List<string>();
        long bestSend = long.MaxValue, best = long.MaxValue;
        for (var window = 0; window < windows; window++)
        {
            long net = 0, sim = 0, send = 0, cli = 0;
            for (var frame = 0; frame < windowTicks; frame++)
            {
                fixture.Now += TimeSpan.FromMilliseconds(50);
                var b0 = GC.GetAllocatedBytesForCurrentThread();
                fixture.Network.ReceiveAll();
                var b1 = GC.GetAllocatedBytesForCurrentThread();
                fixture.World.Simulate();
                var b2 = GC.GetAllocatedBytesForCurrentThread();
                fixture.Network.SendUpdates();
                var b3 = GC.GetAllocatedBytesForCurrentThread();
                foreach (var g in gamers) { g.ReceiveAll(fixture.Clock); }
                var b4 = GC.GetAllocatedBytesForCurrentThread();
                net += b1 - b0; sim += b2 - b1; send += b3 - b2; cli += b4 - b3;
            }

            bestSend = Math.Min(bestSend, send / windowTicks);
            best = Math.Min(best, (net + sim + send) / windowTicks);
            seen.Add($"{(net + sim + send) / windowTicks} (net={net / windowTicks} sim={sim / windowTicks} send={send / windowTicks} cli={cli / windowTicks})");
        }

        var report = $"perTick send={bestSend} (limit {sendLimit}), server={best} (limit {serverLimit}); windows: {string.Join("; ", seen)}";
        Assert.True(bestSend <= sendLimit, report);
        Assert.True(best <= serverLimit, report);
    }

    [Fact]
    public void WorldChangeDoesNotWaitForStalledClient()
    {
        var fixture = new Fixture(TimeSpan.FromMinutes(2));
        var log = new List<string>();
        fixture.World.Log = log.Add;
        var gamer = FullClient(fixture, "gamer");
        for (var frame = 0; frame < 200 && gamer.State != SessionState.InGame; frame++)
        {
            fixture.Pump(gamer);
        }

        Assert.Equal(SessionState.InGame, gamer.State);

        var stuck = StuckClient(fixture, "stuck");
        for (var frame = 0; frame < 200 && ServerSession(fixture, "stuck").State != SessionState.Precaching; frame++)
        {
            fixture.Pump(gamer, stuck);
        }

        Assert.Equal(SessionState.Precaching, ServerSession(fixture, "stuck").State);

        fixture.World.ChangeWorld("Second", TestWorld.Level());
        var pumped = 0;
        do
        {
            fixture.Pump(gamer, stuck);
            pumped++;
        }
        while (gamer.State != SessionState.InGame && pumped < 200);

        Assert.Equal(SessionState.InGame, gamer.State);
        fixture.Now += TimeSpan.FromSeconds(31);
        for (var frame = 0; frame < 3; frame++)
        {
            fixture.Pump(gamer, stuck);
        }

        Assert.False(fixture.World.PausedForLoading);
        Assert.Equal(SessionState.Precaching, ServerSession(fixture, "stuck").State);

        fixture.World.ChangeWorld("Third", TestWorld.Level());
        var pumpedThird = 0;
        do
        {
            fixture.Pump(gamer, stuck);
            pumpedThird++;
        }
        while (gamer.State != SessionState.InGame && pumpedThird < 200);

        Assert.Equal(SessionState.InGame, gamer.State);
        fixture.Now += TimeSpan.FromSeconds(1);
        for (var frame = 0; frame < 3; frame++)
        {
            fixture.Pump(gamer, stuck);
        }

        // Отставший клиент уже пропускал ожидание: второй смены мира он не останавливает.
        var dump = string.Join(";", fixture.Network.Sessions.Select(s => $"{s.Name}:{s.State}:{s.CloseReason}"));
        Assert.False(fixture.World.PausedForLoading, string.Join(" | ", log) + " || " + dump);
        Assert.Equal(SessionState.Precaching, ServerSession(fixture, "stuck").State);
    }

    // #101 (ReviewV1 P0): a record carries a class state of up to 64 KB (its length is 16 bits). A
    // longer one overflowed out of the server's tick; now it closes the session it was written for,
    // with the reason, and the server goes on ticking.
    [Fact]
    public void AStateOverARecordsLimitClosesTheSessionNotTheServer()
    {
        var classes = TestWorld.ServerClasses();
        classes.Register("BigState", static () => new BigStateObject());
        var files = TestWorld.Files();
        var world = new ServerWorld(classes, files, new ServerOptions { Seed = 1 });
        world.ChangeWorld("Synthetic", TestWorld.Level());
        var log = new List<string>();
        world.Log = log.Add;
        using var network = new ServerNetwork(world);
        var listener = new LoopbackListener();
        network.AddListener(listener);
        var client = new ServerSession(listener.Connect(), new ClientWorld(TestWorld.ClientClasses(), files),
            new ClientSessionOptions { Variables = [new KeyValuePair<string, string>("NAME", "big")], Build = "tests" });
        client.Start();
        var clock = new LocalClock();
        for (var frame = 0; frame < 50 && client.State != SessionState.InGame; frame++)
        {
            Frame();
        }

        Assert.Equal(SessionState.InGame, client.State);
        var session = Assert.Single(network.Sessions);
        world.Create("BigState", Matrix4x4.Identity);
        var tick = world.Tick;
        for (var frame = 0; frame < 5; frame++)
        {
            Frame();
        }

        Assert.Equal(SessionState.Closed, session.State);
        Assert.Contains("a record carries 65535 at most", session.CloseReason, StringComparison.Ordinal);
        Assert.Contains(log, line => line.Contains("a record carries 65535 at most", StringComparison.Ordinal));
        Assert.Equal(tick + 5, world.Tick);
        Assert.Empty(network.Sessions);

        void Frame()
        {
            network.ReceiveAll();
            world.Simulate();
            network.SendUpdates();
            client.ReceiveAll(clock);
        }
    }

    // #22: xdfdump net-measure splits a client's bytes by kind. Every kind is counted where it is
    // written, records as the replicator measures them, and the kinds with the rest make up what went.
    [Fact]
    public void AClientsBytesAreCountedByKind()
    {
        using var harness = new Harness(1);
        var records = new List<ObjectDeltaMeasure>();
        harness.Network.RecordWritten = (_, record) => records.Add(record);
        harness.Load();
        var counter = harness.World.Objects.First(obj => obj.ClassName == "Counter").Index;
        var sound = harness.World.SoundNumber("test");
        var start = harness.Network.Sessions[0].Traffic;
        var updates = harness.Network.Sessions[0].UpdatesSent;
        const int Frames = 40;
        for (var frame = 0; frame < Frames; frame++)
        {
            harness.World.PlaySound(Vector3.One, sound);
            harness.World.SendNetMessage(counter, [1, 2, 3]);
            harness.World.PlayerOf(harness.Clients[0].ClientId)!.Registry.Set(0, "TRAFFIC", frame);
            harness.Frame();
        }

        var session = harness.Network.Sessions[0];
        var traffic = session.Traffic;
        var run = traffic - start;
        updates = session.UpdatesSent - updates;
        var soundBytes = new NetWriter(16);
        new SoundEvent(Vector3.One, sound, 0, 1).ToRecord().Write(ref soundBytes);
        Assert.Equal(Frames, updates);
        Assert.Equal(session.BytesSent, traffic.Total);
        Assert.Equal(records.Sum(record => (long)record.Bytes), traffic.Records);
        Assert.Equal(records.Where(record => record.Deleted).Sum(record => (long)record.Bytes), traffic.Deletions);
        Assert.True(traffic.Whole > 0 && run.Core > 0 && run.State > 0 && run.Deletions > 0, $"{run}");
        Assert.True(run.Sounds >= (2L * updates) + (Frames * soundBytes.Length), $"{run}");
        Assert.True(run.Messages >= (4L * updates) + (Frames * 6), $"{run}");
        Assert.True(run.Registry > 0 && run.Other > 0, $"{run}");
    }

    [System.Runtime.CompilerServices.InlineArray(70_000)]
    private struct BigBytes
    {
        private byte _first;
    }

    // A class state longer than a record carries: every byte goes whenever any differs.
    private struct BigState : IReplicated<BigState>
    {
        public BigBytes Bytes;

        public static bool WriteDelta(ref NetWriter writer, in BigState current, in BigState baseline)
        {
            var now = System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<BigState>(in current));
            var then = System.Runtime.InteropServices.MemoryMarshal.AsBytes(new ReadOnlySpan<BigState>(in baseline));
            if (now.SequenceEqual(then))
            {
                return false;
            }

            writer.WriteBytes(now.ToArray());
            return true;
        }

        public static void ReadDelta(ref NetReader reader, ref BigState target) =>
            reader.ReadBytes(System.Runtime.CompilerServices.Unsafe.SizeOf<BigState>()).CopyTo(System.Runtime.InteropServices.MemoryMarshal.AsBytes(new Span<BigState>(ref target)));
    }

    private sealed class BigStateObject : ServerObject<BigState>
    {
        protected override void OnRefresh() => State.Bytes[0]++;
    }
}
