using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using Reclave.Protocol;
using Reclave.Transport;

namespace Reclave.Engine.Server;

/// <summary>Settings of the server's side of the protocol.</summary>
public sealed record ServerNetworkOptions
{
    public string ServerName { get; init; } = "Reclave";

    /// <summary>What the Welcome message calls the game ("GameName" of the original's connect answer).</summary>
    public string GameType { get; init; } = "Campaign";

    /// <summary>
    /// The schema hash clients must say in Hello (protocol 6): <c>SchemaHash.Combine</c> of the
    /// process's sides, which the host gives; another one is refused.
    /// </summary>
    public ulong Schema { get; init; }

    /// <summary>Connections at once (16 in the original, a hypothesis: MaxCl).</summary>
    public int MaxClients { get; init; } = 16;

    /// <summary>Bytes of object records in one update in the game (the original's 4 096-byte frame).</summary>
    public int UpdateBudget { get; init; } = 4096;

    /// <summary>Bytes of object records in one update of the snapshot a loading client gets.</summary>
    public int LoadingBudget { get; init; } = 65536;

    /// <summary>Transport messages one session may send in a frame while it loads.</summary>
    public int LoadingMessagesPerFrame { get; init; } = 8;

    /// <summary>Cheat records work for the clients of a trusted listener — the host's own queue (the host's --cheats).</summary>
    public bool Cheats { get; init; }

    /// <summary>Cheat records work for every other client too: only by the host's explicit word (--cheats-remote).</summary>
    public bool CheatsRemote { get; init; }

    /// <summary>The rcon password; without one rcon is off. The original's rcon_password of Sv*.xrg does not count.</summary>
    public string? RconPassword { get; init; }

