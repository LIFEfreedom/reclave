using Reclave.Engine;
using Reclave.Diagnostics;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;

namespace Reclave.XdfDump;

internal static partial class Program
{
    // Проверка сценарных операций на настоящих размещениях, без ручного прохождения уровня.
    private static void CheckRemainderDialogues(string sbz1, DeliveryCensus census)
    {
        string[] expectedContacts = ["ancestors/565.0", "Ark_Moor_D/616.0", "Celenheim/314.0", "Celenheim/317.0",
            "Deserted_Temple/820.0", "Iellon_Outpost_D/476.0", "Iellon_Outpost_L/669.0", "Outland_Wastes/718.0",
            "Outland_Wastes/731.0", "the_great_wall/361.0", "the_great_wall/710.0", "the_great_wall/732.0", "Wilderness_II/81.0"];
        var actualContacts = census.ImplicitUses.Select(row => row.World + "/" + row.Key).Order(StringComparer.Ordinal).ToArray();
        Require(actualContacts.SequenceEqual(expectedContacts.Order(StringComparer.Ordinal)),
            "remainders: изменён набор 13 контактных триггеров: " + string.Join(", ", actualContacts));
        Require(census.Speakers.Count == 61, "remainders: изменён набор 61 говорящего объекта");
        var factory = new RpgFactory(new ResourceManager(sbz1).RpgTemplates);
        foreach (var name in census.ImplicitUses.Select(o => o.Item).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            var item = factory.Create(name) as RpgItem;
            Require(item is not null, "remainders: нет предмета " + name);
            var row = new DeliveryUseItem(name, item!.ClassName, item.ItemType, item.ItemType >> 8, item is RpgPickup { DontDestroy: true });
            census.UseItems.Add(row);
            Console.WriteLine($"  use-item {row.Name}: {row.Class}, type={row.ItemType}, inventory={row.Inventory}, DONTDESTROY={row.DontDestroy}");
        }
        foreach (var map in census.Speakers.GroupBy(s => s.World))
        {
            var registry = new ServerClassRegistry(); GameServerClasses.Register(registry);
            var world = new ServerWorld(registry, new ResourceManager(sbz1), new ServerOptions { PauseUntilLoaded = false });
            world.ChangeWorld(Path.ChangeExtension(map.Key, null));
            var speakers = world.Objects.OfType<DialogueObject>().ToArray();
            Require(speakers.Length == map.Count(), $"{map.Key}: RPG создано {speakers.Length}/{map.Count()}");
            foreach (var speaker in speakers)
            {
                var name = ResourceNames.Rest(world.Resources.NameOf(speaker.State.Dialogue));
                var dialogue = world.Files.GetDialogue(name);
                Require(dialogue is { Items.Count: > 0 }, $"{map.Key}/{speaker.Name}: нет диалога {name}");
                foreach (var item in dialogue!.Items)
                {
                    var before = speaker.State; var sounds = world.Sounds.Count;
                    Require(world.Send(speaker.Index, new(GameMessages.CharacterSound, item.Number)) == 1,
                        $"{map.Key}/{speaker.Name}: реплика {item.Number} не исполнена");
                    var expected = item.Text.Length > 0
                        ? before with { SubtitleLine = item.Number, SubtitleTick = world.Tick } : before;
                    Require(speaker.State == expected, $"{map.Key}/{speaker.Name}: текст {item.Number}");
                    Require(world.Sounds.Count == sounds + (item.Sound.Length > 0 ? 1 : 0), $"{map.Key}/{speaker.Name}: звук {item.Number}");
                    if (item.Sound.Length > 0)
                    {
                        var sound = world.Sounds[^1];
                        Require(sound.Mode == 0 && sound.Position == world.WorldMatrix(speaker.Index).Translation
                            && string.Equals(world.Resources.NameOf(sound.Sound), "SND:" + item.Sound, StringComparison.OrdinalIgnoreCase),
                            $"{map.Key}/{speaker.Name}/{item.Number}: канал={sound.Mode}, место={sound.Position}, имя={world.Resources.NameOf(sound.Sound)}, ожидалось SND:{item.Sound}");
                    }
                    census.CheckedDialogueLines++;
                }
                var state = speaker.State; var count = world.Sounds.Count;
                Require(world.Send(speaker.Index, new(GameMessages.CharacterSound, -1)) == 0
                    && speaker.State == state && world.Sounds.Count == count, "Отсутствующая реплика изменила состояние");
                census.CheckedSpeakers++;
            }
        }
        Require(census.CheckedSpeakers == census.Speakers.Count, "remainders: проверены не все говорящие объекты");
        CheckRemainderContacts(sbz1, census);
    }

