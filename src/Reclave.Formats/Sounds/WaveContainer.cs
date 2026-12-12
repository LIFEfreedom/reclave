using System.Buffers.Binary;
using System.Text;
using Reclave.Formats.DataFiles;

namespace Reclave.Formats.Sounds;

/// <summary>
/// A wave of a sound container (WAVEINFO and WAVEDESC, analysis/formats/xwc.md): where its record is
/// in the file, its samples per channel and its format word.
/// </summary>
public sealed record WaveInfo(string Name, int Offset, int Size, uint Samples, uint Format)
{
    /// <summary>The Ogg Vorbis stream starts this many bytes into the record.</summary>
    public const int StreamOffset = 36;

    public int Channels => (int)((Format >> 6) & 0xF);

    public int BytesPerSample => (int)((Format >> 10) & 0xF);

    public int SampleRate => (int)(Format >> 14);

    /// <summary>Played as a stream rather than decoded up front (voices, music).</summary>
    public bool IsStream => (Format & 2) != 0;
}

/// <summary>
/// A sound as levels name it (SFXDESC, CSC_SFXDesc::Read, MSystem.dll 10067410): the waves it picks
/// from at random and how it plays — distances in world units, pitch as a factor, volume and pan in
/// [0, 1], variation added upwards only.
/// </summary>
public sealed record SoundDescription(
    string Name,
    IReadOnlyList<string> Waves,
    float AttenuationMaxDistance,
    float AttenuationMinDistance,
    float PanBiasMinDistance,
    float PanBiasMaxDistance,
    int Priority,
    float Pitch,
    float PitchRandom,
    float Volume,
    float VolumeRandom,
    float PanBiasMin,
    float PanBiasMax);

/// <summary>
/// An .xwc sound container (CWaveContainer_Plain::AddXWC, MSystem.dll 10069580): the catalog of its
/// waves and sounds; wave data stays in the file until asked for.
/// </summary>
public sealed class WaveContainer
{
    private const int Version = 3;
    private const int SoundVersion = 0x102;

    private readonly Dictionary<string, int> _waves = new(StringComparer.OrdinalIgnoreCase);

    private WaveContainer(string path, WaveInfo[] waves, SoundDescription[] sounds)
    {
        Path = path;
        Waves = waves;
        Sounds = sounds;
        for (var i = waves.Length - 1; i >= 0; i--)
        {
            _waves[waves[i].Name] = i;
        }
    }

    public string Path { get; }

    public IReadOnlyList<WaveInfo> Waves { get; }

    public IReadOnlyList<SoundDescription> Sounds { get; }

    /// <summary>A wave of this container by name, ignoring case, or null.</summary>
    public WaveInfo? FindWave(string name) => _waves.TryGetValue(name, out var index) ? Waves[index] : null;

    /// <exception cref="InvalidDataException">
    /// The file is not a sound container of version 3, or its catalog is malformed: a count past its
    /// data, a record or string cut short, a wave outside the file.
    /// </exception>
    public static WaveContainer Open(string path)
    {
        using var file = DataFile.Open(path);
        if (file.Find("VERSION") is not { UserData0: Version })
        {
            throw new InvalidDataException("Old wavecontainerformat not supported.");
        }

        var info = file.Find("WAVEINFO") ?? throw new InvalidDataException("Not a valid XWC file.");
        var desc = file.Find("WAVEDESC") ?? throw new InvalidDataException("Not a valid XWC file.");
        var infoData = file.ReadData(info);
        var descData = file.ReadData(desc);
        // A wave takes at least 12 bytes of WAVEINFO (offset, size, an empty CStr) and 8 of WAVEDESC.
        Counts.CheckCount(info.UserData0, 12, infoData.Length, "WAVEINFO waves");
        Counts.CheckCount(info.UserData0, 8, descData.Length, "WAVEDESC waves");
        var waves = new WaveInfo[info.UserData0];
        var at = 0;
        for (var i = 0; i < waves.Length; i++)
        {
            var offset = Int32(infoData, at);
            var size = Int32(infoData, at + 4);
            at += 8;
            var name = ReadString(infoData, ref at);
            CheckRecord(name, offset, size, file.Length);
            var samples = BinaryPrimitives.ReadUInt32LittleEndian(descData.AsSpan(i * 8)) & 0x7FFFFFFF;
            var format = BinaryPrimitives.ReadUInt32LittleEndian(descData.AsSpan((i * 8) + 4));
            waves[i] = new WaveInfo(name, offset, size, samples, format);
        }

        var sounds = new List<SoundDescription>();
        if (file.Find("SFXDESC") is { } sfx)
        {
            var data = file.ReadData(sfx);
            // A sound takes at least 25 bytes: version, an empty name, the wave count and 15 bytes of parameters.
            Counts.CheckCount(sfx.UserData0, 25, data.Length, "SFXDESC sounds");
            at = 0;
            for (var i = 0; i < sfx.UserData0; i++)
            {
                sounds.Add(ReadSound(data, ref at));
            }
        }

        return new WaveContainer(path, waves, [.. sounds]);
    }

    /// <summary>The wave's Ogg Vorbis stream, read from the file.</summary>
    /// <exception cref="InvalidDataException">The wave's record does not lie inside the file.</exception>
    public byte[] ReadVorbis(WaveInfo wave)
    {
        using var stream = File.OpenRead(Path);
        CheckRecord(wave.Name, wave.Offset, wave.Size, stream.Length);
        stream.Position = wave.Offset + WaveInfo.StreamOffset;
        var data = new byte[wave.Size - WaveInfo.StreamOffset];
        stream.ReadExactly(data);
        return data;
    }

