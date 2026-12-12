using System.Text;
using Reclave.Formats.Sounds;
using Xunit;

namespace Reclave.Formats.Tests;

/// <summary>
/// #102: a malformed .xwc is InvalidDataException on open or on reading a wave - never
/// ArgumentOutOfRange, Overflow or an allocation by a bad count - and the catalog reports the
/// containers it skips instead of dropping them silently.
/// </summary>
public sealed class WaveContainerTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "reclave-xwc-" + Guid.NewGuid().ToString("N"));

    public WaveContainerTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Open_ReadsTheBaseContainer()
    {
        // The container every negative test below spoils in one place.
        var image = Container();
        var container = WaveContainer.Open(Write(image));

        Assert.Equal(["A", "B"], container.Waves.Select(wave => wave.Name));
        Assert.Equal(2, container.Waves[1].Channels);
        var sound = Assert.Single(container.Sounds);
        Assert.Equal("snd", sound.Name);
        Assert.Equal(["A", "B"], sound.Waves);
        Assert.Equal(image[36..48], container.ReadVorbis(container.Waves[0]));
    }

    [Fact]
    public void Open_PadsTheCharactersOfAWideName()
    {
        // ReviewV9 F9-12: one UTF-16 character takes four characters, 8 bytes, before the next record.
        byte[] info = [.. Ints(0, 48, unchecked((int)0x80000001)), .. Encoding.Unicode.GetBytes("A   "), .. WaveRecord(48, 40, "B")];

        Assert.Equal(["A", "B"], WaveContainer.Open(Write(Container(waveInfo: info))).Waves.Select(wave => wave.Name));
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(-1)]
    [InlineData(3)]
    public void Open_RejectsAWaveCountPastItsData(int count)
    {
        AssertInvalid(Container(waveCount: count));
    }

    [Fact]
    public void Open_RejectsAWaveDescShorterThanTheWaves()
    {
        AssertInvalid(Container(waveDesc: Desc()[..8]));
    }

    [Theory]
    [InlineData(0x7FFFFFFFu)]
    [InlineData(0xC0000000u)]
    [InlineData(0x80000005u)]
    [InlineData(5u)]
    public void Open_RejectsAStringPastItsRecord(uint header)
    {
        // The second wave's name: a length past the record, or a UTF-16 one that doubles past int.
        byte[] info = [.. WaveRecord(0, 48, "A"), .. Ints(48, 40), .. Ints((int)header), .. "B   "u8];

        AssertInvalid(Container(waveInfo: info));
    }

    [Theory]
    [InlineData(-1, 48)]
    [InlineData(0, 35)]
    [InlineData(0, -1)]
    [InlineData(0, int.MaxValue)]
    [InlineData(int.MaxValue, 48)]
    public void Open_RejectsAWaveOutsideTheFile(int offset, int size)
    {
        AssertInvalid(Container(waveInfo: [.. WaveRecord(0, 48, "A"), .. WaveRecord(offset, size, "B")]));
    }

    [Theory]
    [InlineData(-1, 48)]
    [InlineData(0, 10)]
    [InlineData(0, int.MaxValue)]
    [InlineData(int.MaxValue, 48)]
    public void ReadVorbis_RejectsARecordOutsideTheFile(int offset, int size)
    {
        var container = WaveContainer.Open(Write(Container()));

        Assert.Throws<InvalidDataException>(() => container.ReadVorbis(new WaveInfo("w", offset, size, 0, 0)));
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(-1)]
    [InlineData(2)]
    public void Open_RejectsASoundCountPastItsData(int count)
    {
        AssertInvalid(Container(soundCount: count));
    }

    [Fact]
    public void Open_RejectsASoundWaveCountPastItsData()
    {
        var sound = Sound("snd", "A", "B");
        sound[12] = 0xFF;
        sound[13] = 0xFF;

        AssertInvalid(Container(sounds: sound));
    }

    [Fact]
    public void Open_RejectsASoundCutBeforeItsParameters()
    {
        AssertInvalid(Container(sounds: Sound("snd", "A", "B")[..^1]));
    }

    [Fact]
    public void Open_RejectsAnOldSoundVersion()
    {
        var sound = Sound("snd", "A", "B");
        sound[0] = 0x01;

        var error = Assert.Throws<InvalidDataException>(() => WaveContainer.Open(Write(Container(sounds: sound))));
        Assert.Contains("Old wavecontainers", error.Message, StringComparison.Ordinal);
    }

    // Any cut or spoiled byte of the catalog opens or is bad data, and every wave of what opens
    // reads or is bad data; nothing else escapes.
    [Theory]
    [InlineData("WAVEINFO")]
    [InlineData("WAVEDESC")]
    [InlineData("SFXDESC")]
    public void Open_DamagedCatalogIsInvalidDataOnly(string entry)
    {
        var full = entry switch { "WAVEINFO" => Info(), "WAVEDESC" => Desc(), _ => Sound("snd", "A", "B") };
        byte[] Build(byte[] data) => entry switch
        {
            "WAVEINFO" => Container(waveInfo: data),
            "WAVEDESC" => Container(waveDesc: data),
            _ => Container(sounds: data),
        };

        for (var length = 0; length < full.Length; length++)
        {
            OpensOrRejects(Build(full[..length]));
        }

        for (var at = 0; at < full.Length; at++)
        {
            foreach (var value in new byte[] { 0x80, 0xFF })
            {
                var spoiled = full.ToArray();
                spoiled[at] = value;
                OpensOrRejects(Build(spoiled));
            }
        }
    }

    [Fact]
    public void Load_ReportsTheContainerItSkips()
    {
        Write(Container(), "a.xwc");
        var broken = Write(Container(waveCount: int.MaxValue), "b.xwc");
        var log = new List<string>();

        var catalog = SoundCatalog.Load(_directory, log.Add);

        Assert.Single(catalog.Containers);
        var failure = Assert.Single(catalog.Failures);
        Assert.Contains(broken, failure, StringComparison.Ordinal);
        Assert.Equal([failure], log);
        Assert.NotNull(catalog.Find("snd"));
    }

    private void AssertInvalid(byte[] image)
    {
        var path = Write(image);
        Assert.Throws<InvalidDataException>(() => WaveContainer.Open(path));
    }

    private void OpensOrRejects(byte[] image)
    {
        var path = Write(image);
        try
        {
            var container = WaveContainer.Open(path);
            foreach (var wave in container.Waves)
            {
                try
                {
                    container.ReadVorbis(wave);
                }
                catch (InvalidDataException)
                {
                }
            }
        }
        catch (InvalidDataException)
        {
        }
    }

    private string Write(byte[] image, string name = "test.xwc")
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllBytes(path, image);
        return path;
    }

    // VERSION 3, WAVEDATA, WAVEINFO and WAVEDESC for two waves, SFXDESC with one sound of both.
    // The waves' records lie in the file's first 88 bytes, inside any image built here.
    private static byte[] Container(byte[]? waveInfo = null, byte[]? waveDesc = null, byte[]? sounds = null, int waveCount = 2, int soundCount = 1) =>
        DataFileBuilder.Build(
            true,
            TestNode.Leaf("VERSION", [], userData0: 3),
            TestNode.Leaf("WAVEDATA", new byte[64], userData0: waveCount),
            TestNode.Leaf("WAVEINFO", waveInfo ?? Info(), userData0: waveCount),
            TestNode.Leaf("WAVEDESC", waveDesc ?? Desc(), userData0: waveCount),
            TestNode.Leaf("SFXDESC", sounds ?? Sound("snd", "A", "B"), userData0: soundCount));

    private static byte[] Info() => [.. WaveRecord(0, 48, "A"), .. WaveRecord(48, 40, "B")];

    // 22050 Hz, 16 bit: mono, then stereo.
    private static byte[] Desc() => Ints(100, 0x15888840, 200, 0x15888880);

    private static byte[] WaveRecord(int offset, int size, string name) => [.. Ints(offset, size), .. CStr(name)];

    private static byte[] Sound(string name, params string[] waves) =>
        [.. Ints(0x102), .. CStr(name), .. BitConverter.GetBytes((ushort)waves.Length), .. waves.SelectMany(CStr), .. new byte[15]];

    // CStr: the length, then the characters padded with spaces to a multiple of 4.
    private static byte[] CStr(string text) =>
        [.. Ints(text.Length), .. Encoding.Latin1.GetBytes(text.PadRight((text.Length + 3) & ~3))];

    private static byte[] Ints(params int[] values) => [.. values.SelectMany(BitConverter.GetBytes)];
}
