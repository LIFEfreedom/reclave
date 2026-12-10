using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Protocol;
using Reclave.Transport;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// A bad network (docs/architecture.md §Как проверяем архитектуру, 3; Р10): the link conditioner
/// itself; the clock's queue as deep as the jitter asks; the client's copies equal the server's
/// state at the client's tick through latency, jitter and stalls, for a client from the start and
/// one that joins later, the queue never above four; a narrow link holds the server back and loses
/// nothing; the prediction agrees with the server over such a link. The host runs at 60 frames a
/// second, the server ticks every third.
/// </summary>
public class NetworkTests
{
    private const double Frame = 1 / 60.0;

    [Fact]
    public void TheConditionerDelaysInOrderAndStallsNowAndThen()
    {
        var time = 0.0;
        var (server, client) = LoopbackTransport.CreatePair(1, LoopbackLimits.Default);
        var profile = new LinkProfile { Latency = 0.1, Jitter = 0.05, StallChance = 0.1, StallSeconds = 0.3, BytesPerSecond = 2000 };
        using var link = new LinkConditioner(client, profile, () => time, seed: 5);
        var sent = new List<double>();
        var received = new List<(int Number, double Delay)>();
        var buffer = new ArrayBufferWriter<byte>();
        for (var frame = 0; frame < 900; frame++)
        {
            if (frame < 600 && frame % 3 == 0)
            {
                Assert.True(server.TrySend(Message(sent.Count, 20)));
                sent.Add(time);
            }

            while (link.TryReceive(buffer))
            {
                var number = BitConverter.ToInt32(buffer.WrittenSpan);
                received.Add((number, time - sent[number]));
                buffer.Clear();
            }

            time += Frame;
        }

        // All of them, in order, none before its latency; a stall holds the ones behind it too.
        Assert.Equal(Enumerable.Range(0, 200), received.Select(message => message.Number));
        Assert.All(received, message => Assert.True(message.Delay >= profile.Latency - 1e-9, $"{message.Delay}"));
        var stalled = received.Count(message => message.Delay > profile.Latency + profile.Jitter + Frame + 1e-9);
        Assert.InRange(stalled, 20, 120);
        Assert.Equal(0, link.InFlight);
    }

    [Fact]
    public void AFullConditionerHoldsBothSidesBack()
    {
        var time = 0.0;
        var (server, client) = LoopbackTransport.CreatePair(1, new LoopbackLimits(4, 1 << 20));
        using var link = new LinkConditioner(client, new LinkProfile { Latency = 1, Capacity = 100 }, () => time);
        var buffer = new ArrayBufferWriter<byte>();

        // The client's side: five messages of 20 bytes fill it, the sixth is refused.
        var accepted = 0;
        while (link.TrySend(Message(accepted, 20)))
        {
            accepted++;
        }

        Assert.Equal(5, accepted);

        // The server's side: the conditioner takes 100 bytes on the way, the queue behind it four
        // messages, then the server is refused until the link delivers.
        var sent = 0;
        for (var round = 0; round < 5; round++)
        {
            while (server.TrySend(Message(sent, 20)))
            {
                sent++;
            }

            Assert.False(link.TryReceive(buffer));
        }

        Assert.Equal(9, sent);
        time = 1.5;
        var received = 0;
        while (link.TryReceive(buffer))
        {
            received++;
            buffer.Clear();
        }

        Assert.Equal(5, received);
        Assert.True(server.TrySend(Message(sent, 20)));
    }

    [Fact]
    public void ARefusalComesThroughTheLinkBeforeItCloses()
    {
        // The server closes its end as soon as it sent the refusal; the client reads it 0.1 s later.
        using var harness = new Harness(0, new ServerNetworkOptions { MaxClients = 1 });
        var time = new HostTime();
        harness.Connect("first");
        var second = harness.Connect("second", link: connection => new LinkConditioner(connection, new LinkProfile { Latency = 0.1 }, () => time.Now));
        for (var frame = 0; frame < 30; frame++)
        {
            harness.Frame(0);
            time.Now += Frame;
        }

        Assert.Equal(SessionState.Closed, second.State);
        Assert.Contains("ServerFull", second.CloseReason, StringComparison.Ordinal);
    }

