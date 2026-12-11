using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using Reclave.Media;
using Reclave.Rendering;
using Reclave.Game.Client;
using Reclave.Audio;

namespace Reclave.Desktop;

/// <summary>Устройство и текстура принадлежат потоку хоста; декодер наполняет только очереди байтов.</summary>
internal sealed class BinkPlayback : IDisposable
{
    private readonly BinkDecoder _decoder;
    private readonly Texture2D _texture;
    private DynamicSoundEffectInstance? _audio;
    private readonly AudioDevice? _audioDevice;
    private readonly bool _loop;
    private bool _started;
    private double _lastNow = -1;
    private long _frame = -1;
    private readonly VideoPcmTimeline? _audioTime;
    private DecodedVideoChunk? _pendingAudio;
    private bool _audioRejected;
    private long _audioRetryAfter;
    public Texture2D? FrameTexture => _frame >= 0 ? _texture : null;
    public double Seconds { get; private set; }
    public double FrameSeconds => _frame < 0 ? -1 : _decoder.StartSeconds + _frame / _decoder.Info.FrameRate;
    public int PendingAudioBuffers => _audio?.PendingBufferCount ?? 0;
    public string? Error => _decoder.Error;
    public bool Complete => !_loop && _started && Seconds >= _decoder.Info.Duration && _decoder.VideoFinished
        && _decoder.AudioFinished && (_audio?.PendingBufferCount ?? 0) == 0 && Error is null;

    public BinkPlayback(GraphicsDevice device, string ffmpeg, string path, uint audioId, bool sound, bool loop = false, double startSeconds = 0, AudioDevice? audioDevice = null)
    {
        _audioDevice = audioDevice;
        _loop = loop;
        _decoder = new BinkDecoder(ffmpeg, path, audioId, sound, loop, startSeconds);
        Seconds = _decoder.StartSeconds;
        if (_decoder.AudioTrack is { } track)
        { _audioTime = new VideoPcmTimeline(_decoder.AudioFormat.Rate, _decoder.AudioFormat.Channels, Seconds); }
        try
        {
            _texture = new Texture2D(device, _decoder.Info.Width, _decoder.Info.Height, false, SurfaceFormat.Color);
            TextureBindings.Invalidate(device);
            OpenAudio();
        }
        catch { _texture?.Dispose(); _decoder.Dispose(); throw; }
    }

    public void Update(double now, float volume, bool paused, double? sceneSeconds = null)
    {
        OpenAudio();
        var audible = _audioDevice?.Available ?? true;
        var elapsed = _lastNow < 0 ? 0 : Math.Max(0, now - _lastNow);
        _lastNow = now;
        if (_audio is { } voice) { voice.Volume = Math.Clamp(volume, 0, 1); }
        if (paused) { _audio?.Pause(); _audioDevice?.Capture(); return; }
        if (!_started)
        {
            if (_decoder.VideoQueued == 0 || (audible && _audio is not null && _decoder.AudioQueued < 2 && !_decoder.AudioFinished)) { return; }
            _started = true; elapsed = 0;
        }
        Seconds = sceneSeconds is { } position ? Math.Max(_decoder.StartSeconds, position) : Seconds + elapsed;
        var due = (long)Math.Floor((Seconds - _decoder.StartSeconds) * _decoder.Info.FrameRate);
        if (!_loop) { due = Math.Min(_decoder.Info.Frames - 1 - (long)Math.Round(_decoder.StartSeconds * _decoder.Info.FrameRate), due); }
        while (_frame < due && _decoder.TakeVideo(out var chunk))
        {
            try { _texture.SetData(chunk.Bytes, 0, chunk.Count); _frame++; }
            finally { BinkDecoder.ReturnVideo(chunk); }
        }
        // PCM будущих кадров остаётся в одной локальной и трёх bounded-порциях декодера.
        if ((!audible || _audioTime?.Seconds < Seconds - .3) && _audio is { } lost) { lost.Stop(); }
        while (_audioTime is { } time && (!audible || _audio is null || _audio.PendingBufferCount < 3))
        {
            if (_pendingAudio is null && _decoder.TakeAudio(out var next)) { _pendingAudio = next; }
            if (_pendingAudio is not { } pcm || time.Seconds >= Seconds + .3) { break; }
            if (!audible && time.EndSeconds(pcm.Count) > Seconds) { break; }
            var offset = time.Offset(Seconds, pcm.Count);
            if (audible && offset < pcm.Count) { _audio?.SubmitBuffer(pcm.Bytes, offset, pcm.Count - offset); }
            time.Advance(pcm.Count); _pendingAudio = null;
        }
        if (audible && _audio is { } audio)
        {
            audio.Volume = Math.Clamp(volume, 0, 1);
            if (audio.State == SoundState.Paused) { audio.Resume(); }
            else if (audio.PendingBufferCount > 0 && audio.State != SoundState.Playing) { audio.Play(); }
        }
        _audioDevice?.Capture();
    }

    private void OpenAudio()
    {
        if (_audioRejected || _audioDevice?.Update() == false || _audio is not null || _decoder.AudioTrack is not { } track
            || System.Diagnostics.Stopwatch.GetTimestamp() < _audioRetryAfter) { return; }
        // ReviewV5 #258 (R5-2) + ReviewV6 #287 + ReviewV7 R7-6: the decoder already
        // resampled the track into the supported format (BinkDecoder.PlaybackFormat
        // clamps the rate into 8000-48000 and the channels into 1-2), so a track that
        // exists always has a playable format; a channel-less track cannot occur.
        var format = _decoder.AudioFormat;
        try
        {
            _audio = new DynamicSoundEffectInstance(format.Rate, format.Channels == 1 ? AudioChannels.Mono : AudioChannels.Stereo);
            _audioDevice?.Track(_audio);
        }
        catch (NoAudioHardwareException)
        {
            // ReviewV12 C12-8: без устройства исключение шло каждый кадр ролика; проба раз в секунду, как у SoundSystem.
            _audioRetryAfter = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency;
        }
        catch (ArgumentException error)
        {
            HostLog.WriteLine($"Video: audio track {track.Id} was rejected by the device, playing silent: {error.Message}");
            _audioRejected = true;
        }
    }

    public void Render(OverlayRenderer sink, float borderY = 0)
    {
        sink.Rectangle(new System.Numerics.Vector4(0, 0, 640, 480), 0xFF000000);
        if (_frame < 0) { return; }
        var viewport = _texture.GraphicsDevice.Viewport;
        // GW10063F10: сторибук рисует кадр половинным серым, overbright кадра возвращает яркость.
        sink.Image(_texture, VideoLayout.Fit(_decoder.Info.Width, _decoder.Info.Height, viewport.Width, viewport.Height, borderY), 0xFF7F7F7F);
    }

    public void Dispose()
    {
        if (_audio is { } audio) { _audioDevice?.Forget(audio); audio.Stop(); audio.Dispose(); }
        _texture.Dispose(); _decoder.Dispose();
    }
}
