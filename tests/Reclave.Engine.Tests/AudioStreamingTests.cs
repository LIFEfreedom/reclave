using Reclave.Audio;
using Reclave.Formats.Sounds;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>R1 (#148): битая волна гасит голос, а не процесс — поток с неверным форматом даёт
/// Error и Completed, а поток звука продолжает обслуживать остальные потоки.</summary>
public sealed class AudioStreamingTests
{
    [Fact]
    public void CorruptStreamSetsErrorAndCompletes()
    {
        var path = Path.Combine(Path.GetTempPath(), "enclave-bad-wave-" + Guid.NewGuid() + ".xwc");
        try
        {
            File.WriteAllBytes(path, new byte[100]);
            // Смещение далеко за концом файла: WaveSlice бросает InvalidDataException.
            var stream = new PcmStream(path, new WaveInfo("bad", 1_000_000, 100, 0, 0), 1, loop: false);
            var error = Record.Exception(() => stream.Decode());
            Assert.Null(error);
            Assert.True(stream.Completed);
            Assert.NotNull(stream.Error);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void WorkerSurvivesPoisonStreamsAndServesNext()
    {
        var path = Path.Combine(Path.GetTempPath(), "enclave-bad-wave-" + Guid.NewGuid() + ".xwc");
        try
        {
            File.WriteAllBytes(path, new byte[100]);
            using var worker = new PcmStreamingWorker();
            var first = worker.Open(path, new WaveInfo("bad", 1_000_000, 100, 0, 0), 1, loop: false);
            var second = worker.Open(path, new WaveInfo("bad", 1_000_000, 100, 0, 0), 1, loop: false);
            Assert.True(SpinWait.SpinUntil(() => first.Completed && second.Completed, TimeSpan.FromSeconds(10)));
            Assert.NotNull(first.Error);
            Assert.NotNull(second.Error);
            Assert.Empty(first.Ready);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void CorruptWaveReadReturnsNullAndLogsOnce()
    {
        var log = new List<string>();
        Assert.Null(SoundSystem.TryReadVorbis(() => throw new InvalidDataException("битая волна"), log.Add));
        var entry = Assert.Single(log);
        Assert.Contains("битая волна", entry, StringComparison.Ordinal);
        Assert.Null(SoundSystem.TryReadVorbis(() => throw new EndOfStreamException(), _ => { }));
        Assert.Equal(new byte[] { 7 }, SoundSystem.TryReadVorbis(() => new byte[] { 7 }, log.Add));
        Assert.Single(log);
    }

    // #148: an exception the decoder's own filter does not know (a negative stretch
    // makes the PCM size negative: OverflowException) must still only silence the
    // voice — the worker thread lives and serves the next stream. The valid wave is
    // a hand-built minimal Vorbis stream (one VQ book, Floor0, Residue0, Mapping0).
    [Fact]
    public void WorkerSurvivesAnExceptionTheDecoderFilterDoesNotKnow()
    {
        var path = Path.Combine(Path.GetTempPath(), "enclave-valid-wave-" + Guid.NewGuid() + ".xwc");
        try
        {
            var bytes = ValidWaveStream();
            var file = new byte[WaveInfo.StreamOffset + bytes.Length];
            bytes.CopyTo(file, WaveInfo.StreamOffset);
            File.WriteAllBytes(path, file);
            using var worker = new PcmStreamingWorker();
            var wave = new WaveInfo("valid", 0, file.Length, 64, (22050u << 14) | (1u << 6));
            var poison = worker.Open(path, wave, -1, loop: false);
            var next = worker.Open(path, new WaveInfo("bad", 1_000_000, 100, 0, 0), 1, loop: false);
            Assert.True(SpinWait.SpinUntil(() => poison.Completed && next.Completed, TimeSpan.FromSeconds(10)));
            Assert.NotNull(poison.Error);
            Assert.Contains("valid", poison.Error, StringComparison.Ordinal);
            Assert.Contains(".xwc", poison.Error, StringComparison.Ordinal);
            Assert.NotNull(next.Error);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // A minimal valid Vorbis stream: one mono channel at 22050 Hz, a VQ book,
    // Floor0, Residue0 and Mapping0, two silent audio packets (64 samples).
    private static byte[] ValidWaveStream()
    {
        var stream = new List<byte>();
        stream.AddRange(OggPage(2, 0, 0, [IdHeader(), CommentHeader(), SetupHeader()]));
        stream.AddRange(OggPage(0, 1, 64, [AudioPacket(), AudioPacket()]));
        stream.AddRange(OggPage(4, 2, 64));
        return [.. stream];
    }

    private static byte[] IdHeader()
    {
        using var bytes = new MemoryStream();
        bytes.Write("\x01vorbis"u8);
        bytes.Write(BitConverter.GetBytes(0u));
        bytes.WriteByte(1);
        bytes.Write(BitConverter.GetBytes(22050u));
        bytes.Write(new byte[12]);
        bytes.WriteByte(0x66);
        bytes.WriteByte(1);
        return bytes.ToArray();
    }

    private static byte[] CommentHeader()
    {
        using var bytes = new MemoryStream();
        bytes.Write("\x03vorbis"u8);
        bytes.Write(BitConverter.GetBytes(0));
        bytes.Write(BitConverter.GetBytes(0));
        bytes.WriteByte(1);
        return bytes.ToArray();
    }

    private static byte[] SetupHeader()
    {
        var bits = new BitWriter();
        bits.Write(0, 8); // one codebook
        bits.Write(0x564342, 24);
        bits.Write(1, 16); // dimensions
        bits.Write(2, 24); // entries
        bits.Write(0, 1); // unordered
        bits.Write(0, 1); // non-sparse
        bits.Write(0, 5); bits.Write(0, 5); // codeword lengths 1, 1
        bits.Write(1, 4); // lookup type 1 (Floor0 needs a VQ book)
        bits.Write(0, 32); bits.Write(0, 32); // minimum, delta
        bits.Write(0, 4); // value bits 1
        bits.Write(0, 1); // no sequence
        bits.Write(0, 1); bits.Write(0, 1); // two multipliers
        bits.Write(0, 6); bits.Write(0, 16); // one time
        bits.Write(0, 6); bits.Write(0, 16); // one floor, type 0
        bits.Write(1, 8); bits.Write(22050, 16); bits.Write(256, 16);
        bits.Write(8, 6); bits.Write(0, 8); bits.Write(0, 4); bits.Write(0, 8);
        bits.Write(0, 6); bits.Write(0, 16); // one residue, type 0
        bits.Write(0, 24); bits.Write(64, 24); bits.Write(1, 24);
        bits.Write(0, 6); bits.Write(0, 8); bits.Write(0, 3); bits.Write(0, 1);
        bits.Write(0, 6); bits.Write(0, 16); // one mapping, type 0
        bits.Write(0, 1); bits.Write(0, 1); bits.Write(0, 2); // one submap, no coupling
        bits.Write(0, 8); bits.Write(0, 8); bits.Write(0, 8); // time, floor, residue 0
        bits.Write(0, 6); // one mode
        bits.Write(0, 1); bits.Write(0, 16); bits.Write(0, 16); bits.Write(0, 8);
        bits.Write(1, 1); // framing
        using var bytes = new MemoryStream();
        bytes.Write("\x05vorbis"u8);
        bytes.Write(bits.Done);
        return bytes.ToArray();
    }

    private static byte[] AudioPacket()
    {
        var bits = new BitWriter();
        bits.Write(0, 1); // audio packet, mode 0
        bits.Write(100, 8); // Floor0 amplitude: the channel executes
        for (var i = 0; i < 512; i++) { bits.Write(0, 1); }
        return bits.Done;
    }

    private static byte[] OggPage(byte type, int sequence, long granule, params byte[][] packets)
    {
        var segments = new List<byte>();
        foreach (var packet in packets)
        {
            var left = packet.Length;
            while (left >= 255) { segments.Add(255); left -= 255; }
            segments.Add((byte)left);
        }

        using var bytes = new MemoryStream();
        bytes.Write("OggS"u8);
        bytes.WriteByte(0);
        bytes.WriteByte(type);
        bytes.Write(BitConverter.GetBytes(granule));
        bytes.Write(BitConverter.GetBytes(1));
        bytes.Write(BitConverter.GetBytes(sequence));
        var crcAt = (int)bytes.Position;
        bytes.Write(new byte[4]);
        bytes.WriteByte((byte)segments.Count);
        bytes.Write(segments.ToArray());
        foreach (var packet in packets) { bytes.Write(packet); }
        var page = bytes.ToArray();
        BitConverter.GetBytes(OggCrc(page)).CopyTo(page, crcAt);
        return page;
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var value = i << 24;
            for (var bit = 0; bit < 8; bit++) { value = (value & 0x80000000) != 0 ? (value << 1) ^ 0x04c11db7 : value << 1; }
            table[i] = value;
        }

        return table;
    }

    private static uint OggCrc(byte[] data)
    {
        uint crc = 0;
        foreach (var value in data) { crc = (crc << 8) ^ CrcTable[((crc >> 24) ^ value) & 0xff]; }
        return crc;
    }

    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = [];
        private int _used;

        public void Write(ulong value, int count)
        {
            for (var i = 0; i < count; i++)
            {
                if (_used == 0) { _bytes.Add(0); }
                if (((value >> i) & 1) != 0) { _bytes[^1] |= (byte)(1 << _used); }
                _used = (_used + 1) % 8;
            }
        }

        public byte[] Done => [.. _bytes];
    }

}
