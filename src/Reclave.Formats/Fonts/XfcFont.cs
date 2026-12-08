using System.Buffers.Binary;
using System.Numerics;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Images;

namespace Reclave.Formats.Fonts;

/// <summary>Описатель символа XFC; код символа не обязан совпадать с индексом записи.</summary>
public readonly record struct FontGlyph(ushort Code, Vector4 Uv, Vector2 Size, short Advance, bool Missing);

/// <summary>Шрифт XFC с исходным кеглем, описателями и цепочкой мипов.</summary>
public sealed class XfcFont
{
    private readonly Dictionary<ushort, FontGlyph> _glyphs;

    private XfcFont(float originalSize, Dictionary<ushort, FontGlyph> glyphs, ImageMip[] mips)
    {
        OriginalSize = originalSize;
        _glyphs = glyphs;
        Mips = mips;
    }

    public float OriginalSize { get; }
    public IReadOnlyCollection<FontGlyph> Glyphs => _glyphs.Values;
    public IReadOnlyList<ImageMip> Mips { get; }
    public FontGlyph? Find(char code) => _glyphs.TryGetValue(code, out var glyph) && !glyph.Missing ? glyph : null;

    public static XfcFont Open(string path)
    {
        using var file = DataFile.Open(path);
        return Read(file);
    }

    public static XfcFont Read(DataFile file)
    {
        var entry = file.Find("CHARDESC") ?? throw new InvalidDataException("XFC: отсутствует CHARDESC.");
        var stride = entry.UserData1 switch { 0 => 32, 0x200 => 34, _ => throw new InvalidDataException("XFC: версия CHARDESC.") };
        if (entry.UserData0 is < 1 or > 65536) { throw new InvalidDataException("XFC: число символов."); }
        var data = file.ReadData(entry);
        if (data.Length != entry.UserData0 * stride) { throw new InvalidDataException("XFC: размер CHARDESC."); }
        var original = file.Find("ORIGINALSIZE") is { } size ? file.ReadData(size) : null;
        if (original is not null && original.Length != 4) { throw new InvalidDataException("XFC: ORIGINALSIZE."); }
        var originalSize = original is null ? 1 : BinaryPrimitives.ReadSingleLittleEndian(original);
        if (!float.IsFinite(originalSize) || originalSize <= 0) { throw new InvalidDataException("XFC: кегль."); }
        var glyphs = new Dictionary<ushort, FontGlyph>();
        for (var i = 0; i < entry.UserData0; i++)
        {
            var at = data.AsSpan(i * stride, stride);
            var code = entry.UserData1 == 0 ? (ushort)i : BinaryPrimitives.ReadUInt16LittleEndian(at[32..]);
            var uv = new Vector4(Read(at, 4), Read(at, 8), Read(at, 12), Read(at, 16));
            var dimensions = new Vector2(Read(at, 20), Read(at, 24));
            var advance = BinaryPrimitives.ReadInt16LittleEndian(at[30..]);
            if (!float.IsFinite(uv.X + uv.Y + uv.Z + uv.W + dimensions.X + dimensions.Y)
                || dimensions.X < 0 || dimensions.Y < 0 || advance < 0)
            { throw new InvalidDataException("XFC: геометрия символа."); }
            var glyph = new FontGlyph(code, uv, dimensions, advance, BinaryPrimitives.ReadInt16LittleEndian(at[28..]) == -1);
            // CRC_CharHash (428B10/42D900/4275B0): последняя запись с этим кодом находится первой.
            glyphs[code] = glyph;
        }

        var mips = file.EnumerateEntries().Where(e => e.Entry.Name == "MIPMAP")
            .Select(e => ImageMip.Parse(file.ReadData(e.Entry))).ToArray();
        if (mips.Length == 0) { throw new InvalidDataException("XFC: нет изображения."); }
        return new XfcFont(originalSize, glyphs, mips);
    }

    private static float Read(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadSingleLittleEndian(data[offset..]);
}
