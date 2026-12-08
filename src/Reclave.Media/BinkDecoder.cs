using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Reclave.Formats.Videos;

namespace Reclave.Media;

public readonly record struct DecodedVideoChunk(byte[] Bytes, int Count);

/// <summary>FFmpeg читает локальный Bink; ограниченные очереди RGBA/PCM не зависят от графического устройства.</summary>
public sealed class BinkDecoder : IDisposable
{
    private readonly DecodePipe _video;
    private readonly DecodePipe? _audio;
    public BinkInfo Info { get; }
    public BinkAudioTrack? AudioTrack { get; }

    /// <summary>ReviewV6 #287 (#258 rest): ffmpeg resamples to what the player can
    /// play instead of the track going silent - the rate is clamped into
    /// 8000-48000 and the channels downmixed to at most stereo.</summary>
    public static (int Rate, int Channels) PlaybackFormat(BinkAudioTrack track) =>
        (Math.Clamp(track.SampleRate, 8000, 48000), Math.Clamp(track.Channels, 1, 2));

    public (int Rate, int Channels) AudioFormat => AudioTrack is { } track ? PlaybackFormat(track) : (0, 0);
    public double StartSeconds { get; }
    public int VideoQueued => _video.Queued;
    public int AudioQueued => _audio?.Queued ?? 0;
    public bool VideoFinished => _video.Finished;
    public bool AudioFinished => _audio?.Finished ?? true;
    public string? Error => _video.Error ?? _audio?.Error;
    public IReadOnlyList<int> ProcessIds => _audio is null ? [_video.ProcessId] : [_video.ProcessId, _audio.ProcessId];

    public BinkDecoder(string ffmpeg, string path, uint audioId = 1, bool sound = true, bool loop = false, double startSeconds = 0)
    {
        path = Path.GetFullPath(path);
        Info = BinkInfo.Load(path);
        if (!double.IsFinite(startSeconds) || startSeconds < 0 || loop && startSeconds != 0)
        { throw new ArgumentOutOfRangeException(nameof(startSeconds)); }
        StartSeconds = Math.Floor(Math.Min(startSeconds, (Info.Frames - 1) / Info.FrameRate) * Info.FrameRate) / Info.FrameRate;
        AudioTrack = sound ? Info.SelectAudio(audioId) : null;
        List<string> input = ["-hide_banner", "-loglevel", "error", "-nostdin", "-threads", "1"];
        if (loop) { input.AddRange(["-stream_loop", "-1"]); }
        input.AddRange(["-i", path]);
        if (StartSeconds > 0) { input.AddRange(["-ss", StartSeconds.ToString("R", CultureInfo.InvariantCulture)]); }
        _video = new DecodePipe(ffmpeg, [.. input, "-map", "0:v:0", "-an", "-pix_fmt", "rgba", "-fps_mode", "passthrough", "-f", "rawvideo", "pipe:1"], Info.FrameBytes, pooled: true, alignment: Info.FrameBytes);
        try
        {
            if (AudioTrack is { } track)
            {
                var format = PlaybackFormat(track);
                _audio = new DecodePipe(ffmpeg, AudioArguments(input, track), Math.Max(1, format.Rate / 10) * format.Channels * 2, pooled: false, alignment: format.Channels * 2);
            }
        }
        catch { _video.Dispose(); throw; }
    }

    // The ffmpeg argument tail for one audio track: the resample rate and the
    // channel count are the clamped PlaybackFormat values, never the track's own
    // (ReviewV6 #287, #258 rest - a raw -ar passed the playable range by).
    internal static string[] AudioArguments(List<string> input, BinkAudioTrack track)
    {
        var format = PlaybackFormat(track);
        return [.. input, "-map", "0:" + track.StreamIndex.ToString(CultureInfo.InvariantCulture), "-vn", "-sn", "-dn",
            "-acodec", "pcm_s16le", "-ar", format.Rate.ToString(CultureInfo.InvariantCulture), "-ac", format.Channels.ToString(CultureInfo.InvariantCulture), "-f", "s16le", "pipe:1"];
    }

