using System.Numerics;
using Reclave.Diagnostics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;

namespace Reclave.XdfDump;

internal static partial class Program
{
    // Ресурсный серверный маршрут; входы триггеров и Special-урон подаются явно.
    private static void CheckDragonScripts(string sbz1, bool network = false, bool measure = false)
    {
        var templates = TemplateLibrary.Load(sbz1);
        CheckDragonEntrance(sbz1, templates, network, measure);
        var first = Run(network); var second = Run(network);
        if (network) { CheckBossParity(first.Snapshots, Run(false).Snapshots, "Dragon"); }
        Require(first.Snapshots.Count == second.Snapshots.Count, "Dragon: разная длина повтора");
        for (var i = 0; i < first.Snapshots.Count; i++)
        { Require(first.Snapshots[i].AsSpan().SequenceEqual(second.Snapshots[i]), $"Dragon/{i}: повтор различается"); }
        Console.WriteLine($"ai-check dragon: The_Guardian, 16 путей, DIE_POS/dra_cut → 0x128;1 через {first.VictoryDelay} тактов; SHA-256 {first.Snapshots.Count} тактов × 2 совпадает");

        (List<byte[]> Snapshots, int VictoryDelay) Run(bool withNetwork)
        {
            var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
            var world = new ServerWorld(classes, new ResourceManager(sbz1, templates), new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
            using var measured = new TickMeasure("Dragon/fight-finale", measure);
            using var mirrors = withNetwork ? new BossMirrors(world, sbz1) : null;
            world.ChangeWorld("The_Guardian"); mirrors?.BeforeTick(); measured.Simulate(world); mirrors?.AfterTick();
            var dragon = world.Objects.OfType<CharacterObject>().Single(c => c.Ai.CoreType == "DRAGON");
            var game = (GameObject)world[ServerWorld.GameObjectIndex]!;
            Require(dragon.Brain.ScriptBusy && dragon.Brain.Behaviour == AiBehaviourKind.Dragon, "Dragon: нет исходной стартовой паузы");
            Require(dragon.Rpg.Attribute("health").Current == 1250 && dragon.Ai.Immortal == 99, "Dragon: исходные HP/immortal изменились");
            Require(dragon.Brain.Weapon?.Class == 18 && dragon.Brain.Weapons.Any(w => w.Class == 19), "Dragon: отсутствует ресурсное оружие");
            var snapshots = new List<byte[]>();
            var start = world.WorldMatrix(dragon.Index).Translation;
            Step(); Require(Vector3.Distance(start, world.WorldMatrix(dragon.Index).Translation) < .1f, "Dragon: движение во время стартовой паузы");
            world.Send(dragon.Index, new ObjectMessage(GameMessages.AiImpulse, 0));
            string[] paths = ["sur_ep", .. Enumerable.Range(1, 11).Select(n => "run" + n), .. Enumerable.Range(1, 4).Select(n => "safe" + n)];
            foreach (var name in paths)
            {
                var path = world.FindAll(name).OfType<EnginePathObject>().Single();
                Command("PATHS;" + name); Command("RUNDONE"); Step();
                Require(dragon.Brain.DragonPath == world.Reference(path.Index) && dragon.Brain.DragonFireBlocked, name + ": путь не выбран с запретом огня");
                var moved = false; var fire = false; var immune = false; var before = world.WorldMatrix(dragon.Index).Translation;
                var completed = false; var previousTime = path.PathTime;
                for (var i = 0; i < 1200 && !completed; i++)
                {
                    Step(); moved |= Vector3.DistanceSquared(before, world.WorldMatrix(dragon.Index).Translation) > 1;
                    fire |= !dragon.Brain.DragonFireBlocked; immune |= dragon.IsImmune;
                    // RUNDONE пути перед NPC может выбрать следующий путь в том же такте.
                    completed = !dragon.Brain.DragonFlying || dragon.Brain.DragonPath != world.Reference(path.Index)
                        || path.PathTime < previousTime - .001f;
                    previousTime = path.PathTime;
                }
                Require(completed && moved && fire, $"{name}: отсутствует движение/FIREATWILL/RUNDONE; flying={dragon.Brain.DragonFlying}, moved={moved}, fire={fire}, path={dragon.Brain.DragonPath.Index}, time={path.PathTime}");
                if (name == "sur_ep") { Require(immune && !dragon.IsImmune, "sur_ep: окно IMMORTAL не завершилось"); }
                // Выбранный список очищается, чтобы следующий путь не начал выбор до явного входа.
                Command("PATHS"); Command("RUNDONE");
                foreach (var stopped in world.Objects.OfType<EnginePathObject>().Where(p => paths.Contains(p.Name, StringComparer.OrdinalIgnoreCase)))
                { world.Send(stopped.Index, new ObjectMessage(ObjectMessages.Impulse, 0)); }
                Require(game.LevelResult is null, name + ": преждевременная победа");
            }
            world.Send(dragon.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(ushort.MaxValue, DamageType.Special)));
            Require(dragon.Rpg.Attribute("health").Current == 99 && !dragon.IsDead, "Dragon: Special не довёл живое тело до99");
            var deathTick = world.Tick; Step();
            Require(dragon.Brain.DragonDying && world.FindAll("DIE_POS").OfType<EnginePathObject>().Single().IsRunning, "Dragon: DIE_POS не запущен");
            Require(world.FindAll("dra_cut").OfType<AttachObject>().Single().IsRunning, "Dragon: DIE_POS не запустил dra_cut");
            for (var i = 0; i < 320 && game.LevelResult is null; i++) { Step(); }
            Require(game.LevelResult == 1 && !dragon.IsDead, "Dragon: dra_cut не завершился победой живого сценарного тела");
            var delay = game.LevelResultTick - deathTick;
            Require(delay is >= 280 and <= 281, $"Dragon: победа пришла через {delay}, ожидается14с");
            var resultTick = game.LevelResultTick; Step(); Require(game.LevelResultTick == resultTick, "Dragon: повторный результат");
            mirrors?.Complete();
            return (snapshots, delay);

            void Step() { mirrors?.BeforeTick(); measured.Simulate(world); mirrors?.AfterTick(); snapshots.Add(System.Security.Cryptography.SHA256.HashData(AiSnapshot(world))); Require(world.WorldName == "The_Guardian", "Dragon: неожиданный переход кампании"); }
            void Command(string command) => Require(world.Send(dragon.Index, new ObjectMessage(GameMessages.AiImpulse, 120, Data: command)) == 1, "Dragon: команда отвергнута " + command);
        }
    }

