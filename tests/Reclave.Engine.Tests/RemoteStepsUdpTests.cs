using Reclave.Transport.LiteNetLib;
using Xunit;
using Xunit.Abstractions;

namespace Reclave.Engine.Tests;

/// <summary>
/// The walk of <see cref="RemoteStepsTests"/> over real UDP — LiteNetLib clients through the lossy
/// relay of #1 — in real time (archive #21): LiteNetLib resends what the relay lost, so the line
/// brings the walker's records in bunches now and then. Real time on a shared machine varies from run
/// to run, so the bounds are loose; the numbers it prints are the measurement. A runner that stalls for
/// a third of a second brings six frames at once, whatever the server does, so this asks how often a
/// tick leaves more than one frame, not how many the worst one left (ReviewV11 T11-1);
/// <see cref="RemoteStepsTests"/> pins the worst tick over the same walk by a clock of its own.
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
            output.WriteLine($"UDP 1 % {(holds ? "Б" : "А")}: {Trial.Summary([trial])}; kept {trial.MostKept} at most, over one in {trial.PiledShare * 100:0.0} % of the ticks; relay {walk.RelayStats}");
            Assert.True(trial.Gauge.Frames > 300 && trial.Frames.Sum() > 100, Trial.Summary([trial]));
            if (holds)
            {
                Assert.True(trial.Share(0) <= 0.15, Trial.Summary([trial]));
                Assert.True(trial.PiledShare <= 0.1, $"{trial.Piled} of {trial.Ticks} ticks left more than one frame; {Trial.Summary([trial])}");
            }
        }
    }
}
