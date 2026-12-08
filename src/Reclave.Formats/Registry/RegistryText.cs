using System.Text;

namespace Reclave.Formats.Registry;

/// <summary>
/// Text registry (.xrg): <c>*KEY value</c> (or <c>"KEY" "value"</c>) nodes, <c>{ }</c> blocks of
/// children, <c>//</c> and <c>/* */</c> comments. Quoted text uses <c>\\</c> and <c>\"</c> escapes.
/// The value rules were inferred from the game files, not from the original parser: see
/// analysis/formats/registry.md.
/// </summary>
public static class RegistryText
{
    public static RegistryNode Load(string path) => Parse(Decode(File.ReadAllBytes(path)));

    /// <summary>UTF-16LE or UTF-8 when a BOM says so, otherwise Latin-1 (the game's single-byte files).</summary>
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            return Encoding.Unicode.GetString(bytes[2..]);
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            return Encoding.UTF8.GetString(bytes[3..]);
        }

        return Encoding.Latin1.GetString(bytes);
    }

    /// <summary>Returns a root node with an empty key; the top-level keys are its children.</summary>
    /// <exception cref="InvalidDataException">The text is not a well-formed registry.</exception>
    public static RegistryNode Parse(string text)
    {
        var parser = new Parser(text);
        var root = new RegistryNode("", "");
        parser.ParseBlock(root, closed: false);
        return root;
    }

    private sealed class Parser(string text)
    {
        private int _position;

        public void ParseBlock(RegistryNode parent, bool closed, int depth = 0)
        {
            if (depth > 64) { throw Error("registry nesting exceeds 64"); }
            while (true)
            {
                SkipTrivia(stopAtNewline: false);
                if (_position >= text.Length)
                {
                    if (closed)
                    {
                        throw Error("missing '}'");
                    }

                    return;
                }

                switch (text[_position])
                {
                    case '}':
                        if (!closed)
                        {
                            throw Error("unexpected '}'");
                        }

                        _position++;
                        return;

                    case '{':
                        if (parent.Children.Count == 0)
                        {
                            throw Error("'{' without a key");
                        }

                        _position++;
                        ParseBlock(parent.Children[^1], closed: true, depth + 1);
                        break;

                    case '*':
                        _position++;
                        SkipSpaces();
                        var key = ReadKey();
                        parent.Add(new RegistryNode(key, ReadValue()));
                        break;

                    case '"':
                        // Quake-style "KEY" "VALUE" pair (three lines of Templates.xrg).
                        var quotedKey = new StringBuilder();
                        ReadQuoted(quotedKey, multiline: false);
                        if (quotedKey.Length == 0)
                        {
                            throw Error("bad quoted key");
                        }

                        parent.Add(new RegistryNode(quotedKey.ToString(), ReadValue()));
                        break;

                    default:
                        throw Error($"unexpected '{text[_position]}'");
                }
            }
        }

        private string ReadKey()
        {
            var start = _position;
            while (_position < text.Length && !char.IsWhiteSpace(text[_position]) && text[_position] is not ('{' or '}'))
            {
                _position++;
            }

            return start == _position ? throw Error("empty key") : text[start.._position];
        }

        // The value ends at a line break, a brace, a comment, or whitespace before the next *KEY
        // (GUI files put several keys on one line). Quoted pieces lose their quotes and are joined
        // with the text between them: "NonPushable"+"noblink" gives NonPushable+noblink.
        private string ReadValue()
        {
            SkipSpaces();
            if (AtLineEnd())
            {
                // A quoted value may start on the next line (*vpheader, *script_test).
                var afterKey = _position;
                SkipTrivia(stopAtNewline: false);
                if (_position >= text.Length || text[_position] != '"')
                {
                    _position = afterKey;
                    return "";
                }
            }

            var value = new StringBuilder();
            var first = true;
            var quotedEnd = -1;
            while (_position < text.Length)
            {
                var c = text[_position];
                if (c == '"')
                {
                    ReadQuoted(value, multiline: first);
                    quotedEnd = value.Length;
                }
                else if (c == ';' && quotedEnd >= 0)
                {
                    // StringTable_Rus: внешний ; завершает строку, внутренний ; остаётся текстом.
                    value.Length = quotedEnd;
                    _position++;
                    break;
                }
                else if (c is '\r' or '\n' or '{' or '}' || AtComment())
                {
                    break;
                }
                else if (c is ' ' or '\t')
                {
                    var spaces = _position;
                    SkipSpaces();
                    if (AtLineEnd() || text[_position] is '*' or '{' or '}' || AtComment())
                    {
                        break;
                    }

                    value.Append(text, spaces, _position - spaces);
                }
                else
                {
                    value.Append(c);
                    _position++;
                    quotedEnd = -1;
                }

                first = false;
            }

            return value.ToString();
        }

        // Only the piece that opens a value may span lines; a later quote left open at the end
        // of its line is a stray character (*TEXT "..."" in the GUI files) and is dropped.
        private void ReadQuoted(StringBuilder value, bool multiline)
        {
            var start = _position++;
            var piece = new StringBuilder();
            while (_position < text.Length)
            {
                var c = text[_position++];
                if (c == '"')
                {
                    value.Append(piece);
                    return;
                }

                if (c is '\r' or '\n' && !multiline)
                {
                    _position = start + 1;
                    return;
                }

                if (c == '\\' && _position < text.Length && text[_position] is '\\' or '"')
                {
                    c = text[_position++];
                }

                piece.Append(c);
            }

            if (multiline)
            {
                throw Error("unterminated string");
            }

            _position = start + 1;
        }

        private void SkipSpaces()
        {
            while (_position < text.Length && text[_position] is ' ' or '\t')
            {
                _position++;
            }
        }

        private bool AtLineEnd() => _position >= text.Length || text[_position] is '\r' or '\n';

        // A comment starts at "//" or "/*" at the start of a value or after whitespace
        // (so values such as "a//b" survive).
        private bool AtComment() =>
            _position + 1 < text.Length && text[_position] == '/' && text[_position + 1] is '/' or '*' &&
            (_position == 0 || char.IsWhiteSpace(text[_position - 1]));

        private void SkipTrivia(bool stopAtNewline)
        {
            while (_position < text.Length)
            {
                var c = text[_position];
                if (c is '\r' or '\n' && stopAtNewline)
                {
                    return;
                }

                if (char.IsWhiteSpace(c))
                {
                    _position++;
                }
                else if (c == '/' && _position + 1 < text.Length && text[_position + 1] == '/')
                {
                    while (_position < text.Length && text[_position] is not ('\r' or '\n'))
                    {
                        _position++;
                    }
                }
                else if (c == '/' && _position + 1 < text.Length && text[_position + 1] == '*')
                {
                    var end = text.IndexOf("*/", _position + 2, StringComparison.Ordinal);
                    _position = end < 0 ? throw Error("unterminated comment") : end + 2;
                }
                else
                {
                    return;
                }
            }
        }

        private InvalidDataException Error(string message)
        {
            var line = 1;
            for (var i = 0; i < Math.Min(_position, text.Length); i++)
            {
                if (text[i] == '\n')
                {
                    line++;
                }
            }

            return new InvalidDataException($"Registry text, line {line}: {message}.");
        }
    }
}
