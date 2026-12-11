namespace Reclave.Engine.Server;

/// <summary>
/// How many messages of a kind a client may still send: <paramref name="burst"/> at once, and one more
/// every <paramref name="ticks"/> ticks. The ticks stop with the world and the time does not, so the
/// larger of the two counts (ReviewV12 E12-1). They count from the message that broke into a full credit,
/// not from the server's start.
/// </summary>
public sealed class MessageCredit(int burst, int ticks)
{
    private int _spent;
    private int _tick;
    private TimeSpan _at;
    private bool _refused;

    /// <summary>
    /// Takes one message; false past the credit, with <paramref name="first"/> for the first one
    /// refused since the credit last let one through.
    /// </summary>
    public bool Spend(int tick, TimeSpan now, out bool first)
    {
        var passed = (int)Math.Clamp((now - _at).TotalSeconds * TickTime.PerSecond, tick - _tick, int.MaxValue);
        if (passed >= ticks)
        {
            _spent = Math.Max(0, _spent - (passed / ticks));
            var rest = passed % ticks;
            _tick = tick - rest;
            _at = now - TimeSpan.FromSeconds(rest * (double)TickTime.Seconds);
        }

        if (_spent == 0) { _tick = tick; _at = now; }
        first = _spent == burst && !_refused;
        _refused = _spent == burst;
        if (_refused) { return false; }
        _spent++;
        return true;
    }
}
