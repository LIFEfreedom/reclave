namespace Reclave.Formats.DataFiles;

/// <summary>One node of a <see cref="DataFile"/>: a named data block that may also own a sub-directory.</summary>
public sealed class DataFileEntry
{
    internal DataFileEntry(string name, int nodeOffset, int dataOffset, int dataSize, int userData0, int userData1)
    {
        Name = name;
        NodeOffset = nodeOffset;
        DataOffset = dataOffset;
        DataSize = dataSize;
        UserData0 = userData0;
        UserData1 = userData1;
    }

    public string Name { get; }

    /// <summary>File offset of the 0x30-byte node itself.</summary>
    public int NodeOffset { get; }

    public int DataOffset { get; }

    public int DataSize { get; }

    /// <summary>Owner-defined; array entries store the element count here.</summary>
    public int UserData0 { get; }

    /// <summary>Owner-defined; array entries store the element format version here.</summary>
    public int UserData1 { get; }

    // Array.Empty is the runtime's own shared empty: no static of ours holds the default.
    public IReadOnlyList<DataFileEntry> Children { get; private set; } = Array.Empty<DataFileEntry>();

    public bool IsDirectory => Children.Count > 0;

    /// <summary>First direct child with this exact name, or null.</summary>
    public DataFileEntry? Find(string name)
    {
        foreach (var child in Children)
        {
            if (string.Equals(child.Name, name, StringComparison.Ordinal))
            {
                return child;
            }
        }

        return null;
    }

    /// <summary>All direct children with this exact name, in file order.</summary>
    public IEnumerable<DataFileEntry> FindAll(string name) =>
        Children.Where(child => string.Equals(child.Name, name, StringComparison.Ordinal));

    internal void SetChildren(DataFileEntry[] children) => Children = children;

    public override string ToString() => IsDirectory ? Name + "/" : Name;
}
