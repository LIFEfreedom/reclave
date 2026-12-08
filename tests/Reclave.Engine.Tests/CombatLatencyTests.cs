using System.Numerics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Reclave.Transport;
using Xunit;
using Xunit.Abstractions;

namespace Reclave.Engine.Tests;

/// <summary>
/// Combat under latency (archive issue #2): a client over a <see cref="LinkConditioner"/> at a round
/// trip of 30, 80 and 150 ms, by the network clock. A blow and a body are taken from the server's
/// state on its tick, as in the original (the body GC:10157C40, the blow's window GC:100C4140): the
/// moving-target tests measure what that costs the player and print the numbers; their bounds only
/// hold the measurement in place. The block is the one exception (docs/decisions.md, «Выбрано
/// пользователем» 20): a blow on a client's player waits for the block it raised before the blow
/// showed on its screen, at most <see cref="CharacterObject.BlockHoldLimit"/> ticks.
/// <para>
/// "On screen" is the first frame whose applied update has the tick (<see cref="Reclave.Engine.Client.ClientWorld.ServerTick"/>);
/// interpolation draws the tick up to one frame later. The NPC's blow is scripted on the server's tick (the AI decides its blows there too), the moving
/// bodies are placed every tick; a round trip of 0 over the same clock is the baseline. The host runs
/// 20 frames a second (<see cref="GamePlay.Over"/>), so a one-way delay of 15 or 40 ms waits for the
/// next frame alike, and 30 and 80 ms measure the same.
/// </para>
/// </summary>
public sealed class CombatLatencyTests(ITestOutputHelper output)
{
    private static ReadOnlySpan<int> RoundTrips => [30, 80, 150];

    /// <summary>The wind-up of an NPC's blow the player sees, ticks (0.4 s, a melee window's opening).</summary>
    private const int WindUp = 8;

    [Fact]
    public void ABlockRaisedBeforeTheBlowShowsOnScreenIsCreditedAndOneRaisedAfterIsRefused()
    {
        // Before the hold (archive #2) the server credited only a block up on the blow's tick: of the 8
        // raised in time on screen it lost 3 at RTT 0, 5 at 30 and 80 ms, 6 at 150 ms.
        foreach (var roundTrip in (int[])[0, .. RoundTrips])
        {
            using var game = Game(roundTrip);
            var hero = Hero(game);
            var attacker = Npc(game, Vector3.UnitX * 40, team: 1);

            // Without a block every blow takes health, within the hold: the damage path is live.
            var unblocked = Blow(game, hero, attacker, reaction: -1);
            Assert.False(unblocked.Credited);
            Assert.InRange(unblocked.Landed, unblocked.Hit, unblocked.Hit + CharacterObject.BlockHoldLimit);
            var trials = new List<BlowTrial>();
            for (var reaction = 0; reaction < WindUp + 3; reaction++)
            {
                var trial = Blow(game, hero, attacker, reaction);
                Assert.True(trial.InTimeOnScreen || reaction >= WindUp, $"{roundTrip} ms: the block at frame {reaction} came after the blow on screen");
                Assert.True(trial.Credited == trial.InTimeOnScreen, $"{roundTrip} ms: the block at frame {reaction} {(trial.InTimeOnScreen ? "raised before" : "raised after")} the blow showed is {(trial.Credited ? "credited" : "refused")}");

                // A block the original credits — up on the server on the blow's tick — is taken on
                // that tick, as there, not held.
                Assert.True(trial.BlockedAtOnce == trial.BlockUpOnServer, $"{roundTrip} ms: the block at frame {reaction}: up on the server {trial.BlockUpOnServer}, blocked at once {trial.BlockedAtOnce}");
                trials.Add(trial);
            }

            Assert.Contains(trials, trial => !trial.InTimeOnScreen);
            var atOnce = trials.Count(trial => trial.BlockedAtOnce);
            Assert.True(trials.Take(atOnce).All(trial => trial.BlockedAtOnce) && atOnce > 0, $"{roundTrip} ms: {Marks(trials)}");
            var late = trials.Where(trial => trial is { Credited: false }).Select(trial => trial.Landed - trial.Hit).ToList();
            output.WriteLine(Invariant($"RTT {roundTrip,3} ms: blocks raised 0..{trials.Count - 1} frames after the wind-up shows: {Marks(trials)} (+ credited at once as the original, * credited held, - refused, raised after the blow showed: {trials.Count(trial => !trial.InTimeOnScreen)}); in time on screen credited {trials.Count(trial => trial is { InTimeOnScreen: true, Credited: true })} of {trials.Count(trial => trial.InTimeOnScreen)}, the original {atOnce}; an unblocked blow lands {unblocked.Landed - unblocked.Hit} ticks late, refused ones {string.Join(",", late)}"));
        }
    }

