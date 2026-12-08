using System.Buffers;
using System.Net;

namespace Reclave.Transport;

/// <summary>How a <see cref="LinkConditioner"/> spoils a link; both directions alike.</summary>
public sealed record LinkProfile
{
    /// <summary>Seconds every message takes at least.</summary>
    public double Latency { get; init; }

    /// <summary>Seconds of a random extra wait, up to this; the order of messages is kept.</summary>
    public double Jitter { get; init; }

    /// <summary>Bytes a second a direction carries, 0 for no limit.</summary>
    public double BytesPerSecond { get; init; }

    /// <summary>
    /// The chance a message stalls its direction: a packet of a reliable channel lost and waiting
    /// for its resend, everything after it waiting too (docs/architecture.md §Транспорт).
    /// </summary>
    public double StallChance { get; init; }

    /// <summary>How long a stall holds a direction, seconds.</summary>
    public double StallSeconds { get; init; }

    /// <summary>
    /// Bytes a direction holds on the way (back-pressure); 0 for no limit. A full outgoing direction
    /// refuses the client's message; a full incoming one stops taking the connection's messages, so
    /// the connection fills and refuses the server's.
    /// </summary>
    public int Capacity { get; init; }
}

/// <summary>
/// A connection over a worse link (docs/architecture.md §Транспорт), for checks in one process: each
/// direction holds its messages for the latency and a random jitter, in their order; a bandwidth
/// limit spaces them out; a stall — a lost packet of a reliable channel waiting for its resend —
/// holds a direction for a while. It wraps the client's end: what the client sends waits here
/// before it reaches the connection, what comes from the connection waits here before the client
/// gets it. Time is the host's clock, so tests run on time of their own; the random numbers come
/// from a seed.
/// </summary>
public sealed class LinkConditioner(IConnection inner, LinkProfile profile, Func<double> clock, int seed = 1) : IConnection
{
    // Each direction spoils by numbers of its own: what one side sends does not change how the
    // other side's messages fare.
    private readonly Line _outgoing = new(new Random(seed));
    private readonly Line _incoming = new(new Random(unchecked((seed * 31) + 17)));
    private readonly ArrayBufferWriter<byte> _buffer = new();

    public int Id => inner.Id;

    public IPEndPoint? RemoteEndPoint => inner.RemoteEndPoint;

    /// <summary>The connection's state; a closed one stays open while what it delivered still waits here.</summary>
    public LinkState State => inner.State is LinkState.Closed or LinkState.TimedOut && _incoming.Count > 0 ? LinkState.Connected : inner.State;

    /// <summary>The inner round trip and the delay of both directions.</summary>
    public TimeSpan RoundTrip => inner.RoundTrip + TimeSpan.FromSeconds(2 * (profile.Latency + (profile.Jitter / 2)));

    /// <summary>Messages on their way in both directions.</summary>
    public int InFlight => _outgoing.Count + _incoming.Count;

    public bool TrySend(ReadOnlySpan<byte> message)
    {
        Pump();
        if (profile.Capacity > 0 && _outgoing.Count > 0 && _outgoing.Bytes + message.Length > profile.Capacity)
        {
            return false;
        }

        _outgoing.Add(message.ToArray(), Due(_outgoing, message.Length));
        Pump();
        return true;
    }

    public bool TryReceive(IBufferWriter<byte> message)
    {
        Pump();
        while ((profile.Capacity == 0 || _incoming.Bytes < profile.Capacity) && inner.TryReceive(_buffer))
        {
            _incoming.Add(_buffer.WrittenSpan.ToArray(), Due(_incoming, _buffer.WrittenCount));
            _buffer.Clear();
        }

        if (!_incoming.TryTake(clock(), out var data))
        {
            return false;
        }

        message.Write(data);
        return true;
    }

    public void Dispose() => inner.Dispose();

    // Messages whose time came go to the connection, in order, as far as it takes them.
    private void Pump()
    {
        var now = clock();
        while (_outgoing.TryPeek(now, out var data) && inner.TrySend(data))
        {
            _outgoing.TryTake(now, out _);
        }
    }

    // When a message sent now arrives: the latency and a jitter, a stall now and then, after the
    // one before it and — with a bandwidth — after that one's bytes have gone.
    private double Due(Line line, int bytes)
    {
        var at = clock() + profile.Latency + (line.Random.NextDouble() * profile.Jitter);
        if (profile.StallChance > 0 && line.Random.NextDouble() < profile.StallChance)
        {
            at += profile.StallSeconds;
        }

        if (profile.BytesPerSecond > 0)
        {
            at = Math.Max(at, line.LastDue + (bytes / profile.BytesPerSecond));
        }

        at = Math.Max(at, line.LastDue);
        line.LastDue = at;
        return at;
    }

    private sealed class Line(Random random)
    {
        private readonly Queue<(double Due, byte[] Data)> _messages = new();

        public Random Random => random;

        public double LastDue { get; set; } = double.NegativeInfinity;

        public int Count => _messages.Count;

        public int Bytes { get; private set; }

        public void Add(byte[] data, double due)
        {
            _messages.Enqueue((due, data));
            Bytes += data.Length;
        }

        public bool TryPeek(double now, out byte[] data)
        {
            if (_messages.TryPeek(out var first) && first.Due <= now)
            {
                data = first.Data;
                return true;
            }

            data = [];
            return false;
        }

        public bool TryTake(double now, out byte[] data)
        {
            if (!TryPeek(now, out data))
            {
                return false;
            }

            _messages.Dequeue();
            Bytes -= data.Length;
            return true;
        }
    }
}
