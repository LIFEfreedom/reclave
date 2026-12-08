using System.Buffers.Binary;

namespace Reclave.Formats.Images;

/// <summary>Software S3TC decoding to RGBA8 (R, G, B, A byte order) for tools and tests.</summary>
public static class DxtDecoder
{
    public static int BlockSize(DxtKind kind) => kind == DxtKind.Dxt1 ? 8 : 16;

    /// <summary>Encoded size of one mip: whole 4×4 blocks, at least one per axis.</summary>
    public static long EncodedSize(DxtKind kind, int width, int height) =>
        Math.Max(1L, (width + 3L) / 4) * Math.Max(1L, (height + 3L) / 4) * BlockSize(kind);

    /// <summary>
    /// Decodes whole blocks into <paramref name="rgba"/>, clipping to the image size. With
    /// <paramref name="punchThroughAlpha"/>, index 3 of a DXT1 3-colour block is transparent instead of black.
    /// </summary>
    public static void Decode(DxtKind kind, ReadOnlySpan<byte> blocks, int width, int height, Span<byte> rgba, bool punchThroughAlpha = false)
    {
        if (blocks.Length < EncodedSize(kind, width, height) || rgba.Length < (long)width * height * 4)
        {
            throw new ArgumentException("Buffers are too small for the image.");
        }

        var blockSize = BlockSize(kind);
        var blocksX = Math.Max(1, (width + 3) / 4);
        Span<byte> palette = stackalloc byte[16];
        for (var by = 0; by * 4 < height; by++)
        {
            for (var bx = 0; bx * 4 < width; bx++)
            {
                var block = blocks.Slice(((by * blocksX) + bx) * blockSize, blockSize);
                var colour = kind == DxtKind.Dxt1 ? block : block[8..];
                var threeColours = BuildPalette(colour, palette, forceFourColours: kind != DxtKind.Dxt1);
                var indices = BinaryPrimitives.ReadUInt32LittleEndian(colour[4..]);
                var alphaBits = kind == DxtKind.Dxt3 ? BinaryPrimitives.ReadUInt64LittleEndian(block) : 0;
                for (var py = 0; py < 4; py++)
                {
                    var y = (by * 4) + py;
                    if (y >= height)
                    {
                        break;
                    }

                    for (var px = 0; px < 4; px++)
                    {
                        var x = (bx * 4) + px;
                        if (x >= width)
                        {
                            continue;
                        }

                        var texel = (py * 4) + px;
                        var index = (int)((indices >> (texel * 2)) & 3);
                        var target = rgba.Slice(((y * width) + x) * 4, 4);
                        palette.Slice(index * 4, 4).CopyTo(target);
                        if (kind == DxtKind.Dxt3)
                        {
                            target[3] = (byte)(((alphaBits >> (texel * 4)) & 0xF) * 17);
                        }
                        else if (punchThroughAlpha && threeColours && index == 3)
                        {
                            target[3] = 0;
                        }
                    }
                }
            }
        }
    }

    // DXT1 blocks with c0 <= c1 use 3 colours plus black at index 3; DXT3 colour blocks never do.
    // Returns true for the 3-colour mode.
    private static bool BuildPalette(ReadOnlySpan<byte> colour, Span<byte> palette, bool forceFourColours)
    {
        var c0 = BinaryPrimitives.ReadUInt16LittleEndian(colour);
        var c1 = BinaryPrimitives.ReadUInt16LittleEndian(colour[2..]);
        Unpack565(c0, palette[..4]);
        Unpack565(c1, palette.Slice(4, 4));
        var fourColours = forceFourColours || c0 > c1;
        for (var channel = 0; channel < 3; channel++)
        {
            int a = palette[channel], b = palette[4 + channel];
            if (fourColours)
            {
                palette[8 + channel] = (byte)(((2 * a) + b + 1) / 3);
                palette[12 + channel] = (byte)((a + (2 * b) + 1) / 3);
            }
            else
            {
                palette[8 + channel] = (byte)((a + b) / 2);
                palette[12 + channel] = 0;
            }
        }

        palette[11] = 255;
        palette[15] = 255;
        return !fourColours;
    }

    private static void Unpack565(ushort value, Span<byte> rgba)
    {
        var r = (value >> 11) & 0x1F;
        var g = (value >> 5) & 0x3F;
        var b = value & 0x1F;
        rgba[0] = (byte)((r << 3) | (r >> 2));
        rgba[1] = (byte)((g << 2) | (g >> 4));
        rgba[2] = (byte)((b << 3) | (b >> 2));
        rgba[3] = 255;
    }
}
