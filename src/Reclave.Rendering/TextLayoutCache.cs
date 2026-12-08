using Reclave.Formats.Fonts;

namespace Reclave.Rendering;

/// <summary>
/// ReviewV4 #242: the layouts of the overlay's texts, kept by font, text, size and width. The HUD
/// draws the same numbers, labels and subtitles every frame, and each <see cref="FontLayout.Create"/>
/// was three lists and a record. A layout is made in <see cref="Neutral"/> colour, so a text that
/// fades keeps its layout: <see cref="Tint"/> gives every glyph the colour the layout would have
/// given it in the text's own colour. Bounded: past <see cref="Limit"/> layouts it starts over.
/// </summary>
internal sealed class TextLayoutCache
{
    /// <summary>
    /// The colour the layouts are made in: alpha 0 and RGB 000001. A style code §C keeps the alpha
    /// and sets each channel in steps of 0x11, so it never yields this colour; §c gives it back.
    /// </summary>
    internal const uint Neutral = 0x00000001;

    internal const int Limit = 512;

    private readonly Dictionary<Key, FontLayout> _layouts = [];

    public int Count => _layouts.Count;

    public FontLayout Get(XfcFont font, string text, float size, float width)
    {
        var key = new Key(font, text, size, width);
        if (_layouts.TryGetValue(key, out var layout)) { return layout; }
        if (_layouts.Count >= Limit) { _layouts.Clear(); }
        return _layouts[key] = FontLayout.Create(font, text, size, Neutral, width);
    }

    /// <summary>
    /// A glyph's colour for a text drawn in <paramref name="color"/>: the text's colour where the
    /// layout kept <see cref="Neutral"/>, else the style's RGB under the text's alpha - what
    /// <see cref="FontLayout.Create"/> gives with <paramref name="color"/> itself.
    /// </summary>
    public static uint Tint(uint placed, uint color) => placed == Neutral ? color : (color & 0xFF000000) | (placed & 0xFFFFFF);

    private readonly record struct Key(XfcFont Font, string Text, float Size, float Width);
}
