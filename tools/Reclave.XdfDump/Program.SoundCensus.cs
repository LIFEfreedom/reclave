using Reclave.Audio;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Sounds;
using Reclave.Formats.Worlds;
using Reclave.Game.Server;

namespace Reclave.XdfDump;

/// <summary>
/// A census of sound names against the sound catalog (archive issue #28): every reference to a sound
/// in the levels, the registries, the dialogues and the names the code itself plays, how many find an
/// SFX in Waves_*.xwc, and every name that does not — with its sources, the number of references,
/// the keys (who plays it) and its stand-in from SoundSubstitutes; then the names that stay silent.
/// Prints names and numbers only.
/// </summary>
internal static partial class Program
{
    // Names the original's code plays itself (analysis/gameplay/sounds.md): who plays each.
    private static readonly (string Name, string Who)[] CodeSounds =
    [
        ("imp_water02b", "water entry 10160780"),
        ("TELEPORT1", "trigger_teleport 1002AA70"),
        ("TELEPORT2", "trigger_teleport 1002AA70"),
        ("TELEPORT3", "trigger_teleport 1002AA70 loop"),
        ("Rocket2", "Projectile_Rocketlauncher 100E5E90 loop"),
        ("menu_select", "menu cg_playsound"),
        ("menu_ok", "menu cg_playsound"),
        ("gui_error", "menu cg_playsound"),
        ("guilight", "new game screen GW:1003BE00"),
        ("guidark", "new game screen GW:1003BE00"),
    ];

