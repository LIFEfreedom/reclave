using System.Diagnostics;
using Reclave.Diagnostics;
using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Protocol;
using Reclave.Transport;

namespace Reclave.XdfDump;

/// <summary>
/// The runtime chain on the original's data (docs/architecture.md §Как проверяем архитектуру, 6):
/// every world goes up on a server, clients join through the in-memory queue, and after every
/// update each client's copies must equal the server's objects as that client gets them, and it must
/// hear the server's sounds and loop the objects' sound slots. The host's probe plays player 0 and
/// walks through whatever listens for characters. Over a spoiled link, or playing their own
/// characters with the updates held back, the clients lag: they are checked every few ticks, once
/// they caught up. With several clients every player gets a character at the start or next to it
/// (#7), and the check counts where they stood.
/// </summary>
internal static partial class Program
{
    // A lagging client's host runs at 60 frames a second, the server ticks every third.
    private const double HostFrame = 1 / 60.0;

    // Ticks between the checks of a lagging client.
    private const int CheckEvery = 10;

    // A miss this close to another player's character is one of their touching: the third kind of
    // miss, an object the prediction sees on the mirror's tick; it is counted apart. Two boxes, and
    // the way a running character covers while the prediction lags a few ticks behind it.
    private const float Touching = 128;

    // Замер шага 2: не более двух промахов этого рода на клиента за мир в сценариях 100 тактов.
    private const int ImpactMissBudget = 2;

    // A link across a city: 0.08 s each way and up to 0.04 more, a stall of 0.3 s in a hundred messages.
    private static readonly LinkProfile ChainLink = new() { Latency = 0.08, Jitter = 0.04, StallChance = 0.01, StallSeconds = 0.3, BytesPerSecond = 128_000 };

    // The schema hash of this build (protocol 6), as the host says it.
    private static readonly ulong Schema = SchemaHash.Combine(Reclave.Game.Server.WireSchema.Hash, Reclave.Game.Client.WireSchema.Hash);

