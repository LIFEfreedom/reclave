using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Reclave.Audio;
using Reclave.Formats.Sounds;
using Vector3 = System.Numerics.Vector3;

namespace Reclave.XdfDump;

internal static partial class Program
{
    /// <summary>Нативные reopen/ошибка/остановленные источники; аппаратный disconnect не имитируется.</summary>
    [DynamicDependency(DynamicallyAccessedMemberTypes.NonPublicFields, typeof(SoundEffect))]
    private static unsafe int AudioDeviceCheck(string directory, string[] options)
    {
        if (options.Any(option => option is not ("--cold-state" or "--expect-unavailable")))
        { throw new InvalidDataException("Неизвестный параметр audio-device-check."); }
        if (options.Contains("--cold-state", StringComparer.Ordinal))
        {
            var state = typeof(SoundEffect).GetField("_systemState", BindingFlags.NonPublic | BindingFlags.Static)!;
            state.SetValue(null, Enum.ToObject(state.FieldType, 2));
        }
        using var sound = new SoundSystem(SoundCatalog.Load(directory), _ => "SND:CSD01_02") { Log = Console.WriteLine, Volume = 0, MusicVolume = 0 };
        var device = sound.Device;
        if (options.Contains("--expect-unavailable", StringComparer.Ordinal))
        {
            device.Update();
            var attempts = device.Attempts;
            for (var i = 0; i < 100; i++) { device.Update(); sound.PlayUi("imp_water02b"); }
            Check(!device.Available && attempts == device.Attempts, "Отсутствие устройства/ограничение повторов");
            Thread.Sleep(1100); device.Update();
            Check(!device.Available && device.Attempts == attempts + 1, "Повтор инициализации");
            Console.WriteLine($"Audio device unavailable: PASS; attempts={device.Attempts}; hardware=false.");
            return 0;
        }
        Check(device.Update(), "Нет реального аудиоустройства для программного стенда");
        var path = Path.Combine(AppContext.BaseDirectory, "openal.dll");
        if (!File.Exists(path)) { path = Path.Combine(AppContext.BaseDirectory, "runtimes", "win-x64", "native", "openal.dll"); }
        var library = NativeLibrary.Load(path);
        try
        {
            var context = (delegate* unmanaged[Cdecl]<nint>)NativeLibrary.GetExport(library, "alcGetCurrentContext");
            var makeCurrent = (delegate* unmanaged[Cdecl]<nint, byte>)NativeLibrary.GetExport(library, "alcMakeContextCurrent");
            var stop = (delegate* unmanaged[Cdecl]<int, void>)NativeLibrary.GetExport(library, "alSourceStop");
            var sourceInteger = (delegate* unmanaged[Cdecl]<int, int, int, void>)NativeLibrary.GetExport(library, "alSourcei");
            var sourceRead = (delegate* unmanaged[Cdecl]<int, int, int*, void>)NativeLibrary.GetExport(library, "alGetSourcei");
            var originalContext = context();
            Check(makeCurrent(0) != 0 && context() == 0, "Снятие текущего контекста");
            Check(device.Update() && context() == originalContext, "Повторная привязка живого контекста");
            using var effect = new SoundEffect(new byte[16000 * 2 * 8], 16000, AudioChannels.Mono);
            using var playing = effect.CreateInstance();
            using var paused = effect.CreateInstance();
            using var finished = effect.CreateInstance();
            using var pcm = new DynamicSoundEffectInstance(16000, AudioChannels.Mono);
            foreach (var voice in new SoundEffectInstance[] { playing, paused, finished, pcm })
            { voice.Volume = 0; device.Track(voice); }
            playing.IsLooped = true; paused.IsLooped = true;
            playing.Play(); paused.Play(); paused.Pause(); finished.Play(); finished.Stop();
            sourceInteger(DeviceCheckSourceId(playing), 0x1025, 16000);
            pcm.SubmitBuffer(new byte[16000 * 2 * 2]); pcm.Play();
            sound.PlayMusic("Enclavemain", "", false);
            sound.Speak(10, 1, new Vector3(0, 30, 0));
            sound.Loop(11, 0, 1, new Vector3(0, -30, 0));
            var ready = Stopwatch.StartNew();
            while (sound.MusicPlayingVoices != 1 || sound.SubmittedBuffers < 6)
            {
                FrameworkDispatcher.Update(); sound.Update(Vector3.Zero, Vector3.UnitX); Thread.Sleep(10);
                Check(ready.Elapsed.TotalSeconds < 8, "Подготовка исходных потоков");
            }
            var starts = sound.MusicStarts;
            var recoveries = device.Recoveries;
            var voiceCount = sound.Voices;
            for (var cycle = 0; cycle < 10; cycle++)
            {
                device.Capture();
                Check(!device.Reopen("reclave-invalid-output-issue89"), "Несуществующий выход принят");
                Check(context() == originalContext && playing.State == SoundState.Playing && paused.State == SoundState.Paused,
                    "Ошибка смены выхода разрушила контекст/паузы");
                // Только последствия остановки источников. Это не физическая потеря устройства.
                stop(DeviceCheckSourceId(playing)); stop(DeviceCheckSourceId(paused)); stop(DeviceCheckSourceId(pcm));
                FrameworkDispatcher.Update(); // Штатный пул освобождает static source, очередь — processed PCM.
                Check(device.Reopen(), "Повторное открытие системного выхода");
                Check(context() == originalContext, "Контекст пересоздан");
                Check(playing.State == SoundState.Playing && paused.State == SoundState.Paused && finished.State == SoundState.Stopped,
                    "Потеря состояния или воскрешение завершённого голоса");
                int offset;
                sourceRead(DeviceCheckSourceId(playing), 0x1025, &offset);
                Check(offset >= 16000, "Статическая волна началась заново");
                if (pcm.PendingBufferCount == 0) { pcm.SubmitBuffer(new byte[16000 * 2 * 2]); }
                int nativeState;
                sourceRead(DeviceCheckSourceId(pcm), 0x1010, &nativeState);
                Check(nativeState == 0x1012, "PCM остался stopped при managed Playing");
                sound.Update(Vector3.Zero, Vector3.UnitX);
                Check(sound.MusicStarts == starts && sound.MusicPlayingVoices == 1 && sound.Voices == voiceCount,
                    "Дублирование музыки/эффектов/потоков");
                Console.WriteLine($"Audio cycle={cycle + 1}; contextSame=true; voices={sound.Voices}; music={sound.MusicPlayingVoices}; offset={offset}; pcmPlaying=true.");
            }
            Check(device.Recoveries == recoveries + 10, "Счётчик успешных reopen");
            playing.Dispose(); paused.Dispose(); finished.Dispose(); pcm.Dispose(); device.Capture();
            sound.BeginWorld(); sound.StopAll(); sound.StopMusic(false); sound.Update(Vector3.Zero, Vector3.UnitX);
            device.Capture();
            Check(device.TrackedVoices == 0 && sound.Voices == 0 && sound.MusicVoices == 0, "Утечка после остановки/смены мира");
            Console.WriteLine($"Audio device: PASS; cycles=10; rejected=10; tracked=0; submitted={sound.SubmittedBuffers}; hardware=false.");
        }
        finally { NativeLibrary.Free(library); }
        return 0;
        static void Check(bool valid, string message) { if (!valid) { throw new InvalidDataException(message); } }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "SourceId")]
    private static extern ref int DeviceCheckSourceId(SoundEffectInstance voice);
}
