using System.Collections.Immutable;
using System.Globalization;

namespace Reclave.Engine;

/// <summary>One key of a procedural model's parameter string, in the order the string gives them.</summary>
/// <param name="Key">The key in upper case, trimmed; the part's position for a part that starts with '='.</param>
/// <param name="Value">The text after the first '=', trimmed; empty for a part without '='.</param>
/// <param name="Position">The part's number among all parts of the string, empty ones counted.</param>
public readonly record struct ProceduralModelParameter(string Key, string Value, int Position);

/// <summary>
/// The parameter string of a procedural model, the text after the first ':' of its name, as
/// CXR_Model_Custom splits it before handing every key to slot 30 (GameClasses.dll 1003B7B0, called
/// from slot 35 of Disc, DynLight, ExpandRing, ExpandSphere, InstantTrail, Particles, Particles2,
/// ParticlesOpt, SpeedTrail, Sphere and Sprite2). Parts are separated by ','; the first part is
/// trimmed, an empty part is skipped but counted. A part is split at its first '=': the key is the text
/// before it in upper case (a–z and Latin-1 à…þ), a part without '=' is all key with an empty value, and
/// a key that is empty before trimming gets the part's position as its name ("0", "1", …); both sides
/// are then trimmed of spaces, tabs, CR, LF and backspace. A part of blanks other than the first gives
/// an empty key, as the original's does.
/// </summary>
public static class ProceduralModelParameters
{
    /// <summary>The class part of a model name and its parameter string; no ':' gives no parameters.</summary>
    public static (string ClassName, string Parameters) Split(string model)
    {
        var colon = model.IndexOf(':', StringComparison.Ordinal);
        return colon < 0 ? (model, "") : (model[..colon], model[(colon + 1)..]);
    }

    /// <summary>The keys of a model name's parameter string (<see cref="Split"/>).</summary>
    public static ImmutableArray<ProceduralModelParameter> OfModel(string model) => Parse(Split(model).Parameters);

    /// <summary>The keys of a parameter string, in order; null or empty gives none.</summary>
    public static ImmutableArray<ProceduralModelParameter> Parse(string? parameters)
    {
        if (string.IsNullOrEmpty(parameters))
        {
            return [];
        }

        var result = ImmutableArray.CreateBuilder<ProceduralModelParameter>();
        var rest = parameters;
        var part = Trim(Separate(ref rest, ','));
        for (var position = 0; rest.Length > 0 || part.Length > 0; position++)
        {
            if (part.Length > 0)
            {
                var value = part;
                var key = Upper(Separate(ref value, '='));
                if (key.Length == 0)
                {
                    key = position.ToString(CultureInfo.InvariantCulture);
                }

                result.Add(new ProceduralModelParameter(Trim(key), Trim(value), position));
            }

            part = Separate(ref rest, ',');
        }

        return result.ToImmutable();
    }

    // CStr::GetStrSep: the text before the first separator, the rest after it left in text; without
    // a separator all of it, text left empty.
    private static string Separate(ref string text, char separator)
    {
        var index = text.IndexOf(separator, StringComparison.Ordinal);
        if (index < 0)
        {
            var all = text;
            text = "";
            return all;
        }

        var head = text[..index];
        text = text[(index + 1)..];
        return head;
    }

    private static string Trim(string text) => text.Trim('\b', '\t', '\n', '\r', ' ');

    private static string Upper(string text) => string.Create(text.Length, text, static (span, source) =>
    {
        for (var i = 0; i < span.Length; i++)
        {
            var c = source[i];
            span[i] = c is >= 'a' and <= 'z' or >= 'à' and < 'ÿ' ? (char)(c - 32) : c;
        }
    });
}
