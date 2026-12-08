using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace Reclave.Transport;

/// <summary>
/// State of a connection. The original asked its transport the same (CNetwork slot 22: 0x01 alive,
/// 0x80 timed out, analysis/engine/network.md).
/// </summary>
public enum LinkState
{
    Connecting,
    Connected,
    TimedOut,
    Closed,
}

/// <summary>
/// One connection: byte messages of any size, delivered reliably and in order, and nothing else
/// (docs/architecture.md §Транспорт). The protocol above breaks without this: the server counts
/// what it sent as delivered.
/// </summary>
public interface IConnection : IDisposable
{
    /// <summary>A number for logs, unique within the transport that made the connection.</summary>
    int Id { get; }

    LinkState State { get; }

    /// <summary>Round trip time; zero for the in-memory queue.</summary>
    TimeSpan RoundTrip { get; }

    /// <summary>The peer's end point, without the port's meaning; null when the transport does not say (the in-memory queue).</summary>
    IPEndPoint? RemoteEndPoint { get; }

    /// <summary>
    /// Queues a message. False means the channel is full and nothing was queued: the caller keeps the
    /// message and tries again later (backpressure). A closed connection takes nothing.
    /// </summary>
    bool TrySend(ReadOnlySpan<byte> message);

    /// <summary>Writes the next incoming message to <paramref name="message"/>; false when there is none.</summary>
    bool TryReceive(IBufferWriter<byte> message);
}

/// <summary>The server side of a transport: takes the connections clients open.</summary>
public interface IListener : IDisposable
{
    /// <summary>Lets the transport do its work; called once a frame.</summary>
    void Poll();

    bool TryAccept([NotNullWhen(true)] out IConnection? connection);
}
