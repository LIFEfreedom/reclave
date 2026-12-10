using System.Globalization;
using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Transport;
using Xunit;
using Xunit.Abstractions;

namespace Reclave.Engine.Tests;

/// <summary>
/// Steps of a remote player's character on a bad line (archive #21; docs/decisions.md, «Выбрано
/// пользователем» 27): records that come in bunches move the player's object 0 frames one tick and 2
/// the next, and the others see it stand and rush. The server keeps one frame of a bunch back
/// (<see cref="Player.HoldsBack"/>). Measured by <see cref="RemoteWalk"/> with the link profiles of
/// <c>xdfdump net-measure</c>: the server's frames a tick (<see cref="Player.FramesPerTick"/>), the
/// watcher's frames (<see cref="StepGauge"/>), how much later the walker's input is and its prediction.
/// </summary>
public sealed class RemoteStepsTests(ITestOutputHelper output)
{
    // The link profiles of xdfdump net-measure (stage 4, step 10), both ways each.
    internal static readonly LinkProfile Lan = new() { Latency = 0.001 };
    internal static readonly LinkProfile City = new() { Latency = 0.08, Jitter = 0.04, StallChance = 0.01, StallSeconds = 0.3 };
    internal static readonly LinkProfile Far = new() { Latency = 0.15, Jitter = 0.06 };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RecordsInBunchesMoveTheObjectAFrameATickAndNoFrameWaitsLongerThanOne(bool holds)
    {
        // Two frames of records every other tick, as a line that holds them back and lets them go
        // together: the original's rule moves the object 0 and 2 frames by turns; the hold keeps one
        // back and moves it one a tick — never keeping more than the one.
        using var game = GamePlay.In([]);
        var player = SlotOf(game);
        player.HoldsBack = holds;
        var before = player.FramesPerTick.ToArray();
        var frame = new ControlFrame();
        var most = 0;
        for (var tick = 0; tick < 40; tick++)
        {
            if (tick % 2 == 1)
            {
                Feed(player, 4, 25);
            }

            game.Harness.Frame();
            most = Math.Max(most, player.Queue.FramesReady(frame, Player.MaxFramesPerTick));
        }

        var frames = player.FramesPerTick.Select((count, k) => count - before[k]).ToArray();
        if (holds)
        {
            // The first bunch: one frame now, one kept for the tick the line brings nothing in.
            Assert.True(frames[0] <= 1 && frames[2] == 0 && frames[1] >= 38, string.Join("/", frames));
            Assert.Equal(1, most);
            Assert.InRange(player.HeldTicks, 19, 20);
        }
        else
        {
            Assert.True(frames[0] >= 19 && frames[2] >= 19, string.Join("/", frames));
            Assert.Equal(0, most);
            Assert.Equal(0, player.HeldTicks);
        }
    }

    [Fact]
    public void AFrameKeptBackThatNobodyNeedsGoesAfterReleaseTicks()
    {
        // One bunch, then a frame a tick: the frame kept back covers nothing, so after ReleaseTicks
        // ticks it goes with the tick's own — one tick of two frames — and the input is on time again.
        using var game = GamePlay.In([]);
        var player = SlotOf(game);
        Feed(player, 2, 50);
        game.Harness.Frame();
        var before = player.FramesPerTick.ToArray();
        for (var tick = 0; tick < Player.ReleaseTicks + 20; tick++)
        {
            Feed(player, 1, 50);
            game.Harness.Frame();
        }

        var frames = player.FramesPerTick.Select((count, k) => count - before[k]).ToArray();
        Assert.Equal(1, player.Releases);
        Assert.Equal(Player.ReleaseTicks, player.HeldTicks);
        Assert.Equal([0, Player.ReleaseTicks + 19, 1, 0], frames);
        Assert.Equal(0, player.Queue.FramesReady(new ControlFrame(), Player.MaxFramesPerTick));
    }

