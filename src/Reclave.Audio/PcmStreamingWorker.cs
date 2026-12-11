using System.Collections.Concurrent;
using Reclave.Formats.Sounds;

namespace Reclave.Audio;

/// <summary>Один поток читает Vorbis; очереди PCM ограничены тремя порциями на голос.</summary>
internal sealed class PcmStreamingWorker : IDisposable
{
    private readonly ConcurrentQueue<PcmStream> _requests = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private bool _closing;

    public PcmStreamingWorker()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Reclave Audio" };
        _thread.Start();
    }

    public PcmStream Open(string path, WaveInfo wave, int stretch, bool loop)
    {
        var stream = new PcmStream(path, wave, stretch, loop);
        _requests.Enqueue(stream);
        _wake.Set();
        return stream;
    }

    public void Dispose()
    {
        Volatile.Write(ref _closing, true);
        _wake.Set();
        // Фоновый поток, застрявший в чтении диска, кончится вместе с процессом; исключение здесь
        // прервало бы закрытие игры. Событие остаётся ему: оно ещё понадобится.
        if (_thread.Join(5000)) { _wake.Dispose(); }
    }

    private void Run()
    {
        var active = new List<PcmStream>();
        try
        {
            while (!Volatile.Read(ref _closing))
            {
                while (_requests.TryDequeue(out var request)) { active.Add(request); }
                for (var i = active.Count - 1; i >= 0; i--)
                {
                    var stream = active[i];
                    if (stream.Cancelled || stream.Completed)
                    {
                        stream.CloseReader();
                        active.RemoveAt(i);
                        continue;
                    }
                    if (stream.Ready.Count < 3)
                {
                    try { stream.Decode(); }
                    catch (Exception error) { stream.Fail(error); }
                }
                }
                _wake.WaitOne(2);
            }
        }
        finally
        {
            foreach (var stream in active) { stream.CloseReader(); }
            while (_requests.TryDequeue(out var request)) { request.CloseReader(); }
        }
    }
}

/// <summary>MonoGame не вызывается из декодера; готовые порции получает главный поток.</summary>
internal sealed class PcmStream(string path, WaveInfo wave, int stretch, bool loop)
{
    // VorbisEnd, not VorbisReader: a broken end granule held NVorbis in an endless loop.
    private VorbisEnd? _reader;
    private WaveSlice? _slice;
    private float[]? _samples;
    private float[]? _carry;
    private bool _cancelled;
    private bool _completed;
    private string? _error;
    private int _loops;

    public ConcurrentQueue<byte[]> Ready { get; } = new();
    public bool Cancelled => Volatile.Read(ref _cancelled);
    public bool Completed => Volatile.Read(ref _completed);
    public string? Error => Volatile.Read(ref _error);
    public int Loops => Volatile.Read(ref _loops);
    public void Cancel() => Volatile.Write(ref _cancelled, true);

    public void Decode()
    {
        try
        {
            if (_reader is null)
            {
                _slice = new WaveSlice(path, wave.Offset + WaveInfo.StreamOffset, wave.Size - WaveInfo.StreamOffset);
                _reader = new VorbisEnd(_slice, false);
                if (_reader.Channels != wave.Channels || _reader.SampleRate != wave.SampleRate)
                { throw new InvalidDataException("Audio: формат Vorbis отличается от XWC."); }
                _samples = new float[(Math.Max(1, wave.SampleRate / (10 * stretch)) + 1) * wave.Channels];
            }

            var channels = _reader.Channels;
            var samples = _samples!;
            var count = _carry is null ? 0 : channels;
            _carry?.CopyTo(samples, 0);
            var ended = false;
            var restarted = false;
            while (count < samples.Length)
            {
                var read = _reader.ReadSamples(samples, count, samples.Length - count);
                if (read > 0) { count += read; restarted = false; continue; }
                if (!loop) { ended = true; break; }
                if (restarted) { throw new InvalidDataException("Audio: пустая петля Vorbis."); }
                // NVorbis seek к нулю меняет хвост Dark_04_B на 448 кадров. Новый декодер
                // на том же открытом срезе повторяет весь фактически прочитанный цикл.
                _reader.Dispose();
                _slice!.Position = 0;
                _reader = new VorbisEnd(_slice, false);
                Interlocked.Increment(ref _loops);
                restarted = true;
            }

            if (count % channels != 0) { throw new InvalidDataException("Audio: неполный кадр Vorbis."); }
            var frames = (count / channels) - (ended ? 0 : 1);
            if (frames > 0)
            {
                var pcm = new byte[frames * stretch * channels * 2];
                for (var frame = 0; frame < frames * stretch; frame++)
                {
                    var first = frame / stretch;
                    var next = Math.Min(first + 1, (count / channels) - 1);
                    var weight = (float)(frame % stretch) / stretch;
                    for (var channel = 0; channel < channels; channel++)
                    {
                        var sample = (samples[(first * channels) + channel] * (1 - weight)) + (samples[(next * channels) + channel] * weight);
                        var value = (short)Math.Clamp(sample * 32767f, short.MinValue, short.MaxValue);
                        var offset = ((frame * channels) + channel) * 2;
                        pcm[offset] = (byte)value;
                        pcm[offset + 1] = (byte)(value >> 8);
                    }
                }
                Ready.Enqueue(pcm);
            }

            if (ended) { Volatile.Write(ref _completed, true); }
            else
            {
                _carry ??= new float[channels];
                samples.AsSpan(count - channels, channels).CopyTo(_carry);
            }
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            Fail(error);
        }
    }

    /// <summary>Неожиданная ошибка декодера: голос молчит, а поток звука живёт дальше.
    /// В журнале волна и её контейнер, без повторного префикса «Audio: » из текста ошибки.</summary>
    internal void Fail(Exception error)
    {
        var message = error.Message;
        if (message.StartsWith("Audio: ", StringComparison.Ordinal)) { message = message["Audio: ".Length..]; }
        Volatile.Write(ref _error, $"{wave.Name} в {Path.GetFileName(path)}: {message}");
        Volatile.Write(ref _completed, true);
    }

    public void CloseReader()
    {
        _reader?.Dispose();
        _slice?.Dispose();
        _reader = null;
        _slice = null;
    }
}

/// <summary>Seek Vorbis ограничен одной записью XWC; соседние волны недоступны.</summary>
internal sealed class WaveSlice : Stream
{
    private readonly FileStream _file;
    private readonly long _start;
    private readonly long _length;
    private long _position;

    public WaveSlice(string path, long start, long length)
    {
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (start < 0 || length < 0 || start > _file.Length || length > _file.Length - start)
        { _file.Dispose(); throw new InvalidDataException("Audio: границы записи XWC."); }
        _start = start;
        _length = length;
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _length;
    public override long Position { get => _position; set => Seek(value, SeekOrigin.Begin); }
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override int Read(Span<byte> buffer)
    {
        _file.Position = _start + _position;
        var read = _file.Read(buffer[..(int)Math.Min(buffer.Length, _length - _position)]);
        _position += read;
        return read;
    }
    public override long Seek(long offset, SeekOrigin origin)
    {
        var at = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _position + offset, SeekOrigin.End => _length + offset, _ => throw new ArgumentOutOfRangeException(nameof(origin)) };
        if (at < 0 || at > _length) { throw new IOException("Audio: seek вне записи XWC."); }
        return _position = at;
    }
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (disposing) { _file.Dispose(); } base.Dispose(disposing); }
}
