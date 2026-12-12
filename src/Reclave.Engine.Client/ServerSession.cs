using System.Buffers;
using System.Globalization;
using System.Numerics;
using Reclave.Protocol;
using Reclave.Transport;

namespace Reclave.Engine.Client;

/// <summary>What a client says about itself in Hello.</summary>
public sealed record ClientSessionOptions
{
    /// <summary>Client variables: NAME, MODEL, TEAM, RATE and the like.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Variables { get; init; } = [];

    public string Build { get; init; } = "";

    /// <summary>The schema hash of the process (protocol 6): <c>SchemaHash.Combine</c> of its sides, which the host gives.</summary>
    public ulong Schema { get; init; }
}

/// <summary>
/// The client's side of the protocol (docs/architecture.md §Клиент; the original's client Refresh,
/// GameWorld.dll 100C40A0): sends Hello, follows the server through the loading steps of each
/// world and hands updates to the world when the clock says so — in the game; while a world loads
/// they go at once, as the original's clock starts at entering the game (GameWorld.dll 100CAF22).
/// Messages that follow a waiting update wait with it, so everything applies in the server's order.
/// A world whose .xw, or whose resources' files, differ from the server's is not played: the client
/// leaves naming the file (protocol 6), since it computes paths and collisions from its own files.
/// </summary>
public sealed class ServerSession(IConnection connection, ClientWorld world, ClientSessionOptions? options = null) : IDisposable
{
    /// <summary>Updates the client keeps before the oldest is applied regardless of the clock (+2100).</summary>
    public const int MaxQueuedUpdates = 4;

    /// <summary>
    /// Messages of any kind the client keeps waiting at most (#101): those behind a waiting update wait
    /// with it, and a server that sends a flood of them between updates would otherwise fill memory.
    /// Past it, as past <see cref="MaxQueuedUpdates"/>, the oldest update is applied regardless of the
    /// clock, and what waited behind it with it.
    /// </summary>
    public const int MaxQueuedMessages = 1024;

    /// <summary>Bytes of waiting messages at most (#101), as <see cref="MaxQueuedMessages"/>.</summary>
    public const int MaxQueuedBytes = 16 << 20;

    private readonly ClientSessionOptions _options = options ?? new ClientSessionOptions();
    private readonly ArrayBufferWriter<byte> _incoming = new();
    private readonly Queue<(MessageType Type, byte[] Buffer, int Length)> _queue = new();
    private long _queuedBytes;
    private readonly Queue<byte[]> _outgoing = new();
    private long _outgoingBytes;

    /// <summary>Bytes the transport may refuse to take before the session closes (review V9, swe-2):
    /// a server that takes nothing must not let commands and input pile up for ever.</summary>
    public const int MaxOutgoingBytes = 1 << 20;
    // ReviewV4 #242: the arrays of applied messages, lent again to the next ones - a received
    // message was a new array each, an update every tick. At most SpareBuffers are kept.
    private readonly List<byte[]> _spare = [];
    private const int SpareBuffers = 16, MaxSpareBytes = 64 << 10;    private byte[] _controls = new byte[64];
    private byte[] _answer = new byte[32];
    private Action<UpdateDigestRecord>? _takeDigest, _listening;
    private ulong _digest;
    private readonly List<int> _queuedTicks = [];
    private bool _newWorld;

    // The number of the next update, whose digest the server asked for (#101); 0 — none asked.
    private int _digestUpdate;

    public ClientWorld World => world;

    public IConnection Connection => connection;

    public SessionState State { get; private set; } = SessionState.Connecting;

    /// <summary>The number the server gave this client, −1 before Welcome.</summary>
    public int ClientId { get; private set; } = -1;

    public string ServerName { get; private set; } = "";

    public string GameType { get; private set; } = "";

    /// <summary>Why the session closed, when it did.</summary>
    public string? CloseReason { get; private set; }

    public long BytesReceived { get; private set; }

    /// <summary>Updates of the game waiting for the clock, <see cref="MaxQueuedUpdates"/> at most.</summary>
    public int QueuedUpdates => _queuedTicks.Count;

    /// <summary>Loads resources when the server sends Precache; without it the client answers Loaded at once.</summary>
    public IClientPrecache? Precache { get; set; }

    /// <summary>The server stands (0x1D): the client takes no control records meanwhile.</summary>
    public bool ServerPaused { get; private set; }

