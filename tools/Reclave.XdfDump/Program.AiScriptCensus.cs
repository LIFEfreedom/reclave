using System.Text.Json;
using Reclave.Diagnostics;
using System.Text.Json.Serialization;
using System.Globalization;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Registry;
using Reclave.Game.Server.AI;
using Reclave.Game.Server;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static void CensusAiScripts(string sbz1, string? output)
    {
        var templates = TemplateLibrary.Load(sbz1);
        var records = new List<AiScriptRecord>();
        var unhandled = new List<UnhandledAiImpulse>();
        var worlds = 0;
        foreach (var path in Directory.EnumerateFiles(Path.Combine(sbz1, "Worlds"), "*.xw", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            using var file = DataFile.Open(path);
            var objects = file.Find("OBJECTATTRIBS") is { } attributes
                ? RegistryBinary.ReadTrees(file.ReadData(attributes), attributes.UserData0).SelectMany(templates.Spawn).ToArray() : [];
            var name = Path.GetRelativePath(Path.Combine(sbz1, "Worlds"), path);
            worlds++;
            foreach (var obj in objects) { ScanAiCommands(name, obj, objects, records); }
            var registry = new ServerClassRegistry(); GameServerClasses.Register(registry);
            var runtime = new ServerWorld(registry, new ResourceManager(sbz1, templates), new ServerOptions { PauseUntilLoaded = false });
            runtime.Log = line =>
            {
                if (!line.StartsWith("ИИ ", StringComparison.Ordinal) || !line.Contains(" не обработан;", StringComparison.Ordinal)) { return; }
                var fields = line.Split([' ', ':'], StringSplitOptions.RemoveEmptyEntries);
                unhandled.Add(new(name, runtime.Tick, int.Parse(fields[1], CultureInfo.InvariantCulture), int.Parse(fields[3], CultureInfo.InvariantCulture), line));
            };
            runtime.ChangeWorld(Path.ChangeExtension(name, null));
            runtime.AddPlayer(0);
            runtime.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientEntered, 0));
            for (var tick = 0; tick < 100; tick++) { runtime.Simulate(); }
        }
        var templateRecords = new List<AiScriptRecord>();
        foreach (var name in templates.Names.Order(StringComparer.OrdinalIgnoreCase))
        {
            var request = new RegistryNode(name, ""); request.Add(new("CLASSNAME", name));
            var objects = templates.Spawn(request).ToArray();
            foreach (var obj in objects) { ScanAiCommands("template:" + name, obj, objects, templateRecords); }
        }
        var rpg = TemplateLibrary.Load(sbz1, "rpgtemplates");
        var weapons = new List<AiItemRecord>();
        foreach (var name in rpg.Names.Order(StringComparer.OrdinalIgnoreCase))
        {
            var request = new RegistryNode(name, ""); request.Add(new("CLASSNAME", name));
            var node = rpg.Evaluate(request); var type = node.GetValue("AI_TYPE");
            if (!string.IsNullOrEmpty(type)) { weapons.Add(new(name, node.GetValue("RPGCLASS") ?? node.GetValue("CLASSNAME") ?? "", type,
                KeyFlags.Number(node.GetValue("ITEMTYPE") ?? "0"), AiWeaponRules.Class(type))); }
        }
        Require(worlds == 148 && records.Count > 0 && weapons.Count > 0, "script census: неполные или пустые ресурсы");
        foreach (var record in records.Concat(templateRecords))
        {
            Require(record.Code == 0x100E || record.Impulse is >= 0 and <= 18 or >= 20 and <= 37 or >= 40 and <= 55
                or >= 64 and <= 100 or >= 110 and <= 117 or 120, $"Неизвестное действие: {record.World}{record.Key}: {record.Text}");
        }
        var report = new AiScriptReport(worlds, records, templateRecords, weapons, 100, unhandled);
        if (output is not null) { File.WriteAllText(output, JsonSerializer.Serialize(report, AiScriptJsonContext.Default.AiScriptReport)); }
        Console.WriteLine($"ai script census: {worlds} миров, {records.Count} записей уровня, {templateRecords.Count} записей шаблонов, {weapons.Count} AI_TYPE предметов");
        foreach (var group in records.GroupBy(r => (r.Code, r.Impulse, r.Startup)).OrderBy(g => g.Key.Code).ThenBy(g => g.Key.Impulse))
        { Console.WriteLine($"  code=0x{group.Key.Code:X} id={group.Key.Impulse} startup={group.Key.Startup}: {group.Count()}"); }
        foreach (var group in weapons.GroupBy(w => w.AiType).OrderBy(g => g.Key)) { Console.WriteLine($"  {group.Key}: {group.Count()}"); }
        foreach (var group in records.GroupBy(r => r.Resolution).OrderBy(g => g.Key))
        { Console.WriteLine($"  получатели: {group.Key}: {group.Count()}"); }
        foreach (var group in records.Where(r => r.Impulse == 120).GroupBy(r => r.World).OrderBy(g => g.Key))
        { Console.WriteLine($"  особое ядро id=120: {group.Key}: {group.Count()}; {string.Join(", ", group.SelectMany(r => r.Receivers).Distinct())}"); }
        Console.WriteLine($"  runtime: 100 тактов на мир со стоящим игроком, необработанных импульсов={unhandled.Count}");
        foreach (var group in unhandled.GroupBy(r => (r.World, r.Impulse)).OrderBy(g => g.Key.World).ThenBy(g => g.Key.Impulse))
        { Console.WriteLine($"  unhandled {group.Key.World} id={group.Key.Impulse}: {group.Count()}; " + string.Join(" | ", group.Select(r => r.Detail).Distinct())); }
        Console.WriteLine("Это перепись команд и потенциальных получателей, а не подтверждение исполнения; динамические адресаты остаются явными.");
    }
    private static void ScanAiCommands(string world, SpawnedObject owner, IReadOnlyList<SpawnedObject> objects, List<AiScriptRecord> records)
    {
        foreach (var (path, key) in DeliveryCensus.AiLeaves(owner.Keys, ""))
        {
            var startup = key.Key.StartsWith("AI_IMPULSE", StringComparison.OrdinalIgnoreCase);
            var messageText = key.Value;
            if (key.Key.StartsWith("TIMEDMESSAGE", StringComparison.OrdinalIgnoreCase))
            { var separator = messageText.IndexOf(';', StringComparison.Ordinal); messageText = separator < 0 ? "" : messageText[(separator + 1)..]; }
            var message = SimpleMessage.Parse(messageText);
            if (!startup && message.Code is not (0x111 or 0x100E)) { continue; }
            var code = startup ? 0x111 : message.Code;
            var impulse = startup ? KeyFlags.Number(key.Value.Split(';')[0]) : message.Param0;
            var matches = startup || message.TargetType == MessageTarget.This ? new[] { owner }
                : message.TargetType == MessageTarget.Name ? objects.Where(o => string.Equals(o.Keys.GetValue("TARGETNAME"), message.Target, StringComparison.OrdinalIgnoreCase)).ToArray() : [];
            var receivers = matches.Select(o => o.ClassName + ":" + (o.ClassName.Equals("character", StringComparison.OrdinalIgnoreCase) ? o.Keys.GetValue("AI_TYPE") ?? "Character" : "без AI")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var noAiReceiver = matches.Length > 0 && matches.All(o => !o.ClassName.Equals("character", StringComparison.OrdinalIgnoreCase));
            var scope = noAiReceiver ? "адресат без AI: сообщение не исполняется" : code == 0x100E ? "захват игрока"
                : impulse == 120 ? "команда особого ядра; исполнение зависит от адресата и текста"
                : impulse is >= 75 and <= 79 ? "особое поведение; исполнение зависит от ядра"
                : impulse is >= 80 and <= 95 ? "неизвестное особое поведение: исследовать в 5.9"
                : impulse == 18 ? "отложено: режим отсутствует на уровнях"
                : "обычная команда";
            records.Add(new(world, owner.Keys.Key, owner.Keys.GetValue("TARGETNAME") ?? "", owner.ClassName, path, key.Value,
                code, impulse, startup, startup ? "$this" : message.Target, receivers,
                matches.Length == 0 ? message.TargetType == MessageTarget.Name ? "динамический/не найден в статической переписи" : "контекст игрока/активатора/игры" : "статический адресат", scope));
        }
    }
    internal sealed record AiScriptRecord(string World, string ObjectKey, string OwnerName, string OwnerClass, string Key, string Text,
        int Code, int Impulse, bool Startup, string Target, string[] Receivers, string Resolution, string Scope);
    internal sealed record AiItemRecord(string Name, string Class, string AiType, int ItemType, int HandlerClass);
    internal sealed record UnhandledAiImpulse(string World, int Tick, int Object, int Impulse, string Detail);
    internal sealed record AiScriptReport(int Worlds, List<AiScriptRecord> Commands, List<AiScriptRecord> Templates, List<AiItemRecord> Items,
        int RuntimeTicks, List<UnhandledAiImpulse> Unhandled);
}
[JsonSerializable(typeof(Program.AiScriptReport))]
internal sealed partial class AiScriptJsonContext : JsonSerializerContext;
