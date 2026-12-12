using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using LiteNetLib;

namespace Reclave.Transport.LiteNetLib;

/// <summary>Settings of the UDP transport (docs/architecture.md §Транспорт).</summary>
public sealed record LiteNetLibOptions
{
    /// <summary>The game's port, for connections and for the LAN search alike.</summary>
    public const int DefaultPort = 28000;

    /// <summary>The connection key: peers of another program are refused at the door.</summary>
    public string Key { get; init; } = "Reclave";

    /// <summary>Milliseconds without a packet from a peer before its connection times out.</summary>
    public int DisconnectTimeout { get; init; } = 10_000;

    /// <summary>Packets waiting in a connection's reliable queue past which it takes no more messages (back-pressure).</summary>
    public int Window { get; init; } = 64;

    /// <summary>
    /// Bytes of one message at most, both ways: LiteNetLib's limit of fragments follows from it, so an
    /// endpoint sends no longer messages either, and a longer incoming one closes the connection. A
    /// server's message of a world's loading goes whole, so a listener keeps the default and holds the
    /// client's messages shorter with <see cref="MaxIncomingMessage"/>.
    /// </summary>
    public int MaxMessage { get; init; } = 4 << 20;

    /// <summary>
    /// Bytes of one incoming message at most, when fewer than <see cref="MaxMessage"/> (#23, variant C):
    /// a server's listener holds the client's messages to the server's rules (ClientRules.MaxMessage)
    /// and still sends its own long ones. Checked when a message has arrived whole: a longer one is not
    /// copied and closes the connection at once. LiteNetLib has joined its fragments by then, up to what
    /// <see cref="MaxMessage"/> lets through - an accepted cost on a LAN of trusted players (#103).
    /// </summary>
    public int MaxIncomingMessage { get; init; } = int.MaxValue;

    /// <summary>
    /// Messages a connection holds for its host at most (#101): LiteNetLib's thread takes and
    /// acknowledges what arrives whether the host reads or not, so a peer that sends faster than the
    /// host reads — or while it loads a world — would otherwise fill memory. Past it the connection
    /// closes, as for an overlong message; what came before can still be read.
    /// </summary>
    public int MaxQueuedMessages { get; init; } = 4096;

    /// <summary>
    /// Bytes a connection holds for its host at most (#101), never less than one incoming message of
    /// the longest length it takes; past it the connection closes, as with <see cref="MaxQueuedMessages"/>.
    /// </summary>
    public int MaxQueuedBytes { get; init; } = 16 << 20;

    /// <summary>Answers to messages without a connection (the LAN search) a second at most: a forged request gets no flood back.</summary>
    public int AnswersPerSecond { get; init; } = 20;

    /// <summary>
    /// Of <see cref="AnswersPerSecond"/>, answers to one address a second at most (#103): one asker
    /// that floods the server must not use up the second's answers for everyone. A flood from forged
    /// addresses still can.
    /// </summary>
    public int AnswersPerSource { get; init; } = 4;

    /// <summary>How long a closed connection may still deliver what it sent before the peer is let go.</summary>
    public TimeSpan CloseGrace { get; init; } = TimeSpan.FromSeconds(1);
    // ReviewV7 N7-2: connections waiting for the host to take them. Without a bound the queue behind MaxAcceptsPerTick grew without limit and one host with N ports delayed every later client by N/64 ticks; past the bound a request is refused at the door, like a peer without the key.
    public int MaxPendingAccepts { get; init; } = 256;

    // ReviewV6 #269: one address must not fill the pending queue on its own (many ports, one host):
    // past this many waiting connections from one address the next request is refused at the door,
    // so a later client from another address still finds room in the queue. A foreign global IPv6
    // address counts by its /64, which one host gets whole (owner's decision of 2026-11-12, see
    // AddressGroup): counted by the full address, one IPv6 host filled the queue on its own.
    public int MaxPendingAcceptsPerAddress { get; init; } = 16;

    /// <summary>
    /// The server's own addresses for <see cref="MaxPendingAcceptsPerAddress"/> (#269): a global IPv6
    /// peer in the same /64 as one of these is a LAN neighbour and counts by its full address. Empty
    /// asks the host's interfaces, re-read at most once a minute, as ServerNetwork does.
    /// </summary>
    public IReadOnlyList<IPAddress> LocalAddresses { get; init; } = [];

