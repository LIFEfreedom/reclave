namespace Reclave.Engine.Server;

/// <summary>
/// Real time into ticks (docs/architecture.md, Р10; the exe's loop, exe:435F75): 0.05 s of game time
/// a tick; a gap of more than a second between frames is one tick and the rest is dropped; while
/// the server is paused nothing piles up. The rest is the fraction of a tick the local client draws
/// at (the original's message 0x1E). Both hosts count with it - the game's window (Desktop) and the
/// dedicated server without one (#25) - so a server ticks the same under either.
/// </summary>
public sealed class HostClock
{
    /// <summary>Seconds of a gap past which the rest of it is dropped.</summary>
    public const double MaxGap = 1;

    private double _accumulated;

    /// <summary>The part of a tick the time has run past the last tick, 0 to below 1.</summary>
    public float Fraction => (float)(_accumulated / TickTime.Seconds);

    /// <summary>Seconds left until the next tick is due; 0 when one already is.</summary>
    public double UntilNextTick => Math.Max(0, TickTime.Seconds - _accumulated);

    /// <summary>Whether a frame of <paramref name="seconds"/> loses time: the input's clock then starts again.</summary>
    public static bool Drops(double seconds) => seconds > MaxGap;

    /// <summary>Ticks due after <paramref name="seconds"/> more of real time; none, and nothing kept, while paused.</summary>
    public int Advance(double seconds, bool paused)
    {
        if (paused)
        {
            _accumulated = 0;
            return 0;
        }

        if (Drops(seconds))
        {
            _accumulated = 0;
            return 1;
        }

        _accumulated += seconds;
        var ticks = (int)(_accumulated / TickTime.Seconds);
        _accumulated -= ticks * (double)TickTime.Seconds;
        return ticks;
    }
}
