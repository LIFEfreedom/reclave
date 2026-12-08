using System.Buffers.Binary;
using System.Collections.Frozen;
using System.Numerics;
using System.Text;

namespace Reclave.Formats.Surfaces;

/// <summary>
/// Reads serialized surfaces as the engine does (MXR.dll): the SURFACES entry of a BSP model and of
/// CompiledSurfaces.xsu hold count surfaces back to back (10034BA0). Record readers:
/// CXW_Surface 10039E10, CXW_SurfaceSequence 100323B0, CXW_SurfaceKeyFrame 10039930,
/// CXR_MediumDesc 100E5C60, CXW_SurfaceLayer 10038EE0, CXW_LayerOperation 10037CD0.
/// </summary>
public static class SurfaceBinary
{
    private const int MaxCount = 4096;

    /// <exception cref="InvalidDataException">A record has an unknown version, a count is out of range, or the bytes do not add up.</exception>
    public static Surface[] ReadAll(ReadOnlySpan<byte> data, int count)
    {
        if (count is < 0 or > 1 << 20)
        {
            throw new InvalidDataException($"Bad surface count {count}.");
        }

        var reader = new Reader(data);
        var surfaces = new Surface[count];
        for (var i = 0; i < count; i++)
        {
            surfaces[i] = ReadSurface(ref reader, 0);
        }

        if (reader.Position != data.Length)
        {
            throw new InvalidDataException($"{data.Length - reader.Position} bytes left after {count} surfaces.");
        }

        return surfaces;
    }

    /// <summary>One CXR_MediumDesc record as MEDIUMS of a BSP model stores it: an int32 version, then the fields.</summary>
    /// <exception cref="InvalidDataException">The version is unknown or the record is short.</exception>
    public static MediumDescription ReadMedium(ReadOnlySpan<byte> data)
    {
        var reader = new Reader(data);
        return ReadMedium(ref reader);
    }

    private static Surface ReadSurface(ref Reader r, int depth)
    {
        if (depth > 64)
        {
            throw new InvalidDataException("Surface chain exceeds 64.");
        }

        var version = r.UInt16();
        switch (version)
        {
            case 0x202:
            {
                var flags = (SurfaceFlags)r.UInt32();
                var name = r.String();
                var nodeName = r.String();
                var controller = r.UInt32();
                var occlusionMask = r.UInt32();
                var drawOrder = r.Single();
                int options = r.UInt16();
                int requirements = r.UInt16();
                var smoothGroup = r.UInt32();
                var smoothAngle = r.Single();
                var sequences = r.List(r.Int32(), 256, static (ref Reader reader) => ReadSequence(ref reader));
                IReadOnlyDictionary<string, string> keys = (flags & SurfaceFlags.Keys) != 0 ? r.Keys() : Empty;
                var next = (flags & SurfaceFlags.Chain) != 0 ? ReadSurface(ref r, depth + 1) : null;
                return new Surface(name, flags, nodeName, controller, occlusionMask, drawOrder, options, requirements, smoothGroup, smoothAngle, sequences, keys, next);
            }

            case 0x200 or 0x201:
            {
                var flags = (SurfaceFlags)r.UInt32();
                var name = r.String();
                var nodeName = r.String();
                var controller = r.UInt32();
                var sequences = r.List(r.Int32(), 256, static (ref Reader reader) => ReadSequence(ref reader));
                IReadOnlyDictionary<string, string> keys = version == 0x201 ? r.Keys() : Empty;
                return new Surface(name, flags, nodeName, controller, 0, 0, 0, 0, 0, 30, sequences, keys, null);
            }

            case 0x102:
            {
                var flags = (SurfaceFlags)r.UInt32();
                var name = r.String();
                var nodeName = r.String();
                int layerCount = r.Int16();
                int oldCount = r.Int16();
                var layers = r.List(layerCount, 64, static (ref Reader reader) => ReadLayer(ref reader));
                _ = r.List(oldCount, 64, static (ref Reader reader) => ReadLayer(ref reader));
                var friction = r.Single();
                r.Skip(4);
                var elasticity = r.Single();
                r.Skip(8);
                var medium = ReadMedium(ref r);
                var keys = r.Keys();
                var frame = new SurfaceKeyFrame(0.1f, new Vector2(1, 0), "", friction, elasticity, 0, [0, 0, 0, 0], [0, 0, 0, 0], medium, layers);
                return new Surface(name, flags, nodeName, 0, 0, 0, 0, 0, 0, 30, [new SurfaceSequence(0, 0, 0, 0, [frame])], keys, null);
            }

            default:
                throw new InvalidDataException($"Unsupported surface version 0x{version:X} at 0x{r.Position - 2:X}.");
        }
    }

