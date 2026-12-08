using System.Globalization;
using Reclave.Diagnostics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Game.Server;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int ServerMeasure(string sbz1, string[] options)
    {
        string[] worlds = ["ancestors", "Ark_Moor_L", "Divided_City", "Csd01"];
        int ticks = 1200, warmup = 100;
        var bossFight = false;
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--boss": bossFight = true; break;
                case "--worlds" when i + 1 < options.Length: worlds = options[++i].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries); break;
                case "--ticks" when i + 1 < options.Length: ticks = int.Parse(options[++i], CultureInfo.InvariantCulture); break;
                case "--warmup" when i + 1 < options.Length: warmup = int.Parse(options[++i], CultureInfo.InvariantCulture); break;
                default: return Fail("Неизвестный параметр server-measure: " + options[i]);
            }
        }
        if (ticks <= 0 || warmup < 0 || worlds.Length == 0) { return Fail("Нужны миры, ticks > 0, warmup >= 0"); }
        var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
        foreach (var name in worlds)
        {
            var world = new ServerWorld(classes, new ResourceManager(sbz1), new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
            world.ChangeWorld(name);
            var player = world.AddPlayer(0);
            world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientConnected, 0));
            world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientEntered, 0));
            // Игрок не умирает во время длинного замера; NPC и их начальные WaitSpawn не меняются.
            world.Send(player.Object, new ObjectMessage(GameMessages.Immortal, 1));
            var controls = new ControlQueue(); var input = new ControlInput(controls);
            // ON_SPAWN должен исполниться до явной активации арены.
            if (bossFight) { world.Simulate(); }
            var stand = bossFight ? new BossMeasureStand(world) : null;
            var activeTicks = 0; var attackTicks = 0; var activeAttackTicks = 0;
            using var measured = new TickMeasure(name + (bossFight ? "/active-boss" : "/walking"), warmup: warmup);
            for (var tick = 0; tick < ticks + warmup; tick++)
            {
                var now = (tick + 1) * TickTime.Seconds;
                if (stand is null)
                {
                    Walk(input, tick, now); input.Update(now);
                    foreach (var record in controls.TakeUnsent()) { player.Receive(record); }
                }
                stand?.BeforeTick();
                measured.Simulate(world);
                if (tick >= warmup)
                {
                    if (stand?.Active == true) { activeTicks++; }
                    if (stand?.Attacking == true) { attackTicks++; }
                    if (stand?.Active == true && stand.Attacking) { activeAttackTicks++; }
                }
                Require(world.WorldName == name, name + ": неожиданный переход мира");
                controls.Acknowledge(player.LastControl, player.Queue.Remainder);
            }
            if (stand is not null)
            {
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"boss-measure: {name}; ticks {ticks}; active ticks {activeTicks} ({activeTicks * 100.0 / ticks:0.###}%); " +
                    $"attack ticks {attackTicks} ({attackTicks * 100.0 / ticks:0.###}%); active+attack ticks {activeAttackTicks} ({activeAttackTicks * 100.0 / ticks:0.###}%); combat verified {activeTicks >= ticks / 2.0 && activeAttackTicks > 0}"));
                stand.WriteDiagnostics(Console.Out);
                Require(activeTicks >= ticks / 2.0 && activeAttackTicks > 0, name + ": активный бой не подтверждён; пункт плана не выполнен");
            }
        }
        return 0;
    }
}
