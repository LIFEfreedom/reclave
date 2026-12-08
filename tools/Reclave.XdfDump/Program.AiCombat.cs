using System.Numerics;
using System.Diagnostics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static void CheckAiCombat(string sbz1)
    {
        const int ticks = 400;
        var templates = TemplateLibrary.Load(sbz1);
        string[] maps = ["Celadia_Village_D", "Deserted_Temple", "Divided_City", "ancestors", "Ark_Moor_D"];
        foreach (var map in maps)
        {
            foreach (var count in new[] { 1, 2, 4 })
            {
                var first = Run(); var second = Run();
                Require(first.Snapshots.Count == ticks && second.Snapshots.Count == ticks, map + ": неполный повтор боя");
                for (var t = 0; t < ticks; t++)
                { Require(first.Snapshots[t].AsSpan().SequenceEqual(second.Snapshots[t]), $"combat/{map}/{count}/{t}: повтор различается"); }
                Require(first.Commands > 0 && first.CapturedSteps > 0 && first.ScriptSteps > 0, map + ": пустой сценарий");
                Console.WriteLine($"ai-check combat: {map}, {count} игроков, {ticks} × 2 побайтово; атаки={first.Commands}, изменения HP={first.HealthChanges}, AI-кадры игрока={first.CapturedSteps}, сценарные шаги={first.ScriptSteps}; npc={first.Actor}; такт ms p50/p95/max={first.P50:F3}/{first.P95:F3}/{first.Max:F3}; B/такт={first.Allocations:F0}; SHA256={AiSequenceHash(first.Snapshots)}");

                (List<byte[]> Snapshots, int Commands, int HealthChanges, int CapturedSteps, int ScriptSteps, string Actor, double P50, double P95, double Max, double Allocations) Run()
                {
                    var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
                    var world = new ServerWorld(classes, new ResourceManager(sbz1, templates), new ServerOptions { PauseUntilLoaded = false });
                    world.ChangeWorld(map);
                    world.Simulate();
                    if (map == "Ark_Moor_D")
                    {
                        var waiting = world.FindAll("AmsW1").OfType<CharacterObject>().Single();
                        Require(waiting.IsWaitingToSpawn, map + ": выбранный ресурсный боец должен ожидать появления");
                        world.Send(waiting.Index, new ObjectMessage(GameMessages.WaitSpawn));
                        world.Simulate();
                        Require(AiWorld.Valid(waiting), map + ": WaitSpawn не создал живого бойца");
                    }
                    var npc = world.Objects.OfType<CharacterObject>().FirstOrDefault(c => AiWorld.Valid(c) && c.Ai.CoreType == "CHARACTER"
                        && !c.Brain.ScriptBusy && c.Rpg.Inventories[0].Items.Any(i => AiWeaponRules.Class(i.AiType) is >= 2 and <= 6 or >= 13 and <= 38));
                    Require(npc is not null, map + ": нет обычного вооружённого NPC");
                    var fighter = npc!; var origin = world.WorldMatrix(fighter.Index).Translation;
                    var players = new List<CharacterObject>();
                    for (var p = 0; p < count; p++)
                    {
                        var slot = world.AddPlayer(p).Slot; CharacterObject? body = null;
                        for (var attempt = 0; attempt < 128 && body is null; attempt++)
                        {
                            var angle = (attempt % 16) * Math.Tau / 16;
                            var radius = 96 + (attempt / 16 + p) * 48;
                            var point = origin + new Vector3((float)Math.Cos(angle), (float)Math.Sin(angle), 0) * radius;
                            point = world.Navigation?.Queries.Snap(point, 10, 1) ?? point;
                            if (point == new Vector3(float.MaxValue)) { continue; }
                            var index = world.Create(GameObject.DefaultCharacter, Matrix4x4.CreateTranslation(point + Vector3.UnitZ), parameters: [slot]);
                            if (world[index] is CharacterObject c && AiWorld.Valid(c)) { body = c; }
                            else { world.Destroy(index); }
                        }
                        Require(body is not null, $"{map}/{p}: игрок не размещён");
                        world.SetPlayerObject(slot, body!.Index); players.Add(body);
                        world.Send(body.Index, new ObjectMessage(GameMessages.SetTeam, fighter.Team == 0 ? 1 : 0));
                    }
                    fighter.Brain.SetPersonality(AiPersonalityKind.Normal);
                    fighter.Brain.Wake();
                    // Явный приказ задаёт контекст, но RPG, геометрия и урон остаются ресурсными.
                    world.Send(fighter.Index, new ObjectMessage(GameMessages.AiImpulse, 72, players[0].Index, players[0].Index, Data: "$activator"));
                    var snapshots = new List<byte[]>(); var commands = 0; var changes = 0; var captured = 0; var scripted = 0;
                    var health = players.Select(c => c.State.Health).ToArray();
                    var durations = new List<double>(); long allocations = 0;
                    for (var t = 0; t < ticks; t++)
                    {
                        if (t == 100 && AiWorld.Valid(players[^1]))
                        {
                            world.Send(players[^1].Index, new ObjectMessage(GameMessages.AiControl, 1));
                            world.Send(players[^1].Index, new ObjectMessage(GameMessages.AiImpulse, 2));
                        }
                        if (t == 130 && AiWorld.Valid(players[^1]))
                        { world.Send(players[^1].Index, new ObjectMessage(GameMessages.AiImpulse, 20, Data: "0,1,0")); }
                        if (t == 150 && AiWorld.Valid(players[^1]))
                        { world.Send(players[^1].Index, new ObjectMessage(GameMessages.AiControl, 0)); }
                        if (t == 200 && AiWorld.Valid(fighter))
                        { world.Send(fighter.Index, new ObjectMessage(GameMessages.AiImpulse, 2)); }
                        if (t == 220 && AiWorld.Valid(fighter))
                        { world.Send(fighter.Index, new ObjectMessage(GameMessages.AiImpulse, 0)); }
                        foreach (var player in players.Where(AiWorld.Valid))
                        {
                            var input = ControlRecord.Buttons(ControlButtons.None); input.Time = ControlQueue.FrameMs;
                            world.PlayerOfObject(player.Index)!.Receive(input); world.PlayerOfObject(player.Index)!.Receive(input);
                        }
                        var capturedBefore = players[^1].Brain.Tick;
                        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread(); var started = Stopwatch.GetTimestamp();
                        world.Simulate();
                        if (t >= 40) { durations.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds); allocations += GC.GetAllocatedBytesForCurrentThread() - allocatedBefore; }
                        Require(world.WorldName == map, map + ": бой сменил мир");
                        if (AiWorld.Valid(fighter))
                        {
                            if ((fighter.State.Buttons & ControlButtons.Attack) != 0) { commands++; }
                            if (fighter.Brain.ScriptBusy) { scripted++; }
                        }
                        if (t is >= 100 and < 150 && AiWorld.Valid(players[^1]))
                        { Require(players[^1].Brain.Tick == capturedBefore + 1, map + ": игрок под AI обновился несколько раз"); captured++; }
                        for (var p = 0; p < players.Count; p++)
                        { if (health[p] != players[p].State.Health) { changes++; health[p] = players[p].State.Health; } }
                        snapshots.Add(AiSnapshot(world));
                    }
                    if (commands == 0)
                    { Console.WriteLine($"combat probe: {map}/{count}, npc={fighter.Name}, flags={fighter.Core.Flags}, weapon={fighter.Brain.Weapon?.Item.Name}/{fighter.Brain.Weapon?.Class}, usable={fighter.Brain.Weapon?.Usable}, target={fighter.Brain.Target}, wait={fighter.Rpg.Attribute("wait").Current}, scripted={scripted}, captured={captured}"); }
                    durations.Sort();
                    return (snapshots, commands, changes, captured, scripted, fighter.Name + "/" + fighter.Brain.Weapon?.Item.AiType,
                        durations[durations.Count / 2], durations[(int)(durations.Count * .95)], durations[^1], allocations / (double)durations.Count);
                }
            }
        }
    }
}