    /// <summary>Bytes of one incoming message at most: the smaller of the two limits.</summary>
    internal int IncomingLimit => Math.Min(MaxMessage, MaxIncomingMessage);
}

/// <summary>
/// The server side of UDP (docs/architecture.md §Транспорт): LiteNetLib on its own thread takes
/// connections that know the key; acknowledgements, pings and keepalives go on while the host is
/// busy, and the host takes what arrived in <see cref="Poll"/>. A request without a connection — the
/// LAN search — gets the answer <see cref="Answer"/> gives, if any.
/// </summary>
public sealed class LiteNetLibListener : IListener
{
    private readonly LiteNetLibEndpoint _endpoint;

    /// <summary>Listens on <paramref name="port"/> (0 — any free one) of <paramref name="address"/>, IPv4 and IPv6 of any interface by default.</summary>
    public LiteNetLibListener(int port = LiteNetLibOptions.DefaultPort, IPAddress? address = null, LiteNetLibOptions? options = null)
    {
        _endpoint = new LiteNetLibEndpoint(options ?? new LiteNetLibOptions(), server: true);

        // One address listens on its family; the other family on its loopback alone.
        var v6 = address?.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
        var ipv4 = address is null ? IPAddress.Any : v6 ? IPAddress.Loopback : address;
        var ipv6 = address is null ? IPAddress.IPv6Any : v6 ? address : IPAddress.IPv6Loopback;
        if (!_endpoint.Manager.Start(ipv4, ipv6, port))
        {
            throw new InvalidOperationException($"Cannot listen on UDP port {port}.");
        }
    }

    /// <summary>The port it listens on.</summary>
    public int Port => _endpoint.Manager.LocalPort;

    /// <summary>
    /// The answer to a message without a connection (the LAN search): its bytes, or null for none. The
    /// transport knows nothing of the game; the host gives the bytes.
    /// </summary>
    public Func<ReadOnlySpan<byte>, byte[]?>? Answer
    {
        get => _endpoint.Answer;
        set => _endpoint.Answer = value;
    }

    public void Poll() => _endpoint.Poll();

    public bool TryAccept([NotNullWhen(true)] out IConnection? connection)
    {
        var accepted = _endpoint.Accepted.TryDequeue(out var found);
        connection = found;
        return accepted;
    }

    public void Dispose() => _endpoint.Dispose();
}

/// <summary>
/// The client side of UDP: a socket of its own and one connection to a server's address — LiteNetLib
/// keeps one peer per address on a socket —, LiteNetLib on its own thread. The connection is
/// <see cref="LinkState.Connecting"/> until the server takes it, and polls the socket whenever it has
/// nothing to give; <see cref="Poll"/> does it in the host's frame.
/// </summary>
public sealed class LiteNetLibConnector : IDisposable
{
    private readonly LiteNetLibEndpoint _endpoint;

    public LiteNetLibConnector(IPEndPoint server, LiteNetLibOptions? options = null)
    {
        _endpoint = new LiteNetLibEndpoint(options ?? new LiteNetLibOptions(), server: false);
        if (!_endpoint.Manager.Start())
        {
            throw new InvalidOperationException("Cannot open a UDP socket.");
        }

        Connection = _endpoint.Connect(server);
    }

    /// <summary>The connection to the server.</summary>
    public IConnection Connection { get; }

    /// <summary>Takes what LiteNetLib's thread received and lets closed connections go.</summary>
    public void Poll() => _endpoint.Poll();

    public void Dispose() => _endpoint.Dispose();

    /// <summary>Stops without a word to the server, as a process that died: the server times it out (tests).</summary>
    internal void Abandon() => _endpoint.Abandon();
}

/// <summary>
/// One LiteNetLib manager and its connections, on the host's thread: events come only through
/// <see cref="Poll"/> (LiteNetLib's unsynced events stay off). A connection closed by its owner keeps
/// its peer until what it sent is delivered or the grace is over — LiteNetLib's disconnect does not
/// wait for unsent data, and a Reject or Disconnect sent right before closing would be lost.
/// </summary>
internal sealed class LiteNetLibEndpoint : IDisposable
{
    private readonly EventBasedLiteNetListener _events = new();
    private readonly Dictionary<int, LiteNetLibConnection> _connections = [];
    private readonly List<LiteNetLibConnection> _closing = [];
    private readonly AnswerBudget _answers;
    // Peers accepted at the door but not yet connected: their address and its group (#269).
    private readonly Dictionary<int, (IPEndPoint Endpoint, IPAddress Group)> _pendingEndpoints = [];
    private readonly bool _server;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private IReadOnlyList<IPAddress>? _ownAddresses;
    private TimeSpan _ownAddressesAt;
    private int _lastId;
    private bool _disposed;