    // Keys in the data that no code reads, or reads and never plays (SND_CTF_*; analysis/gameplay/sounds.md
    // §Данные, §Правила игры и 2D): their names are silent either way.
    private static readonly HashSet<string> DeadSoundKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "WATERSPLASHSOUND", "WATERRIPPLESOUND", "SOUND_MOVE", "SOUND_LOOP0E", "SOUND_IMP", "SOUND_ACTIVATED",
        "BOUNCE_SOUND", "STORYBOOK/SOUND", "SND_CTF_*",
    };

    private sealed record SoundReference(string Source, string Name, string Owner, string Key)
    {
        public string Who => Owner.Length == 0 ? Key : Owner + " " + Key;
    }

    private static int SoundCensus(string sbz1)
    {
        var catalog = SoundCatalog.Load(sbz1);
        var references = new List<SoundReference>();

        // Levels: the raw OBJECTATTRIBS of every world, before templates (they are counted as registries).
        var worlds = Path.Combine(sbz1, "Worlds");
        var worldCount = 0;
        foreach (var path in Directory.EnumerateFiles(worlds, "*.xw", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            worldCount++;
            foreach (var obj in World.Open(path).Objects)
            {
                var className = (obj.GetValue("CLASSNAME") ?? "?").Trim().ToLowerInvariant();
                CollectSounds(obj, className, "", "levels", references);
            }
        }

        // Registries: every text .xrg outside Dialogues, every node.
        var registryFiles = 0;
        foreach (var path in Directory.EnumerateFiles(sbz1, "*.xrg", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var relative = Path.GetRelativePath(sbz1, path);
            if (relative.StartsWith("Dialogues", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            RegistryNode root;
            try
            {
                root = RegistryText.Load(path);
            }
            catch (InvalidDataException)
            {
                continue;
            }

            registryFiles++;
            CollectSounds(root, relative.Replace(Path.DirectorySeparatorChar, '/'), "", "registries", references);
        }

        // Dialogues: the items each file writes itself, without its parents.
        var dialogueFiles = 0;
        foreach (var path in Directory.EnumerateFiles(Path.Combine(sbz1, "Dialogues"), "*.xrg").Order(StringComparer.OrdinalIgnoreCase))
        {
            var root = RegistryText.Load(path);
            if (root.Children.Count == 0 || !string.Equals(root.Children[0].Key, "DIALOGUE", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            dialogueFiles++;
            var name = Path.GetFileNameWithoutExtension(path);
            foreach (var item in Dialogue.Merge(name, [name], [root.Children[0]]).Items.Where(i => i.Sound.Length > 0))
            {
                references.Add(new("dialogues", item.Sound, "", DialogueRole(item.Number)));
            }
        }

        foreach (var (name, who) in CodeSounds)
        {
            references.Add(new("code", name, "", who));
        }

        // Found: the name's own SFX. Heard: that or its stand-in (SoundSubstitutes, archive issue #28).
        bool Found(string name) => catalog.Find(name) is not null;
        bool Heard(string name) => SoundSubstitutes.Find(catalog, name) is not null;
        Console.WriteLine(Invariant($"{worldCount} worlds, {registryFiles} registry files, {dialogueFiles} dialogues, {CodeSounds.Length} names in code; {catalog.Containers.Count} containers"));
        Console.WriteLine("source        references  with SFX     heard   names  with SFX     heard");
        foreach (var group in references.GroupBy(r => r.Source).Append(references.GroupBy(_ => "all").Single()))
        {
            var names = group.Select(r => r.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            Console.WriteLine(Invariant($"{group.Key,-12} {group.Count(),11} {group.Count(r => Found(r.Name)),9} {group.Count(r => Heard(r.Name)),9} {names.Length,7} {names.Count(Found),9} {names.Count(Heard),9}"));
        }

        Console.WriteLine("references by who plays them (source, key or role): references, without SFX, names without SFX, still silent");
        foreach (var group in references.GroupBy(r => (r.Source, r.Key)).OrderBy(g => g.Key.Source, StringComparer.Ordinal).ThenByDescending(g => g.Count()))
        {
            var lost = group.Where(r => !Found(r.Name)).ToArray();
            var dead = DeadSoundKeys.Contains(group.Key.Key) ? "  (dead: no code plays it)" : "";
            Console.WriteLine(Invariant($"  {group.Key.Source,-11} {group.Key.Key,-44} {group.Count(),5} {lost.Length,5} {lost.Select(r => r.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count(),4} {lost.Count(r => !Heard(r.Name)),5}{dead}"));
        }

        var missing = references.Where(r => !Found(r.Name)).GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToArray();
        Console.WriteLine(Invariant($"names without SFX: {missing.Length}, {missing.Sum(g => g.Count())} references; a stand-in follows '->'"));
        foreach (var name in missing)
        {
            var sources = string.Join(", ", name.GroupBy(r => r.Source).Select(g => Invariant($"{g.Key} {g.Count()}")));
            var who = string.Join("; ", name.GroupBy(r => r.Who, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Count() > 1 ? Invariant($"{g.Key} x{g.Count()}") : g.Key));
            Console.WriteLine(Invariant($"  {name.Key,-24} x{name.Count(),-4} {sources}  [{who}]{StandIn(name.Key)}"));
        }

        var silent = missing.Where(g => !Heard(g.Key)).ToArray();
        var silentDead = silent.Where(g => g.All(r => DeadSoundKeys.Contains(r.Key))).ToArray();
        Console.WriteLine(Invariant($"still silent: {silent.Length} names, {silent.Sum(g => g.Count())} references; of them only in dead keys: {silentDead.Length} names, {silentDead.Sum(g => g.Count())} references"));
        foreach (var source in silent.Except(silentDead).GroupBy(g => g.First().Source).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            Console.WriteLine(Invariant($"  {source.Key}: {string.Join(", ", source.Select(g => g.Key))}"));
        }

        if (silentDead.Length > 0)
        {
            Console.WriteLine(Invariant($"  dead keys: {string.Join(", ", silentDead.Select(g => g.Key))}"));
        }

        string StandIn(string name) =>
            SoundSubstitutes.TargetOf(name) is not { } target ? ""
            : !Found(target) ? Invariant($"  -> {target} (MISSING)")
            : SoundSubstitutes.TargetOf(name, loop: true) is { } loop && loop != target ? Invariant($"  -> {target}, loop {loop}")
            : Invariant($"  -> {target}");

        return 0;
    }

    // Walks a registry tree: sound keys, TIMEDSOUNDn, and text messages 0x31/0x33 whose string is a sound name.
    private static void CollectSounds(RegistryNode node, string owner, string parent, string source, List<SoundReference> references)
    {
        foreach (var child in node.Children)
        {
            var key = child.Key.Trim().TrimStart('*').ToUpperInvariant();
            var value = child.Value.Trim().Trim('"').Trim();
            if (value.Length > 0)
            {
                if (key.StartsWith("TIMEDSOUND", StringComparison.Ordinal))
                {
                    var (_, sound) = AttachObject.SplitTimedSound(value);
                    if (sound.Length > 0)
                    {
                        references.Add(new(source, sound, owner, "TIMEDSOUNDn"));
                    }
                }
                else if (key.StartsWith("ACTION", StringComparison.Ordinal) && ObjAnimSound(value) is { } command)
                {
                    references.Add(new(source, command.Sound, owner, "OBJANIM ACTIONn " + command.Verb));
                }
                else if (IsSoundKey(key))
                {
                    references.Add(new(source, value, owner, SoundKeyFamily(key, parent)));
                }
                else if (SoundMessage(key, value) is { } message)
                {
                    references.Add(new(source, message.Sound, owner, Invariant($"{MessageFamily(key)} 0x{message.Code:X}")));
                }
            }

            if (child.Children.Count > 0)
            {
                CollectSounds(child, owner, key, source, references);
            }
        }
    }

    // An objanim command (GameClasses 100686C0): "sound NAME" plays once, "startsound NAME" starts the loop.
    private static (string Verb, string Sound)? ObjAnimSound(string value)
    {
        var space = value.IndexOf(' ', StringComparison.Ordinal);
        if (space < 0)
        {
            return null;
        }

        var verb = value[..space].ToLowerInvariant();
        var sound = value[(space + 1)..].Trim();
        return verb is "sound" or "startsound" && sound.Length > 0 ? (verb, sound) : null;
    }

    private static bool IsSoundKey(string key)
    {
        if (key.EndsWith("INTERVAL", StringComparison.Ordinal) || key.EndsWith("DELAY", StringComparison.Ordinal)
            || key.EndsWith("TIME", StringComparison.Ordinal) || key.EndsWith("DURATION", StringComparison.Ordinal))
        {
            return false;
        }

        return key.StartsWith("SOUND", StringComparison.Ordinal) || key.EndsWith("SOUND", StringComparison.Ordinal)
            || key.Contains("SOUND_", StringComparison.Ordinal) || key.StartsWith("SND_", StringComparison.Ordinal)
            || key is "MUSIC_SETUP" or "MUSIC_BATTLE" or "MUSIC_ATMOSPHERE";
    }

    private static string SoundKeyFamily(string key, string parent)
    {
        if (key.StartsWith("RANDOMSOUND", StringComparison.Ordinal))
        {
            return "RANDOMSOUNDn_SOUND";
        }

        if (key.StartsWith("SND_CTF_", StringComparison.Ordinal))
        {
            return "SND_CTF_*";
        }

        return parent == "STORYBOOK" && key == "SOUND" ? "STORYBOOK/SOUND" : key;
    }

    private static string MessageFamily(string key) => key.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9') + (char.IsAsciiDigit(key[^1]) ? "n" : "");

    // A text message (after the time of TIMEDMESSAGEn) of code 0x31 or 0x33 with a sound name in its string.
    private static (int Code, string Sound)? SoundMessage(string key, string value)
    {
        if (key.StartsWith("TIMEDMESSAGE", StringComparison.Ordinal))
        {
            var separator = value.IndexOf(';', StringComparison.Ordinal);
            value = separator < 0 ? "" : value[(separator + 1)..];
        }

        if (value.Count(c => c == ';') < 3 || !value.StartsWith("0x3", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var message = SimpleMessage.Parse(value);
        return message.Code is ObjectMessages.PlaySound or ObjectMessages.SetSound && message.Text?.Trim() is { Length: > 0 } sound
            ? (message.Code, sound)
            : null;
    }

    // Who plays an item of that number in a character's dialogue (analysis/gameplay/sounds.md §Персонаж, §ИИ);
    // a cutscene dialogue numbers its lines freely.
    private static string DialogueRole(int number) => number switch
    {
        20 => "item 20 (jump)",
        >= 22 and <= 24 => "item 22-24 (landing)",
        25 or 26 => "item 25-26 (pain)",
        27 => "item 27 (death)",
        >= 31 and <= 33 => "item 31-33 (steps)",
        >= 60 and <= 66 => "item 60-66 (AI bark)",
        70 or 71 => "item 70-71 (Vatar)",
        102 or 103 => "item 102-103 (Durzu)",
        _ => "other item (0x100C line or animation event)",
    };
}
