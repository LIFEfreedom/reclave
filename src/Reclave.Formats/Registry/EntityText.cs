using System.Text;

namespace Reclave.Formats.Registry;

/// <summary>
/// Entity-style text, the form of the .xtx surface files: <c>{ "KEY" "VALUE" ... { nested block } }</c>
/// with <c>//</c> and <c>/* */</c> comments. Unlike <see cref="RegistryText"/>, a <c>{</c> opens an
/// anonymous block instead of the children of the key before it. A block becomes a node with an empty key: its pairs are children with a key and
/// a value, its nested blocks are children with an empty key, both in file order.
/// </summary>
public static class EntityText
{
    public static RegistryNode Load(string path) => Parse(RegistryText.Decode(File.ReadAllBytes(path)));

    /// <summary>Returns a root node whose children are the top-level blocks.</summary>
    /// <exception cref="InvalidDataException">The text is not a sequence of well-formed blocks.</exception>
    public static RegistryNode Parse(string text)
    {
        var parser = new Parser(text);
        var root = new RegistryNode("", "");
        while (parser.Next() is { } token)
        {
            if (token != "{" || parser.LastQuoted)
            {
                throw parser.Error("expected '{'");
            }

            root.Add(parser.ParseBlock());
        }

        return root;
    }

    private sealed class Parser(string text)
    {
        private int _position;

        public bool LastQuoted { get; private set; }

        public RegistryNode ParseBlock(int depth = 0)
        {
            if (depth > 64)
            {
                throw Error("entity nesting exceeds 64");
            }

            var block = new RegistryNode("", "");
            while (true)
            {
                var token = Next() ?? throw Error("missing '}'");
                if (!LastQuoted && token == "}")
                {
                    return block;
                }

                if (!LastQuoted && token == "{")
                {
                    block.Add(ParseBlock(depth + 1));
                    continue;
                }

                var value = Next();
                if (value is null || (!LastQuoted && value is "{" or "}"))
                {
                    throw Error($"key '{token}' has no value");
                }

                block.Add(new RegistryNode(token, value));
            }
        }

        /// <summary>The next token: a brace, a quoted string or a bare word; null at the end.</summary>
        public string? Next()
        {
            SkipTrivia();
            LastQuoted = false;
            if (_position >= text.Length)
            {
                return null;
            }

            var c = text[_position];
            if (c is '{' or '}')
            {
                _position++;
                return c.ToString();
            }

            if (c == '"')
            {
                LastQuoted = true;
                var value = new StringBuilder();
                _position++;
                while (_position < text.Length && text[_position] != '"')
                {
                    value.Append(text[_position++]);
                }

                if (_position >= text.Length)
                {
                    throw Error("unterminated string");
                }

                _position++;
                return value.ToString();
            }

            var start = _position;
            while (_position < text.Length && !char.IsWhiteSpace(text[_position]) && text[_position] is not ('{' or '}' or '"'))
            {
                _position++;
            }

            return text[start.._position];
        }

        public InvalidDataException Error(string message)
        {
            var line = 1 + text.AsSpan(0, Math.Min(_position, text.Length)).Count('\n');
            return new InvalidDataException($"Line {line}: {message}.");
        }

        private void SkipTrivia()
        {
            while (_position < text.Length)
            {
                if (char.IsWhiteSpace(text[_position]))
                {
                    _position++;
                }
                else if (text[_position] == '/' && _position + 1 < text.Length && text[_position + 1] == '/')
                {
                    while (_position < text.Length && text[_position] is not ('\r' or '\n'))
                    {
                        _position++;
                    }
                }
                else if (text[_position] == '/' && _position + 1 < text.Length && text[_position + 1] == '*')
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
    }
}
