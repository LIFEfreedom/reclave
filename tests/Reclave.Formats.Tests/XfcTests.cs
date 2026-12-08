using System.Buffers.Binary;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Fonts;
using Reclave.Formats.Images;
using Xunit;

namespace Reclave.Formats.Tests;

public class XfcTests
{
    [Theory]
    [InlineData(0x200, 1040)]
    [InlineData(0, 0)]
    public void GlyphLookupUsesVersionAndNotArrayPosition(int version, int code)
    {
        using var file = Font(version, 2);
        var font = XfcFont.Read(file);
        Assert.Equal(22, font.OriginalSize);
        Assert.Equal(7, font.Find((char)code)!.Value.Advance);
        Assert.Equal(2, font.Glyphs.Count);
        Assert.Single(font.Mips);
        if (version == 0x200) { Assert.Null(font.Find((char)0)); }
    }

    [Theory]
    [InlineData(7, 2)]
    [InlineData(0x200, 3)]
    public void MalformedVersionAndCountAreRejected(int version, int count)
    {
        using var file = Font(version, count);
        Assert.Throws<InvalidDataException>(() => XfcFont.Read(file));
    }

    [Theory]
    [InlineData(1040, false, false)]
    [InlineData(1040, true, false)]
    [InlineData(1040, false, true)]
    [InlineData(0, false, false)]
    [InlineData(0, true, false)]
    [InlineData(0, false, true)]
    public void DuplicateCodesUseLastDescriptorIncludingMissingSlots(int code, bool firstMissing, bool lastMissing)
    {
        using var file = Font(0x200, 2, chars =>
        {
            BinaryPrimitives.WriteUInt16LittleEndian(chars.AsSpan(32), (ushort)code);
            BinaryPrimitives.WriteInt16LittleEndian(chars.AsSpan(28), (short)(firstMissing ? -1 : 0));
            BinaryPrimitives.WriteUInt16LittleEndian(chars.AsSpan(34 + 32), (ushort)code);
            BinaryPrimitives.WriteInt16LittleEndian(chars.AsSpan(34 + 28), (short)(lastMissing ? -1 : 0));
            BinaryPrimitives.WriteInt16LittleEndian(chars.AsSpan(34 + 30), 11);
            BinaryPrimitives.WriteSingleLittleEndian(chars.AsSpan(34 + 20), 12);
        });
        var font = XfcFont.Read(file);
        var glyph = Assert.Single(font.Glyphs);
        Assert.Equal((ushort)code, glyph.Code);
        Assert.Equal(11, glyph.Advance);
        Assert.Equal(12, glyph.Size.X);
        Assert.Equal(lastMissing, glyph.Missing);
        Assert.Equal(lastMissing ? (FontGlyph?)null : glyph, font.Find((char)code));
        var layout = FontLayout.Create(font, new string((char)code, 1), 22, 0xFFFFFFFF, 100);
        Assert.Equal(lastMissing ? 0 : 11, layout.Width);
        Assert.Equal(lastMissing ? 0 : 1, layout.Glyphs.Count);
    }

    [Fact]
    public void DuplicateCodeDoesNotBypassGeometryValidation()
    {
        using var file = Font(0x200, 2, chars =>
        {
            BinaryPrimitives.WriteUInt16LittleEndian(chars.AsSpan(34 + 32), 1040);
            BinaryPrimitives.WriteSingleLittleEndian(chars.AsSpan(34 + 20), float.NaN);
        });
        Assert.Equal("XFC: геометрия символа.", Assert.Throws<InvalidDataException>(() => XfcFont.Read(file)).Message);
    }

    [Fact]
    public void RelativeSizeCodeDrawsItsRatioWithoutLeavingDigitsInText()
    {
        using var file = Font(0x200, 2);
        var layout = FontLayout.Create(XfcFont.Read(file), "§z05А", 22, 0xFFFFFFFF, 100);
        Assert.Single(layout.Glyphs); Assert.Equal(0.5f, layout.Glyphs[0].Scale); Assert.Equal(3.5f, layout.Width);
    }

    [Theory]
    [InlineData("", 26)]
    [InlineData("plain", 26)]
    [InlineData("§Z18small", 18)]
    [InlineData("§Z32heading", 32)]
    [InlineData("§Z18small§Z32heading", 32)]
    [InlineData("§z05small", 13)]
    [InlineData("§Z00hidden", 0)]
    [InlineData("§Cfffcolor", 26)]
    public void CreditsHeightMatchesOriginalMaximumExplicitSize(string text, float expected)
    { Assert.Equal(expected, FontLayout.FormattedHeight(text, 26)); }

    [Fact]
    public void LayoutMeasuresTheSameStyledGlyphsAndTrimsWrappedSpaces()
    {
        using var file = Font(0x200, 2);
        var font = XfcFont.Read(file);
        var layout = FontLayout.Create(font, "А  A  ", 22, 0x80FFFFFF, 15);
        Assert.Equal(2, layout.Lines.Count); Assert.All(layout.Lines, line => Assert.Equal(7, line));
        Assert.Equal(44, layout.Height);
        Assert.Equal(1, layout.Glyphs[1].Line);
        Assert.Equal(new System.Numerics.Vector2(0, 22), layout.Glyphs[1].Position);
        layout = FontLayout.Create(font, "§Cf00А§c§Z11A§zА", 22, 0x80FFFFFF, 100);
        Assert.Equal(17.5f, layout.Width);
        Assert.Equal(0x80FF0000u, layout.Glyphs[0].Color);
        Assert.Equal(0x80FFFFFFu, layout.Glyphs[1].Color);
        Assert.Equal(0.5f, layout.Glyphs[1].Scale);
        Assert.Equal(1, layout.Glyphs[2].Scale);
        Assert.Equal(14, FontLayout.Create(font, "А\nAA", 22, 0xFFFFFFFF, 100).Width);
    }

    private static DataFile Font(int version, int count, Action<byte[]>? edit = null)
    {
        var stride = version == 0 ? 32 : 34;
        var chars = new byte[2 * stride];
        for (var i = 0; i < 2; i++)
        {
            var at = chars.AsSpan(i * stride);
            BinaryPrimitives.WriteSingleLittleEndian(at[12..], 1);
            BinaryPrimitives.WriteSingleLittleEndian(at[16..], 1);
            BinaryPrimitives.WriteSingleLittleEndian(at[20..], 8);
            BinaryPrimitives.WriteSingleLittleEndian(at[24..], 22);
            BinaryPrimitives.WriteInt16LittleEndian(at[30..], 7);
            if (version != 0) { BinaryPrimitives.WriteUInt16LittleEndian(at[32..], (ushort)(i == 0 ? 1040 : 65)); }
        }
        var original = new byte[4]; BinaryPrimitives.WriteSingleLittleEndian(original, 22);
        edit?.Invoke(chars);
        var mip = new byte[25];
        DataFileBuilder.WriteInt32(mip, 0, ImageMip.HeaderVersion);
        DataFileBuilder.WriteInt32(mip, 8, 1);
        DataFileBuilder.WriteInt32(mip, 12, 1);
        DataFileBuilder.WriteInt32(mip, 16, 1);
        DataFileBuilder.WriteInt32(mip, 20, (int)ImageFormat.Alpha8);
        return DataFile.Read(new MemoryStream(DataFileBuilder.Build(true, TestNode.Leaf("CHARDESC", chars, count, version), TestNode.Leaf("ORIGINALSIZE", original), TestNode.Leaf("MIPMAP", mip))));
    }
}
