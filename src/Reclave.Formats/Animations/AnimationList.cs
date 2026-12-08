using System.Globalization;
using Reclave.Formats.Registry;

namespace Reclave.Formats.Animations;

/// <summary>
/// A cell of an animation list: the name the list gives it and the sequence <c>File:N</c> it
/// points at, <see cref="File"/> relative to Sbz1\Anim without the extension. An empty cell (a
/// <c>*-</c> placeholder, an empty value) has no file.
/// </summary>
public sealed record AnimationListEntry(string Name, string File, int Sequence)
{
    public bool IsEmpty => File.Length == 0;

    /// <summary>
    /// A value <c>File:N</c> as CWRes_AnimList reads it (GameWorld.dll 10087C40): the text before
    /// the first ':' is the file, the number after it is kept as a byte. No file, no sequence.
    /// </summary>
    public static AnimationListEntry Parse(string name, string value)
    {
        var colon = value.IndexOf(':', StringComparison.Ordinal);
        var file = (colon < 0 ? value : value[..colon]).Trim();
        return file.Length == 0
            ? new AnimationListEntry(name, "", 0)
            : new AnimationListEntry(name, file, colon < 0 ? 0 : LeadingInteger(value.AsSpan(colon + 1)) & 0xFF);
    }

    // atoi: optional blanks and sign, then digits up to the first other character.
    private static int LeadingInteger(ReadOnlySpan<char> text)
    {
        text = text.TrimStart();
        var end = text.Length > 0 && text[0] is '+' or '-' ? 1 : 0;
        while (end < text.Length && char.IsAsciiDigit(text[end]))
        {
            end++;
        }

        return int.TryParse(text[..end], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }
}

/// <summary>
/// An animation list, the resource of a character's ANIMLIST key (CWRes_AnimList, GameWorld.dll
/// 10087C40): Sbz1\Anim\&lt;name&gt;.xrg holds <c>*ANIMLIST base { *Name File:N ... }</c>; a
/// cell's number is its position in the block. A list with a base is laid over it the way
/// templates merge (a key of the base takes the derived value unless that is empty, new keys go at
/// the end), and so on down the chain; the base order stays. See analysis/gameplay/character.md.
/// </summary>
public sealed class AnimationList
{
    /// <summary>The engine refuses longer lists.</summary>
    public const int MaxEntries = 256;

    private AnimationList(string name, string[] chain, AnimationListEntry[] entries)
    {
        Name = name;
        Chain = chain;
        Entries = entries;
    }

    public string Name { get; }

    /// <summary>The files merged, the list itself first and its last base at the end.</summary>
    public IReadOnlyList<string> Chain { get; }

    public IReadOnlyList<AnimationListEntry> Entries { get; }

    /// <summary>The cell with this number, or null when there is none or it is empty.</summary>
    public AnimationListEntry? Find(int number) =>
        number >= 0 && number < Entries.Count && !Entries[number].IsEmpty ? Entries[number] : null;

    /// <summary>
    /// Loads <c>name.xrg</c> from the Anim directory with its bases. File names compare without
    /// case, as on the original's file system. A base that names a list already in the chain ends
    /// it (Anim_Golem names itself; the engine would loop).
    /// </summary>
    /// <exception cref="FileNotFoundException">There is no list of that name.</exception>
    /// <exception cref="InvalidDataException">A file is not an animation list, or the list is too long.</exception>
    public static AnimationList Load(string animDirectory, string name)
    {
        var files = Directory.EnumerateFiles(animDirectory)
            .Where(path => string.Equals(Path.GetExtension(path), ".xrg", StringComparison.OrdinalIgnoreCase))
            .GroupBy(path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var chain = new List<(string Name, RegistryNode List)>();
        for (var current = name; current.Length > 0 && files.TryGetValue(current, out var path);)
        {
            if (chain.Exists(item => string.Equals(item.Name, current, StringComparison.OrdinalIgnoreCase)))
            {
                break;
            }

            var root = RegistryText.Load(path);
            var list = root.Children.Count > 0 ? root.Children[0] : null;
            if (list is null || !string.Equals(list.Key, "ANIMLIST", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"{Path.GetFileName(path)} is not an animation list.");
            }

            chain.Add((current, list));
            current = list.Value.Trim();
        }

        if (chain.Count == 0)
        {
            throw new FileNotFoundException($"No animation list '{name}' in {animDirectory}.");
        }

        return Merge(name, chain.Select(item => item.Name), chain.Select(item => item.List));
    }

    /// <summary>Merges ANIMLIST blocks given from the list itself down to its last base.</summary>
    /// <exception cref="InvalidDataException">The merged list has more than <see cref="MaxEntries"/> cells.</exception>
    public static AnimationList Merge(string name, IEnumerable<string> chain, IEnumerable<RegistryNode> lists)
    {
        RegistryNode? merged = null;
        foreach (var list in lists)
        {
            var copy = list.Clone();
            if (merged is not null)
            {
                TemplateLibrary.CopyDir(copy, merged);
            }

            merged = copy;
        }

        var cells = merged?.Children ?? [];
        if (cells.Count > MaxEntries)
        {
            throw new InvalidDataException($"The animation list '{name}' has {cells.Count} cells, more than {MaxEntries}.");
        }

        return new AnimationList(name, [.. chain], [.. cells.Select(cell => AnimationListEntry.Parse(cell.Key, cell.Value))]);
    }
}