    /// <summary>
    /// How long a world change waits for the clients still loading after the first one loaded, before
    /// the world goes on without them (the stage 4 network plan, fork 1).
    /// </summary>
    public TimeSpan LoadingWait { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long a session may stay in Loading or Precaching without answering Loaded before it is
    /// refused: a stuck client must not hold a slot forever. Counted from the last step change,
    /// with a margin for a slow disk and a big world.
    /// </summary>
    public TimeSpan LoadTimeout { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>Connections at once from one address (loopback and the trusted listener are exempt).</summary>
    public int MaxClientsPerAddress { get; init; } = 4;

    /// <summary>How long a new connection may go without Hello before it is refused. ReviewV4 N4-2:
    /// forged ConnectRequests hold Connecting slots too, so 10 s of silence per fake is a filled
    /// cap; a real client Hellos at once.</summary>
    public TimeSpan HelloWait { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Sessions waiting for Hello at once from one address (loopback and the trusted
    /// listener are exempt, like in <see cref="MaxClientsPerAddress"/>): one address must not fill
    /// the global <see cref="MaxConnecting"/> cap with fakes; the oldest yields to the newcomer.</summary>
    public int MaxConnectingPerAddress { get; init; } = 2;

    /// <summary>Sessions waiting for Hello at once (ReviewV3 №182): they hold no client's
    /// place in <see cref="MaxClients"/> and have their own cap instead. ReviewV6 #269 (N6-2):
    /// raised from 32 once a pre-Hello session became cheap (#270). ReviewV7 N7-6: a real client
    /// sends Hello only after the transport's ConnectAccept, so the window is at least a round
    /// trip, not one tick; evicting a real client takes 256 arrivals between its accept and
    /// its Hello - the whole accept budget for 4 ticks, from at least 128 address keys
    /// (ReviewV6 #284/#269: ServerNetworkTests.ClientsHelloOutrunsAFloodOfNewAddressesForThreeTicks),
    /// plus the listener's pending queue in front of it (LiteNetLibOptions.MaxPendingAccepts;
    /// boundary in analysis/engine/network.md). Accept
    /// itself walks the session list a few times per arrival - accepted as bounded:
    /// sessions stay under ~320 by the caps, so one accept costs milliseconds, not a scan
    /// of an unbounded list (ReviewV6 #290, #270 rest).</summary>
    public int MaxConnecting { get; init; } = 256;

    /// <summary>Connections taken in one tick's time at most (ReviewV6 #270, N6-3): a burst
    /// spreads over the following ticks instead of stalling one frame; the listeners keep
    /// the rest queued. ReviewV9 N9-2: counted by <see cref="Clock"/> in windows of a tick,
    /// not per ReceiveAll - a frame of a millisecond made it 64 a millisecond.</summary>
    public int MaxAcceptsPerTick { get; init; } = 64;

    /// <summary>Transport messages of one session read in one tick's time at most (ReviewV9
    /// muse-1): the rest waits in the transport's queue for the next tick, and a client that
    /// keeps sending faster fills that queue (LiteNetLibOptions.MaxQueuedMessages) and is closed
    /// by it. A client sends a message a rendered frame, so the margin is for frames of 0.05 ms.</summary>
    public int MaxReceivedMessagesPerTick { get; init; } = 1024;

    /// <summary>Bytes of one session read in one tick's time, by the messages begun under it
    /// (ReviewV9 muse-1, as <see cref="MaxReceivedMessagesPerTick"/>): a tick takes at most this
    /// plus one message of ClientRules.MaxMessage.</summary>
    public int MaxReceivedBytesPerTick { get; init; } = 256 * 1024;

    /// <summary>The server's own addresses (ReviewV4 #234): a global IPv6 peer in the same /64
    /// as one of these is a LAN neighbour and keeps its full address, like link-local. Empty
    /// asks the host's interfaces, re-read at most once a minute (ReviewV6 #284, N6-5).</summary>
    public IReadOnlyList<System.Net.IPAddress> LocalAddresses { get; init; } = [];

    /// <summary>How the host's own addresses are read when <see cref="LocalAddresses"/> is empty: the
    /// host's interfaces unless a test gives its own (ReviewV6 #284, N6-5).</summary>
    public Func<IReadOnlyList<System.Net.IPAddress>>? HostAddresses { get; init; }

    /// <summary>
    /// How long a built message may wait for the transport before the session closes: a client that
    /// takes nothing would otherwise pile up the sounds, messages and lines meant for it.
    /// </summary>
    public TimeSpan SendStall { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The time the waits run by: the process's clock unless a test gives its own.</summary>
    public Func<TimeSpan>? Clock { get; init; }

    /// <summary>Whom a client gets objects of: by the PVS of its player's eye (step 7), or all of them.</summary>
    public InterestMode Interest { get; init; } = InterestMode.Pvs;

    /// <summary>
    /// Every how many updates of the game a client is asked for the digest of what it holds (#101,
    /// <see cref="UpdateDigest"/>); 0 asks never. A digest that differs from the server's of its
    /// mirror means the client holds something else than the server thinks — a delta lost or broken
    /// on the way —, and the session gets the world whole again (a resync) without a world change.
    /// </summary>
    public int DigestInterval { get; init; } = 20;
}

/// <summary>
/// One connected client as the server sees it (CWServer_ClientInfo and the mirror): its connection,
/// loading step, variables and the mirror its updates are written against. The server's end of the
/// in-memory queue is a session like any other (Р3).
/// </summary>
public sealed class ClientSession
{
    private readonly Dictionary<string, string> _variables = new(StringComparer.OrdinalIgnoreCase);

    internal ClientSession(int id, IConnection connection)
    {
        Id = id;
        Connection = connection;
    }

    /// <summary>The client's number (its place in the session list).</summary>
    public int Id { get; }

    public IConnection Connection { get; }

    public SessionState State { get; internal set; }

    /// <summary>Client variables from Hello and ClientVars, as <see cref="ClientRules.Clean"/> leaves them: NAME, MODEL, TEAM, RATE and the like.</summary>
    public IReadOnlyDictionary<string, string> Variables => _variables;

    /// <summary>Whether it came through a trusted listener — the host's own in-memory queue.</summary>
    public bool Trusted { get; internal set; }

    /// <summary>
    /// RATE, the client's bytes a second (a hypothesis, analysis/engine/network.md §Надёжность и
    /// полоса): an update in the game takes at most that much of its ticks, never less than the
    /// server's budget; 0 without one.
    /// </summary>
    public int Rate => ClientRules.Rate(_variables.GetValueOrDefault("RATE"));

    public string Name => _variables.GetValueOrDefault("NAME") ?? "";

    /// <summary>
    /// UPDATEDIVIDE, the client's own variable as in the original (ClientInfo+628, GameWorld.dll
    /// 100BAE50): the client gets updates on ticks that are multiples of it; without one — every
    /// tick. Kept within the 40 ticks one update can cover.
    /// </summary>
    public int UpdateDivide =>
        int.TryParse(_variables.GetValueOrDefault("UPDATEDIVIDE"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var divide)
            ? Math.Clamp(divide, 1, UpdateHeader.MaxTicks)
            : 1;

    /// <summary>Why the session closed, when it did.</summary>
    public string? CloseReason { get; internal set; }

    /// <summary>The client's player slot, from Hello until the session closes.</summary>
    public Player? Player { get; internal set; }

    /// <summary>Bytes handed to the transport.</summary>
    public long BytesSent { get; internal set; }

    /// <summary>Bytes built for the client so far, by kind (#22, xdfdump net-measure).</summary>
    public TrafficBytes Traffic => TrafficCounter.Snapshot();

    internal TrafficCounter TrafficCounter { get; } = new();

    public int UpdatesSent { get; internal set; }

    /// <summary>Times the transport refused a message (back-pressure) and it waited for a later frame.</summary>
    public int Refused { get; internal set; }

    // Sounds of the ticks since the last update, for the next one.
    internal List<SoundEvent> PendingSounds { get; } = [];

    // Net messages of the ticks since the last update, for the next one.
    internal List<NetMessage> PendingMessages { get; } = [];

    // Messages to client classes of the ticks since the last update, for the next one.
    internal List<ClassMessage> PendingClassMessages { get; } = [];

    /// <summary>Records of the last update.</summary>
    public int LastRecords { get; internal set; }

    /// <summary>Digests the client gave that matched the server's (#101).</summary>
    public int DigestsMatched { get; internal set; }

    /// <summary>Times the client's digest differed and it got the world whole again (#101).</summary>
    public int Resyncs { get; internal set; }

    // Digests asked for and not answered yet: the update's number in this world and the server's
    // digest of the mirror after it, oldest first; a few at most.
    internal Queue<(int Update, ulong Digest)> Digests { get; } = new();

    // ReviewV6 #270 (N6-3): the mirror (~350 KB) and the interest set are only needed
    // past Hello - a session refused before it must cost bytes, not hundreds of KB.
    private ObjectMirror? _mirror;

    internal ObjectMirror Mirror => _mirror ??= new();

    // The world this session loads or has loaded, and how many of its resources went out.
    internal int WorldNumber { get; set; } = -1;

    internal int ResourcesSent { get; set; }

    // Updates written in this world, for the digests.
    internal int WorldUpdates { get; set; }

    internal int LastUpdateTick { get; set; }

    // A client changed the standing world: an update goes without waiting for a tick.
    internal bool ChangedInPause { get; set; }

    internal int NextRecordStart { get; set; } = 1;

    // A transport message the transport did not take yet, and since when; nothing new is built until it goes.
    internal byte[]? Pending { get; set; }

    internal TimeSpan PendingSince { get; set; }

    // When the connection was taken.
    internal TimeSpan AcceptedAt { get; set; }

    // Since when it waits for Hello, then for the answer to the Challenge: each is due within HelloWait.
    internal TimeSpan WaitingSince { get; set; }

    // ReviewV9 muse-1: the tick-long window its reading is counted in, and what it read in it.
    internal long ReceiveWindow { get; set; } = long.MinValue;

    internal int ReceivedMessages { get; set; }

    internal long ReceivedBytes { get; set; }

    // ReviewV9 N9-1: a Hello waits here until the client sends Challenge's number back, which proves
    // it receives at its address; until then the session is Connecting, with no Player and no place.
    internal Hello? PendingHello { get; set; }

    internal ulong Challenge { get; set; }
    // ReviewV7 N7-1: the address key is computed once, at accept; recomputing it per session per accept made one accept at the raised cap cost hundreds of KB for IPv6 peers.
    internal string AddressKey { get; set; } = "";

    // When the session last entered Loading or Precaching: answering Loaded is due within LoadTimeout.
    internal TimeSpan LoadStartedAt { get; set; }

    // Whether the session already missed a ReleaseLoad wait: a later world change does not wait for it again.
    internal bool LoadWaitedOut { get; set; }

    // Control messages written between frames (Welcome, EnterGame, Reject), sent first.
    internal ArrayBufferWriter<byte> Outbox { get; } = new();

    internal bool CloseAfterSend { get; set; }

    internal bool Welcomed { get; set; }

    // The versions of the registry's channels the client has.
    internal int[] RegistrySent { get; } = new int[ClientRegistry.Channels];

    // The registry's turn came and its changes did not go yet (ClientInfo+556 & 0x10); the tick
    // the turns were looked at last.
    internal bool RegistryDue { get; set; }

    internal int RegistryTurnsTick { get; set; }

    // The pause the client was told of last.
    internal bool? SentPause { get; set; }

    // Chat lines, rcon commands and variables it may still send, and apart from them game commands.
    internal MessageCredit TextCredit { get; } = new(ClientRules.TextBurst, ClientRules.TextTicks);

    internal MessageCredit GameCommandCredit { get; } = new(ClientRules.GameCommandBurst, ClientRules.GameCommandTicks);

    // Whether it was told that cheats are not its to use.
    internal bool ToldCheats { get; set; }

    // Lines for its console from the game: they go with the next message built for it.
    internal List<string> PendingConsole { get; } = [];

    // What it is to get of the world's objects.
    private SessionInterest? _interest;

    internal SessionInterest Interest => _interest ??= new();

    /// <summary>Whether the client is to have the object at <paramref name="index"/> after its last update.</summary>
    public bool Wants(int index) => Interest.Wants(index);

    /// <summary>Объект в текущем наборе PVS, без задержки выхода и зависимостей.</summary>
    public bool InCurrentSet(int index) => Interest.InCurrentSet(index);

    /// <summary>Objects the PVS set of its last update held, the delayed ones left out.</summary>
    public int InterestCount => Interest.InSet;

    // Takes the variables up to MaxVariables names; what it took.
    internal List<KeyValuePair<string, string>> SetVariables(IEnumerable<KeyValuePair<string, string>> variables)
    {
        var taken = new List<KeyValuePair<string, string>>();
        foreach (var (key, value) in variables)
        {
            if (_variables.Count < ClientRules.MaxVariables || _variables.ContainsKey(key))
            {
                _variables[key] = value;
                taken.Add(new KeyValuePair<string, string>(key, value));
            }
        }

        return taken;
    }
}

/// <summary>
/// The server's side of the protocol (docs/architecture.md §Сервер): listeners of any transports,
/// one session per client, the loading steps of every world — World, Resources, the full snapshot,
/// Precache, Loaded, EnterGame — and updates on ticks that are multiples of each client's
/// UPDATEDIVIDE. The world never sees
/// clients; the game object gets the original's signals (0x10 connected, 0x11 left, 0x12 entered,
/// 0x14 variables, 0x15 chat). Built messages go out whole or wait for the transport; while one waits
/// no new one is built, and the next update covers the ticks in between. What clients send is held to
/// <see cref="ClientRules"/>: a broken message closes that session alone. A world change waits for
/// every client still loading once the first has loaded, up to <see cref="ServerNetworkOptions.LoadingWait"/>.
/// </summary>
public sealed class ServerNetwork : IDisposable
{
    private const int ResourcesPerMessage = 256;

    // Digests a session waits for at once (#101): an answer slower than this many requests is let go.
    private const int MaxDigestsAsked = 4;

    // Addresses whose wrong rcon passwords are remembered at once (#103).
    private const int MaxRconAddresses = 1024;

    // #103: wrong rcon passwords by address — how many, until when it waits, when the last one came.
    private readonly Dictionary<string, RconStrikes> _rconStrikes = [];

    private readonly record struct RconStrikes(int Failures, TimeSpan Until, TimeSpan Last);

    private readonly ServerWorld world;
    private readonly ServerNetworkOptions _options;
    private IReadOnlyList<System.Net.IPAddress>? _ownAddresses;

    // ReviewV6 #284 (N6-5): the host's own addresses are re-read at most once a
    // minute - cached forever, a network change regrouped the server's LAN.
    private TimeSpan _ownAddressesAt;

    public ServerNetwork(ServerWorld world, ServerNetworkOptions? options = null)
    {
        this.world = world;
        _options = options ?? new ServerNetworkOptions();
        GameType = _options.GameType;
        ServerName = _options.ServerName;
        world.WorldUnloading += UnloadWorld;
    }

    /// <summary>The name the LAN search reports (<see cref="ServerNetworkOptions.ServerName"/> at first).</summary>
    public string ServerName { get; set; }

    /// <summary>
    /// The game the LAN search reports (<see cref="ServerNetworkOptions.GameType"/> at first); the host
    /// changes it when its menu starts another game on the same server (the multiplayer window).
    /// </summary>
    public string GameType { get; set; }

    private void UnloadWorld() { _graph = null; _linkedTick = -1; }
    private readonly List<IListener> _listeners = [];
    private readonly List<ClientSession> _sessions = [];

    // ReviewV6 #270 (N6-3): free session ids without a scan - the Any() scan was O(n^2) per burst. ReviewV7 N7-7: the smallest free id goes first again, as before #270; the campaign host is read as the smallest session id.
    private readonly SortedSet<int> _freeSessionIds = [];
    private int _nextSessionId;
    private readonly ArrayBufferWriter<byte> _incoming = new();
    // ReviewV3 №186: переиспользуемые буферы съёма мировой очереди (вместо копий Take* на тик).
    private readonly List<SoundEvent> _soundsTaken = [];
    private readonly List<NetMessage> _messagesTaken = [];
    private readonly List<ClassMessage> _classMessagesTaken = [];
    private readonly List<(int Client, string Text)> _consoleTaken = [];
    // ReviewV3 №186: буфер ожидания родителей репликатора (вызовы последовательны по сессиям).
    private readonly List<int> _waitingRecords = [];
    private readonly HashSet<IListener> _trusted = [];
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private byte[] _scratch = new byte[4096];

    // The tick-long window of the clock the accept budget is counted in, and what it took so far.
    private long _acceptWindow = long.MinValue;
    private int _acceptedInWindow;

    // When the first client loaded the world that waits for the others, and which world it was.
    private TimeSpan? _firstLoaded;
    private int _firstLoadedWorld = -1;

    // The scene graph of the world, and the tick it was last linked at.
    private SceneGraph? _graph;
    private int _linkedTick = -1;

    public ServerWorld World => world;

    public IReadOnlyList<ClientSession> Sessions => _sessions;

    /// <summary>Whether the clients' interest goes by the PVS now: the mode asks for it and the world has one.</summary>
    public bool UsesVisibility => _options.Interest == InterestMode.Pvs && _graph?.Visibility is not null;

    /// <summary>Objects the scene graph has everywhere — LINKINFINITE, or a box in no leaf — and INVISIBLE ones, always of interest (fork 8).</summary>
    public (int Everywhere, int Invisible) Unbound => _graph?.Unbound() ?? (0, 0);

    /// <summary>
    /// Takes the connections of a transport; a trusted listener — the host's own queue — gives its
    /// clients the cheats of <see cref="ServerNetworkOptions.Cheats"/>, the others get them only by
    /// <see cref="ServerNetworkOptions.CheatsRemote"/>.
    /// </summary>
    public void AddListener(IListener listener, bool trusted = false)
    {
        _listeners.Add(listener);
        if (trusted)
        {
            _trusted.Add(listener);
        }
    }

    private TimeSpan Now => _options.Clock?.Invoke() ?? _watch.Elapsed;

    /// <summary>
    /// Each update as written, with the digest of what the client will hold once it applies it
    /// (<see cref="UpdateDigest"/>): xdfdump net-check compares it with the client's own. Null — no
    /// digests are computed.
    /// </summary>
    public Action<UpdateDigestRecord>? UpdateWritten { get; set; }

    /// <summary>Диагностика записанной дельты: клиент, номер класса, байты записи, включая удаление. Откат бюджета не учитывается.</summary>
    public Action<ClientSession, ObjectDeltaMeasure>? RecordWritten { get; set; }

    /// <summary>Диагностика завершённого обновления: клиент и байты Update с обёрткой MessageFrame.</summary>
    public Action<ClientSession, int>? UpdateMeasured { get; set; }

    /// <summary>
    /// The answer to a LAN search without a connection (docs/architecture.md §Транспорт): this
    /// server's schema, name, game type, world and how many clients it has now; null for bytes that
    /// are no search.
    /// </summary>
    public byte[]? Answer(ReadOnlySpan<byte> request) =>
        ServerInfo.IsRequest(request)
            ? new ServerInfo(_options.Schema, ServerName, GameType, world.WorldName, _sessions.Count(session => session.Welcomed && session.State != SessionState.Closed), _options.MaxClients).ToBytes()
            : null;

    /// <summary>Takes new connections and reads everything clients sent.</summary>
    public void ReceiveAll()
    {
        // ReviewV9 N9-2: the budget is a tick's, by the clock - the dedicated server runs a frame a
        // millisecond while a session is on its way in, and the host one a rendered frame.
        var window = Now.Ticks / (TimeSpan.TicksPerSecond / TickTime.PerSecond);
        if (window != _acceptWindow)
        {
            _acceptWindow = window;
            _acceptedInWindow = 0;
        }

        foreach (var listener in _listeners)
        {
            listener.Poll();
            while (_acceptedInWindow < _options.MaxAcceptsPerTick && listener.TryAccept(out var connection))
            {
                Accept(connection, _trusted.Contains(listener));
                _acceptedInWindow++;
            }
        }

        for (var i = 0; i < _sessions.Count; i++)
        {
            var session = _sessions[i];
            Receive(session, window);
            if (session.State == SessionState.Connecting && !session.CloseAfterSend && Now - session.WaitingSince > _options.HelloWait)
            {
                Refuse(session, RejectReason.Other, session.PendingHello is null ? "No Hello in time." : "No answer to the challenge in time.");
            }

            // A stuck loader must not hold its slot forever: the client already got its reason.
            if (session is { State: SessionState.Loading or SessionState.Precaching, CloseAfterSend: false } && Now - session.LoadStartedAt > _options.LoadTimeout)
            {
                Refuse(session, RejectReason.Other, $"The client did not finish loading in {_options.LoadTimeout.TotalSeconds:0} s.");
            }
        }

        RemoveClosedSessions();
        ReleaseLoad();
    }

    private void RemoveClosedSessions()
    {
        for (var i = _sessions.Count - 1; i >= 0; i--)
        {
            if (_sessions[i].State != SessionState.Closed) { continue; }
            _freeSessionIds.Add(_sessions[i].Id);
            _sessions.RemoveAt(i);
        }
    }

    // ReviewV9 muse-3: what a session's transport refuses keeps its events until SendStall closes it;
    // a busy world piled them up for those ten seconds without a bound. Past the bound the newest go,
    // as an update writes 65535 of a kind at most anyway.
    internal const int MaxPendingEvents = 1 << 18;

    // Console lines a session keeps for its next message at most.
    internal const int MaxPendingConsole = 1024;

    internal static void Append<T>(List<T> to, List<T> items, int limit)
    {
        var room = limit - to.Count;
        if (room <= 0) { return; }
        if (items.Count <= room) { to.AddRange(items); }
        else { to.AddRange(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(items)[..room]); }
    }

    /// <summary>Moves every session's loading along and sends updates that are due.</summary>
    public void SendUpdates()
    {
        _soundsTaken.Clear(); world.TakeSounds(_soundsTaken);
        var sounds = _soundsTaken;
        _messagesTaken.Clear(); world.TakeNetMessages(_messagesTaken);
        var messages = _messagesTaken;
        _classMessagesTaken.Clear(); world.TakeClassMessages(_classMessagesTaken);
        var classMessages = _classMessagesTaken;
        _consoleTaken.Clear(); world.TakeConsole(_consoleTaken);
        var console = _consoleTaken;
        ReleaseLoad();
        if (_options.Interest == InterestMode.Pvs)
        {
            // The graph after the tick: what moved, changed its models or flags links anew.
            if (_graph?.WorldNumber != world.WorldNumber)
            {
                _graph = new SceneGraph(world);
                _linkedTick = -1;
            }

            if (_linkedTick != world.Tick)
            {
                _graph.Relink();
                _linkedTick = world.Tick;
            }
        }

        foreach (var session in _sessions)
        {
            if (session.State == SessionState.InGame)
            {
                Append(session.PendingSounds, sounds, MaxPendingEvents);
                foreach (var message in messages)
                {
                    if ((message.Client < 0 || message.Client == session.Id) && session.PendingMessages.Count < MaxPendingEvents) { session.PendingMessages.Add(message); }
                }

                Append(session.PendingClassMessages, classMessages, MaxPendingEvents);
            }

            if (session.Welcomed)
            {
                foreach (var line in console)
                {
                    if ((line.Client < 0 || line.Client == session.Id) && session.PendingConsole.Count < MaxPendingConsole) { session.PendingConsole.Add(line.Text); }
                }
            }

            Pump(session);
        }

        RemoveClosedSessions();
    }

    /// <summary>
    /// The server goes (the host quits): every client hears why with a Disconnect after what waits for
    /// its transport, and its session closes; the transports deliver what they took before they let go.
    /// </summary>
    [WireFormat]
    public void Shutdown(string reason)
    {
        for (var i = 0; i < _sessions.Count; i++)
        {
            var session = _sessions[i];
            if (session.State == SessionState.Closed)
            {
                continue;
            }

            if (session.Pending is { } pending && session.Connection.TrySend(pending))
            {
                session.Pending = null;
            }

            var writer = new NetWriter(64);
            new Disconnect(reason).Write(ref writer);
            session.Connection.TrySend(writer.Written);
            Close(session, reason);
        }

        _sessions.Clear();
    }

    public void Dispose()
    {
        world.WorldUnloading -= UnloadWorld;
        foreach (var session in _sessions)
        {
            session.Connection.Dispose();
        }

        _sessions.Clear();
        foreach (var listener in _listeners)
        {
            listener.Dispose();
        }

        _listeners.Clear();
    }

    private int TakeSmallestFreeId()
    {
        var id = _freeSessionIds.Min;
        _freeSessionIds.Remove(id);
        return id;
    }

    private void Accept(IConnection connection, bool trusted)
    {
        var id = _freeSessionIds.Count > 0 ? TakeSmallestFreeId() : _nextSessionId++;

        var session = new ClientSession(id, connection) { Trusted = trusted, AcceptedAt = Now, WaitingSince = Now, AddressKey = AddressOf(connection) };
        _sessions.Add(session);
        // ReviewV3 №183: the newcomer hears one reason, the first that fires. ReviewV6 #284
        // (N6-4, owner's decision of 2026-11-12): its address's caps are checked before the
        // global one, so an arrival over its address's total cap is refused and evicts nobody
        // at the global cap (ServerNetworkTests.ArrivalOverItsAddressCapEvictsNobody). Trusted
        // sessions and loopback skip the address caps; trusted ones skip the global cap too, so
        // silent trusted sessions can hold it over the cap, and then one arrival may still make
        // both its address's eviction and the global one fire.
        if (!session.Trusted && !IsLoopback(session.Connection))
        {
            // ReviewV6 #268 (N6-1): the per-address eviction runs first and refused sessions
            // (CloseAfterSend) hold no Connecting slot - counting them let a burst from one
            // address feed the global cap and evict waiting clients from other addresses. It is
            // never spent for nothing: the address held at most its total cap before the
            // newcomer, so once its own oldest yields the newcomer fits
            // (ServerNetworkTests.ArrivalAtItsAddressCapSupersedesItsOwnOldest).
            if (session.Connection.RemoteEndPoint is not null)
            {
                EvictOldestConnecting(session.AddressKey);
            }

            // One address does not take the whole server: the host's own queue and loopback are exempt.
            if (CountByAddress(session.AddressKey) > _options.MaxClientsPerAddress)
            {
                Refuse(session, RejectReason.ServerFull, "Too many connections from your address.");
                return;
            }
        }

        // ReviewV3 №182: sessions waiting for Hello hold no client's place — the place is taken
        // at Hello (see below); pending connections have their own cap here.
        var connecting = 0;
        foreach (var existing in _sessions)
        {
            if (existing.State == SessionState.Connecting && !existing.CloseAfterSend) { connecting++; }
        }

        if (!session.Trusted && connecting > _options.MaxConnecting && !EvictOldestConnecting())
        {
            Refuse(session, RejectReason.ServerFull, "Too many pending connections.");
        }
    }

    // Connections sharing a peer address (the loopback transport reports none and shares one limit).
    // ReviewV4 N4-3: link-local and unique-local addresses keep their full address (plus zone).
    // ReviewV3 №182: IPv4-mapped IPv6 collapses to IPv4; other IPv6 groups by /64, so privacy
    // addresses of one host share one limit.
    private string AddressOf(IConnection connection)
    {
        if (connection.RemoteEndPoint?.Address is not { } address) { return "unknown"; }
        if (address.IsIPv4MappedToIPv6) { return address.MapToIPv4().ToString(); }
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            // ReviewV4 N4-3: link-local and unique-local hosts differ below the /64 (the interface
            // ID, plus the zone on a multi-homed server); collapsing them puts a whole LAN party on
            // one key. Only global unicast keeps the /64 grouping for rotating privacy addresses.
            if (address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal || SharesOwnSlash64(address))
            {
                return new IPAddress(address.GetAddressBytes(), address.ScopeId).ToString();
            }

            var bytes = address.GetAddressBytes();
            Array.Clear(bytes, 8, 8);
            return new IPAddress(bytes).ToString();
        }
        return address.ToString();
    }

    // ReviewV4 #234 (N4-3 rest): the server's own /64 is its LAN - neighbours there are
    // distinct hosts, not one rotating privacy address.
    private bool SharesOwnSlash64(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        foreach (var local in OwnAddresses())
        {
            if (local.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6 || local.IsIPv4MappedToIPv6) { continue; }
            var own = local.GetAddressBytes();
            var same = true;
            for (var i = 0; i < 8; i++) { same &= bytes[i] == own[i]; }
            if (same) { return true; }
        }

        return false;
    }

    // ReviewV6 #284 (N6-5): the own-address cache lives for a minute, not forever:
    // past it the host's interfaces are read again.
    internal static bool OwnAddressesExpired(TimeSpan now, TimeSpan readAt) => now - readAt >= TimeSpan.FromMinutes(1);

    private IReadOnlyList<System.Net.IPAddress> OwnAddresses()
    {
        if (_options.LocalAddresses.Count > 0) { return _options.LocalAddresses; }
        if (_ownAddresses is not null && !OwnAddressesExpired(Now, _ownAddressesAt)) { return _ownAddresses; }
        _ownAddressesAt = Now;
        return _ownAddresses = _options.HostAddresses?.Invoke() ?? InterfaceAddresses();
    }

    private static List<System.Net.IPAddress> InterfaceAddresses()
    {
        var found = new List<System.Net.IPAddress>();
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
    private static bool IsLoopback(IConnection connection) =>
        connection.RemoteEndPoint?.Address is { } address
        && IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    // ReviewV4 N4-2: forged ConnectRequests hold Connecting slots too. Counts the address's
    // live silent sessions (refused ones hold no slot, ReviewV6 #268) and refuses the
    // oldest live one past the cap so the newcomer takes its slot. Returns nothing: the caller
    // still applies the total per-address cap after it.
    private void EvictOldestConnecting(string address)
    {
        ClientSession? oldest = null;
        var count = 0;
        foreach (var existing in _sessions)
        {
            if (existing.State != SessionState.Connecting || existing.CloseAfterSend || existing.AddressKey != address) { continue; }
            count++;
            if (!existing.Trusted && (oldest is null || existing.AcceptedAt < oldest.AcceptedAt)) { oldest = existing; }
        }

        if (count > _options.MaxConnectingPerAddress && oldest is not null)
        {
            Refuse(oldest, RejectReason.ServerFull, "Superseded by a newer connection from your address.");
        }
    }

    // ReviewV4 #233 (N4-2 rest): at the global pending cap the oldest silent session
    // yields instead of the newcomer being refused - hanging ConnectRequests (about
    // three a second from eight addresses) must not close the door on a client that
    // will actually say Hello. Trusted sessions never yield. False when nobody can.
    private bool EvictOldestConnecting()
    {
        ClientSession? oldest = null;
        foreach (var existing in _sessions)
        {
            if (existing.State != SessionState.Connecting || existing.CloseAfterSend || existing.Trusted) { continue; }
            if (oldest is null || existing.AcceptedAt < oldest.AcceptedAt) { oldest = existing; }
        }

        if (oldest is null) { return false; }
        Refuse(oldest, RejectReason.ServerFull, "Superseded by a newer connection.");
        return true;
    }
    private int CountByAddress(string address)
    {
        var count = 0;
        foreach (var session in _sessions)
        {
            if (session.State != SessionState.Closed && !session.CloseAfterSend && session.AddressKey == address)
            {
                count++;
            }
        }

        return count;
    }

    private void Receive(ClientSession session, long window)
    {
        // ReviewV9 muse-1: a tick's budget, by the window ReceiveAll counts accepts in; what is
        // over it stays queued, and the link's end is looked at only once the queue is read out.
        if (session.ReceiveWindow != window)
        {
            session.ReceiveWindow = window;
            session.ReceivedMessages = 0;
            session.ReceivedBytes = 0;
        }

        var drained = true;
        try
        {
            while (session.State != SessionState.Closed)
            {
                if (session.ReceivedMessages >= _options.MaxReceivedMessagesPerTick || session.ReceivedBytes >= _options.MaxReceivedBytesPerTick)
                {
                    drained = false;
                    break;
                }

                if (!session.Connection.TryReceive(_incoming))
                {
                    break;
                }

                session.ReceivedMessages++;
                session.ReceivedBytes += _incoming.WrittenCount;
                if (session.CloseAfterSend)
                {
                    // Refused: nothing the client says matters until the refusal is out.
                    _incoming.Clear();
                    continue;
                }

                if (_incoming.WrittenCount > ClientRules.MaxMessage)
                {
                    throw new ProtocolException($"A message of {_incoming.WrittenCount} bytes.");
                }

                var reader = new NetReader(_incoming.WrittenSpan);
                while (session.State != SessionState.Closed && !session.CloseAfterSend && MessageFrame.TryRead(ref reader, out var type, out var data))
                {
                    Handle(session, type, data);
                }

                _incoming.Clear();
            }
        }
        catch (ProtocolException e)
        {
            _incoming.Clear();
            Close(session, $"Protocol error: {e.Message}");
            return;
        }

        if (drained && session.State != SessionState.Closed && session.Connection.State is LinkState.Closed or LinkState.TimedOut)
        {
            Close(session, session.Connection.State == LinkState.TimedOut ? "Timed out." : "Connection closed.");
        }
    }

    [WireFormat]
    private void Handle(ClientSession session, MessageType type, ReadOnlySpan<byte> data)
    {
        switch (type)
        {
            case MessageType.Hello when session.State == SessionState.Connecting && session.PendingHello is null:
                // The schema first, alone: a client of another one would read the rest wrongly, and
                // its Hello may be of another size — it hears the refusal all the same.
                var schema = Protocol.Hello.ReadSchema(data);
                if (schema != _options.Schema)
                {
                    Refuse(session, RejectReason.Schema, string.Create(CultureInfo.InvariantCulture, $"Another version of the game: schema {schema:X16}, the server's {_options.Schema:X16}."));
                    break;
                }

                if (data.Length > ClientRules.MaxHello)
                {
                    throw new ProtocolException($"Hello of {data.Length} bytes.");
                }

                // The host's own in-memory queue (a trusted listener) has no address to forge.
                if (session.Trusted) { Hello(session, Protocol.Hello.Read(data)); }
                else { Challenge(session, Protocol.Hello.Read(data)); }

                break;
            case MessageType.ChallengeAnswer when session.State == SessionState.Connecting && session.PendingHello is { } pending:
                // ReviewV9 N9-1: a forged source never sees the number; a wrong one closes the session.
                if (Protocol.ChallengeAnswer.Read(data).Value != session.Challenge)
                {
                    throw new ProtocolException("A wrong answer to the challenge.");
                }

                session.PendingHello = null;
                Hello(session, pending);
                break;
            case MessageType.Loaded:
                // An answer about a world the server has left crossed a world change on the way: the
                // new world sends its own Precache, and only its answer counts.
                if (session.State == SessionState.Precaching && Protocol.Loaded.Read(data).WorldNumber == session.WorldNumber && session.WorldNumber == world.WorldNumber)
                {
                    EnterGame(session);
                }

                break;
            case MessageType.Controls:
                ReceiveControls(session, data, session.WorldNumber == world.WorldNumber);
                break;
            case MessageType.ClientVars when session.Welcomed:
                // 0x14: the game object reads them again; they cost the client's credit as a line does.
                // Values longer than the limit are a protocol error, like an overlong chat line.
                var variables = ClientVars.Read(data).Variables;
                var longest = 0;
                foreach (var variable in variables)
                {
                    longest = Math.Max(longest, variable.Value.Length);
                }

                if (longest > ClientRules.MaxValue)
                {
                    throw new ProtocolException($"A variable value of {longest} characters.");
                }

                if (Spends(session, session.TextCredit))
                {
                    var taken = session.SetVariables(ClientRules.Clean(variables));
                    session.Player?.SetVariables(taken);
                    world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientVariables, session.Id));
                    ChangedInPause();
                }

                break;
            case MessageType.Say when session.Welcomed:
                // 0x15: the game object decides who hears it; the line only of what prints.
                var say = Protocol.Say.Read(data);
                if (Talks(session, say.Text, session.TextCredit) && ClientRules.Printable(say.Text, ClientRules.MaxText) is { Length: > 0 } line)
                {
                    world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.Chat, session.Id, say.Team ? 1 : 0, Data: line));
                }

                break;
            case MessageType.GameCommand when session.Welcomed:
                // A command can cross a world change on the way - a guest's click while the host
                // changes the map, the client's own cutscene_next when a video ends. It is still read,
                // length-checked and paid for, but only a session in the game passes it on; a loading
                // session drops it, as Controls for a world the server has left are dropped. The host's
                // own player has nobody to flood, so its presses are never dropped (ReviewV11 C11-2).
                var gameCommand = Protocol.GameCommand.Read(data);
                if (Talks(session, gameCommand.Text, session.Trusted ? null : session.GameCommandCredit) && session.State == SessionState.InGame
                    && ClientRules.Printable(gameCommand.Text, ClientRules.MaxText) is { Length: > 0 } gameText)
                {
                    world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientGameCommand, session.Id, Data: gameText));
                    ChangedInPause();
                }

                break;
            case MessageType.Command when session.Welcomed:
                var command = Protocol.Command.Read(data);
                if (Talks(session, command.Text, session.TextCredit))
                {
                    Rcon(session, command with { Text = ClientRules.Printable(command.Text, ClientRules.MaxText) });
                }

                break;
            case MessageType.Digest when session.Welcomed:
                CheckDigest(session, DigestAnswer.Read(data));
                break;
            case MessageType.Disconnect:
                var reason = Disconnect.Read(data).Reason;
                if (reason.Length > ClientRules.MaxText)
                {
                    throw new ProtocolException($"A disconnect reason of {reason.Length} characters.");
                }

                Close(session, $"Client left: {reason}");
                break;
            default:
                throw new ProtocolException($"Unexpected message {type} in state {session.State}.");
        }
    }

