using Reclave.Formats.Registry;
using Reclave.Media;
using Reclave.Diagnostics;
using Reclave.Formats.Videos;
using System.Diagnostics;
using System.Security.Cryptography;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int VideoDecodeCheck(string path, string ffmpeg)
    {
        var count = 0; long pcmBytes = 0; long nonzero = 0;
        string? first = null, last = null;
        using var pcmHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using (var decoder = new BinkDecoder(ffmpeg, path))
        {
            var timer = Stopwatch.StartNew();
            while (!decoder.VideoFinished || !decoder.AudioFinished)
            {
                if (timer.Elapsed.TotalSeconds > 180) { throw new TimeoutException("Декодирование заняло более 180 секунд."); }
                if (decoder.Error is { } error) { throw new InvalidDataException(error); }
                if (decoder.VideoQueued > 3 || decoder.AudioQueued > 3) { throw new InvalidDataException("Превышен предел очереди."); }
                if (decoder.TakeVideo(out var frame))
                {
                    try
                    {
                        var hash = Convert.ToHexString(SHA256.HashData(frame.Bytes.AsSpan(0, frame.Count)));
                        first ??= hash; last = hash; count++;
                    }
                    finally { BinkDecoder.ReturnVideo(frame); }
                }
                if (decoder.TakeAudio(out var pcm))
                {
                    pcmHash.AppendData(pcm.Bytes, 0, pcm.Count); pcmBytes += pcm.Count;
                    foreach (var value in pcm.Bytes.AsSpan(0, pcm.Count)) { if (value != 0) { nonzero++; } }
                }
                Thread.Sleep(1);
            }
            if (decoder.Error is { } finalError) { throw new InvalidDataException(finalError); }
            if (count != decoder.Info.Frames || count == 0 || decoder.AudioTrack is not null && (pcmBytes == 0 || nonzero == 0))
            { throw new InvalidDataException("Неполный набор кадров или пустой звук."); }
            Console.WriteLine($"Decode: frames={count}, {decoder.Info.Width}x{decoder.Info.Height}, audioID={decoder.AudioTrack?.Id}, PCM={pcmBytes}, nonzero={nonzero}, seconds={timer.Elapsed.TotalSeconds:F2}");
            Console.WriteLine($"SHA256 first={first}, last={last}, PCM={Convert.ToHexString(pcmHash.GetHashAndReset())}");
        }
        // Очереди намеренно не сливаются: Dispose должен снять ожидание stdout/Add и завершить своих детей.
        int[] processes;
        using (var decoder = new BinkDecoder(ffmpeg, path))
        {
            processes = [.. decoder.ProcessIds];
            var timer = Stopwatch.StartNew();
            while (decoder.VideoQueued < 3 && decoder.Error is null && timer.Elapsed.TotalSeconds < 10) { Thread.Sleep(10); }
            if (decoder.Error is { } error) { throw new InvalidDataException(error); }
            if (decoder.VideoQueued != 3) { throw new InvalidDataException("Очередь кадров не заполнилась для проверки отмены."); }
        }
        foreach (var id in processes)
        {
            try
            {
                using var process = Process.GetProcessById(id);
                if (!process.HasExited) { throw new InvalidDataException("Декодер остался после Dispose: " + id); }
            }
            catch (ArgumentException) { }
        }
        Console.WriteLine("Dispose: заполненные очереди закрыты, дочерние процессы завершены.");
        return 0;
    }

    private static int VideoCheck(string directory)
    {
        var videos = Path.Combine(directory, "Videos");
        var count = 0; var audible = 0; var idOne = 0; var tracks = 0; var subtitles = 0; var books = 0; var repaired = 0;
        foreach (var path in Directory.EnumerateFiles(videos, "*.bik"))
        {
            var info = BinkInfo.Load(path); count++; tracks += info.Audio.Count;
            if (info.SelectAudio(1) is { } selected) { audible++; if (selected.Id == 1) { idOne++; } }
        }
        foreach (var path in Directory.EnumerateFiles(videos, "*.xrg"))
        {
            var book = new StorybookData(RegistryText.Load(path)); books++; subtitles += book.Subtitles.Count;
            if (!File.Exists(Path.Combine(videos, book.Video + ".bik"))) { throw new InvalidDataException("Нет видео: " + book.Video); }
            if (book.RepairedDecimal) { repaired++; }
        }
        Console.WriteLine($"Video: {count} Bink1, со звуком {audible}, дорожек {tracks}, выбран ID1 {idOne}; сторибуков {books}, субтитров {subtitles}, исправлений десятичного времени {repaired}.");
        return 0;
    }
}
