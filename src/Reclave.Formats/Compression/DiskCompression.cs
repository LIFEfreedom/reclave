using System.Buffers.Binary;

namespace Reclave.Formats.Compression;

/// <summary>
/// The engine's packed blocks (CDiskUtil::Decompress, MCCDyn.dll 1003A8B0): LZSS whose flags,
/// match positions (low and high bits), match lengths and literals are five Huffman-coded
/// streams (CLZSS::DecompressWithHuffman 1002E910, CHuffman::Decompress 1002D880). Bits are read
/// from the least significant end of each byte. Used by COMPRESSEDCLUSTERS of .xmd models and
/// by the packed sequences of .xsa animation sets; see analysis/formats/xmd.md.
/// </summary>
public static class DiskCompression
{
    private const int HeaderSize = 0x1E;

    // Bytes of the largest unpacked block the game ships (527808), with headroom: no block
    // may ask for a bigger output, so a corrupt size can never drive a huge allocation.
    private const int MaxUnpackedSize = 1024 * 1024;

    /// <summary>
    /// ReviewV5 #259 (F5-2): the budget of unpacked bytes for one file, as a multiple of
    /// its packed size. Game blocks expand at most 6.55x (measured over the install); 16x
    /// keeps a corrupt file of many small blocks from adding up to gigabytes. ReviewV7
    /// F7-7: the base differs by caller - AnimationSet multiplies its entry's length,
    /// XmdModel the whole file's length; both share one budget across their blocks.
    /// </summary>
    public const int MaxFileExpansion = 16;

    // ReviewV6 #288 (F6-5): internal - the single-block overload hands every caller a
    // fresh 1 MB budget, silently bypassing the per-file budget the ref overload keeps.
    /// <exception cref="InvalidDataException">The block is malformed or unsupported.</exception>
    internal static byte[] Decompress(ReadOnlySpan<byte> block)
    {
        var budget = MaxUnpackedSize;
        return Decompress(block, ref budget);
    }