    private static SurfaceSequence ReadSequence(ref Reader r)
    {
        var version = r.UInt16();
        if (version != 0x100)
        {
            throw new InvalidDataException($"Unsupported surface sequence version 0x{version:X}.");
        }

        var repeatStart = r.Int32();
        var repeatEnd = r.Int32();
        var timeStart = r.Single();
        var timeEnd = r.Single();
        var frames = r.List(r.Int32(), MaxCount, static (ref Reader reader) => ReadKeyFrame(ref reader));
        return new SurfaceSequence(repeatStart, repeatEnd, timeStart, timeEnd, frames);
    }

    private static SurfaceKeyFrame ReadKeyFrame(ref Reader r)
    {
        var version = r.UInt16();
        if (version is < 0x100 or > 0x103)
        {
            throw new InvalidDataException($"Unsupported surface keyframe version 0x{version:X}.");
        }

        var polygonOffset = version == 0x103 ? new Vector2(r.Single(), r.Single()) : new Vector2(1, 0);
        var duration = version >= 0x101 ? r.Single() : 0.1f;
        var fogMask = r.String();
        var friction = r.Single();
        var elasticity = r.Single();
        var materialType = r.UInt32();
        uint[] user = [r.UInt32(), r.UInt32(), r.UInt32(), r.UInt32()];
        float[] userFloats = [r.Single(), r.Single(), r.Single(), r.Single()];
        var medium = ReadMedium(ref r);
        var count = r.Int32();
        var oldCount = version == 0x100 ? r.Int32() : 0;
        var layers = r.List(count, 64, static (ref Reader reader) => ReadLayer(ref reader));
        _ = r.List(oldCount, 64, static (ref Reader reader) => ReadLayer(ref reader));
        return new SurfaceKeyFrame(duration, polygonOffset, fogMask, friction, elasticity, materialType, user, userFloats, medium, layers);
    }

    private static MediumDescription ReadMedium(ref Reader r)
    {
        var version = r.Int32();
        if (version is not (0x100 or 0x102 or 0x103))
        {
            throw new InvalidDataException($"Unsupported medium version 0x{version:X}.");
        }

        var csgPriority = version == 0x103 ? r.Single() : 0;
        var flags = r.UInt32();
        var density = r.Single();
        var thickness = r.Single();
        var color = r.UInt32();
        var velocity = r.Vector3();
        var pivot = r.Vector3();
        var axis = r.Vector3();
        var rotation = r.Single();
        var fogPlane = new Vector4(r.Vector3(), r.Single());
        var fogDensity = r.Single();
        var fogAttenuation = r.Single();
        var fogColor = r.UInt32();
        var fogResolution = version != 0x100 ? r.UInt32() : 0;
        var user1 = r.UInt32();
        var user2 = r.UInt32();
        return new MediumDescription(flags, csgPriority, density, thickness, color, velocity, pivot, axis, rotation, fogPlane, fogDensity, fogAttenuation, fogColor, fogResolution, user1, user2);
    }

    private static SurfaceLayer ReadLayer(ref Reader r)
    {
        var version = r.Int32();
        LayerFlags flags;
        byte mapping, rasterMode;
        uint color;
        byte texCoord = 0, unknown37 = 0, textureEnvironment = 0, depthFunction = (byte)CompareFunction.LessEqual;
        byte alphaFunction = (byte)CompareFunction.GreaterEqual, alphaReference = 128;
        IReadOnlyList<LayerOperation> operations = [];
        switch (version)
        {
            case 0x100 or 0x101:
                flags = (LayerFlags)r.UInt16();
                mapping = r.Byte();
                rasterMode = r.Byte();
                color = r.UInt32();
                if (version == 0x101)
                {
                    (texCoord, unknown37, textureEnvironment, depthFunction, alphaFunction, alphaReference) = (r.Byte(), r.Byte(), r.Byte(), r.Byte(), r.Byte(), r.Byte());
                }

                r.Skip(32);
                break;

            case 0x102 or 0x103:
                flags = (LayerFlags)r.UInt32();
                mapping = r.Byte();
                rasterMode = r.Byte();
                color = r.UInt32();
                (texCoord, unknown37, textureEnvironment, depthFunction, alphaFunction, alphaReference) = (r.Byte(), r.Byte(), r.Byte(), r.Byte(), r.Byte(), r.Byte());
                if (version == 0x102)
                {
                    r.Skip(32);
                }

                operations = r.List(r.UInt16(), 256, static (ref Reader reader) => ReadOperation(ref reader));
                break;

            default:
                throw new InvalidDataException($"Unsupported surface layer version 0x{version:X}.");
        }

        var texture = r.String();
        return new SurfaceLayer(texture, flags, (LayerMapping)mapping, (RasterMode)rasterMode, color, texCoord, unknown37, (TextureEnvironment)textureEnvironment, (CompareFunction)depthFunction, (CompareFunction)alphaFunction, alphaReference, operations);
    }

