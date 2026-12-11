using System.Diagnostics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Sounds;
using Microsoft.Xna.Framework.Audio;
using Num = System.Numerics;

namespace Reclave.Audio;

/// <summary>
/// The host's sound (the original's CSoundContext_DSound in its software 3D mode,
/// analysis/engine/sound.md §Клиент): channels of 8 voices for the server's sounds, 8 for the
/// client's own, 12 for the objects' loops and 4 for speech; a full channel drops a finished voice,
/// else the one of the lowest priority, the oldest among equals. Every frame the listener is the
/// camera: volume falls as the square from the sound's min to its max distance, pan follows the
/// side. Waves are Ogg Vorbis in the .xwc containers; streaming waves are decoded by Audio, static waves are cached; a pitch
/// more than an octave down (door_deep*, the machines, the rain) plays a stretched copy, since
/// MonoGame bends a voice by one octave at most. A name without an SFX plays its stand-in from
/// <see cref="SoundSubstitutes"/> (archive issue #28), any other such name stays silent.
/// </summary>
public sealed partial class SoundSystem : ISoundOutput, IMusicOutput, IDisposable
{
    /// <summary>The server's sounds (messages 5 and 6).</summary>
    public const int ServerChannel = 0;

    /// <summary>Sounds the client plays itself (steps, splashes).</summary>
    public const int ClientChannel = 1;

    /// <summary>Objects' looping sounds.</summary>
    public const int LoopChannel = 2;

    /// <summary>Speech.</summary>
    public const int SpeechChannel = 3;

    private static readonly int[] ChannelVoices = [8, 8, 12, 4];

    private readonly SoundCatalog _catalog;
    private readonly Func<int, string> _resolve;
    private readonly PcmStreamingWorker _streaming = new();
    private readonly Random _random = new();
    private readonly Dictionary<(string Container, string Wave, int Stretch), SoundEffect?> _waves = [];
    // ReviewV5 #264 (R5-3): the negative cache for streaming waves - an unplayable
    // format stays unplayable, like a failed static decode stays null in _waves.
    private readonly HashSet<(string Container, string Wave)> _unplayable = [];
    private readonly List<Voice>[] _channels = [[], [], [], []];
    private readonly Dictionary<(int Index, int Slot), (int Sound, Num.Vector3 Position, Num.Vector3 Velocity)> _loops = [];
    private readonly Dictionary<(int Index, int Slot), Voice> _loopVoices = [];
    // ReviewV4 R4-3: catalog records by sound id (session-stable; cleared with the loops).
    private readonly Dictionary<int, (WaveContainer Container, SoundDescription Sound)?> _loopSounds = [];
    // ReviewV2 №151: переиспользуемые буферы кадра вместо ToList/OrderBy на кадр.
    private readonly List<(int Index, int Slot)> _loopScratch = [];
    private readonly Dictionary<int, Voice> _speech = [];
    private Num.Vector3 _listener;
    private Num.Vector3 _right = Num.Vector3.UnitY;
    private readonly AudioListener _audioListener = new() { Forward = Microsoft.Xna.Framework.Vector3.UnitX, Up = Microsoft.Xna.Framework.Vector3.UnitZ };
    private long _listenerTick;
    private Num.Vector3 _listenerVelocity;
    private long _started;
    private long _soundRetryAfter;
    /// <summary>The rates DynamicSoundEffectInstance plays (8000-48000 Hz); anything else throws
    /// ArgumentOutOfRangeException at construction (ReviewV4 R4-1).</summary>
    public static bool IsSupportedRate(int sampleRate) => sampleRate is >= 8000 and <= 48000;

    /// <summary>ReviewV5 #257 (R5-1): DynamicSoundEffectInstance takes Mono or Stereo only;
    /// with 3+ channels the submitted buffer is not a whole number of frames and
    /// SubmitBuffer throws ArgumentException on the game thread, ending the session.</summary>
    public static bool IsSupportedChannels(int channels) => channels is 1 or 2;

    public AudioDevice Device { get; } = new();

    public SoundSystem(SoundCatalog catalog, Func<int, string> resolve)
    {
        _catalog = catalog;
        _resolve = resolve;
        _musicThread = new Thread(MusicLoop) { IsBackground = true, Name = "Reclave Music" };
        _musicThread.Start();
    }

