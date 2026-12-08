using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Transport;
using Reclave.Transport.LiteNetLib;
using Reclave.Diagnostics;

namespace Reclave.XdfDump;

/// <summary>
/// The measurements of stage 4 (docs/plans/stage-4-network.md, step 10): a server in real time with
/// joined clients over UDP and a spoiled link — LAN, a city, far —, each walking its character; per
/// world the load and the bytes a second a client gets, also by kind (#22: records of the core, of the
/// class state, whole and deleted, sounds, messages, the registry, the rest); over the run what the
/// record budget cut and how far behind the clients stayed, how many frames a tick gave a player, the
/// network clock's depth and dry spells, the prediction's misses, and how often the third-person
/// camera stood in a leaf the eye's PVS does not see.
/// </summary>
internal static partial class Program
{
    // The link profiles of the measurements, both ways each.
    private static readonly Dictionary<string, LinkProfile> Profiles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["lan"] = new LinkProfile { Latency = 0.001 },
        ["city"] = new LinkProfile { Latency = 0.08, Jitter = 0.04, StallChance = 0.01, StallSeconds = 0.3 },
        ["far"] = new LinkProfile { Latency = 0.15, Jitter = 0.06 },
    };

    private static readonly string[] MeasureWorlds = ["Csd01", "Wilderness_II", "Deserted_Temple", "Zuranas_Mansion", "Ark_Moor_L"];

    private static int NetMeasure(string sbz1, string[] options)
    {
        var profile = "lan";
        var clientCount = 2;
        var seconds = 30.0;
        var warmup = 5.0;
        var interest = InterestMode.Pvs;
        var fight = false;
        var holds = true;
        var worlds = MeasureWorlds;
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--profile" when i + 1 < options.Length:
                    profile = options[++i];
                    if (!Profiles.ContainsKey(profile))
                    {
                        return Fail($"No link profile '{profile}': {string.Join(", ", Profiles.Keys)}.");
                    }

                    break;
                case "--clients" when i + 1 < options.Length:
                    clientCount = Math.Clamp(int.Parse(options[++i], CultureInfo.InvariantCulture), 1, 15);
                    break;
                case "--seconds" when i + 1 < options.Length:
                    seconds = double.Parse(options[++i], CultureInfo.InvariantCulture);
                    break;
                case "--warmup" when i + 1 < options.Length:
                    warmup = double.Parse(options[++i], CultureInfo.InvariantCulture);
                    break;
                case "--worlds" when i + 1 < options.Length:
                    worlds = options[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    break;
                case "--no-pvs":
                    interest = InterestMode.All;
                    break;
                case "--fight":
                    fight = true;
                    break;
                case "--no-hold":
                    holds = false;
                    break;
                default:
                    return Fail(Usage);
            }
        }

        if (!double.IsFinite(seconds) || seconds <= 0 || !double.IsFinite(warmup) || warmup < 0 || worlds.Length == 0)
        { return Fail("Нужны непустые миры, --seconds > 0 и --warmup >= 0"); }

        var files = new ResourceManager(sbz1, TemplateLibrary.Load(sbz1));
        var serverClasses = new ServerClassRegistry();
        GameServerClasses.Register(serverClasses);
        var log = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var server = new ServerWorld(serverClasses, files) { Log = line => Count(log, line) };
        using var network = new ServerNetwork(server, new ServerNetworkOptions { Schema = Schema, Interest = interest, LoadingWait = NetPatience });
        var interestMeasure = new InterestMeasure(server);
        interestMeasure.Attach(network);
        var udp = new LiteNetLibListener(0, IPAddress.Loopback);
        network.AddListener(udp);
        var children = new List<Joined>();
        Console.WriteLine(Invariant($"{clientCount} clients over UDP and the '{profile}' link, {seconds:0} s a world, interest {interest}"));
        Console.WriteLine("world                      objects  load s (server, slowest client)  bytes/s a client  refused");
        var watch = Stopwatch.StartNew();
        string? failure = null;
        try
        {
            for (var i = 0; i < clientCount; i++)
            {
                children.Add(Joined.Start(["net-join", sbz1, Invariant($"127.0.0.1:{udp.Port}"), "--name", Invariant($"join{i}"), "--measure", "--profile", profile]));
            }

            foreach (var name in worlds)
            {
                Console.WriteLine(MeasurementEnvironment.Header() + $"; scenario {name}/UDP-{profile}; interest {interest}");
                var change = Stopwatch.StartNew();
                server.RequestWorldChange(name);
                var changed = change.Elapsed.TotalSeconds;
                var world = server.WorldNumber;
                failure = Wait(() => children.All(child => child.InGame(world)));
                if (failure is not null)
                {
                    break;
                }

                var bytes = network.Sessions.ToDictionary(session => session.Id, session => session.BytesSent);
                var traffic = network.Sessions.ToDictionary(session => session.Id, session => session.Traffic);
                var refused = network.Sessions.Sum(session => session.Refused);
                using var combat = fight ? new RangedFightCheck(server, EmitRider(server)) : null;
                var mostObjects = server.Count;
                var coldTimes = new List<double>();
                var steadyTimes = new List<double>();
                double interestSum = 0;
                var measuring = false;
                int peakAi = 0, peakProjectiles = 0, peakEffects = 0;
                var simulated = 0;
                var run = Stopwatch.StartNew();
                var due = 0.0;
                while (run.Elapsed.TotalSeconds < warmup + seconds && failure is null)
                {
                    // Real time, a tick each 0.05 s; a second's gap is one tick, as the host does.
                    var now = run.Elapsed.TotalSeconds;
                    if (!measuring && now >= warmup)
                    {
                        measuring = true;
                        interestMeasure.Reset();
                        bytes = network.Sessions.ToDictionary(session => session.Id, session => session.BytesSent);
                        traffic = network.Sessions.ToDictionary(session => session.Id, session => session.Traffic);
                    }
                    var ticks = 0;
                    while (due <= now && ticks < 20)
                    {
                        due += TickTime.Seconds;
                        ticks++;
                    }

                    for (var tick = 0; tick < ticks; tick++)
                    {
                        network.ReceiveAll();
                        foreach (var player in server.Players)
                        {
                            player?.HoldsBack = holds;
                        }

                        combat?.BeforeSimulate();
                        var counters = MeasurementEnvironment.Counters();
                        var started = Stopwatch.GetTimestamp();
                        server.Simulate();
                        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                        if (elapsed > 50)
                        {
                            Console.WriteLine(MeasurementEnvironment.SlowTick($"{name}/UDP-{profile}; tick {server.Tick}, warmup {!measuring}", started, elapsed, counters));
                        }
                        (measuring ? steadyTimes : coldTimes).Add(elapsed);
                        combat?.AfterSimulate();
                        failure ??= combat?.Failure;
                        network.SendUpdates();
                        mostObjects = Math.Max(mostObjects, server.Count);
                        peakAi = Math.Max(peakAi, server.Objects.OfType<CharacterObject>().Count(c => c.Brain.Active && !c.IsDead));
                        peakProjectiles = Math.Max(peakProjectiles, server.Objects.OfType<ProjectileObject>().Count());
                        peakEffects = Math.Max(peakEffects, server.Objects.Count(o => InterestMeasure.Classify(o) is 2 or 3));
                        if (measuring) { interestSum += network.Sessions.Select(session => session.InterestCount).DefaultIfEmpty(0).Average(); }
                        simulated++;
                    }

                    Frame();
                    failure ??= children.FirstOrDefault(child => child.Exited) is { } gone ? $"{gone.Name} quit: {gone.Reason}" : null;
                    Thread.Sleep(1);
                }

                var measuredSeconds = Math.Max(.001, run.Elapsed.TotalSeconds - warmup);
                var rates = network.Sessions.Select(session => (session.BytesSent - bytes.GetValueOrDefault(session.Id)) / measuredSeconds).ToArray();
                var rate = rates.Length > 0 ? rates.Average() : 0;
                Console.WriteLine(Invariant($"{name,-26} {server.Count,7}  {changed,6:0.00} {children.Max(child => child.LoadSeconds.GetValueOrDefault(world)),6:0.00}  {rate,24:0}  {network.Sessions.Sum(session => session.Refused) - refused,7}"));
                steadyTimes.Sort(); coldTimes.Sort();
                if (!measuring || steadyTimes.Count == 0) { failure ??= "нет установившихся тиков"; }
                Console.WriteLine(Invariant($"  ticks {simulated}, warmup {warmup:0.###} s, steady {steadyTimes.Count}; mean {(steadyTimes.Count > 0 ? steadyTimes.Average() : 0):0.###} ms, p95 {(steadyTimes.Count > 0 ? TickMeasure.Percentile(steadyTimes.ToArray(), .95) : 0):0.###}, max {steadyTimes.LastOrDefault():0.###}; cold max {coldTimes.LastOrDefault():0.###}; peak {mostObjects} objects, AI {peakAi}, projectiles {peakProjectiles}, effects {peakEffects}; mean PVS set {interestSum / Math.Max(1, steadyTimes.Count):0.0}; clients bytes/s {string.Join('/', rates.Select(r => r.ToString("0", CultureInfo.InvariantCulture)))}")
                    + (combat is null ? "" : "; " + combat.Summary()));
                Console.WriteLine(TrafficLine(network, traffic, measuredSeconds));
                Console.WriteLine(interestMeasure.Summary());
                if (failure is not null)
                {
                    break;
                }
            }
        }
        finally
        {
            var players = network.Sessions.Select(session => session.Player).OfType<Player>().ToList();
            Console.WriteLine();
            Console.WriteLine(Invariant($"digests (#101): {network.Sessions.Sum(session => session.DigestsMatched)} matched, {network.Sessions.Sum(session => session.Resyncs)} resyncs"));
            if (players.Count > 0)
            {
                var frames = Enumerable.Range(0, 4).Select(k => players.Sum(player => (long)player.FramesPerTick[k])).ToArray();
                Console.WriteLine(Invariant($"records: {players.Sum(player => player.CutRecords)} cut by the budget, {players.Sum(player => player.CutMilliseconds)} ms off them; the most a client held undeclared {players.Max(player => player.MostBehind)} ms"));
                Console.WriteLine(FramesLine(frames, players.Sum(player => (long)player.HeldTicks), holds));
            }

            foreach (var child in children)
            {
                Console.WriteLine(child.Measured is { } m
                    ? Invariant($"{child.Name}: clock depth {m.Depth:0.00} on average, dry {m.Starved} times, jitter {m.Jitter * 1000:0.0} ms; prediction {m.Checks} checks, {m.Misses} missed; {m.Impact} server impact, {m.Combat} own combat, {m.Touching} near player, {m.NpcContact} near NPC, {m.Unclassified} unclassified; non-player-contact {(m.Misses - m.Touching) * 60 / Math.Max(1, watch.Elapsed.TotalSeconds):0.0} a minute, the largest {m.LargestMiss:0.###}, on average {(m.Misses > m.Touching ? m.MissSum / (m.Misses - m.Touching) : 0):0.###}; camera outside the eye's PVS in {m.Outside} of {m.CameraFrames} frames")
                    : $"{child.Name}: no measurements");
            }

            network.Shutdown("The check is over.");
            foreach (var child in children)
            {
                child.Finish();
            }
        }

        Console.WriteLine(Invariant($"{watch.Elapsed.TotalSeconds:0.0} s; messages: ") + (log.Count == 0 ? "none" : string.Join("; ", log.Select(pair => Invariant($"{pair.Key} x{pair.Value}")))));
        if (failure is not null)
        {
            Console.WriteLine($"FAIL {failure}");
        }

        return failure is null ? 0 : 1;

        void Frame()
        {
            network.ReceiveAll();
            network.SendUpdates();
            foreach (var child in children)
            {
                while (child.Lines.TryDequeue(out var line))
                {
                    child.Take(line, [], []);
                }
            }
        }

        string? Wait(Func<bool> done)
        {
            var wait = Stopwatch.StartNew();
            while (!done())
            {
                if (children.FirstOrDefault(child => child.Exited) is { } gone)
                {
                    return $"{gone.Name} quit: {gone.Reason}";
                }

                if (wait.Elapsed > NetPatience * 4)
                {
                    return "timed out loading: " + string.Join(", ", children.Select(child => child.ToString()));
                }

                Frame();
                Thread.Sleep(1);
            }

            return null;
        }
    }

    // A client's bytes a second by kind over the measured run (#22), on average over the clients:
    // object records — changes of the core, of the class state, new and returning objects whole,
    // deletions —, one-off sounds, messages to objects and client classes, the registry, the rest.
    private static string TrafficLine(ServerNetwork network, Dictionary<int, TrafficBytes> from, double seconds)
    {
        var runs = network.Sessions.Select(session => session.Traffic - from.GetValueOrDefault(session.Id)).ToArray();
        double Rate(Func<TrafficBytes, long> kind) => runs.Length == 0 ? 0 : runs.Average(run => (double)kind(run)) / seconds;
        return Invariant($"  bytes/s a client by kind: records {Rate(run => run.Records):0} (core {Rate(run => run.Core):0}, state {Rate(run => run.State):0}, whole {Rate(run => run.Whole):0}, deletions {Rate(run => run.Deletions):0}); sounds {Rate(run => run.Sounds):0}; messages {Rate(run => run.Messages):0}; registry {Rate(run => run.Registry):0}; other {Rate(run => run.Other):0}; built {Rate(run => run.Total):0}");
    }

    /// <summary>What a joined client measured, cumulative, as its M line says.</summary>
    private sealed record JoinMeasure(double Depth, int Starved, double Jitter, int Checks, int Misses, double LargestMiss, double MissSum, int CameraFrames, int Outside, int Touching, int Impact, int Combat, int NpcContact, int Unclassified);

    // A measuring client's gauges, frame by frame.
    private sealed class JoinGauge
    {
        private WorldVisibility? _visibility;
        private int _world = -1;
        private long _depthSum;
        private long _depthSamples;
        private int _touching;
        private int _impact;
        private int _combat;
        private int _npcContact;
        private int _unclassified;
        private float _largest;
        private double _missSum;
        private int _cameraFrames;
        private int _outside;

        public void Check(in PredictionCheck check, PredictionMissKind kind)
        {
            switch (kind)
            {
                case PredictionMissKind.Impact: _impact++; break;
                case PredictionMissKind.Combat: _combat++; break;
                case PredictionMissKind.PlayerContact: _touching++; break;
                case PredictionMissKind.NpcContact: _npcContact++; break;
                default: _unclassified++; break;
            }
            if (kind != PredictionMissKind.PlayerContact)
            { _largest = Math.Max(_largest, check.Distance); _missSum += check.Distance; }
        }

        public void Frame(ClientWorld world, NetworkClock? clock)
        {
            if (clock is not null)
            {
                _depthSum += clock.TargetDepth;
                _depthSamples++;
            }

            if (_world != world.WorldNumber)
            {
                _world = world.WorldNumber;
                _visibility = WorldVisibility.Of(world.Files?.GetWorld(world.WorldName) is { Models.Count: > 0 } file ? file.Models[0] : null);
            }

            // The camera of the character the client plays against the PVS of its eye, as the server
            // takes it: the copy's place and its head (the server's 0x20).
            if (_visibility is null || !world.TryGetCamera(out var camera) || world[world.PlayerObject] is not { } own || own.State.Length != Unsafe.SizeOf<CharacterState>())
            {
                return;
            }

            var state = MemoryMarshal.Read<CharacterState>(own.State);
            var head = (own.Core.Flags & CharacterFlags.Crouching) != 0 ? state.CameraCrouchHead : state.CameraStandHead;
            var eye = _visibility.LeafOf(own.WorldMatrix.Translation + head);
            var seen = _visibility.LeafOf(camera.Matrix.Translation);
            if (eye > 0 && seen > 0)
            {
                _cameraFrames++;
                _outside += WorldVisibility.Sees(_visibility.Row(eye), seen) ? 0 : 1;
            }
        }

        public string Line(ClientWorld world, NetworkClock? clock) => Invariant(
            $"M {(_depthSamples == 0 ? 0 : _depthSum / (double)_depthSamples):0.###} {clock?.Starved ?? 0} {clock?.Jitter ?? 0:0.######} {world.Prediction.Checks} {world.Prediction.Misses} {_largest:0.###} {_missSum:0.###} {_cameraFrames} {_outside} {_touching} {_impact} {_combat} {_npcContact} {_unclassified}");
    }
}
