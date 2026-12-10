namespace Reclave.Engine.Client;

/// <summary>
/// The clock of a client over a network (docs/architecture.md, Р10; the original's slot 229,
/// GameWorld.dll 100CB2E0, and the frame's fraction, 100D1001): updates wait in the session's queue
/// (four at most) and go one a step as the client's time reaches them — a step of 0.05 s of game
/// time for every tick an update covers, 0.052 after the queue ran dry, 0.048 while it holds more
/// than the link needs. The frame shows the time since the last applied update as a fraction of a
/// tick, kept within −100…500 s as the original does. The original kept the queue as short as it
/// could; the remake keeps as many waiting as the jitter of the arrivals asks — one on a steady
/// link, up to four on a shaky one.
/// </summary>
public sealed class NetworkClock : IClientClock
{
    private const double Tick = TickTime.Seconds;
    private const double Slower = 0.052;
    private const double Faster = 0.048;

    private double _base = double.NaN;
    private double _step = Tick;
    private int _waiting;
    private double _lastArrival = double.NaN;
    private double _jitter;
    private bool _dry;

    /// <summary>The host's time, seconds; set every frame before the session reads.</summary>
    public double Now { get; set; }

    /// <summary>TIMESCALE: game time runs by it.</summary>
    public float TimeScale { get; set; } = 1;

    /// <summary>How many updates should wait for the jitter measured: 1 to 4.</summary>
    public int TargetDepth { get; private set; } = 1;

    /// <summary>
    /// The jitter of the arrivals, seconds: a running mean (1/16, as RFC 3550's interarrival jitter)
    /// of how far an interval is from the ticks the update covers (UPDATEDIVIDE, or a link that held
    /// ticks back). Arrivals late by up to <c>w</c> give about <c>w</c>/3.
    /// </summary>
    public double Jitter => _jitter;

    /// <summary>Times the queue ran dry when an update was due (once for a dry spell).</summary>
    public int Starved { get; private set; }

    /// <summary>
    /// Ticks past the tick before the last applied update the frame shows: 0 → 1 over an update of
    /// one tick, 1 − k → 1 over one of k ticks (the client's interpolation takes that span); 1 while
    /// the queue is dry.
    /// </summary>
    public float Fraction => double.IsNaN(_base) ? 0 : (float)(Math.Clamp((Now - _base) * TimeScale, -100, 500) / Tick);

    /// <summary>
    /// A new world: its first update goes at once, and the time it took to load is no arrival's
    /// interval (the original's clock starts on entering the game, GameWorld.dll 100CAF22). The
    /// jitter measured stays: it is the link's.
    /// </summary>
    public void Restart()
    {
        _base = double.NaN;
        _lastArrival = double.NaN;
        _step = Tick;
        _dry = false;
    }

    public int UpdatesToApply(IReadOnlyList<int> queued)
    {
        Arrivals(queued);
        if (queued.Count == 0 && double.IsNaN(_base))
        {
            return 0;
        }

        // The first update goes at once.
        if (double.IsNaN(_base))
        {
            _base = Now - (Tick / TimeScale);
        }

        var apply = 0;
        while (apply < queued.Count && (Now - _base) * TimeScale >= Tick)
        {
            _base += Math.Max(1, queued[apply]) * _step / TimeScale;
            apply++;
            _dry = false;
        }

        var left = queued.Count - apply;
        if (left == 0 && (Now - _base) * TimeScale >= Tick)
        {
            // Dry before its time: wait a little longer from now on.
            Starved += _dry ? 0 : 1;
            _dry = true;
            _step = Slower;
            _base = Now - (Tick / TimeScale);
        }
        else
        {
            _step = left > TargetDepth ? Faster : Tick;
        }

        _waiting = left;
        return apply;
    }

    // Updates that came since the last call: how far each interval is from the ticks its update covers.
    private void Arrivals(IReadOnlyList<int> queued)
    {
        var arrived = queued.Count - _waiting;
        for (var i = 0; i < arrived; i++)
        {
            // An update of no ticks comes from a standing server, when a player did something: its
            // interval says nothing of the link.
            var ticks = queued[queued.Count - arrived + i];
            if (!double.IsNaN(_lastArrival) && ticks > 0)
            {
                var interval = i == 0 ? Now - _lastArrival : 0;
                _jitter += (Math.Abs((interval * TimeScale) - (ticks * Tick)) - _jitter) / 16;
            }

            _lastArrival = Now;
        }

        // One more waiting for every tick the arrivals may come late (about three jitters).
        TargetDepth = Math.Clamp(1 + (int)Math.Ceiling((3 * _jitter / Tick) - 0.5), 1, 4);
    }
}