    [Fact]
    public void ABlockRaisedInTimeIsCreditedWhileTheServerKeepsAFrameOfTheDefenderBack()
    {
        // A jittery line brings the defender's records in bunches, and the server keeps a frame of
        // them back (archive #21, Player.HoldsBack): the record that raises the block waits a tick
        // more, but so does the tick its client says it shows, so the hold of the blow waits as long.
        using var game = GamePlay.Over(new LinkProfile { Latency = 0.04, Jitter = 0.04 });
        var hero = Hero(game);
        var attacker = Npc(game, Vector3.UnitX * 40, team: 1);
        var player = game.Server.PlayerOf(game.Session.ClientId)!;
        var trials = new List<BlowTrial>();
        for (var reaction = 0; reaction < WindUp + 3; reaction++)
        {
            var trial = Blow(game, hero, attacker, reaction);
            Assert.True(trial.Credited == trial.InTimeOnScreen, $"the block at frame {reaction} {(trial.InTimeOnScreen ? "raised before" : "raised after")} the blow showed is {(trial.Credited ? "credited" : "refused")}: {Marks(trials)}");
            trials.Add(trial);
        }

        output.WriteLine(Invariant($"jitter 40 ms: {Marks(trials)}; a frame held back in {player.HeldTicks} of {player.FramesPerTick.Sum()} ticks"));
        Assert.True(player.HeldTicks > 0, "the server never kept a frame back");
        Assert.Contains(trials, trial => trial.InTimeOnScreen);
        Assert.Contains(trials, trial => !trial.InTimeOnScreen);
    }

    [Fact]
    public void ABlowWaitsForTheBlockNoLongerThanTheHoldLimit()
    {
        // At a round trip of 500 ms the client shows a tick some 15 ticks late: a block raised late in
        // the wind-up reaches the server after the limit and is refused, though it was in time on screen.
        using var game = Game(500);
        var hero = Hero(game);
        var attacker = Npc(game, Vector3.UnitX * 40, team: 1);
        var unblocked = Blow(game, hero, attacker, reaction: -1);
        Assert.False(unblocked.Credited);
        Assert.Equal(unblocked.Hit + CharacterObject.BlockHoldLimit, unblocked.Landed);
        var trials = new List<BlowTrial>();
        for (var reaction = 0; reaction < WindUp; reaction++)
        {
            var trial = Blow(game, hero, attacker, reaction);
            Assert.True(trial.InTimeOnScreen, $"the block at frame {reaction} came after the blow on screen");
            Assert.False(trial.BlockedAtOnce);
            trials.Add(trial);
        }

        var credited = trials.Count(trial => trial.Credited);
        output.WriteLine(Invariant($"RTT 500 ms: blocks raised 0..{WindUp - 1} frames after the wind-up shows: {Marks(trials)}; the unblocked blow lands {unblocked.Landed - unblocked.Hit} ticks late"));
        Assert.True(trials.Take(credited).All(trial => trial.Credited) && credited > 0, Marks(trials));
        Assert.True(credited < WindUp, $"the hold outlasts its limit: {Marks(trials)}");
        Assert.All(trials.Skip(credited), trial => Assert.Equal(trial.Hit + CharacterObject.BlockHoldLimit, trial.Landed));
    }

