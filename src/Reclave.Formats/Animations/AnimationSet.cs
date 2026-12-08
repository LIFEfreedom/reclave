using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Reclave.Formats.Compression;
using Reclave.Formats.DataFiles;

namespace Reclave.Formats.Animations;

/// <summary>
/// An .xsa animation set (CXR_Anim_Compressed, MXR.dll 10021A90): a MOS DATAFILE2.0 whose only
/// entry COMPRESSEDANIMATIONSET holds user0 sequences, each a uint32 size and a CDiskUtil block
/// (packed or stored). Sequences have no names; a reference <c>File:N</c> is sequence N. The
/// uncompressed ANIMATIONSET of the tools does not occur in the game and is not read. Layout:
/// analysis/formats/xsa.md.
/// </summary>
public sealed class AnimationSet
{
    // Version, event version, duration, label length, five event fields and one more uint16, track counts.
    private const int MinimumKeySize = 36;

    private AnimationSet(AnimationSequence[] sequences) => Sequences = sequences;

    public IReadOnlyList<AnimationSequence> Sequences { get; }

    public static AnimationSet Open(string path)
    {
        using var file = DataFile.Open(path);
        return Read(file);
    }

    /// <exception cref="InvalidDataException">The set is malformed or of an unsupported kind.</exception>
    public static AnimationSet Read(DataFile file)
    {
        if (file.Root.Count != 1 || file.Root[0].Name != "COMPRESSEDANIMATIONSET" || file.Root[0].IsDirectory)
        {
            throw new InvalidDataException("The file is not a COMPRESSEDANIMATIONSET.");
        }

        var entry = file.Root[0];
        var data = file.ReadData(entry);
        // A sequence is at least its 4-byte size prefix.
        Counts.CheckCount(entry.UserData0, 4, data.Length, "Animation sequences");
        var sequences = new AnimationSequence[entry.UserData0];
        // ReviewV5 #259 (F5-2): the file's unpacked budget pays for every sequence, so
        // many small blocks cannot add up past MaxFileExpansion times the packed size.
        var budget = (int)Math.Min((long)data.Length * DiskCompression.MaxFileExpansion, int.MaxValue);
        var position = 0;
        for (var i = 0; i < sequences.Length; i++)
        {
            if (position + 4 > data.Length)
            {
                throw new InvalidDataException($"Sequence {i} starts past the end of the set.");
            }

            var size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(position));
            if (size < 0 || size > data.Length - position - 4)
            {
                throw new InvalidDataException($"Sequence {i} ends past the end of the set.");
            }

            sequences[i] = ReadSequence(DiskCompression.Decompress(data.AsSpan(position + 4, size), ref budget));
            position += 4 + size;
        }

        if (position != data.Length)
        {
            throw new InvalidDataException($"{data.Length - position} bytes follow the last sequence.");
        }