    private static SoundDescription ReadSound(byte[] data, ref int at)
    {
        if (Int32(data, at) != SoundVersion)
        {
            throw new InvalidDataException("Old wavecontainers not supported.");
        }

        at += 4;
        var name = ReadString(data, ref at);
        Need(data, at, 2);
        var count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
        at += 2;
        Counts.CheckCount(count, 4, data.Length - at, $"Sound '{name}' waves");
        var waves = new string[count];
        for (var i = 0; i < count; i++)
        {
            waves[i] = ReadString(data, ref at);
        }

        Need(data, at, 15);
        var span = data.AsSpan(at, 15);
        at += 15;
        return new SoundDescription(
            name,
            waves,
            BinaryPrimitives.ReadUInt16LittleEndian(span) * 16f,
            BinaryPrimitives.ReadUInt16LittleEndian(span[2..]) * 16f,
            BinaryPrimitives.ReadUInt16LittleEndian(span[4..]) * 16f,
            BinaryPrimitives.ReadUInt16LittleEndian(span[6..]) * 16f,
            span[8],
            span[9] / 32f,
            span[10] / 32f,
            span[11] / 255f,
            span[12] / 255f,
            span[13] / 255f,
            span[14] / 255f);
    }

    // CStr (MSystem.dll 1000ECAA): the length in bits 0–30, UTF-16 in bit 31, characters padded to 4.
    private static string ReadString(byte[] data, ref int at)
    {
        var header = (uint)Int32(data, at);
        at += 4;
        var wide = (header & 0x80000000) != 0;
        // In long: a UTF-16 length of 2^30 or more doubles past int.
        var length = (long)(header & 0x7FFFFFFF) * (wide ? 2 : 1);
        if (length > data.Length - at)
        {
            throw new InvalidDataException($"A string of {length} bytes runs past the end of its record.");
        }

        var bytes = (int)length;
        var text = wide ? Encoding.Unicode.GetString(data, at, bytes) : Encoding.Latin1.GetString(data, at, bytes);
        // The characters are padded, not the bytes: a UTF-16 name of one character takes 8 bytes, as in
        // AnimationSet and SurfaceBinary.
        at += (int)((((header & 0x7FFFFFFF) + 3) & ~3u) * (wide ? 2u : 1u));
        return text;
    }

    // A wave record holds the image header (StreamOffset bytes) before its Vorbis stream and lies
    // inside the file, so neither a read nor the streaming slice can run outside it.
    private static void CheckRecord(string name, int offset, int size, long fileLength)
    {
        if (offset < 0 || size < WaveInfo.StreamOffset || (long)offset + size > fileLength)
        {
            throw new InvalidDataException($"Wave '{name}': record at {offset} of {size} bytes does not fit a file of {fileLength}.");
        }
    }

    private static int Int32(byte[] data, int at)
    {
        Need(data, at, 4);
        return BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at));
    }

    private static void Need(byte[] data, int at, int length)
    {
        if (at < 0 || at > data.Length - length)
        {
            throw new InvalidDataException($"A record ends early: {length} bytes at {at} of {data.Length}.");
        }
    }
}

/// <summary>
/// Every sound container of the install (GameWorld.dll 10095700 scans the game directory): a sound
/// is found by name ignoring case, the first container that has it wins.
/// </summary>
public sealed class SoundCatalog
{
    private readonly Dictionary<string, (WaveContainer Container, SoundDescription Sound)> _sounds = new(StringComparer.OrdinalIgnoreCase);

    private SoundCatalog(IReadOnlyList<WaveContainer> containers)
    {
        Containers = containers;
        foreach (var container in containers)
        {
            foreach (var sound in container.Sounds)
            {
                _sounds.TryAdd(sound.Name, (container, sound));
            }
        }
    }

    public IReadOnlyList<WaveContainer> Containers { get; }

    /// <summary>The containers that failed to open, one line each: the path and why.</summary>
    public IReadOnlyList<string> Failures { get; private init; } = [];

    /// <summary>
    /// The containers under a directory, found recursively in name order. A broken one is skipped,
    /// not silently: its line goes to <see cref="Failures"/> and to <paramref name="log"/>.
    /// </summary>
    public static SoundCatalog Load(string directory, Action<string>? log = null)
    {
        var containers = new List<WaveContainer>();
        var failures = new List<string>();
        foreach (var path in DataPath.EnumerateFiles(directory, "*.xwc", recursive: true).Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                containers.Add(WaveContainer.Open(path));
            }
            catch (InvalidDataException e)
            {
                var failure = $"Sound container skipped: {path}: {e.Message}";
                failures.Add(failure);
                log?.Invoke(failure);
            }
        }

        return new SoundCatalog(containers) { Failures = failures };
    }

    /// <summary>A sound by its name (what follows <c>SND:</c>), or null.</summary>
    public (WaveContainer Container, SoundDescription Sound)? Find(string name) =>
        _sounds.TryGetValue(name, out var found) ? found : null;

    /// <summary>A sound by its name slice (what follows <c>SND:</c>), or null; allocates nothing.</summary>
    public (WaveContainer Container, SoundDescription Sound)? Find(ReadOnlySpan<char> name) =>
        _sounds.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out var found) ? found : null;
}
