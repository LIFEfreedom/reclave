using System.Numerics;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class DebrisSeedTests
{
    [Fact]
    public void BurstSeedIsStableAcrossProcesses()
    {
        // ReviewV4 No.240 (D4-3): System.HashCode is seeded randomly per process, so the host and
        // the guest - and two --screenshot runs - scattered differently. The FNV-1a value below is
        // pinned: any process computing BurstSeed(100, (1, 2, 3)) must get exactly this.
        Assert.Equal(-1930568399, ClientDebrisClient.BurstSeed(100, new Vector3(1, 2, 3)));
    }

    [Fact]
    public void BurstSeedVariesWithTickAndPosition()
    {
        var seed = ClientDebrisClient.BurstSeed(100, new Vector3(1, 2, 3));
        Assert.NotEqual(seed, ClientDebrisClient.BurstSeed(101, new Vector3(1, 2, 3)));
        Assert.NotEqual(seed, ClientDebrisClient.BurstSeed(100, new Vector3(1, 2, 4)));
        Assert.NotEqual(seed, ClientDebrisClient.BurstSeed(100, new Vector3(2, 2, 3)));
        Assert.NotEqual(seed, ClientDebrisClient.BurstSeed(100, new Vector3(1, 3, 3)));
    }
}