    [Fact]
    public void FramesReadyCountsWhatTheTicksTakeFramesWouldTake()
    {
        var random = new Random(5);
        for (var trial = 0; trial < 200; trial++)
        {
            var queue = new ControlQueue { Remainder = -random.Next(0, 50) };
            var copy = new ControlQueue { Remainder = queue.Remainder };
            for (var i = random.Next(0, 20); i > 0; i--)
            {
                var record = ControlRecord.Move(Vector3.UnitX);
                record.Time = (byte)random.Next(0, 120);
                queue.Append(record);
                copy.Append(record);
            }

            var ready = queue.FramesReady(new ControlFrame(), Player.MaxFramesPerTick);
            var taken = 0;
            var frame = new ControlFrame();
            while (taken < Player.MaxFramesPerTick && copy.Milliseconds + copy.Remainder > ControlQueue.FrameMs)
            {
                copy.TakeFrame(frame);
                taken++;
            }

            Assert.Equal(taken, ready);
        }
    }

    private static Player SlotOf(GamePlay game) => game.Server.PlayerOf(game.Session.ClientId)!;

    // Records of the move vector straight into the player's queue, as a client's message brings them.
    private static void Feed(Player player, int count, int milliseconds)
    {
        for (var i = 0; i < count; i++)
        {
            var record = ControlRecord.Move(Vector3.UnitX);
            record.Time = (byte)milliseconds;
            player.Receive(record);
        }
    }

    [Theory]
    [InlineData("far", 60, false)]
    [InlineData("far", 144, true)]
    [InlineData("lan", 60, false)]
    [InlineData("lan", 144, true)]
    public void OnAJitteryLineTheHoldMovesTheRemoteCharacterEvenly(string profile, double fps, bool look)
    {
        // "far" (0.15 s, jitter 0.06 s) brings the walker's records in bunches; on "lan" the host's
        // ticks run in its 60 frames a second, up to a frame late, and the records' arrival beats with
        // them. The original's rule moves the walker 0 and 2 frames in a fifth to a third of the ticks,
        // and the watcher sees it stand and rush; the hold leaves at most a few percent.
        var link = profile == "far" ? Far : Lan;
        var original = Seeds(seed => Walk(link, fps, look, holds: false, seed, 15));
        var held = Seeds(seed => Walk(link, fps, look, holds: true, seed, 15));
        output.WriteLine($"{profile} {fps} fps{(look ? " look" : "")}: А {Trial.Summary(original)}");
        output.WriteLine($"{profile} {fps} fps{(look ? " look" : "")}: Б {Trial.Summary(held)}");
        Assert.True(original.Average(t => t.Share(0)) > 0.05 && original.Average(t => t.Gauge.Stands) > 0.05, Trial.Summary(original));
        Assert.All(held, t => Assert.True(t.Share(0) <= 0.03 && t.Gauge.Stands <= 0.03 && t.Gauge.Rushes <= 0.03 && t.Gauge.Spread <= 0.3, Trial.Summary(held)));

        // The price: the walker's input is late by the frame held back, on average well under a tick;
        // a walk whose frames come one a tick anyway keeps none back.
        Assert.All(held, t => Assert.InRange(t.HeldMs, 0, 45));
        Assert.All(held, t => Assert.InRange(t.MostKept, t.Held > 0 ? 1 : 0, 1));
        Assert.Contains(held, t => t.Held > 0);
        Assert.All([.. original, .. held], t => Assert.Equal(0, t.Misses));
    }

