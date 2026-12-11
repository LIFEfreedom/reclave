using Reclave.Protocol;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class ProtocolMessageTests
{
    // ReviewV10 F-7: these three took whatever followed their fields.
    [Theory]
    [InlineData(MessageType.Welcome)]
    [InlineData(MessageType.Disconnect)]
    [InlineData(MessageType.Resources)]
    public void AMessageWithBytesAfterItsFieldsIsRefused(MessageType type)
    {
        Read(type, Data(type));
        Assert.Contains("1 bytes after", Assert.Throws<ProtocolException>(() => Read(type, [.. Data(type), 0])).Message);
    }

    // A server of another build refuses the client with its own Reject: the reason must be read anyway.
    [Fact]
    public void ARejectIsReadWithWhateverFollowsIt()
    {
        var reject = Reject.Read([.. Data(MessageType.Reject), 1, 2, 3]);
        Assert.Equal(new Reject(RejectReason.ServerFull, "full"), reject);
    }

    private static void Read(MessageType type, byte[] data)
    {
        switch (type)
        {
            case MessageType.Welcome: Assert.Equal(new Welcome(3, "server", "Campaign"), Welcome.Read(data)); break;
            case MessageType.Disconnect: Assert.Equal(new Disconnect("bye"), Disconnect.Read(data)); break;
            default: Assert.Equal([new ResourceEntry(7, 1, "sword")], ResourcesMessage.Read(data)); break;
        }
    }

    private static byte[] Data(MessageType type)
    {
        var writer = new NetWriter(64);
        switch (type)
        {
            case MessageType.Welcome: new Welcome(3, "server", "Campaign").Write(ref writer); break;
            case MessageType.Disconnect: new Disconnect("bye").Write(ref writer); break;
            case MessageType.Reject: new Reject(RejectReason.ServerFull, "full").Write(ref writer); break;
            default: var entries = new[] { new ResourceEntry(7, 1, "sword") }; ResourcesMessage.Write(ref writer, entries); break;
        }

        var reader = new NetReader(writer.Written);
        Assert.True(MessageFrame.TryRead(ref reader, out var read, out var data));
        Assert.Equal(type, read);
        return data.ToArray();
    }
}