    /// <summary>Where the server's lines for the console go (0x13): chat, answers, warnings.</summary>
    public Action<string>? ConsoleOutput { get; set; }

    /// <summary>Tells the server variables that changed (2, 0x17): NAME, MODEL, RATE, UPDATEDIVIDE.</summary>
    [WireFormat]
    public void SendVariables(IReadOnlyList<KeyValuePair<string, string>> variables)
    {
        var writer = new NetWriter(64);
        new ClientVars(variables).Write(ref writer);
        Send(writer.Written.ToArray());
    }

    /// <summary>A chat line (say, say_team).</summary>
    [WireFormat]
    public void Say(string text, bool team = false)
    {
        var writer = new NetWriter(16 + text.Length);
        new Protocol.Say(text, team).Write(ref writer);
        Send(writer.Written.ToArray());
    }

    /// <summary>An rcon command with the server's password.</summary>
    [WireFormat]
    public void Command(string password, string text)
    {
        var writer = new NetWriter(16 + password.Length + text.Length);
        new Protocol.Command(password, text).Write(ref writer);
        Send(writer.Written.ToArray());
    }

    /// <summary>Команда игрового окна; сервер проверяет роль клиента и текущее состояние кампании.</summary>
    [WireFormat]
    public void GameCommand(string text)
    {
        var writer = new NetWriter(16 + text.Length);
        new Protocol.GameCommand(text).Write(ref writer);
        Send(writer.Written.ToArray());
    }

    /// <summary>Says Hello.</summary>
    [WireFormat]
    public void Start()
    {
        var writer = new NetWriter(256);
        new Hello(_options.Schema, _options.Build, _options.Variables).Write(ref writer);
        Send(writer.Written.ToArray());
    }

    /// <summary>Reads what the server sent and applies it as far as <paramref name="clock"/> lets updates go.</summary>
    public void ReceiveAll(IClientClock clock)
    {
        Flush();
        try
        {
            while (State != SessionState.Closed && connection.TryReceive(_incoming))
            {
                BytesReceived += _incoming.WrittenCount;
                var reader = new NetReader(_incoming.WrittenSpan);
                while (MessageFrame.TryRead(ref reader, out var type, out var data))
                {
                    var buffer = Lend(data.Length);
                    data.CopyTo(buffer);
                    _queue.Enqueue((type, buffer, data.Length));
                    _queuedBytes += data.Length;
                    if (type == MessageType.Update)
                    {
                        var header = new NetReader(data);
                        _queuedTicks.Add(UpdateHeader.Read(ref header).Ticks);
                        if (_queuedTicks.Count > MaxQueuedUpdates)
                        {
                            Apply(1);
                        }
                    }

                    // Too much waiting: what may go goes, then the oldest update with what follows it.
                    while (State != SessionState.Closed && (_queue.Count > MaxQueuedMessages || _queuedBytes > MaxQueuedBytes))
                    {
                        Apply(0);
                        if (_queue.Count > MaxQueuedMessages || _queuedBytes > MaxQueuedBytes)
                        {
                            Apply(1);
                        }
                    }
                }

                _incoming.Clear();
            }

            // What loads goes first, so the clock sees only the game's updates; a new world starts it again.
            Apply(0);
            if (_newWorld)
            {
                _newWorld = false;
                clock.Restart();
            }

            Apply(clock.UpdatesToApply(_queuedTicks));
            if (_newWorld) { _newWorld = false; clock.Restart(); }
        }
        catch (ProtocolException e)
        {
            _incoming.Clear();
            Close($"Protocol error: {e.Message}");
            return;
        }

        if (State != SessionState.Closed && connection.State is LinkState.Closed or LinkState.TimedOut && _queue.Count == 0)
        {
            Close(connection.State == LinkState.TimedOut ? "Server timed out." : "Server closed the connection.");
        }

        Flush();
    }

