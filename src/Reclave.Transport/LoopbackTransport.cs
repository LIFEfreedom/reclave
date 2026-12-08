using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace Reclave.Transport;

/// <summary>
/// How much one direction of an in-memory connection holds. The original's local clients had two
/// queues of 16 packets each (CL_LOCALMSGBUFFER, GameWorld.dll 100CC280); a full queue refuses the
/// next message, so backpressure works the same as over the network. One message longer than
/// <see cref="Bytes"/> still goes into an empty queue.
/// </summary>
public readonly record struct LoopbackLimits(int Messages, int Bytes)
{
    /// <summary>16 messages like the original, up to 1 MB.</summary>
    public static LoopbackLimits Default => new(16, 1 << 20);
}

/// <summary>
/// The in-memory queue (docs/architecture.md, Р3): a transport whose connections carry the same
/// bytes the network would, through two bounded queues, server → client and client → server. A
/// message is copied when sent, so the sender cannot change it afterwards and the receiver never
/// sees the sender's buffers. The round trip is zero and nothing times out; either side closes the
/// connection for both, and messages already queued can still be received.
/// </summary>
public static class LoopbackTransport
{
    /// <summary>A connected pair: the server's end and the client's end.</summary>
    public static (IConnection Server, IConnection Client) CreatePair(int id, LoopbackLimits limits)
    {
        var toClient = new LoopbackQueue(limits);
        var toServer = new LoopbackQueue(limits);
        var link = new LoopbackLink();
        return (new LoopbackConnection(id, toClient, toServer, link), new LoopbackConnection(id, toServer, toClient, link));
    }
}

/// <summary>
/// Accepts in-memory connections: the host calls <see cref="Connect"/> for its own client and the
/// server takes the other end like any connection (docs/architecture.md §Очередь в памяти).
/// </summary>
public sealed class LoopbackListener(LoopbackLimits limits) : IListener
{
    private readonly Queue<IConnection> _pending = new();
    private int _lastId;

    public LoopbackListener()
        : this(LoopbackLimits.Default)
    {
    }

    /// <summary>Opens a connection; returns the client's end, the server's end waits for <see cref="TryAccept"/>.</summary>
    public IConnection Connect()
    {
        var (server, client) = LoopbackTransport.CreatePair(++_lastId, limits);
        _pending.Enqueue(server);
        return client;
    }

    public void Poll()
    {
    }

    public bool TryAccept([NotNullWhen(true)] out IConnection? connection) => _pending.TryDequeue(out connection);

    public void Dispose()
    {
        while (_pending.TryDequeue(out var connection))
        {
            connection.Dispose();
        }
    }
}

internal sealed class LoopbackLink
{
    public bool Closed { get; set; }
}

internal sealed class LoopbackQueue(LoopbackLimits limits)
{
    // ReviewV2 №129: буферы очереди — из общего пула с возвратом при чтении, а не ToArray()
    // на сообщение; непочитанные остатки подбирает GC, пул этого не замечает.
    private readonly Queue<(byte[] Array, int Length)> _messages = new();
    private int _bytes;

    public bool TryEnqueue(ReadOnlySpan<byte> message)
    {
        if (_messages.Count > 0 && (_messages.Count >= limits.Messages || _bytes + message.Length > limits.Bytes))
        {
            return false;
        }

        var rented = ArrayPool<byte>.Shared.Rent(message.Length);
        message.CopyTo(rented);
        _messages.Enqueue((rented, message.Length));
        _bytes += message.Length;
        return true;
    }

    public bool TryDequeue(IBufferWriter<byte> destination)
    {
        if (!_messages.TryDequeue(out var message))
        {
            return false;
        }

        _bytes -= message.Length;
        destination.Write(new ReadOnlySpan<byte>(message.Array, 0, message.Length));
        ArrayPool<byte>.Shared.Return(message.Array);
        return true;
    }
}

internal sealed class LoopbackConnection(int id, LoopbackQueue outgoing, LoopbackQueue incoming, LoopbackLink link) : IConnection
{
    public int Id => id;

    public LinkState State => link.Closed ? LinkState.Closed : LinkState.Connected;

    public TimeSpan RoundTrip => TimeSpan.Zero;

    /// <summary>The in-memory queue has no address: all its connections share one limit.</summary>
    public IPEndPoint? RemoteEndPoint => null;

    public bool TrySend(ReadOnlySpan<byte> message) => !link.Closed && outgoing.TryEnqueue(message);

    public bool TryReceive(IBufferWriter<byte> message) => incoming.TryDequeue(message);

    public void Dispose() => link.Closed = true;
}