        return new AnimationSet(sequences);
    }

    // CXR_Anim_SequenceCompact::Read (10021910, header 1001FD10): uint16 version 0x100/0x101,
    // uint16 flags, int16 loop start, int16 loop end, uint32 key count, the keys.
    private static AnimationSequence ReadSequence(byte[] data)
    {
        var reader = new Reader(data);
        var version = reader.UInt16();
        if (version is not (0x100 or 0x101))
        {
            throw new InvalidDataException($"Unsupported sequence version 0x{version:X}.");
        }

        var flags = reader.UInt16();
        var loopStart = (short)reader.UInt16();
        var loopEnd = (short)reader.UInt16();
        var count = reader.Count(MinimumKeySize);
        var keys = new AnimationKey[count];
        for (var i = 0; i < count; i++)
        {
            keys[i] = ReadKey(ref reader);
            if (keys[i].Rotations.Length < keys[0].Rotations.Length || keys[i].Moves.Length < keys[0].Moves.Length)
            {
                // Eval reads as many tracks from every key as key 0 has.
                throw new InvalidDataException($"Key {i} has fewer tracks than key 0.");
            }
        }

        if (!reader.AtEnd)
        {
            throw new InvalidDataException("Bytes follow the last key of a sequence.");
        }

        return new AnimationSequence(version, flags, loopStart, loopEnd, keys);
    }

    // CXR_Anim_Keyframe::Read (1001F0E0): uint32 version, the DataKey, rotations, moves.
    private static AnimationKey ReadKey(ref Reader reader)
    {
        var version = reader.Int32();
        var low = version & 0xFFFF;
        if (low is < 0x100 or > 0x103)
        {
            throw new InvalidDataException($"Unsupported key version 0x{version:X}.");
        }

        var format = low == 0x103 ? (version >> 16) & 0xFF : version & 0xFF;

        // CXR_Anim_DataKey (1001EDE0): uint32 0x100, float duration, a string, uint16 a, b, c, d, e
        // and a uint16 the engine does not read.
        if (reader.Int32() != 0x100)
        {
            throw new InvalidDataException("Unsupported key event version.");
        }

        var duration = reader.Single();
        var label = reader.String();
        var @event = new AnimationEvent(reader.UInt16(), reader.UInt16(), reader.UInt16(), reader.UInt16(), reader.UInt16());
        reader.UInt16();

        var rotations = new Quaternion[reader.Count(4)];
        for (var i = 0; i < rotations.Length; i++)
        {
            rotations[i] = ReadRotation(ref reader, format);
        }

        var moves = new Vector3[reader.Count(12)];
        for (var i = 0; i < moves.Length; i++)
        {
            moves[i] = new Vector3(reader.Single(), reader.Single(), reader.Single());
            if (low <= 0x101)
            {
                reader.Single();
            }
        }

        if (version == 0x100 && rotations.Length >= 2 && moves.Length >= 2)
        {
            // Version 0x100 keys get their pelvis re-expressed after reading (the tail of 1001F0E0);
            // the game has no such keys.
            throw new InvalidDataException("Keys of version 0x100 with a pelvis track are not supported.");
        }

        return new AnimationKey(version, duration, label, @event, rotations, moves);
    }

    // CXR_Anim_RotKey::Read (1001E730). Packed formats store angles in turns.
    private static Quaternion ReadRotation(ref Reader reader, int format)
    {
        switch (format)
        {
            case 0:
            case 1:
                var q = new Quaternion(reader.Single(), reader.Single(), reader.Single(), reader.Single());
                return q.W < 0 ? Quaternion.Negate(q) : q;
            case 2:
                var v2 = (uint)reader.Int32();
                return EngineRotation.FromAngles((v2 & 0x3FF) / 1024f, ((v2 >> 10) & 0x3FF) / 1024f, ((v2 >> 20) & 0x7FF) / 2048f);
            case 3:
                var v3 = (uint)reader.Int32();
                return EngineRotation.FromAngles((v3 & 0x3FF) / 1024f, ((v3 >> 10) & 0x7FF) / 2048f, (v3 >> 21) / 2048f);
            case 4:
                return EngineRotation.FromAngles(reader.UInt16() / 65536f, reader.UInt16() / 65536f, reader.UInt16() / 65536f);
            default:
                throw new InvalidDataException($"Unsupported rotation format {format}.");
        }
    }

    private ref struct Reader(byte[] data)
    {
        private int _position;

        public readonly bool AtEnd => _position == data.Length;

        public int UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

        public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

        public float Single() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));

        /// <summary>A uint32 element count, checked against the bytes left.</summary>
        public int Count(int elementSize)
        {
            var count = Int32();
            if (count < 0 || (long)count * elementSize > data.Length - _position)
            {
                throw new InvalidDataException("An element count runs past the end of the sequence.");
            }

            return count;
        }

        // CStr::Read: uint32 length with bit 31 set for UTF-16, the characters padded to a multiple of 4.
        public string String()
        {
            var header = (uint)Int32();
            var length = (int)(header & 0x7FFFFFFF);
            if (length == 0)
            {
                return "";
            }

            var wide = (header & 0x80000000) != 0;
            var padded = (length + 3) & ~3;
            if (padded < 0 || (long)padded * (wide ? 2 : 1) > data.Length - _position) { throw new InvalidDataException("A string runs past the end of the sequence."); }
            var bytes = Take(wide ? padded * 2 : padded);
            return wide ? Encoding.Unicode.GetString(bytes[..(length * 2)]) : Encoding.Latin1.GetString(bytes[..length]);
        }

        private ReadOnlySpan<byte> Take(int count)
        {
            if (count < 0 || (long)_position + count > data.Length)
            {
                throw new InvalidDataException("A sequence ends early.");
            }

            var span = data.AsSpan(_position, count);
            _position += count;
            return span;
        }
    }
}