    public LiteNetLibEndpoint(LiteNetLibOptions options, bool server)
    {
        Options = options;
        _server = server;
        _answers = new AnswerBudget(options.AnswersPerSecond, options.AnswersPerSource, () => _watch.Elapsed);
        Manager = new LiteNetManager(_events, null)
        {
            DisconnectTimeout = options.DisconnectTimeout,
            AutoRecycle = true,
            UnconnectedMessagesEnabled = server,
            BroadcastReceiveEnabled = server,
            // Fragments of at least 512 bytes carry the longest message.
            MaxFragmentsCount = (ushort)Math.Min(ushort.MaxValue, (options.MaxMessage / 512) + 1),
        };
        _events.ConnectionRequestEvent += request =>
        {
            if (_server)
            {
                // ReviewV7 N7-2: a full pending queue refuses at the door instead of queueing without
                // limit; ReviewV6 #269: one address (one /64 of a foreign IPv6 host) must not fill it either.
                // ReviewV11 F11-2: the library's own refusal is reliable — a peer kept for ten seconds
                // and some thirty packets to an address that may be forged. One packet does: a client
                // it did not reach asks again and is refused again.
                var group = GroupOf(request.RemoteEndPoint.Address);
                if (!Admits(group) || !request.Data.TryGetString(out var key) || key != Options.Key)
                {
                    request.RejectForce(new byte[1]); // without data it would say nothing at all
                    return;
                }

                // Accept hands back the peer: its address is known only here, before the handshake.
                Hold(request.Accept().Id, request.RemoteEndPoint, group);
            }
            else
            {
                request.Reject();
            }
        };
        _events.PeerConnectedEvent += peer =>
        {
            if (_connections.TryGetValue(peer.Id, out var connection))
            {
                connection.Open();
            }
            else if (_server)
            {
                var held = _pendingEndpoints.Remove(peer.Id, out var pending);
                if (Accepted.Count >= Options.MaxPendingAccepts) { Manager.DisconnectPeer(peer); return; }
                if (held && PendingFrom(pending.Group) >= Options.MaxPendingAcceptsPerAddress) { Manager.DisconnectPeer(peer); return; }
                connection = new LiteNetLibConnection(this, peer, ++_lastId, connected: true, held ? pending.Endpoint : null, held ? pending.Group : null);
                _connections[peer.Id] = connection;
                Accepted.Enqueue(connection);
            }
        };
        _events.PeerDisconnectedEvent += (peer, info) =>
        {
            // ReviewV6 #269: a peer that goes before the host took it frees its queue place at once.
            _pendingEndpoints.Remove(peer.Id);
            if (_connections.Remove(peer.Id, out var connection))
            {
                _closing.Remove(connection);
                connection.Lose(info.Reason is DisconnectReason.Timeout or DisconnectReason.ConnectionFailed ? LinkState.TimedOut : LinkState.Closed);
                // Still waiting for the host: drop it from the queue so it holds no place or budget.
                if (Accepted.Contains(connection))
                {
                    var kept = Accepted.Where(waiting => waiting != connection).ToArray();
                    Accepted.Clear();
                    foreach (var waiting in kept) { Accepted.Enqueue(waiting); }
                }
            }
        };
        _events.NetworkReceiveEvent += (peer, reader, _) =>
        {
            if (_connections.TryGetValue(peer.Id, out var connection))
            {
                connection.Arrive(reader.RawData.AsSpan(reader.UserDataOffset, reader.UserDataSize));
            }
        };
        _events.DeliveryEvent += (_, data) => (data as LiteNetLibConnection)?.Deliver();
        _events.NetworkReceiveUnconnectedEvent += (from, reader, _) =>
        {
            if (_answers.Left(from.Address) && Answer?.Invoke(reader.RawData.AsSpan(reader.UserDataOffset, reader.UserDataSize)) is { } answer)
            {
                Manager.SendUnconnectedMessage(answer, from);
                _answers.Take(from.Address);
            }
        };
    }