    /// <summary>SND_VOLUMESFX: the effects' volume.</summary>
    public float Volume { get; set; } = 1;
    public bool Sound3D { get; set; }
    /// <summary>Применяется при старте хоста и после изменения любого аудиопараметра меню.</summary>
    public void ApplyPreferences(SoundLevels levels)
    {
        Volume = levels.Effects;
        MusicVolume = levels.Music;
        Sound3D = levels.Sound3D;
    }
    private float _worldVolume = 1;
    public void SetWorldVolume(float volume) => _worldVolume = Math.Clamp(volume, 0, 1);

    /// <summary>Voices of every channel, playing or not yet dropped.</summary>
    public int Voices => _channels.Sum(channel => channel.Count);

    public void Play(in SoundEvent sound)
    {
        if (Find(sound.Sound) is not { } found)
        {
            return;
        }

        var position = sound.Position;
        if (sound.Mode == 2)
        {
            position = SoundPlacement.SegmentPoint(sound.Position, sound.Direction, _listener);
        }

        Start(ServerChannel, found.Container, found.Sound, sound.Volume, sound.Mode != 1, position, loop: false);
    }

    public void PlayOwn(string sound, Num.Vector3 position)
    {
        if (SoundSubstitutes.Find(_catalog, sound) is { } found)
        {
            Start(ClientChannel, found.Container, found.Sound, 1, true, position, loop: false);
        }
    }

    /// <summary>Локальная кнопка меню: без расстояния и панорамирования, громкость SFX.</summary>
    public void PlayUi(string sound)
    {
        if (SoundSubstitutes.Find(_catalog, sound) is { } found)
        {
            // ReviewV10 I-12: меню паузы само стоит над остановленной игрой, его кнопки звучат и тогда.
            if (Start(ClientChannel, found.Container, found.Sound, 1, false, default, loop: false) is { } voice) { voice.Interface = true; }
        }
    }

    // A line cuts the object's line still speaking (GC:10155460); the voice stays where it started.
    public void Speak(int index, int sound, Num.Vector3 position) => Speak(index, 0, sound, position);

    public void Speak(int index, ushort generation, int sound, Num.Vector3 position)
    {
        if (_speech.Remove(index, out var previous))
        {
            if (previous.Generation == generation) { previous.Stop(); }
            else { previous.Speaker = null; }
        }

        if (Find(sound) is { } found && Start(SpeechChannel, found.Container, found.Sound, 1, true, position, loop: false) is { } voice)
        {
            voice.Speaker = index;
            voice.Generation = generation;
            _speech[index] = voice;
        }
    }

    public void Loop(int index, int slot, int sound, Num.Vector3 position) => Loop(index, slot, sound, position, Num.Vector3.Zero);

    public void Loop(int index, int slot, int sound, Num.Vector3 position, Num.Vector3 velocity)
    {
        if (sound == 0)
        {
            _loops.Remove((index, slot));
        }
        else
        {
            _loops[(index, slot)] = (sound, position, velocity);
        }
    }

    /// <summary>
    /// Once a frame: the listener is the camera; loops start within their sound's reach and stop
    /// beyond it (GW:100D33D0); every voice's volume and pan follow the listener.
    /// </summary>
    public void Update(Num.Vector3 position, Num.Vector3 forward, bool paused = false)
    {
        Device.Log = Log;
        if (!Device.Update())
        {
            // ReviewV4 #242 (#151): plain loops - SelectMany cost an iterator every frame
            // of an outage.
            foreach (var channel in _channels)
            {
                foreach (var voice in channel) { voice.AmplitudeTick = Stopwatch.GetTimestamp(); }
            }
            return;
        }
        PumpMusic();
        var now = Stopwatch.GetTimestamp();
        var elapsed = _listenerTick == 0 ? 0 : Stopwatch.GetElapsedTime(_listenerTick, now).TotalSeconds;
        _listenerVelocity = elapsed > 0 && !paused ? (position - _listener) / (float)elapsed : Num.Vector3.Zero;
        _listenerTick = now;
        _listener = position;
        _audioListener.Forward = forward.LengthSquared() > 0 ? ToAudio(Num.Vector3.Normalize(forward)) : Microsoft.Xna.Framework.Vector3.UnitX;
        _audioListener.Up = Math.Abs(_audioListener.Forward.Z) > .999f ? Microsoft.Xna.Framework.Vector3.UnitY : Microsoft.Xna.Framework.Vector3.UnitZ;
        _audioListener.Velocity = ToAudio(_listenerVelocity / 32);
        var right = Num.Vector3.Cross(forward, Num.Vector3.UnitZ);
        _right = right.LengthSquared() > 0 ? Num.Vector3.Normalize(right) : Num.Vector3.UnitY;
        UpdateLoops(paused);
        foreach (var channel in _channels)
        {
            // By index, not RemoveAll with a closure: no delegate per channel per frame.
            for (var i = channel.Count - 1; i >= 0; i--)
            {
                if (Finished(channel[i]) && Drop(channel[i])) { channel.RemoveAt(i); }
            }
            foreach (var voice in channel)
            {
                UpdateAmplitude(voice);
                Pump(voice);
                if (paused && !voice.Interface && voice.Instance.State == SoundState.Playing) { voice.Instance.Pause(); }
                else if (!paused && voice.Instance.State == SoundState.Paused) { voice.Instance.Resume(); }
                Place(voice);
            }
        }
        Device.Capture();
    }

