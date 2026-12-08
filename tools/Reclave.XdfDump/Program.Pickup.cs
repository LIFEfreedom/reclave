using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;

namespace Reclave.XdfDump;

internal static partial class Program
{
    /// <summary>Реальные предметы уровня и персонаж; подбор только через движение и уведомления физики.</summary>
    private static int PickupCheck(string sbz1, string[] options)
    {
        string? only;
        switch (options)
        {
            case []: only = null; break;
            case ["--world", var name]: only = name.Replace('\\', '/'); break;
            default: return Fail(Usage);
        }

        var templates = TemplateLibrary.Load(sbz1);
        var classes = new ServerClassRegistry();
        GameServerClasses.Register(classes);
        var root = Path.Combine(sbz1, "Worlds");
        var origin = new Vector3(100000, 100000, 100000);
        int worlds = 0, coins = 0, potions = 0, used = 0;
        foreach (var path in Directory.EnumerateFiles(root, "*.xw", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.ChangeExtension(Path.GetRelativePath(root, path), null);
            if (only is not null && !name.Replace('\\', '/').Equals(only, StringComparison.OrdinalIgnoreCase)) continue;
            var world = new ServerWorld(classes, new ResourceManager(sbz1, templates),
                new ServerOptions { PauseUntilLoaded = false });
            world.ChangeWorld(name);
            var items = world.Objects.OfType<ItemObject>().Where(item => item.Item is RpgCoin or RpgPotion).ToArray();
            // Убираем сценарии и геометрию из маршрута; примитивы, маски и RPG предметов не подменяем.
            foreach (var obj in world.Objects)
                if (obj is not ItemObject) obj.Core.Flags |= ObjectFlags.NoRefresh;
            var player = world.AddPlayer(0);
            if (world[world.Create(GameObject.DefaultCharacter, Matrix4x4.CreateTranslation(origin),
                parameters: [player.Slot])] is not CharacterObject actor)
            {
                return Fail(name + ": не создан реальный персонаж игрока");
            }

            world.SetPlayerObject(player.Slot, actor.Index);
            ushort nextRecord = 0;
            int levelCoins = 0, levelPotions = 0;
            foreach (var item in items)
            {
                var rpg = item.Item!;
                foreach (var carried in actor.Rpg.Inventories.SelectMany(inventory => inventory.Items).ToArray())
                    actor.Rpg.RemoveItem(carried);
                actor.Rpg.Attribute("wait").Current = 0;
                actor.Rpg.Attribute("health").Current = Math.Max(1, actor.Rpg.Attribute("maxhealth").Current / 2);
                actor.State.Health = checked((short)actor.Rpg.Attribute("health").Current);
                var beforeHealth = actor.State.Health;
                var beforeCoins = actor.Coins;
                world.Physics.PlaceAt(item.Index, origin + new Vector3(0, 0, 16));
                var goal = world.WorldMatrix(item.Index).Translation - new Vector3(0, 0, 16);
                world.Physics.PlaceAt(actor.Index, goal - new Vector3(40, 0, 0));
                var info = CollisionInfo.Create();
                if (!world.Physics.MovePosition(-1, actor.Index, actor.Core.LocalMatrix,
                    Matrix4x4.CreateTranslation(goal), true, ref info))
                    return Fail(Invariant($"{name}: {item.Index}/{rpg.Name} блокирует проход, obstacle={info.Object}; item={item.Core.Physics}; actor={actor.Core.Physics}"));
                world.DeliverPosted();
                if (world[item.Index] is not null)
                {
                    var idle = ControlRecord.Buttons(ControlButtons.None);
                    idle.Time = 1;
                    idle.Number = ++nextRecord;
                    player.Receive(idle);
                    world.Simulate();
                }
                if (world[item.Index] is not null)
                    return Fail(Invariant($"{name}: {item.Index}/{rpg.Name} не подобран физическим касанием; parent={item.Core.Parent}, at={world.WorldMatrix(item.Index).Translation}, item={item.Core.Physics}, notify={item.IntersectNotify}, flags={rpg.Flags}, coins={beforeCoins}->{actor.Coins}"));
                world.DeliverPosted();
                if (rpg is RpgCoin coin)
                {
                    if (actor.Coins != beforeCoins + coin.Coins)
                        return Fail(name + ": неверное или повторное начисление " + rpg.Name);
                    levelCoins++;
                }
                else
                {
                    if (!rpg.Flags.HasFlag(RpgItemFlags.AutoActivate))
                    {
                        if (actor.Rpg.FindItem(rpg.ItemType) is null)
                            return Fail(name + ": зелье не принято: " + rpg.Name);
                        var activate = new ControlRecord(ControlType.ActivateItem, "0x106"u8)
                        {
                            Time = 1,
                            Number = ++nextRecord,
                        };
                        player.Receive(activate);
                        for (var tick = 0; tick < 80 && actor.State.Health <= beforeHealth; tick++)
                        {
                            var idle = ControlRecord.Buttons(ControlButtons.None);
                            idle.Time = ControlQueue.FrameMs;
                            idle.Number = ++nextRecord;
                            player.Receive(idle);
                            world.Simulate();
                        }

                        if (actor.Rpg.FindItem(rpg.ItemType) is not null)
                            return Fail(name + ": зелье не израсходовано: " + rpg.Name);
                        used++;
                    }

                    if (actor.State.Health <= beforeHealth)
                        return Fail(name + ": зелье не восстановило здоровье: " + rpg.Name);
                    levelPotions++;
                }
            }

            worlds++;
            coins += levelCoins;
            potions += levelPotions;
            if (items.Length > 0) Console.WriteLine(Invariant($"{name}: монеты {levelCoins}, зелья {levelPotions}"));
        }

        Console.WriteLine(Invariant($"pickup: миры {worlds}, монеты {coins}, зелья {potions}, применение через F {used}"));
        return worlds > 0 && coins > 0 && potions > 0 ? 0 : Fail("Недостаточно проверенных предметов");
    }
}