    // Исходный старт и обычный ввод: контакты, вступление и PATHS не подаются вручную.
    private static void CheckDragonEntrance(string sbz1, TemplateLibrary templates, bool network, bool measure = false)
    {
        var first = Run(network); var second = Run(network);
        if (network) { CheckBossParity(first, Run(false), "Dragon/start"); }
        Require(first.Count == second.Count, "Dragon/start: разная длина повтора");
        for (var i = 0; i < first.Count; i++)
        { Require(first[i].AsSpan().SequenceEqual(second[i]), $"Dragon/start/{i}: повтор различается"); }
        Console.WriteLine($"ai-check dragon entrance: исходный старт → движение по дорожке → вступление 8с → sur_ep; SHA-256 {first.Count} тактов × 2 совпадает");

        List<byte[]> Run(bool withNetwork)
        {
            var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
            var world = new ServerWorld(classes, new ResourceManager(sbz1, templates), new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
            using var measured = new TickMeasure("Dragon/entrance", measure);
            using var mirrors = withNetwork ? new BossMirrors(world, sbz1) : null;
            world.ChangeWorld("The_Guardian");
            var game = (GameObject)world[ServerWorld.GameObjectIndex]!;
            var player = world.AddPlayer(0);
            world.Send(game.Index, new ObjectMessage(ObjectMessages.ClientConnected, player.Client));
            game.Records[player.Client].Character = "Player_Assassin";
            world.Send(game.Index, new ObjectMessage(ObjectMessages.ClientEntered, player.Client));
            Require(Vector3.Distance(world.WorldMatrix(player.Object).Translation, new(64, -576, 445)) < .01f, "Dragon/start: изменена исходная точка игрока");
            var dragon = world.Objects.OfType<CharacterObject>().Single(c => c.Ai.CoreType == "DRAGON");
            var origin = world.WorldMatrix(dragon.Index).Translation;
            var entry = world.Objects.OfType<TriggerExtObject>().Single(t => Vector3.DistanceSquared(world.WorldMatrix(t.Index).Translation, new(48, -272, 492)) < 1);
            var idle = ControlRecord.Buttons(ControlButtons.None); idle.Time = 1; player.Receive(idle);
            var snapshots = new List<byte[]>();
            for (var i = 0; i < 30; i++) { Input(Vector3.Zero); }
            var character = (CharacterObject)world[player.Object]!;
            // Начальная камера завершается штатно; во время неё ввод ходьбы не действует.
            for (var i = 0; i < 600 && (character.CutsceneStartTick >= 0
                || (character.Core.Flags & Reclave.Game.Characters.CharacterFlags.CutsceneCamera) != 0); i++)
            { Input(Vector3.Zero); }
            Require(character.CutsceneStartTick < 0
                && (character.Core.Flags & Reclave.Game.Characters.CharacterFlags.CutsceneCamera) == 0,
                "Dragon/start: начальная камера не завершилась");
            Require(dragon.Brain.ScriptBusy && !entry.IsDestroyed, "Dragon/start: полёт начался до входа");
            for (var i = 0; i < 90; i++) { Input(Vector3.UnitX); }
            Require(entry.IsDestroyed && !dragon.Brain.ScriptBusy, "Dragon/start: ходьба не доставила исходные контакты");
            for (var i = 0; i < 180; i++) { Input(Vector3.Zero); }
            Require(!AiWorld.Of(world).ScriptOnly && dragon.Brain.DragonFlying
                && Vector3.DistanceSquared(origin, world.WorldMatrix(dragon.Index).Translation) > 100,
                "Dragon/start: после вступления дракон не начал исходный пролёт");
            mirrors?.Complete();
            return snapshots;

            void Input(Vector3 move)
            {
                var record = ControlRecord.Move(move); record.Time = ControlQueue.FrameMs; player.Receive(record);
                mirrors?.BeforeTick(); measured.Simulate(world); mirrors?.AfterTick(); snapshots.Add(System.Security.Cryptography.SHA256.HashData(AiSnapshot(world)));
            }
        }
    }
}