    // Waiting connections from one address group: taken ones plus peers accepted at the door but
    // not yet connected.
    private int PendingFrom(IPAddress group)
    {
        var count = 0;
        foreach (var waiting in Accepted)
        {
            if (waiting.Group?.Equals(group) == true) { count++; }
        }

        foreach (var pending in _pendingEndpoints.Values)
        {
            if (pending.Group.Equals(group)) { count++; }
        }

        return count;
    }

    /// <summary>The key a peer's place in the pending queue counts by (#269, <see cref="AddressGroup"/>).</summary>
    internal IPAddress GroupOf(IPAddress address) => AddressGroup.Of(address, OwnAddresses);

    /// <summary>Whether a request from <paramref name="group"/> finds room at the door: in the queue and in its group's share.</summary>
    internal bool Admits(IPAddress group) =>
        Accepted.Count < Options.MaxPendingAccepts && PendingFrom(group) < Options.MaxPendingAcceptsPerAddress;

    /// <summary>A peer accepted at the door waits for its connected event under its address and group.</summary>
    internal void Hold(int peerId, IPEndPoint endpoint, IPAddress group) => _pendingEndpoints[peerId] = (endpoint, group);

    // The host's own addresses: given, or the interfaces', re-read at most once a minute - after a
    // network change (another network, DHCP) the server's new LAN neighbours count one by one.
    private IReadOnlyList<IPAddress> OwnAddresses()
    {
        if (Options.LocalAddresses.Count > 0) { return Options.LocalAddresses; }
        var now = _watch.Elapsed;
        if (_ownAddresses is null || now - _ownAddressesAt >= TimeSpan.FromMinutes(1))
        {
            _ownAddresses = InterfaceAddresses();
            _ownAddressesAt = now;
        }

        return _ownAddresses;
    }

    private static List<IPAddress> InterfaceAddresses()
    {
        var found = new List<IPAddress>();
        try
        {
            foreach (var adapter in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
                {
                    found.Add(unicast.Address);
                }
            }
        }
        catch (System.Net.NetworkInformation.NetworkInformationException) { }

        return found;
    }

    public LiteNetManager Manager { get; }

    public LiteNetLibOptions Options { get; }

    public Queue<LiteNetLibConnection> Accepted { get; } = new();

    public Func<ReadOnlySpan<byte>, byte[]?>? Answer { get; set; }

    public IConnection Connect(IPEndPoint server)
    {
        var peer = Manager.Connect(server, Options.Key);
        var connection = new LiteNetLibConnection(this, peer, ++_lastId, connected: false, server);
        _connections[peer.Id] = connection;
        return connection;
    }

    public void Poll()
    {
        if (_disposed)
        {
            return;
        }

        Manager.PollEvents();
        for (var i = _closing.Count - 1; i >= 0; i--)
        {
            var connection = _closing[i];
            if (connection.Delivered || connection.ClosingFor >= Options.CloseGrace)
            {
                _closing.RemoveAt(i);
                Manager.DisconnectPeer(connection.Peer);
            }
        }
    }

    // The owner closed a connection: its peer goes once its messages are delivered.
    public void Close(LiteNetLibConnection connection)
    {
        if (_connections.ContainsKey(connection.Peer.Id) && !_closing.Contains(connection))
        {
            _closing.Add(connection);
        }

        Poll();
    }

    // Lets closed connections finish delivering, up to the grace, then stops the thread.
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        foreach (var connection in _connections.Values.ToList())
        {
            connection.Dispose();
        }

        var watch = Stopwatch.StartNew();
        while (_closing.Count > 0 && watch.Elapsed < Options.CloseGrace)
        {
            Thread.Sleep(5);
            Poll();
        }

        _disposed = true;
        Manager.Stop(sendDisconnectMessages: true);
    }

    public void Abandon()
    {
        _disposed = true;
        Manager.Stop(sendDisconnectMessages: false);
    }
}

/// <summary>
/// The key a waiting connection counts by in <see cref="LiteNetLibOptions.MaxPendingAcceptsPerAddress"/>
/// (ReviewV6 #269, owner's decision of 2026-11-12), grouped as ServerNetwork's per-address caps are.
/// IPv4 counts by its address, IPv4-mapped IPv6 collapses to it; link-local and unique-local IPv6 and
/// neighbours in the server's own /64 count by the full address — distinct hosts of its LAN; any other
/// IPv6 address counts by its /64, which one host gets whole and takes any number of addresses in.
/// </summary>
internal static class AddressGroup
{
    public static IPAddress Of(IPAddress address, Func<IReadOnlyList<IPAddress>> own)
    {
        if (address.IsIPv4MappedToIPv6) { return address.MapToIPv4(); }
        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6 || address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal)
        {
            return address;
        }