    [Fact]
    public void OnASteadyLinkTheClockAppliesAnUpdateATick()
    {
        // An update every 0.05 s arriving 0.1 s late.
        var (clock, applied, waiting) = Run(seconds: 10, jitter: 0, seed: 1);
        Assert.Equal(0, clock.Starved);
        Assert.Equal(1, clock.TargetDepth);
        Assert.InRange(waiting, 0, 1);
        Assert.InRange(applied, 198, 200);
    }

    [Fact]
    public void OnAShakyLinkTheQueueGrowsSoItRunsDryLess()
    {
        // Arrivals up to 0.08 s late, in order: the clock keeps more waiting and runs dry seldom.
        var (clock, applied, _) = Run(seconds: 20, jitter: 0.08, seed: 2);
        Assert.True(clock.Starved <= 4, $"dry {clock.Starved} times");
        Assert.InRange(clock.TargetDepth, 2, 4);
        Assert.InRange(applied, 392, 400);
    }

    [Fact]
    public void UpdatesOfSeveralTicksAreNoJitter()
    {
        // With UPDATEDIVIDE 2 an update covers two ticks and comes every 0.1 s: measured against one
        // tick, every interval was 0.05 s of jitter, and the clock kept four updates waiting for nothing.
        var (clock, applied, _) = Run(seconds: 10, jitter: 0, seed: 3, ticksPerUpdate: 2);
        Assert.Equal(1, clock.TargetDepth);
        Assert.True(clock.Jitter < 0.005, $"{clock.Jitter}");
        Assert.Equal(0, clock.Starved);
        Assert.InRange(applied, 98, 100);
    }

    [Fact]
    public void AnUpdateOfAStandingServerIsNoMeasureOfTheLink()
    {
        // A standing server sends only when a player did something, seconds apart (ReviewV12 E12-1).
        var clock = new NetworkClock();
        clock.UpdatesToApply([1]);
        for (var click = 1; click <= 10; click++)
        {
            clock.Now = click * 3;
            Assert.Equal(1, clock.UpdatesToApply([0]));
            clock.UpdatesToApply([]);
        }

        Assert.Equal(0, clock.Jitter);
        Assert.Equal(1, clock.TargetDepth);
    }

    [Fact]
    public void ANewWorldStartsTheClockAgain()
    {
        // A load of 3 s between two worlds: measured as one interval it was 3 s of jitter that kept
        // the queue deep long after, and it counted as running dry.
        var clock = new NetworkClock();
        var queue = new List<int>();
        var arrivals = new Queue<double>(Enumerable.Range(1, 200).Select(tick => (tick * 0.05) + 0.1).Where(at => at is < 5 or >= 8));
        var restarted = false;
        for (var frame = 0; frame * Frame < 10.1; frame++)
        {
            var now = frame * Frame;
            if (!restarted && now >= 5)
            {
                // The World message of the next world.
                restarted = true;
                clock.Restart();
            }

            while (arrivals.TryPeek(out var at) && at <= now)
            {
                arrivals.Dequeue();
                queue.Add(1);
            }

            clock.Now = now;
            queue.RemoveRange(0, clock.UpdatesToApply(queue));
        }

        Assert.Equal(1, clock.TargetDepth);
        Assert.True(clock.Jitter < 0.005, $"{clock.Jitter}");
        Assert.Equal(0, clock.Starved);
    }

    [Fact]
    public void AfterAStallTheClockCatchesUpWithTheLink()
    {
        // ReviewV9 C9-4: a stall of 0.4 s brings eight updates at once; the steady link that follows
        // brings one a tick, so only the faster step (0.048) drains the backlog back to the depth the
        // jitter asks. A clock that never speeds up keeps the stall's lag for good.
        var clock = new NetworkClock();
        var queue = new List<int>();
        var arrivals = new Queue<double>(Enumerable.Range(1, 400).Select(tick => tick is >= 60 and < 68 ? 3.5 : (tick * 0.05) + 0.1));
        var deepest = 0;
        for (var frame = 0; frame * Frame < 20.1; frame++)
        {
            var now = frame * Frame;
            while (arrivals.TryPeek(out var at) && at <= now)
            {
                arrivals.Dequeue();
                queue.Add(1);
            }

            clock.Now = now;
            queue.RemoveRange(0, clock.UpdatesToApply(queue));
            deepest = Math.Max(deepest, queue.Count);
        }

        Assert.True(deepest >= 6, $"the stall left {deepest} waiting");
        Assert.Equal(1, clock.TargetDepth);
        Assert.InRange(queue.Count, 0, clock.TargetDepth);
    }

