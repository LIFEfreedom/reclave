using System.Text.Json;
using System.Text.Json.Serialization;
using Reclave.Engine.Server;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Formats.Registry;

namespace Reclave.Diagnostics;

    // Статическая перепись раскрытых объектов. Наличие записи не доказывает её исполнение.
    internal sealed class DeliveryCensus
    {
        internal static IEnumerable<(string Path, RegistryNode Key)> AiLeaves(RegistryNode node, string prefix)
        {
            foreach (var child in node.Children)
            {
                if (child.GetValue("CLASSNAME") is not null) { continue; } // Вложенный объект сканируется отдельно после Spawn.
                var path = prefix + "/" + child.Key; yield return (path, child);
                foreach (var leaf in AiLeaves(child, path)) { yield return leaf; }
            }
        }

        public List<DeliveryBaseObject> BaseObjects { get; } = [];
        public List<DeliveryBaseObject> UnknownClasses { get; } = [];
        public List<DeliveryMessage> GameMessages { get; } = [];
        public List<DeliveryExit> Exits { get; } = [];
        public List<DeliverySpeaker> Speakers { get; } = [];
        public List<DeliveryUse> ImplicitUses { get; } = [];
        public List<DeliveryUseItem> UseItems { get; } = [];
        public int CheckedSpeakers { get; set; }
        public int CheckedDialogueLines { get; set; }
        public int CheckedContactTriggers { get; set; }
        public int PrefabInstances { get; private set; }

        public void AddPrefab(string world, SpawnedObject obj, ServerClassRegistry registry, ResourceManager files, string prefix, int depth = 0)
        {
            if (!obj.ClassName.Equals("prefab", StringComparison.OrdinalIgnoreCase) || obj.Keys.GetValue("PREFAB") is not { Length: > 0 } path) { return; }
            if (depth >= 32) { throw new InvalidDataException($"Цикл префабов: {world}/{prefix}/{path}"); }
            var prefab = files.GetWorld(path.Trim()) ?? throw new InvalidDataException($"Нет префаба {world}/{prefix}/{path}");
            PrefabInstances++;
            var source = 1;
            foreach (var original in prefab.Objects.Skip(1)) // SpawnWorld не создаёт WORLDSPAWN префаба.
            {
                source++;
                var part = 0;
                foreach (var child in files.Templates.Spawn(original))
                {
                    // PrefabObject накладывает MAINENTITY_* на названную сущность после её создания.
                    var keys = child.Keys.Clone();
                    if (string.Equals(keys.GetValue("TARGETNAME"), obj.Keys.GetValue("MAINENTITY"), StringComparison.OrdinalIgnoreCase)
                        && obj.Keys.GetValue("MAINENTITY") is { Length: > 0 })
                    {
                        foreach (var key in obj.Keys.Children.Where(k => k.Key.StartsWith("MAINENTITY_", StringComparison.OrdinalIgnoreCase)))
                        {
                            var copy = new RegistryNode(key.Key[11..], key.Value);
                            foreach (var nested in key.Children) { copy.Add(nested.Clone()); }
                            if (keys.IndexOf(copy.Key) is var keyIndex and >= 0) { keys.SetChild(keyIndex, copy); }
                            else { keys.Add(copy); }
                        }
                    }
                    var identity = $"{prefix}@{path}/{source}.{part++}";
                    var spawned = child with { Keys = keys };
                    Add(world, spawned, registry, keyPrefix: identity);
                    AddPrefab(world, spawned, registry, files, identity, depth + 1);
                }
            }
        }

        public void Add(string world, SpawnedObject obj, ServerClassRegistry registry, int source = 0, int part = 0, string? keyPrefix = null)
        {
            var name = obj.Keys.GetValue("TARGETNAME") ?? "";
            var objectKey = keyPrefix ?? (source == 0 ? obj.Keys.Key : $"{source}.{part}");
            if (obj.ClassName.Equals("RPG", StringComparison.OrdinalIgnoreCase))
            {
                Speakers.Add(new(world, objectKey, name, obj.Keys.GetValue("DIALOGUE") ?? "", obj.Keys.GetValue("RPGOBJECT") ?? ""));
            }
            if (obj.ClassName.Equals("TRIGGER_EXT", StringComparison.OrdinalIgnoreCase)
                && obj.Keys.GetValue("USE_RPGOBJECT") is { Length: > 0 } item
                && (KeyFlags.Parse(obj.Keys.GetValue("INTERSECTIONFLAGS") ?? "Character", PhysicsKeyFlags.Collision)
                    & (int)Reclave.Engine.Physics.CollisionFlags.Use) == 0)
            {
                ImplicitUses.Add(new(world, objectKey, name, item, obj.Keys.GetValue("ORIGIN") ?? "",
                    obj.Keys.GetValue("INTERSECTIONFLAGS") ?? "Character", obj.Keys.GetValue("TRIGGERFLAGS") ?? "",
                    obj.Keys.GetValue("DELAY") ?? "0", AiLeaves(obj.Keys, "").Where(k => k.Key.Value.Contains(';', StringComparison.Ordinal))
                        .Select(k => k.Path + "=" + k.Key.Value).ToArray()));
            }
            if (!registry.Contains(obj.ClassName))
            {
                UnknownClasses.Add(new(world, objectKey, name, obj.ClassName, "не создаётся: нет класса и шаблона"));
                return;
            }
            if (!registry.IsImplemented(obj.ClassName))
            {
                BaseObjects.Add(new(world, objectKey, name, obj.ClassName, DeliveryOwner(obj.ClassName)));
            }
            if (obj.ClassName.Equals("trigger_changeworld", StringComparison.OrdinalIgnoreCase)
                || obj.ClassName.Equals("fleezone", StringComparison.OrdinalIgnoreCase))
            {
                Exits.Add(new(world, objectKey, name, obj.ClassName, "", ""));
            }
            foreach (var (path, key) in AiLeaves(obj.Keys, ""))
            {
                var text = key.Value;
                if (key.Key.StartsWith("TIMEDMESSAGE", StringComparison.OrdinalIgnoreCase))
                { var separator = text.IndexOf(';', StringComparison.Ordinal); text = separator < 0 ? "" : text[(separator + 1)..]; }
                // Значение должно быть записью CODE;TARGET;PARAM0, а не обычным числовым ключом.
                if (!text.Contains(';', StringComparison.Ordinal)) { continue; }
                var message = SimpleMessage.Parse(text);
                if (message.TargetType == MessageTarget.Game && message.Code is
                    0x129 or 0x139 or 0x1014 or 0x102C or 0x12B or 0x131 or 0x132 or 0x133
                    or 0x141 or 0x80 or 0x13B or 0x13C or 0x1048 or 0x2005)
                {
                    GameMessages.Add(new(world, objectKey, name, path, message.Code, message.Param0, key.Value, "этап 6"));
                }
                if (message.Code == 0x128)
                {
                    Exits.Add(new(world, objectKey, name, message.Param0 == 1 ? "победа" : "результат " + message.Param0,
                        path, key.Value));
                }
            }
        }

        private static string DeliveryOwner(string className) => className.ToUpperInvariant() switch
        {
            "GAME_SETTINGS" or "TRIGGER_CHECKPOINT" or "TRIGGER_CHANGEWORLD" or "INFO_INTERMISSION"
                or "SPECTATORINTERMISSION" => "этап 6",
            "NAVNODE" or "NAVIGATIONPROBE" or "NULL" => "этап 7; служебный остаток",
            "INFO_PLAYER_START" or "INFO_TELEPORT_DESTINATION" => "служебный; используется внешним кодом",
            "FUNC_USERPORTAL" => "этап 7; видимость порталов",
            "P3CTF" or "P3DM" or "P3TEAMDM" or "PLAYER" or "SPECTATOR" => "этап 7; режим вне кампании",
            "FOGVOLUME" or "GRASS" or "FLARE" or "SINEFLARE" or "DYNAMICLIGHT" or "DYNAMICLIGHT2"
                or "FUNC_MIRROR" or "TRACELIGHT2" => "этап 7; графика",
            _ => "5.9; исследовать остаток",
        };

        public void Print(string? output)
        {
            BaseObjects.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.World + "/" + a.Key, b.World + "/" + b.Key));
            GameMessages.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.World + "/" + a.Key + a.Path, b.World + "/" + b.Key + b.Path));
            Exits.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.World + "/" + a.Key + a.Path, b.World + "/" + b.Key + b.Path));
            if (output is not null) { File.WriteAllText(output, JsonSerializer.Serialize(this, DeliveryCensusJsonContext.Default.DeliveryCensus)); }
            Console.WriteLine($"delivery census: basic={BaseObjects.Count}, unknown={UnknownClasses.Count}, game-messages={GameMessages.Count}, exits/results={Exits.Count}, prefab-instances={PrefabInstances}; key=порядковый номер исходного объекта.часть Spawn, не слот сервера");
            foreach (var group in UnknownClasses.GroupBy(o => o.Class.ToUpperInvariant()).OrderBy(g => g.Key))
            { Console.WriteLine($"  unknown {group.Key}: {group.Count()}; " + string.Join(", ", group.Select(o => $"{o.World}#{o.Key}/{o.Name}"))); }
            foreach (var group in BaseObjects.GroupBy(o => (Class: o.Class.ToUpperInvariant(), o.Owner)).OrderBy(g => g.Key.Class))
            {
                Console.WriteLine($"  basic {group.Key.Class}: {group.Count()}, {group.Key.Owner}; "
                    + string.Join(", ", group.GroupBy(o => o.World).Select(g => $"{g.Key}={g.Count()}")));
            }
            Console.WriteLine($"remainders: RPG={Speakers.Count}, implicit-USE={ImplicitUses.Count}, checked-speakers={CheckedSpeakers}, checked-lines={CheckedDialogueLines}, checked-contact-triggers={CheckedContactTriggers}");
            foreach (var row in ImplicitUses.OrderBy(o => o.World).ThenBy(o => o.Key))
            { Console.WriteLine($"  implicit-USE {row.World}#{row.Key}/{row.Name}: {row.Item}; {string.Join(" | ", row.Messages)}"); }
            foreach (var group in GameMessages.GroupBy(o => o.Code).OrderBy(g => g.Key))
            {
                Console.WriteLine($"  game 0x{group.Key:X}: {group.Count()}, этап 6; "
                    + string.Join(", ", group.GroupBy(o => o.World).Select(g => $"{g.Key}={g.Count()}")));
            }
            foreach (var group in Exits.GroupBy(o => o.World))
            { Console.WriteLine($"  exit {group.Key}: " + string.Join(", ", group.Select(o => $"{o.Kind} #{o.Key}/{o.Name} {o.Path} {o.Text}"))); }
        }
    }

    internal sealed record DeliveryBaseObject(string World, string Key, string Name, string Class, string Owner);
    internal sealed record DeliveryMessage(string World, string Key, string Name, string Path, int Code, int Param0, string Text, string Owner);
    internal sealed record DeliveryExit(string World, string Key, string Name, string Kind, string Path, string Text);
    internal sealed record DeliverySpeaker(string World, string Key, string Name, string Dialogue, string RpgObject);
    internal sealed record DeliveryUse(string World, string Key, string Name, string Item, string Origin,
        string IntersectionFlags, string TriggerFlags, string Delay, string[] Messages);
    internal sealed record DeliveryUseItem(string Name, string Class, int ItemType, int Inventory, bool DontDestroy);

[JsonSerializable(typeof(DeliveryCensus))]
internal sealed partial class DeliveryCensusJsonContext : JsonSerializerContext;