    /// <summary>
    /// ReviewV5 #259 (F5-2): one block of a file, taking its unpacked size from the
    /// file's <paramref name="budget"/> (see <see cref="MaxFileExpansion"/>).
    /// </summary>
    /// <exception cref="InvalidDataException">The block is malformed or unsupported.</exception>
    public static byte[] Decompress(ReadOnlySpan<byte> block, ref int budget)
    {
        if (block.Length < 6)
        {
            throw new InvalidDataException("Packed block too short.");
        }

        var size = BinaryPrimitives.ReadInt32LittleEndian(block);
        // ReviewV5 #265 (F5-4): a negative size is corrupt input, not an over-limit
        // request - it gets its own message instead of sharing the limit one.
        if (size < 0)
        {
            throw new InvalidDataException($"Unpacked size of {size} bytes is negative.");
        }

        if (size > MaxUnpackedSize)
        {
            throw new InvalidDataException($"Unpacked size of {size} bytes over the limit.");
        }

        // ReviewV5 #259 (F5-2): the file's budget pays for every block, stored ones
        // included, so many small blocks cannot add up past it.
        if (size > budget)
        {
            throw new InvalidDataException($"Unpacked size of {size} bytes over the file budget of {budget}.");
        }

        budget -= size;

        if (block[4] == 0)
        {
            return Slice(block, 5, size).ToArray();
        }

        if (block[5] == 0 || block.Length < HeaderSize)
        {
            throw new InvalidDataException("Plain LZSS blocks are not supported (none in the game).");
        }

        int windowBits = block[0x1A], lengthBits = block[0x1B], minimumMatch = block[0x1C];
        // Shifts and the window stay exact: wider counts would wrap in 1 << windowBits and
        // silently reframe the streams. The game ships 12, 7 and 3 in all its 2389 blocks
        // (analysis/formats/xmd.md); one step of headroom each (ReviewV5 #259, F5-2).
        if (windowBits > 13 || lengthBits > 8 || minimumMatch > 4)
        {
            throw new InvalidDataException("Bad LZSS parameters.");
        }

        // ReviewV9 F9-2: each stream is decoded only as long as the output can use it - a token
        // takes at most 8 bits of any stream (windowBits <= 13 splits into halves of <= 7), and
        // the output has no more tokens than bytes - and each code bit comes from the block.
        var streams = new byte[5][];
        var copy = block.ToArray();
        for (var i = 0; i < 5; i++)
        {
            var offset = BinaryPrimitives.ReadInt32LittleEndian(block[(6 + (i * 4))..]);
            streams[i] = Huffman(copy, offset, size);
        }

        var lowBits = windowBits >> 1;
        var highBits = lowBits + (windowBits & 1);
        var window = 1 << windowBits;
        var flags = new BitReader(streams[0], 0);
        var low = new BitReader(streams[1], 0);
        var high = new BitReader(streams[2], 0);
        var lengths = new BitReader(streams[3], 0);
        var literals = streams[4];
        // An output byte is a literal or comes from a match: one match flag bit expands into at
        // most maxMatch bytes, so a block can legitimately hold ~300x its size (W=12, L=7). The old
        // every-byte-costs-a-bit heuristic rejected such blocks (game data peaks at 6.55x with
        // 1.22x headroom); only a size no flag stream could produce is impossible for the format.
        var maxMatch = ((1L << lengthBits) - 1) + minimumMatch;
        var matched = (long)size - literals.Length;
        if (matched > 0 && (maxMatch <= 0 || (matched - 1) / maxMatch >= (long)streams[0].Length * 8))
        {
            throw new InvalidDataException("Unpacked size out of proportion.");
        }

        var output = new byte[size];
        int written = 0, literal = 0, filled = 0;
        while (written < size)
        {
            if (flags.Bit() == 0)
            {
                output[written++] = literal < literals.Length ? literals[literal++] : throw new InvalidDataException("Literals run out.");
                filled = Math.Min(filled + 1, window);
                continue;
            }

            var position = low.Read(lowBits) | (high.Read(highBits) << lowBits);
            var length = lengths.Read(lengthBits) + minimumMatch;
            // In long: with exact shifts nothing wraps into the checked range by accident.
            var source = (long)written - filled + position;
            // A zero length would stall the loop; overlap is fine (copied forward), reading ahead is not.
            if (length <= 0 || source < 0 || source >= written || length > size - written)
            {
                throw new InvalidDataException("Match outside the output.");
            }

            var start = (int)source;
            for (var i = 0; i < length; i++)
            {
                output[written + i] = output[start + i];
            }

            written += length;
            filled = Math.Min(filled + length, window);
        }

        return output;
    }