    [Fact]
    public void ClientsOverASpoiledLinkMatchTheServerAtTheirTick()
    {
        using var harness = new Harness(0);
        var time = new HostTime();

        // Stalls of 0.4 s bring eight updates at once: the session keeps four and applies the rest.
        var link = new LinkProfile { Latency = 0.08, Jitter = 0.04, StallChance = 0.03, StallSeconds = 0.4, BytesPerSecond = 40_000 };
        var clients = new List<(ServerSession Session, NetworkClock Clock)>();
        var snapshots = new Dictionary<int, Dictionary<int, Copy>>();
        int compared = 0, deepest = 0, jump = 0;
        for (var frame = 0; frame < 900; frame++)
        {
            if (frame is 0 or 300)
            {
                // One from the start, one that joins five seconds on.
                var seed = 3 + frame;
                clients.Add((harness.Connect($"player{frame}", link: connection => new LinkConditioner(connection, link, () => time.Now, seed)), new NetworkClock()));
            }

            harness.Network.ReceiveAll();
            if (frame % 3 == 0)
            {
                harness.World.Simulate();
                snapshots[harness.World.Tick] = Snapshot(harness.World);
            }

            harness.Network.SendUpdates();
            foreach (var (session, clock) in clients)
            {
                var before = session.World.ServerTick;
                clock.Now = time.Now;
                session.ReceiveAll(clock);
                deepest = Math.Max(deepest, session.QueuedUpdates);
                if (session.State == SessionState.InGame && snapshots.TryGetValue(session.World.ServerTick, out var expected))
                {
                    jump = Math.Max(jump, before == 0 ? 0 : session.World.ServerTick - before);
                    Compare(expected, session.World);
                    compared++;
                }
            }

            time.Now += Frame;
        }

        Assert.All(clients, client => Assert.Equal(SessionState.InGame, client.Session.State));
        Assert.True(compared > 1000, $"{compared} frames compared");
        Assert.InRange(deepest, 3, ServerSession.MaxQueuedUpdates);
        Assert.True(jump > ServerSession.MaxQueuedUpdates, $"at most {jump} ticks at once");
        Assert.All(harness.Network.Sessions, session => Assert.Equal(0, session.Resyncs));
        Assert.All(clients, client => Assert.InRange(harness.World.Tick - client.Session.World.ServerTick, 0, 8));
    }

    [Fact]
    public void ANarrowLinkHoldsTheServerBackAndLosesNothing()
    {
        // 1 KB a second, 400 bytes on the way and four messages in the queue behind: while the world
        // changes, the server's updates wait for the link, so one carries several ticks, and a small
        // budget leaves objects for later ones. The world stops changing at tick 40 but for its
        // counters; once the backlog and the link drain, the client has all of it.
        using var harness = new Harness(0, new ServerNetworkOptions { UpdateBudget = 200 }, TestWorld.Level(stopTick: 40), new LoopbackLimits(4, 1 << 20));
        var time = new HostTime();
        var link = new LinkProfile { Latency = 0.05, Jitter = 0.02, BytesPerSecond = 1000, Capacity = 400 };
        var session = harness.Connect("player0", link: connection => new LinkConditioner(connection, link, () => time.Now));
        var clock = new NetworkClock();
        for (var frame = 0; frame < 3000 && session.State != SessionState.InGame; frame++)
        {
            Step(false);
        }

        Assert.Equal(SessionState.InGame, session.State);
        var entered = harness.Network.Sessions[0].UpdatesSent;
        Ticks(60);
        var updates = harness.Network.Sessions[0].UpdatesSent - entered;
        Assert.True(updates < 45, $"{updates} updates for 60 ticks");
        Ticks(240);
        for (var frame = 0; frame < 600; frame++)
        {
            Step(false);
        }

        TestWorld.AssertSame(harness.World, session.World);

        void Ticks(int count)
        {
            for (var tick = 0; tick < count; tick++)
            {
                Step(true);
                Step(false);
                Step(false);
            }
        }

        void Step(bool tick)
        {
            harness.Network.ReceiveAll();
            if (tick)
            {
                harness.World.Simulate();
            }

            harness.Network.SendUpdates();
            clock.Now = time.Now;
            session.ReceiveAll(clock);
            Assert.InRange(session.QueuedUpdates, 0, ServerSession.MaxQueuedUpdates);
            time.Now += Frame;
        }
    }

