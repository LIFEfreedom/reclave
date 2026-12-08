namespace Reclave.Audio;

/// <summary>Амплитуда проигранного PCM: очередь устройства задаёт границы, часы — позицию внутри буфера.</summary>
public sealed class PcmPlaybackAmplitude
{
    private readonly Queue<byte[]> _buffers = [];
    private readonly PcmAmplitude _amplitude;
    private readonly double _samplesPerSecond;
    private int _offset;
    private double _seconds;

    public PcmPlaybackAmplitude(float effectiveRate, int channels)
    {
        if (channels is not (1 or 2)) { throw new ArgumentOutOfRangeException(nameof(channels)); }
        _amplitude = new PcmAmplitude(effectiveRate);
        _samplesPerSecond = effectiveRate * channels;
    }

    public float Value => _buffers.Count == 0 ? 0 : _amplitude.Value;

    public void Enqueue(byte[] pcm) => _buffers.Enqueue(pcm);

    public void Advance(int pendingBuffers, bool playing, double elapsedSeconds)
    {
        var completed = false;
        while (_buffers.Count > pendingBuffers)
        {
            var pcm = _buffers.Dequeue();
            _amplitude.Feed(pcm.AsSpan(_offset));
            _offset = 0;
            _seconds = 0;
            completed = true;
        }

        // ponytail: штатный MonoGame не отдаёт sample offset. Переякориваем часы по завершённому
        // буферу; погрешность внутри текущего буфера ограничена интервалом Dispatcher.
        if (completed || !playing || !_buffers.TryPeek(out var current)) { return; }
        _seconds += elapsedSeconds;
        var offset = (int)Math.Min(current.Length / 2, _seconds * _samplesPerSecond) * 2;
        _amplitude.Feed(current.AsSpan(_offset, offset - _offset));
        _offset = offset;
    }
}