    [Fact]
    public void TheTickAClientSaysItShowsNeverGoesBackNorPassesTheServers()
    {
        using var game = Game(80);
        var hero = Hero(game);
        game.Frame();
        var first = hero.ShownTick;
        Assert.InRange(first, game.Server.Tick - CharacterObject.BlockHoldLimit, game.Server.Tick - 1);

        // After the client's own stamp, a forged one behind it and one ahead of the server (it reads as
        // 2^24 ticks back): the server keeps the client's.
        void Stamp(int tick) => game.Input.Command(game.Time.Now, ControlCommands.ShownTick, [(byte)tick, (byte)(tick >> 8), (byte)(tick >> 16)]);
        var last = first;
        for (var frame = 0; frame < 20; frame++)
        {
            game.Input.Update(game.Time.Now);
            Stamp(game.Client.ServerTick - 5);
            Stamp(game.Server.Tick + 50);
            game.Frame();
            Assert.InRange(hero.ShownTick, last, game.Client.ServerTick);
            last = hero.ShownTick;
        }

        Assert.True(last > first);
    }

    [Fact]
    public void ABlowAimedAtAMovingTargetOnScreenMissesByTheTargetsMoveOverTheLatency()
    {
        var lag = new List<double>();
        foreach (var roundTrip in (int[])[0, .. RoundTrips])
        {
            foreach (var speed in (float[])[4, 6, 8])
            {
                using var game = Game(roundTrip);
                var hero = Hero(game);
                var target = Npc(game, new Vector3(50, -80, 0), team: 1);
                var errors = new List<float>();
                for (var phase = 0; phase < 4; phase++)
                {
                    errors.Add(Swing(game, hero, target, null, -80, speed, phase * speed / 4).Enemy);
                }

                var hits = errors.Count(e => MathF.Abs(e) <= HitTolerance);
                var ticks = errors.Average() / speed;
                output.WriteLine(Invariant($"RTT {roundTrip,3} ms, target {speed} u/tick ({speed * 20} u/s): the server has it {errors.Average():F1} units past the aim ({errors.Min():F0}..{errors.Max():F0}), {ticks:F2} ticks; within {HitTolerance} units of the line {hits} of {errors.Count}"));
                Assert.All(errors, e => Assert.True(e > 0, "the server has the target behind the aim"));
                if (speed == 6)
                {
                    lag.Add(ticks);
                }
            }
        }

        // Without lag compensation the target is further on by the round trip and more: the update
        // queue, the interpolation and the tick the record waits for.
        Assert.True(lag.SequenceEqual(lag.Order()), $"the lag does not grow with the round trip: {string.Join(", ", lag)}");
        Assert.True(lag[^1] - lag[0] >= 2, $"150 ms adds {lag[^1] - lag[0]:F2} ticks");
    }

    [Fact]
    public void ASwingAtAnEnemyBesideATeammateFindsTheTeammateOnTheServerAsTheLatencyGrows()
    {
        // An enemy and a teammate walk one behind the other across the line of the swing; the player
        // swings when the enemy is drawn on it. Allies take no damage (GC:10151000), so a swing that
        // finds the teammate nearer is a lost blow.
        var teammateNearer = new List<int>();
        foreach (var roundTrip in (int[])[0, .. RoundTrips])
        {
            using var game = Game(roundTrip);
            var hero = Hero(game);
            var enemy = Npc(game, new Vector3(50, -20, 0), team: 1);
            var teammate = Npc(game, new Vector3(50, -20 - Gap, 0), team: 0);
            int enemies = 0, teammates = 0;
            for (var phase = 0; phase < 8; phase++)
            {
                var (atEnemy, atTeammate) = Swing(game, hero, enemy, teammate, -20, 6, phase * 6 / 8f);
                if (MathF.Abs(atTeammate!.Value) < MathF.Abs(atEnemy))
                {
                    teammates++;
                }
                else if (MathF.Abs(atEnemy) <= HitTolerance)
                {
                    enemies++;
                }
            }

            teammateNearer.Add(teammates);
            output.WriteLine(Invariant($"RTT {roundTrip,3} ms, a teammate {Gap} units behind the enemy, 6 u/tick: of 8 swings the teammate is nearer the line {teammates}, the enemy within {HitTolerance} units {enemies}"));
        }

        Assert.Equal(0, teammateNearer[0]);
        Assert.True(teammateNearer.SequenceEqual(teammateNearer.Order()), $"the teammate is not found more often with the round trip: {string.Join(", ", teammateNearer)}");
        Assert.True(teammateNearer[^1] > 0, "at 150 ms the swing never finds the teammate");
    }

