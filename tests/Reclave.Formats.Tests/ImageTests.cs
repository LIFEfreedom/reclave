using System.Buffers.Binary;
using System.Text;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Images;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class ImageTests
{
    [Fact]
    public void Parse_RejectsAPayloadSizeNearIntMaxValue()
    {
        var header = new byte[ImageMip.HeaderSize];
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0), ImageMip.HeaderVersion);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), int.MaxValue - ImageMip.HeaderSize + 1);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), 1);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), 1);

        Assert.Throws<InvalidDataException>(() => ImageMip.Parse(header));
    }

    [Fact]
    public void Parse_RejectsADxtMipSizedPastInt32()
    {
        // 131072×131072 DXT1 is 32768² blocks of 8 bytes = 2³³, which used to wrap to 0 and
        // let an empty payload through; the size is long now and the dimensions exceed the cap.
        var empty = XtcBuilder.MipWithPayload(ImageStorage.Dxt, ImageFormat.Rgb, 131072, 131072,
            DxtPayload(size: 0, blocks: []));
        Assert.Throws<InvalidDataException>(() => ImageMip.Parse(empty));
        Assert.Equal(1L << 33, DxtDecoder.EncodedSize(DxtKind.Dxt1, 131072, 131072));
    }

    [Fact]
    public void Parse_RejectsAnIntMaxWidth()
    {
        // (int.MaxValue + 3) / 4 used to go negative and shrink to one block via Math.Max(1, …).
        var narrow = XtcBuilder.MipWithPayload(ImageStorage.Dxt, ImageFormat.Rgb, int.MaxValue, 1,
            DxtPayload(size: 8, blocks: new byte[8]));
        Assert.Throws<InvalidDataException>(() => ImageMip.Parse(narrow));
    }

    private static byte[] DxtPayload(int size, byte[] blocks)
    {
        var payload = new byte[16 + blocks.Length];
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0), 0);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4), size);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(12), 0x10);
        blocks.CopyTo(payload.AsSpan(16));
        return payload;
    }

    // Red (0xF800) and blue (0x001F) endpoints; texel 0 index 0, texel 1 index 1, texel 2 index 2, texel 3 index 3.
    private static readonly byte[] Dxt1FourColours = [0x00, 0xF8, 0x1F, 0x00, 0b11_10_01_00, 0, 0, 0];

    // Same endpoints swapped (c0 <= c1): 3-colour mode, index 3 is black / transparent.
    private static readonly byte[] Dxt1ThreeColours = [0x1F, 0x00, 0x00, 0xF8, 0b11_10_01_00, 0, 0, 0];

    [Fact]
    public void Dxt1_FourColourBlockInterpolatesThirds()
    {
        var rgba = new byte[4 * 4 * 4];

        DxtDecoder.Decode(DxtKind.Dxt1, Dxt1FourColours, 4, 4, rgba);

        Assert.Equal([255, 0, 0, 255], rgba[0..4]);
        Assert.Equal([0, 0, 255, 255], rgba[4..8]);
        Assert.Equal([170, 0, 85, 255], rgba[8..12]);
        Assert.Equal([85, 0, 170, 255], rgba[12..16]);
    }

    [Fact]
    public void Dxt1_ThreeColourBlockHasBlackOrTransparentIndex3()
    {
        var opaque = new byte[64];
        var cutout = new byte[64];

        DxtDecoder.Decode(DxtKind.Dxt1, Dxt1ThreeColours, 4, 4, opaque);
        DxtDecoder.Decode(DxtKind.Dxt1, Dxt1ThreeColours, 4, 4, cutout, punchThroughAlpha: true);

        Assert.Equal([127, 0, 127, 255], opaque[8..12]);
        Assert.Equal([0, 0, 0, 255], opaque[12..16]);
        Assert.Equal([0, 0, 0, 0], cutout[12..16]);
    }

    [Fact]
    public void Dxt3_TakesExplicitAlphaAndAlwaysFourColours()
    {
        byte[] block = [0x0F, 0xF0, 0, 0, 0, 0, 0, 0, .. Dxt1ThreeColours];
        var rgba = new byte[64];

        DxtDecoder.Decode(DxtKind.Dxt3, block, 4, 4, rgba);

        Assert.Equal(255, rgba[3]);
        Assert.Equal(0, rgba[7]);
        Assert.Equal(0, rgba[11]);
        Assert.Equal(255, rgba[15]);
        Assert.Equal([0, 0, 255], rgba[0..3]);
        Assert.Equal([170, 0, 85], rgba[12..15]);
    }

    [Fact]
    public void Decode_ClipsBlocksToSmallMips()
    {
        var rgba = new byte[1 * 2 * 4];

        DxtDecoder.Decode(DxtKind.Dxt1, Dxt1FourColours, 1, 2, rgba);

        Assert.Equal([255, 0, 0, 255, 255, 0, 0, 255], rgba);
    }

    [Fact]
    public void Parse_RawBgraBecomesRgba()
    {
        var mip = ImageMip.Parse(XtcBuilder.Mip(ImageStorage.Raw, ImageFormat.Rgba32, 2, 1, [10, 20, 30, 40, 1, 2, 3, 4]));

        Assert.Equal((2, 1, ImageStorage.Raw), (mip.Width, mip.Height, mip.Storage));
        Assert.Equal([30, 20, 10, 40, 3, 2, 1, 4], ImageDecoder.ToRgba(mip));
    }

    [Fact]
    public void Parse_SplitsTheColourAndAlphaJpegStreams()
    {
        byte[] payload = [8, 0, 0, 0, 11, 0, 0, 0, 0xFF, 0xD8, 0xC0, 0xFF, 0xD8, 0x01];

        var mip = ImageMip.Parse(XtcBuilder.MipWithPayload(ImageStorage.Jpeg, ImageFormat.Rgba32, 16, 16, payload));

        Assert.Equal([0xFF, 0xD8, 0xC0], mip.Data);
        Assert.Equal([0xFF, 0xD8, 0x01], mip.AlphaJpeg);
        Assert.Throws<NotSupportedException>(() => ImageDecoder.ToRgba(mip));
    }

    [Fact]
    public void Parse_RejectsARawPayloadOfTheWrongSize()
    {
        var bytes = XtcBuilder.MipWithPayload(ImageStorage.Raw, ImageFormat.Rgba32, 2, 2, new byte[12]);

        Assert.Throws<InvalidDataException>(() => ImageMip.Parse(bytes));
    }

    [Fact]
    public void TextureContainer_ReadsTheDirectoryAndEveryMip()
    {
        var image = XtcBuilder.Build(
            ("Planks", [XtcBuilder.Dxt(8, 8, 4), XtcBuilder.Dxt(4, 4, 1)]),
            ("Glow", [XtcBuilder.Mip(ImageStorage.Raw, ImageFormat.Rgba32, 2, 1, [1, 2, 3, 4, 5, 6, 7, 8])]),
            ("PLANKS", [XtcBuilder.Dxt(4, 4, 1)]));

        using var textures = TextureContainer.Read(DataFile.Read(new MemoryStream(image)));

        Assert.Equal(["Planks", "Glow", "PLANKS"], textures.Textures.Select(t => t.Name));
        var planks = textures.Find("planks");
        Assert.Same(textures.Textures[0], planks);
        Assert.Equal((8, 8, 2, ImageStorage.Dxt, ImageFormat.Rgb), (planks!.Width, planks.Height, planks.MipCount, planks.Storage, planks.Format));
        var mip1 = textures.ReadMip(planks, 1);
        Assert.Equal((4, 4, DxtKind.Dxt1), (mip1.Width, mip1.Height, mip1.Dxt));
        Assert.Equal(Dxt1FourColours, mip1.Data);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], textures.ReadMip(textures.Find("Glow")!, 0).Data);
        Assert.Throws<ArgumentOutOfRangeException>(() => textures.ReadMip(planks, 2));
    }

    [Theory]
    [InlineData(1, false, false)]
    [InlineData(5, true, false)]
    [InlineData(9, false, true)]
    [InlineData(13, true, true)]
    public void TextureContainer_KeepsIndependentClampAxes(int flags, bool clampU, bool clampV)
    {
        var image = XtcBuilder.BuildWithFlags(flags, ("Moon", [XtcBuilder.Dxt(4, 4, 1)]));
        using var textures = TextureContainer.Read(DataFile.Read(new MemoryStream(image)));
        var texture = Assert.Single(textures.Textures);
        Assert.Equal((clampU, clampV), (texture.ClampU, texture.ClampV));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0x100, true)]
    [InlineData(0x13F, true)]
    [InlineData(0x200, false)]
    public void CubeTextureIsIdentifiedByPropertiesEvenWithoutANameSuffix(int flags, bool cube)
    {
        var image = XtcBuilder.BuildWithFlags(flags, ("Reflection", [XtcBuilder.Dxt(4, 4, 1)]));
        using var textures = TextureContainer.Read(DataFile.Read(new MemoryStream(image)));
        Assert.Equal(cube, Assert.Single(textures.Textures).IsCubeMap);
    }

    [Theory]
    [InlineData(0, 1, 1, 1, false, false)]
    [InlineData(0, 5, 3, 1, false, false)]
    [InlineData(1, 7, 1, 1, true, false)]
    [InlineData(2, 1, 3, 0, false, true)]
    [InlineData(3, 255, 3, 0, true, true)]
    public void TextureContainer_SelectsPicmipByClassAndKeepsIndependentFlags(int flags, byte textureClass,
        int picmip, int expected, bool noMipmaps, bool noPicmip)
    {
        var image = XtcBuilder.BuildWithProperties(flags, textureClass,
            ("Texture", [XtcBuilder.Dxt(8, 8, 4), XtcBuilder.Dxt(4, 4, 1)]));
        using var textures = TextureContainer.Read(DataFile.Read(new MemoryStream(image)));
        var texture = Assert.Single(textures.Textures);
        Assert.Equal(Math.Min(textureClass, (byte)15), texture.TextureClass);
        Assert.Equal((noMipmaps, noPicmip), (texture.NoMipmaps, texture.NoPicmip));
        Assert.Equal(expected, texture.FirstMip(picmip));
        Assert.Throws<ArgumentOutOfRangeException>(() => texture.FirstMip(-1));
    }

    private static class XtcBuilder
    {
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
}
