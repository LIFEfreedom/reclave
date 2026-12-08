namespace Reclave.Formats.Images;

/// <summary>Converts raw and DXT mips to RGBA8 (R, G, B, A byte order).</summary>
public static class ImageDecoder
{
    /// <exception cref="NotSupportedException">JPEG mips: decode <see cref="ImageMip.Data"/> and <see cref="ImageMip.AlphaJpeg"/> with a JPEG codec.</exception>
    public static byte[] ToRgba(ImageMip mip)
    {
        var size = (long)mip.Width * mip.Height * 4;
        if (size > Array.MaxLength)
        {
            throw new InvalidDataException($"Mip {mip.Width}x{mip.Height} does not fit the runtime array.");
        }

        var rgba = new byte[(int)size];
        switch (mip.Storage)
        {
            case ImageStorage.Dxt:
                DxtDecoder.Decode(mip.Dxt, mip.Data, mip.Width, mip.Height, rgba, punchThroughAlpha: mip.Format == ImageFormat.Rgba32);
                break;
            case ImageStorage.Raw:
                RawToRgba(mip.Format, mip.Data, rgba);
                break;
            default:
                throw new NotSupportedException("JPEG mips need a JPEG codec.");
        }

        return rgba;
    }

    private static void RawToRgba(ImageFormat format, ReadOnlySpan<byte> source, Span<byte> rgba)
    {
        var pixels = rgba.Length / 4;
        for (var i = 0; i < pixels; i++)
        {
            var target = rgba.Slice(i * 4, 4);
            switch (format)
            {
                case ImageFormat.Rgb32:
                case ImageFormat.Rgba32:
                    // Stored B, G, R, A like D3D's A8R8G8B8.
                    target[0] = source[(i * 4) + 2];
                    target[1] = source[(i * 4) + 1];
                    target[2] = source[i * 4];
                    target[3] = format == ImageFormat.Rgba32 ? source[(i * 4) + 3] : (byte)255;
                    break;
                case ImageFormat.Intensity8:
                    target[0] = target[1] = target[2] = source[i];
                    target[3] = 255;
                    break;
                case ImageFormat.Alpha8:
                    target[0] = target[1] = target[2] = 255;
                    target[3] = source[i];
                    break;
                default:
                    throw new InvalidDataException($"No raw layout known for format 0x{(int)format:X}.");
            }
        }
    }
}
