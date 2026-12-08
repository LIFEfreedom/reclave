using System.Security.Cryptography;
using Reclave.Diagnostics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Server;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int ServerRepeat(string sbz1, int ticks, string? only, bool fight, string output)
    {
        var templates = TemplateLibrary.Load(sbz1);
        var files = new ResourceManager(sbz1, templates);
        var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
        var root = Path.Combine(sbz1, "Worlds");
        using var hashes = new StreamWriter(output);
        hashes.WriteLine("world,tick,sha256");
        int worlds = 0, snapshots = 0;
        foreach (var path in Directory.EnumerateFiles(root, "*.xw", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.ChangeExtension(Path.GetRelativePath(root, path), null);
            if (only is not null && !name.Replace('\\', '/').Equals(only, StringComparison.OrdinalIgnoreCase)) { continue; }
            var world = new ServerWorld(classes, files, new ServerOptions { PauseUntilLoaded = false, Seed = 0 });
            world.ChangeWorld(name);
            var player = world.AddPlayer(0);
            world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientConnected, 0));
            world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientEntered, 0));
            Record(); world.Simulate(); Record();
            var controls = new ControlQueue(); var input = new ControlInput(controls);
            var combat = fight ? new FightCheck(world, EmitRider(world)) : null;
            try
            {
                var total = Math.Max(ticks, combat?.RequiredTicks ?? 0);
                for (var tick = 0; tick < total; tick++)
                {
                    var now = (tick + 1) * TickTime.Seconds;
                    input.Paused = combat is not null && tick >= Math.Max(ticks, combat.Targets + 20);
                    Walk(input, tick, now); input.Update(now);
                    foreach (var record in controls.TakeUnsent()) { player.Receive(record); }
                    combat?.BeforeSimulate(); world.Simulate(); combat?.Step();
                    Require(world.WorldName == name, name + ": неожиданный переход мира");
                    controls.Acknowledge(player.LastControl, player.Queue.Remainder);
                    Record();
                }
                Require(combat?.Ranged.Failure is null, name + ": " + combat?.Ranged.Failure);
                if (combat is not null)
                { Require(combat.Ranged.Completed == combat.Ranged.Cases, name + ": " + combat.Ranged.Summary()); }
                worlds++;
                Console.WriteLine(Invariant($"{name}: server-only, {world.Tick + 1} снимков{(combat is null ? "" : "; " + combat.Ranged.Summary())}"));
            }
            finally { combat?.Ranged.Dispose(); }

            void Record()
            {
                hashes.WriteLine(Invariant($"{name.Replace('\\', '/')},{world.Tick},{Convert.ToHexStringLower(SHA256.HashData(ServerSnapshot.Capture(world)))}"));
                snapshots++;
            }
        }
        Require(worlds > 0, "Не найден ни один мир для серверного повтора");
        Console.WriteLine(Invariant($"server-only: {worlds} worlds, {snapshots} snapshots; no mirrors, no connections"));
        return 0;
    }
}
