using System.Diagnostics;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game.Server;
using Xunit;
using Xunit.Abstractions;

namespace Reclave.Engine.Tests;

public sealed class EffectStressTests(ITestOutputHelper output)
{
    [Fact]
    public void ANewWaveEveryTickHitsSixtyFourCharactersAndCleansUp()
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(),
            new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld("Waves", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        for (var i = 0; i < 64; i++)
        {
            var angle = i * MathF.Tau / 64;
            var keys = TestWorld.Node("victim", ("CLASSNAME", "Character"),
                ("ORIGIN", FormattableString.Invariant($"{400 * MathF.Cos(angle)},{400 * MathF.Sin(angle)},1")), ("PHYS_WIDTH", "13"),
                ("AI_ACTIVATED", "1"), ("PHYS_NOGRAVITY", "1"));
            var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_HEALTH", "10000"), ("ATTRIB_MAXHEALTH", "10000"));
            rpg.Value = "char";
            keys.Add(rpg);
            world.Create(keys);
        }

        var baseline = world.Count;
        double sum = 0, worst = 0, steadyWorst = 0;
        for (var tick = 0; tick < 100; tick++)
        {
            var started = Stopwatch.GetTimestamp();
            if (tick < 60)
            {
                world.Create(TestWorld.Node("wave", ("CLASSNAME", "StaffShockwave"), ("DURATION", "1"),
                    ("RADIUS", "512"), ("RADIUSGROWTH", "1024"), ("FORCE", "0"), ("DAMAGE", "10,,0.05")));
            }

            world.Simulate();
            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            sum += elapsed;
            worst = Math.Max(worst, elapsed);
            if (tick > 0) steadyWorst = Math.Max(steadyWorst, elapsed);
        }

        Assert.Equal(baseline, world.Count);
        Assert.Equal(64, world.Objects.OfType<CharacterObject>().Count());
        Assert.All(world.Objects.OfType<CharacterObject>(), character => Assert.InRange(character.State.Health, 1, 9999));
        output.WriteLine($"64 characters + a wave each tick: mean {sum / 100:0.###} ms, worst {worst:0.###} ms, worst after first tick {steadyWorst:0.###} ms; all waves removed");
    }

    [Theory]
    [InlineData(256)]
    [InlineData(1024)]
    public void StuckArrowVolleyAndWavesCleanUpWithinTheirLifetimes(int arrows)
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(),
            new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld("Stress", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        world.Create(TestWorld.Node("wall", ("CLASSNAME", "Probe"), ("ORIGIN", "10,0,0"),
            ("PHYSPRIM0", "BOX,1,100,100,0,0,0,,PHYSMODEL,0")));
        var baseline = world.Count;
        var shot = TestWorld.Node("arrow", ("CLASSNAME", "Tracer"), ("VELOCITY", "20"),
            ("FLAGS", "NODESTROY"), ("DURATION", "2"));
        for (var i = 0; i < arrows; i++)
        {
            Assert.True(world.Create(shot) > 0);
        }

        double sum = 0, worst = 0, steadyWorst = 0;
        var peak = world.Count;
        for (var tick = 0; tick < 100; tick++)
        {
            var started = Stopwatch.GetTimestamp();
            if (tick < 40)
            {
                world.Create(TestWorld.Node("wave", ("CLASSNAME", "StaffShockwave"), ("DURATION", "0.5"),
                    ("RADIUS", "100"), ("RADIUSGROWTH", "200"), ("FORCE", "10"), ("DAMAGE", "10,,0.05")),
                    Matrix4x4.Identity);
            }

            world.Simulate();
            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            sum += elapsed;
            worst = Math.Max(worst, elapsed);
            if (tick > 0)
            {
                steadyWorst = Math.Max(steadyWorst, elapsed);
            }
            peak = Math.Max(peak, world.Count);
            if (tick == 0)
            {
                Assert.Equal(arrows, world.Objects.OfType<ProjectileObject>().Count());
                Assert.All(world.Objects.OfType<ProjectileObject>(), arrow => Assert.True(arrow.IsAttached));
            }
        }

        Assert.Equal(baseline, world.Count);
        Assert.True(peak < WorldLimits.Objects);
        output.WriteLine($"{arrows} stuck arrows + a wave each tick: mean {sum / 100:0.###} ms, worst {worst:0.###} ms, worst after impact {steadyWorst:0.###} ms, peak {peak} objects; all effects removed");
    }
}