    [Fact]
    public void ThePredictionAgreesWithTheServerOverASpoiledLink()
    {
        using var game = GamePlay.Over(new LinkProfile { Latency = 0.06, Jitter = 0.03, StallChance = 0.02, StallSeconds = 0.15 });
        var checks = game.Client.Prediction.Checks;
        for (var frame = 0; frame < 120; frame++)
        {
            game.Input.SetMove(frame is >= 10 and < 60 ? Vector3.UnitX : frame is >= 80 and < 100 ? new Vector3(0, 0.5f, 0) : Vector3.Zero);
            if (frame is 20 or 21 or 45)
            {
                game.Input.Press(ControlButtons.Jump);
            }
            else
            {
                game.Input.Release(ControlButtons.Jump);
            }

            if (frame % 7 == 3)
            {
                game.Input.Look(40, frame % 2 == 0 ? 10 : -10);
            }

            game.Frame();
        }

        var prediction = game.Client.Prediction;
        Assert.True(prediction.Checks - checks > 60, $"{prediction.Checks - checks} checks");
        Assert.True(prediction.Misses == 0, $"{prediction.Misses} misses, the last by {prediction.LastMiss}");
    }

    [Fact]
    public void RecordsALongStallHeldBackKeepTheirTime()
    {
        // Stalls of half a second hold the client's records back, then they come at once: the server
        // gives them their time, as the prediction did, and cuts them into the same frames.
        using var game = GamePlay.Over(new LinkProfile { Latency = 0.05, StallChance = 0.05, StallSeconds = 0.5 });
        var checks = game.Client.Prediction.Checks;
        for (var frame = 0; frame < 150; frame++)
        {
            game.Input.SetMove(frame % 50 < 35 ? Vector3.UnitX : new Vector3(0, -1, 0));
            if (frame % 25 == 10)
            {
                game.Input.Press(ControlButtons.Jump);
            }
            else
            {
                game.Input.Release(ControlButtons.Jump);
            }

            game.Frame();
        }

        var prediction = game.Client.Prediction;
        Assert.True(prediction.Checks - checks > 50, $"{prediction.Checks - checks} checks");
        Assert.True(prediction.Misses == 0, $"{prediction.Misses} misses, the last by {prediction.LastMiss}");
    }

