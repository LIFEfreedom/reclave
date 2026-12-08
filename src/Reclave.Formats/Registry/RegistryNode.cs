namespace Reclave.Formats.Registry;

/// <summary>
/// One node of a Starbreeze registry (CRegistry): a key, a string value and ordered children.
/// Keys repeat (e.g. several *include) and compare case-insensitively; a lookup by key finds the
/// first child with it, as CRegistry_Dynamic::FindIndex does (MSystem.dll 100AE730).
/// </summary>
public sealed class RegistryNode
{
    private readonly List<RegistryNode> _children = [];

    public RegistryNode(string key, string value)
    {
        Key = key;
        Value = value;
    }

    public string Key { get; set; }

    public string Value { get; set; }

    public IReadOnlyList<RegistryNode> Children => _children;

    /// <summary>Index of the first direct child with this key, ignoring case, or -1.</summary>
    // ReviewV2 №174: ручной цикл вместо замыкания — поиск по реестру идёт на каждый кадр.
    public int IndexOf(string key)
    {
        for (var i = 0; i < _children.Count; i++)
        {
            if (string.Equals(_children[i].Key, key, StringComparison.OrdinalIgnoreCase)) { return i; }
        }
        return -1;
    }

    /// <summary>First direct child with this key, ignoring case.</summary>
    public RegistryNode? Find(string key) => IndexOf(key) is var index and >= 0 ? _children[index] : null;

    /// <summary>All direct children with this key, ignoring case, in order.</summary>
    public IEnumerable<RegistryNode> FindAll(string key) =>
        _children.Where(child => string.Equals(child.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Value of the first child with this key, or null.</summary>
    public string? GetValue(string key) => Find(key)?.Value;

    /// <summary>
    /// Sets the value of the first child with this key, or adds the key at the end
    /// (CRegistry_Dynamic::SetKey, MSystem.dll 100A9790).
    /// </summary>
    public void SetValue(string key, string value)
    {
        if (Find(key) is { } child)
        {
            child.Value = value;
        }
        else
        {
            _children.Add(new RegistryNode(key, value));
        }
    }

    public void Add(RegistryNode child) => _children.Add(child);

    public void SetChild(int index, RegistryNode child) => _children[index] = child;

    public void RemoveAt(int index) => _children.RemoveAt(index);

    /// <summary>Deep copy of this node and its subtree.</summary>
    public RegistryNode Clone()
    {
        var copy = new RegistryNode(Key, Value);
        foreach (var child in _children)
        {
            copy.Add(child.Clone());
        }

        return copy;
    }

    public override string ToString() => Value.Length == 0 ? Key : Key + " " + Value;
}
