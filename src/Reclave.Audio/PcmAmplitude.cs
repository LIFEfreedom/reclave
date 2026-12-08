using System.Buffers.Binary;

namespace Reclave.Audio;

/// <summary>Исходное среднее десяти пиков PCM; Р15 исправляет указатель и фиксацию полного окна.</summary>
public sealed class PcmAmplitude
{
    private readonly float[] _windows = new float[10];
    private readonly int _window;
    private int _remaining;
    private int _index;
    private int _peak;
    private float _sum;

    public PcmAmplitude(float effectiveRate)
    {
        if (!float.IsFinite(effectiveRate) || effectiveRate <= 0 || effectiveRate > 1_000_000) { throw new ArgumentOutOfRangeException(nameof(effectiveRate)); }
        _remaining = _window = Math.Max(1, (int)(effectiveRate * 0.01f));
    }

    public float Value => _sum / 10;

    public void Feed(ReadOnlySpan<byte> pcm)
    {
        if (pcm.Length % 2 != 0) { throw new ArgumentException("PCM16: неполный сэмпл.", nameof(pcm)); }
        for (var offset = 0; offset < pcm.Length; offset += 2)
        {
            _peak = Math.Max(_peak, BinaryPrimitives.ReadInt16LittleEndian(pcm[offset..]));
            if (--_remaining != 0) { continue; }
            var value = _peak / 32767f;
            _sum += value - _windows[_index];
            _windows[_index] = value;
            _index = (_index + 1) % _windows.Length;
            _remaining = _window;
            _peak = 0;
        }
    }
}
