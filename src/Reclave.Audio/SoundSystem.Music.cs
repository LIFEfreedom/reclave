using Microsoft.Xna.Framework.Audio;
using System.Diagnostics;

namespace Reclave.Audio;

public sealed partial class SoundSystem
{
    private readonly object _musicGate = new();
    private readonly MusicMixer _music = new();
    private readonly ManualResetEventSlim _musicClosing = new(false);
    private readonly Thread _musicThread;
    private readonly Dictionary<MusicPair, MusicPlayback> _musicVoices = [];
    // ReviewV2 №151: переиспользуемые буферы кадра вместо Where().ToList() и [.. Select].
    private readonly List<MusicPair> _musicGone = [];
    private readonly List<(MusicPlayback Playback, float A, float B)> _musicActive = [];
    private string? _lastMusicPair;
    private long _musicRetryAfter;
    private bool _musicRetryLogged;
    private (string Atmosphere, string Battle, bool Fade)? _pendingMusic;
    private float _requestedIntensity;

    /// <summary>SND_VOLUMEMUSIC, отдельно от SFX и затухания мира; исходная настройка options.cfg — 0,7.</summary>
    public float MusicVolume { get; set; } = 0.7f;
    public int MusicVoices => _musicVoices.Values.Sum(p => (p.A is null ? 0 : 1) + (p.B is null ? 0 : 1));
    public int MusicPlayingVoices => _musicVoices.Values.Sum(p => (p.A?.Instance.State == SoundState.Playing ? 1 : 0)
        + (p.B?.Instance.State == SoundState.Playing ? 1 : 0));
    public int MusicStarts { get; private set; }
    public float MusicBattleGain { get { lock (_musicGate) { return _music.Pairs.Sum(p => p.BattleGain); } } }

    // The device failure is logged once per pending pair: retries stay silent (ReviewV4 №151).
    internal bool NoteMusicFailure()
    {
        if (_musicRetryLogged) { return false; }
        _musicRetryLogged = true;
        return true;
    }

    public void PlayMusic(string atmosphere, string battle, bool fade = true)
    {
        if (_pendingMusic != (atmosphere, battle, fade)) { _musicRetryLogged = false; }
        _pendingMusic = (atmosphere, battle, fade);
        if (!Device.Update()) { return; }
        lock (_musicGate) { if (_music.Matches(atmosphere, battle)) { _pendingMusic = null; return; } }
        // The pending pair stays on every early exit below: Pump retries it, so a
        // transient device failure cannot silence the music until the pair changes.
        if (Stopwatch.GetTimestamp() < _musicRetryAfter) { return; }
        Voice? Open(string name)
        {
            var voice = _catalog.Find(name) is { } found
                ? Start(-1, found.Container, found.Sound, 1, false, default, loop: true, music: true) : null;
            if (voice is null) { Log?.Invoke($"Music: отсутствует дорожка '{name}'."); }
            return voice;
        }
        Voice? a = null, b;
        try { a = atmosphere.Length > 0 ? Open(atmosphere) : null; b = battle.Length > 0 ? Open(battle) : null; }
        catch (NoAudioHardwareException error)
        {
            if (a is not null) { a.Stop(); a.Instance.Dispose(); }
            _musicRetryAfter = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
            if (NoteMusicFailure()) { Log?.Invoke($"Music: аудиоустройство недоступно, повтор через секунду: {error.Message}"); }
            return;
        }
        lock (_musicGate)
        {
            var pair = _music.Play(atmosphere, battle, a is not null, b is not null, fade)!;
            _musicVoices.Add(pair, new MusicPlayback(a, b));
        }
        _pendingMusic = null;
        _musicRetryLogged = false;
        Log?.Invoke($"Music: {atmosphere};{battle}, voices={(a is null ? 0 : 1) + (b is null ? 0 : 1)}.");
    }

