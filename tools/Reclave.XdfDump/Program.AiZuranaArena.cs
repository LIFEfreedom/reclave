using System.Numerics;
using Reclave.Diagnostics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static void CheckZuranaArena(string sbz1, bool network = false, bool measure = false)
    {
        var first = Run(network); var second = Run(network);
        if (network) { CheckBossParity(first, Run(false), "Zurana arena"); }
        Require(first.Count == second.Count && first.Zip(second).All(p => p.First.AsSpan().SequenceEqual(p.Second)), "Zurana arena: повтор различается");
        Console.WriteLine($"ai-check zurana arena: исходные рычаг/интро → пар при наклоне головы/recoil → pickup Earthspirit → шесть выстрелов → Copying_ep → бой копии/комбо → смерть босса/Victory_ep → перезапуск; SHA-256 {first.Count} тактов ×2 совпадает; контакты/размещение игрока заданы явно, полное прохождение не проверено");
        List<byte[]> Run(bool withNetwork)
        {
            var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
            var world = new ServerWorld(classes, new ResourceManager(sbz1), new ServerOptions { PauseUntilLoaded = false, Seed = 1, GameClass = "GameCampaign" });
            using var measured = new TickMeasure("ZuranaArena/resource-route", measure);
            using var mirrors = withNetwork ? new BossMirrors(world, sbz1) : null;
            var snapshots = new List<byte[]>();
            world.ChangeWorld("Underworld_II");
            var game = (GameObject)world[ServerWorld.GameObjectIndex]!;
            var boss = (CharacterObject)world.FindRandom("Zurana")!;
            var staff = world.Objects.OfType<ItemObject>().Single(o => o.Item?.Name == "weapon_staff_earthspirit");
            var player = world.AddPlayer(0);
            world.Send(game.Index, new ObjectMessage(ObjectMessages.ClientConnected, player.Client));
            world.Send(game.Index, new ObjectMessage(ObjectMessages.ClientEntered, player.Client));
            var source = (CharacterObject)world[player.Object]!;
            var idle = ControlRecord.Buttons(ControlButtons.None); idle.Time = 1; player.Receive(idle);
            world.Send(source.Index, new ObjectMessage(GameMessages.Immortal, 1));
            world.Send(source.Index, new ObjectMessage(GameMessages.Ghost, 1));
            Place(source, new Vector3(0, -640, -208));
            world.Send(source.Index, new ObjectMessage(GameMessages.Ghost, 0));
            for (var i = 0; i < 30; i++) { Input(ControlButtons.None); }
            var lever = world.Objects.OfType<TriggerExtObject>().Single(o => Vector3.DistanceSquared(world.WorldMatrix(o.Index).Translation, new Vector3(0, -640, -208)) < 1);
            Use(lever);
            Require(lever.IsDestroyed, "Zurana arena: исходный рычаг не использован через Attack2/use_generic");
            for (var i = 0; i < 400; i++) { Step(); }
            Require(!boss.IsWaitingToSpawn && boss.Brain.ZuranaMode == 1, "Zurana arena: исходная интродукция не достигла DUCK_N_GRAB");
            var steamLever = (TriggerExtObject)world.FindRandom("trig_2")!;
            Use(steamLever);
            Require(boss.Brain.ZuranaSteamTime >= 0, "Zurana arena: исходный рычаг не запустил STEAM");
            Require(world.FindRandom("block_exit") is not null, "Zurana arena: пар попал до наклона головы");
            var muzzle = world.FindRandom("Muzzle")!; var naturalSteam = false;
            // Игрок ждёт наклона и снова применяет исходный рычаг. Muzzle движется только своим RES29.
            for (var i = 0; i < 1000 && world.FindRandom("block_exit") is not null; i++)
            {
                if (boss.Brain.ZuranaSteamTime > 50
                    && Vector3.DistanceSquared(boss.Brain.ZuranaHead, world.WorldMatrix(muzzle.Index).Translation) < 85 * 85)
                {
                    Use(steamLever);
                    naturalSteam |= boss.Brain.ZuranaSteamTime == 1
                        && Vector3.DistanceSquared(boss.Brain.ZuranaHead, world.WorldMatrix(muzzle.Index).Translation) < 105 * 105;
                }
                Step();
            }
            Require(naturalSteam && boss.Brain.ZuranaStage == 0 && boss.IsImmune,
                "Zurana arena: исходный пар не попал или изменил стадию/иммунитет");
            Require(world.FindRandom("block_exit") is null, "Zurana arena: рычаг пара не запустил recoil");
            // block_exit удаляется в начале ZRecoil_ep; его реплики/приказы продолжаются до 11 секунд.
            for (var i = 0; i < 221; i++) { Step(); }
            var skeletonTrigger = world.Objects.OfType<TriggerExtObject>().Single(o => Vector3.DistanceSquared(world.WorldMatrix(o.Index).Translation, new Vector3(0, -752, 148)) < 1);
            world.Send(skeletonTrigger.Index, new ObjectMessage(GameMessages.TriggerTouch, source.Index));
            var skeleton = (CharacterObject)world.FindRandom("skel")!;
            Require(!skeleton.IsWaitingToSpawn, "Zurana arena: исходный триггер не выпустил скелета");
            // Явная смерть изолирует ON_DIE и путь предмета от боя со скелетом.
            world.Send(skeleton.Index, new ObjectMessage(GameMessages.Telefrag));
            var staffStart = world.WorldMatrix(staff.Index).Translation;
            for (var i = 0; i < 110; i++) { Step(); }
            Require(world.WorldMatrix(staff.Index).Translation.Z < staffStart.Z - 100, "Zurana arena: bring_down не опустил исходный посох");
            Place(source, world.WorldMatrix(staff.Index).Translation - new Vector3(0, 0, 35)); Step();
            Require(source.Rpg.FindItem(0x16)?.Name == "weapon_staff_earthspirit", "Zurana arena: исходный pickup не передал Earthspirit");
            Require(((TriggerExtObject)world.FindRandom("GoingIn")!).Flags.HasFlag(TriggerExtFlags.Waitspawn) == false, "Zurana arena: MSG_ONPICKUP не открыл GoingIn");
            world.Send(world.FindRandom("GoingIn")!.Index, new ObjectMessage(GameMessages.TriggerTouch, source.Index));
            for (var i = 0; i < 5; i++) { Step(); }
            world.Send(world.FindRandom("Zur_Rise_trig")!.Index, new ObjectMessage(GameMessages.TriggerTouch, source.Index));
            for (var i = 0; i < 100; i++) { Step(); }
            world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 2));
            var equip = ControlRecord.Command(ControlCommands.Weapon, [0x16]); player.Receive(equip);
            for (var i = 0; i < 30; i++) { Input(ControlButtons.None); }
            for (var shot = 0; shot < 12 && boss.Brain.ZuranaStage < 6; shot++)
            {
                var target = world.WorldMatrix(boss.Index).Translation - new Vector3(0, 0, 32);
                Place(source, world.WorldMatrix(boss.Index).Translation + new Vector3(200, 0, 0));
                Aim(source, target); Input(ControlButtons.Attack); Input(ControlButtons.Attack);
                for (var i = 0; i < 30; i++) { Input(ControlButtons.None); }
            }
            Require(boss.Brain.ZuranaStage == 6, "Zurana arena: настоящие выстрелы Earthspirit не достигли шести стадий");
            for (var i = 0; i < 300 && player.Object == source.Index; i++) { Step(); }
            Require(player.Object != source.Index, "Zurana arena: исходные выстрелы не сохранили активатора Copying_ep");
            var body = (CharacterObject)world[player.Object]!;
            Require(body.State.Health == 3000 && !body.IsImmune, "Zurana arena: вселение изменило здоровье/иммунитет копии");
            for (var i = 0; i < 40; i++) { Step(); }
            Require(boss.Brain.ZuranaMode == 3 && boss.Brain.ZuranaCopyTarget == world.Reference(body.Index), "Zurana arena: FIGHTCOPY не выбрал тело игрока");
            world.Send(body.Index, new ObjectMessage(GameMessages.Ghost, 1));
            var neutral = ControlRecord.Buttons(ControlButtons.None); neutral.Time = 1; player.Receive(neutral);
            Require(game.LevelResult is null, "Zurana arena: замена живой цели ошибочно завершила уровень");
            var bossHealth = boss.State.Health; var bodyHealth = body.State.Health;
            var comboSeen = false;
            // Ближний бой изолирован явным размещением; оба участника используют штатные RPG-атаки.
            for (var tick = 0; tick < 3000 && !boss.IsDead && !body.IsDead; tick++)
            {
                var bossAt = world.WorldMatrix(boss.Index).Translation;
                Place(body, bossAt + new Vector3(0, -100, 0), checkedPlacement: false);
                Aim(body, bossAt + new Vector3(0, 0, 300));
                Input(tick % 4 < 2 ? ControlButtons.Attack : ControlButtons.None);
                comboSeen |= body.Core.Anim2 == 77;
            }
            Require(comboSeen && boss.State.Health < bossHealth && body.State.Health < bodyHealth && !body.IsDead && boss.IsDead,
                "Zurana arena: бой штатными ударами и комбо не завершился победой живой копии");
            Require(game.LevelResult is null, "Zurana arena: бой живой копии завершил уровень");
            for (var i = 0; i < 50; i++) { Step(); }
            Require(game.LevelResult == 1, "Zurana arena: исходный Victory_ep не дал победу");

            world.ChangeWorld("Underworld_II");
            Require(game.LevelResult is null && game.Records[player.Client].PreviousHost == ObjectReference.None,
                "Zurana arena: перезапуск сохранил результат или предыдущее тело");
            var restartedBoss = (CharacterObject)world.FindRandom("Zurana")!;
            Require(restartedBoss.IsWaitingToSpawn && restartedBoss.Brain.ZuranaStage == 0
                && ((CharacterObject)world.FindRandom("Zurana_Copy")!).IsWaitingToSpawn,
                "Zurana arena: перезапуск сохранил состояния босса/копии");
            world.Send(game.Index, new ObjectMessage(ObjectMessages.ClientEntered, player.Client)); Step();
            Require(world[player.Object] is CharacterObject restarted && restarted.TemplateName.Equals(GameObject.DefaultCharacter, StringComparison.OrdinalIgnoreCase),
                "Zurana arena: после перезапуска игрок остался копией");

            mirrors?.Complete();
            return snapshots;
            void Step() { mirrors?.BeforeTick(); measured.Simulate(world); mirrors?.AfterTick(); snapshots.Add(System.Security.Cryptography.SHA256.HashData(AiSnapshot(world))); }
            void Input(ControlButtons buttons)
            {
                var record = ControlRecord.Buttons(buttons); record.Time = ControlQueue.FrameMs; player.Receive(record); Step();
            }
            void Place(CharacterObject actor, Vector3 position, bool checkedPlacement = true)
            {
                var at = world.WorldMatrix(actor.Index); at.Translation = position;
                if (checkedPlacement) { Require(world.Physics.PlaceInWorld(actor.Index, at), "Zurana arena: явное размещение отклонено"); }
                else { world.Physics.Place(actor.Index, at); }
                world.Physics.SetVelocity(actor.Index, Vector3.Zero);
            }
            void Aim(CharacterObject actor, Vector3 target)
            {
                var delta = target - (world.WorldMatrix(actor.Index).Translation + actor.State.CameraStandHead);
                var look = new Vector3(0, EngineAngles.Turns(new Vector2(delta.X, delta.Y).Length(), delta.Z), 1 - EngineAngles.Turns(delta.X, delta.Y));
                var turn = look - actor.Motion.Look;
                player.Receive(ControlRecord.Look(0, unchecked((short)(int)(turn.Y * 65536)), unchecked((short)(int)(turn.Z * 65536))));
            }
            void Use(TriggerExtObject trigger)
            {
                Input(ControlButtons.None);
                // Контакт явный; применение предмета и последующая цепочка сообщений — исходные.
                world.Send(trigger.Index, new ObjectMessage(GameMessages.TriggerTouch, source.Index));
                Input(ControlButtons.Attack2);
                Input(ControlButtons.None);
            }
        }
    }
}
