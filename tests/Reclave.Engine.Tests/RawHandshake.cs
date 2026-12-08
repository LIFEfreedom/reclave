using System.Buffers;
using Reclave.Engine.Server;
using Reclave.Protocol;
using Reclave.Transport;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// A client written by hand: Hello, then the answer to the server's Challenge (ReviewV9 N9-1), which
/// is what a real client's <c>ServerSession</c> does by itself.
/// </summary>
internal static class RawHandshake
{
    /// <summary>Sends Hello and answers the Challenge; the session is welcomed after the last ReceiveAll.</summary>
    public static void Welcome(IConnection connection, ServerNetwork network, Hello hello)
    {
        var writer = new NetWriter(1024);
        hello.Write(ref writer);
        Assert.True(connection.TrySend(writer.Written.ToArray()));
        network.ReceiveAll();
        network.SendUpdates();
        Answer(connection);
        network.ReceiveAll();
    }

    /// <summary>Reads what the server sent so far and answers its Challenge.</summary>
    public static void Answer(IConnection connection)
    {
        var sink = new ArrayBufferWriter<byte>();
        ulong? value = null;
        while (connection.TryReceive(sink))
        {
            var reader = new NetReader(sink.WrittenSpan);
            while (MessageFrame.TryRead(ref reader, out var type, out var data))
            {
                if (type == MessageType.Challenge) { value = Challenge.Read(data).Value; }
            }

            sink.Clear();
        }

        Assert.True(value.HasValue, "the server sent no Challenge");
        var answer = new NetWriter(16);
        new ChallengeAnswer(value.Value).Write(ref answer);
        Assert.True(connection.TrySend(answer.Written.ToArray()));
    }
}