    /// <summary>Останавливает эффекты и речь мира; музыка живёт до своей команды или Dispose.</summary>
    public void StopAll()
    {
        foreach (var channel in _channels)
        {
            foreach (var voice in channel)
            {
                voice.Stop();
                Device.Forget(voice.Instance);
                voice.Instance.Dispose();
            }

            channel.Clear();
        }

        _loops.Clear();
        _loopVoices.Clear();
        _loopSounds.Clear();
        _speech.Clear();
    }

    public void Dispose()
    {
        CloseMusic();
        StopAll();
        _streaming.Dispose();
        foreach (var wave in _waves.Values)
        {
            wave?.Dispose();
        }

        _waves.Clear();
        _unplayable.Clear();
        Device.Dispose();
    }

    /// <summary>PCM bytes of `frames` frames drawn out to `stretch` frames per channel, 16-bit.</summary>
    internal static long StretchedByteCount(int frames, int stretch, int channels) =>
        (long)frames * stretch * channels * 2;

    /// <summary>
    /// ReviewV9 muse-2: samples (frames × channels) a static wave may decode to. Vorbis codes
    /// silence in a byte or two a packet, so a small broken wave in the world's precache decoded
    /// to gigabytes before the size check. The game's longest static wave is 567,808 samples
    /// (Waves_1.xwc lop_battle02, 25.8 s; 1406 static waves over the install, 2026-11-28); the
    /// limit is some 7 times that, 16 MB of floats. Long waves are streamed (WaveInfo.IsStream).
    /// </summary>
    internal const int MaxStaticSamples = 1 << 22;

