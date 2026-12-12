using System.Buffers;
using System.Net;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Protocol;
using Reclave.Transport;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>A hostile server: numbers, indices and parents outside every table close the session
/// with a protocol reason instead of escaping as an unrelated exception.</summary>
public sealed class ClientTrustTests
{
    [Fact]
    public void ResourceNumberBeyondUShortClosesTheSession()
    {
        var session = OpenSession(out _);
        var writer = new NetWriter(64);
        ResourceEntry[] entries = [new(10_000_000, 0, "SND:boom")];
        ResourcesMessage.Write(ref writer, entries);
        Enqueue(session, writer.Written.ToArray());
        session.ReceiveAll(new LaggingClock(0));

        Assert.Equal(SessionState.Closed, session.State);
        Assert.StartsWith("Protocol error", session.CloseReason, StringComparison.Ordinal);
    }

    [Fact]
    public void NetMessageIndexOutsideTheTableClosesTheSession()
    {
        var session = OpenSession(out _);
        var update = new NetWriter(128);
        WriteUpdateHeader(ref update);
        update.WriteUInt16(0); // records
        update.WriteUInt16(0); // sounds
        update.WriteUInt16(1); // messages
        update.WriteUInt16(5000); // index, no such slot
        update.WriteByte(0);
        update.WriteUInt16(0); // class messages
        Enqueue(session, Frame(MessageType.Update, update.Written));
        session.ReceiveAll(new LaggingClock(0));

        Assert.Equal(SessionState.Closed, session.State);
        Assert.StartsWith("Protocol error", session.CloseReason, StringComparison.Ordinal);
    }

    [Fact]
    public void ParentOutsideTheTableClosesTheSession()
    {
        var session = OpenSession(out _);
        var update = new NetWriter(128);
        WriteUpdateHeader(ref update);
        update.WriteUInt16(1); // records
        update.WriteUInt16(5 | ObjectRecord.New | ObjectRecord.HasCore | ObjectRecord.Alive);
        update.WriteUInt16(1); // generation
        update.WriteUInt16(0); // class number: the basic class
        update.WriteVarUInt64(4); // core delta: only Parent, the third field
        update.WriteUInt16(5000); // parent, no such slot
        update.WriteUInt16(0); // sounds
        update.WriteUInt16(0); // messages
        update.WriteUInt16(0); // class messages
        Enqueue(session, Frame(MessageType.Update, update.Written));
        session.ReceiveAll(new LaggingClock(0));

        Assert.Equal(SessionState.Closed, session.State);
        Assert.Contains("parent", session.CloseReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AServerThatTakesNothingClosesTheSessionAtTheLimitOfWaitingBytes()
    {
        // ReviewV9 swe-2: what the transport refused waited in a queue without end.
        var session = OpenSession(out _);
        ((ScriptedConnection)session.Connection).Refuses = true;
        var line = new string('x', 1000);
        for (var i = 0; i < 2 * ServerSession.MaxOutgoingBytes / line.Length && session.State != SessionState.Closed; i++)
        {
            session.Say(line);
        }

        Assert.Equal(SessionState.Closed, session.State);
        Assert.StartsWith("The server took nothing", session.CloseReason, StringComparison.Ordinal);
    }

    private static ServerSession OpenSession(out ClientWorld world)
    {
        world = new ClientWorld(new ClientClassRegistry());
        var incoming = new Queue<byte[]>();
        var session = new ServerSession(new ScriptedConnection(incoming), world);
        var welcome = new NetWriter(64);
        new Welcome(0, "tests", "game").Write(ref welcome);
        incoming.Enqueue(welcome.Written.ToArray());
        var info = new NetWriter(64);
        new WorldInfo(WorldLimits.Objects, 0, "test", 0, 0).Write(ref info);
        incoming.Enqueue(info.Written.ToArray());
        session.ReceiveAll(new LaggingClock(0));
        Assert.Equal(SessionState.Loading, session.State);
        return session;
    }

    private static void WriteUpdateHeader(ref NetWriter writer)
    {
        writer.WriteInt32(0); // tick
        writer.WriteByte(0); // ticks
        writer.WriteUInt16(0xFFFF); // last control
        writer.WriteInt16(0); // control remainder
    }

    private static byte[] Frame(MessageType type, ReadOnlySpan<byte> payload)
    {
        var writer = new NetWriter(payload.Length + 16);
        var at = MessageFrame.Begin(ref writer, type);
        writer.WriteBytes(payload);
        MessageFrame.End(ref writer, at);
        return writer.Written.ToArray();
    }

    private static void Enqueue(ServerSession session, byte[] message)
    {
        ((ScriptedConnection)session.Connection).Enqueue(message);
    }

    private sealed class ScriptedConnection(Queue<byte[]> incoming) : IConnection
    {
        public int Id => 7;

        public LinkState State => LinkState.Connected;

        public TimeSpan RoundTrip => TimeSpan.Zero;

        public IPEndPoint? RemoteEndPoint => null;

        public void Enqueue(byte[] message) => incoming.Enqueue(message);

        public bool Refuses { get; set; }

        public bool TrySend(ReadOnlySpan<byte> message) => !Refuses;

        public bool TryReceive(IBufferWriter<byte> message)
        {
            if (!incoming.TryDequeue(out var next))
            {
                return false;
            }

            message.Write(next);
            return true;
        }

        public void Dispose()
        {
        }
    }
}
