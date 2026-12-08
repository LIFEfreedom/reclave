using System.Diagnostics;
using Reclave.Diagnostics;
using System.Numerics;
using Reclave.Formats.Registry;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static void CheckAiMotion(string sbz1)
    {
        string[] maps = ["Celadia_Village_D", "Deserted_Temple", "Divided_City", "ancestors"];
        var templates = Reclave.Formats.Registry.TemplateLibrary.Load(sbz1);
        const int ticks = 800;
        foreach (var map in maps)
        {
            foreach (var massSearch in new[] { false, true })
            {
                foreach (var players in new[] { 1, 2, 4 })
                {
                    var first = Run(); var second = Run();
                    for (var tick = 0; tick < first.Snapshots.Count; tick++)
                    {
                        Require(first.Snapshots[tick].AsSpan().SequenceEqual(second.Snapshots[tick]), $"{map}/{players}/{tick + 1}: повтор симуляции различается");
                    }
                    Require(first.Active > 0 && first.Frames > 0, $"{map}/{players}: пустой сценарий ИИ");
                    if (players == 1) { Require(first.Moved > 0, $"{map}: ни один NPC не прошёл 16 единиц"); }
                    var samples = first.Times.Order().ToArray();
                    Console.WriteLine(Invariant($"ai-check motion: {map}, {(massSearch ? "mass-search" : "ordinary")}, {players} игрока, {ticks} тактов × 2 побайтово; {first.Active} ядер, {first.Moved} движутся, {first.Frames} кадров; p50/p95/max {samples[ticks / 2 - 1]:F3}/{samples[ticks * 95 / 100 - 1]:F3}/{samples[^1]:F3} ms, {first.Allocations / ticks} B/такт, стоимость {first.Cost}, раскрытия {first.Expansions}; SHA256={AiSequenceHash(first.Snapshots)}"));

                    (List<byte[]> Snapshots, int Active, int Moved, int Frames, double[] Times, long Allocations, int Cost, long Expansions) Run()
                    {
                        var registry = new ServerClassRegistry(); GameServerClasses.Register(registry);
                        var files = new ResourceManager(sbz1, templates);
                        var world = new ServerWorld(registry, files, new ServerOptions { PauseUntilLoaded = false });
                        world.ChangeWorld(map);
                        var initial = world.Objects.OfType<CharacterObject>().Where(AiWorld.Valid).ToArray();
                        Require(initial.Length > 0, map + ": нет живых NPC");
                        var anchor = world.Objects.FirstOrDefault(o => o.ClassName.Equals("info_player_start", StringComparison.OrdinalIgnoreCase));
                        var origin = anchor is null ? world.WorldMatrix(initial[0].Index).Translation : world.WorldMatrix(anchor.Index).Translation;
                        for (var p = 0; p < players; p++)
                        {
                            var player = world.AddPlayer(p);
                            var body = 0;
                            for (var attempt = 0; attempt < 81 && body == 0; attempt++)
                            {
                                var offset = new Vector3((attempt % 9 - 4) * 64, (attempt / 9 - 4) * 64, 0);
                                var point = world.Navigation?.Queries.Snap(origin + offset, 10, 1) ?? origin + offset;
                                if (point == new Vector3(float.MaxValue)) { continue; }
                                var candidate = world.Create(GameObject.DefaultCharacter, Matrix4x4.CreateTranslation(point + Vector3.UnitZ), parameters: [player.Slot]);
                                if (world[candidate] is CharacterObject c && AiWorld.Valid(c)) { body = candidate; }
                                else { world.Destroy(candidate); }
                            }
                            Require(body != 0, $"{map}/{p}: не удалось разместить игрока");
                            world.SetPlayerObject(player.Slot, body);
                            world.Send(body, new ObjectMessage(Reclave.Game.GameMessages.SetTeam, -2));
                        }
                        foreach (var npc in initial) { npc.Brain.Wake(); }
                        if (massSearch)
                        {
                            var goal = new RegistryNode("ai-benchmark-goal", "");
                            goal.SetValue("CLASSNAME", "light"); goal.SetValue("TARGETNAME", "ai-benchmark-goal");
                            world.Create(goal, world.WorldMatrix(world.PlayerObjects.First(index => index > 0)));
                            foreach (var npc in initial.Where(c => c.Brain.SupportsGroundBehaviour))
                            { npc.Brain.SetBehaviour(AiBehaviourKind.Explore, "ai-benchmark-goal"); }
                        }
                        var starts = initial.ToDictionary(c => world.Reference(c.Index), c => world.WorldMatrix(c.Index).Translation);
                        var moved = new HashSet<ObjectReference>();
                        var snapshots = new List<byte[]>(); var frames = 0; var maxCost = 0;
                        var times = new double[ticks]; long allocations = 0;
                        for (var t = 0; t < ticks; t++)
                        {
                            var allocated = GC.GetAllocatedBytesForCurrentThread();
                            var started = Stopwatch.GetTimestamp(); world.Simulate();
                            times[t] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                            allocations += GC.GetAllocatedBytesForCurrentThread() - allocated;
                            Require(world.WorldName == map, map + ": сценарий сменил уровень");
                            frames += initial.Count(c => AiWorld.Valid(c) && c.Brain.Active);
                            maxCost = Math.Max(maxCost, AiWorld.Of(world).PreviousCost);
                            snapshots.Add(AiSnapshot(world));
                            foreach (var pair in starts)
                            {
                                if (world.Resolve(pair.Key) is var index and >= 0
                                    && Vector2.DistanceSquared(new(pair.Value.X, pair.Value.Y),
                                        new(world.WorldMatrix(index).M41, world.WorldMatrix(index).M42)) > 256)
                                { moved.Add(pair.Key); }
                            }
                            Require(AiWorld.Of(world).Players.Count() == players, $"{map}/{players}: не все игроки живы и размещены");
                        }
                        if (moved.Count == 0 && players == 1)
                        {
                            foreach (var c in initial)
                            { Console.WriteLine($"{map}: {c.Name} {c.Brain.Behaviour}, active={c.Brain.Activation}, lod={c.Brain.Lod}, target={c.Brain.Target}, goal={c.Brain.Goal}, path={c.Brain.PathState}, move={c.State.Move}, position={world.WorldMatrix(c.Index).Translation}"); }
                        }
                        return (snapshots, initial.Count(c => c.Brain.Tick > 0), moved.Count, frames, times, allocations, maxCost, world.Navigation?.GridExpansions ?? 0);
                    }
                }
            }
        }
    }
    private static byte[] AiSnapshot(ServerWorld world) => ServerSnapshot.Capture(world);

    private static string AiSequenceHash(IEnumerable<byte[]> snapshots)
    {
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (var snapshot in snapshots) { hash.AppendData(System.Security.Cryptography.SHA256.HashData(snapshot)); }
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
