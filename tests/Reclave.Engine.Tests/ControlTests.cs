using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Protocol;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>Control records: their clock, the frames both sides cut, the server's players and budget.</summary>
public class ControlTests
{
    [Fact]
    public void TheClockCountsWholeMillisecondsAndKeepsTheRest()
    {
        var clock = new ControlClock();
        Assert.Equal(0, clock.Next(100));
        Assert.Equal(10, clock.Next(100.0103));
        Assert.Equal(11, clock.Next(100.0219));
        Assert.Equal(250, clock.Next(101));
        Assert.Equal(5, clock.Next(101.0057));
        Assert.Equal(22, clock.Next(101.0163, timeScale: 2));
    }

    [Fact]
    public void AFrameTakesRecordsWhileTheyFitItsTime()
    {
        // 0, 10, 30 ms fit the first 50; 55 and 85 go to the second, from its remainder of −20.
        var queue = Queue(0, 10, 20, 25, 30);
        var frame = new ControlFrame();
        queue.TakeFrame(frame);
        Assert.Equal([0, 1, 2], frame.Records.Select(record => (int)record.Number));
        Assert.Equal([0, 25, 76], frame.Records.Select(record => (int)record.Time));
        Assert.Equal(-20, queue.Remainder);
        Assert.Equal(2, queue.Count);
        Assert.Equal(55, queue.Milliseconds);

        queue.TakeFrame(frame);
        Assert.Equal([3, 4], frame.Records.Select(record => (int)record.Number));
        Assert.Equal([12, 89], frame.Records.Select(record => (int)record.Time));
        Assert.Equal(-15, queue.Remainder);
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public void ALongRecordWaitsOutItsTimeInEmptyFrames()
    {
        var queue = Queue(250);
        var frame = new ControlFrame();
        for (var i = 1; i <= 5; i++)
        {
            queue.TakeFrame(frame);
            Assert.Equal(0, frame.Count);
            Assert.Equal(-50 * i, queue.Remainder);
        }

        queue.TakeFrame(frame);
        Assert.Equal(0, frame[0].Time);
        Assert.Equal(-50, queue.Remainder);
    }

    [Fact]
    public void TheClientCutsTheFramesTheServerCuts()
    {
        // The server takes frames from its queue; the client cuts the same records without taking
        // them, confirms what the server took and cuts on from its remainder.
        var random = new Random(3);
        var client = new ControlQueue();
        var server = new ControlQueue();
        for (var i = 0; i < 200; i++)
        {
            var record = ControlRecord.Move(new Vector3(random.Next(-2, 3) * 0.5f, 0, 0));
            record.Time = (byte)(random.Next(8) == 0 ? random.Next(60, 250) : random.Next(0, 30));
            Assert.True(client.Add(record, out var number));
            record.Number = number;
            Assert.True(server.Append(record));
        }

        var serverFrame = new ControlFrame();
        var clientFrame = new ControlFrame();
        var start = 0;
        var remainder = client.Remainder;
        for (var frames = 0; server.Milliseconds + server.Remainder > ControlQueue.FrameMs; frames++)
        {
            server.TakeFrame(serverFrame);
            start += client.Slice(start, remainder, clientFrame, out remainder);
            Assert.Equal(serverFrame.Records, clientFrame.Records);
            Assert.Equal(server.Remainder, remainder);

            // Every seventh frame the server's word reaches the client.
            if (frames % 7 == 6 && serverFrame.Count > 0)
            {
                var before = client.Count;
                Assert.True(client.Acknowledge(serverFrame.LastNumber, server.Remainder));
                start -= before - client.Count;
                Assert.Equal(0, start);
            }
        }
    }

    [Fact]
    public void AConfirmationDropsWhatTheServerTookAndRepeatedTakesTheRemainder()
    {
        var queue = new ControlQueue();
        for (var i = 0; i < 5; i++)
        {
            queue.Add(ControlRecord.Buttons(ControlButtons.None), out _);
        }

        Assert.False(queue.Acknowledge(ControlQueue.NoNumber, -7));
        Assert.True(queue.Acknowledge(2, -13));
        Assert.Equal(2, queue.Count);
        Assert.Equal(3, queue[0].Number);
        Assert.Equal(-13, queue.Remainder);

        // An empty frame moved the server on without a new record: the same number, a new remainder.
        Assert.True(queue.Acknowledge(2, -63));
        Assert.Equal(2, queue.Count);
        Assert.Equal(-63, queue.Remainder);
        Assert.False(queue.Acknowledge(40, 0));
        Assert.Equal(-63, queue.Remainder);
    }

    [Fact]
    public void RecordsGoOverTheWireAsTheyAre()
    {
        var records = new[]
        {
            ControlRecord.Command(ControlCommands.Kill),
            ControlRecord.Buttons(ControlButtons.Jump | ControlButtons.Crouch),
            ControlRecord.Look(0, -300, 4000),
            ControlRecord.Move(new Vector3(1, -0.5f, 0)),
        };
        var writer = new NetWriter(64);
        for (var i = 0; i < records.Length; i++)
        {
            records[i].Time = (byte)(i * 7);
            records[i].Number = (ushort)(65000 + i);
            records[i].Write(ref writer);
        }

        var reader = new NetReader(writer.Written);
        foreach (var record in records)
        {
            Assert.Equal(record, ControlRecord.Read(ref reader));
        }

        Assert.True(reader.End);
        Assert.Equal(new Vector3(0, -300, 4000), records[2].Int16Vector);
        Assert.Equal(new Vector3(256, -128, 0), records[3].Int16Vector);
        Assert.Equal((uint)(ControlButtons.Jump | ControlButtons.Crouch), records[1].UInt32(0));
    }

    [Fact]
    public void APlayersObjectIsRefreshedOncePerWholeFrame()
    {
        var world = PhysicsTests.Room(TestWorld.Node("me", ("CLASSNAME", "ControlProbe"), ("TARGETNAME", "me")));
        var me = (ControlProbeObject)world.FindAll("ME")[0];
        world.SetPlayerObject(0, me.Index);
        var player = world.Players[0]!;

        // No records at all: refreshed with the others, without physics.
        world.Simulate();
        Assert.Equal(world.Tick, me.Frames[^1].Tick);
        Assert.False(me.Frames[^1].Moves);
        Assert.Empty(me.Frames[^1].Records);

        // 40 ms of records are less than a frame: no refresh at all until more come.
        var count = me.Frames.Count;
        Receive(player, 0, 0, 20, 20);
        world.Simulate();
        Assert.Equal(count, me.Frames.Count);

        Receive(player, 3, 20);
        world.Simulate();
        var (tick, moves, records) = me.Frames[^1];
        Assert.Equal(world.Tick, tick);
        Assert.True(moves);
        Assert.Equal([0, 1, 2], records.Select(record => (int)record.Number));
        Assert.Equal([0, 51, 102], records.Select(record => (int)record.Time));
        Assert.Equal(2, player.LastControl);
        Assert.Equal(-10, player.Queue.Remainder);
        Assert.False(player.Moves);
        Assert.Null(player.Frame);
    }

    [Fact]
    public void TheServerCutsTheTimeAClientClaimsBeyondItsClock()
    {
        // A slot without an object keeps what it gets: the declared time is all in the queue.
        var world = PhysicsTests.Room();
        var player = world.AddPlayer(-1);

        // A client claiming 250 ms a record gets the tolerance once, then what the ticks give.
        for (var i = 0; i < 4; i++)
        {
            Receive(player, i, 250);
        }

        Assert.Equal(250, player.Queue.Milliseconds);
        Assert.Equal(0, player.Credit);
        world.Simulate();
        world.Simulate();
        Assert.Equal(100, player.Credit);
        for (var i = 4; i < 8; i++)
        {
            Receive(player, i, 250);
        }

        Assert.Equal(350, player.Queue.Milliseconds);
        Assert.Equal(8, player.Queue.Count);

        // Silence is credit: the records a stalled link held back half a second keep their time, so
        // the server cuts them into the frames the client did.
        for (var i = 0; i < 10; i++)
        {
            world.Simulate();
        }

        for (var i = 8; i < 23; i++)
        {
            Receive(player, i, 33);
        }

        Assert.Equal(350 + (15 * 33), player.Queue.Milliseconds);

        // It builds up to the tolerance and the lag, no further.
        for (var i = 0; i < 60; i++)
        {
            world.Simulate();
        }

        Assert.Equal(Player.Tolerance + Player.MaxLag, player.Credit);
    }

    [Fact]
    public void RecordsGoThroughTheQueueToThePlayersObjectAndComeBackConfirmed()
    {
        using var harness = new Harness(1, level: [.. TestWorld.Level(), TestWorld.Node("me", ("CLASSNAME", "ControlProbe"), ("TARGETNAME", "me"))]);
        harness.Load();
        var me = (ControlProbeObject)harness.World.FindAll("ME")[0];
        var session = harness.Network.Sessions[0];
        harness.World.SetPlayerObject(session.Player!.Slot, me.Index);
        var client = harness.Clients[0];
        var input = new ControlInput(client.World.Controls);
        var now = 1000.0;
        var accumulated = 0.0;
        var sent = new List<int>();
        for (var frame = 0; frame < 120; frame++)
        {
            now += 1.0 / 60;
            accumulated += 1.0 / 60;
            input.SetMove(new Vector3((frame / 20) % 2, 0, 0));
            if (frame % 3 == 0)
            {
                input.Look(3, -1);
            }

            input.Update(now);
            sent.AddRange(Enumerable.Range(0, client.World.Controls.Unsent).Select(i => (int)client.World.Controls[client.World.Controls.Count - client.World.Controls.Unsent + i].Number));
            client.SendControls();
            var ticks = (int)(accumulated / 0.05);
            accumulated -= ticks * 0.05;
            harness.Frame(ticks);
        }

        // Every record the server took came in order, no record twice; what is left is the tail.
        var taken = me.Frames.SelectMany(frame => frame.Records).Select(record => (int)record.Number).ToList();
        Assert.Equal(sent.Take(taken.Count), taken);
        Assert.InRange(sent.Count - taken.Count, 1, 6);
        Assert.InRange(client.World.Controls.Count, 1, 6);
        Assert.Contains(me.Frames.SelectMany(frame => frame.Records), record => record.Type == ControlType.Look);
        Assert.Equal(taken[^1], client.World.LastHeader.LastControl);
    }

    [Theory]
    [InlineData(50, 0)]
    [InlineData(60, 0)]
    [InlineData(60, 0.0005)]
    [InlineData(75, 0)]
    [InlineData(100, 0)]
    [InlineData(120, 0)]
    [InlineData(144, 0.0004)]
    [InlineData(240, 0)]
    public void LookRecordsGoSixtyASecondAtAnyFrameRate(int fps, double jitter)
    {
        // Decision 9: the acceleration of a turning player must not depend on the frame rate, and on
        // the ground every look record steps the physics. Each frame took the turn a full interval
        // after the last record, so 144 Hz gave 48 a second, 75 Hz 37.5, 60 Hz 60 or 30.
        var queue = new ControlQueue();
        var input = new ControlInput(queue);
        var random = new Random(fps);
        var now = 1000.0;
        var looks = 0;
        for (var frame = 0; frame < fps * 4; frame++)
        {
            now += (1.0 / fps) + ((random.NextDouble() - 0.5) * 2 * jitter);
            input.Look(3, 1);
            input.Update(now);
            looks += Enumerable.Range(0, queue.Count).Count(i => queue[i].Type == ControlType.Look);
            queue.Clear();
        }

        var expected = 4 * Math.Min(fps, 60);
        Assert.InRange(looks, expected - 2, expected + 1);
    }

    [Fact]
    public void LookRecordsDoNotBurstAfterAPause()
    {
        var queue = new ControlQueue();
        var input = new ControlInput(queue);
        var times = new List<double>();
        var now = 1000.0;
        for (var frame = 0; frame < 400; frame++)
        {
            now += 1.0 / 144;
            if (frame < 100 || frame >= 300)
            {
                input.Look(2, 0);
            }

            input.Update(now);
            if (Enumerable.Range(0, queue.Count).Any(i => queue[i].Type == ControlType.Look))
            {
                times.Add(now);
            }

            queue.Clear();
        }

        // After the pause the first record goes at once and the next a whole interval later.
        var resumed = times.FindIndex(time => time > 1000.0 + (300.0 / 144));
        Assert.True(times[resumed + 1] - times[resumed] >= ControlInput.LookInterval - ControlInput.LookSlack, $"{times[resumed + 1] - times[resumed]}");
        Assert.All(times.Zip(times.Skip(1)), pair => Assert.True(pair.Second - pair.First >= ControlInput.LookInterval - ControlInput.LookSlack - 1e-9));
    }

    [Fact]
    public void AFullQueueLosesNoButtonsNorTurns()
    {
        // A record the full queue did not take goes with a later frame: the buttons stay to send and
        // the turn stays summed (a stalled link could fill 240 records, and a released button was lost).
        var queue = new ControlQueue();
        var input = new ControlInput(queue);
        var now = 1000.0;
        while (queue.Count < ControlQueue.Capacity)
        {
            now += 0.01;
            input.Update(now);
        }

        input.Press(ControlButtons.Crouch);
        input.Look(5, 0);
        now += 0.02;
        input.Update(now);
        Assert.Equal(ControlQueue.Capacity, queue.Count);
        queue.Clear();
        now += 0.02;
        input.Update(now);
        var records = Enumerable.Range(0, queue.Count).Select(i => queue[i]).ToList();
        Assert.Contains(records, record => record.Type == ControlType.Buttons);
        Assert.Contains(records, record => record.Type == ControlType.Look);
        Assert.Equal(40, records.Sum(record => (int)record.Time));
    }

    [Fact]
    public void ActivateItemWritesItsUtf8Identifier()
    {
        var queue = new ControlQueue();
        var input = new ControlInput(queue);
        Assert.True(input.ActivateItem(1000, "item_potion_health"));
        Assert.Equal(ControlType.ActivateItem, queue[0].Type);
        Assert.Equal("item_potion_health"u8.ToArray(), queue[0].DataArray());
        Assert.False(input.ActivateItem(1001, new string('x', ControlRecord.MaxData + 1)));
    }

    [Fact]
    public void ARestartedClockClaimsNoDroppedTime()
    {
        // The host runs one tick for a gap of more than a second; a record claiming 250 ms of it would
        // take 200 ms of the player's credit for good.
        var queue = new ControlQueue();
        var input = new ControlInput(queue);
        input.Update(1000.0);
        input.Update(1000.01);
        input.Update(1003.0);
        Assert.Equal(ControlRecord.MaxTime, queue[queue.Count - 1].Time);
        input.RestartClock();
        input.Update(1006.0);
        Assert.Equal(0, queue[queue.Count - 1].Time);
    }

    private static ControlQueue Queue(params byte[] times)
    {
        var queue = new ControlQueue();
        foreach (var time in times)
        {
            var record = ControlRecord.Move(Vector3.Zero);
            record.Time = time;
            Assert.True(queue.Add(record, out _));
        }

        return queue;
    }

    private static void Receive(Player player, int first, params byte[] times)
    {
        foreach (var time in times)
        {
            var record = ControlRecord.Move(Vector3.UnitX);
            record.Time = time;
            record.Number = (ushort)first++;
            player.Receive(record);
        }
    }
}