    private static LayerOperation ReadOperation(ref Reader r)
    {
        var kind = r.Byte();
        var mode = r.Byte();
        int components = r.UInt16();
        var name = r.FixedString(16);
        var count = r.UInt32();
        if (count > 256)
        {
            throw new InvalidDataException($"Layer operation '{name}' has {count} parameters.");
        }

        var parameters = new float[count];
        for (var i = 0; i < parameters.Length; i++)
        {
            parameters[i] = r.Single();
        }

        return new LayerOperation(kind, mode, components, name, parameters);
    }

    private static readonly FrozenDictionary<string, string> Empty = FrozenDictionary<string, string>.Empty;

    private delegate T ItemReader<out T>(ref Reader reader);

    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _data = data;

        public int Position { get; private set; }

        public byte Byte() => Take(1)[0];

        public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

        public short Int16() => BinaryPrimitives.ReadInt16LittleEndian(Take(2));

        public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

        public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

        public float Single() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));

        public Vector3 Vector3() => new(Single(), Single(), Single());

        public void Skip(int count) => Take(count);

        /// <summary>CStr::Read: int32 length (bit 31 = UTF-16), then the characters padded to 4.</summary>
        public string String()
        {
            var raw = UInt32();
            var wide = (raw & 0x80000000) != 0;
            var length = (int)(raw & 0x7FFFFFFF);
            if (length == 0)
            {
                return "";
            }

            if (length > 0x10000)
            {
                throw new InvalidDataException($"String length {length} at 0x{Position - 4:X}.");
            }

            var padded = (length + 3) & ~3;
            return wide
                ? Encoding.Unicode.GetString(Take(padded * 2)[..(length * 2)])
                : Encoding.Latin1.GetString(Take(padded)[..length]);
        }

        public string FixedString(int size)
        {
            var bytes = Take(size);
            var end = bytes.IndexOf((byte)0);
            return Encoding.Latin1.GetString(end < 0 ? bytes : bytes[..end]);
        }

        /// <summary>CKeyContainer::Read (MCCDyn.dll): int32 count, then name and value as int32 length + characters + NUL.</summary>
        public Dictionary<string, string> Keys()
        {
            var count = Int32();
            if (count is < 0 or > MaxCount)
            {
                throw new InvalidDataException($"Key count {count} at 0x{Position - 4:X}.");
            }

            var keys = new Dictionary<string, string>(count, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < count; i++)
            {
                var key = KeyString();
                keys[key] = KeyString();
            }

            return keys;
        }

        public T[] List<T>(int count, int limit, ItemReader<T> read)
        {
            if (count < 0 || count > limit)
            {
                throw new InvalidDataException($"Count {count} out of range at 0x{Position:X}.");
            }

            var items = new T[count];
            for (var i = 0; i < count; i++)
            {
                items[i] = read(ref this);
            }

            return items;
        }

        private string KeyString()
        {
            var length = Int32();
            if (length is < 0 or > 0x10000)
            {
                throw new InvalidDataException($"Key length {length} at 0x{Position - 4:X}.");
            }

            return Encoding.Latin1.GetString(Take(length + 1)[..length]);
        }

        private ReadOnlySpan<byte> Take(int count)
        {
            if (count < 0 || (long)Position + count > _data.Length)
            {
                throw new InvalidDataException($"Surface data ends at 0x{_data.Length:X}, needed {count} bytes at 0x{Position:X}.");
            }

            var span = _data.Slice(Position, count);
            Position += count;
            return span;
        }
    }
}