    [Fact]
    public void OnALineThatStallsTheHoldLeavesOnlyTheStalls()
    {
        // "city" (0.08 s, jitter 0.04 s, one message in a hundred stalls 0.3 s, a lost packet waiting
        // for its resend): a frame held back covers the jitter, not a stall of six ticks.
        var original = Seeds(seed => Walk(City, 60, false, holds: false, seed, 15));
        var held = Seeds(seed => Walk(City, 60, false, holds: true, seed, 15));
        output.WriteLine($"city 60 fps: А {Trial.Summary(original)}");
        output.WriteLine($"city 60 fps: Б {Trial.Summary(held)}");
        Assert.True(held.Average(t => t.Share(0)) < original.Average(t => t.Share(0)) * 0.6, $"{Trial.Summary(original)} / {Trial.Summary(held)}");
        Assert.True(held.Average(t => t.Gauge.Rushes) < original.Average(t => t.Gauge.Rushes) * 0.5, $"{Trial.Summary(original)} / {Trial.Summary(held)}");
        Assert.All(held, t => Assert.InRange(t.HeldMs, 0.5, 45));

        // A stall's bunch can hold more frames than a tick takes (MaxFramesPerTick); what the
        // original's rule leaves of it waits as before, and the hold keeps one more at most.
        Assert.All(held.Zip(original), pair => Assert.InRange(pair.First.MostKept, 1, pair.Second.MostKept + 1));
        Assert.All([.. original, .. held], t => Assert.Equal(0, t.Misses));
    }

    [Fact]
    public void ARegularLineKeepsTheOriginalsTimingWithoutHolding()
    {
        // A host that ticks on time (a dedicated server's clock, net-measure's loop) and a LAN: a frame
        // a tick already, so the hold never keeps one back and the input is as late as the original's.
        foreach (var (fps, look) in ((double, bool)[])[(60, true), (144, true), (1000, false)])
        {
            var original = Seeds(seed => Walk(Lan, fps, look, holds: false, seed, 15, hostFps: 1000));
            var held = Seeds(seed => Walk(Lan, fps, look, holds: true, seed, 15, hostFps: 1000));
            output.WriteLine($"lan, the host on time, {fps} fps{(look ? " look" : "")}: Б {Trial.Summary(held)}");
            Assert.All(held, t => Assert.Equal(0, t.Held));
            Assert.Equal(original.Select(t => t.Frames), held.Select(t => t.Frames));
            Assert.All(held, t => Assert.Equal(0, t.Frames[0]));
        }
    }

    private static List<Trial> Seeds(Func<int, Trial> walk) => [.. Enumerable.Range(1, 3).Select(walk)];

    /// <summary>A walk of <paramref name="seconds"/> after two to set off, measured.</summary>
    internal static Trial Walk(LinkProfile link, double fps, bool look, bool holds, int seed, double seconds, double hostFps = 60)
    {
        using var walk = RemoteWalk.Over(link, walkerFps: fps, hostFps: hostFps, seed: seed);
        return Walk(walk, look, holds, seconds);
    }

    internal static Trial Walk(RemoteWalk walk, bool look, bool holds, double seconds)
    {
        walk.WalkerPlayer.HoldsBack = holds;
        var gauge = new StepGauge();
        walk.WatcherFrame = length =>
        {
            var world = walk.Watcher.World;
            if (world[walk.Walker.World.PlayerObject] is { } copy)
            {
                gauge.Frame(world.InterpolatedMatrix(copy).Translation, length);
            }
        };
        walk.Walker.Input.SetMove(Vector3.UnitX);
        walk.Walker.Looks = look;
        walk.Run(2);
        var player = walk.WalkerPlayer;
        var frames = player.FramesPerTick.ToArray();
        var (held, tick) = (player.HeldTicks, walk.Server.Tick);
        var prediction = walk.Walker.World.Prediction;
        var (checks, misses) = (prediction.Checks, prediction.Misses);
        var kept = new ControlFrame();
        var (most, piled) = (0, 0);
        walk.Ticked = () =>
        {
            var ready = player.Queue.FramesReady(kept, Player.MaxFramesPerTick);
            most = Math.Max(most, ready);
            piled += ready > 1 ? 1 : 0;
        };
        gauge.Start();
        walk.Run(seconds);
        return new Trial(
            [.. player.FramesPerTick.Select((count, k) => count - frames[k])],
            gauge,
            player.HeldTicks - held,
            walk.Server.Tick - tick,
            prediction.Checks - checks,
            prediction.Misses - misses,
            most,
            piled);
    }
}

