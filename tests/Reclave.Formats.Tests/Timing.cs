namespace Reclave.Formats.Tests;

/// <summary>
/// Time measured against other work on the same runner rather than a fixed bound: a slow or busy
/// runner slows both alike, while work that grows faster than its input still stands far apart.
/// </summary>
internal static class Timing
{
    /// <summary>The fastest of <paramref name="runs"/> runs, so one stall of the runner does not count.</summary>
    public static TimeSpan Best(Action work, int runs = 3)
    {
        var best = TimeSpan.MaxValue;
        for (var run = 0; run < runs; run++)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            work();
            best = clock.Elapsed < best ? clock.Elapsed : best;
        }

        return best;
    }

    /// <summary>Within three times the floor and 100 ms of slack, the bound SurfaceTextTests holds F9-5 to.</summary>
    public static void AssertNear(TimeSpan elapsed, TimeSpan floor, string what) =>
        Xunit.Assert.True(elapsed < (floor * 3) + TimeSpan.FromMilliseconds(100), $"took {elapsed}, {what} {floor}");
}