    // Исходные ключи и transform; Intersection отправляется напрямую, без физического пересечения объёма.
    private static void CheckRemainderContacts(string sbz1, DeliveryCensus census)
    {
        var files = new ResourceManager(sbz1);
        foreach (var row in census.ImplicitUses)
        {
            var source = files.GetWorld(Path.ChangeExtension(row.World, null))!;
            var identity = row.Key.Split('.');
            Require(identity.Length == 2 && int.TryParse(identity[0], out _), "remainders: неподдержанный источник " + row.Key);
            var placed = files.Templates.Spawn(source.Objects[int.Parse(identity[0]) - 1])[int.Parse(identity[1])];
            Require(placed.Keys.Children.All(k => !k.Key.Equals("TARGETS", StringComparison.OrdinalIgnoreCase)
                && (!k.Key.StartsWith("MESSAGE", StringComparison.OrdinalIgnoreCase) || k.Key.Equals("MESSAGE", StringComparison.OrdinalIgnoreCase)
                    || k.Key.StartsWith("MESSAGE_INSTANT", StringComparison.OrdinalIgnoreCase))),
                $"{row.World}/{row.Key}: remainders не проверяет сообщения кроме MESSAGE/MESSAGE_INSTANT* и импульсы TARGETS");
            var messages = placed.Keys.Children.Where(k => k.Key.Equals("MESSAGE", StringComparison.OrdinalIgnoreCase) || k.Key.StartsWith("MESSAGE_INSTANT", StringComparison.OrdinalIgnoreCase))
                .Select(k => SimpleMessage.Parse(k.Value)).ToArray();
            Require(messages.Length > 0 && messages.All(m => m.TargetType is MessageTarget.Name or MessageTarget.This), "remainders: неподдержанная цель " + row.Name);
            var registry = new ServerClassRegistry(); GameServerClasses.Register(registry);
            registry.Register("trigger_ext", static () => new RemainderTrigger());
            registry.Register("RemainderReceiver", static () => new RemainderReceiver());
            var world = new ServerWorld(registry, files, new ServerOptions { PauseUntilLoaded = false });
            world.ChangeWorld(Path.ChangeExtension(row.World, null), [source.Objects[0]]);
            var receivers = messages.Where(m => m.TargetType == MessageTarget.Name).Select(m => m.Target).Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(name => name,
                name => (RemainderReceiver)world[world.Create(ReceiverKeys(name))]!, StringComparer.OrdinalIgnoreCase);
            var actor = (RemainderReceiver)world[world.Create(ReceiverKeys("_contact_actor"))]!;
            var trigger = (RemainderTrigger)world[world.Create(placed.Keys, placed.Transform)]!;
            Require(trigger.IntersectNotify == (CollisionFlags)KeyFlags.Parse(row.IntersectionFlags, PhysicsKeyFlags.Collision),
                $"{row.World}/{row.Key}: изменена маска касания");
            foreach (var receiver in receivers.Values) { receiver.Messages.Clear(); }
            var touch = new ObjectMessage(PhysicsMessages.Intersection, actor.Index);
            if ((trigger.Flags & TriggerExtFlags.Waitspawn) != 0)
            {
                world.Send(trigger.Index, touch);
                Require(receivers.Values.All(r => r.Messages.Count == 0), $"{row.World}/{row.Key}: касание обошло WaitSpawn");
                world.Send(trigger.Index, new(GameMessages.WaitSpawn));
            }
            trigger.Messages.Clear();
            world.Send(trigger.Index, touch);
            Require(trigger.Messages.SequenceEqual(messages.Where(m => m.TargetType == MessageTarget.This).Select(m => m.Build(trigger.Index, actor.Index))),
                $"{row.World}/{row.Key}: неверные сообщения себе");
            Require(actor.Messages.All(m => m.Code != GameMessages.UseHint), $"{row.World}/{row.Key}: касание подменено USE");
            foreach (var (name, receiver) in receivers)
            {
                var expected = messages.Where(m => m.Target.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(m => m.Build(trigger.Index, actor.Index));
                Require(receiver.Messages.SequenceEqual(expected), $"{row.World}/{row.Key}/{name}: неверные сообщения касания");
            }
            census.CheckedContactTriggers++;
            Console.WriteLine($"  contact {row.World}#{row.Key}/{row.Name}: {messages.Length} сообщений, без предмета");
        }
        Require(census.CheckedContactTriggers == census.ImplicitUses.Count, "remainders: проверены не все контактные триггеры");
    }

    private static RegistryNode ReceiverKeys(string name)
    {
        var keys = new RegistryNode(name, "");
        keys.Add(new("CLASSNAME", "RemainderReceiver")); keys.Add(new("TARGETNAME", name));
        return keys;
    }

    private sealed class RemainderReceiver : ServerObject
    {
        public List<ObjectMessage> Messages { get; } = [];
        protected override int OnMessage(in ObjectMessage message) { Messages.Add(message); return 1; }
    }

    private sealed class RemainderTrigger : TriggerExtObject
    {
        public List<ObjectMessage> Messages { get; } = [];
        protected override int OnMessage(in ObjectMessage message)
        {
            if (message.Sender == Index) { Messages.Add(message); }
            return base.OnMessage(message);
        }
    }
}
