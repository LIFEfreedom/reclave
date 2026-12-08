using System.Text;

namespace Reclave.Formats.Videos;

public readonly record struct BinkAudioTrack(uint Id, int StreamIndex, int SampleRate, int Channels);

/// <summary>Метаданные Bink1; пиксели/PCM декодируются FFmpeg, оригинальные файлы не преобразуются.</summary>
public sealed record BinkInfo(int Width, int Height, int Frames, uint RateNumerator, uint RateDenominator, IReadOnlyList<BinkAudioTrack> Audio)
{
    public double FrameRate => (double)RateNumerator / RateDenominator;
    public double Duration => Frames / FrameRate;
    public int FrameBytes => checked(Width * Height * 4);

    public BinkAudioTrack? SelectAudio(uint id) => Audio.FirstOrDefault(t => t.Id == id) is { StreamIndex: > 0 } chosen ? chosen
        : Audio.FirstOrDefault(t => t.Id == 0) is { StreamIndex: > 0 } fallback ? fallback : null;

    public static BinkInfo Load(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream);
    }

    public static BinkInfo Read(Stream stream)
    {
        if (!stream.CanSeek) { throw new ArgumentException("Для заголовка Bink нужен поток с длиной.", nameof(stream)); }
        try
        {
            using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
            var start = stream.Position;
            var signature = reader.ReadUInt32();
            var revision = (byte)(signature >> 24);
            if ((signature & 0xFFFFFF) != 0x4B4942 || revision is not ((byte)'b' or (byte)'f' or (byte)'g' or (byte)'h' or (byte)'i' or (byte)'k'))
            { throw new InvalidDataException("Поддерживается только контейнер Bink1."); }
            var fileSize = (long)reader.ReadUInt32() + 8;
            var frames = reader.ReadUInt32();
            var largest = reader.ReadUInt32();
            _ = reader.ReadUInt32();
            var width = reader.ReadUInt32(); var height = reader.ReadUInt32();
            var numerator = reader.ReadUInt32(); var denominator = reader.ReadUInt32();
            _ = reader.ReadUInt32();
            var tracks = reader.ReadUInt32();
            if (fileSize != stream.Length - start || frames is 0 or > 1_000_000 || largest > fileSize
                || width is 0 or > 4096 || height is 0 or > 4096 || numerator == 0 || denominator == 0
                || (double)numerator / denominator is < 0.01 or > 1000 || tracks > 256)
            { throw new InvalidDataException("Неверные размеры, частота или длина Bink."); }
            if (revision == (byte)'k') { _ = reader.ReadUInt32(); }
            var audio = new BinkAudioTrack[tracks];
            for (var i = 0; i < audio.Length; i++) { _ = reader.ReadUInt32(); }
            for (var i = 0; i < audio.Length; i++)
            {
                var rate = reader.ReadUInt16(); var flags = reader.ReadUInt16();
                if (rate == 0) { throw new InvalidDataException("Нулевая частота звука Bink."); }
                audio[i] = new BinkAudioTrack(0, i + 1, rate, (flags & 0x2000) != 0 ? 2 : 1);
            }
            for (var i = 0; i < audio.Length; i++) { audio[i] = audio[i] with { Id = reader.ReadUInt32() }; }
            var minimumOffset = stream.Position - start + frames * 4L;
            long previous = -1;
            for (var i = 0; i < frames; i++)
            {
                var offset = reader.ReadUInt32() & ~1u;
                if (offset < minimumOffset || offset >= fileSize || offset <= previous)
                { throw new InvalidDataException("Неверная таблица кадров Bink."); }
                previous = offset;
            }
            return new BinkInfo((int)width, (int)height, (int)frames, numerator, denominator, audio);
        }
        catch (EndOfStreamException e) { throw new InvalidDataException("Обрезанный заголовок Bink.", e); }
    }
}
