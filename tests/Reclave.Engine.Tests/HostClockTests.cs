using Reclave.Engine.Server;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The hosts' tick clock (Р10, #25): 0.05 s a tick, the rest kept as the fraction; a gap over a second
/// is one tick and the rest is dropped; a pause keeps nothing. Desktop and the dedicated server share
/// it, so these hold for both.
/// </summary>
public class HostClockTests
{
    [Fact]
    public void TimeBecomesTicksAndTheRestIsTheFraction()
    {
        var clock = new HostClock();
        Assert.Equal(0, clock.Advance(0.03, paused: false));
        Assert.Equal(0.6f, clock.Fraction, 3);
        Assert.Equal(0.02, clock.UntilNextTick, 6);
        Assert.Equal(1, clock.Advance(0.03, paused: false));
        Assert.Equal(0.2f, clock.Fraction, 3);
        Assert.Equal(3, clock.Advance(0.15, paused: false));
        Assert.Equal(0.2f, clock.Fraction, 3);
    }

    [Fact]
    public void UpToASecondCountsAndALongerGapIsOneTick()
    {
        var clock = new HostClock();
        Assert.Equal(18, clock.Advance(0.92, paused: false));
        Assert.False(HostClock.Drops(HostClock.MaxGap));
        Assert.True(HostClock.Drops(1.01));
        Assert.Equal(0, clock.Advance(0.02, paused: false));
        Assert.Equal(1, clock.Advance(5, paused: false));
        Assert.Equal(0, clock.Fraction);
        Assert.Equal(TickTime.Seconds, clock.UntilNextTick, 6);
    }

    [Fact]
    public void APauseKeepsNothing()
    {
        var clock = new HostClock();
        Assert.Equal(0, clock.Advance(0.04, paused: false));
        Assert.Equal(0, clock.Advance(10, paused: true));
        Assert.Equal(0, clock.Fraction);
        Assert.Equal(0, clock.Advance(0.04, paused: false));
        Assert.Equal(1, clock.Advance(0.02, paused: false));
    }
}
