using NVorbis.Contracts;
using NVorbis.Ogg;

namespace Reclave.Audio;

/// <summary>
/// An Ogg Vorbis stream decoded by NVorbis, its end cut here instead of in the decoder. NVorbis
/// 0.10.4 (0.10.5 alike) trims the end packet to its granule position in
/// StreamDecoder.ReadNextPacket; a granule below the samples it has already returned puts the
/// packet's end before its start, and StreamDecoder.Read loops forever without reading - eight
/// bytes of a wave (MonoOgg's end granule 800 instead of 1102) held the precache or the music
/// thread. Here the end packet reaches the decoder without its granule, so nothing is trimmed
/// and the stream still ends at it; <see cref="ReadSamples"/> ends the samples where the trim
/// would have, at the granule on the decoder's own sample clock.
/// </summary>
/// <remarks>
/// ReviewV9, found fixing muse-2. Opened as NVorbis.VorbisReader(stream, closeOnDispose) opens a
/// stream: an Ogg container, the decoder of its first logical stream, samples clipped to ±1.
/// Over the install's 2488 waves the samples are those VorbisReader gave, bit for bit.
/// </remarks>
internal sealed class VorbisEnd : IDisposable
{
    private readonly ContainerReader _container;
    private readonly bool _closeOnDispose;
    private readonly NVorbis.StreamDecoder _decoder;
    private Packets? _packets;

    /// <exception cref="ArgumentException">The stream holds no Vorbis stream NVorbis can decode.</exception>
    public VorbisEnd(Stream stream, bool closeOnDispose)
    {
        _container = new ContainerReader(stream, closeOnDispose);
        NVorbis.StreamDecoder? decoder = null;
        _container.NewStreamCallback = provider =>
        {
            if (decoder is null)
            {
                _packets = new Packets(provider);
                decoder = new NVorbis.StreamDecoder(_packets) { ClipSamples = true };
            }

            return true;
        };
        if (!_container.TryInit() || decoder is null)
        {
            _container.NewStreamCallback = null;
            _container.Dispose();
            if (closeOnDispose) { stream.Dispose(); }
            throw new ArgumentException("Could not load the specified container!", nameof(stream));
        }

        _closeOnDispose = closeOnDispose;
        _decoder = decoder;
    }

    public int Channels => _decoder.Channels;

    public int SampleRate => _decoder.SampleRate;

    /// <summary>The container's last granule position: untrusted, as the header says.</summary>
    public long TotalSamples => _decoder.TotalSamples;

    /// <summary>
    /// Up to `count` samples (rounded down to whole frames) into the buffer, as
    /// VorbisReader.ReadSamples reads them; 0 at the end of the stream, which is the end packet's
    /// granule position on the decoder's clock if the decoder has passed it.
    /// </summary>
    public int ReadSamples(float[] buffer, int offset, int count)
    {
        count -= count % _decoder.Channels;
        if (count <= 0) { return 0; }
        var read = _decoder.Read(buffer, offset, count);
        if (_packets!.EndGranule is not { } end) { return read; }
        var over = _decoder.SamplePosition - end;
        if (over < 0) { return read; }
        return (int)Math.Clamp(read - (over * _decoder.Channels), 0, read);
    }

    public void Dispose()
    {
        _decoder.Dispose();
        _container.NewStreamCallback = null;
        if (_closeOnDispose) { _container.Dispose(); }
    }

    // The stream's packets, its end packet without the granule position that would trim it.
    private sealed class Packets(IPacketProvider inner) : IPacketProvider
    {
        public long? EndGranule { get; private set; }

        public bool CanSeek => inner.CanSeek;

        public int StreamSerial => inner.StreamSerial;

        public IPacket GetNextPacket()
        {
            var packet = inner.GetNextPacket();
            if (packet is { IsEndOfStream: true, GranulePosition: { } granule }) { EndGranule ??= granule; }
            return Untrimmed(packet);
        }

        public IPacket PeekNextPacket() => Untrimmed(inner.PeekNextPacket());

        public long SeekTo(long granulePos, int preRoll, GetPacketGranuleCount getPacketGranuleCount) =>
            inner.SeekTo(granulePos, preRoll, getPacketGranuleCount);

        public long GetGranuleCount() => inner.GetGranuleCount();

        private static IPacket Untrimmed(IPacket packet) => packet is { IsEndOfStream: true } ? new EndPacket(packet) : packet;
    }

    private sealed class EndPacket(IPacket inner) : IPacket
    {
        public bool IsResync => inner.IsResync;
        public bool IsShort => inner.IsShort;
        public long? GranulePosition => null;
        public bool IsEndOfStream => true;
        public int BitsRead => inner.BitsRead;
        public int BitsRemaining => inner.BitsRemaining;
        public int ContainerOverheadBits => inner.ContainerOverheadBits;
        public ulong TryPeekBits(int count, out int bitsRead) => inner.TryPeekBits(count, out bitsRead);
        public void SkipBits(int count) => inner.SkipBits(count);
        public ulong ReadBits(int count) => inner.ReadBits(count);
        public void Done() => inner.Done();
        public void Reset() => inner.Reset();
    }
}
