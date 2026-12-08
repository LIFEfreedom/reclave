using Reclave.Formats.Sounds;
using Reclave.Formats.Fonts;
using Reclave.Engine;
using static System.FormattableString;

namespace Reclave.XdfDump;

/// <summary>A check of the dialogues against the sound catalog.</summary>
internal static partial class Program
{
    private static int DialogueCheck(string sbz1)
    {
        var directory = Path.Combine(sbz1, "Dialogues");
        var catalog = SoundCatalog.Load(sbz1);
        var localization = TextLocalization.Load(new ResourceManager(sbz1));
        var font = XfcFont.Open(Path.Combine(sbz1, "Fonts", "Clairvaux.xfc"));
        var glyphs = 0;
        int loaded = 0, failed = 0, items = 0, sounds = 0, texts = 0, chained = 0;
        var missing = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(directory, "*.xrg").Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            try
            {
                var dialogue = Dialogue.Load(directory, name);
                loaded++;
                chained += dialogue.Chain.Count > 1 ? 1 : 0;
                foreach (var item in dialogue.Items)
                {
                    items++;
                    texts += item.Text.Length > 0 ? 1 : 0;
                    if (item.Text.Length > 0)
                    {
                        var text = localization.Format(item.Text, "42");
                        var layout = FontLayout.Create(font, text, item.Size, item.Color, 600);
                        if (!float.IsFinite(layout.Width) || !float.IsFinite(layout.Height)) { throw new InvalidDataException("Не конечный размер субтитра."); }
                        glyphs += layout.Glyphs.Count;
                    }
                    if (item.Sound.Length == 0)
                    {
                        continue;
                    }

                    sounds++;
                    if (catalog.Find(item.Sound) is null)
                    {
                        missing[item.Sound] = missing.GetValueOrDefault(item.Sound) + 1;
                    }
                }
            }
            catch (Exception e) when (e is InvalidDataException or FileNotFoundException)
            {
                Console.WriteLine($"FAIL {name}: {e.Message}");
                failed++;
            }
        }

        Console.WriteLine(Invariant($"{loaded} dialogues ({chained} with a parent), failed {failed}; {items} items, {sounds} with a sound, {texts} with a text"));
        Console.WriteLine(Invariant($"subtitles: localized CP1251 and parameter substitution, {glyphs} XFC glyph placements"));
        Console.WriteLine(Invariant($"sounds not in the catalog: {missing.Count} names, {missing.Values.Sum()} items"));
        foreach (var (sound, count) in missing)
        {
            Console.WriteLine(Invariant($"  {sound} x{count}"));
        }

        return failed == 0 ? 0 : 1;
    }
}
