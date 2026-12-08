using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Xna.Framework;
using Reclave.Audio;
using Reclave.Engine;
using Reclave.Formats.Sounds;
using Reclave.Game;
using Vector3 = System.Numerics.Vector3;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int AudioCheck(string directory, string[] options)
    {
        var seconds = 10;
        var volume = 0f;
        var blocked = 0;
        var unavailable = false;
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--seconds" when i + 1 < options.Length: seconds = int.Parse(options[++i], CultureInfo.InvariantCulture); break;
                case "--volume" when i + 1 < options.Length: volume = float.Parse(options[++i], CultureInfo.InvariantCulture); break;
                case "--blocked-ms" when i + 1 < options.Length: blocked = int.Parse(options[++i], CultureInfo.InvariantCulture); break;
                case "--expect-unavailable": unavailable = true; break;
                default: throw new InvalidDataException("Неизвестный параметр audio-check.");
            }
        }
        if (seconds is < 1 or > 3600 || blocked is < 0 or > 10000 || !float.IsFinite(volume) || volume is < 0 or > 1)
        { throw new InvalidDataException("Неверный диапазон audio-check."); }
        var catalog = SoundCatalog.Load(directory);
        const string speech = "CSD01_02";
        if (catalog.Find(speech) is not { } found || found.Container.FindWave(found.Sound.Waves[0]) is not { Channels: 1, IsStream: true })
        { throw new InvalidDataException("Нет исходного моно-потока CSD01_02."); }
        using var sound = new SoundSystem(catalog, _ => "SND:" + speech) { Log = Console.WriteLine };
        sound.ApplyPreferences(new SoundLevels(volume, volume, false));
        sound.PlayMusic("Enclavemain", "", false);
        sound.Speak(10, 1, new Vector3(0, 30, 0));
        sound.Loop(11, 0, 1, new Vector3(0, -30, 0));
        if (unavailable)
        {
            sound.Update(Vector3.Zero, Vector3.UnitX);
            if (sound.Voices != 0 || sound.MusicVoices != 0) { throw new InvalidDataException("Устройство доступно в отрицательном контроле."); }
            Console.WriteLine("Audio unavailable: PASS; музыка/реплика/петля не аварийно завершают хост. Восстановление устройства не доказано.");
            return 0;
        }
        void Pump(bool paused = false)
        {
            FrameworkDispatcher.Update(); sound.Update(Vector3.Zero, Vector3.UnitX, paused);
        }
        void Wait(Func<bool> ready)
        {
            var timeout = Stopwatch.StartNew();
            while (!ready())
            {
                Pump(); Thread.Sleep(10);
                if (timeout.Elapsed.TotalSeconds > 8) { throw new InvalidDataException("Audio-check timeout."); }
            }
        }
        Wait(() => sound.MusicPlayingVoices == 1 && sound.SubmittedBuffers >= 6);
        sound.Sound3D = true; Pump();
        if (sound.Native3DVoices != 2) { throw new InvalidDataException("Моно-речь/петля не применили Sound3D."); }
        sound.Sound3D = false; Pump();
        if (sound.Native3DVoices != 0) { throw new InvalidDataException("Возврат программного режима не снял Sound3D."); }
        var starts = sound.MusicStarts;
        Pump(true); Thread.Sleep(100); Pump(true); Pump();
        if (sound.MusicStarts != starts || sound.MusicPlayingVoices != 1) { throw new InvalidDataException("Пауза перезапустила музыку."); }
        var before = sound.SubmittedBuffers;
        if (blocked > 0) { Thread.Sleep(blocked); }
        var during = sound.SubmittedBuffers;
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < seconds)
        {
            Pump(); Thread.Sleep(10);
        }
        sound.BeginWorld(); Pump();
        if (sound.Native3DVoices != 0 || sound.MusicPlayingVoices != 1) { throw new InvalidDataException("Смена мира нарушила музыку/петли."); }
        sound.StopAll(); Pump();
        if (sound.Voices != 0 || sound.MusicPlayingVoices != 1) { throw new InvalidDataException("StopAll нарушил время жизни голосов."); }
        Console.WriteLine(FormattableString.Invariant($"Audio: seconds={seconds}; volume={volume:R}; blockedMs={blocked}; beforeBlock={before}; duringBlock={during}; submitted={sound.SubmittedBuffers}; underruns={sound.StreamUnderruns}; musicStarts={sound.MusicStarts}; musicPlaying={sound.MusicPlayingVoices}; sfxVoices={sound.Voices}; modes=2."));
        return 0;
    }

    private static int MusicLoopCheck(string directory)
    {
        var catalog = SoundCatalog.Load(directory);
        var rows = 0;
        var files = new ResourceManager(directory);
        var campaign = CampaignDefinition.Load(files.FindFile(@"Registry\Campaign.xrg") ?? throw new InvalidDataException("Нет Campaign.xrg."));
        var names = campaign.Challenges.SelectMany(c => new[] { c.GetValue("MUSIC_ATMOSPHERE"), c.GetValue("MUSIC_BATTLE") })
            .Concat(["Enclavemain", "End_Light", "End_Dark"]).OfType<string>().Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
        var music = names.Select(name =>
        {
            var (container, description) = catalog.Find(name) ?? throw new InvalidDataException("Нет музыкального SFX " + name);
            return (Container: container, Wave: container.FindWave(description.Waves[0]) ?? throw new InvalidDataException("Нет музыкальной волны " + name));
        }).DistinctBy(p => (p.Container.Path, p.Wave.Name)).ToList();
        if (music.Count != 17) { throw new InvalidDataException($"Ожидалось 17 музыкальных волн, найдено {music.Count}."); }
        foreach (var (container, wave) in music)
        {
            var stream = new PcmStream(container.Path, wave, 1, true);
            try
            {
                using var first = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using var second = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                using var reader = new NVorbis.VorbisReader(new WaveSlice(container.Path, wave.Offset + WaveInfo.StreamOffset, wave.Size - WaveInfo.StreamOffset), true);
                var actualSamples = reader.TotalSamples;
                var sampleBuffer = new float[4096 * wave.Channels];
                long decodedSamples = 0;
                int read;
                while ((read = reader.ReadSamples(sampleBuffer, 0, sampleBuffer.Length)) > 0) { decodedSamples += read; }
                var cycleBytes = decodedSamples * 2;
                if (cycleBytes == 0) { throw new InvalidDataException("Пустая музыкальная волна."); }
                var reference = new byte[checked((int)cycleBytes)];
                long firstMismatch = -1, lastMismatch = -1;
                long bytes = 0;
                var watch = Stopwatch.StartNew();
                while (bytes < cycleBytes * 2)
                {
                    if (stream.Error is { } error) { throw new InvalidDataException(error); }
                    if (watch.Elapsed.TotalSeconds > 60) { throw new InvalidDataException("Timeout полного PCM-цикла."); }
                    if (!stream.Ready.TryDequeue(out var pcm)) { stream.Decode(); continue; }
                    var count = (int)Math.Min(pcm.Length, cycleBytes * 2 - bytes);
                    var split = (int)Math.Clamp(cycleBytes - bytes, 0, count);
                    first.AppendData(pcm, 0, split);
                    second.AppendData(pcm, split, count - split);
                    if (split > 0) { pcm.AsSpan(0, split).CopyTo(reference.AsSpan((int)bytes)); }
                    for (var at = split; at < count; at++)
                    {
                        var secondAt = bytes + at - cycleBytes;
                        if (pcm[at] == reference[(int)secondAt]) { continue; }
                        if (firstMismatch < 0) { firstMismatch = secondAt; }
                        lastMismatch = secondAt;
                    }
                    bytes += count;
                }
                var hash = Convert.ToHexString(first.GetHashAndReset());
                var secondHash = Convert.ToHexString(second.GetHashAndReset());
                if (hash != secondHash || stream.Loops < 1)
                { throw new InvalidDataException(FormattableString.Invariant($"PCM loop mismatch: {wave.Name}; headerSamples={wave.Samples}; samples={actualSamples}; decodedFrames={decodedSamples / wave.Channels}; loops={stream.Loops}; firstByte={firstMismatch}; lastByte={lastMismatch}; firstSHA={hash}; secondSHA={secondHash}.")); }
                rows++;
                Console.WriteLine(FormattableString.Invariant($"{wave.Name}\t{wave.Samples}\t{actualSamples}\t{decodedSamples / wave.Channels}\t{wave.Channels}\t{wave.SampleRate}\t{cycleBytes}\t2\t{hash}\t{stream.Loops}"));
            }
            finally { stream.Cancel(); stream.CloseReader(); }
        }
        Console.WriteLine(FormattableString.Invariant($"MusicWaves={rows}; VerifiedCycles={rows * 2}."));
        return 0;
    }
}
