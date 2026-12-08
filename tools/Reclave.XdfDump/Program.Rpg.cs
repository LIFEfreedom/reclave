using Reclave.Formats.DataFiles;
using Reclave.Formats.Registry;
using Reclave.Game.Server.Rpg;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int RpgCheck(string sbz1)
    {
        var objectTemplates = TemplateLibrary.Load(sbz1);
        var rpgTemplates = TemplateLibrary.Load(sbz1, "rpgtemplates");
        var factory = new RpgFactory(rpgTemplates);
        var classes = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var inventories = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var createdTemplates = 0;
        foreach (var name in rpgTemplates.Names.Order(StringComparer.OrdinalIgnoreCase))
        {
            if (factory.Create(name) is { } created)
            {
                createdTemplates++;
                Count(created, classes);
            }
        }

        int worlds = 0, characters = 0, levelItems = 0, meleeOnly = 0, mixed = 0, part2Only = 0, noWeapons = 0,
            withShield = 0, failedWorlds = 0;
        foreach (var path in Directory.EnumerateFiles(Path.Combine(sbz1, "Worlds"), "*.xw", SearchOption.AllDirectories))
        {
            try
            {
                using var file = DataFile.Open(path);
                var entry = file.Find("OBJECTATTRIBS");
                if (entry is null)
                {
                    continue;
                }

                worlds++;
                foreach (var levelObject in RegistryBinary.ReadTrees(file.ReadData(entry), entry.UserData0))
                {
                    foreach (var spawned in objectTemplates.Spawn(levelObject))
                    {
                        var rpg = spawned.Keys.Find("RPGOBJECT");
                        if (spawned.ClassName.Equals("Character", StringComparison.OrdinalIgnoreCase))
                        {
                            var node = rpg ?? new RegistryNode("RPGOBJECT", "char");
                            if (factory.Create(node) is not RpgChar character)
                            {
                                continue;
                            }

                            characters++;
                            Count(character, classes);
                            var items = character.Inventories.Select(inventory => inventory.Items.Count).ToArray();
                            var signature = string.Join('/', items);
                            inventories[signature] = inventories.GetValueOrDefault(signature) + 1;
                            var weapons = character.Inventories[0].Items.OfType<RpgWeapon>().ToList();
                            var hasMelee = weapons.Any(item => item is RpgMelee or RpgUnarmed);
                            var hasPart2 = weapons.Any(item => item is not (RpgMelee or RpgUnarmed));
                            if (hasMelee)
                            {
                                if (hasPart2)
                                {
                                    mixed++;
                                }
                                else
                                {
                                    meleeOnly++;
                                }
                            }
                            else if (hasPart2)
                            {
                                part2Only++;
                            }
                            else
                            {
                                noWeapons++;
                            }
                            withShield += character.Inventories[1].Items.Any(item => item is RpgShield) ? 1 : 0;
                        }
                        else if (spawned.ClassName.Equals("Item", StringComparison.OrdinalIgnoreCase) && rpg is not null
                            && factory.Create(rpg) is { } item)
                        {
                            levelItems++;
                            Count(item, classes);
                        }
                    }
                }
            }
            catch (InvalidDataException e)
            {
                Console.WriteLine($"FAIL {path}: {e.Message}");
                failedWorlds++;
            }
        }

        Console.WriteLine(Invariant($"RPG templates: {rpgTemplates.Count}, created {createdTemplates}; worlds {worlds}, failed {failedWorlds}"));
        Console.WriteLine(Invariant($"level RPG objects: {characters} characters, {levelItems} items; melee only {meleeOnly}, melee + part 2 {mixed}, part 2 only {part2Only}, no weapons {noWeapons}, with shield {withShield}"));
        Console.WriteLine("classes: " + string.Join(", ", classes.Select(pair => Invariant($"{pair.Key} {pair.Value}"))));
        Console.WriteLine("inventories 0/1/2/3: " + string.Join(", ", inventories.Select(pair => Invariant($"{pair.Key} {pair.Value}"))));
        Console.WriteLine("Could not create item: " + Counts(factory.Failures));
        var players = objectTemplates.Names.Where(name => name.StartsWith("player_", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var createdPlayers = 0;
        var failedPlayers = 0;
        foreach (var name in players)
        {
            var request = new RegistryNode(name, ""); request.SetValue("CLASSNAME", name);
            var node = objectTemplates.Evaluate(request).Find("RPGOBJECT");
            var before = factory.Failures.Count;
            var created = node is not null && factory.Create(node) is RpgChar;
            if (created) { createdPlayers++; }
            else { Console.WriteLine("FAIL player RPG: " + name); }
            var failures = factory.Failures.Skip(before).ToArray();
            if (failures.Length > 0)
            {
                Console.WriteLine("FAIL player inventory " + name + ": " + Counts(failures));
            }
            if (!created || failures.Length > 0) { failedPlayers++; }
        }
        Console.WriteLine(Invariant($"player templates: {players.Length}, created {createdPlayers}, failed {failedPlayers}"));
        return failedWorlds == 0 && failedPlayers == 0 && players.Length > 0 ? 0 : 1;

        static void Count(RpgObject root, IDictionary<string, int> counts)
        {
            counts[root.ClassName] = counts.TryGetValue(root.ClassName, out var count) ? count + 1 : 1;
            foreach (var child in root.Children)
            {
                Count(child, counts);
            }

            if (root is RpgChar character)
            {
                foreach (var item in character.Inventories.SelectMany(inventory => inventory.Items))
                {
                    Count(item, counts);
                }
            }
        }
    }
}