    public bool TakeVideo(out DecodedVideoChunk chunk) => _video.Take(out chunk);
    public bool TakeAudio(out DecodedVideoChunk chunk) { chunk = default; return _audio?.Take(out chunk) == true; }
    public static void ReturnVideo(in DecodedVideoChunk chunk) => ArrayPool<byte>.Shared.Return(chunk.Bytes);
    public void Dispose() { _video.Dispose(); _audio?.Dispose(); }

    private sealed class DecodePipe : IDisposable
    {
        private readonly BlockingCollection<DecodedVideoChunk> _queue = new(3);
        private readonly CancellationTokenSource _cancel = new();
        private readonly Process _process;
        private readonly Task _worker;
        private readonly bool _pooled;
        private string? _error;
        private bool _disposed;
        private int _stopRequested;
        public int Queued => _queue.Count;
        public bool Finished => _queue.IsCompleted;
        public string? Error => Volatile.Read(ref _error);
        public int ProcessId => _process.Id;

        public DecodePipe(string ffmpeg, string[] arguments, int bytes, bool pooled, int alignment)
        {
            _pooled = pooled;
            var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in arguments) { start.ArgumentList.Add(argument); }
            try { _process = Process.Start(start) ?? throw new IOException("Не удалось запустить декодер видео."); }
            catch { _queue.Dispose(); _cancel.Dispose(); throw; }
            _worker = Task.Run(() => Decode(bytes, alignment));
        }

        public bool Take(out DecodedVideoChunk chunk) => _queue.TryTake(out chunk);

        private void Decode(int bytes, int alignment)
        {
            var errors = DrainErrors(_process.StandardError);
            byte[]? buffer = null;
            try
            {
                var stream = _process.StandardOutput.BaseStream;
                while (!_cancel.IsCancellationRequested)
                {
                    buffer = _pooled ? ArrayPool<byte>.Shared.Rent(bytes) : new byte[bytes];
                    var count = 0;
                    while (count < bytes)
                    {
                        var read = stream.Read(buffer, count, bytes - count);
                        if (read == 0) { break; }
                        count += read;
                    }
                    if (count == 0) { break; }
                    if (count % alignment != 0) { throw new InvalidDataException("Декодер выдал неполный кадр."); }
                    _queue.Add(new DecodedVideoChunk(buffer, count), _cancel.Token);
                    buffer = null;
                    if (count < bytes) { break; }
                }
                _process.WaitForExit();
                var text = errors.GetAwaiter().GetResult();
                if (_process.ExitCode != 0 && !_cancel.IsCancellationRequested)
                { _error = "FFmpeg (" + _process.ExitCode.ToString(CultureInfo.InvariantCulture) + "): " + text; }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
            {
                if (!_cancel.IsCancellationRequested) { _error = e.Message; }
                StopProcess(); _process.WaitForExit(); errors.GetAwaiter().GetResult();
            }
            finally
            {
                if (_pooled && buffer is not null) { ArrayPool<byte>.Shared.Return(buffer); }
                _queue.CompleteAdding();
            }
        }

        private void StopProcess()
        {
            // Dispose и отменённый worker могут прийти сюда одновременно.
            if (Interlocked.Exchange(ref _stopRequested, 1) != 0) { return; }
            // Этот FFmpeg декодирует локальный Bink сам, без дочерних процессов.
            // KillTree давал AggregateException при закрытии этих потоков на Windows.
            try { if (!_process.HasExited) { _process.Kill(); } }
            catch (InvalidOperationException) { } // Между проверкой и Kill процесс мог завершиться сам.
        }

        private static async Task<string> DrainErrors(StreamReader reader)
        {
            var result = new StringBuilder(); var chars = new char[1024];
            while (await reader.ReadAsync(chars).ConfigureAwait(false) is var count and > 0)
            { if (result.Length < 8192) { result.Append(chars, 0, Math.Min(count, 8192 - result.Length)); } }
            return result.ToString();
        }

        public void Dispose()
        {
            if (_disposed) { return; }
            _disposed = true; _cancel.Cancel();
            StopProcess();
            // После Kill чтение stdout разблокируется; GPU/звук здесь не используются.
            _worker.GetAwaiter().GetResult();
            while (_queue.TryTake(out var chunk)) { if (_pooled) { ArrayPool<byte>.Shared.Return(chunk.Bytes); } }
            _process.Dispose(); _queue.Dispose(); _cancel.Dispose();
        }
    }
}
