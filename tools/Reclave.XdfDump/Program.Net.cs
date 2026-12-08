using System.Collections.Concurrent;
using Reclave.Diagnostics;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Protocol;
using Reclave.Transport;
using Reclave.Transport.LiteNetLib;

namespace Reclave.XdfDump;

/// <summary>
/// The chain over UDP between processes (docs/plans/stage-4-network.md, step 9): this process is a
/// host — a server and its own client through the in-memory queue — that listens on the loopback
/// address and starts N copies of itself as <c>net-join</c> clients. Every world goes in one session,
/// through world changes. The server writes the digest of what each client will hold after each
/// update (<see cref="UpdateDigest"/>), every client — the host's and the joined — the digest of what it
/// holds once it applied one; the joined write theirs to their output. Equal digests by client, world
/// and update mean each client holds exactly what the server sent it, over the queue and over UDP alike
/// (Р3). Without a spoiled link the server waits for every client each tick; with one it runs in real
/// time and waits every ten ticks.
/// </summary>
internal static partial class Program
{
    // How long a check waits for its clients before it calls them lost.
    private static readonly TimeSpan NetPatience = TimeSpan.FromSeconds(30);

    private static int NetCheck(string sbz1, string[] options)
    {
        var ticks = 100;
        var link = false;
        var character = false;
        var fight = false;
        var emit = false;
        var presentation = false;
        var effects = false;
        string? cutscene = null;
        var interest = InterestMode.Pvs;
        var clientCount = 1;
        string? only = null;
        for (var i = 0; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--presentation": presentation = true; break;
                case "--effects": effects = true; interest = InterestMode.All; break;
                case "--cutscene" when i + 1 < options.Length: cutscene = options[++i]; break;
                case "--ticks" when i + 1 < options.Length:
                    ticks = int.Parse(options[++i], CultureInfo.InvariantCulture);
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
                case "--no-pvs":
                    interest = InterestMode.All;
                    break;
                case "--world" when i + 1 < options.Length:
                    only = options[++i].Replace('\\', '/');
                    break;
                case "--clients" when i + 1 < options.Length:
                    clientCount = Math.Clamp(int.Parse(options[++i], CultureInfo.InvariantCulture), 1, 15);
                    break;
                default:
                    return Fail(Usage);
            }
        }