        Span<byte> bytes = stackalloc byte[16];
        Span<byte> local = stackalloc byte[16];
        address.TryWriteBytes(bytes, out _);
        foreach (var candidate in own())
        {
            if (candidate.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && !candidate.IsIPv4MappedToIPv6
                && candidate.TryWriteBytes(local, out _) && bytes[..8].SequenceEqual(local[..8]))
            {
                return address;
            }
        }

        bytes[8..].Clear();
        return new IPAddress(bytes);
    }
}

/// <summary>
/// Answers without a connection, a second at a time (#103): so many in all, and so many to one address,
/// so that one asker who floods the server leaves answers for the others. The addresses kept are
/// those answered this second, no more than the answers themselves.
/// </summary>
internal sealed class AnswerBudget(int perSecond, int perSource, Func<TimeSpan> clock)
{
    private readonly Dictionary<IPAddress, int> _sources = [];
    private TimeSpan _since = clock();
    private int _answered;

    /// <summary>Whether an answer to <paramref name="source"/> may still go this second.</summary>
    public bool Left(IPAddress source)
    {
        var now = clock();
        if (now - _since >= TimeSpan.FromSeconds(1))
        {
            _since = now;
            _answered = 0;
            _sources.Clear();
        }

        return _answered < perSecond && _sources.GetValueOrDefault(Key(source)) < perSource;
    }

    /// <summary>An answer to <paramref name="source"/> went.</summary>
    public void Take(IPAddress source)
    {
        _answered++;
        var key = Key(source);
        _sources[key] = _sources.GetValueOrDefault(key) + 1;
    }

    private static IPAddress Key(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}

/// <summary>
/// A UDP connection (docs/architecture.md §Транспорт): messages of any size go reliably and in order
/// (<see cref="DeliveryMethod.ReliableOrdered"/>, LiteNetLib cuts and joins them); the connection
/// takes none while the peer's reliable queue holds more than the window; the round trip is the
/// peer's; a timeout is <see cref="LinkState.TimedOut"/>. Each message asks for its delivery event,
/// so a closing connection knows when all it sent has arrived.
/// </summary>
internal sealed class LiteNetLibConnection(LiteNetLibEndpoint endpoint, LiteNetPeer peer, int id, bool connected, IPEndPoint? remote = null, IPAddress? group = null) : IConnection
{
    private readonly Queue<byte[]> _incoming = new();
    private readonly Stopwatch _closing = new();
    private LinkState _state = connected ? LinkState.Connected : LinkState.Connecting;
    private long _queuedBytes;
    private long _sent;
    private long _delivered;
    private bool _polled;

    public int Id => id;

    public IPEndPoint? RemoteEndPoint => remote;

    /// <summary>The key of the peer's address in the listener's pending queue (#269); null on a client.</summary>
    public IPAddress? Group => group;

    public LiteNetPeer Peer => peer;

    /// <summary>Closed by its owner: the owner sees it closed while the peer still delivers.</summary>
    public LinkState State => _closing.IsRunning && _state is LinkState.Connecting or LinkState.Connected ? LinkState.Closed : _state;

    public TimeSpan RoundTrip => TimeSpan.FromMilliseconds(peer.RoundTripTime);

    /// <summary>Every message sent has been acknowledged.</summary>
    public bool Delivered => _delivered >= _sent;

    public TimeSpan ClosingFor => _closing.Elapsed;

    public bool TrySend(ReadOnlySpan<byte> message)
    {
        if (State != LinkState.Connected || peer.GetPacketsCountInReliableQueue(ordered: true) > endpoint.Options.Window)
        {
            return false;
        }

        // ReviewV12 F12-4: LiteNetLib throws at a message of too many fragments, which would take the
        // whole host down. The connection closes instead, as it does for an overlong one that came in.
        if (message.Length > endpoint.Options.MaxMessage)
        {
            _state = LinkState.Closed;
            endpoint.Manager.DisconnectPeer(peer);
            return false;
        }

        peer.SendWithDeliveryEvent(message, DeliveryMethod.ReliableOrdered, this);
        _sent++;
        endpoint.Manager.TriggerUpdate();
        return true;
    }