    public void StopMusic(bool fade = true) { _pendingMusic = null; _musicRetryLogged = false; lock (_musicGate) { _music.Stop(fade); } }

    public void UpdateMusic(string? pair, float intensity)
    {
        _requestedIntensity = intensity;
        // Пара та же — подстроки не нужны: PlayMusic всё равно вернулся бы из Matches.
        if (pair is not null && pair != _lastMusicPair)
        {
            var split = pair.IndexOf(';');
            var atmosphere = split < 0 ? pair : pair[..split];
            var battle = split < 0 ? "" : pair[(split + 1)..];
            PlayMusic(atmosphere, battle);
            // Remember the pair only once it is actually playing: a failed start
            // (no device yet, retry window) must be retried by the next update.
            lock (_musicGate) { if (_music.Matches(atmosphere, battle)) { _lastMusicPair = pair; } }
        }
        lock (_musicGate) { _music.Relation(intensity); }
    }

    private void MusicLoop()
    {
        var previous = Stopwatch.GetTimestamp();
        while (!_musicClosing.Wait(50))
        {
            var now = Stopwatch.GetTimestamp();
            lock (_musicGate) { _music.Advance(Stopwatch.GetElapsedTime(previous, now)); }
            previous = now;
        }
    }

    private void PumpMusic()
    {
        if (_pendingMusic is { } pending)
        {
            PlayMusic(pending.Atmosphere, pending.Battle, pending.Fade);
            lock (_musicGate) { _music.Relation(_requestedIntensity); }
        }
        lock (_musicGate)
        {
            _musicGone.Clear();
            foreach (var pair in _musicVoices.Keys) { if (!_music.Pairs.Contains(pair)) { _musicGone.Add(pair); } }
            foreach (var pair in _musicGone) { _musicVoices[pair].Close(); _musicVoices.Remove(pair); }
            _musicActive.Clear();
            foreach (var entry in _musicVoices) { _musicActive.Add((entry.Value, entry.Key.AtmosphereGain, entry.Key.BattleGain)); }
        }
        foreach (var (playback, a, b) in _musicActive)
        {
            void PumpTrack(Voice? voice, float gain)
            {
                if (voice is null) { return; }
                Pump(voice, start: playback.Started);
                voice.Instance.Volume = Math.Clamp(gain * MusicVolume * (Sound3D ? .6f : 1), 0, 1);
            }
            PumpTrack(playback.A, a); PumpTrack(playback.B, b);
            // Обе PCM-очереди подготовлены до двух соседних Play: A не опережает декодирование B.
            if (!playback.Started && Ready(playback.A) && Ready(playback.B))
            {
                if (playback.A is { Ended: false } first) { first.Instance.Play(); }
                if (playback.B is { Ended: false } second) { second.Instance.Play(); }
                playback.Started = true;
                if (playback.A is not null || playback.B is not null) { MusicStarts++; }
            }
        }
        static bool Ready(Voice? voice) => voice is null || voice.Ended || voice.Instance is not DynamicSoundEffectInstance dynamic
            || dynamic.PendingBufferCount > 0;
    }

    private void CloseMusic()
    {
        _musicClosing.Set();
        // Как у декодера звуков: застрявший фоновый поток не прерывает закрытие игры, и его голоса
        // остаются при нём.
        if (!_musicThread.Join(5000)) { Log?.Invoke("Audio: музыкальный поток не завершился."); return; }
        _musicClosing.Dispose();
        foreach (var pair in _musicVoices.Values) { pair.Close(); }
        _musicVoices.Clear();
    }

    private sealed class MusicPlayback(Voice? a, Voice? b)
    {
        public Voice? A { get; } = a;
        public Voice? B { get; } = b;
        public bool Started { get; set; }
        public void Close()
        {
            if (A is { } first) { first.Stop(); first.Instance.Dispose(); }
            if (B is { } second) { second.Stop(); second.Instance.Dispose(); }
        }
    }
}
