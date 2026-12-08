using System.Buffers.Binary;

namespace Reclave.Formats.Images;

/// <summary>How a mip level is stored (second field of the 24-byte mip header).</summary>
public enum ImageStorage
{
    Raw = 0,
    Jpeg = 0x3000,
    Dxt = 0x5000,
}

/// <summary>
/// Pixel format codes of the original CImage (MSystem.dll). Only the values seen in the game data;
/// the names describe the observed layout, not names from the original source.
/// </summary>
public enum ImageFormat
{
    /// <summary>Opaque colour; in the data only stored as DXT1.</summary>
    Rgb = 0x20,

    /// <summary>4 bytes per pixel when raw.</summary>
    Rgb32 = 0x40,

    /// <summary>4 bytes per pixel when raw; the format of every JPEG texture (colour + alpha stream).</summary>
    Rgba32 = 0x800,

    /// <summary>1 byte per pixel when raw (sun, light attenuation, black/white).</summary>
    Intensity8 = 0x2000,

    /// <summary>1 byte per pixel when raw (font textures).</summary>
    Alpha8 = 0x40000,
}

public enum DxtKind
{
    Dxt1 = 0,
    Dxt3 = 2,
}

/// <summary>
/// One mip level as stored in .xtc texture records and .xfc font images: a 24-byte header
/// (0x200, storage, payload size, width, height, format) followed by the payload.
/// </summary>
public sealed class ImageMip
{
    public const int HeaderSize = 24;
    public const int HeaderVersion = 0x200;
    private const int DxtHeaderSize = 16;

    /// <summary>Upper bound of the data and MonoGame (D3D11) textures; anything wider or taller is rejected.</summary>
    public const int MaxDimension = 16384;

    private ImageMip(int width, int height, ImageStorage storage, ImageFormat format, DxtKind dxt, byte[] data, byte[]? alphaJpeg)
    {
        Width = width;
        Height = height;
        Storage = storage;
        Format = format;
        Dxt = dxt;
        Data = data;
        AlphaJpeg = alphaJpeg;
    }

    public int Width { get; }

    public int Height { get; }

    public ImageStorage Storage { get; }

    public ImageFormat Format { get; }

    /// <summary>Block format when <see cref="Storage"/> is <see cref="ImageStorage.Dxt"/>.</summary>
    public DxtKind Dxt { get; }

    /// <summary>Raw pixels, DXT blocks, or the colour JPEG stream, depending on <see cref="Storage"/>.</summary>
    public byte[] Data { get; }

    /// <summary>Greyscale JPEG with the alpha channel; only for <see cref="ImageStorage.Jpeg"/>.</summary>
    public byte[]? AlphaJpeg { get; }

    /// <summary>Payload size named by a 24-byte mip <paramref name="header"/>.</summary>
    public static int ReadPayloadSize(ReadOnlySpan<byte> header) => ReadInt32(header, 8);

    /// <exception cref="InvalidDataException">The header or payload is malformed.</exception>
    public static ImageMip Parse(ReadOnlySpan<byte> mip)
    {
        if (mip.Length < HeaderSize || ReadInt32(mip, 0) != HeaderVersion)
        {
            throw new InvalidDataException("Not a version 0x200 mip header.");
        }

        var storage = (ImageStorage)ReadInt32(mip, 4);
        var payloadSize = ReadInt32(mip, 8);
        var width = ReadInt32(mip, 12);
        var height = ReadInt32(mip, 16);
        var format = (ImageFormat)ReadInt32(mip, 20);
        if (payloadSize < 0 || (long)HeaderSize + payloadSize > mip.Length || width <= 0 || height <= 0
            || width > MaxDimension || height > MaxDimension)
        {
            throw new InvalidDataException("Mip dimensions or payload size are out of range.");
        }

        var payload = mip.Slice(HeaderSize, payloadSize);
        switch (storage)
        {
            case ImageStorage.Raw:
                Expect(payload.Length == (long)width * height * BytesPerPixel(format), "raw payload size does not match the format");
                return new ImageMip(width, height, storage, format, default, payload.ToArray(), null);

            case ImageStorage.Dxt:
                Expect(payload.Length >= DxtHeaderSize, "DXT payload is shorter than its sub-header");
                var kind = (DxtKind)ReadInt32(payload, 0);
                var size = ReadInt32(payload, 4);
                Expect(kind is DxtKind.Dxt1 or DxtKind.Dxt3, "unknown DXT kind");
                Expect(size == payload.Length - DxtHeaderSize && size == DxtDecoder.EncodedSize(kind, width, height), "DXT data size does not match the dimensions");
                return new ImageMip(width, height, storage, format, kind, payload[DxtHeaderSize..].ToArray(), null);

            case ImageStorage.Jpeg:
                Expect(payload.Length >= 8, "JPEG payload is shorter than its offsets");
                var colour = ReadInt32(payload, 0);
                var alpha = ReadInt32(payload, 4);
                Expect(colour == 8 && alpha > colour && alpha < payload.Length, "JPEG stream offsets are out of range");
                return new ImageMip(width, height, storage, format, default, payload[colour..alpha].ToArray(), payload[alpha..].ToArray());

            default:
                throw new InvalidDataException($"Unknown mip storage 0x{(int)storage:X}.");
        }
    }

    /// <summary>Bytes per pixel of a raw mip in the given format.</summary>
    public static int BytesPerPixel(ImageFormat format) => format switch
    {
        ImageFormat.Rgb32 or ImageFormat.Rgba32 => 4,
        ImageFormat.Intensity8 or ImageFormat.Alpha8 => 1,
        _ => throw new InvalidDataException($"No raw layout known for format 0x{(int)format:X}."),
    };

    private static void Expect(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException("Malformed mip: " + message + ".");
        }
    }

    private static int ReadInt32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
}