    // Float samples of an Ogg Vorbis stream as 16-bit PCM, each frame drawn out to `stretch` frames
    // (linear between neighbours): at the wave's rate the copy sounds that many times lower. A
    // stream of more than `maxSamples` samples is refused as soon as it decodes past them.
    internal static SoundEffect? Decode(byte[] ogg, int stretch, int maxSamples = MaxStaticSamples)
    {
        try
        {
            // VorbisEnd, not VorbisReader: a broken end granule held NVorbis in an endless loop.
            using var reader = new VorbisEnd(new MemoryStream(ogg), true);
            var channels = reader.Channels;
            // ReviewV7 R7-5: anything but mono/stereo is refused here - the old code
            // mapped every channel count but one to Stereo and silently mixed the
            // rest away (IsSupportedChannels is the gate StartVoice already used).
            if (!IsSupportedChannels(channels)) { return null; }
            // The header's sample count is untrusted: it sizes only the first allocation,
            // never more than the list would grow to from real frames anyway.
            var samples = new List<float>((int)Math.Clamp(reader.TotalSamples * channels, 0, Math.Min(maxSamples, 1 << 20)));
            var buffer = new float[4096 * channels];
            int read;
            while ((read = reader.ReadSamples(buffer, 0, buffer.Length)) > 0)
            {
                if (read > maxSamples - samples.Count) { return null; }
                samples.AddRange(buffer.AsSpan(0, read));
            }

            var frames = samples.Count / channels;
            // ReviewV4 R4-2: pitch byte 0 stretches by 256; frames × stretch × channels × 2 is
            // computed in long — past int.MaxValue the copy is refused instead of overflowing
            // past the catch filter (OverflowException) or the buffer (IndexOutOfRangeException).
            if (StretchedByteCount(frames, stretch, channels) > int.MaxValue) { return null; }
            var pcm = new byte[frames * stretch * channels * 2];
            for (var frame = 0; frame < frames * stretch; frame++)
            {
                var first = frame / stretch;
                var next = Math.Min(first + 1, frames - 1);
                var weight = (float)(frame % stretch) / stretch;
                for (var channel = 0; channel < channels; channel++)
                {
                    var sample = (samples[(first * channels) + channel] * (1 - weight)) + (samples[(next * channels) + channel] * weight);
                    var value = (short)Math.Clamp(sample * 32767f, short.MinValue, short.MaxValue);
                    var at = ((frame * channels) + channel) * 2;
                    pcm[at] = (byte)value;
                    pcm[at + 1] = (byte)(value >> 8);
                }
            }

            return pcm.Length == 0 ? null : new SoundEffect(pcm, reader.SampleRate, channels == 1 ? AudioChannels.Mono : AudioChannels.Stereo);
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or ArgumentException or InvalidOperationException or OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>Испорченная волна молчит с записью в журнал: битые данные не доходят до Decode.</summary>
    internal static byte[]? TryReadVorbis(Func<byte[]> read, Action<string>? log)
    {
        try
        {
            return read();
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            log?.Invoke($"Audio: волна пропущена: {error.Message}");
            return null;
        }
    }

    private bool Drop(Voice voice)
    {
        Device.Forget(voice.Instance);
        voice.Stream?.Cancel();
        voice.Instance.Dispose();
        if (voice.Loop is { } key && _loopVoices.GetValueOrDefault(key) == voice)
        {
            _loopVoices.Remove(key);
        }

        if (voice.Speaker is { } speaker && _speech.GetValueOrDefault(speaker) == voice)
        {
            _speech.Remove(speaker);
        }

        return true;
    }

    // Loops sound only while the listener is within the sound's max distance (d² ≤ max², GW:100D33D0);
    // a changed sound or a return from afar starts anew with a new variant.
    private void UpdateLoops(bool paused)
    {
        _loopScratch.Clear();
        foreach (var (key, voice) in _loopVoices) { _loopScratch.Add(key); }
        foreach (var key in _loopScratch)
        {
            var voice = _loopVoices[key];
            if (!_loops.TryGetValue(key, out var wanted) || wanted.Sound != voice.Sound
                || Num.Vector3.DistanceSquared(wanted.Position, _listener) > voice.Max * voice.Max)
            {
                voice.Stop();
                _loopVoices.Remove(key);
            }
            else
            {
                voice.Velocity = paused ? Num.Vector3.Zero : wanted.Velocity;
                voice.Position = wanted.Position;
            }
        }

        foreach (var (key, (sound, position, velocity)) in _loops)
        {
            if (_loopVoices.ContainsKey(key))
            {
                continue;
            }

            // ReviewV4 R4-3: the catalog lookup runs once per sound (records are session-stable;
            // cleared with the loops in BeginWorld), and the cheap distance check gates the Start.
            if (!_loopSounds.TryGetValue(sound, out var found))
            {
                found = FindLoop(sound);
                _loopSounds[sound] = found;
            }

            if (found is not { } wave)
            {
                continue;
            }

            if (Num.Vector3.DistanceSquared(position, _listener) <= wave.Sound.AttenuationMaxDistance * wave.Sound.AttenuationMaxDistance
                && Start(LoopChannel, wave.Container, wave.Sound, 1, true, position, loop: true) is { } voice)
            {
                voice.Sound = sound;
                voice.Velocity = paused ? Num.Vector3.Zero : velocity;
                voice.Loop = key;
                _loopVoices[key] = voice;
            }
        }
    }

    // A sound by its resource number: its SFX, else the stand-in of a name without one (SoundSubstitutes).
    internal (WaveContainer Container, SoundDescription Sound)? Find(int sound) => Lookup(sound, loop: false);

    // The same for an object's loop, which takes the loop stand-in where a name has one.
    internal (WaveContainer Container, SoundDescription Sound)? FindLoop(int sound) => Lookup(sound, loop: true);

    private (WaveContainer Container, SoundDescription Sound)? Lookup(int sound, bool loop)
    {
        var name = _resolve(sound);
        // ReviewV4 R4-3: the slice lookup allocates nothing (no Rest substring per loop per frame).
        return name.Length > 4 && ResourceNames.ClassOf(name) == ResourceClass.Sound ? SoundSubstitutes.Find(_catalog, name.AsSpan(4), loop) : null;
    }

    // A voice of a random variant with the sound's pitch and volume, raised by their random parts; a
    // pitch below half takes the copy stretched by the power of two that brings it back within the
    // octave MonoGame can bend.
    private Voice? Start(int channel, WaveContainer container, SoundDescription sound, float volume, bool positioned, Num.Vector3 position, bool loop, bool music = false)
    {
        if (!Device.Update()) { return null; }
        if (!music && Stopwatch.GetTimestamp() < _soundRetryAfter) { return null; }
        try { return StartVoice(channel, container, sound, volume, positioned, position, loop, music); }
        catch (NoAudioHardwareException error) when (!music)
        {
            _soundRetryAfter = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
            Log?.Invoke($"Audio: устройство недоступно: {error.Message}");
            return null;
        }
    }

    private Voice? StartVoice(int channel, WaveContainer container, SoundDescription sound, float volume, bool positioned, Num.Vector3 position, bool loop, bool music)
    {
        if (sound.Waves.Count == 0) { return null; }
        var waveName = sound.Waves[music ? 0 : Math.Min((int)(_random.NextDouble() * sound.Waves.Count), sound.Waves.Count - 1)];
        var pitch = sound.Pitch + (music ? 0 : (float)_random.NextDouble() * sound.PitchRandom);
        var stretch = Stretch(pitch);
        var wave = container.FindWave(waveName);
        if (wave is null) { return null; }
        SoundEffectInstance instance;
        SoundEffect? cachedWave = null;
        PcmStream? stream = null;
        // ReviewV4 R4-1: DynamicSoundEffectInstance throws ArgumentOutOfRangeException outside
        // 8000-48000 Hz, which no caller catches (only NoAudioHardwareException); a damaged WAVEDESC
        // must skip the voice like a missing wave, not drop the session (criterion No.148).
        if (wave.IsStream)
        {
            if (!IsSupportedRate(wave.SampleRate) || !IsSupportedChannels(wave.Channels))
            {
                // UpdateLoops retries every frame while the listener is in radius:
                // log the broken format once, then stay silent like _waves nulls.
                if (_unplayable.Add((container.Path, waveName)))
                { Log?.Invoke($"Audio: wave '{waveName}' has an unplayable format (rate {wave.SampleRate}, channels {wave.Channels}), skipped."); }
                return null;
            }

            instance = new DynamicSoundEffectInstance(wave.SampleRate, wave.Channels == 1 ? AudioChannels.Mono : AudioChannels.Stereo);
            stream = _streaming.Open(container.Path, wave, stretch, loop);
        }
        else
        {
            // ReviewV6 #287 (R6-2) + ReviewV7 R7-5: the channel gate lives in Decode
            // itself, on the Vorbis header's channels (the old pre-check never saw
            // the real stream); a refusal is null and is cached below.
            if (StaticWave(container, waveName, wave, stretch) is not { } effect) { return null; }
            cachedWave = effect;
            instance = effect.CreateInstance();
            instance.IsLooped = loop;
        }
        if (!music) { MakeRoom(channel, sound.Priority); }
        Device.Track(instance);
        var voice = new Voice
        {
            Instance = instance, Device = Device, Stream = stream, Channel = channel, CachedWave = cachedWave,
            // Only a channel's voice has its amplitude read, and that is what empties the queue: music,
            // which is on none, kept all the PCM it had played (ReviewV11 C11-1).
            Amplitude = stream is null || music ? null : new PcmPlaybackAmplitude(wave.SampleRate * MathF.Pow(2, Math.Clamp(MathF.Log2(Math.Max(pitch * stretch, 0.001f)), -1, 1)), wave.Channels),
            Priority = sound.Priority, Order = _started++, Positioned = positioned, Position = position,
            Mono = wave.Channels == 1,
            Volume = music ? volume : (sound.Volume + ((float)_random.NextDouble() * sound.VolumeRandom)) * volume,
            Min = sound.AttenuationMinDistance, Max = sound.AttenuationMaxDistance,
        };
        instance.Pitch = Math.Clamp(MathF.Log2(Math.Max(pitch * stretch, 0.001f)), -1, 1);
        if (music) { instance.Volume = 0; }
        else
        {
            Place(voice);
            if (stream is null) { instance.Play(); }
            Place(voice); // Apply3D требует уже созданный OpenAL source.
            _channels[channel].Add(voice);
        }
        return voice;
    }

    // A static wave at a stretch out of the cache; one the world's precache missed is read and
    // decoded now, in the frame that plays it, and kept - a refusal too.
    internal SoundEffect? StaticWave(WaveContainer container, string waveName, WaveInfo wave, int stretch)
    {
        if (!_waves.TryGetValue((container.Path, waveName, stretch), out var effect))
        {
            effect = LoadStatic(container, wave, stretch);
            _waves[(container.Path, waveName, stretch)] = effect;
        }
        return effect;
    }

    // ReviewV6 #287 (R6-2): the read closure lives here, off StartVoice - captured there,
    // its display class was allocated on every start, a cached refusal's retries included
    // (UpdateLoops retries a loop in reach every frame).
    private SoundEffect? LoadStatic(WaveContainer container, WaveInfo wave, int stretch) =>
        TryReadVorbis(() => container.ReadVorbis(wave), Log) is { } ogg ? Decode(ogg, stretch) : null;

    private static bool Finished(Voice voice) => voice.Stream is null ? voice.Instance.State == SoundState.Stopped : voice.Ended;

    // ponytail: штатный Dispatcher не синхронизирован; все вызовы MonoGame здесь в главном потоке до #36.
    private void Pump(Voice voice, bool start = true)
    {
        if (voice.Stream is not { } stream || voice.Instance is not DynamicSoundEffectInstance instance || voice.Ended) { return; }
        if (stream.Error is { } error)
        {
            Log?.Invoke($"Audio: {error}");
            voice.Stop();
            return;
        }
        var empty = instance.PendingBufferCount == 0;
        if (empty && instance.State == SoundState.Playing && !stream.Completed && !voice.Starved)
        {
            StreamUnderruns++;
            voice.Starved = true;
        }
        while (instance.PendingBufferCount < 2 && stream.Ready.TryDequeue(out var pcm))
        {
            instance.SubmitBuffer(pcm);
            SubmittedBuffers++;
            voice.Starved = false;
            voice.Amplitude?.Enqueue(pcm);
        }
        if (start && instance.PendingBufferCount > 0 && instance.State == SoundState.Stopped) { instance.Play(); }
        if (empty && instance.PendingBufferCount > 0) { voice.AmplitudeTick = Stopwatch.GetTimestamp(); }
        if (stream.Completed && stream.Ready.IsEmpty && instance.PendingBufferCount == 0)
        {
            // ReviewV4 R4-7: Fail sets Error before Completed, but a failure landing between
            // the Error read above and this one would otherwise stop the voice silently.
            if (stream.Error is { } lateError) { Log?.Invoke($"Audio: {lateError}"); }
            voice.Stop();
        }
    }

    private static void UpdateAmplitude(Voice voice)
    {
        if (voice.Amplitude is not { } amplitude || voice.Instance is not DynamicSoundEffectInstance instance) { return; }
        var now = Stopwatch.GetTimestamp();
        amplitude.Advance(instance.PendingBufferCount, instance.State == SoundState.Playing,
            voice.AmplitudeTick == 0 ? 0 : Stopwatch.GetElapsedTime(voice.AmplitudeTick, now).TotalSeconds);
        voice.AmplitudeTick = now;
    }

    public Action<string>? Log { get => Device.Log; set => Device.Log = value; }

    public int SubmittedBuffers { get; private set; }
    public int StreamUnderruns { get; private set; }
    public int Native3DVoices => _channels.Sum(channel => channel.Count(voice => voice.Native3D));

    public bool TryGetAmplitude(int index, out float amplitude) => TryGetAmplitude(index, 0, out amplitude);

    public bool TryGetAmplitude(int index, ushort generation, out float amplitude)
    {
        amplitude = 0;
        if (!Device.Available || !_speech.TryGetValue(index, out var voice) || voice.Generation != generation || voice.Instance.State != SoundState.Playing || voice.Ended) { return false; }
        UpdateAmplitude(voice);
        amplitude = voice.Amplitude?.Value ?? 0;
        return true;
    }

    /// <summary>Голос продолжает играть, но старый индекс больше не принадлежит новому миру.</summary>
    public void BeginWorld()
    {
        _worldVolume = 1;
        _listenerTick = 0;
        _listenerVelocity = Num.Vector3.Zero;
        for (var channel = 0; channel < SpeechChannel; channel++)
        {
            foreach (var voice in _channels[channel]) { voice.Stop(); Device.Forget(voice.Instance); voice.Instance.Dispose(); }
            _channels[channel].Clear();
        }
        foreach (var voice in _channels[SpeechChannel]) { voice.Speaker = null; }
        _speech.Clear();
        _loops.Clear();
        _loopVoices.Clear();
        _loopSounds.Clear();
        // Волны старой карты освобождает прекэш новой (Precache, как PrecacheBegin): общие волны
        // двух карт не декодируются заново.
    }

    // A full channel frees a finished voice, else the one of the lowest priority, the oldest first.
    private bool MakeRoom(int channel, int priority)
    {
        var voices = _channels[channel];
        voices.RemoveAll(voice => Finished(voice) && Drop(voice));
        if (voices.Count < ChannelVoices[channel])
        {
            return true;
        }

        var victim = voices[0];
        for (var i = 1; i < voices.Count; i++)
        {
            var candidate = voices[i];
            if (candidate.Priority < victim.Priority || (candidate.Priority == victim.Priority && candidate.Order < victim.Order)) { victim = candidate; }
        }
        victim.Stop();
        voices.Remove(victim);
        Drop(victim);
        return true;
    }

    // Software 3D (MSystem.dll 100926A0): silence beyond max, V·(1 − (d − min)/(max − min))² past min, V
    // within — max first, so a min past max (ev_obj*, ev_mis*) sounds full up to max; pan by the side,
    // weaker inside min, at most half way.
    private void Place(Voice voice)
    {
        var placement = SoundPlacement.Calculate(voice.Position - _listener, _right, voice.Min, voice.Max,
            voice.Positioned, voice.Mono, Sound3D);
        voice.Instance.Volume = Math.Clamp(voice.Volume * placement.Gain * Volume * (voice.Channel == SpeechChannel ? 1 : _worldVolume), 0, 1);
        if (placement.Native3D)
        {
            voice.Emitter.Position = ToAudio(placement.Offset);
            // Исходный Доплер движущихся петель; скорость мира в единицах по 1/32 метра.
            voice.Emitter.Velocity = ToAudio(voice.Velocity / 32);
            voice.Instance.Apply3D(_audioListener, voice.Emitter);
        }
        else
        {
            if (voice.Native3D)
            {
                // Снять скорость и distance scale предыдущего Apply3D перед возвратом к Pan.
                voice.Instance.Apply3D(new AudioListener(), new AudioEmitter { Position = Microsoft.Xna.Framework.Vector3.Forward });
            }
            voice.Instance.Pan = placement.Pan;
        }
        voice.Native3D = placement.Native3D;
    }

    private static Microsoft.Xna.Framework.Vector3 ToAudio(Num.Vector3 value) => new(value.X, value.Y, value.Z);

    private sealed class Voice
    {
        public required AudioDevice Device { get; init; }
        public required SoundEffectInstance Instance { get; init; }
        public SoundEffect? CachedWave { get; init; }
        public PcmStream? Stream { get; init; }
        public PcmPlaybackAmplitude? Amplitude { get; init; }
        public long AmplitudeTick { get; set; }
        public bool Ended { get; private set; }
        public void Stop() { Ended = true; Device.Forget(Instance); Stream?.Cancel(); Instance.Stop(); }

        public int Priority { get; init; }

        public long Order { get; init; }

        public bool Positioned { get; init; }
        public bool Interface { get; set; }
        public bool Mono { get; init; }
        public bool Native3D { get; set; }
        public AudioEmitter Emitter { get; } = new();
        public Num.Vector3 Velocity { get; set; }
        public bool Starved { get; set; }

        public Num.Vector3 Position { get; set; }

        public float Volume { get; init; }
        public int Channel { get; init; }

        public float Min { get; init; }

        public float Max { get; init; }

        public int Sound { get; set; }

        public (int Index, int Slot)? Loop { get; set; }

        /// <summary>The object whose line it is (channel 3).</summary>
        public int? Speaker { get; set; }

        public ushort Generation { get; set; }
    }
}