    /// <summary>
    /// Sends the control records added since the last call (the client's slot 247, GameWorld.dll
    /// 100CBCE0), in the game only; the host calls it once a frame, before the server reads.
    /// </summary>
    [WireFormat]
    public void SendControls()
    {
        if (State != SessionState.InGame || world.Controls.Unsent == 0)
        {
            return;
        }

        // ReviewV4 #242: the frame's records go out of one array kept for them, and straight to
        // the connection when nothing waits before them (it copies what it takes).
        var writer = new NetWriter(_controls);
        var at = MessageFrame.Begin(ref writer, MessageType.Controls);
        writer.WriteVarUInt32((uint)world.Controls.Unsent);
        foreach (var record in world.Controls.TakeUnsent())
        {
            record.Write(ref writer);
        }

        MessageFrame.End(ref writer, at);
        _controls = writer.Buffer;
        Send(writer.Written);
    }

    /// <summary>Tells the server the client leaves and closes the connection.</summary>
    [WireFormat]
    public void Disconnect(string reason)
    {
        if (State == SessionState.Closed)
        {
            return;
        }

        var writer = new NetWriter(64);
        new Protocol.Disconnect(reason).Write(ref writer);
        Send(writer.Written.ToArray());
        Flush();
        Close(reason);
    }

    public void Dispose()
    {
        connection.Dispose();
        State = SessionState.Closed;
    }

    // Messages in order; an update of the game only while the clock allows another.
    private void Apply(int updates)
    {
        while (State != SessionState.Closed && _queue.TryPeek(out var message))
        {
            if (message.Type == MessageType.Update)
            {
                if (State == SessionState.InGame)
                {
                    if (updates == 0 && !world.TimeLeap)
                    {
                        return;
                    }

                    if (updates > 0) { updates--; }
                }

                _queuedTicks.RemoveAt(0);
            }

            _queue.Dequeue();
            _queuedBytes -= message.Length;
            Handle(message.Type, message.Buffer.AsSpan(0, message.Length));
            if (_spare.Count < SpareBuffers && message.Buffer.Length <= MaxSpareBytes) { _spare.Add(message.Buffer); }
        }
    }

    // An array of at least that many bytes: a spare one, or a new one rounded up to a power of two.
    private byte[] Lend(int length)
    {
        for (var i = _spare.Count - 1; i >= 0; i--)
        {
            if (_spare[i].Length < length) { continue; }
            var buffer = _spare[i];
            _spare.RemoveAt(i);
            return buffer;
        }

        return new byte[Math.Max(256, (int)BitOperations.RoundUpToPowerOf2((uint)length))];
    }

    [WireFormat]
    private void Handle(MessageType type, ReadOnlySpan<byte> data)
    {
        switch (type)
        {
            case MessageType.Challenge:
                // ReviewV9 N9-1: the server welcomes a client only once it hears its number back.
                var answer = new NetWriter(16);
                new ChallengeAnswer(Protocol.Challenge.Read(data).Value).Write(ref answer);
                Send(answer.Written.ToArray());
                break;
            case MessageType.Welcome:
                var welcome = Welcome.Read(data);
                ClientId = welcome.ClientId;
                ServerName = welcome.ServerName;
                GameType = welcome.GameType;
                break;
            case MessageType.Reject:
                var reject = Reject.Read(data);
                Close($"Refused ({reject.Reason}): {reject.Text}");
                break;
            case MessageType.World:
                var info = WorldInfo.Read(data);
                world.BeginWorld(info);
                Precache?.UnloadWorld();
                State = SessionState.Loading;
                _digestUpdate = 0;
                _newWorld = true;
                if (world.Files is { } files && files.FileHash(ResourceManager.WorldPath(info.Name)) != info.WorldHash)
                {
                    Disconnect($"{ResourceManager.WorldPath(info.Name)} differs from the server's.");
                }

                break;
            case MessageType.Resources when State is SessionState.Loading or SessionState.Precaching or SessionState.InGame:
                world.SetResources(ResourcesMessage.Read(data));
                break;
            case MessageType.Update when State is SessionState.Loading or SessionState.InGame:
                var timeLeap = world.TimeLeap;
                if (_digestUpdate > 0)
                {
                    ApplyAndAnswerDigest(data);
                }
                else
                {
                    world.ApplyUpdate(data);
                }

                // После скачка тактов обычные сетевые часы начинают отсчёт заново.
                if (timeLeap || world.TimeLeap) { _newWorld = true; }
                break;
            case MessageType.Precache when State == SessionState.Loading:
                if (DifferentFile(PrecacheMessage.Read(data)) is { } different)
                {
                    Disconnect(different);
                    break;
                }

                State = SessionState.Precaching;
                Precache?.Precache(world);
                world.Sound?.Precache(world);
                var writer = new NetWriter(16);
                new Loaded(world.WorldNumber).Write(ref writer);
                Send(writer.Written.ToArray());
                break;
            case MessageType.EnterGame when State == SessionState.Precaching:
                State = SessionState.InGame;
                break;
            case MessageType.RegistryDelta:
                var registry = new NetReader(data);
                world.Registry.ReadChannel(ref registry);
                if (!registry.End)
                {
                    throw new ProtocolException($"{registry.Remaining} bytes after a registry channel.");
                }

                break;
            case MessageType.Pause:
                var pause = new NetReader(data);
                ServerPaused = pause.ReadBoolean();
                break;
            case MessageType.Console:
                ConsoleOutput?.Invoke(ConsoleText.Read(data).Text);
                break;
            case MessageType.DigestRequest:
                _digestUpdate = DigestRequest.Read(data).Update;
                break;
            case MessageType.Disconnect:
                Close($"Server: {Protocol.Disconnect.Read(data).Reason}");
                break;
            default:
                throw new ProtocolException($"Unexpected message {type} in state {State}.");
        }
    }

