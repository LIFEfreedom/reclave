using Reclave.Transport.LiteNetLib;
using Xunit;
using Xunit.Abstractions;

namespace Reclave.Engine.Tests;

/// <summary>
/// The walk of <see cref="RemoteStepsTests"/> over real UDP — LiteNetLib clients through the lossy
/// relay of #1 — in real time (archive #21): LiteNetLib resends what the relay lost, so the line
/// brings the walker's records in bunches now and then. Real time on a shared machine varies from run
/// to run, so the bound is loose; the numbers it prints are the measurement.
/// </summary>
[Collection(UdpCollection.Name)]
public sealed class RemoteStepsUdpTests(ITestOutputHelper output)
{
    [Fact]
    public void ThroughALossyRelayTheHoldMovesTheRemoteCharacterAFrameATick()
    {
        var relay = new RelayProfile(0.01, Late: 0.02, Twice: 0.01);
        foreach (var holds in (bool[])[false, true])
        {
            using var walk = RemoteWalk.OverUdp(relay, address => new LiteNetLibConnector(address), seed: 1);
            var trial = RemoteStepsTests.Walk(walk, look: false, holds, 8);
            output.WriteLine($"UDP 1 % {(holds ? "Б" : "А")}: {Trial.Summary([trial])}; relay {walk.RelayStats}");
            Assert.True(trial.Gauge.Frames > 300 && trial.Frames.Sum() > 100, Trial.Summary([trial]));
            if (holds)
            {
                Assert.True(trial.Share(0) <= 0.15, Trial.Summary([trial]));
                Assert.InRange(trial.MostKept, 0, 1);
            }
        }
    }
}
