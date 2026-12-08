using System.Buffers;
using Reclave.Transport;
using Xunit;

namespace Reclave.Engine.Tests;

public class TransportTests
{
    [Fact]
    public void MessagesArriveInOrderAndAsCopies()
    {
        var (server, client) = LoopbackTransport.CreatePair(1, LoopbackLimits.Default);
        var message = new byte[] { 1, 2, 3 };
        Assert.True(client.TrySend(message));
        message[0] = 9;
        Assert.True(client.TrySend(new byte[] { 4 }));

        var buffer = new ArrayBufferWriter<byte>();
        Assert.True(server.TryReceive(buffer));
        Assert.Equal([1, 2, 3], buffer.WrittenSpan.ToArray());
        buffer.Clear();
        Assert.True(server.TryReceive(buffer));
        Assert.Equal([4], buffer.WrittenSpan.ToArray());
        buffer.Clear();
        Assert.False(server.TryReceive(buffer));
        Assert.False(client.TryReceive(buffer));
    }

    [Fact]
    public void AFullQueueRefusesUntilItIsRead()
    {
        var (server, client) = LoopbackTransport.CreatePair(1, new LoopbackLimits(2, 100));
        Assert.True(server.TrySend(new byte[10]));
        Assert.True(server.TrySend(new byte[10]));
        Assert.False(server.TrySend(new byte[10]));

        var buffer = new ArrayBufferWriter<byte>();
        Assert.True(client.TryReceive(buffer));
        Assert.True(server.TrySend(new byte[10]));

        // Bytes count too, but one message always fits an empty queue.
        var (a, b) = LoopbackTransport.CreatePair(2, new LoopbackLimits(16, 100));
        Assert.True(a.TrySend(new byte[60]));
        Assert.False(a.TrySend(new byte[60]));
        Assert.True(b.TryReceive(buffer));
        Assert.True(a.TrySend(new byte[500]));
        Assert.Equal(TimeSpan.Zero, a.RoundTrip);
    }

    [Fact]
    public void ClosingClosesBothEndsButKeepsWhatWasSent()
    {
        var (server, client) = LoopbackTransport.CreatePair(1, LoopbackLimits.Default);
        Assert.Equal(LinkState.Connected, server.State);
        Assert.True(server.TrySend(new byte[] { 7 }));
        server.Dispose();
        Assert.Equal(LinkState.Closed, client.State);
        Assert.False(client.TrySend(new byte[] { 1 }));

        var buffer = new ArrayBufferWriter<byte>();
        Assert.True(client.TryReceive(buffer));
        Assert.Equal([7], buffer.WrittenSpan.ToArray());
    }

    [Fact]
    public void TheListenerHandsOverTheServersEnd()
    {
        using var listener = new LoopbackListener();
        Assert.False(listener.TryAccept(out _));
        var client = listener.Connect();
        Assert.True(listener.TryAccept(out var server));
        Assert.True(client.TrySend(new byte[] { 5 }));
        var buffer = new ArrayBufferWriter<byte>();
        Assert.True(server.TryReceive(buffer));
        Assert.Equal(client.Id, server.Id);
    }
}
