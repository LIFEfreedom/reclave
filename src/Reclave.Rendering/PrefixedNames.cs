namespace Reclave.Rendering;

/// <summary>
/// A resource name with its prefix, made once for each name (review V9, R9-3): the overlay asked for
/// <c>"XMD:" + name</c> every frame. At most <see cref="Limit"/> names are kept; past it the cache starts anew.
/// </summary>
internal sealed class PrefixedNames(string prefix)
{
    internal const int Limit = 256;
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);

    public string Get(string name)
    {
        if (_names.TryGetValue(name, out var full)) { return full; }
        if (_names.Count >= Limit) { _names.Clear(); }
        return _names[name] = prefix + name;
    }
}