    // The update the server asked about (#101): the digest of what the client holds after it — the
    // world's own, of every update when something else listens too — goes back with the number the
    // server gave it.
    // ReviewV4 #242: the hook is one delegate kept for it and the answer goes out of a kept array -
    // a closure over the digest was two objects a second in every game.
    [WireFormat]
    private void ApplyAndAnswerDigest(ReadOnlySpan<byte> data)
    {
        _listening = world.UpdateApplied;
        _digest = 0;
        world.UpdateApplied = _takeDigest ??= TakeDigest;
        try
        {
            world.ApplyUpdate(data);
        }
        finally
        {
            world.UpdateApplied = _listening;
            _listening = null;
        }

        var writer = new NetWriter(_answer);
        new DigestAnswer(world.WorldNumber, _digestUpdate, _digest).Write(ref writer);
        _answer = writer.Buffer;
        _digestUpdate = 0;
        Send(writer.Written);
    }

    private void TakeDigest(UpdateDigestRecord record)
    {
        _digest = record.Digest;
        _listening?.Invoke(record);
    }

    // Why the files of the world's resources the server hashed are not the client's, or null: the
    // same files for the same resources, each with the same hash. A client without files checks nothing.
    private string? DifferentFile((int Resources, List<FileHash> Files) precache)
    {
        if (precache.Resources > world.Resources.Count)
        {
            throw new ProtocolException($"Precache covers {precache.Resources} resources, the client has {world.Resources.Count}.");
        }

        if (world.Files is not { } files)
        {
            return null;
        }

        var own = files.ResourceFiles(world.Resources, precache.Resources);
        if (!own.SequenceEqual(precache.Files.Select(file => file.Path), StringComparer.OrdinalIgnoreCase))
        {
            return $"The resources of {world.WorldName} name other files than the server's.";
        }

        foreach (var file in precache.Files)
        {
            if (files.FileHash(file.Path) != file.Hash)
            {
                return $"{file.Path} differs from the server's.";
            }
        }

        return null;
    }

    private void Send(byte[] message)
    {
        if (State == SessionState.Closed) { return; }
        _outgoing.Enqueue(message);
        _outgoingBytes += message.Length;
        Flush();
        if (_outgoingBytes > MaxOutgoingBytes)
        {
            Close(string.Create(CultureInfo.InvariantCulture, $"The server took nothing while {_outgoingBytes} bytes waited to go."));
        }
    }

    // A message in a buffer the caller reuses: sent as it is when nothing waits before it, else a
    // copy waits in line.
    private void Send(ReadOnlySpan<byte> message)
    {
        Flush();
        if (_outgoing.Count == 0 && connection.TrySend(message)) { return; }
        Send(message.ToArray());
    }

    private void Flush()
    {
        while (_outgoing.TryPeek(out var message) && connection.TrySend(message))
        {
            _outgoing.Dequeue();
            _outgoingBytes -= message.Length;
        }
    }

    private void Close(string reason)
    {
        State = SessionState.Closed;
        CloseReason ??= reason;
        _queue.Clear();
        _queuedBytes = 0;
        _queuedTicks.Clear();
        _outgoing.Clear();
        _outgoingBytes = 0;
        connection.Dispose();
    }
}