    private static int ChainCheck(string sbz1, string[] options)
    {
        var ticks = 100;
        var walk = true;
        var link = false;
        var character = false;
        var fight = false;
        var emit = false;
        var presentation = false;
        var effects = false;
        string? cutscene = null;
        var allowedMisses = 2;
        var clientCount = 1;
        var interest = InterestMode.Pvs;
        string? only = null;
        string? predictionLog = null;
        var smoothing = true;
        var serverOnly = false;
        var holds = true;
        var frameTicks = new long[4];
        long heldTicks = 0;
        string? serverLog = null;
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--server-only": serverOnly = true; break;
                case "--server-log" when i + 1 < options.Length: serverLog = options[++i]; break;
                case "--prediction-log" when i + 1 < options.Length: predictionLog = options[++i]; break;
                case "--no-smoothing": smoothing = false; break;
                case "--presentation": presentation = true; walk = false; break;
                case "--effects": effects = true; walk = false; interest = InterestMode.All; break;
                case "--cutscene" when i + 1 < options.Length: cutscene = options[++i]; walk = false; break;
                case "--ticks" when i + 1 < options.Length:
                    ticks = int.Parse(options[++i], CultureInfo.InvariantCulture);
                    break;
                case "--no-probe":
                    walk = false;
                    break;
                case "--link":
                    link = true;
                    break;
                case "--character":
                    character = true;
                    break;
                case "--fight":
                    fight = true;
                    break;
                case "--emit":
                    emit = true;
                    break;
                case "--world" when i + 1 < options.Length:
                    only = options[++i].Replace('\\', '/');
                    break;
                case "--allow-misses" when i + 1 < options.Length:
                    allowedMisses = int.Parse(options[++i], CultureInfo.InvariantCulture);
                    break;
                case "--clients" when i + 1 < options.Length:
                    clientCount = Math.Clamp(int.Parse(options[++i], CultureInfo.InvariantCulture), 1, 16);
                    break;
                case "--no-pvs":
                    interest = InterestMode.All;
                    break;
                case "--no-hold":
                    holds = false;
                    break;
                default:
                    return Fail(Usage);
            }
        }

        if (serverOnly || serverLog is not null)
        {
            if (!serverOnly || serverLog is null || character == fight || ticks <= 0 || clientCount != 1
                || link || emit || effects || presentation || cutscene is not null || predictionLog is not null
                || interest != InterestMode.Pvs || !smoothing || allowedMisses != 2)
            { return Fail("--server-only --server-log FILE: выберите --character или --fight; допустимы --ticks и --world"); }
            return ServerRepeat(sbz1, ticks, only, fight, serverLog);
        }

        var templates = TemplateLibrary.Load(sbz1);
        using var predictionOutput = predictionLog is null ? null : new StreamWriter(predictionLog);
        predictionOutput?.WriteLine("world,client,tick,distance,impactAge");
        var serverClasses = new ServerClassRegistry();
        GameServerClasses.Register(serverClasses);
        serverClasses.Register(DebugProbe.ClassId, static () => new DebugProbe());
        var clientClasses = new ClientClassRegistry();
        GameClientClasses.Register(clientClasses);
        int worlds = 0, failed = 0, objects = 0, sent = 0, resources = 0, sounds = 0, loops = 0, visited = 0, teleports = 0, own = 0, lines = 0, checks = 0, misses = 0, touching = 0, combatMisses = 0, predicted = 0;
        int impactMisses = 0, npcMisses = 0, unclassifiedMisses = 0;
        int digests = 0, effectChecks = 0;
        int killed = 0, unavailable = 0, dropped = 0, picked = 0, hits = 0, blocks = 0;
        int rangedCases = 0, rangedCompleted = 0, rangedSkipped = 0, shots = 0, rangedHits = 0, explosions = 0, effectsCreated = 0, effectsRemoved = 0, standMoves = 0;
        int emitters = 0, pulsed = 0, emitted = 0, emptyEmitters = 0, sieges = 0, siegeFired = 0, siegeFailed = 0;
        int onStart = 0, near = 0, waiting = 0, startless = 0;
        var farthest = 0f;
        long bytes = 0;
        double interestShare = 0;
        var interestWorlds = 0;
        int everywhere = 0, invisible = 0;
        var messages = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var watch = Stopwatch.StartNew();
        InterestMeasure? interestTotal = null;
        var root = Path.Combine(sbz1, "Worlds");
        foreach (var path in Directory.EnumerateFiles(root, "*.xw", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.ChangeExtension(Path.GetRelativePath(root, path), null);
            if (only is not null && !name.Replace('\\', '/').Equals(only, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var log = new List<string>();
            var files = new ResourceManager(sbz1, templates);
            var server = new ServerWorld(serverClasses, files) { Log = log.Add };
            // A budget wide enough for whatever a tick changes — objects entering a client's set come
            // whole — so each update can be checked against the server; the narrow budget has tests.
            using var network = new ServerNetwork(server, new ServerNetworkOptions { Schema = Schema, Interest = interest, UpdateBudget = 65536 });
            var interestMeasure = new InterestMeasure(server);
            interestMeasure.Attach(network);
            var listener = new LoopbackListener();
            network.AddListener(listener, trusted: true);
            var time = new ChainTime();
            var shown = 0;
            var clients = new List<ChainClient>();
            var written = new Dictionary<(int Client, int World, int Update), UpdateDigestRecord>();
            var matched = new Dictionary<int, int>();
            string? digestFailure = null;
            network.UpdateWritten = record => written[(record.Client, record.World, record.Update)] = record;
            for (var i = 0; i < clientCount; i++)
            {
                var client = new ClientWorld(clientClasses, files);
                var clientNumber = i;
                client.Prediction.SmoothingEnabled = smoothing;
                client.Prediction.ShowMisses = character || fight;
                client.Log = line =>
                {
                    if (!line.StartsWith("Prediction miss", StringComparison.Ordinal))
                    {
                        log.Add(line);
                    }
                    else if (shown++ < 5)
                    {
                        Console.WriteLine($"  {name}: {line}");
                    }
                };
                var heard = new SoundLog();
                client.Sound = heard;
                var connection = listener.Connect();
                IClientClock clock = link ? new NetworkClock() : character || fight ? new HoldingClock(2) : new LocalClock();
                var session = new ServerSession(
                    link ? new LinkConditioner(connection, ChainLink, () => time.Now, LinkSeed(name) + i) : connection,
                    client,
                    new ClientSessionOptions { Build = "xdfdump", Schema = Schema, Variables = [new("NAME", Invariant($"player{i}"))] });
                var chainClient = new ChainClient(session, clock, character || fight ? new ControlInput(client.Controls) : null, heard);
                clients.Add(chainClient);
                var reported = new HostReports();
                client.UpdateApplied = record =>
                {
                    digestFailure ??= Match(written, matched, record with { Client = session.ClientId }, reported);
                    if (effects && EffectsCheck.Active(client))
                    { effectChecks++; digestFailure ??= EffectsCheck.Check(client); }
                };
                client.Prediction.Checked = check =>
                {
                    chainClient.PendingChecks.Add(check);
                    predictionOutput?.WriteLine(Invariant($"{name},{clientNumber},{check.Tick},{check.Distance:R},{check.ImpactAge}"));
                };
            }

            var host = new ChainHost(network, server, clients, time, link || character || fight) { HoldsBack = holds };
            var setSizes = new List<double>();
            string? mismatch;
            var goals = new List<Vector3>();
            var moved = 0;
            var spawn = default(SpawnCount);
            FightCheck? worldFight = null;
            EmitCheck? worldEmit = null;
            PresentationCheck? worldPresentation = null;
            CutsceneCheck? worldCutscene = null;
            EffectsCheck? worldEffects = null;
            try
            {
                foreach (var client in clients)
                {
                    client.Session.Start();
                }

                server.ChangeWorld(name);
                for (var frame = 0; frame < (host.Lags ? 3000 : 100) && clients.Any(client => client.Session.State is not (SessionState.InGame or SessionState.Closed)); frame++)
                {
                    host.Frame(0);
                }

                // Entering the game made the clients' characters between ticks: they go with the next update.
                var inGame = clients.All(client => client.Session.State == SessionState.InGame);
                if (inGame)
                {
                    host.Tick();
                    spawn = CountSpawns(server, network);
                }

                mismatch = inGame ? host.CatchUp() ?? host.Compare() : Invariant($"session {clients.First(client => client.Session.State != SessionState.InGame).Session.State}: {clients.First(client => client.Session.State != SessionState.InGame).Session.CloseReason}");
                var probe = walk && !character && !fight && !emit && mismatch is null ? StartProbe(server, goals) : null;
                worldFight = fight && mismatch is null
                    ? new FightCheck(server, EmitRider(server))
                    : null;
                worldEmit = emit && mismatch is null
                    ? new EmitCheck(server, EmitRider(server))
                    : null;
                if (presentation && mismatch is null) { worldPresentation = new PresentationCheck(server); }
                if (cutscene is not null && mismatch is null) { worldCutscene = new CutsceneCheck(server, cutscene); }
                if (effects && mismatch is null) { worldEffects = new EffectsCheck(server); }
                host.BeforeSimulate = () =>
                {
                    worldPresentation?.Step();
                    worldEffects?.Step();
                    worldFight?.BeforeSimulate();
                    worldEmit?.BeforeSimulate();
                };
                host.AfterSimulate = () =>
                {
                    worldCutscene?.Step();
                    worldFight?.Step();
                    worldEmit?.AfterSimulate();
                };
                var total = Math.Max(Math.Max(ticks, (2 * goals.Count) + 20),
                    Math.Max(worldFight?.RequiredTicks ?? 0, worldEmit?.RequiredTicks ?? 0));
                total = Math.Max(total, Math.Max(worldPresentation is null ? 0 : PresentationCheck.RequiredTicks, worldCutscene is null ? 0 : CutsceneCheck.RequiredTicks));
                if (worldEffects is not null) { total = Math.Max(total, EffectsCheck.RequiredTicks); }
                for (var tick = 0; tick < total && mismatch is null; tick++)
                {
                    if (probe is not null && server[probe.Index] == probe && goals.Count > 0)
                    {
                        probe.Goal = goals[tick / 2 % goals.Count];
                    }

                    host.PlayControls = worldFight is null || tick < Math.Max(ticks, worldFight.Targets + 20);
                    host.Steer(tick);
                    host.Tick();
                    if (!host.Lags || (tick + 1) % CheckEvery == 0 || tick + 1 == total)
                    {
                        mismatch = host.CatchUp() ?? host.Compare();
                    }

                    // The share of the world's sent objects in the first client's set.
                    var sendable = server.Objects.Count(obj => !obj.IsDestroyed && (obj.Core.Flags & ObjectFlags.NoUpdate) == 0);
                    if (network.UsesVisibility && network.Sessions.Count > 0 && sendable > 0)
                    {
                        setSizes.Add(network.Sessions[0].InterestCount / (double)sendable);
                    }

                    if (probe?.Moved is not null)
                    {
                        probe.Moved = null;
                        moved++;
                    }
                }

                mismatch ??= worldCutscene?.Failure;
                mismatch ??= worldPresentation?.Failure;
                mismatch ??= worldEmit?.Failure;
                mismatch ??= worldFight?.Ranged.Failure;
                mismatch ??= digestFailure;
                if (written.Count != matched.Values.Sum()) { mismatch ??= $"{written.Count} digests sent, {matched.Values.Sum()} applied"; }
                if (worldFight is not null && worldFight.Ranged.Completed != worldFight.Ranged.Cases)
                {
                    mismatch ??= worldFight.Ranged.Summary();
                }
            }
            catch (Exception e) when (e is InvalidOperationException or InvalidDataException or ProtocolException)
            {
                mismatch = e.Message;
            }
            finally
            {
                worldFight?.Ranged.Dispose();
                foreach (var client in clients)
                {
                    client.Session.Dispose();
                }
            }

            if (interestTotal is null) { interestTotal = interestMeasure; }
            else { interestTotal.Add(interestMeasure); }
            var worldChecks = clients.Sum(client => client.World.Prediction.Checks);
            digests += matched.Values.Sum();
            var worldMisses = clients.Sum(client => client.World.Prediction.Misses);
            foreach (var player in server.Players.OfType<Player>().Where(player => player.Client >= 0))
            {
                for (var k = 0; k < frameTicks.Length; k++)
                {
                    frameTicks[k] += player.FramesPerTick[k];
                }

                heldTicks += player.HeldTicks;
            }

            var worldTouching = clients.Sum(client => client.Touching);
            if ((character || fight) && mismatch is null)
            {
                // Misses past what the prediction cannot know, or a prediction that never met the server;
                // players touching each other miss apart.
                var worst = clients.MaxBy(UnexplainedMisses)!;
                mismatch = UnexplainedMisses(worst) > allowedMisses
                    ? Invariant($"{UnexplainedMisses(worst)} prediction misses (allowed {allowedMisses}), the last by {worst.World.Prediction.LastMiss:0.###}")
                    : clients.FirstOrDefault(client => client.World.Prediction is { Checks: 0, Frames: > 0 }) is not null ? "a client predicted, and no update confirmed a frame of it" : null;
            }

            var first = clients[0];
            worlds++;
            objects += server.Count;
            sent += first.World.Count;
            resources += server.Resources.Count - 1;
            sounds += first.Heard.Heard;
            own += clients.Sum(client => client.Heard.Own);
            lines += first.Heard.Lines;
            loops += first.Heard.Loops.Count;
            visited += goals.Count;
            teleports += moved;
            checks += worldChecks;
            misses += worldMisses;
            touching += worldTouching;
            combatMisses += clients.Sum(client => client.Combat);
            impactMisses += clients.Sum(client => client.Impact);
            npcMisses += clients.Sum(client => client.NpcContact);
            unclassifiedMisses += clients.Sum(client => client.Unclassified);
            predicted += worldChecks > 0 ? 1 : 0;
            if (worldFight is not null)
            {
                killed += worldFight.Killed;
                unavailable += worldFight.Unavailable;
                dropped += worldFight.Dropped;
                picked += worldFight.PickedUp;
                hits += worldFight.Hits;
                blocks += worldFight.Blocks;
                rangedCases += worldFight.Ranged.Cases;
                rangedCompleted += worldFight.Ranged.Completed;
                rangedSkipped += worldFight.Ranged.Skipped;
                shots += worldFight.Ranged.Shots;
                rangedHits += worldFight.Ranged.Hits;
                explosions += worldFight.Ranged.Explosions;
                standMoves += worldFight.Ranged.Moves;
                effectsCreated += worldFight.Ranged.Created;
                effectsRemoved += worldFight.Ranged.Removed;
            }
            if (worldEmit is not null)
            {
                emitters += worldEmit.Targets;
                pulsed += worldEmit.Pulsed;
                emitted += worldEmit.Emitted;
                emptyEmitters += worldEmit.Empty;
                sieges += worldEmit.SiegeTargets;
                siegeFired += worldEmit.SiegeFired;
                siegeFailed += worldEmit.SiegeFailed;
            }
            onStart += spawn.OnStart;
            near += spawn.Near;
            waiting += spawn.Waiting;
            startless += spawn.Starts == 0 ? 1 : 0;
            farthest = Math.Max(farthest, spawn.Farthest);
            var sessionBytes = network.Sessions.Count > 0 ? network.Sessions[0].BytesSent : 0;
            bytes += sessionBytes;
            var share = setSizes.Count > 0 ? setSizes.Average() : 1;
            var unbound = network.Unbound;
            if (setSizes.Count > 0)
            {
                interestShare += share;
                interestWorlds++;
                everywhere += unbound.Everywhere;
                invisible += unbound.Invisible;
            }
            foreach (var line in log)
            {
                var key = line.Length > 60 ? line[..60] : line;
                messages[key] = messages.GetValueOrDefault(key) + 1;
            }

            if (mismatch is not null)
            {
                failed++;
                Console.WriteLine($"FAIL {name}: {mismatch}");
            }
            else
            {
                Console.WriteLine(Invariant($"{name,-32} {server.Count,5} objects, {first.World.Count,5} sent, {server.Resources.Count - 1,4} resources, {sessionBytes,8} bytes, {first.Heard.Heard,4} sounds, {first.Heard.Loops.Count,3} loops, {goals.Count,3} visited, {moved,2} teleported, {first.Heard.Own,4} own, {first.Heard.Lines,3} lines") +
                    (character || fight ? Invariant($", prediction {worldChecks,3} checks, {worldMisses,2} missed{(worldTouching > 0 ? Invariant($", {worldTouching} touching another player") : "")}{(clients.Sum(client => client.Combat) > 0 ? Invariant($", {clients.Sum(client => client.Combat)} in combat") : "")}{(worldMisses > 0 ? Invariant($" (last by {clients.Last(client => client.World.Prediction.Misses > 0).World.Prediction.LastMiss:0.###})") : "")}") : "") +
                    (worldFight is not null ? ", " + worldFight.Summary() : "") +
                    (worldEmit is not null ? ", " + worldEmit.Summary() : "") +
                    (clientCount > 1 ? Invariant($", players {spawn.OnStart} on a start, {spawn.Near} near (at most {spawn.Farthest:0}), {spawn.Waiting} waiting") : "") +
                    (setSizes.Count > 0 ? Invariant($", {share,4:P0} in the set ({unbound.Everywhere} everywhere, {unbound.Invisible} invisible)") : "") +
                    (first.Clock is NetworkClock networkClock ? Invariant($", dry {networkClock.Starved} times") : ""));
            }
        }

        if (only is not null && worlds == 0)
        {
            return Fail($"No world {only} under {root}.");
        }

        Console.WriteLine(Invariant($"{worlds} worlds, {failed} failed; {objects} objects, {sent} on clients, {resources} resources, {bytes} bytes, {sounds} sounds, {loops} loops, {visited} visited, {teleports} teleported, {own} own sounds, {lines} lines; at least {ticks} ticks each; {watch.Elapsed.TotalSeconds:0.0} s"));
        Console.WriteLine($"digests: {digests} matched; effects: {effectChecks} local-object checks");
        Console.WriteLine(FramesLine(frameTicks, heldTicks, holds));
        if (character || fight)
        {
            Console.WriteLine(Invariant($"prediction: {checks} checks in {predicted} worlds, {misses} missed; {impactMisses} server impact, {combatMisses} own combat, {touching} near player, {npcMisses} near NPC, {unclassifiedMisses} unclassified; impact-only budget {ImpactMissBudget}/client/world, allow-misses {allowedMisses}"));
        }

        if (fight)
        {
            Console.WriteLine(Invariant($"fight: {killed} killed, {unavailable} unavailable, {dropped} dropped, {picked} picked, {hits} hits, {blocks} blocks"));
            Console.WriteLine(Invariant($"ranged: {rangedCompleted}/{rangedCases} cases, {rangedSkipped} without player placement, {shots} shots, {rangedHits} hits, {explosions} explosions, {effectsCreated} effects created, {effectsRemoved} removed, {standMoves} stand moves"));
        }

        if (emit)
        {
            Console.WriteLine(Invariant($"emit: {pulsed}/{emitters} pulsed, {emitted} objects created, {emptyEmitters} emitted nothing; siege {siegeFired}/{sieges} fired, {siegeFailed} failed"));
        }

        if (interest == InterestMode.Pvs && interestWorlds > 0)
        {
            Console.WriteLine(Invariant($"interest: in {interestWorlds} worlds with a PVS, on average {interestShare / interestWorlds:P1} of a world's sent objects in a client's set; {everywhere} objects everywhere, {invisible} invisible (always in the set)"));
        }

        if (interestTotal is not null) { Console.WriteLine(interestTotal.Summary()); }

        if (clientCount > 1)
        {
            Console.WriteLine(Invariant($"players: {onStart} on a start, {near} near one (at most {farthest:0} away), {waiting} waiting for a place; {startless} worlds without a start"));
        }

        Console.WriteLine("server messages: " + (messages.Count == 0 ? "none" : string.Join("; ", messages.Select(pair => Invariant($"{pair.Key} x{pair.Value}")))));
        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// A character's input for a tick of the checks: walk, strafe, crouch, back off and stand in turns
    /// of six seconds, jump every two, turn and look up or down every second.
    /// </summary>
    private static void Walk(ControlInput input, int tick, double now)
    {
        var phase = tick % 120;
        input.SetMove(phase switch
        {
            < 40 => Vector3.UnitX,
            < 60 => new Vector3(1, -1, 0),
            < 80 => Vector3.UnitX,
            < 100 => -Vector3.UnitX,
            _ => Vector3.Zero,
        });
        if (phase is >= 60 and < 80)
        {
            input.Press(ControlButtons.Crouch);
        }
        else
        {
            input.Release(ControlButtons.Crouch);
        }

        if (tick % 40 == 10)
        {
            input.Press(ControlButtons.Jump);
        }
        else
        {
            input.Release(ControlButtons.Jump);
        }

        if (tick % 20 == 5)
        {
            input.Look(300, tick % 40 == 5 ? 40 : -40);
        }

        if (tick % 40 == 0)
        {
            input.Press(ControlButtons.Attack);
        }
        else if (tick % 40 == 2)
        {
            input.Release(ControlButtons.Attack);
        }

        if (tick % 40 == 20)
        {
            input.Press(ControlButtons.Attack2);
        }
        else if (tick % 40 == 26)
        {
            input.Release(ControlButtons.Attack2);
        }

        if (tick % 120 == 30)
        {
            input.Command(now, ControlCommands.NextWeapon);
        }
    }

    // Where the players' characters stood once they entered: on a start (one up, as the game puts
    // them), next to one, or waiting for a place; how far from the nearest start the farthest stood.
    private static SpawnCount CountSpawns(ServerWorld server, ServerNetwork network)
    {
        var starts = server.Objects
            .Where(obj => obj.ClassName.Equals("Info_Player_Start", StringComparison.OrdinalIgnoreCase) && !obj.IsDestroyed)
            .Select(obj => server.WorldMatrix(obj.Index).Translation + Vector3.UnitZ)
            .ToList();
        var count = new SpawnCount { Starts = starts.Count };
        foreach (var session in network.Sessions)
        {
            if (server[session.Player?.Object ?? 0] is not CharacterObject character)
            {
                continue;
            }

            if (character.IsWaitingForPlace)
            {
                count.Waiting++;
                continue;
            }

            var at = server.WorldMatrix(character.Index).Translation;
            var distance = starts.Count == 0 ? at.Length() : starts.Min(start => Vector3.Distance(start, at));
            if (distance < 0.01f)
            {
                count.OnStart++;
            }
            else
            {
                count.Near++;
                count.Farthest = Math.Max(count.Farthest, distance);
            }
        }

        return count;
    }

    // The first difference between the server's objects and a client's copies, or null; each
    // object the client is to have (its interest), as this client gets it, with its flags for the client.
    private static string? Compare(ServerWorld server, ClientWorld client, ClientSession? session)
    {
        var player = session?.Player;
        if (client.ServerTick != server.Tick)
        {
            return Invariant($"client at tick {client.ServerTick}, server at {server.Tick}");
        }

        for (var index = 1; index < WorldLimits.Objects; index++)
        {
            var obj = server[index];
            var copy = client[index];
            var sent = obj is not null && !obj.IsDestroyed && (obj.Core.Flags & ObjectFlags.NoUpdate) == 0 && (session?.Wants(index) ?? true);
            if (!sent)
            {
                if (copy is not null)
                {
                    return Invariant($"object {index} is gone on the server or out of the client's interest, the client has {copy}");
                }

                continue;
            }

            if (copy is null || copy.Generation != obj!.Generation || copy.ClassNumber != obj.ClassNumber || copy.Core != obj.Core.ForClient(player?.FlagsOf(index) ?? ObjectFlags.None))
            {
                return Invariant($"object {index} {obj}: the client has {(copy is null ? "nothing" : copy.ToString())}");
            }

            // The attach family is where its matrix function puts it, on the client at every tick; the
            // functions must agree on both sides (without caches, which fill at different moments).
            if (obj is AttachObject attach && copy.Class is AttachClient attachClient)
            {
                var serverWorld = AttachMotion.WithoutCaches(server.AttachWorld());
                var clientWorld = AttachMotion.WithoutCaches(client.AttachWorld());
                var serverTime = AttachMotion.Time(serverWorld, attach.View, server.Tick);
                var expected = AttachMotion.MatrixAt(serverWorld, attach.View, serverTime, server.Tick, 0);
                var view = attachClient.View(copy);
                var clientTime = AttachMotion.Time(clientWorld, view, client.ServerTick);
                var actual = AttachMotion.MatrixAt(clientWorld, view, clientTime, client.ServerTick, 0);
                if (System.Numerics.Vector3.Distance(expected.Translation, actual.Translation) > 0.01f)
                {
                    return Invariant($"object {index} {obj}: path position {actual.Translation} on the client at {clientTime:0.###}, {expected.Translation} on the server at {serverTime:0.###}");
                }

                continue;
            }

            var world = server.WorldMatrix(index);
            // Полёт бабочки существует только у клиента; сервер присылает её исходное место.
            var replicated = copy.Class is ButterflyClient ? copy.CoreMatrix : copy.WorldMatrix;
            if (!UnderFamily(server, index) && System.Numerics.Vector3.Distance(world.Translation, replicated.Translation) > 0.01f)
            {
                return Invariant($"object {index} {obj}: world position {replicated.Translation} on the client, {world.Translation} on the server");
            }
        }

        return null;
    }

    // The host's probe as player 0 at the first player start, and where it should go: the middle of
    // every object that listens for characters (triggers, teleports, zones), its feet so far below.
    // It takes the place of the character the game gave player 0, which would stand in its way.
    private static DebugProbe? StartProbe(ServerWorld server, List<Vector3> goals)
    {
        if (server.Players.Count > 0 && server.Players[0] is { Object: > 0 } player)
        {
            server.Destroy(player.Object);
        }

        var start = server.Objects.FirstOrDefault(obj => obj.ClassName.Equals("Info_Player_Start", StringComparison.OrdinalIgnoreCase));
        var at = start is null ? Vector3.Zero : server.WorldMatrix(start.Index).Translation;
        var index = server.Create(DebugProbe.ClassId, Matrix4x4.CreateTranslation(at));
        if (server[index] is not DebugProbe probe)
        {
            return null;
        }

        server.SetPlayerObject(0, index);
        goals.AddRange(server.Objects
            .Where(obj => obj != probe && (obj.IntersectNotify & (CollisionFlags.Character | CollisionFlags.Player)) != 0 && server.Physics.IsInHash(obj.Index))
            .Select(obj => server.Physics.Bounds(obj.Index).Center - new Vector3(0, 0, DebugProbe.HalfHeight)));
        return probe;
    }

    // The client heard the ticks' sounds in order as the wire carries them, and loops each sent
    // object's two sound slots, nothing for the rest.
    private static string? CompareSounds(ServerWorld server, List<SoundEvent> played, SoundLog heard, ClientSession? session)
    {
        var expected = played.Select(sound => SoundEvent.FromRecord(sound.ToRecord())).ToList();
        if (!expected.SequenceEqual(heard.Played))
        {
            return Invariant($"the client heard {heard.Played.Count} sounds, the server played {expected.Count}");
        }

        played.Clear();
        heard.Played.Clear();
        for (var index = 1; index < WorldLimits.Objects; index++)
        {
            var obj = server[index];
            var sent = obj is not null && !obj.IsDestroyed && (obj.Core.Flags & ObjectFlags.NoUpdate) == 0 && (session?.Wants(index) ?? true);
            for (var slot = 0; slot < 2; slot++)
            {
                var sound = !sent ? 0 : slot == 0 ? obj!.Core.Sound0 : obj!.Core.Sound1;
                var looped = heard.Loops.GetValueOrDefault((index, slot));
                if (looped != sound)
                {
                    return Invariant($"object {index} sound slot {slot}: the client loops {looped}, the server has {sound}");
                }
            }
        }

        return null;
    }

    // Whether an ancestor is of the attach family: the client carries such an object along its path.
    private static bool UnderFamily(ServerWorld server, int index)
    {
        for (var parent = server[index]?.Core.Parent ?? 0; parent != 0; parent = server[parent]?.Core.Parent ?? 0)
        {
            if (server[parent] is AttachObject)
            {
                return true;
            }
        }

        return false;
    }

    // The link's random numbers by the world's name, folders joined by '/', so a world alone spoils
    // its link as in the run, on any system.
    private static int LinkSeed(string name) => name.Replace('\\', '/').ToUpperInvariant().Aggregate(17, (hash, letter) => unchecked((hash * 31) + letter));

    // Where the players stood once they entered.
    private struct SpawnCount
    {
        public int Starts;
        public int OnStart;
        public int Near;
        public int Waiting;
        public float Farthest;
    }

    // The host's time, seconds; the control clock takes 0 for "no record yet", so it starts at 1.
    private sealed class ChainTime
    {
        public double Now { get; set; } = 1;
    }

    // Keeps the last updates back, so the character's records wait for their confirmation as over a
    // network, until the host drains it.
    private sealed class HoldingClock(int updates) : IClientClock
    {
        public bool Draining { get; set; }

        public int UpdatesToApply(IReadOnlyList<int> queued) => Draining ? queued.Count : Math.Max(0, queued.Count - updates);
    }

    // One client of the check: its session, clock, input, and what it heard and should have.
    private sealed class ChainClient(ServerSession session, IClientClock clock, ControlInput? input, SoundLog heard)
    {
        public ServerSession Session => session;

        public ClientWorld World => session.World;

        public IClientClock Clock => clock;

        public ControlInput? Input => input;

        public SoundLog Heard => heard;

        /// <summary>The sounds the server played since the client was last compared.</summary>
        public List<SoundEvent> Played { get; } = [];

        public int Touching { get; set; }

        public int Combat { get; set; }
        public int Impact { get; set; }
        public int LegacyImpact { get; set; }
        public int NpcContact { get; set; }
        public int Unclassified { get; set; }
        public List<PredictionCheck> PendingChecks { get; } = [];
    }

    private static int UnexplainedMisses(ChainClient client) => client.World.Prediction.Misses - client.Touching - client.Combat
        - client.LegacyImpact - Math.Min(client.Impact - client.LegacyImpact, ImpactMissBudget);

    private static PredictionMissClassification ClassifyPredictionMiss(ClientWorld world, in PredictionCheck check, bool fighting)
        => PredictionMissClassification.Classify(world, check, fighting, Touching);

    // What the server's ticks gave the clients' players (archive #21): the share of ticks of 0, 1,
    // 2 and 3+ frames, and how much later the hold made their input on average.
    private static string FramesLine(long[] frames, long held, bool holds)
    {
        var total = Math.Max(1, frames.Sum());
        return Invariant($"frames a tick gave a player: 0 — {frames[0] * 100.0 / total:0.0} %, 1 — {frames[1] * 100.0 / total:0.0} %, 2 — {frames[2] * 100.0 / total:0.0} %, 3+ — {frames[3] * 100.0 / total:0.0} %; ")
            + (holds ? Invariant($"a frame held back in {held * 100.0 / total:0.0} % of ticks, {held * 50.0 / total:0.0} ms later input on average") : "no hold (the original's rule)");
    }

    // The host of the check: a frame at a time, the clients' input, and the wait until lagging
    // clients caught up.
    private sealed class ChainHost(ServerNetwork network, ServerWorld server, List<ChainClient> clients, ChainTime time, bool lags)
    {
        private bool _catchingUp;

        /// <summary>Whether the players' slots keep a frame back from a bunch (<see cref="Player.HoldsBack"/>).</summary>
        public bool HoldsBack { get; init; } = true;

        /// <summary>Whether the clients apply updates later than they come: they are checked once they caught up.</summary>
        public bool Lags => lags;

        public Action? BeforeSimulate { get; set; }

        public Action? AfterSimulate { get; set; }

        public bool PlayControls { get; set; } = true;

        /// <summary>
        /// One host frame: the inputs' records go, the server reads, ticks — an update after each —
        /// and the clients apply as their clocks let them, then predict up to now.
        /// </summary>
        public void Frame(int ticks)
        {
            // Out of the game, and while the host waits for the clients to catch up, nothing is taken.
            foreach (var client in clients)
            {
                if (client.Input is { } input)
                {
                    input.Paused = !PlayControls || _catchingUp || client.Session.State != SessionState.InGame;
                    input.Update(time.Now);
                }

                client.Session.SendControls();
            }

            network.ReceiveAll();
            foreach (var player in server.Players)
            {
                player?.HoldsBack = HoldsBack;
            }

            for (var i = 0; i < ticks; i++)
            {
                var soundsBeforeInput = server.Sounds.Count;
                BeforeSimulate?.Invoke();
                foreach (var client in clients)
                {
                    client.Played.AddRange(server.Sounds.Skip(soundsBeforeInput));
                }

                server.Simulate();
                AfterSimulate?.Invoke();
                foreach (var client in clients)
                {
                    client.Played.AddRange(server.Sounds);
                }

                network.SendUpdates();
            }

            network.SendUpdates();
            foreach (var client in clients)
            {
                if (client.Clock is NetworkClock networkClock)
                {
                    networkClock.Now = time.Now;
                }

                client.Session.ReceiveAll(client.Clock);
                if (client.Clock is NetworkClock applied)
                {
                    client.World.Fraction = applied.Fraction;
                }

                Classify(client);
            }

            time.Now += lags ? HostFrame : TickTime.Seconds;
            foreach (var client in clients)
            {
                if (PlayControls && client.Input is { } input && client.Session.State == SessionState.InGame)
                {
                    client.World.Prediction.Predict(input.PendingMilliseconds(time.Now), time.Now);
                }
            }
        }

        // New misses of a client next to another player's copy, as the client has it, count as touching.
        private void Classify(ChainClient client)
        {
            foreach (var check in client.PendingChecks)
            {
                if (check.Distance <= ClientPrediction.MissTolerance) { continue; }
                var playerObject = network.Sessions.FirstOrDefault(session => session.Id == client.Session.ClientId)?.Player?.Object ?? 0;
                var fighting = client.Input is { Buttons: var buttons }
                    && (buttons & (ControlButtons.Attack | ControlButtons.Attack2)) != 0
                    || server[playerObject] is CharacterObject character && character.Rpg.Attribute("wait").Current > 0;
                var classification = ClassifyPredictionMiss(client.World, check, fighting);
                switch (classification.Kind)
                {
                    case PredictionMissKind.Impact:
                        client.Impact++;
                        if (classification.LegacyExplained) { client.LegacyImpact++; }
                        break;
                    case PredictionMissKind.Combat: client.Combat++; break;
                    case PredictionMissKind.PlayerContact: client.Touching++; break;
                    case PredictionMissKind.NpcContact: client.NpcContact++; break;
                    default:
                        client.Unclassified++;
                        if (clients.Count > 1)
                        {
                            var nearest = server.PlayerObjects
                                .Where(index => index > 0 && index != client.World.PlayerObject && client.World[index] is not null)
                                .Select(index => Vector3.Distance(client.World[index]!.WorldMatrix.Translation, check.Position))
                                .DefaultIfEmpty(float.PositiveInfinity).Min();
                            Console.WriteLine(Invariant($"  client {client.Session.ClientId}: a miss at tick {check.Tick}, {nearest:0} from another player"));
                        }
                        break;
                }
            }
            client.PendingChecks.Clear();
        }

        /// <summary>A server tick: one frame, or three of a lagging clients' host.</summary>
        public void Tick()
        {
            Frame(1);
            if (lags)
            {
                Frame(0);
                Frame(0);
            }
        }

        /// <summary>The characters' input for a tick (<see cref="Walk"/>).</summary>
        public void Steer(int tick)
        {
            foreach (var input in clients.Select(client => client.Input).OfType<ControlInput>())
            {
                Walk(input, tick, time.Now);
            }
        }

        /// <summary>Every client against the server, as it gets the objects, and its sounds; null when all match.</summary>
        public string? Compare()
        {
            foreach (var client in clients)
            {
                var session = network.Sessions.FirstOrDefault(session => session.Id == client.Session.ClientId);
                var mismatch = Program.Compare(server, client.World, session) ?? CompareSounds(server, client.Played, client.Heard, session);
                if (mismatch is not null)
                {
                    return clients.Count == 1 ? mismatch : Invariant($"client {client.Session.ClientId}: {mismatch}");
                }
            }

            return null;
        }

        /// <summary>
        /// Frames without ticks and without input until lagging clients applied the server's last
        /// update and nothing waits on the way; null when they did.
        /// </summary>
        public string? CatchUp()
        {
            if (!lags)
            {
                return null;
            }

            _catchingUp = true;
            foreach (var holding in clients.Select(client => client.Clock).OfType<HoldingClock>())
            {
                holding.Draining = true;
            }

            try
            {
                for (var frame = 0; frame < 600; frame++)
                {
                    if (clients.FirstOrDefault(client => client.Session.State != SessionState.InGame) is { } closed)
                    {
                        return Invariant($"session {closed.Session.State}: {closed.Session.CloseReason}");
                    }

                    if (clients.All(client => client.World.ServerTick == server.Tick && client.Session.QueuedUpdates == 0 && client.Session.Connection is not LinkConditioner { InFlight: > 0 }))
                    {
                        return null;
                    }

                    Frame(0);
                }

                var behind = clients.First(client => client.World.ServerTick != server.Tick);
                return Invariant($"a client stays at tick {behind.World.ServerTick}, the server is at {server.Tick}");
            }
            finally
            {
                _catchingUp = false;
                foreach (var holding in clients.Select(client => client.Clock).OfType<HoldingClock>())
                {
                    holding.Draining = false;
                }
            }
        }
    }

    // What the client's sound would get: the server's sounds and the objects' loop slots.
    private sealed class SoundLog : ISoundOutput
    {
        public List<SoundEvent> Played { get; } = [];

        public Dictionary<(int Index, int Slot), int> Loops { get; } = [];

        public int Heard { get; private set; }

        /// <summary>Sounds the client played itself: the characters' steps and swings.</summary>
        public int Own { get; private set; }

        /// <summary>Voice lines of objects.</summary>
        public int Lines { get; private set; }

        public void PlayOwn(string sound, System.Numerics.Vector3 position) => Own++;

        public void Speak(int index, int sound, System.Numerics.Vector3 position) => Lines++;

        public void Play(in SoundEvent sound)
        {
            Played.Add(sound);
            Heard++;
        }

        public void Loop(int index, int slot, int sound, System.Numerics.Vector3 position)
        {
            if (sound == 0)
            {
                Loops.Remove((index, slot));
            }
            else
            {
                Loops[(index, slot)] = sound;
            }
        }
    }
}
