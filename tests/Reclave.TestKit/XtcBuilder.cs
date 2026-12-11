using System.Buffers.Binary;
using System.Text;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Images;

namespace Reclave.Formats.Tests;

/// <summary>Writes a texture container (XTC) and its mips the way the game files store them.</summary>
internal static class XtcBuilder
{
    /// <summary>A DXT1 block whose first row is red, blue and their two thirds.</summary>
    public static readonly byte[] Dxt1FourColours = [0x00, 0xF8, 0x1F, 0x00, 0b11_10_01_00, 0, 0, 0];

    public static byte[] Mip(ImageStorage storage, ImageFormat format, int width, int height, byte[] pixels) =>
        MipWithPayload(storage, format, width, height, pixels);

    public static byte[] Dxt(int width, int height, int blocks)
    {
        var data = Enumerable.Range(0, blocks).SelectMany(_ => Dxt1FourColours).ToArray();
        byte[] payload = [.. Int32s(0, data.Length, 0, 0x10), .. data];
        return MipWithPayload(ImageStorage.Dxt, ImageFormat.Rgb, width, height, payload);
    }

    public static byte[] MipWithPayload(ImageStorage storage, ImageFormat format, int width, int height, byte[] payload) =>
        [.. Int32s(ImageMip.HeaderVersion, (int)storage, payload.Length, width, height, (int)format), .. payload];

    // TEXTURES and IMAGEDIRECTORY5 at the root of a directory-first data file: two nodes after
    // the header, so the TEXTURES data starts at 3 * 0x30.
    public static byte[] Build(params (string Name, byte[][] Mips)[] textures) => BuildWithFlags(0, textures);

    public static byte[] BuildWithFlags(int flags, params (string Name, byte[][] Mips)[] textures)
        => BuildWithProperties(flags, 0, textures);

    public static byte[] BuildWithProperties(int flags, byte textureClass, params (string Name, byte[][] Mips)[] textures)
    {
        var texturesBase = 3 * DataFile.NodeSize;
        var records = new List<byte>();
        var directory = new List<byte>();
        foreach (var (name, mips) in textures)
        {
            var recordOffset = texturesBase + records.Count;
            var position = recordOffset + (4 * mips.Length);
            foreach (var mip in mips)
            {
                records.AddRange(Int32s(position));
                position += mip.Length;
            }

            foreach (var mip in mips)
            {
                records.AddRange(mip);
            }

            var head = mips[0];
            var nameBytes = Encoding.ASCII.GetBytes(name);
            directory.AddRange(Int32s(-1, 0, nameBytes.Length));
            directory.AddRange(nameBytes);
            directory.AddRange(Enumerable.Repeat((byte)' ', ((nameBytes.Length + 3) & ~3) - nameBytes.Length));
            directory.AddRange(Int32s(0, mips.Length, ImageMip.HeaderVersion, Field(head, 1), Field(head, 2), Field(head, 3), Field(head, 4), Field(head, 5), recordOffset));
            directory.AddRange([0x02, 0x01, .. Int32s(flags), .. new byte[5], textureClass, .. new byte[6]]);
        }

        return DataFileBuilder.Build(
            true,
            TestNode.Leaf("TEXTURES", [.. records], textures.Length),
            TestNode.Leaf("IMAGEDIRECTORY5", [.. directory], textures.Length));
    }

    private static int Field(byte[] mip, int index) => BinaryPrimitives.ReadInt32LittleEndian(mip.AsSpan(index * 4));

    private static byte[] Int32s(params int[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4), values[i]);
        }

        return bytes;
    }
}
