using System.Diagnostics;
using System.Globalization;
using Microsoft.Xna.Framework.Audio;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Sounds;

namespace Reclave.Audio;

public sealed partial class SoundSystem
{
    /// <summary>
    /// The world's static waves before its first frame (rs_preload_sound = 1: the client precache's
    /// wave step, GW:100CFC30; Wave_PrecacheBegin/Precache, MS:1008EF10/10092510): the SFX of the
    /// world's SND: resources and of its dialogues' lines - a dialogue's sounds are its resources in the
    /// original (GW:1008D080) - are looked up as a play would look them up, stand-ins included, and every
    /// static wave of theirs is decoded at each stretch the sound's pitch range can take. The first play
    /// then costs a frame nothing (archive issue #242). Cached waves this world does not name go, unless
    /// a voice or the music still plays them (PrecacheBegin); streaming waves stay streamed.
    /// Without a sound device nothing is decoded: each wave is then read at its first play after the
    /// device comes back (ReviewV10 I-9).
    /// </summary>
    public void Precache(ClientWorld world) =>
        Precache(world.Resources, name => world.Files?.GetDialogue(name));

    /// <summary>The waves decoded by the last precache and their PCM in bytes (the original prints "%f MB Precached Sounds").</summary>
    public (int Waves, long Bytes) Precached { get; private set; }

    // load replaces LoadStatic, so that a test can drive a device lost in the middle.
    internal void Precache(MapResources resources, Func<string, Dialogue?> dialogue, Func<WaveContainer, WaveInfo, int, SoundEffect?>? load = null)
    {
        var started = Stopwatch.GetTimestamp();
        var wanted = new List<(WaveContainer Container, string Wave, WaveInfo Info, int Stretch)>();
        var keys = new HashSet<(string Container, string Wave, int Stretch)>();
        for (var number = 1; number < resources.Count; number++)
        {
            var name = resources.NameOf(number);
            switch (resources.ClassOf(number))
            {
                case ResourceClass.Sound when name.Length > 4:
                    Want(name.AsSpan(4), wanted, keys);
                    break;
                case ResourceClass.Dialogue when dialogue(ResourceNames.Rest(name)) is { } lines:
                    foreach (var item in lines.Items) { Want(item.Sound, wanted, keys); }
                    break;
                default:
                    break;
            }
        }

        Release(keys);
        var (count, bytes) = (0, 0L);
        if (Device.Update())
        {
            try
            {
                foreach (var (container, wave, info, stretch) in wanted)
                {
                    if (_waves.ContainsKey((container.Path, wave, stretch))) { continue; }
                    var effect = (load ?? LoadStatic)(container, info, stretch);
                    _waves[(container.Path, wave, stretch)] = effect;
                    if (effect is null) { continue; }
                    count++;
                    bytes += StretchedByteCount((int)Math.Min(info.Samples, int.MaxValue), stretch, info.Channels);
                }
            }
            // MonoGame makes no SoundEffect without a device; unlike a refused wave, that is not cached.
            catch (NoAudioHardwareException error) { Log?.Invoke($"Audio: precache stopped, no device: {error.Message}"); }
        }

        Precached = (count, bytes);
        Log?.Invoke(string.Create(CultureInfo.InvariantCulture,
            $"Audio: {count} static waves precached, {bytes / (1024.0 * 1024.0):F1} MB, {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0} ms."));
    }

    /// <summary>
    /// The stretch a pitch plays at (StartVoice): the power of two, at most 256, that brings it back to
    /// half or more, where MonoGame's octave of bend reaches it.
    /// </summary>
    internal static int Stretch(float pitch)
    {
        var stretch = 1;
        while (pitch * stretch < 0.5f && stretch < 256) { stretch *= 2; }
        return stretch;
    }

    // A sound name's SFX as a play finds it (its own or its stand-in, the loop's stand-in too): each of
    // its static waves at every stretch from the lowest pitch's down to the highest's.
    private void Want(ReadOnlySpan<char> name, List<(WaveContainer, string, WaveInfo, int)> wanted, HashSet<(string, string, int)> keys)
    {
        if (name.IsWhiteSpace()) { return; }
        var own = SoundSubstitutes.Find(_catalog, name);
        Want(own, wanted, keys);
        if (SoundSubstitutes.Find(_catalog, name, loop: true) is { } loop && (own is null || loop.Sound != own.Value.Sound))
        {
            Want(loop, wanted, keys);
        }
    }

    private static void Want((WaveContainer Container, SoundDescription Sound)? found, List<(WaveContainer, string, WaveInfo, int)> wanted, HashSet<(string, string, int)> keys)
    {
        if (found is not var (container, sound)) { return; }
        var lowest = Stretch(sound.Pitch + Math.Max(sound.PitchRandom, 0));
        var highest = Stretch(sound.Pitch);
        foreach (var wave in sound.Waves)
        {
            if (container.FindWave(wave) is not { IsStream: false } info) { continue; }
            for (var stretch = lowest; stretch <= highest; stretch *= 2)
            {
                if (keys.Add((container.Path, wave, stretch))) { wanted.Add((container, wave, info, stretch)); }
            }
        }
    }

    // PrecacheBegin: what the new world does not name goes, but a voice still sounding keeps its wave
    // (the music and a line that runs on across the change may play a wave of the old world).
    private void Release(HashSet<(string Container, string Wave, int Stretch)> keep)
    {
        lock (_musicGate)
        {
            var playing = new HashSet<SoundEffect>();
            foreach (var channel in _channels)
            {
                foreach (var voice in channel) { if (voice.CachedWave is { } effect) { playing.Add(effect); } }
            }
            foreach (var music in _musicVoices.Values)
            {
                if (music.A?.CachedWave is { } first) { playing.Add(first); }
                if (music.B?.CachedWave is { } second) { playing.Add(second); }
            }

            foreach (var (key, effect) in _waves.ToArray())
            {
                if (keep.Contains(key) || (effect is not null && playing.Contains(effect))) { continue; }
                effect?.Dispose();
                _waves.Remove(key);
            }
        }
    }
}