        var root = Path.Combine(sbz1, "Worlds");
        var names = Directory.EnumerateFiles(root, "*.xw", SearchOption.AllDirectories)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(path => Path.ChangeExtension(Path.GetRelativePath(root, path), null))
            .Where(name => only is null || name.Replace('\\', '/').Equals(only, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (names.Count == 0)
        {
            return Fail($"No world {only} under {root}.");
        }

        var watch = Stopwatch.StartNew();
        var files = new ResourceManager(sbz1, TemplateLibrary.Load(sbz1));
        var serverClasses = new ServerClassRegistry();
        GameServerClasses.Register(serverClasses);
        serverClasses.Register(DebugProbe.ClassId, static () => new DebugProbe());
        var clientClasses = new ClientClassRegistry();
        GameClientClasses.Register(clientClasses);
        var log = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var server = new ServerWorld(serverClasses, files) { Log = line => Count(log, line) };
        using var network = new ServerNetwork(server, new ServerNetworkOptions { Schema = Schema, LoadingWait = NetPatience, Interest = interest });
        var written = new Dictionary<(int Client, int World, int Update), UpdateDigestRecord>();
        var matched = new Dictionary<int, int>();
        network.UpdateWritten = record => written[(record.Client, record.World, record.Update)] = record;
        var loopback = new LoopbackListener();
        network.AddListener(loopback, trusted: true);
        var udp = new LiteNetLibListener(0, IPAddress.Loopback);
        network.AddListener(udp);

        // The host's own client, through the queue.
        var hostWorld = new ClientWorld(clientClasses, files) { Log = line => Count(log, line) };
        var host = new ServerSession(loopback.Connect(), hostWorld, new ClientSessionOptions { Build = "xdfdump", Schema = Schema, Variables = [new("NAME", "host")] });
        string? mismatch = null;
        var hostReported = new HostReports();
        hostWorld.UpdateApplied = record =>
        {
            mismatch ??= Match(written, matched, record with { Client = host.ClientId }, hostReported);
            if (effects) { mismatch ??= EffectsCheck.Check(hostWorld); }
        };
        host.Start();

        // The joined clients: copies of this program, started where the end of the check finishes them.
        var children = new List<Joined>();
        var clock = Stopwatch.StartNew();
        FightCheck? fightCheck = null;
        EmitCheck? emitCheck = null;
        int failed = 0, worlds = 0, digests = 0;
        try
        {
            for (var i = 0; i < clientCount; i++)
            {
                var arguments = new List<string> { "net-join", sbz1, Invariant($"127.0.0.1:{udp.Port}"), "--name", Invariant($"join{i}") };
                if (link)
                {
                    arguments.Add("--link");
                }

                if (character)
                {
                    arguments.Add("--character");
                }
                if (effects) { arguments.Add("--effects"); }

                children.Add(Joined.Start(arguments));
            }

            foreach (var name in names)
            {
                var before = matched.Values.Sum();
                server.RequestWorldChange(name);
                var world = server.WorldNumber;

                // Everyone loads the world and enters the game.
                mismatch = Pump(() => host.State == SessionState.InGame && host.World.WorldNumber == world && children.All(child => child.InGame(world)), "entering the game");
                if (mismatch is null)
                {
                    Tick();
                }

                var goals = new List<Vector3>();
                var probe = mismatch is null && !character && !fight && !emit && !presentation && !effects && cutscene is null ? StartProbe(server, goals) : null;
                fightCheck = fight && mismatch is null
                    ? new FightCheck(server, EmitRider(server))
                    : null;
                emitCheck = emit && mismatch is null
                    ? new EmitCheck(server, EmitRider(server))
                    : null;
                var presentationCheck = presentation && mismatch is null ? new PresentationCheck(server) : null;
                var cutsceneCheck = cutscene is not null && mismatch is null ? new CutsceneCheck(server, cutscene) : null;
                var effectsCheck = effects && mismatch is null ? new EffectsCheck(server) : null;
                var total = Math.Max(Math.Max(ticks, (2 * goals.Count) + 20),
                    Math.Max(fightCheck?.RequiredTicks ?? 0, emitCheck?.RequiredTicks ?? 0));
                total = Math.Max(total, Math.Max(presentationCheck is null ? 0 : PresentationCheck.RequiredTicks, cutsceneCheck is null ? 0 : CutsceneCheck.RequiredTicks));
                if (effectsCheck is not null) { total = Math.Max(total, EffectsCheck.RequiredTicks); }
                for (var tick = 0; tick < total && mismatch is null; tick++)
                {
                    if (probe is not null && server[probe.Index] == probe && goals.Count > 0)
                    {
                        probe.Goal = goals[tick / 2 % goals.Count];
                    }

                    presentationCheck?.Step();
                    effectsCheck?.Step();
                    Tick();
                    cutsceneCheck?.Step();
                    if (link)
                    {
                        // Real time, a tick each 0.05 s; every ten ticks the clients catch up.
                        while (clock.Elapsed.TotalSeconds < 0.05)
                        {
                            Frame();
                            Thread.Sleep(1);
                        }

                        clock.Restart();
                        if (tick % CheckEvery == CheckEvery - 1)
                        {
                            mismatch = CatchUp();
                        }
                    }
                    else
                    {
                        mismatch = CatchUp();
                    }
                }

                mismatch ??= cutsceneCheck?.Failure;
                mismatch ??= presentationCheck?.Failure;
                mismatch ??= CatchUp() ?? Missing(world) ?? emitCheck?.Failure;
                mismatch ??= fightCheck?.Ranged.Failure;
                if (fightCheck is not null && fightCheck.Ranged.Completed != fightCheck.Ranged.Cases)
                {
                    mismatch ??= fightCheck.Ranged.Summary();
                }
                fightCheck?.Ranged.Dispose();
                worlds++;
                var worldDigests = matched.Values.Sum() - before;
                digests += worldDigests;
                var bytes = network.Sessions.Where(session => session.Id != host.ClientId).Select(session => session.BytesSent).DefaultIfEmpty(0).Average();
                if (mismatch is not null)
                {
                    failed++;
                    Console.WriteLine($"FAIL {name}: {mismatch}");
                    if (children.Any(child => child.Exited) || host.State == SessionState.Closed)
                    {
                        break;
                    }

                    mismatch = null;
                }
                else
                {
                    Console.WriteLine(Invariant($"{name,-32} {server.Count,5} objects, {worldDigests,5} digests matched, {bytes,10:0} bytes a joined client so far") +
                        (character ? Invariant($", prediction {children.Sum(child => child.Checks)} checks, {children.Sum(child => child.Misses)} missed") : "") +
                        (fightCheck is null ? "" : ", " + fightCheck.Summary()) +
                        (emitCheck is null ? "" : ", " + emitCheck.Summary()));
                }
            }
        }
        finally
        {
            network.Shutdown("The check is over.");
            foreach (var child in children)
            {
                child.Finish();
            }
        }

        Console.WriteLine(Invariant($"{worlds} worlds, {failed} failed; {digests} digests matched for {clientCount} joined clients and the host's; {watch.Elapsed.TotalSeconds:0.0} s"));
        if (effects) { Console.WriteLine($"effects: {children.Sum(child => child.EffectChecks)} local-object checks on UDP clients"); }
        if (character)
        {
            Console.WriteLine(Invariant($"prediction: {children.Sum(child => child.Checks)} checks, {children.Sum(child => child.Misses)} missed; {children.Sum(child => child.Impact)} server impact, {children.Sum(child => child.Combat)} own combat, {children.Sum(child => child.Touching)} near another player, {children.Sum(child => child.NpcContact)} near NPC, {children.Sum(child => child.Unclassified)} unclassified"));
        }

        Console.WriteLine("messages: " + (log.Count == 0 ? "none" : string.Join("; ", log.Select(pair => Invariant($"{pair.Key} x{pair.Value}")))));
        foreach (var child in children.Where(child => child.Errors.Count > 0))
        {
            Console.WriteLine($"{child.Name}: {string.Join("; ", child.Errors)}");
        }

        return failed == 0 ? 0 : 1;

        // One frame of the host: the server reads, sends; its client applies; the joined clients' lines are taken.
        void Frame()
        {
            network.ReceiveAll();
            network.SendUpdates();
            host.ReceiveAll(new LocalClock());
            foreach (var child in children)
            {
                while (child.Lines.TryDequeue(out var line))
                {
                    mismatch ??= child.Take(line, written, matched);
                }
            }
        }

        void Tick()
        {
            network.ReceiveAll();
            fightCheck?.BeforeSimulate();
            emitCheck?.BeforeSimulate();
            server.Simulate();
            fightCheck?.Step();
            emitCheck?.AfterSimulate();
            network.SendUpdates();
            Frame();
        }

        // Frames until `done`, a millisecond apart; why not, when it does not come in time.
        string? Pump(Func<bool> done, string what)
        {
            var wait = Stopwatch.StartNew();
            while (mismatch is null && !done())
            {
                if (children.FirstOrDefault(child => child.Exited) is { } gone)
                {
                    return $"{gone.Name} quit: {gone.Reason}";
                }

                if (host.State == SessionState.Closed)
                {
                    return $"the host's client closed: {host.CloseReason}";
                }

                if (wait.Elapsed > NetPatience)
                {
                    return $"timed out {what}: " + string.Join(", ", children.Select(child => child.ToString()));
                }

                Frame();
                Thread.Yield();
            }

            return mismatch;
        }

        // Every client applied the server's last update for it.
        string? CatchUp() => Pump(
            () => host.World.ServerTick == server.Tick && children.All(child => child.LastTick >= server.Tick || !child.InGame(server.WorldNumber)),
            Invariant($"tick {server.Tick}"));

        // Updates the server wrote that a client never reported.
        string? Missing(int world)
        {
            var reported = children.Select(child => (child.Client, child.Reported)).Append((host.ClientId, hostReported.Count)).ToList();
            foreach (var (client, count) in reported)
            {
                var sent = written.Keys.Count(key => key.Client == client && key.World == world);
                var got = count.GetValueOrDefault(world);
                if (got != sent)
                {
                    return Invariant($"client {client} applied {got} updates of world {world}, the server wrote {sent}");
                }
            }

            return null;
        }
    }

    // A client's digest against the server's for the same update.
    private static string? Match(Dictionary<(int Client, int World, int Update), UpdateDigestRecord> written, Dictionary<int, int> matched, UpdateDigestRecord record, HostReports reported)
    {
        reported.Count[record.World] = reported.Count.GetValueOrDefault(record.World) + 1;
        if (!written.TryGetValue((record.Client, record.World, record.Update), out var sent))
        {
            return Invariant($"client {record.Client} applied update {record.Update} of world {record.World}, which the server never wrote");
        }

        if (sent.Digest != record.Digest || sent.Tick != record.Tick)
        {
            return Invariant($"client {record.Client}, world {record.World}, update {record.Update} at tick {record.Tick}: the client holds {record.Digest:X16}, the server sent {sent.Digest:X16} (tick {sent.Tick})");
        }

        matched[record.Client] = matched.GetValueOrDefault(record.Client) + 1;
        return null;
    }

    private static void Count(SortedDictionary<string, int> log, string line)
    {
        var key = line.Length > 60 ? line[..60] : line;
        log[key] = log.GetValueOrDefault(key) + 1;
    }

    /// <summary>
    /// A joined client (<c>net-join</c>): connects over UDP, plays through world changes and writes a
    /// line for each applied update — <c>D client world update tick digest</c> —, <c>S client world
    /// state</c> when its session moves, <c>P checks misses combat touching npc unclassified</c> when its prediction does and <c>Q
    /// reason</c> when the session closes. With --character it walks the checks' walk by the server's
    /// ticks. With --measure (net-measure) it plays in real time over the link of --profile, writes no
    /// digests, and every second <c>M</c> with its clock, prediction and camera (step 10), and <c>L
    /// world seconds</c> when a world took it that long to load.
    /// </summary>
    private static int NetJoin(string sbz1, string[] options)
    {
        if (options.Length == 0)
        {
            return Fail(Usage);
        }

        var server = IPEndPoint.Parse(options[0]);
        var name = "join";
        LinkProfile? link = null;
        var character = false;
        var measure = false;
        var effects = false;
        for (var i = 1; i < options.Length; i++)
        {
            switch (options[i])
            {
                case "--name" when i + 1 < options.Length:
                    name = options[++i];
                    break;
                case "--link":
                    link = ChainLink;
                    break;
                case "--profile" when i + 1 < options.Length:
                    link = Profiles.GetValueOrDefault(options[++i]) ?? throw new FormatException($"No link profile '{options[i]}'.");
                    break;
                case "--character":
                    character = true;
                    break;
                case "--measure":
                    measure = true;
                    break;
                case "--effects": effects = true; break;
                default:
                    return Fail(Usage);
            }
        }

        var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = false };
        var files = new ResourceManager(sbz1);
        var classes = new ClientClassRegistry();
        GameClientClasses.Register(classes);
        var world = new ClientWorld(classes, files) { Log = line => Console.Error.WriteLine($"{name}: {line}") };
        var time = Stopwatch.StartNew();
        using var connector = new LiteNetLibConnector(server);
        IConnection connection = link is not null ? new LinkConditioner(connector.Connection, link, () => time.Elapsed.TotalSeconds, LinkSeed(name)) : connector.Connection;
        using var session = new ServerSession(connection, world, new ClientSessionOptions { Build = "xdfdump", Schema = Schema, Variables = [new("NAME", name)] });
        IClientClock clock = link is not null ? new NetworkClock() : new LocalClock();
        var input = character || measure ? new ControlInput(world.Controls) : null;
        var gauge = measure ? new JoinGauge() : null;
        session.Start();
        var state = (World: -2, State: SessionState.Closed);
        var steered = -1;
        var reported = (Checks: -1, Misses: -1);
        var combat = 0; var touching = 0; var npcContact = 0; var unclassified = 0; var impact = 0;
        world.Prediction.Checked = check =>
        {
            if (check.Distance <= ClientPrediction.MissTolerance) { return; }
            var fighting = PredictionMissClassification.Fighting(world, input?.Buttons ?? 0);
            var kind = ClassifyPredictionMiss(world, check, fighting).Kind;
            switch (kind)
            {
                case PredictionMissKind.Impact: impact++; break;
                case PredictionMissKind.Combat: combat++; break;
                case PredictionMissKind.PlayerContact: touching++; break;
                case PredictionMissKind.NpcContact: npcContact++; break;
                default: unclassified++; break;
            }
            gauge?.Check(check, kind);
        };
        void ReportPrediction()
        {
            var prediction = world.Prediction;
            if ((prediction.Checks, prediction.Misses) == reported) { return; }
            reported = (prediction.Checks, prediction.Misses);
            output.WriteLine(Invariant($"P {reported.Checks} {reported.Misses} {combat} {touching} {npcContact} {unclassified} {impact}"));
        }
        world.UpdateApplied = record =>
        {
            if (!measure) { output.WriteLine(Invariant($"D {session.ClientId} {record.World} {record.Update} {record.Tick} {record.Digest:X16}")); }
            if (effects && EffectsCheck.Active(world))
            {
                var failure = EffectsCheck.Check(world);
                output.WriteLine(failure is null ? $"E {record.World} {record.Update}" : "F " + failure);
            }
            if (input is not null) { ReportPrediction(); }
        };
        var loading = Stopwatch.StartNew();
        var second = 0;
        while (session.State != SessionState.Closed)
        {
            connector.Poll();

            // The input's time: real time when measuring, else the server's two ticks ahead of the
            // last update, so records come as fast as the server ticks.
            var now = measure ? 1 + time.Elapsed.TotalSeconds : 1 + ((world.ServerTick + 2) * (double)TickTime.Seconds);
            if (input is not null)
            {
                input.Paused = session.State != SessionState.InGame || session.ServerPaused;
                if (!input.Paused && world.ServerTick > steered)
                {
                    steered = world.ServerTick;
                    Walk(input, steered, now);
                }

                input.Update(now);
                session.SendControls();
            }

            if (clock is NetworkClock network)
            {
                network.Now = time.Elapsed.TotalSeconds;
            }

            session.ReceiveAll(clock);
            if (clock is NetworkClock applied)
            {
                world.Fraction = applied.Fraction;
            }

            if (input is not null && session.State == SessionState.InGame)
            {
                world.Prediction.Predict(input.PendingMilliseconds(now), now);
                ReportPrediction();

                gauge?.Frame(world, clock as NetworkClock);
            }

            if ((world.WorldNumber, session.State) != state)
            {
                // A new world: one receive may carry it from World to Precache, past Loading.
                if (world.WorldNumber != state.World)
                {
                    loading.Restart();
                }

                if (measure && session.State == SessionState.InGame)
                {
                    output.WriteLine(Invariant($"L {world.WorldNumber} {loading.Elapsed.TotalSeconds:0.###}"));
                }

                state = (world.WorldNumber, session.State);
                output.WriteLine(Invariant($"S {session.ClientId} {world.WorldNumber} {session.State}"));
            }

            if (gauge is not null && (int)time.Elapsed.TotalSeconds > second)
            {
                second = (int)time.Elapsed.TotalSeconds;
                output.WriteLine(gauge.Line(world, clock as NetworkClock));
            }

            output.Flush();
            Thread.Yield();
        }

        output.WriteLine($"Q {session.CloseReason}");
        output.Flush();
        return session.CloseReason?.Contains("The check is over.", StringComparison.Ordinal) == true ? 0 : 1;
    }

