using Reclave.Engine;
using Reclave.Engine.Server;
using System.Numerics;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Protocol;
using Reclave.Diagnostics;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class NetworkMatrixTests
{
    [Fact]
    public void ButterflyFlightKeepsTheReplicatedAnchorAndCore()
    {
        using var harness = new Harness(1);
        harness.Load(); harness.Frame();
        var index = harness.World.Create(TestWorld.Node("butterfly", ("CLASSNAME", "model_butterfly"), ("ORIGIN", "0,0,100")));
        for (var tick = 0; tick < 8; tick++) { harness.Frame(); }
        var copy = harness.Clients[0].World[index]!;
        Assert.IsType<ButterflyClient>(copy.Class);
        Assert.Equal(harness.World[index]!.Core, copy.Core);
        Assert.Equal(harness.World.WorldMatrix(index), copy.CoreMatrix);
        Assert.NotEqual(copy.CoreMatrix.Translation, copy.WorldMatrix.Translation);
    }

    [Fact]
    public void ClassMessagesCreateRenderAndExpireLocalObjectsWhileReplicatedDigestsMatch()
    {
        using var harness = new Harness(2);
        var written = new Dictionary<(int Client, int World, int Update), ulong>();
        harness.Network.UpdateWritten = record => written[(record.Client, record.World, record.Update)] = record.Digest;
        var checkedUpdates = 0;
        foreach (var session in harness.Clients)
        {
            session.World.UpdateApplied = record =>
            {
                Assert.Equal(written[(session.ClientId, record.World, record.Update)], record.Digest);
                Assert.Null(EffectsCheck.Check(session.World));
                if (EffectsCheck.Active(session.World)) { checkedUpdates++; }
            };
        }
        harness.Load(); harness.Frame();
        var effects = new EffectsCheck(harness.World);
        for (var tick = 0; tick < EffectsCheck.RequiredTicks; tick++) { effects.Step(); harness.Frame(); }
        Assert.InRange(checkedUpdates, 2 * (EffectsCheck.RequiredTicks - 10), 2 * EffectsCheck.RequiredTicks);
    }

    [Fact]
    public void WallmarkConsumptionPreservesEveryReplicatedDigestAndProjectsOncePerSignal()
    {
        using var harness = new Harness(1);
        var client = harness.Clients[0].World;
        var written = new Dictionary<(int World, int Update), ulong>();
        var checkedUpdates = 0;
        harness.Network.UpdateWritten = record => written[(record.World, record.Update)] = record.Digest;
        client.UpdateApplied = record =>
        {
            Assert.Equal(written[(record.World, record.Update)], record.Digest);
            checkedUpdates++;
        };
        harness.Load(); harness.Frame();
        var index = harness.World.Create(TestWorld.Node("mark", ("CLASSNAME", "Wallmark"),
            ("WMSURFACE", "test"), ("WMSIZE", "8"), ("WAITSPAWN", "1")));
        harness.World.Send(index, new ObjectMessage(ObjectMessages.Impulse));
        for (var tick = 0; tick < 4; tick++) { harness.Frame(); }
        Assert.Single(client.Wallmarks);
        Assert.Equal(harness.World[index]!.Core, client[index]!.Core);
        Assert.NotEqual(0, client[index]!.Core.Anim1 & WallmarkWords.Project);
        // Новая граница 0 → 1 должна разрешить следующую проекцию.
        harness.World[index]!.Core.Anim1 &= unchecked((short)~WallmarkWords.Project);
        harness.Frame();
        Assert.Equal(0, client[index]!.Core.Anim1 & WallmarkWords.Project);
        harness.World.Send(index, new ObjectMessage(ObjectMessages.Impulse));
        for (var tick = 0; tick < 3; tick++) { harness.Frame(); }
        Assert.Equal(2, client.Wallmarks.Count);
        Assert.True(checkedUpdates >= 7);
    }
}
