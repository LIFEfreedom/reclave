using System.Diagnostics;
using Vector3 = System.Numerics.Vector3;
using Microsoft.Xna.Framework;
using Reclave.Audio;
using Reclave.Formats.Sounds;
using Reclave.Game;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int MusicCheck(string directory)
    {
        var files = new Reclave.Engine.ResourceManager(directory);
        var definition = CampaignDefinition.Load(files.FindFile(@"Registry\Campaign.xrg") ?? throw new InvalidDataException("Нет Campaign.xrg."));
        var catalog = SoundCatalog.Load(directory);
        var names = definition.Challenges.SelectMany(c => new[] { c.GetValue("MUSIC_ATMOSPHERE"), c.GetValue("MUSIC_BATTLE") })
            .Concat(["Enclavemain", "End_Light", "End_Dark"]).OfType<string>().Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var name in names)
        {
            var (container, description) = catalog.Find(name) ?? throw new InvalidDataException($"Нет музыкального SFX {name}.");
            var wave = description.Waves.Count > 0 ? container.FindWave(description.Waves[0]) : null;
            if (wave is not { IsStream: true, SampleRate: 44100, Channels: 2 }) { throw new InvalidDataException($"Неверный музыкальный поток {name}."); }
        }
        using var sound = new SoundSystem(catalog, _ => "") { MusicVolume = 0, Log = Console.WriteLine };
        var errors = new List<string>();
        var missing = 0;
        sound.Log = message =>
        {
            Console.WriteLine(message);
            if (message.StartsWith("Audio:", StringComparison.Ordinal)) { errors.Add(message); }
            if (message.StartsWith("Music: отсутствует", StringComparison.Ordinal)) { missing++; }
        };
        void Pump() { FrameworkDispatcher.Update(); sound.Update(Vector3.Zero, Vector3.UnitX, paused: true); }
        void Wait(Func<bool> ready)
        {
            var watch = Stopwatch.StartNew();
            do { Pump(); if (ready()) { return; } Thread.Sleep(10); } while (watch.Elapsed.TotalSeconds < 8);
            throw new InvalidDataException($"Музыка: timeout; голосов {sound.MusicVoices}, играет {sound.MusicPlayingVoices}.");
        }
        sound.PlayMusic("Enclavemain", "", fade: false); Wait(() => sound.MusicPlayingVoices == 1);
        var starts = sound.MusicStarts;
        sound.PlayMusic("ENCLAVEMAIN", ""); Pump();
        if (sound.MusicStarts != starts) { throw new InvalidDataException("Повтор пары перезапускает музыку."); }
        sound.BeginWorld(); sound.StopAll(); Pump();
        if (sound.MusicPlayingVoices != 1) { throw new InvalidDataException("Закрытие мира/пауза остановили музыку."); }
        sound.PlayMusic("Light_01_A", "Light_01_B", fade: false); Wait(() => sound.MusicPlayingVoices == 2);
        sound.UpdateMusic("Light_01_A;Light_01_B", 1); Wait(() => sound.MusicBattleGain > 0.95f);
        sound.PlayMusic("Dark_01_A", "Dark_01_B"); Wait(() => sound.MusicPlayingVoices == 4);
        sound.PlayMusic("Enclavemain", ""); Wait(() => sound.MusicPlayingVoices == 5);
        Wait(() => sound.MusicVoices == 1);
        sound.StopMusic(); Wait(() => sound.MusicVoices == 0);
        foreach (var name in names)
        {
            sound.PlayMusic(name, "", fade: false); Wait(() => sound.MusicPlayingVoices == 1);
        }
        sound.StopMusic(); Pump(); sound.StopMusic(fade: false); Pump();
        if (sound.MusicVoices != 0) { throw new InvalidDataException("Немедленная остановка оставила затухающие голоса."); }
        sound.PlayMusic("stage6_invalid_music_probe", "", fade: false); Pump();
        sound.PlayMusic("STAGE6_INVALID_MUSIC_PROBE", ""); Pump();
        if (sound.MusicVoices != 0 || missing != 1) { throw new InvalidDataException("Неизвестное имя должно дать тишину и одно предупреждение."); }
        if (errors.Count != 0) { throw new InvalidDataException(string.Join(Environment.NewLine, errors)); }
        Console.WriteLine($"Музыка: {names.Count} оригинальных потоков (метаданные и начало PCM каждого); меню/два голоса/пружина боя/третья пара/затухание/немедленная остановка/пауза/закрытие мира проверены. Громкость 0, субъективное прослушивание не выполнялось.");
        return 0;
    }
}
