namespace Reclave.Audio;

/// <summary>PCM следует часам видео; во время отсутствия выхода отбрасывается только прошлое.</summary>
public sealed class VideoPcmTimeline
{
    private readonly int _rate, _frameBytes;
    private readonly double _start;
    private long _frames;
    public double Seconds => _start + (double)_frames / _rate;

    public VideoPcmTimeline(int sampleRate, int channels, double startSeconds = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        if (channels is not (1 or 2)) { throw new ArgumentOutOfRangeException(nameof(channels)); }
        if (!double.IsFinite(startSeconds) || startSeconds < 0) { throw new ArgumentOutOfRangeException(nameof(startSeconds)); }
        _rate = sampleRate; _frameBytes = channels * 2; _start = startSeconds;
    }

    public double EndSeconds(int bytes) => Seconds + (double)Frames(bytes) / _rate;
    public void Advance(int bytes) => _frames = checked(_frames + Frames(bytes));

    public int Offset(double seconds, int bytes)
    {
        if (!double.IsFinite(seconds)) { throw new ArgumentOutOfRangeException(nameof(seconds)); }
        return (int)Math.Clamp(Math.Floor((seconds - Seconds) * _rate), 0, Frames(bytes)) * _frameBytes;
    }

    private int Frames(int bytes)
    {
        if (bytes < 0 || bytes % _frameBytes != 0) { throw new ArgumentOutOfRangeException(nameof(bytes)); }
        return bytes / _frameBytes;
    }
}
