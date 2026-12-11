using System.Text.Json;
using System.Text.Json.Serialization;
using Reclave.Engine;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Registry;
using Reclave.Game.Characters;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int AiCheck(string sbz1, string[] options)
    {
        if (options.Contains("--full-frame", StringComparer.Ordinal)) { return CheckAiFullFrame(sbz1, options); }
        string? output = null;
        string? vectors = null;
        var census = options.Length == 0;
        var motion = false; var scripts = false; var combat = false; var celadia = false; var dragon = false; var durzu = false; var vatar = false; var zurana = false; var network = false;
        var measure = false;
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--census": census = true; break;
                case "--vectors" when i + 1 < options.Length: vectors = options[++i]; break;
                case "--motion": motion = true; break;
                case "--scripts": scripts = true; break;
                case "--combat": combat = true; break;
                case "--celadia": celadia = true; break;
                case "--dragon": dragon = true; break;
                case "--durzu": durzu = true; break;
                case "--vatar": vatar = true; break;
                case "--zurana": zurana = true; break;
                case "--network": network = true; break;
                case "--measure": measure = true; break;
                case "--output" when i + 1 < options.Length: output = options[++i]; break;
                default: return Fail($"Неизвестный параметр ai-check: {options[i]}");
            }
        }
        // ReviewV11 T11-7: both write their report to --output, and the second would replace the first.
        if (scripts && census && output is not null) { return Fail("--output принимает один отчёт: запустите --scripts и --census порознь"); }
        if (scripts) { CensusAiScripts(sbz1, output); }
        if (!scripts && (output is not null || vectors is null && !motion && !combat && !celadia && !dragon && !durzu && !vatar && !zurana)) { census = true; }
        if (vectors is not null) { CheckAiVectors(vectors); }
        if (motion) { CheckAiMotion(sbz1); }
        if (combat) { CheckAiCombat(sbz1); }
        if (celadia) { CheckCeladiaScripts(sbz1); }
        if (network && !dragon && !durzu && !vatar && !zurana) { return Fail("--network требует сценарий босса"); }
        if (measure && (network || !dragon && !durzu && !vatar && !zurana)) { return Fail("--measure требует босса без --network"); }
        if (dragon) { CheckDragonScripts(sbz1, network, measure); }
        if (durzu) { CheckDurzuScripts(sbz1, network, measure); }
        if (vatar) { CheckVatarScripts(sbz1, network, measure); }
        if (zurana) { CheckZuranaStages(sbz1, network, measure); CheckZuranaArena(sbz1, network, measure); CheckZuranaSafe(sbz1, network, measure); }
        if (!census) { return 0; }
        var templates = TemplateLibrary.Load(sbz1);
        var maps = new List<AiMapCensus>();
        var keys = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var behaviours = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var types = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in FilesOf(Path.Combine(sbz1, "Worlds"), "*.xw", recursive: true).Order(StringComparer.OrdinalIgnoreCase))
        {
            using var file = DataFile.Open(path);
            var map = new AiMapCensus(Path.GetRelativePath(Path.Combine(sbz1, "Worlds"), path), file.Find("NAVIGATIONGRID") is not null, file.Find("NAVIGATIONGRAPH") is not null);
            var spawned = new List<(SpawnedObject Object, bool FromBlock)>();
            if (file.Find("OBJECTATTRIBS") is { } attributes)
            {
                foreach (var original in RegistryBinary.ReadTrees(file.ReadData(attributes), attributes.UserData0))
                {
                    map.SourceObjects++;
                    foreach (var obj in templates.Spawn(original))
                    { spawned.Add((obj, !string.Equals(obj.Keys.Key, original.Key, StringComparison.Ordinal))); }
                }
            }
            map.SpawnedObjects = spawned.Count;
            map.Characters = spawned.Count(s => s.Object.ClassName.Equals("character", StringComparison.OrdinalIgnoreCase));
            map.WaitSpawn = spawned.Count(s => IsCharacter(s.Object) && HasFlag(s.Object, CharacterKeyFlags.WaitSpawn));
            map.SpawnDead = spawned.Count(s => IsCharacter(s.Object) && HasFlag(s.Object, CharacterKeyFlags.SpawnDead));
            map.InitiallyAlive = spawned.Count(s => IsCharacter(s.Object) && !HasFlag(s.Object, CharacterKeyFlags.WaitSpawn | CharacterKeyFlags.SpawnDead));
            foreach (var (obj, fromBlock) in spawned)
            {
                var aiKeys = obj.Keys.Children.Where(k => k.Key.StartsWith("AI_", StringComparison.OrdinalIgnoreCase)).ToList();
                if (aiKeys.Count == 0) { continue; }
                foreach (var key in aiKeys) { keys[key.Key] = keys.GetValueOrDefault(key.Key) + 1; }
                var behaviour = (obj.Keys.GetValue("AI_BEHAVIOUR") ?? "Survive").ToUpperInvariant();
                var type = (obj.Keys.GetValue("AI_TYPE") ?? "Character").ToUpperInvariant();
                behaviours[behaviour] = behaviours.GetValueOrDefault(behaviour) + 1;
                types[type] = types.GetValueOrDefault(type) + 1;
                var pathName = obj.Keys.GetValue("AI_PATH") ?? "";
                var matching = spawned.Where(s => string.Equals(s.Object.Keys.GetValue("TARGETNAME"), pathName, StringComparison.OrdinalIgnoreCase) && pathName.Length > 0).ToList();
                var pathStatus = behaviour is "PATROL" or "LEAD"
                    ? pathName.Length == 0 ? "не задан" : matching.Count == 0 ? "не найден"
                    : matching.Exists(s => s.Object.ClassName.Equals("engine_path", StringComparison.OrdinalIgnoreCase)) ? "engine_path" : "чужой класс" : "не требуется";
                var limitations = new List<string>();
                if (type is not ("CHARACTER" or "WRAITH" or "DRAGON" or "DRAGONBAT" or "VULTURE" or "DURZU" or "DURZUSPAWN" or "VATAR" or "ZURANA"))
                { limitations.Add("неизвестное ядро: исследовать в 5.9"); }
                if (behaviour is not ("SURVIVE" or "HOLD" or "PATROL" or "EXPLORE" or "FOLLOW" or "GUARD" or "LEAD" or "ESCAPE" or "AMBUSH" or "ENGAGE" or "AVOID"
                    or "WRAITH" or "DRAGON" or "DURZU" or "VATAR" or "ZURANA"))
                { limitations.Add("неизвестное поведение: исследовать в 5.9"); }
                if (aiKeys.Exists(k => k.Key.StartsWith("AI_EVENT_", StringComparison.OrdinalIgnoreCase) || k.Key.StartsWith("AI_IMPULSE", StringComparison.OrdinalIgnoreCase)))
                { limitations.Add("события/стартовые импульсы: состав и границы см. --scripts"); }
                map.Ai.Add(new AiObjectCensus(obj.Keys.Key, obj.ClassName, obj.Keys.GetValue("TARGETNAME") ?? "", fromBlock,
                    obj.Keys.GetValue("FLAGS") ?? "", HasFlag(obj, CharacterKeyFlags.WaitSpawn), HasFlag(obj, CharacterKeyFlags.SpawnDead), behaviour, type, pathName, pathStatus,
                    obj.Keys.GetValue("AI_LEADER") ?? "", obj.Keys.GetValue("AI_TARGET") ?? "",
                    obj.Transform.Translation.X, obj.Transform.Translation.Y, obj.Transform.Translation.Z,
                    aiKeys.Select(k => new AiKeyCensus(k.Key, k.Value)).ToArray(), limitations.ToArray()));
            }
            maps.Add(map);
        }
        Require(maps.Count > 0, "ai-check: не найден ни один мир");
        Require(maps.Sum(m => m.Ai.Count) > 0, "ai-check: нет объектов ИИ; пустая перепись не считается проверкой");
        var registry = RegistryText.Load(Path.Combine(sbz1, "registry", "Sv.xrg"));
        var aiTemplates = RegistryText.Load(Path.Combine(sbz1, "registry", "Tpl_AICharacters.xrg")).Children
            .Select(node =>
            {
                var expanded = templates.Evaluate(node);
                return new AiTemplateCensus(node.Key, expanded.GetValue("CLASSNAME") ?? "",
                    expanded.GetValue("AI_TYPE") ?? "Character", expanded.GetValue("AI_BEHAVIOUR") ?? "Survive",
                    expanded.Children.Where(k => k.Key.StartsWith("AI_", StringComparison.OrdinalIgnoreCase))
                        .Select(k => new AiKeyCensus(k.Key, k.Value)).ToArray());
            }).ToArray();
        var report = new AiCensusReport(maps, behaviours, types, keys,
            aiTemplates.Length, aiTemplates,
            registry.Children.Where(k => k.Key.StartsWith("AI_", StringComparison.OrdinalIgnoreCase) || k.Key.Equals("CHAR_AI", StringComparison.OrdinalIgnoreCase) || k.Key.Equals("CHAR_MOVE", StringComparison.OrdinalIgnoreCase))
                .Select(k => new AiKeyCensus(k.Key, k.Value)).ToArray());
        if (output is not null) { File.WriteAllText(output, JsonSerializer.Serialize(report, AiCensusJsonContext.Default.AiCensusReport)); }
        Console.WriteLine(Invariant($"ai-check перепись: {maps.Count} миров, {maps.Sum(m => m.SourceObjects)} исходных объектов; {maps.Sum(m => m.Characters)} персонажей, {maps.Sum(m => m.Ai.Count)} объектов с AI_*, {maps.Sum(m => m.Ai.Count(a => a.FromBlock))} из вложенных блоков; {report.AiTemplates} блоков Tpl_AICharacters"));
        Console.WriteLine("поведения: " + string.Join(", ", behaviours.Select(p => Invariant($"{p.Key}={p.Value}"))));
        Console.WriteLine("ядра: " + string.Join(", ", types.Select(p => Invariant($"{p.Key}={p.Value}"))));
        Console.WriteLine(Invariant($"начальные живые={maps.Sum(m => m.InitiallyAlive)}, WaitSpawn={maps.Sum(m => m.WaitSpawn)}, SpawnDead={maps.Sum(m => m.SpawnDead)}; максимум персонажей в мире={maps.Max(m => m.Characters)}, максимум начальных живых={maps.Max(m => m.InitiallyAlive)} (режимы SERVERFLAGS не фильтруются)"));
        foreach (var map in maps)
        {
            Console.WriteLine(Invariant($"{map.Name}: characters={map.Characters}, alive={map.InitiallyAlive}, wait={map.WaitSpawn}, dead={map.SpawnDead}, AI={map.Ai.Count}, grid={map.Grid}, graph={map.Graph}"));
            foreach (var ai in map.Ai.Where(a => a.Behaviour is "PATROL" or "LEAD" && a.PathStatus != "engine_path"))
            { Console.WriteLine($"  {ai.Name}/{ai.ObjectKey}: {ai.Behaviour}, AI_PATH={ai.Path}, {ai.PathStatus}"); }
        }
        Console.WriteLine("Перепись завершена. Она не исполняет поведение или динамические сценарии; векторы и движение проверяются режимами --vectors и --motion.");
        return 0;
    }

    private static bool IsCharacter(SpawnedObject obj) => obj.ClassName.Equals("character", StringComparison.OrdinalIgnoreCase);
    private static bool HasFlag(SpawnedObject obj, CharacterKeyFlags flags) =>
        ((CharacterKeyFlags)KeyFlags.Parse(obj.Keys.GetValue("FLAGS"), CharacterKeyFlagNames.Names) & flags) != 0;

    internal sealed record AiKeyCensus(string Key, string Value);
    internal sealed record AiTemplateCensus(string Name, string Class, string CoreType, string Behaviour, AiKeyCensus[] Keys);
    internal sealed record AiObjectCensus(string ObjectKey, string Class, string Name, bool FromBlock, string Flags, bool WaitSpawn, bool SpawnDead,
        string Behaviour, string CoreType, string Path, string PathStatus, string Leader, string Target,
        float X, float Y, float Z, AiKeyCensus[] Keys, string[] Limitations);
    internal sealed record AiMapCensus(string Name, bool Grid, bool Graph)
    {
        public int SourceObjects { get; set; }
        public int SpawnedObjects { get; set; }
        public int Characters { get; set; }
        public int InitiallyAlive { get; set; }
        public int WaitSpawn { get; set; }
        public int SpawnDead { get; set; }
        public List<AiObjectCensus> Ai { get; } = [];
    }
    internal sealed record AiCensusReport(List<AiMapCensus> Worlds, SortedDictionary<string, int> Behaviours,
        SortedDictionary<string, int> CoreTypes, SortedDictionary<string, int> Keys, int AiTemplates, AiTemplateCensus[] Templates, AiKeyCensus[] Settings);
}

[JsonSerializable(typeof(Program.AiCensusReport))]
internal sealed partial class AiCensusJsonContext : JsonSerializerContext;
