using NVorbis;
using Reclave.Audio;
using Reclave.Formats.Sounds;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// ReviewV9, found fixing muse-2: NVorbis 0.10.4 trims a stream's end packet to its granule
/// position, and a granule below the samples it has already returned made its ReadSamples loop
/// forever - eight bytes of a wave held the precache or the music thread.
/// </summary>
public sealed class VorbisEndTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    // MonoOgg decodes to 1408 samples untrimmed; its end page says 1102, and NVorbis has returned
    // more than 800 of them when it takes the end packet. A granule past the stream trims nothing.
    [Theory]
    [InlineData(1102L, 1102)]
    [InlineData(1000L, 1000)]
    [InlineData(800L, 800)]
    [InlineData(100L, 100)]
    [InlineData(0L, 0)]
    [InlineData(-1L, 0)]
    [InlineData(5000L, 1408)]
    [InlineData(long.MaxValue, 1408)]
    public async Task AStaticWaveEndsAtItsEndGranule(long granule, int frames)
    {
        var ogg = WithEndGranule(Convert.FromBase64String(SoundSystemTests.MonoOgg), granule);
        using var effect = await Task.Run(() => SoundSystem.Decode(ogg, 1)).WaitAsync(Patience);
        if (frames == 0)
        {
            Assert.Null(effect);
            return;
        }

        Assert.NotNull(effect);
        Assert.Equal(frames * 1000.0 / 22050, effect.Duration.TotalMilliseconds, 1);
    }

    [Fact]
    public async Task AStreamedWaveEndsAtItsEndGranuleEachPass()
    {
        var ogg = WithEndGranule(Convert.FromBase64String(SoundSystemTests.MonoOgg), 800);
        var path = Path.Combine(Path.GetTempPath(), "reclave-end-granule-" + Guid.NewGuid() + ".xwc");
        File.WriteAllBytes(path, [.. new byte[WaveInfo.StreamOffset], .. ogg]);
        try
        {
            var wave = new WaveInfo("end", 0, WaveInfo.StreamOffset + ogg.Length, 800, (22050u << 14) | (1u << 6) | 2u);
            var once = await Collect(new PcmStream(path, wave, 1, loop: false));
            Assert.Equal(800 * 2, once.Count);

            // A loop restarts at each pass's end: its 16-bit PCM repeats every 800 frames.
            var looped = await Collect(new PcmStream(path, wave, 1, loop: true));
            Assert.True(looped.Count > 3 * 800 * 2, $"{looped.Count} bytes of three passes");
            Assert.Equal(once, looped[..once.Count]);
            for (var at = once.Count; at < looped.Count; at++) { Assert.Equal(looped[at - once.Count], looped[at]); }
        }
        finally
        {
            File.Delete(path);
        }

        static async Task<List<byte>> Collect(PcmStream stream)
        {
            var bytes = new List<byte>();
            await Task.Run(() =>
            {
                while (!stream.Completed && stream.Loops < 3)
                {
                    stream.Decode();
                    while (stream.Ready.TryDequeue(out var pcm)) { bytes.AddRange(pcm); }
                }
            }).WaitAsync(Patience);
            stream.CloseReader();
            Assert.Null(stream.Error);
            return bytes;
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(100)]
    [InlineData(4096)]
    public void ASoundStreamReadsAsVorbisReaderReadsIt(int frames)
    {
        // The end cut falls inside a read of any length, of whole frames of three channels too;
        // the stream repeated is three pages.
        var mono = Convert.FromBase64String(SoundSystemTests.MonoOgg);
        foreach (var ogg in new[] { mono, SoundSystemTests.RepeatedAudio(mono, 3), Convert.FromBase64String(SoundSystemTests.ThreeChannelOgg) })
        {
            using var reader = new VorbisReader(new MemoryStream(ogg), true);
            using var end = new VorbisEnd(new MemoryStream(ogg), true);
            Assert.Equal((reader.Channels, reader.SampleRate, reader.TotalSamples), (end.Channels, end.SampleRate, end.TotalSamples));
            Assert.Equal(Samples(reader.ReadSamples, frames), Samples(end.ReadSamples, frames));
        }

        static List<float> Samples(Func<float[], int, int, int> read, int frames)
        {
            var samples = new List<float>();
            var buffer = new float[frames];
            int count;
            while ((count = read(buffer, 0, buffer.Length)) > 0) { samples.AddRange(buffer.AsSpan(0, count)); }
            return samples;
        }
    }

    [Fact]
    public void AStreamWithoutVorbisIsRefusedAsVorbisReaderRefusesIt()
    {
        Assert.Throws<ArgumentException>(() => new VorbisEnd(new MemoryStream(new byte[100]), true));
    }

    private static byte[] WithEndGranule(byte[] ogg, long granule)
    {
        var copy = (byte[])ogg.Clone();
        var end = 0;
        for (var at = 0; at < copy.Length;)
        {
            end = at;
            var segments = copy[at + 26];
            at += 27 + segments;
            for (var i = 0; i < segments; i++) { at += copy[end + 27 + i]; }
        }

        var size = copy.Length - end;
        BitConverter.TryWriteBytes(copy.AsSpan(end + 6), granule);
        SoundSystemTests.Recrc(copy.AsSpan(end, size));
        return copy;
    }
}