    [Fact]
    public void APlayersOwnTickLagsWithItsRecordsAndClientsKnowIt()
    {
        // 10133EE0: a player's own tick counts its refreshes, never ahead of the world's; its animations
        // start by it — a jump's too (10137BE0). Its owner gets it as it is, the others how far behind
        // it was at its last refresh (+356, 101524F0), never further than it is.
        using var game = GamePlay.Over(new LinkProfile { Latency = 0.06, Jitter = 0.03, StallChance = 0.05, StallSeconds = 0.3 });
        var index = game.Client.PlayerObject;
        var character = (CharacterObject)game.Server[index]!;
        var clocks = new Dictionary<int, int>();
        int behind = 0, offset = 0, jumps = 0, known = 0;
        for (var frame = 0; frame < 150; frame++)
        {
            game.Input.SetMove(Vector3.UnitX);
            if (frame % 20 == 5)
            {
                game.Input.Press(ControlButtons.Jump);
            }
            else
            {
                game.Input.Release(ControlButtons.Jump);
            }

            game.Frame();
            var clock = game.Server.Send(index, new ObjectMessage(GameMessages.CharacterClock));
            clocks[game.Server.Tick] = clock;
            behind = Math.Min(behind, clock - game.Server.Tick);
            Assert.InRange(CharacterStep.ClockOffsetOf(character.Core), clock - game.Server.Tick, 0);
            offset = Math.Min(offset, CharacterStep.ClockOffsetOf(character.Core));
            if (character.State.ReplacementAnimation != 0)
            {
                jumps++;
                Assert.True(character.State.ReplacementTick <= clock, $"replacing from {character.State.ReplacementTick}, own tick {clock}");
            }

            if (game.Client[index] is { } copy && clocks.TryGetValue(game.Client.ServerTick, out var then))
            {
                known++;
                Assert.Equal(then, MemoryMarshal.Read<CharacterState>(copy.State).Clock);
            }
        }

        Assert.True(behind < 0 && offset < 0, $"the player's tick at most {behind} behind, the core's offset at most {offset}");
        Assert.True(jumps > 0 && known > 100, $"{jumps} ticks of jumps, {known} copies checked");
    }

    private static byte[] Message(int number, int length)
    {
        var message = new byte[length];
        BitConverter.TryWriteBytes(message, number);
        return message;
    }

    // Arrivals of an update every ticksPerUpdate ticks, 0.1 s late plus a jitter, in their order,
    // against the clock; what it applied and what waits at the end.
    private static (NetworkClock Clock, int Applied, int Waiting) Run(double seconds, double jitter, int seed, int ticksPerUpdate = 1)
    {
        var random = new Random(seed);
        var clock = new NetworkClock();
        var queue = new List<int>();
        var arrivals = new Queue<double>();
        var last = 0.0;
        for (var tick = 0; tick * 0.05 < seconds; tick += ticksPerUpdate)
        {
            last = Math.Max(last, (tick * 0.05) + 0.1 + (random.NextDouble() * jitter));
            arrivals.Enqueue(last);
        }

        var applied = 0;
        for (var frame = 0; frame * Frame < seconds + 0.1; frame++)
        {
            var now = frame * Frame;
            while (arrivals.TryPeek(out var at) && at <= now)
            {
                arrivals.Dequeue();
                queue.Add(ticksPerUpdate);
            }

            clock.Now = now;
            var count = clock.UpdatesToApply(queue);
            queue.RemoveRange(0, count);
            applied += count;
        }

        return (clock, applied, queue.Count);
    }

    internal static Dictionary<int, Copy> Snapshot(ServerWorld world)
    {
        var copies = new Dictionary<int, Copy>();
        foreach (var obj in world.Objects)
        {
            if (!obj.IsDestroyed && (obj.Core.Flags & ObjectFlags.NoUpdate) == 0)
            {
                copies[obj.Index] = new Copy(obj.Generation, obj.ClassNumber, obj.Core.ForClients(), (obj as CounterObject)?.State);
            }
        }

        return copies;
    }

    internal static void Compare(Dictionary<int, Copy> expected, ClientWorld client)
    {
        for (var index = 1; index < WorldLimits.Objects; index++)
        {
            var copy = client[index];
            if (!expected.TryGetValue(index, out var server))
            {
                Assert.Null(copy);
                continue;
            }

            Assert.NotNull(copy);
            Assert.Equal(server.Generation, copy.Generation);
            Assert.Equal(server.ClassNumber, copy.ClassNumber);
            Assert.Equal(server.Core, copy.Core);
            if (server.Counter is { } counter)
            {
                Assert.Equal(counter, MemoryMarshal.Read<CounterState>(copy.State));
            }
        }
    }

