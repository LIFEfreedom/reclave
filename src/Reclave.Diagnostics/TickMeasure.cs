using System.Diagnostics;
using System.Globalization;
using Reclave.Engine.Server;
using Reclave.Game.Server;
using Reclave.Diagnostics;

namespace Reclave.Diagnostics;

/// <summary>Только Simulate: сбор статистики и сценарные действия находятся вне секундомера.</summary>
internal sealed class TickMeasure : IDisposable
{
    private readonly string name;
    private readonly bool enabled;
    private readonly int warmup;
    private readonly List<double> _times = [];
    private int _ai, _projectiles, _effects;

    public TickMeasure(string name, bool enabled = true, int warmup = 100)
    {
        this.name = name; this.enabled = enabled; this.warmup = warmup;
        if (enabled) { Console.WriteLine(MeasurementEnvironment.Header() + "; scenario " + name); }
    }

    public void Simulate(ServerWorld world)
    {
        if (!enabled) { world.Simulate(); return; }
        var tick = world.Tick;
        var counters = MeasurementEnvironment.Counters();
        var started = Stopwatch.GetTimestamp();
        world.Simulate();
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (world.Tick == tick) { return; }
        if (elapsed > 50)
        {
            Console.WriteLine(MeasurementEnvironment.SlowTick($"{name}; sample {_times.Count}, tick {world.Tick}", started, elapsed, counters));
        }
        _times.Add(elapsed);
        _ai = Math.Max(_ai, world.Objects.OfType<CharacterObject>().Count(c => c.Brain.Active && !c.IsDead));
        _projectiles = Math.Max(_projectiles, world.Objects.OfType<ProjectileObject>().Count());
        _effects = Math.Max(_effects, world.Objects.Count(o => InterestMeasure.Classify(o) is 2 or 3));
    }

    public void Dispose()
    {
        if (!enabled) { return; }
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"tick-measure: {name}; warmup {warmup}; peaks AI {_ai}, projectiles {_projectiles}, effects {_effects}; server-only, no resolution/vsync"));
        Print("cold", _times.Take(warmup).ToArray());
        Print("steady", _times.Skip(warmup).ToArray());
    }

    internal static double Percentile(double[] sorted, double rank) => sorted[Math.Clamp((int)Math.Ceiling(rank * sorted.Length) - 1, 0, sorted.Length - 1)];

    private static void Print(string phase, double[] values)
    {
        if (values.Length == 0) { Console.WriteLine($"  {phase}: samples 0"); return; }
        Array.Sort(values);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"  {phase}: samples {values.Length}, mean {values.Average():0.###}, p95 {Percentile(values, .95):0.###}, max {values[^1]:0.###} ms; over50 {values.Count(t => t > 50)}"));
    }
}