    // The client's digest of an update it was asked about (#101): one that differs from the server's
    // gets the session a resync. An answer about another world, or about an update the server no
    // longer waits for (one before a resync), is let go.
    private void CheckDigest(ClientSession session, DigestAnswer answer)
    {
        if (session.State != SessionState.InGame || answer.WorldNumber != session.WorldNumber)
        {
            return;
        }

        while (session.Digests.TryPeek(out var asked) && asked.Update < answer.Update)
        {
            session.Digests.Dequeue();
        }

        if (!session.Digests.TryPeek(out var expected) || expected.Update != answer.Update)
        {
            return;
        }

        session.Digests.Dequeue();
        if (expected.Digest == answer.Digest)
        {
            session.DigestsMatched++;
            return;
        }

        Resync(session);
        world.Log?.Invoke(string.Create(CultureInfo.InvariantCulture, $"Client {session.Id} '{session.Name}' holds another world than the server's after update {answer.Update}: it gets the world whole again."));
    }

    // A resync (#101): the mirror forgets what the client holds, so every object of interest goes
    // whole and every other place as a deletion, over as many updates as the budget takes; the
    // registry's channels and the pause go again too. The world, its loading and the client's
    // events stay as they are.
    private static void Resync(ClientSession session)
    {
        session.Mirror.Forget();
        session.Digests.Clear();
        session.NextRecordStart = 1;
        Array.Clear(session.RegistrySent);
        session.RegistryDue = true;
        session.SentPause = null;
        session.Resyncs++;
    }