    [Fact]
    public void EveryClientGetsItsRegistryWhateverItsUpdateDivide()
    {
        // The registry's turn (a tick in four, by client) is apart from the update's and waits until
        // its changes go (GameWorld.dll 100BAE50). Looked at only on an update's tick, with
        // UPDATEDIVIDE 2 a client of an odd number never got PLAYEROBJ.
        using var harness = new Harness(0);
        foreach (var name in new[] { "a", "b", "c" })
        {
            harness.Connect(name, new ClientSessionOptions
            {
                Variables = [new("NAME", name), new("MODEL", "PLAYER_TEST"), new("UPDATEDIVIDE", "2")],
                Build = "tests",
            });
        }

        harness.Load();
        for (var frame = 0; frame < 12; frame++)
        {
            harness.Frame();
        }

        foreach (var client in harness.Clients)
        {
            var player = harness.World.PlayerOf(client.ClientId)!;
            Assert.NotEqual(0, player.Object);
            Assert.Equal(player.Object, client.World.PlayerObject);
        }

        // A change in the game reaches every client by its own turn too.
        var mover = harness.World.Objects.First(obj => obj.ClassName == "Mover").Index;
        foreach (var client in harness.Clients)
        {
            harness.World.SetPlayerObject(harness.World.PlayerOf(client.ClientId)!.Slot, mover);
        }

        for (var frame = 0; frame < 8; frame++)
        {
            harness.Frame();
        }

        Assert.All(harness.Clients, client => Assert.Equal(mover, client.World.PlayerObject));
    }

    [Fact]
    public void RecordsOfALeftWorldDoNotReachTheNewOne()
    {
        // A world change outside a tick (the host's console) happens at once; the session hears of it
        // only with the next World message, and records that came in between meant the old world.
        using var harness = new Harness(1);
        harness.Load();
        var session = harness.Network.Sessions[0];
        var client = harness.Clients[0];
        var input = new ControlInput(client.World.Controls);
        input.Update(1000.0);
        input.Update(1000.05);
        harness.World.ChangeWorld("Second", TestWorld.Level());
        input.Update(1000.1);
        client.SendControls();
        harness.Network.ReceiveAll();
        Assert.Equal(0, session.Player!.Queue.Count);
    }

    [Fact]
    public void EventsOfALeftWorldDoNotReachTheNextOne()
    {
        // #3: the sounds, net messages and messages to client classes of the ticks since a client's
        // last update wait for its next one (UPDATEDIVIDE 4 here). When the world changes meanwhile
        // they meant the old world's objects and resources: the next world's first update, which a
        // loading client applies at once, must not carry them.
        using var harness = new Harness(0);
        var client = harness.Connect("slow", new ClientSessionOptions
        {
            Variables = [new("NAME", "slow"), new("UPDATEDIVIDE", "4")],
            Build = "tests",
        });
        var heard = new SoundLog();
        client.World.Sound = heard;
        harness.Load();
        for (var frame = 0; frame < 8 && harness.World.Tick % 4 != 0; frame++)
        {
            harness.Frame();
        }

        var counter = harness.World.Objects.First(obj => obj.ClassName == "Counter").Index;
        var counterClass = (CounterClient)client.World[counter]!.Class;
        var place = new Vector3(123, 45, 6);
        int Sounds() => heard.Played.Count(sound => sound.Position == place);
        int ClassMessages() => ClassProbeClient.Of(client.World).Count(message => message.Point == place);
        int NetMessages() => counterClass.NetMessages.Count(message => message.Data.SequenceEqual(new byte[] { 9, 9, 9 }));
        void Events()
        {
            harness.World.PlaySound(place, harness.World.SoundNumber("test"));
            harness.World.SendClassMessage(ClassProbeClient.Name, place, [7, 7]);
            harness.World.SendNetMessage(counter, [9, 9, 9]);
        }

        // In one world they wait for the update and come with it.
        Events();
        harness.Frame();
        Assert.Equal((0, 0, 0), (Sounds(), ClassMessages(), NetMessages()));
        for (var frame = 0; frame < 3; frame++)
        {
            harness.Frame();
        }

        Assert.Equal((1, 1, 1), (Sounds(), ClassMessages(), NetMessages()));

        // When the world changes while they wait, they go nowhere.
        Events();
        harness.Frame();
        harness.World.ChangeWorld("Second", TestWorld.Level());
        harness.Load();
        for (var frame = 0; frame < 8; frame++)
        {
            harness.Frame();
        }

        Assert.Equal("Second", client.World.WorldName);
        Assert.Equal((1, 1, 1), (Sounds(), ClassMessages(), NetMessages()));
    }