    // How many updates of each world the host's client applied.
    private sealed class HostReports
    {
        public Dictionary<int, int> Count { get; } = [];
    }

    // A net-join process as the check sees it, by the lines it writes.
    private sealed class Joined(Process process, string name)
    {
        private readonly Dictionary<int, SessionState> _states = [];

        public string Name => name;

        public ConcurrentQueue<string> Lines { get; } = new();

        public List<string> Errors { get; } = [];

        public int Client { get; private set; } = -1;

        public int LastTick { get; private set; }

        public Dictionary<int, int> Reported { get; } = [];

        public int Checks { get; private set; }

        public int Misses { get; private set; }
        public int Combat { get; private set; }
        public int Touching { get; private set; }
        public int NpcContact { get; private set; }
        public int Unclassified { get; private set; }
        public int Impact { get; private set; }
        public int EffectChecks { get; private set; }

        public bool Exited => process.HasExited;

        /// <summary>Seconds each world took to load, by the server's number of the world (net-measure).</summary>
        public Dictionary<int, double> LoadSeconds { get; } = [];

        /// <summary>The last measurements the client wrote (net-measure).</summary>
        public JoinMeasure? Measured { get; private set; }

        public string? Reason { get; private set; }

        public static Joined Start(List<string> arguments)
        {
            var info = new ProcessStartInfo(Environment.ProcessPath!)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }

            var process = Process.Start(info) ?? throw new InvalidOperationException("Cannot start a joined client.");
            var joined = new Joined(process, arguments[arguments.IndexOf("--name") + 1]);
            process.OutputDataReceived += (_, line) =>
            {
                if (line.Data is { } data)
                {
                    joined.Lines.Enqueue(data);
                }
            };
            process.ErrorDataReceived += (_, line) =>
            {
                if (line.Data is { Length: > 0 } data)
                {
                    lock (joined.Errors)
                    {
                        if (joined.Errors.Count < 5)
                        {
                            joined.Errors.Add(data);
                        }
                    }
                }
            };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return joined;
        }

        public bool InGame(int world) => _states.GetValueOrDefault(world) == SessionState.InGame;

        // One line of the process; why it does not match the server, or null.
        public string? Take(string line, Dictionary<(int Client, int World, int Update), UpdateDigestRecord> written, Dictionary<int, int> matched)
        {
            var parts = line.Split(' ');
            switch (parts[0])
            {
                case "E" when parts.Length == 3: EffectChecks++; return null;
                case "F": return $"{name}: {line[2..]}";
                case "D" when parts.Length == 6:
                    var record = new UpdateDigestRecord(Int(parts[1]), Int(parts[2]), Int(parts[3]), Int(parts[4]), ulong.Parse(parts[5], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                    Client = record.Client;
                    LastTick = record.Tick;
                    var reports = new HostReports();
                    var mismatch = Match(written, matched, record, reports);
                    Reported[record.World] = Reported.GetValueOrDefault(record.World) + 1;
                    return mismatch is null ? null : $"{name}: {mismatch}";
                case "S" when parts.Length == 4:
                    Client = Int(parts[1]);
                    _states[Int(parts[2])] = Enum.Parse<SessionState>(parts[3]);
                    return null;
                case "P" when parts.Length == 8:
                    Checks = Int(parts[1]);
                    Misses = Int(parts[2]);
                    Combat = Int(parts[3]); Touching = Int(parts[4]); NpcContact = Int(parts[5]); Unclassified = Int(parts[6]);
                    Impact = Int(parts[7]);
                    if (Combat + Touching + NpcContact + Unclassified + Impact != Misses) { return $"{name}: prediction classification does not sum to misses"; }
                    return null;
                case "Q":
                    Reason = line.Length > 2 ? line[2..] : "";
                    return null;
                case "L" when parts.Length == 3:
                    LoadSeconds[Int(parts[1])] = Double(parts[2]);
                    return null;
                case "M" when parts.Length == 15:
                    Measured = new JoinMeasure(Double(parts[1]), Int(parts[2]), Double(parts[3]), Int(parts[4]), Int(parts[5]), Double(parts[6]), Double(parts[7]), Int(parts[8]), Int(parts[9]), Int(parts[10]), Int(parts[11]), Int(parts[12]), Int(parts[13]), Int(parts[14]));
                    if (Measured.Touching + Measured.Impact + Measured.Combat + Measured.NpcContact + Measured.Unclassified != Measured.Misses) { return $"{name}: measured classification does not sum to misses"; }
                    return null;
                default:
                    return $"{name} wrote '{line}'";
            }
        }

        // The check is over: the server said so, the process leaves.
        public void Finish()
        {
            if (!process.WaitForExit(5000))
            {
                process.Kill();
            }

            process.Dispose();
        }

        public override string ToString() => Invariant($"{name} (client {Client}) at tick {LastTick}");

        private static int Int(string text) => int.Parse(text, CultureInfo.InvariantCulture);

        private static double Double(string text) => double.Parse(text, CultureInfo.InvariantCulture);
    }
}
