using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Server;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int SourceLinksCheck(string sbz1, string output)
    {
        var files = new ResourceManager(sbz1);
        var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
        var worlds = new JsonArray(); var inputs = new JsonArray(); var transitionMentions = new JsonArray(); var binaryRegistries = new JsonArray();
        var worldRoot = Path.Combine(sbz1, "Worlds");
        var transitionNames = new[] { "Trigger_ChangeWorld", "Trigger_TransitZone" };
        foreach (var path in Directory.EnumerateFiles(worldRoot, "*.xw", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetRelativePath(worldRoot, path);
            var source = files.GetWorld(name)!;
            var expanded = source.Objects.SelectMany((node, index) => files.Templates.Spawn(node).Select(spawn => (Index: index + 1, Spawn: spawn))).ToArray();
            var ai = new JsonArray(); var parents = new JsonArray(); var checkpoints = new JsonArray(); var transitions = new JsonArray(); var unavailable = new JsonArray();
            foreach (var (index, spawn) in expanded)
            {
                var keys = spawn.Keys; var owner = keys.GetValue("TARGETNAME") ?? "";
                if (!classes.Contains(spawn.ClassName)) { unavailable.Add((JsonNode)Row(index, owner, spawn.ClassName, "CLASSNAME", spawn.ClassName)); }
                if (transitionNames.Contains(spawn.ClassName, StringComparer.OrdinalIgnoreCase))
                { transitions.Add((JsonNode)Row(index, owner, spawn.ClassName, "CLASSNAME", spawn.ClassName)); }
                foreach (var key in keys.Children)
                {
                    if (key.Key.Equals("PARENT", StringComparison.OrdinalIgnoreCase) && key.Value.Length > 0)
                    {
                        var row = Row(index, owner, spawn.ClassName, key.Key, key.Value);
                        row["Target"] = ServerWorld.NameKey(key.Value);
                        row["ExactDefinitions"] = expanded.Count(s => s.Spawn.Keys.Children.Any(k => k.Key.Equals("TARGETNAME", StringComparison.OrdinalIgnoreCase)
                            && ServerWorld.NameKey(k.Value) == ServerWorld.NameKey(key.Value)));
                        parents.Add((JsonNode)row);
                    }
                    var text = key.Value;
                    if (key.Key.StartsWith("TIMEDMESSAGE", StringComparison.OrdinalIgnoreCase))
                    { var separator = text.IndexOf(';', StringComparison.Ordinal); text = separator < 0 ? "" : text[(separator + 1)..]; }
                    var message = SimpleMessage.Parse(text);
                    if (message.Code == 0 || message.TargetType != MessageTarget.Name) { continue; }
                    var record = Row(index, owner, spawn.ClassName, key.Key, key.Value);
                    record["Target"] = message.Target; record["Code"] = message.Code; record["Param0"] = message.Param0;
                    record["ExactDefinitions"] = expanded.Count(s => s.Spawn.Keys.Children.Any(k => k.Key.Equals("TARGETNAME", StringComparison.OrdinalIgnoreCase)
                        && ServerWorld.NameKey(k.Value) == message.Target));
                    if (key.Key.StartsWith("AI_EVENT_", StringComparison.OrdinalIgnoreCase) && record["ExactDefinitions"]!.GetValue<int>() == 0) { ai.Add((JsonNode)record); }
                    else if ((key.Key.StartsWith("MSG_", StringComparison.OrdinalIgnoreCase) || key.Key.StartsWith("TIMEDMESSAGE", StringComparison.OrdinalIgnoreCase)
                        || key.Key.StartsWith("MESSAGE", StringComparison.OrdinalIgnoreCase)) && (message.Target.StartsWith("CP1COUNT", StringComparison.Ordinal)
                        || message.Target is "CP_TRG12" or "L_M22")) { checkpoints.Add((JsonNode)record); }
                }
            }
            var masks = new JsonArray();
            foreach (var mask in new[] { 1, 4 })
            {
                var warnings = new List<string>();
                var world = new ServerWorld(classes, files, new ServerOptions { PauseUntilLoaded = false, Seed = 1 }) { SpawnMask = mask, Log = warnings.Add };
                world.ChangeWorld(name);
                var missingAi = new JsonArray(); var liveParents = new JsonArray(); var links = new JsonArray();
                foreach (var row in ai.OfType<JsonObject>())
                {
                    var live = world.Objects.Where(o => o.Name == ServerWorld.NameKey(row["Owner"]!.GetValue<string>())).ToArray();
                    foreach (var actor in live.OfType<CharacterObject>())
                    foreach (var record in actor.Ai.Records.Where(r => r.Key == row["Key"]!.GetValue<string>() && r.Value == row["Value"]!.GetValue<string>()))
                    {
                        var message = SimpleMessage.Parse(record.Value, record.NamePrefix);
                        var copy = row.DeepClone().AsObject(); copy["RuntimeTarget"] = message.Target;
                        copy["Recipients"] = world.FindAll(message.Target).Count; copy["Actor"] = actor.Index;
                        // Диагностическая отправка записи; это не естественное событие ИИ или прохождение.
                        message.Send(world, actor.Index, -1); copy["RecordDispatched"] = true; missingAi.Add((JsonNode)copy);
                    }
                }
                foreach (var obj in world.Objects.Where(o => !string.IsNullOrEmpty(o.ParentName)))
                { liveParents.Add((JsonNode)new JsonObject { ["Index"] = obj.Index, ["Name"] = obj.Name, ["Class"] = obj.ClassName, ["Target"] = obj.ParentName, ["Parent"] = obj.Core.Parent, ["Recipients"] = world.FindAll(obj.ParentName!).Count }); }
                foreach (var row in checkpoints.OfType<JsonObject>())
                { var copy = row.DeepClone().AsObject(); copy["Recipients"] = world.FindAll(row["Target"]!.GetValue<string>()).Count; links.Add((JsonNode)copy); }
                masks.Add((JsonNode)new JsonObject { ["Mask"] = mask, ["Ai"] = missingAi, ["Parents"] = liveParents, ["CheckpointLinks"] = links, ["Warnings"] = Strings(warnings) });
            }
            worlds.Add((JsonNode)new JsonObject { ["World"] = name, ["ExpandedCount"] = expanded.Length, ["Ai"] = ai, ["Parents"] = parents, ["CheckpointLinks"] = checkpoints, ["Transitions"] = transitions, ["UnavailableObjects"] = unavailable, ["Masks"] = masks });
        }
        foreach (var path in Directory.EnumerateFiles(sbz1, "*.xrg", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var bytes = File.ReadAllBytes(path);
            if (!bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) && bytes.AsSpan().Contains((byte)0))
            {
                binaryRegistries.Add((JsonNode?)JsonValue.Create(Path.GetRelativePath(sbz1, path)));
                foreach (var transition in transitionNames.Where(t => Encoding.Latin1.GetString(bytes).Contains(t, StringComparison.OrdinalIgnoreCase)
                    || Encoding.Unicode.GetString(bytes).Contains(t, StringComparison.OrdinalIgnoreCase)))
                { transitionMentions.Add((JsonNode)new JsonObject { ["File"] = Path.GetRelativePath(sbz1, path), ["Key"] = "binary-literal", ["Class"] = transition }); }
                continue;
            }
            foreach (var (key, node) in LinkLeaves(RegistryText.Parse(RegistryText.Decode(bytes))))
            foreach (var transition in transitionNames.Where(t => node.Value.Contains(t, StringComparison.OrdinalIgnoreCase)))
            { transitionMentions.Add((JsonNode)new JsonObject { ["File"] = Path.GetRelativePath(sbz1, path), ["Key"] = key, ["Value"] = node.Value, ["Class"] = transition }); }
        }
        foreach (var path in Directory.EnumerateFiles(sbz1, "*", SearchOption.AllDirectories).Where(p => Path.GetExtension(p).Equals(".xrg", StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(p).Equals(".xw", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase))
        { using var stream = File.OpenRead(path); inputs.Add((JsonNode)new JsonObject { ["Path"] = Path.GetFullPath(path), ["SHA256"] = Convert.ToHexString(SHA256.HashData(stream)) }); }
        Require(worlds.Count > 0 && inputs.Count > worlds.Count, "source links: пустая перепись");
        File.WriteAllText(output, new JsonObject { ["Seed"] = 1, ["Masks"] = new JsonArray(1, 4), ["Worlds"] = worlds, ["Inputs"] = inputs,
            ["TransitionMentions"] = transitionMentions, ["BinaryRegistriesSearchedAsLiterals"] = binaryRegistries, ["RecordDispatchIsDiagnostic"] = true, ["OrdinaryRoutesVerified"] = false,
            ["ResourcesEdited"] = false, ["AliasesAdded"] = false }.ToJsonString());
        Console.WriteLine($"source links: {worlds.Count} миров, {inputs.Count} входных файлов; seed1, маски1/4, диагностические отправки");
        return 0;
    }

    private static JsonObject Row(int index, string owner, string className, string key, string value) =>
        new() { ["SourceIndex"] = index, ["Owner"] = owner, ["Class"] = className, ["Key"] = key, ["Value"] = value };

    private static JsonArray Strings(IEnumerable<string> values) => new(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());

    private static IEnumerable<(string Key, RegistryNode Node)> LinkLeaves(RegistryNode node, string path = "")
    {
        var here = path + "/" + node.Key; yield return (here, node);
        foreach (var child in node.Children)
        foreach (var value in LinkLeaves(child, here)) { yield return value; }
    }
}