    // The sounds a client's world started.
    private sealed class SoundLog : ISoundOutput
    {
        public List<SoundEvent> Played { get; } = [];

        public void Play(in SoundEvent sound) => Played.Add(sound);

        public void Loop(int index, int slot, int sound, Vector3 position)
        {
        }

        public void PlayOwn(string sound, Vector3 position)
        {
        }

        public void Speak(int index, int sound, Vector3 position)
        {
        }
    }

    [Fact]
    public void ALoadedOfALeftWorldDoesNotEnterTheNewOne()
    {
        // Loaded names the world it answers for (protocol 5): one that crossed a world change on the
        // way once lifted the new world's pause and entered a world the client had not loaded.
        using var harness = new Harness(0);
        var client = harness.Connect("late");
        for (var frame = 0; frame < 20 && harness.Network.Sessions is not [{ State: SessionState.Precaching }]; frame++)
        {
            harness.Frame(0);
        }

        var session = Assert.Single(harness.Network.Sessions);
        Assert.Equal(SessionState.Precaching, session.State);
        harness.World.ChangeWorld("Second", TestWorld.Level());
        harness.Network.ReceiveAll();
        Assert.NotEqual(SessionState.InGame, session.State);
        Assert.True(harness.World.PausedForLoading);
        harness.Load();
        Assert.Equal("Second", client.World.WorldName);
        Assert.Equal(harness.World.WorldNumber, client.World.WorldNumber);
    }

    [Theory]
    [InlineData(35)]
    [InlineData(51)]
    public void AnUpdateLostOnTheWayIsFoundByTheDigestAndMendedWithoutAWorldChange(int lost)
    {
        // #101: the mirror takes a record as soon as it is written, so a delta that never reached the
        // client left it wrong until the next world. The world stops at tick 40: the movers swap their
        // model at tick 35 for the last time, and the last debris goes at tick 51. With the update of
        // either lost over a far link the client keeps the old model, or a debris, for good — until
        // its digest tells the server, and the server sends it the world whole again, every place it
        // is not to have as a deletion; in the same world, the client in the game throughout.
        using var harness = new Harness(0, new ServerNetworkOptions { DigestInterval = 5 }, TestWorld.Level(stopTick: 40));
        var time = new HostTime();
        var link = new LinkProfile { Latency = 0.08, Jitter = 0.04 };
        Dropper? dropper = null;
        var client = harness.Connect("far", link: connection => new LinkConditioner(dropper = new Dropper(connection, lost), link, () => time.Now, seed: 7));
        var clock = new NetworkClock();
        var snapshots = new Dictionary<int, Dictionary<int, Copy>>();
        var world = harness.World.WorldNumber;
        var wasInGame = false;
        for (var frame = 0; frame < 900; frame++)
        {
            harness.Network.ReceiveAll();
            if (frame % 3 == 0 && client.State == SessionState.InGame)
            {
                harness.World.Simulate();
                snapshots[harness.World.Tick] = Snapshot(harness.World);
            }

            harness.Network.SendUpdates();
            clock.Now = time.Now;
            client.ReceiveAll(clock);
            wasInGame |= client.State == SessionState.InGame;
            Assert.True(!wasInGame || client.State == SessionState.InGame, client.CloseReason);
            time.Now += Frame;
        }

        Assert.True(dropper!.Dropped, $"the update of tick {lost} never came");
        var session = Assert.Single(harness.Network.Sessions);
        Assert.Equal(1, session.Resyncs);
        Assert.True(session.DigestsMatched > 0, "no digest matched after the resync");
        Assert.Equal(world, harness.World.WorldNumber);
        Assert.Equal(world, client.World.WorldNumber);
        Compare(snapshots[client.World.ServerTick], client.World);
    }

