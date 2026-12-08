using System.Globalization;
using System.Numerics;

namespace Reclave.Formats.Fonts;

public readonly record struct PlacedGlyph(FontGlyph Glyph, Vector2 Position, float Scale, uint Color, int Line);

/// <summary>Измерение и рисование используют одни глифы, стили и перенос слов.</summary>
public sealed record FontLayout(IReadOnlyList<PlacedGlyph> Glyphs, IReadOnlyList<float> Lines, float Height)
{
    public float Width => Lines.Count == 0 ? 0 : Lines.Max();

    /// <summary>GW100095C0: высота титров — максимум явно заданных §Znn/§znn, иначе базовый кегль.</summary>
    public static float FormattedHeight(string text, float size)
    {
        if (!float.IsFinite(size) || size <= 0) { throw new ArgumentOutOfRangeException(nameof(size)); }
        var height = -1f;
        for (var i = 0; i + 3 < text.Length; i++)
        {
            if (text[i] != '§' || text[i + 1] is not ('Z' or 'z') || !char.IsAsciiDigit(text[i + 2]) || !char.IsAsciiDigit(text[i + 3])) { continue; }
            var points = (text[i + 2] - '0') * 10 + text[i + 3] - '0';
            height = Math.Max(height, text[i + 1] == 'Z' ? points : points * size / 10);
            i += 3;
        }
        return height < 0 ? size : height;
    }

    public static FontLayout Create(XfcFont font, string text, float size, uint color, float width)
    {
        if (!float.IsFinite(size) || size <= 0 || !float.IsFinite(width) || width <= 0) { throw new ArgumentOutOfRangeException(nameof(size)); }
        var glyphs = new List<PlacedGlyph>();
        var lines = new List<float>();
        var word = new List<PlacedGlyph>();
        var currentSize = size;
        var currentColor = color;
        var x = 0f; var y = 0f; var lineHeight = size; var spaces = 0f;
        for (var i = 0; i < text.Length;)
        {
            if (text[i] == '\r') { i++; continue; }
            if (text[i] == '\n') { lines.Add(x); x = spaces = 0; y += lineHeight; lineHeight = currentSize; i++; continue; }
            if (char.IsWhiteSpace(text[i]))
            {
                if (x > 0) { spaces += (font.Find(' ')?.Advance ?? font.OriginalSize * 0.4f) * currentSize / font.OriginalSize; }
                i++; continue;
            }
            word.Clear(); var length = 0f; var wordHeight = currentSize;
            while (i < text.Length && !char.IsWhiteSpace(text[i]))
            {
                if (Style(text, ref i, size, color, ref currentSize, ref currentColor)) { continue; }
                if (font.Find(text[i]) is { } glyph)
                {
                    var scale = currentSize / font.OriginalSize;
                    word.Add(new PlacedGlyph(glyph, new Vector2(length, 0), scale, currentColor, 0));
                    length += glyph.Advance * scale;
                    wordHeight = Math.Max(wordHeight, currentSize);
                }
                i++;
            }
            if (word.Count == 0) { continue; }
            if (x > 0 && x + spaces + length > width) { lines.Add(x); x = spaces = 0; y += lineHeight; lineHeight = currentSize; }
            x += spaces; spaces = 0;
            foreach (var glyph in word) { glyphs.Add(glyph with { Position = glyph.Position + new Vector2(x, y), Line = lines.Count }); }
            x += length;
            lineHeight = Math.Max(lineHeight, wordHeight);
        }
        lines.Add(x);
        return new FontLayout(glyphs, lines, y + lineHeight);
    }

    private static bool Style(string text, ref int at, float defaultSize, uint defaultColor, ref float size, ref uint color)
    {
        if (text[at] != '§' || at + 1 >= text.Length) { return false; }
        switch (text[at + 1])
        {
            case 'C' when at + 4 < text.Length && ushort.TryParse(text.AsSpan(at + 2, 3), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb):
                color = (color & 0xFF000000) | (uint)((((rgb >> 8) & 15) * 17 << 16) | (((rgb >> 4) & 15) * 17 << 8) | ((rgb & 15) * 17));
                at += 5; return true;
            case 'Z' when at + 3 < text.Length && byte.TryParse(text.AsSpan(at + 2, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var points) && points > 0:
                size = points; at += 4; return true;
            case 'c': color = defaultColor; at += 2; return true;
            case 'z' when at + 3 < text.Length && byte.TryParse(text.AsSpan(at + 2, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var ratio):
                size = ratio * defaultSize / 10; at += 4; return true;
            case 'z': size = defaultSize; at += 2; return true;
            default: return false;
        }
    }
}