    // Loaded (0x1B): the client enters the game with an empty queue and full credit, its registry
    // goes with the first update, and the game object gives it its character (0x12); the first one
    // to load starts the wait for the others (ReleaseLoad).
    [WireFormat]
    private void EnterGame(ClientSession session)
    {
        if (world.PausedForLoading && (_firstLoaded is null || _firstLoadedWorld != world.WorldNumber))
        {
            _firstLoaded = Now;
            _firstLoadedWorld = world.WorldNumber;
        }

        var enter = new NetWriter(8);
        MessageFrame.WriteEmpty(ref enter, MessageType.EnterGame);
        session.Outbox.Write(enter.Written);
        session.State = SessionState.InGame;
        session.LoadWaitedOut = false;
        session.LastUpdateTick = world.Tick;
        session.RegistryDue = true;
        session.RegistryTurnsTick = world.Tick;
        session.Player?.EnterGame();
        world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientEntered, session.Id));
    }

    // Sessions past Connecting hold a client's place (ReviewV3 №182); the place is taken here,
    // not at Accept, so silent connections never crowd out a real Hello.
    private int PlayingSessions()
    {
        var playing = 0;
        foreach (var existing in _sessions)
        {
            if (existing.State is not SessionState.Connecting and not SessionState.Closed) { playing++; }
        }
        return playing;
    }

    // ReviewV9 N9-1: the two datagrams of a handshake could be replayed from any source, and Hello
    // went straight to Welcome, the world (~1400× the request) and a place in MaxClients. Now Hello
    // only gets a random number; the session is welcomed when the client sends it back.
    [WireFormat]
    private void Challenge(ClientSession session, Hello hello)
    {
        session.PendingHello = hello;
        // ReviewV10 F-3: the host's own long frame between the accept and the Hello is not the client's silence.
        session.WaitingSince = Now;
        session.Challenge = BitConverter.ToUInt64(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));
        var challenge = new NetWriter(16);
        new Protocol.Challenge(session.Challenge).Write(ref challenge);
        session.Outbox.Write(challenge.Written);
    }

    [WireFormat]
    private void Hello(ClientSession session, Hello hello)
    {
        if (PlayingSessions() >= _options.MaxClients)
        {
            Refuse(session, RejectReason.ServerFull, "The server is full.");
            return;
        }
        var variables = session.SetVariables(ClientRules.Clean(hello.Variables));
        var welcome = new NetWriter(64);
        new Welcome(session.Id, ServerName, GameType).Write(ref welcome);
        session.Outbox.Write(welcome.Written);
        session.Welcomed = true;
        session.State = SessionState.Loading;
        session.LoadStartedAt = Now;
        session.Player = world.AddPlayer(session.Id);
        session.Player.SetVariables(variables);
        session.Player.Cheats = session.Trusted ? _options.Cheats : _options.CheatsRemote;
        world.Log?.Invoke($"Client {session.Id} '{session.Name}' connected ({ClientRules.Printable(hello.Build, ClientRules.MaxBuild)}).");
        world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientConnected, session.Id));
    }

    [WireFormat]
    private static void Refuse(ClientSession session, RejectReason reason, string text)
    {
        var reject = new NetWriter(64);
        new Reject(reason, text).Write(ref reject);
        session.Outbox.Write(reject.Written);
        session.CloseAfterSend = true;
        session.CloseReason = text;
    }

    private void Close(ClientSession session, string reason)
    {
        if (session.State == SessionState.Closed)
        {
            return;
        }

        // Reasons reach the host log and CloseReason: client text in them is printable and short.
        reason = ClientRules.Printable(reason, ClientRules.MaxText);
        session.State = SessionState.Closed;
        session.CloseReason ??= reason;
        session.Connection.Dispose();
        world.Log?.Invoke($"Client {session.Id} closed: {reason}");
        if (session.Welcomed)
        {
            world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientLeft, session.Id));
        }

        if (session.Player is { } player)
        {
            world.RemovePlayer(player);
            session.Player = null;
        }
    }

    // Control records of a client in the game (message 1): each of the shape of its type, or the
    // session closes; a number that does not follow the last one taken is a repeat and goes; a cheat
    // goes unless the player may cheat (the client hears it once); the rest into the player's queue,
    // their time cut to the server's clock. Records of a world the client is leaving are dropped —
    // also between a world change and the World message that tells the session of it.
    [WireFormat]
    private static void ReceiveControls(ClientSession session, ReadOnlySpan<byte> data, bool currentWorld)
    {
        var reader = new NetReader(data);
        var count = reader.ReadVarUInt32();
        if (count > ClientRules.MaxControls)
        {
            throw new ProtocolException($"{count} control records in one message.");
        }

        for (var i = 0u; i < count; i++)
        {
            var record = ControlRecord.Read(ref reader);
            if (ClientRules.Shape(record) is { } broken)
            {
                throw new ProtocolException(broken);
            }

            if (session.State != SessionState.InGame || !currentWorld || session.Player is not { } player || !ClientRules.Follows(record.Number, player.LastReceived))
            {
                continue;
            }

            player.LastReceived = record.Number;
            if (ClientRules.IsCheat(record) && !player.Cheats)
            {
                if (!session.ToldCheats)
                {
                    session.ToldCheats = true;
                    Tell(session, "Cheats are not allowed for you on this server.");
                }

                continue;
            }

            player.Receive(record);
        }

        if (!reader.End)
        {
            throw new ProtocolException($"{reader.Remaining} bytes after the control records.");
        }
    }

    // The game takes a client's command while the world stands - a guest buys while the host is in the
    // menu - and no tick will carry what it changed, so every client's next build does (ReviewV12 E12-1).
    private void ChangedInPause()
    {
        if (!world.Paused) { return; }
        foreach (var session in _sessions) { session.ChangedInPause = true; }
    }

    // A line for the client's console now, ahead of anything built later.
    [WireFormat]
    private static void Tell(ClientSession session, string text)
    {
        var writer = new NetWriter(16 + text.Length);
        new ConsoleText(text).Write(ref writer);
        session.Outbox.Write(writer.Written);
    }

    // A chat line, an rcon or a game command: longer than the limit is a protocol error; past the credit,
    // if it has one, it is dropped.
    private bool Talks(ClientSession session, string text, MessageCredit? credit)
    {
        if (text.Length > ClientRules.MaxText)
        {
            throw new ProtocolException($"A line of {text.Length} characters.");
        }

        return credit is null || Spends(session, credit);
    }

    // Past the credit a message is dropped, and the client hears it once until the credit comes back.
    private bool Spends(ClientSession session, MessageCredit credit)
    {
        if (credit.Spend(world.Tick, Now, out var first)) { return true; }
        if (first) { Tell(session, "Too many messages: wait a moment."); }
        return false;
    }

    // rcon (the original's 0x13): with the server's password only, and only if it has one; `map
    // <world>` and `pause [0|1]`, the answer to the client's console.
    private void Rcon(ClientSession session, Command command)
    {
        if (string.IsNullOrEmpty(_options.RconPassword))
        {
            Tell(session, "rcon is off on this server.");
            return;
        }

        // #103: an address that guessed wrong too often waits, its password not even looked at; the
        // host's own queue never does.
        var strikes = session.Trusted ? null : RconStrikesOf(session.AddressKey);
        if (strikes is { } locked && locked.Until > Now)
        {
            Tell(session, string.Create(CultureInfo.InvariantCulture, $"Too many wrong rcon passwords: wait {Math.Ceiling((locked.Until - Now).TotalSeconds):0} s."));
            return;
        }

        if (!ClientRules.SamePassword(command.Password, _options.RconPassword))
        {
            world.Log?.Invoke($"Client {session.Id} '{session.Name}': a wrong rcon password.");
            Tell(session, "Wrong rcon password.");
            if (!session.Trusted)
            {
                var failures = (strikes?.Failures ?? 0) + 1;
                ForgetOldRconStrikes();
                _rconStrikes[session.AddressKey] = new RconStrikes(failures, Now + ClientRules.RconWait(failures), Now);
            }

            return;
        }

        _rconStrikes.Remove(session.AddressKey);

        world.Log?.Invoke($"rcon from client {session.Id} '{session.Name}': {command.Text}");
        var parts = command.Text.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        switch (parts.FirstOrDefault()?.ToUpperInvariant())
        {
            case "MAP" when parts.Length == 2:
                if (world.Files.GetWorld(parts[1]) is null)
                {
                    Tell(session, $"No world '{parts[1]}'.");
                    return;
                }

                Tell(session, $"Changing the world to {parts[1]}.");
                world.RequestWorldChange(parts[1]);
                break;
            case "PAUSE":
                world.PausedByHost = parts.Length == 2 ? parts[1] != "0" : !world.PausedByHost;
                Tell(session, world.PausedByHost ? "The server is paused." : "The server runs.");
                break;
            default:
                Tell(session, $"Unknown rcon command '{command.Text}': map <world>, pause [0|1].");
                break;
        }
    }

    // An address's wrong rcon passwords (#103), while they are remembered.
    private RconStrikes? RconStrikesOf(string address) =>
        _rconStrikes.TryGetValue(address, out var strikes) && Now - strikes.Last < ClientRules.RconForget ? strikes : null;

    // Before a new address is noted: the forgotten ones go, and past the cap the one wrong longest ago.
    private void ForgetOldRconStrikes()
    {
        if (_rconStrikes.Count < MaxRconAddresses)
        {
            return;
        }

        foreach (var (address, strikes) in _rconStrikes.ToList())
        {
            if (Now - strikes.Last >= ClientRules.RconForget)
            {
                _rconStrikes.Remove(address);
            }
        }

        while (_rconStrikes.Count >= MaxRconAddresses)
        {
            _rconStrikes.Remove(_rconStrikes.MinBy(pair => pair.Value.Last).Key);
        }
    }

    // The pause of a world change (fork 1): the first client to load starts the wait; it ends when no
    // welcomed client is still loading — or still to hear of the world, its transport full —, or after
    // LoadingWait; the others enter the game later, as any client after the first one. Without a
    // client that loaded the world stays paused, as before.
    private void ReleaseLoad()
    {
        if (!world.PausedForLoading || _firstLoaded is not { } first || _firstLoadedWorld != world.WorldNumber)
        {
            return;
        }

        // ReviewV2 №129: два прохода по индексу вместо Where+ToList на каждом такте; список имён —
        // только когда ожидание истекло (редкий путь смены мира).
        var waiting = false;
        for (var i = 0; i < _sessions.Count; i++)
        {
            var session = _sessions[i];
            if (session is { Welcomed: true, LoadWaitedOut: false } && (session.State is SessionState.Loading or SessionState.Precaching
                || (session.State == SessionState.InGame && session.WorldNumber != world.WorldNumber)))
            { waiting = true; break; }
        }

        if (!waiting)
        {
            world.ClientLoaded();
            _firstLoaded = null;
            return;
        }

        if (Now - first < _options.LoadingWait)
        {
            return;
        }

        var late = new List<string>();
        for (var i = 0; i < _sessions.Count; i++)
        {
            var session = _sessions[i];
            if (session is { Welcomed: true, LoadWaitedOut: false } && (session.State is SessionState.Loading or SessionState.Precaching
                || (session.State == SessionState.InGame && session.WorldNumber != world.WorldNumber)))
            {
                // The laggards missed their wait: the next world change does not wait for them again.
                session.LoadWaitedOut = true;
                late.Add($"client {session.Id} '{session.Name}'");
            }
        }

        world.Log?.Invoke(string.Create(CultureInfo.InvariantCulture, $"The world goes on after {_options.LoadingWait.TotalSeconds:0} s without {string.Join(", ", late)}, still loading."));
        world.ClientLoaded();
        _firstLoaded = null;
    }

    // Everything due for a session this frame, as whole transport messages while the transport takes them.
    private void Pump(ClientSession session)
    {
        if (session.State == SessionState.Closed)
        {
            return;
        }

        for (var round = 0; round < Math.Max(1, _options.LoadingMessagesPerFrame); round++)
        {
            if (session.Pending is { } pending)
            {
                if (!session.Connection.TrySend(pending))
                {
                    session.Refused++;
                    if (Now - session.PendingSince > _options.SendStall)
                    {
                        Close(session, string.Create(CultureInfo.InvariantCulture, $"The client took nothing for {_options.SendStall.TotalSeconds:0} s."));
                    }

                    return;
                }

                session.BytesSent += pending.Length;
                session.Pending = null;
            }

            if (session.CloseAfterSend && session.Outbox.WrittenCount == 0)
            {
                Close(session, session.CloseReason ?? "Refused.");
                return;
            }

            var writer = new NetWriter(_scratch);
            writer.WriteBytes(session.Outbox.WrittenSpan);
            session.Outbox.Clear();
            if (!session.CloseAfterSend)
            {
                try
                {
                    Build(session, ref writer);
                }
                catch (ProtocolException e)
                {
                    // #101: what cannot go to this client (a class state over a record's 64 KB) closes
                    // its session alone; the tick and the other sessions go on.
                    _scratch = writer.Buffer;
                    Close(session, $"Protocol error: {e.Message}");
                    return;
                }
            }

            _scratch = writer.Buffer;
            if (writer.Length == 0)
            {
                return;
            }

            session.TrafficCounter.Total += writer.Length;

            if (session.State == SessionState.Loading || session.CloseAfterSend)
            {
                // A loading session goes on while the transport takes it; refused or closing
                // traffic waits for a later frame. No return: the next round flushes the
                // pending bytes and closes a drained closing session in this same update.
                session.Pending = writer.Written.ToArray();
                session.PendingSince = Now;
            }
            else if (session.Connection.TrySend(writer.Written))
            {
                // ReviewV2 №129: in the game one message a frame — hand the span over at
                // once and copy only when the transport refuses it.
                session.BytesSent += writer.Length;
                return;
            }
            else
            {
                session.Pending = writer.Written.ToArray();
                session.PendingSince = Now;
                return;
            }
        }
    }

    // The loading steps and the updates (GameWorld.dll 100B4410, analysis/engine/network.md §Загрузка мира).
    [WireFormat]
    private void Build(ClientSession session, ref NetWriter writer)
    {
        if (session.State is SessionState.Connecting or SessionState.Closed)
        {
            return;
        }

        if (session.WorldNumber != world.WorldNumber)
        {
            // The old world's events meant its objects.
            session.Mirror.Clear();
            session.Digests.Clear();
            session.PendingSounds.Clear();
            session.PendingMessages.Clear();
            session.PendingClassMessages.Clear();
            session.WorldNumber = world.WorldNumber;
            session.LoadStartedAt = Now;
            session.WorldUpdates = 0;
            session.ResourcesSent = 0;
            session.NextRecordStart = 1;
            session.State = SessionState.Loading;
            new WorldInfo(WorldLimits.Objects, world.Resources.Count - 1, world.WorldName, world.WorldNumber, world.Files.FileHash(ResourceManager.WorldPath(world.Resources.WorldFile))).Write(ref writer);
        }

        WriteResources(session, ref writer);
        if (session.State == SessionState.Loading)
        {
            if (WriteUpdate(session, ref writer, _options.LoadingBudget, 0))
            {
                // The files of the resources sent so far; the client checks its own before it loads them.
                var count = world.Resources.Count;
                var files = world.Files.ResourceFiles(world.Resources, count).Select(path => new FileHash(path, world.Files.FileHash(path))).ToList();
                PrecacheMessage.Write(ref writer, count, files);
                session.State = SessionState.Precaching;
                session.LoadStartedAt = Now;
            }
        }
        else if (session.State == SessionState.InGame)
        {
            if (world.Tick / session.UpdateDivide > session.LastUpdateTick / session.UpdateDivide)
            {
                // A multiple of the client's UPDATEDIVIDE passed since its last update: the ticks' share
                // of its RATE, never less than the server's budget.
                var ticks = world.Tick - session.LastUpdateTick;
                var budget = (int)Math.Clamp((long)session.Rate * ticks / TickTime.PerSecond, _options.UpdateBudget, int.MaxValue);
                WriteUpdate(session, ref writer, budget, ticks);
                session.LastUpdateTick = world.Tick;
                session.ChangedInPause = false;
            }
            else if (session.ChangedInPause)
            {
                // What a client changed in the standing world; past the budget the rest goes with the
                // next build, as long as there is any.
                var complete = WriteUpdate(session, ref writer, _options.UpdateBudget, world.Tick - session.LastUpdateTick);
                session.LastUpdateTick = world.Tick;
                session.ChangedInPause = !complete && session.LastRecords > 0;
            }

            // The registry's turn does not wait for an update's (100BAE50 marks them apart, and the
            // mark stays until the changes go): a turn of any tick since the last look counts. A world
            // that stands has no turns, and every look is one.
            session.RegistryDue |= world.Paused || RegistryTurnSince(session.Id, session.RegistryTurnsTick, world.Tick);
            session.RegistryTurnsTick = world.Tick;
            if (session.RegistryDue)
            {
                var registryAt = writer.Length;
                WriteRegistry(session, ref writer);
                session.TrafficCounter.Registry += writer.Length - registryAt;
                session.RegistryDue = false;
            }
        }

        // The game's lines for its console.
        foreach (var line in session.PendingConsole)
        {
            new ConsoleText(line).Write(ref writer);
        }

        session.PendingConsole.Clear();
        if (session.State == SessionState.InGame && session.SentPause != world.Paused)
        {
            // 0x1D: the client takes no records while the server stands.
            session.SentPause = world.Paused;
            var at = MessageFrame.Begin(ref writer, MessageType.Pause);
            writer.WriteBoolean(world.Paused);
            MessageFrame.End(ref writer, at);
        }
    }

    // What the client holds after an update: the mirror, the update's sounds and messages.
    private static ulong Digest(ObjectMirror mirror, List<SoundRecord> sounds, List<NetMessage> messages, List<ClassMessage> classMessages)
    {
        var digest = new UpdateDigest();
        for (var index = 1; index < WorldLimits.Objects; index++)
        {
            if (mirror.Generations[index] != 0)
            {
                digest.AddObject(index, mirror.Generations[index], mirror.ClassNumbers[index], mirror.Cores[index], mirror.States[index]);
            }
        }

        foreach (var sound in sounds)
        {
            digest.AddSound(sound);
        }

        foreach (var message in messages)
        {
            digest.AddMessage(message.Index, message.Data);
        }

        foreach (var message in classMessages)
        {
            digest.AddClassMessage(message.ClassNumber, message.Point, message.Data);
        }

        return digest.Value;
    }

    // Whether a tick after `from` up to `to` is the registry's turn: (client ^ tick) & 3 is 0
    // (GameWorld.dll 100BAE50) — one tick in four.
    private static bool RegistryTurnSince(int client, int from, int to)
    {
        for (var tick = Math.Max(from + 1, to - 3); tick <= to; tick++)
        {
            if (((client ^ tick) & 3) == 0)
            {
                return true;
            }
        }

        return false;
    }

    // The channels of the client's registry that changed since it last got them (0x16), when the
    // registry's turn came (RegistryTurnSince) or the client entered the game.
    [WireFormat]
    private static void WriteRegistry(ClientSession session, ref NetWriter writer)
    {
        if (session.Player is not { } player)
        {
            return;
        }

        for (var channel = 0; channel < ClientRegistry.Channels; channel++)
        {
            var version = player.Registry.Version(channel);
            if (version == session.RegistrySent[channel])
            {
                continue;
            }

            var at = MessageFrame.Begin(ref writer, MessageType.RegistryDelta);
            player.Registry.WriteChannel(ref writer, channel);
            MessageFrame.End(ref writer, at);
            session.RegistrySent[channel] = version;
        }
    }

    // Resources numbered since the last message: always before the records that use them.
    [WireFormat]
    private void WriteResources(ClientSession session, ref NetWriter writer)
    {
        var resources = world.Resources;
        while (session.ResourcesSent + 1 < resources.Count)
        {
            var first = session.ResourcesSent + 1;
            var count = Math.Min(ResourcesPerMessage, resources.Count - first);
            var entries = new ResourceEntry[count];
            for (var i = 0; i < count; i++)
            {
                entries[i] = new ResourceEntry(first + i, (byte)resources.ClassOf(first + i), resources.NameOf(first + i));
            }

            ResourcesMessage.Write(ref writer, entries);
            session.ResourcesSent += count;
        }
    }

    // One update: header and object records; true when the mirror now equals the world. Every
    // DigestInterval-th update of the game goes after a DigestRequest (#101) and the server keeps its
    // own digest of the mirror after it — not while a resync still has places to send.
    [WireFormat]
    private bool WriteUpdate(ClientSession session, ref NetWriter writer, int budget, int ticks)
    {
        var digestUpdate = session.State == SessionState.InGame && _options.DigestInterval > 0 && session.Mirror.UnknownCount == 0
            && (session.WorldUpdates + 1) % _options.DigestInterval == 0 ? session.WorldUpdates + 1 : 0;
        if (digestUpdate > 0)
        {
            new DigestRequest(digestUpdate).Write(ref writer);
        }

        var at = MessageFrame.Begin(ref writer, MessageType.Update);
        var player = session.Player;
        new UpdateHeader(world.Tick, ticks, player?.LastControl ?? ControlQueue.NoNumber, player?.Queue.Remainder ?? 0).Write(ref writer);
        var countAt = writer.Reserve(2);
        var start = session.NextRecordStart;

        // A loading client gets the whole world: its character comes later (0x12); the extra objects go
        // once it is in the game and its set leaves them out long enough.
        var loading = session.State != SessionState.InGame;
        session.Interest.Update(world, loading ? null : _graph, loading ? null : player, session.Mirror, loading ? InterestMode.All : _options.Interest);
        var complete = Replicator.WriteRecords(ref writer, world, session.Mirror, player, session.Interest, budget, ref start, out var records,
            RecordWritten is { } measured ? record => measured(session, record) : null, _waitingRecords, session.TrafficCounter);
        session.NextRecordStart = start;
        writer.PatchUInt16(countAt, (ushort)records);
        // ReviewV3 №181: единственная ветка записи — потоковая (Reserve/Patch); при подписке
        // UpdateWritten те же записи собираются в списки тем же проходом для digest-сверки,
        // поэтому байты прод-пути покрыты той же проверкой, что и диагностика.
        var writtenUpdate = UpdateWritten;
        var collect = writtenUpdate is not null || digestUpdate > 0;
        List<SoundRecord>? soundsWritten = collect
            ? new List<SoundRecord>(Math.Min(session.PendingSounds.Count, ushort.MaxValue)) : null;
        var soundCount = Math.Min(session.PendingSounds.Count, ushort.MaxValue);
        var soundsAt = writer.Length;
        writer.WriteUInt16((ushort)soundCount);
        for (var i = 0; i < soundCount; i++)
        {
            var soundRecord = session.PendingSounds[i].ToRecord();
            soundRecord.Write(ref writer);
            soundsWritten?.Add(soundRecord);
        }

        // Net messages to objects the client has after this update (Р9); the others are dropped.
        List<NetMessage>? messagesWritten = collect
            ? new List<NetMessage>(Math.Min(session.PendingMessages.Count, ushort.MaxValue)) : null;
        session.TrafficCounter.Sounds += writer.Length - soundsAt;
        var messageCountAt = writer.Reserve(2);
        var messageCount = 0;
        foreach (var message in session.PendingMessages)
        {
            if (messageCount >= ushort.MaxValue) { break; }
            if (session.Mirror.Generations[message.Index] != message.Generation) { continue; }
            writer.WriteUInt16((ushort)message.Index);
            writer.WriteByte((byte)message.Data.Length);
            writer.WriteBytes(message.Data);
            messageCount++;
            messagesWritten?.Add(message);
        }

        writer.PatchUInt16(messageCountAt, (ushort)messageCount);

        // Messages to client classes about points the client's set sees (Р9; the original sent them
        // to every client); the others are dropped.
        List<ClassMessage>? classMessagesWritten = collect
            ? new List<ClassMessage>(Math.Min(session.PendingClassMessages.Count, ushort.MaxValue)) : null;
        var classMessageCountAt = writer.Reserve(2);
        var classMessageCount = 0;
        foreach (var message in session.PendingClassMessages)
        {
            if (classMessageCount >= ushort.MaxValue) { break; }
            if (!session.Interest.Sees(message.Point)) { continue; }
            writer.WriteUInt16((ushort)message.ClassNumber);
            writer.WriteVector3(message.Point);
            writer.WriteByte((byte)message.Data.Length);
            writer.WriteBytes(message.Data);
            classMessageCount++;
            classMessagesWritten?.Add(message);
        }

        writer.PatchUInt16(classMessageCountAt, (ushort)classMessageCount);
        session.TrafficCounter.Messages += writer.Length - messageCountAt;

        session.PendingSounds.Clear();

        session.PendingMessages.Clear();

        session.PendingClassMessages.Clear();
        MessageFrame.End(ref writer, at);
        session.UpdatesSent++;
        session.WorldUpdates++;
        session.LastRecords = records;
        UpdateMeasured?.Invoke(session, writer.Length - at + 1);
        if (soundsWritten is not null && messagesWritten is not null && classMessagesWritten is not null)
        {
            var digest = Digest(session.Mirror, soundsWritten, messagesWritten, classMessagesWritten);
            writtenUpdate?.Invoke(new UpdateDigestRecord(session.Id, session.WorldNumber, session.WorldUpdates, world.Tick, digest));
            if (digestUpdate > 0)
            {
                session.Digests.Enqueue((digestUpdate, digest));
                while (session.Digests.Count > MaxDigestsAsked)
                {
                    session.Digests.Dequeue();
                }
            }
        }

        return complete;
    }
}