    [Fact]
    public void AClientWhoseCopyWentWrongGetsTheWorldWholeAgain()
    {
        // #101: whatever spoiled the client's copies, the digest finds it and a resync mends it; the
        // digests of a client nothing spoiled always match.
        using var harness = new Harness(2, new ServerNetworkOptions { DigestInterval = 5 }, TestWorld.Level(stopTick: 10));
        harness.Load();
        for (var frame = 0; frame < 30; frame++)
        {
            harness.Frame();
        }

        var spoiled = harness.Clients[0];
        var mover = harness.World.Objects.First(obj => obj.ClassName == "Mover").Index;
        spoiled.World[mover]!.Core.Model1 = 77;
        for (var frame = 0; frame < 30; frame++)
        {
            harness.Frame();
        }

        Assert.Equal(1, harness.Network.Sessions[0].Resyncs);
        Assert.Equal(0, harness.Network.Sessions[1].Resyncs);
        Assert.True(harness.Network.Sessions[1].DigestsMatched >= 10, $"{harness.Network.Sessions[1].DigestsMatched} digests");
        Assert.All(harness.Clients, client => Assert.Equal(SessionState.InGame, client.State));
        TestWorld.AssertSame(harness.World, spoiled.World);
    }

    // Loses the first transport message from the server that carries the update of one tick, as a
    // link that drops a packet for good would; everything else passes.
    private sealed class Dropper(IConnection inner, int tick) : IConnection
    {
        private readonly ArrayBufferWriter<byte> _buffer = new();

        public bool Dropped { get; private set; }

        public int Id => inner.Id;

        public System.Net.IPEndPoint? RemoteEndPoint => inner.RemoteEndPoint;

        public LinkState State => inner.State;

        public TimeSpan RoundTrip => inner.RoundTrip;

        public bool TrySend(ReadOnlySpan<byte> message) => inner.TrySend(message);

        public bool TryReceive(IBufferWriter<byte> message)
        {
            while (inner.TryReceive(_buffer))
            {
                if (!Dropped && CarriesTick(_buffer.WrittenSpan))
                {
                    Dropped = true;
                    _buffer.Clear();
                    continue;
                }

                message.Write(_buffer.WrittenSpan);
                _buffer.Clear();
                return true;
            }

            return false;
        }

        public void Dispose() => inner.Dispose();

        private bool CarriesTick(ReadOnlySpan<byte> bytes)
        {
            var reader = new NetReader(bytes);
            while (MessageFrame.TryRead(ref reader, out var type, out var data))
            {
                var header = new NetReader(data);
                if (type == MessageType.Update && UpdateHeader.Read(ref header).Tick == tick)
                {
                    return true;
                }
            }

            return false;
        }
    }

    [Fact]
    public void AFloodBehindAWaitingUpdateDoesNotPileUp()
    {
        // #101: messages behind an update the clock holds wait with it; a server that sent thousands
        // of them filled the client's memory. Past MaxQueuedMessages the held update goes regardless
        // of the clock, and what waited behind it with it.
        using var harness = new Harness(1);
        harness.Load();
        harness.Frame();
        var client = harness.Clients[0];
        var lines = new List<string>();
        client.ConsoleOutput = lines.Add;
        var flood = ServerSession.MaxQueuedMessages * 3;
        var writer = new NetWriter(1 << 16);
        var at = MessageFrame.Begin(ref writer, MessageType.Update);
        new UpdateHeader(client.World.ServerTick, 0, ControlQueue.NoNumber, 0).Write(ref writer);
        for (var count = 0; count < 4; count++)
        {
            // No records, sounds, messages or messages to classes.
            writer.WriteUInt16(0);
        }

        MessageFrame.End(ref writer, at);
        for (var i = 0; i < flood; i++)
        {
            new ConsoleText("x").Write(ref writer);
        }

        Assert.True(harness.Network.Sessions[0].Connection.TrySend(writer.Written));
        client.ReceiveAll(new HeldClock());
        Assert.Equal(SessionState.InGame, client.State);
        Assert.Equal(0, client.QueuedUpdates);
        Assert.Equal(flood, lines.Count);
    }

    // A clock that lets no update of the game go.
    private sealed class HeldClock : IClientClock
    {
        public int UpdatesToApply(IReadOnlyList<int> queued) => 0;
    }

    internal sealed record Copy(ushort Generation, int ClassNumber, ObjectCore Core, CounterState? Counter);
}