    // An empty queue polls the socket once, then says there is nothing: a loop that reads until
    // nothing ends even while the peer sends faster than it reads.
    public bool TryReceive(IBufferWriter<byte> message)
    {
        if (_incoming.Count == 0 && !_polled)
        {
            _polled = true;
            endpoint.Poll();
        }

        if (!_incoming.TryDequeue(out var data))
        {
            _polled = false;
            return false;
        }

        _queuedBytes -= data.Length;
        message.Write(data);
        return true;
    }

    public void Dispose()
    {
        if (_closing.IsRunning || _state is LinkState.Closed or LinkState.TimedOut)
        {
            return;
        }

        _closing.Start();
        _incoming.Clear();
        _queuedBytes = 0;
        endpoint.Close(this);
    }

    public void Open()
    {
        if (_state == LinkState.Connecting)
        {
            _state = LinkState.Connected;
        }
    }

    public void Lose(LinkState state) => _state = state;

    public void Deliver() => _delivered++;

    // A message longer than the limit is a broken peer, and so is one that sends more than the host
    // takes (#101): the connection closes, as a protocol error would close the session; what came
    // before can still be read. #23 (variant C): the limit is the incoming one, so a listener holds a
    // client to the server's rules without copying an overlong message even once.
    public void Arrive(ReadOnlySpan<byte> data)
    {
        if (_closing.IsRunning || _state != LinkState.Connected)
        {
            return;
        }

        var options = endpoint.Options;
        if (data.Length > options.IncomingLimit
            || _incoming.Count >= options.MaxQueuedMessages
            || _queuedBytes + data.Length > Math.Max(options.MaxQueuedBytes, options.IncomingLimit))
        {
            _state = LinkState.Closed;
            endpoint.Manager.DisconnectPeer(peer);
            return;
        }

        _incoming.Enqueue(data.ToArray());
        _queuedBytes += data.Length;
    }
}

/// <summary>
/// The LAN search (docs/architecture.md §Транспорт; the original's GAMESCAN): a socket of its own
/// sends a request to the game's port as a broadcast, or to one address, and keeps what comes back
/// without a connection. The transport knows nothing of the game: the request and the answers are
/// the host's bytes.
/// </summary>
public sealed class LanDiscovery : IDisposable
{
    private readonly EventBasedLiteNetListener _events = new();
    private readonly LiteNetManager _manager;

    public LanDiscovery()
    {
        _manager = new LiteNetManager(_events, null) { UnconnectedMessagesEnabled = true, AutoRecycle = true };
        _events.NetworkReceiveUnconnectedEvent += (from, reader, _) => Take(from, reader.RawData.AsSpan(reader.UserDataOffset, reader.UserDataSize));
        if (!_manager.Start())
        {
            throw new InvalidOperationException("Cannot open a UDP socket.");
        }
    }

    /// <summary>Addresses that answered, at most, until the caller clears <see cref="Answers"/>.</summary>
    public const int MaxAnswers = 256;

    /// <summary>The answers so far: who answered and what, the last answer of each address only.</summary>
    public List<(IPEndPoint From, byte[] Answer)> Answers { get; } = [];

    // ReviewV9 muse-7, swe-3: one address that answers without end, or many forged ones, held the list
    // without a bound for the whole search; now an address keeps its last answer and new addresses stop
    // at MaxAnswers.
    internal void Take(IPEndPoint from, ReadOnlySpan<byte> answer)
    {
        var index = Answers.FindIndex(item => item.From.Equals(from));
        if (index >= 0) { Answers[index] = (from, answer.ToArray()); }
        else if (Answers.Count < MaxAnswers) { Answers.Add((from, answer.ToArray())); }
    }

    /// <summary>Asks every server of the local network on <paramref name="port"/>.</summary>
    public bool Broadcast(byte[] request, int port = LiteNetLibOptions.DefaultPort) => _manager.SendBroadcast(request, port);

    /// <summary>Asks one server.</summary>
    public bool Ask(byte[] request, IPEndPoint server) => _manager.SendUnconnectedMessage(request, server);

    /// <summary>Takes the answers LiteNetLib's thread received.</summary>
    public void Poll() => _manager.PollEvents();

    public void Dispose() => _manager.Stop();
}
