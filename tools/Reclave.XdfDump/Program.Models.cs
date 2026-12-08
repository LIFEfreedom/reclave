using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Reclave.Engine;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Registry;
using Reclave.Game.Server.Rpg;

namespace Reclave.XdfDump;

internal static partial class Program
{
    /// <summary>Classes whose slot 35 hands the parameter string to 1003B7B0 (GameClasses.dll vtables).</summary>
    private static readonly HashSet<string> ParameterParserClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Disc", "DynLight", "ExpandRing", "ExpandSphere", "InstantTrail", "Particles", "Particles2", "ParticlesOpt",
        "SpeedTrail", "Sphere", "Sprite2",
    };

    /// <summary>Keys of a model's carrier that go into the animation state the procedural models read.</summary>
    private static readonly string[] ModelCarrierKeys =
    [
        "ANIMATTR0", "ANIMATTR1", "COLORS0", "COLORS1", "COLORS2", "COLORS3", "RANDANIM0", "RANDPERMODEL",
        "RENDERFLAGS", "DURATION", "ANIM0", "ANIM1", "LIGHTINGMODE",
    ];

    /// <summary>Parameter keys printed with their values; flag keys also by word.</summary>
    private static readonly string[] PrintedParameterKeys = ["FL", "FLG", "FLAGS", "SU", "SURFACE", "DI"];

    private static readonly HashSet<string> FlagParameterKeys = new(StringComparer.OrdinalIgnoreCase) { "FL", "FLG", "FLAGS" };

    /// <summary>
    /// Keys whose value never names an object template, though it may equal one's name: names of
    /// objects, RPG classes and items (RPGCLASS pickup, RPGOBJECT), AI flag words (AI_USEFLAGS shockwave).
    /// </summary>
    private static readonly HashSet<string> NotReferenceKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "CLASSNAME", "NAME", "TARGETNAME", "TARGET", "RPGCLASS", "RPGOBJECT", "AI_USEFLAGS",
    };

    private static int ModelCheck(string sbz1, string[] options)
    {
        string? output = null;
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--output" when i + 1 < options.Length: output = options[++i]; break;
                default: return Fail($"Неизвестный параметр model-check: {options[i]}");
            }
        }

        var objectTemplates = TemplateLibrary.Load(sbz1);
        var rpgTemplates = TemplateLibrary.Load(sbz1, "rpgtemplates");
        var census = new ModelCensusBuilder(sbz1, objectTemplates);

        var worldsDirectory = Path.Combine(sbz1, "Worlds");
        foreach (var path in Directory.EnumerateFiles(worldsDirectory, "*.xw", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var world = Path.ChangeExtension(Path.GetRelativePath(worldsDirectory, path), null);
            using var file = DataFile.Open(path);
            census.Report.Worlds++;
            if (file.Find("OBJECTATTRIBS") is not { } attributes)
            {
                continue;
            }

            foreach (var original in RegistryBinary.ReadTrees(file.ReadData(attributes), attributes.UserData0))
            {
                census.Report.SourceObjects++;
                var className = original.GetValue("CLASSNAME") ?? "";
                census.Cover(objectTemplates.Chain(original));
                List<SpawnedObject> spawned;
                try
                {
                    spawned = objectTemplates.Spawn(original);
                }
                catch (InvalidDataException e)
                {
                    census.Report.SpawnFailures.Add(Invariant($"{world}: {e.Message}"));
                    continue;
                }

                foreach (var obj in spawned)
                {
                    census.Report.SpawnedObjects++;
                    census.Report.FromTemplateBlocks += obj.Keys.Key == original.Key ? 0 : 1;
                    census.Origin = (obj.Keys.GetValue("ORIGIN") ?? original.GetValue("ORIGIN") ?? "").Trim();
                    census.AddObject(ModelSource.World, world, obj.ClassName, className, obj.Keys);
                }
            }

            census.Origin = "";
        }

        foreach (var name in rpgTemplates.Names)
        {
            census.Report.RpgTemplates++;
            var item = rpgTemplates.Evaluate(TemplateRequest(name));
            census.AddObject(ModelSource.Rpg, "", item.GetValue("CLASSNAME") ?? "", name, item);
        }

        // The roots of effect-check: every template of an effect class and every weapon/ammo reference.
        foreach (var name in objectTemplates.Names)
        {
            if (EffectClasses.Contains(objectTemplates.Chain(TemplateRequest(name))[^1]))
            {
                census.Reach("(effect class)", "effect-check", name);
            }
        }

        var rpgFactory = new RpgFactory(rpgTemplates);
        foreach (var name in rpgTemplates.Names)
        {
            switch (rpgFactory.Create(name))
            {
                case RpgWeapon weapon:
                    foreach (var reference in (string?[])[weapon.Spawn, weapon.DamageEffect, weapon.EndSpawn, weapon.Attack, weapon.AttackEffect, weapon.Shield, weapon.Shockwave, weapon.Summon])
                    {
                        census.Reach("(rpg weapon)", "rpg:" + name, reference);
                    }

                    break;
                case RpgAmmo ammo:
                    census.Reach("(rpg ammo)", "rpg:" + name, ammo.Spawn);
                    break;
            }
        }

        census.WalkReachedTemplates();
        census.FindUnreachedTemplates();
        var report = census.Finish();
        Require(report.Worlds > 0, "model-check: не найден ни один мир");
        Require(report.Procedural.Count > 0, "model-check: нет процедурных моделей; пустая перепись не считается проверкой");
        if (output is not null)
        {
            File.WriteAllText(output, JsonSerializer.Serialize(report, ModelCensusJsonContext.Default.ModelCensusReport));
        }

        PrintModelCensus(report);
        return 0;
    }

    private static void PrintModelCensus(ModelCensusReport report)
    {
        Console.WriteLine(Invariant($"model-check: {report.Worlds} миров, {report.SourceObjects} исходных объектов, {report.SpawnedObjects} созданных ({report.FromTemplateBlocks} из блоков шаблонов), {report.SpawnFailures.Count} ошибок шаблонов; RPG-шаблонов {report.RpgTemplates}; достигнуто шаблонов объектов {report.ReachedTemplates.Count}"));
        foreach (var failure in report.SpawnFailures)
        {
            Console.WriteLine("  ошибка: " + failure);
        }

        Console.WriteLine(Invariant($"строки моделей: {report.Strings.Values.Sum()} ({Pairs(report.Strings)}); по источникам: {Pairs(report.Sources)}"));
        Console.WriteLine("ключи моделей: " + Pairs(report.ModelKeys));
        Console.WriteLine("прочие ключи с MODEL (не разбираются): " + Pairs(report.OtherModelLikeKeys));
        Console.WriteLine("ключи ссылок на шаблоны: " + Pairs(report.ReferenceKeys, 40));
        Console.WriteLine(Invariant($"XMD: {report.Xmd.Uses} использований, {report.Xmd.Distinct} различных путей; нет файла: {report.Xmd.MissingUses} использований, {report.Xmd.Missing.Count} путей: {Pairs(report.Xmd.Missing, 20)}"));
        Console.WriteLine(Invariant($"BSP: {report.Bsp.Uses} использований, {report.Bsp.Distinct} различных; нет файла: {report.Bsp.MissingUses} использований, {report.Bsp.Missing.Count} путей: {Pairs(report.Bsp.Missing, 20)}"));
        Console.WriteLine(Invariant($"имена с ':' не процедурного класса: {report.UnknownColonClasses.Values.Sum(v => v.Values.Sum())} использований"));
        foreach (var (className, strings) in report.UnknownColonClasses)
        {
            Console.WriteLine(Invariant($"  {className}: {Pairs(strings, 10)}"));
        }

        Console.WriteLine("процедурные классы (использований, различных строк параметров, миров; P = разбор 1003B7B0):");
        foreach (var census in report.Procedural)
        {
            Console.WriteLine(Invariant($"  {census.Class} {census.Uses} исп., {census.Strings.Count} строк, {census.Worlds.Count} миров{(census.ParserCalled ? ", P" : "")}"));
            Console.WriteLine("    носители: " + Pairs(census.Carriers));
            Console.WriteLine("    источники: " + Pairs(census.Sources) + "; ключи моделей: " + Pairs(census.ModelKeys));
            if (census.ParserCalled && census.ParameterKeys.Count > 0)
            {
                Console.WriteLine("    ключи параметров: " + Pairs(census.ParameterKeys, 80));
            }

            foreach (var key in PrintedParameterKeys)
            {
                if (census.FlagWords.TryGetValue(key, out var words))
                {
                    Console.WriteLine(Invariant($"    {key} слова: {Pairs(words, 60)}"));
                }

                if (census.ParameterValues.TryGetValue(key, out var values))
                {
                    Console.WriteLine(Invariant($"    {key} значения ({values.Count}): {Pairs(values, 25)}"));
                }
            }

            if (census.FlagSeparators.Count > 0)
            {
                Console.WriteLine("    разделители флагов: " + Pairs(census.FlagSeparators));
            }

            if (!census.ParserCalled)
            {
                foreach (var (position, values) in census.RawParts.Take(10))
                {
                    Console.WriteLine(Invariant($"    часть {position} ({values.Count}): {Pairs(values, 12)}"));
                }
            }

            foreach (var key in ModelCarrierKeys)
            {
                if (census.CarrierKeys.TryGetValue(key, out var values))
                {
                    Console.WriteLine(Invariant($"    носитель {key} ({values.Values.Sum()}): {Pairs(values, 20)}"));
                }
            }
        }

        Console.WriteLine("процедурные классы без использований: " + string.Join(", ", report.UnusedProceduralClasses));
        Console.WriteLine(Invariant($"model_butterfly: {report.Butterflies.Objects} объектов в {report.Butterflies.Worlds.Count} мирах"));
        Console.WriteLine(Invariant($"wallmark: {report.Wallmarks.Objects} объектов в {report.Wallmarks.Worlds.Count} мирах; WMSURFACE: {Pairs(report.Wallmarks.Surfaces)}; WMSIZE: {Pairs(report.Wallmarks.Sizes)}"));
        Console.WriteLine(Invariant($"emitter: {report.Emitters.Objects} объектов в {report.Emitters.Worlds.Count} мирах; SPAWN: {Pairs(report.Emitters.Spawns, 40)}"));
        if (report.Emitters.MissingSpawns.Count > 0)
        {
            Console.WriteLine("  SPAWN без шаблона: " + Pairs(report.Emitters.MissingSpawns));
        }

        Console.WriteLine(Invariant($"шаблоны со своими ключами моделей, не созданные уровнями и не достигнутые ссылками: {report.UnreachedTemplatesWithModels.Count}: {string.Join(", ", report.UnreachedTemplatesWithModels.Take(30))}{(report.UnreachedTemplatesWithModels.Count > 30 ? ", ..." : "")}"));
        Console.WriteLine("Перепись завершена: строки моделей из данных, без исполнения кода, который создаёт модели по имени.");
    }

    private static string Pairs(IEnumerable<KeyValuePair<string, int>> counts, int limit = 15)
    {
        var ordered = counts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal).ToList();
        var text = string.Join(", ", ordered.Take(limit).Select(pair => Invariant($"{(pair.Key.Length == 0 ? "\"\"" : pair.Key)} {pair.Value}")));
        return ordered.Count > limit ? Invariant($"{text}, ... ещё {ordered.Count - limit}") : text;
    }

    private static void Tally(SortedDictionary<string, int> counts, string key) => counts[key] = counts.GetValueOrDefault(key) + 1;

    private static void Tally(SortedDictionary<string, SortedDictionary<string, int>> counts, string group, string key)
    {
        if (!counts.TryGetValue(group, out var inner))
        {
            counts[group] = inner = new SortedDictionary<string, int>(StringComparer.Ordinal);
        }

        Tally(inner, key);
    }

    /// <summary>MODEL, MODEL0…9, RANDMODEL[0…9], ATTACHMODEL[0…9] and the single-slot keys that name a model.</summary>
    private static bool IsModelKey(string key)
    {
        var upper = key.ToUpperInvariant();
        if (upper is "SHIELD_MODEL" or "SHIELD_ATTACHMODEL" or "PHYSMODEL" or "LIGHT_SHADOWMODEL")
        {
            return true;
        }

        var stem = upper.Length > 0 && char.IsAsciiDigit(upper[^1]) ? upper[..^1] : upper;
        return stem is "MODEL" or "RANDMODEL" or "ATTACHMODEL";
    }

    private enum ModelSource
    {
        World,
        Rpg,
        Template,
    }

    private sealed class ModelCensusBuilder
    {
        private readonly TemplateLibrary _templates;
        private readonly HashSet<string> _models;
        private readonly HashSet<string> _worlds;
        private readonly Dictionary<string, ProceduralClassCensus> _procedural = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _canonicalClasses;
        private readonly HashSet<string> _covered = new(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<string> _queue = new();

        public ModelCensusBuilder(string sbz1, TemplateLibrary templates)
        {
            _templates = templates;
            _models = Files(sbz1, "Models", "*.xmd");
            _worlds = Files(sbz1, "Worlds", "*.xw");
            _canonicalClasses = ResourceNames.ProceduralModelClasses.ToDictionary(name => name, name => name, StringComparer.OrdinalIgnoreCase);
        }

        public ModelCensusReport Report { get; } = new();

        /// <summary>Templates named by a level object's chain count as created.</summary>
        public void Cover(IEnumerable<string> chain) => _covered.UnionWith(chain);

        /// <summary>A reference to a template by a key; a value that names no object template is skipped.</summary>
        public void Reach(string key, string source, string? value)
        {
            if (TemplateReferenceName(value) is not { } name || _templates.Find(name) is null)
            {
                return;
            }

            if (!Report.ReachedTemplates.TryGetValue(name, out var referrers))
            {
                Report.ReachedTemplates[name] = referrers = new SortedDictionary<string, int>(StringComparer.Ordinal);
                _queue.Enqueue(name);
            }

            Tally(referrers, Invariant($"{key} <- {source}"));
        }

        /// <summary>Every reached template spawned by name; its objects' models and references in turn.</summary>
        public void WalkReachedTemplates()
        {
            while (_queue.TryDequeue(out var name))
            {
                Cover(_templates.Chain(TemplateRequest(name)));
                List<SpawnedObject> spawned;
                try
                {
                    spawned = _templates.Spawn(TemplateRequest(name));
                }
                catch (InvalidDataException e)
                {
                    Report.SpawnFailures.Add(Invariant($"template {name}: {e.Message}"));
                    continue;
                }

                foreach (var obj in spawned)
                {
                    AddObject(ModelSource.Template, "", obj.ClassName, name, obj.Keys);
                }
            }
        }

        /// <summary>Templates that give a model key of their own but that no level object creates and no reference reaches.</summary>
        public void FindUnreachedTemplates()
        {
            foreach (var name in _templates.Names)
            {
                if (!_covered.Contains(name) && HasModelKey(_templates.Find(name)!))
                {
                    Report.UnreachedTemplatesWithModels.Add(name);
                }
            }

            static bool HasModelKey(RegistryNode node) =>
                node.Children.Any(child => (IsModelKey(child.Key) && child.Value.Trim().Length > 0) || (child.Children.Count > 0 && HasModelKey(child)));
        }

        /// <summary>ORIGIN of the world object being read (spawned block or its level object), empty elsewhere.</summary>
        public string Origin { get; set; } = "";

        /// <summary>The models and template references of one object's keys; nested blocks of an RPG item too.</summary>
        public void AddObject(ModelSource source, string world, string carrier, string template, RegistryNode keys, string path = "")
        {
            carrier = carrier.ToLowerInvariant();
            var objectKey = path.Length == 0 ? keys.Key : path;
            switch (source == ModelSource.World ? carrier : "")
            {
                case "wallmark":
                    Report.Wallmarks.Objects++;
                    Report.Wallmarks.Worlds.Add(world);
                    Tally(Report.Wallmarks.Surfaces, keys.GetValue("WMSURFACE")?.Trim() ?? "(нет)");
                    Tally(Report.Wallmarks.Sizes, keys.GetValue("WMSIZE")?.Trim() ?? "(нет)");
                    break;
                case "model_butterfly":
                    Report.Butterflies.Objects++;
                    Report.Butterflies.Worlds.Add(world);
                    break;
                case "emitter":
                    Report.Emitters.Objects++;
                    Report.Emitters.Worlds.Add(world);
                    var spawn = TemplateReferenceName(keys.GetValue("SPAWN")) ?? "(нет)";
                    Tally(Report.Emitters.Spawns, spawn);
                    if (spawn != "(нет)" && _templates.Find(spawn) is null)
                    {
                        Tally(Report.Emitters.MissingSpawns, spawn);
                    }

                    break;
            }

            var sourceName = source switch
            {
                ModelSource.World => "world:" + world,
                ModelSource.Rpg => "rpg:" + template,
                _ => "template:" + template,
            };
            foreach (var key in keys.Children)
            {
                if (key.Children.Count > 0)
                {
                    // Blocks with a CLASSNAME are objects of their own when spawned; an RPG item's blocks are read here.
                    if (source == ModelSource.Rpg)
                    {
                        AddObject(source, world, key.GetValue("CLASSNAME") ?? carrier, template, key, objectKey + "/" + key.Key);
                    }

                    continue;
                }

                if (IsModelKey(key.Key))
                {
                    AddModelKey(source, world, carrier, template, objectKey, key.Key.ToUpperInvariant(), key.Value, keys);
                }
                else if (key.Key.Contains("MODEL", StringComparison.OrdinalIgnoreCase))
                {
                    Tally(Report.OtherModelLikeKeys, key.Key.ToUpperInvariant());
                }
                else if (!NotReferenceKeys.Contains(key.Key) && !key.Key.StartsWith("SOUND", StringComparison.OrdinalIgnoreCase) &&
                         TemplateReferenceName(key.Value) is { } name && _templates.Find(name) is not null)
                {
                    Tally(Report.ReferenceKeys, key.Key.ToUpperInvariant());
                    Reach(key.Key.ToUpperInvariant(), sourceName, name);
                }
            }
        }

        private void AddModelKey(ModelSource source, string world, string carrier, string template, string objectKey, string key, string value, RegistryNode carrierKeys)
        {
            value = value.Trim();
            if (value.Length == 0)
            {
                return;
            }

            Tally(Report.ModelKeys, key);
            if (key.StartsWith("RANDMODEL", StringComparison.Ordinal))
            {
                // RANDMODEL "name,N": one of name1…nameN (Ext_Model, Effects.cs).
                var comma = value.LastIndexOf(',');
                var name = (comma < 0 ? value : value[..comma]).Trim();
                var count = Math.Max(1, comma < 0 ? 1 : KeyFlags.Number(value[(comma + 1)..]));
                for (var number = 1; number <= count; number++)
                {
                    AddModel(source, world, carrier, template, objectKey, key, name + number.ToString(CultureInfo.InvariantCulture), carrierKeys);
                }

                return;
            }

            AddModel(source, world, carrier, template, objectKey, key, value, carrierKeys);
        }

        private void AddModel(ModelSource source, string world, string carrier, string template, string objectKey, string key, string model, RegistryNode carrierKeys)
        {
            var resource = ResourceNames.Model(model);
            var kind = resource[..3];
            Tally(Report.Strings, kind);
            Tally(Report.Sources, source.ToString().ToLowerInvariant());
            var (className, parameters) = ProceduralModelParameters.Split(model);
            switch (kind)
            {
                case "BSP":
                    var bsp = FilePath(model[..(model.IndexOf(".XW", StringComparison.OrdinalIgnoreCase) + 3)]);
                    Report.Bsp.Add(bsp, _worlds.Contains(bsp));
                    return;
                case "XMD":
                    var xmd = FilePath(className);
                    Report.Xmd.Add(xmd, _models.Contains(xmd));
                    if (model.Contains(':', StringComparison.Ordinal))
                    {
                        Tally(Report.UnknownColonClasses, className, model);
                        Report.Occurrences.Add(Occurrence());
                    }

                    return;
            }

            var canonical = _canonicalClasses[className.Trim()];
            if (!_procedural.TryGetValue(canonical, out var census))
            {
                _procedural[canonical] = census = new ProceduralClassCensus { Class = canonical, ParserCalled = ParameterParserClasses.Contains(canonical) };
            }

            census.Uses++;
            Tally(census.Strings, parameters);
            Tally(census.Sources, source.ToString().ToLowerInvariant());
            Tally(census.Carriers, carrier);
            Tally(census.ModelKeys, key);
            if (world.Length > 0)
            {
                census.Worlds.Add(world);
            }

            foreach (var parameter in ProceduralModelParameters.Parse(parameters))
            {
                Tally(census.ParameterKeys, parameter.Key);
                Tally(census.ParameterValues, parameter.Key, parameter.Value);
                if (FlagParameterKeys.Contains(parameter.Key))
                {
                    foreach (var separator in "+|")
                    {
                        if (parameter.Value.Contains(separator, StringComparison.Ordinal))
                        {
                            Tally(census.FlagSeparators, new string(separator, 1));
                        }
                    }

                    foreach (var word in parameter.Value.Split(['+', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    {
                        Tally(census.FlagWords, parameter.Key, word.ToLowerInvariant());
                    }
                }
            }

            if (!census.ParserCalled && parameters.Length > 0)
            {
                var parts = parameters.Split(',');
                for (var i = 0; i < parts.Length; i++)
                {
                    Tally(census.RawParts, i.ToString("00", CultureInfo.InvariantCulture), parts[i].Trim());
                }
            }

            foreach (var carrierKey in ModelCarrierKeys)
            {
                if (carrierKeys.Find(carrierKey) is { } found)
                {
                    Tally(census.CarrierKeys, carrierKey, found.Value.Trim());
                }
            }

            Report.Occurrences.Add(Occurrence());

            ModelOccurrence Occurrence() => new(source.ToString().ToLowerInvariant(), world, carrier, template, objectKey, key, model, Origin,
                [.. ModelCarrierKeys.Where(k => carrierKeys.Find(k) is not null).Select(k => new AiKeyCensus(k, carrierKeys.GetValue(k)!.Trim()))]);
        }

        public ModelCensusReport Finish()
        {
            Report.Procedural.AddRange(_procedural.Values.OrderByDescending(census => census.Uses).ThenBy(census => census.Class, StringComparer.Ordinal));
            Report.UnusedProceduralClasses.AddRange(ResourceNames.ProceduralModelClasses.Where(name => !_procedural.ContainsKey(name)).Order(StringComparer.OrdinalIgnoreCase));
            return Report;
        }

        // A path as the file system takes it: '/' as '\', repeated separators as one (registry text keeps "a\\b").
        private static string FilePath(string path) =>
            string.Join('\\', path.Trim().Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries));

        private static HashSet<string> Files(string sbz1, string directory, string pattern)
        {
            var root = Path.Combine(sbz1, directory);
            return Directory.Exists(root)
                ? Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
                    .Select(path => Path.ChangeExtension(Path.GetRelativePath(root, path), null).Replace('/', '\\') + (pattern == "*.xw" ? ".xw" : ""))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    internal sealed record ModelOccurrence(string Source, string World, string Carrier, string Template, string ObjectKey, string Key, string Model, string Origin, AiKeyCensus[] CarrierKeys);

    internal sealed class ProceduralClassCensus
    {
        public string Class { get; init; } = "";
        public bool ParserCalled { get; init; }
        public int Uses { get; set; }
        public SortedSet<string> Worlds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public SortedDictionary<string, int> Strings { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, int> Sources { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, int> Carriers { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, int> ModelKeys { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, int> ParameterKeys { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, SortedDictionary<string, int>> ParameterValues { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, SortedDictionary<string, int>> FlagWords { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, int> FlagSeparators { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, SortedDictionary<string, int>> RawParts { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, SortedDictionary<string, int>> CarrierKeys { get; } = new(StringComparer.Ordinal);
    }

    internal sealed class ModelFileCensus
    {
        public int Uses { get; set; }
        public int MissingUses { get; set; }
        public int Distinct => Paths.Count;
        public SortedDictionary<string, int> Paths { get; } = new(StringComparer.OrdinalIgnoreCase);
        public SortedDictionary<string, int> Missing { get; } = new(StringComparer.OrdinalIgnoreCase);

        public void Add(string path, bool exists)
        {
            Uses++;
            Tally(Paths, path);
            if (!exists)
            {
                MissingUses++;
                Tally(Missing, path);
            }
        }
    }

    internal sealed class ObjectClassCensus
    {
        public int Objects { get; set; }
        public SortedSet<string> Worlds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public SortedDictionary<string, int> Surfaces { get; } = new(StringComparer.OrdinalIgnoreCase);
        public SortedDictionary<string, int> Sizes { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, int> Spawns { get; } = new(StringComparer.OrdinalIgnoreCase);
        public SortedDictionary<string, int> MissingSpawns { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    internal sealed class ModelCensusReport
    {
        public int Worlds { get; set; }
        public int SourceObjects { get; set; }
        public int SpawnedObjects { get; set; }
        public int FromTemplateBlocks { get; set; }
        public int RpgTemplates { get; set; }
        public List<string> SpawnFailures { get; } = [];
        public SortedDictionary<string, int> Strings { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, int> Sources { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, int> ModelKeys { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, int> OtherModelLikeKeys { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, int> ReferenceKeys { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, SortedDictionary<string, int>> ReachedTemplates { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> UnreachedTemplatesWithModels { get; } = [];
        public ModelFileCensus Xmd { get; } = new();
        public ModelFileCensus Bsp { get; } = new();
        public SortedDictionary<string, SortedDictionary<string, int>> UnknownColonClasses { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<ProceduralClassCensus> Procedural { get; } = [];
        public List<string> UnusedProceduralClasses { get; } = [];
        public ObjectClassCensus Wallmarks { get; } = new();
        public ObjectClassCensus Butterflies { get; } = new();
        public ObjectClassCensus Emitters { get; } = new();
        public List<ModelOccurrence> Occurrences { get; } = [];
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Program.ModelCensusReport))]
internal sealed partial class ModelCensusJsonContext : JsonSerializerContext;
