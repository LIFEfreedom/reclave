using System.Globalization;
using Reclave.Formats.Registry;

namespace Reclave.Formats.Sounds;

/// <summary>
/// One line of a dialogue (CDialogueItem, GameWorld.dll 1008E1C0): the SFX it plays — the item's
/// own value, else SOUND —, the subtitle's TEXT as stored (Russian as CP1251 bytes in U+00C0…U+00FF;
/// a <c>§L</c> key names a string table entry), how long it shows (−1 for ever), its colour, size,
/// placement (0 bottom, 1 middle, 2 top) and FLAGS (bit 1: shown with SUBTITLES_OFF).
/// </summary>
public sealed record DialogueItem(int Number, string Sound, string Text, float SubtitleDuration, uint Color, int Size, int Placement, int Flags);

/// <summary>
/// A dialogue, the resource <c>DLG:name</c> (CWRes_Dialogue, GameWorld.dll 1008D500;
/// analysis/engine/sound.md §Диалоги): <c>Dialogues\name.xrg</c> holds <c>*dialogue [parent]</c> and
/// its items <c>*number [sound]</c>, a line or a block. A dialogue with a parent is laid over it the
/// way templates merge (CopyDir): a value that is not empty wins, an empty one changes nothing — so
/// empty values cannot silence a parent's sound (Dlg_Vulture keeps Default's steps) —, items of one
/// number merge key by key, new ones go at the end; the chain ends at an empty parent.
/// </summary>
public sealed class Dialogue
{
    /// <summary>Items are numbered up to this ("invalid index").</summary>
    public const int MaxNumber = 512;

    private readonly Dictionary<int, DialogueItem> _items;

    private Dialogue(string name, string[] chain, Dictionary<int, DialogueItem> items)
    {
        Name = name;
        Chain = chain;
        _items = items;
    }

    public string Name { get; }

    /// <summary>The files merged, the dialogue itself first and its last parent at the end.</summary>
    public IReadOnlyList<string> Chain { get; }

    public IReadOnlyCollection<DialogueItem> Items => _items.Values;

    /// <summary>The item of a number, or null ("Dialogue id %i does not exist").</summary>
    public DialogueItem? Find(int number) => _items.GetValueOrDefault(number);

    /// <summary>
    /// Loads <c>name.xrg</c> from the Dialogues directory with its parents; names compare without
    /// case. A parent already in the chain ends it.
    /// </summary>
    /// <exception cref="FileNotFoundException">There is no dialogue of that name ("Dialogue %s does not exist").</exception>
    /// <exception cref="InvalidDataException">A file is not a dialogue, or an item's number is wrong or repeated.</exception>
    public static Dialogue Load(string directory, string name)
    {
        var files = Directory.EnumerateFiles(directory)
            .Where(path => string.Equals(Path.GetExtension(path), ".xrg", StringComparison.OrdinalIgnoreCase))
            .GroupBy(path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var chain = new List<(string Name, RegistryNode Dialogue)>();
        for (var current = name.Trim(); current.Length > 0 && files.TryGetValue(current, out var path);)
        {
            if (chain.Exists(item => string.Equals(item.Name, current, StringComparison.OrdinalIgnoreCase)))
            {
                break;
            }

            var root = RegistryText.Load(path);
            var dialogue = root.Children.Count > 0 ? root.Children[0] : null;
            if (dialogue is null || !string.Equals(dialogue.Key, "DIALOGUE", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"File {Path.GetFileName(path)} is an invalid Dialogue.");
            }

            chain.Add((current, dialogue));
            current = dialogue.Value.Trim();
        }

        if (chain.Count == 0)
        {
            throw new FileNotFoundException($"Dialogue {name} does not exist.");
        }

        return Merge(name, chain.Select(item => item.Name), chain.Select(item => item.Dialogue));
    }

    /// <summary>Merges <c>dialogue</c> blocks given from the dialogue itself down to its last parent.</summary>
    /// <exception cref="InvalidDataException">An item's number is wrong, or repeated within one block.</exception>
    public static Dialogue Merge(string name, IEnumerable<string> chain, IEnumerable<RegistryNode> dialogues)
    {
        RegistryNode? merged = null;
        foreach (var dialogue in dialogues)
        {
            CheckNumbers(dialogue);
            var copy = dialogue.Clone();
            if (merged is not null)
            {
                TemplateLibrary.CopyDir(copy, merged);
            }

            merged = copy;
        }

        var items = new Dictionary<int, DialogueItem>();
        foreach (var node in merged?.Children ?? [])
        {
            var number = Number(node.Key);
            items[number] = Item(number, node);
        }

        return new Dialogue(name, [.. chain], items);
    }

    // The keys of an item block (GW:1008E1C0) with the engine's defaults.
    private static DialogueItem Item(int number, RegistryNode node)
    {
        var sound = node.Value.Trim();
        if (sound.Length == 0)
        {
            sound = node.GetValue("SOUND")?.Trim() ?? "";
        }

        return new DialogueItem(
            number,
            sound,
            node.GetValue("TEXT") ?? "",
            node.GetValue("SUBTITLEDURATION") is { } duration ? ObjectPlacement.ParseFloat(duration) : 3.5f,
            node.GetValue("COLOR") is { } color ? (uint)KeyNumber(color) : 0xFFFFFF,
            node.GetValue("SIZE") is { } size ? KeyNumber(size) : 22,
            node.GetValue("PLACEMENT") is { } placement ? KeyNumber(placement) : 0,
            node.GetValue("FLAGS") is { } flags ? KeyNumber(flags) : 0);
    }

    private static void CheckNumbers(RegistryNode dialogue)
    {
        var seen = new HashSet<int>();
        foreach (var node in dialogue.Children)
        {
            if (!seen.Add(Number(node.Key)))
            {
                throw new InvalidDataException($"Dialogue item {node.Key} is repeated.");
            }
        }
    }

    private static int Number(string key) =>
        int.TryParse(key.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number is >= 0 and <= MaxNumber
            ? number
            : throw new InvalidDataException($"Dialogue item {key} has an invalid index.");

    // A number as the engine's registry reads one: decimal or 0x hex, 0 when there is none.
    private static int KeyNumber(string text)
    {
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return int.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) ? hex : 0;
        }

        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }
}