    // uint32 n, uint8 mode (1: Huffman, else n raw bytes); then 8 bits symbol size B, 1 bit "map"
    // (2^B presence bits follow), per present symbol a 1-bit selector, a 4- or 8-bit code length
    // minus one and the code bits from the root; then the symbols. With B != 8 the symbols are B-bit
    // fields packed from the low end of the output.
    private static byte[] Huffman(byte[] block, int offset, int size)
    {
        if (offset < 0 || offset > block.Length - 5)
        {
            throw new InvalidDataException("Huffman stream outside the block.");
        }

        var count = BinaryPrimitives.ReadInt32LittleEndian(block.AsSpan(offset));
        if (count < 0 || count > int.MaxValue - 12 || count > ((long)block.Length - offset) * 16)
        {
            throw new InvalidDataException("Bad stream size.");
        }

        if (block[offset + 4] != 1)
        {
            return Slice(block, offset + 5, count).ToArray();
        }

        // ReviewV9 F9-2: a coded stream is never longer than the unpacked block (see Decompress),
        // and its codes never run past the block's end: a code of up to 256 bits per symbol over
        // zeros past the end made a block of 1 MB cost tens of seconds for an output of 16 bytes.
        if (count > size + StreamSlack)
        {
            throw new InvalidDataException($"Stream of {count} bytes for an unpacked block of {size}.");
        }

        var bits = new BitReader(block, offset + 5, (block.Length * 8L) + StreamSlack);
        var symbolBits = bits.Read(8);
        if (symbolBits < 1 || symbolBits > 16)
        {
            throw new InvalidDataException("Bad symbol size.");
        }

        var symbols = 1 << symbolBits;
        var present = new bool[symbols];
        var hasMap = bits.Read(1) == 1;
        for (var s = 0; s < symbols; s++)
        {
            present[s] = !hasMap || bits.Read(1) == 1;
        }

        // Tree nodes: children (0 = none) and the symbol of a leaf (-1 inside).
        var zero = new List<int> { 0 };
        var one = new List<int> { 0 };
        var symbol = new List<int> { -1 };
        for (var s = 0; s < symbols; s++)
        {
            if (!present[s])
            {
                continue;
            }

            var length = ((bits.Read(1) == 0 ? bits.Read(4) : bits.Read(8)) + 1) & 0xFF;
            var node = 0;
            for (var k = 0; k < length; k++)
            {
                var children = bits.Bit() == 0 ? zero : one;
                if (children[node] == 0)
                {
                    zero.Add(0);
                    one.Add(0);
                    symbol.Add(k == length - 1 ? s : -1);
                    children[node] = symbol.Count - 1;
                }

                node = children[node];
            }
        }

        int Next(ref BitReader reader)
        {
            var node = 0;
            while (symbol[node] < 0)
            {
                node = (reader.Bit() == 0 ? zero : one)[node];
                if (node == 0)
                {
                    throw new InvalidDataException("Bad Huffman code.");
                }
            }

            return symbol[node];
        }

        var output = new byte[count + 12];
        if (symbolBits == 8)
        {
            for (var i = 0; i < count; i++)
            {
                output[i] = (byte)Next(ref bits);
            }
        }
        else
        {
            var fields = (int)Math.Round((count * 8.0 / symbolBits) + 0.5, MidpointRounding.ToEven);
            // Every packed field costs the stream at least one code bit.
            if (fields > ((long)block.Length - offset) * 8)
            {
                throw new InvalidDataException("Bad stream size.");
            }

            var position = 0;
            for (var i = 0; i < fields; i++)
            {
                var value = Next(ref bits);
                for (var k = 0; k < symbolBits; k++, position++)
                {
                    if (((value >> k) & 1) != 0)
                    {
                        output[position >> 3] |= (byte)(1 << (position & 7));
                    }
                }
            }
        }

        return output.AsSpan(0, count).ToArray();
    }

    private static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> block, int offset, int count) =>
        offset >= 0 && count >= 0 && count <= block.Length - offset ? block.Slice(offset, count) : throw new InvalidDataException("Stored data outside the block.");

    // Bytes a coded stream may hold over the unpacked size, and bits its codes may read past the
    // block's end (as zeros): headroom over what the format needs, see Huffman.
    private const int StreamSlack = 64;

    // Reads bits from the least significant end of each byte (CInputBits); past the end reads
    // zeros, up to endBits from the data's start.
    private struct BitReader(byte[] data, int byteOffset, long endBits = long.MaxValue)
    {
        private long _position = byteOffset * 8L;

        public int Bit()
        {
            if (_position >= endBits)
            {
                throw new InvalidDataException("Huffman codes run past the block.");
            }

            var bit = _position >> 3 < data.Length ? (data[_position >> 3] >> (int)(_position & 7)) & 1 : 0;
            _position++;
            return bit;
        }

        public int Read(int count)
        {
            var value = 0;
            for (var i = 0; i < count; i++)
            {
                value |= Bit() << i;
            }

            return value;
        }
    }
}