    // A body's half-width (PHYS_WIDTH 13): how far off the line of the swing its centre may be for
    // the line to meet it, units.
    private const float HitTolerance = 13;

    // Units between the centres of the enemy and the teammate behind it.
    private const float Gap = 64;

    private static GamePlay Game(int roundTrip) => GamePlay.Over(new LinkProfile { Latency = roundTrip / 2000.0 });

    private static CharacterObject Hero(GamePlay game)
    {
        var hero = Assert.IsType<CharacterObject>(game.Server[game.Client.PlayerObject]);
        hero.Rpg.Attribute("maxhealth").Current = 30000;
        hero.Rpg.Attribute("health").Current = 30000;
        return hero;
    }

    private static CharacterObject Npc(GamePlay game, Vector3 offset, int team)
    {
        var at = game.Server.WorldMatrix(game.Client.PlayerObject).Translation + offset;
        var node = TestWorld.Node("npc", ("CLASSNAME", "Character"), ("ORIGIN", Invariant($"{at.X},{at.Y},{at.Z}")), ("PHYS_WIDTH", "13"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"));
        rpg.Value = "char";
        node.Add(rpg);
        var npc = Assert.IsType<CharacterObject>(game.Server[game.Server.Create(node)]);
        game.Server.Send(npc.Index, new ObjectMessage(GameMessages.SetTeam, team));
        return npc;
    }

    // One blow's outcome: credited when the shield took it on the server; the block raised before the
    // blow showed on screen; the block up on the server on the blow's tick (what the original credits)
    // and blocked on that tick itself; the blow's tick and the tick it took health on (-1: never).
    private readonly record struct BlowTrial(bool Credited, bool InTimeOnScreen, bool BlockUpOnServer, bool BlockedAtOnce, int Hit, int Landed);

    private static string Marks(List<BlowTrial> trials) =>
        string.Concat(trials.Select(trial => trial.BlockedAtOnce ? '+' : trial.Credited ? '*' : '-'));

    // An NPC's blow (the AI decides it on the server): its wind-up starts at tick A and lands at the
    // end of tick A + WindUp. The player raises the block `reaction` frames after the wind-up shows
    // (-1: never); the frames go on past the longest hold, so a held blow is settled.
    private static BlowTrial Blow(GamePlay game, CharacterObject hero, CharacterObject attacker, int reaction)
    {
        GiveShield(game, hero);
        game.Input.Release(ControlButtons.Attack2);
        for (var frame = 0; frame < 20 || hero.Rpg.Attribute("wait").Current != 0; frame++)
        {
            game.Frame();
        }

        var start = game.Server.Tick + 3;
        var hit = start + WindUp;
        var health = hero.Rpg.Attribute("health").Current;
        var shown = -1;
        var inTime = true;
        bool? atOnce = null;
        var up = false;
        var landed = -1;
        for (var frame = 0; game.Server.Tick < hit + CharacterObject.BlockHoldLimit + 4; frame++)
        {
            Assert.True(frame < 200, "the blow never came");
            if (atOnce is null && game.Server.Tick == hit)
            {
                var heroAt = game.Server.WorldMatrix(hero.Index).Translation;
                var direction = Vector3.Normalize(game.Server.WorldMatrix(attacker.Index).Translation - heroAt);
                up = (hero.Core.Flags & CharacterFlags.Blocking) != 0;
                game.Server.Send(hero.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index,
                    Data: new DamageInfo(20, DamageType.Blockable) { Point = heroAt + new Vector3(0, 0, 30), Direction = direction }));
                atOnce = hero.Rpg.Attribute("wait").Current != 0;
                landed = hero.Rpg.Attribute("health").Current != health ? hit : -1;
            }

            if (shown < 0 && game.Client.ServerTick >= start)
            {
                shown = frame;
            }

            if (shown >= 0 && reaction >= 0 && frame - shown == reaction)
            {
                inTime = game.Client.ServerTick < hit;
                game.Input.Press(ControlButtons.Attack2);
            }

            game.Frame();
            if (landed < 0 && atOnce is not null && hero.Rpg.Attribute("health").Current != health)
            {
                landed = game.Server.Tick;
            }
        }

        game.Input.Release(ControlButtons.Attack2);
        return new BlowTrial(landed < 0, inTime, up, atOnce == true, hit, landed);
    }

    private static void GiveShield(GamePlay game, CharacterObject hero)
    {
        if ((hero.State.ShieldFlags & CharacterItemFlags.CanBlock) != 0)
        {
            return;
        }

        var shield = TestWorld.Node("item_shield_test", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x100"), ("FLAGS", "canblock"),
            ("BLOCK_AREA", "90"), ("BLOCK_STUNDURATION", "0.2"), ("BLOCK_STUNATTACKERDURATION", "0.3"));
        var item = Assert.IsAssignableFrom<RpgItem>(new RpgFactory(TemplateLibrary.FromNodes([shield])).Create("item_shield_test"));
        Assert.Equal(1, game.Server.Send(hero.Index, new ObjectMessage(GameMessages.GroundPickup, Data: item)));
        Assert.True(hero.Rpg.Select(1, item.ItemType, forced: true));
        hero.Rpg.FinishInventory();
        game.Server.Send(hero.Index, new ObjectMessage(GameMessages.EquipmentChanged));
        Assert.True((hero.State.ShieldFlags & CharacterItemFlags.CanBlock) != 0, "the shield does not block");
    }

    // A target crossing the hero's line of sight (+X) along +Y at `speed` units a tick; the player
    // swings on the frame the target's drawn centre crosses the line. Returns how far along Y the
    // server has the target (and the teammate behind it) on the tick it takes the swing.
    private static (float Enemy, float? Teammate) Swing(GamePlay game, CharacterObject hero, CharacterObject target, CharacterObject? teammate, float start, float speed, float phase)
    {
        var origin = game.Server.WorldMatrix(hero.Index).Translation;
        var y = start + phase;
        void Place()
        {
            game.Server.Physics.PlaceAt(target.Index, origin + new Vector3(50, y, 0));
            if (teammate is not null)
            {
                game.Server.Physics.PlaceAt(teammate.Index, origin + new Vector3(50, y - Gap, 0));
            }
        }

        game.Input.Release(ControlButtons.Attack);
        for (var frame = 0; frame < 20; frame++)
        {
            Place();
            game.Frame();
        }

        var swung = false;
        var previous = float.NegativeInfinity;
        for (var frame = 0; frame < 100; frame++)
        {
            if (!swung && game.Client[target.Index] is { } copy)
            {
                var drawn = game.Client.InterpolatedMatrix(copy).Translation.Y - origin.Y;
                if (previous < 0 && drawn >= 0)
                {
                    swung = true;
                    game.Input.Press(ControlButtons.Attack);
                }

                previous = drawn;
            }

            game.Frame();
            if ((hero.State.Buttons & ControlButtons.Attack) != 0)
            {
                var enemy = game.Server.WorldMatrix(target.Index).Translation.Y - origin.Y;
                float? mate = teammate is null ? null : game.Server.WorldMatrix(teammate.Index).Translation.Y - origin.Y;
                game.Input.Release(ControlButtons.Attack);
                return (enemy, mate);
            }

            y += speed;
            Place();
        }

        throw new Xunit.Sdk.XunitException($"the swing never reached the server (swung {swung})");
    }

    private static string Invariant(FormattableString text) => text.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