/// <summary>
/// What a measured walk gave: the server's frames a tick, the watcher's frames, the ticks a frame was
/// held back, the walker's prediction, the most frames a tick left ready in the walker's queue, and
/// the ticks that left more than one.
/// </summary>
internal sealed record Trial(int[] Frames, StepGauge Gauge, int Held, int Ticks, int Checks, int Misses, int MostKept, int Piled)
{
    public double Share(int frames) => Frames[frames] / (double)Math.Max(1, Frames.Sum());

    /// <summary>The share of ticks that left more than one frame ready.</summary>
    public double PiledShare => Piled / (double)Math.Max(1, Ticks);

    /// <summary>Ms the hold added to the walker's input on average.</summary>
    public double HeldMs => Held * 50.0 / Math.Max(1, Ticks);

    public static string Summary(IReadOnlyList<Trial> trials) => string.Create(CultureInfo.InvariantCulture,
        $"frames a tick 0/1/2/3+ {Mean(trials, t => t.Share(0)) * 100:0.0}/{Mean(trials, t => t.Share(1)) * 100:0.0}/{Mean(trials, t => t.Share(2)) * 100:0.0}/{Mean(trials, t => t.Share(3)) * 100:0.0} % (zero ticks {trials.Min(t => t.Share(0)) * 100:0.0}..{trials.Max(t => t.Share(0)) * 100:0.0}); "
        + $"watcher stands {Mean(trials, t => t.Gauge.Stands) * 100:0.0} %, rushes {Mean(trials, t => t.Gauge.Rushes) * 100:0.0} %, spread {Mean(trials, t => t.Gauge.Spread):0.00} (max {trials.Max(t => t.Gauge.Spread):0.00}); "
        + $"held {Mean(trials, t => t.HeldMs):0.0} ms on average (max {trials.Max(t => t.HeldMs):0.0}); prediction {trials.Sum(t => t.Misses)} misses of {trials.Sum(t => t.Checks)}");

    private static double Mean(IReadOnlyList<Trial> trials, Func<Trial, double> value) => trials.Average(value);
}

/// <summary>
/// How evenly a frame shows a walking character move: the speed of each frame against the mean —
/// the share of frames it stands (under half), rushes (over one and a half) and the spread.
/// </summary>
internal sealed class StepGauge
{
    private readonly List<double> _speeds = [];
    private Vector3? _last;
    private bool _on;

    public void Start()
    {
        _on = true;
        _speeds.Clear();
    }

    public void Frame(Vector3 at, double seconds)
    {
        var flat = new Vector3(at.X, at.Y, 0);
        if (_on && _last is { } last && seconds > 0)
        {
            _speeds.Add(Vector3.Distance(flat, last) / seconds);
        }

        _last = flat;
    }

    public int Frames => _speeds.Count;

    public double Mean => _speeds.Count == 0 ? 0 : _speeds.Average();

    /// <summary>Share of frames whose speed is under half the mean.</summary>
    public double Stands => Share(speed => speed < Mean * 0.5);

    /// <summary>Share of frames whose speed is over one and a half of the mean.</summary>
    public double Rushes => Share(speed => speed > Mean * 1.5);

    /// <summary>The spread of the speeds against the mean (coefficient of variation).</summary>
    public double Spread
    {
        get
        {
            var mean = Mean;
            return mean == 0 ? 0 : Math.Sqrt(_speeds.Average(speed => (speed - mean) * (speed - mean))) / mean;
        }
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"watcher {Frames} frames at {Mean:0.0} u/s: stands {Stands * 100:0.0} %, rushes {Rushes * 100:0.0} %, spread {Spread:0.00}");

    private double Share(Func<double, bool> which) => _speeds.Count == 0 ? 0 : _speeds.Count(which) / (double)_speeds.Count;
}
