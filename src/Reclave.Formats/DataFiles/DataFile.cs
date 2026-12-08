using System.Buffers.Binary;
using System.Text;

namespace Reclave.Formats.DataFiles;

/// <summary>
/// Starbreeze "MOS DATAFILE2.0" container (CDataFile in MCCDyn.dll): a tree of 0x30-byte nodes
/// linked by file offsets, each pointing at one data block. Layout: analysis/formats/datafile.md.
/// Reads only the node tree up front; data is read on demand. Not thread-safe.
/// </summary>
public sealed class DataFile : IDisposable
{
    public const int NodeSize = 0x30;
    public const int NameSize = 24;
    private const int MaxDepth = 64;

    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private bool _disposed;

    private DataFile(Stream stream, bool leaveOpen, long length, DataFileEntry[] root, int nodeCount)
    {
        _stream = stream;
        _leaveOpen = leaveOpen;
        Length = length;
        Root = root;
        NodeCount = nodeCount;
    }

    public static ReadOnlySpan<byte> Signature => "MOS DATAFILE2.0\0"u8;

    public long Length { get; }

    public IReadOnlyList<DataFileEntry> Root { get; }

    /// <summary>Number of nodes in the tree, the header node excluded.</summary>
    public int NodeCount { get; }

    public static bool HasSignature(ReadOnlySpan<byte> header) => header.StartsWith(Signature);

    public static DataFile Open(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
        try
        {
            return Read(stream, leaveOpen: false);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <exception cref="InvalidDataException">The stream is not a well-formed MOS DATAFILE2.0 file.</exception>
    public static DataFile Read(Stream stream, bool leaveOpen = false)
    {
        if (!stream.CanRead || !stream.CanSeek)
        {
            throw new ArgumentException("The stream must be readable and seekable.", nameof(stream));
        }

        var length = stream.Length;
        if (length < NodeSize)
        {
            throw new InvalidDataException("The file is shorter than a MOS DATAFILE2.0 header.");
        }

        var reader = new TreeReader(stream, length);
        var header = reader.ReadNodeBytes(0);
        if (!HasSignature(header))
        {
            throw new InvalidDataException("Missing the MOS DATAFILE2.0 signature.");
        }

        var root = reader.ReadList(ReadInt32(header, 0x18), depth: 0);
        RejectOverlappingData(root);
        return new DataFile(stream, leaveOpen, length, root, reader.NodeCount);
    }

    // ReviewV6 #277 (F6-1): two entries must not point at the same bytes - N entries
    // sharing one packed block used to unpack it N times, past every per-file budget.
    // The install's files never overlap (ReviewV6 probe: 0 of 699).
    private static void RejectOverlappingData(DataFileEntry[] root)
    {
        var ranges = new List<(long Offset, long End, string Name)>();
        var stack = new Stack<DataFileEntry>(root);
        while (stack.Count > 0)
        {
            var entry = stack.Pop();
            if (entry.DataSize > 0) { ranges.Add((entry.DataOffset, (long)entry.DataOffset + entry.DataSize, entry.Name)); }
            foreach (var child in entry.Children) { stack.Push(child); }
        }

        ranges.Sort();
        for (var i = 1; i < ranges.Count; i++)
        {
            if (ranges[i].Offset < ranges[i - 1].End)
            {
                throw new InvalidDataException($"Data of '{ranges[i].Name}' overlaps data of '{ranges[i - 1].Name}'.");
            }
        }
    }

    /// <summary>Entry at a '/'-separated path of names, taking the first match on each level.</summary>
    public DataFileEntry? Find(string path)
    {
        IReadOnlyList<DataFileEntry> level = Root;
        DataFileEntry? found = null;
        foreach (var name in path.Split('/'))
        {
            found = null;
            foreach (var entry in level)
            {
                if (string.Equals(entry.Name, name, StringComparison.Ordinal))
                {
                    found = entry;
                    break;
                }
            }

            if (found is null)
            {
                return null;
            }

            level = found.Children;
        }

        return found;
    }

    /// <summary>All entries in file order (depth-first), with their depth below the root.</summary>
    public IEnumerable<(DataFileEntry Entry, int Depth)> EnumerateEntries()
    {
        var stack = new Stack<(DataFileEntry Entry, int Depth)>();
        for (var i = Root.Count - 1; i >= 0; i--)
        {
            stack.Push((Root[i], 0));
        }

        while (stack.Count > 0)
        {
            var item = stack.Pop();
            yield return item;
            var children = item.Entry.Children;
            for (var i = children.Count - 1; i >= 0; i--)
            {
                stack.Push((children[i], item.Depth + 1));
            }
        }
    }

    public byte[] ReadData(DataFileEntry entry)
    {
        var data = GC.AllocateUninitializedArray<byte>(entry.DataSize);
        ReadData(entry, 0, data);
        return data;
    }

    /// <summary>Reads <paramref name="destination"/>.Length bytes starting <paramref name="offset"/> bytes into the entry's data.</summary>
    public void ReadData(DataFileEntry entry, int offset, Span<byte> destination)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (offset < 0 || (long)offset + destination.Length > entry.DataSize)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "The range lies outside the entry's data.");
        }

        _stream.Position = (long)entry.DataOffset + offset;
        _stream.ReadExactly(destination);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_leaveOpen)
        {
            _stream.Dispose();
        }
    }

    private static int ReadInt32(ReadOnlySpan<byte> node, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(node[offset..]);

    private sealed class TreeReader(Stream stream, long length)
    {
        private readonly HashSet<int> _visited = [];
        private readonly byte[] _node = new byte[NodeSize];

        public int NodeCount => _visited.Count;

        public ReadOnlySpan<byte> ReadNodeBytes(int offset)
        {
            stream.Position = offset;
            stream.ReadExactly(_node);
            return _node;
        }

        public DataFileEntry[] ReadList(int first, int depth)
        {
            if (depth > MaxDepth)
            {
                throw new InvalidDataException($"Directories are nested deeper than {MaxDepth} levels.");
            }

            var entries = new List<DataFileEntry>();
            for (var offset = first; offset != 0;)
            {
                if (offset < NodeSize || (long)offset + NodeSize > length)
                {
                    throw new InvalidDataException($"Node offset 0x{offset:X} lies outside the file.");
                }

                if (!_visited.Add(offset))
                {
                    throw new InvalidDataException($"Node 0x{offset:X} is linked more than once.");
                }

                var node = ReadNodeBytes(offset);
                var name = DecodeName(node[..NameSize]);
                var next = ReadInt32(node, 0x18);
                var child = ReadInt32(node, 0x1C);
                var dataOffset = ReadInt32(node, 0x20);
                var dataSize = ReadInt32(node, 0x24);
                var entry = new DataFileEntry(name, offset, dataOffset, dataSize, ReadInt32(node, 0x28), ReadInt32(node, 0x2C));
                if (dataOffset < 0 || dataSize < 0 || (long)dataOffset + dataSize > length)
                {
                    throw new InvalidDataException($"Data of '{name}' at node 0x{offset:X} lies outside the file.");
                }

                if (child != 0)
                {
                    entry.SetChildren(ReadList(child, depth + 1));
                }

                entries.Add(entry);
                offset = next;
            }

            return [.. entries];
        }

        private static string DecodeName(ReadOnlySpan<byte> field)
        {
            var end = field.IndexOf((byte)0);
            return Encoding.Latin1.GetString(end < 0 ? field : field[..end]);
        }
    }
}
