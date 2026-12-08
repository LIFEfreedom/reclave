using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Protocol;
using Xunit;
using static Reclave.Engine.Tests.PhysicsTests;

namespace Reclave.Engine.Tests;

/// <summary>Object sounds: the sound class, tick sounds in updates and loops on the client.</summary>
public class SoundTests
{
    [Fact]
    public void ASoundObjectLoopsAndPlaysAtRandom()
    {
        var world = Room(TestWorld.Node("snd", ("CLASSNAME", "sound"), ("TARGETNAME", "snd"), ("ORIGIN", "10,20,30"), ("SOUND", "amb_wind"),
            ("RANDOMSOUND0_SOUND", "bird"), ("RANDOMSOUND0_MINTIME", "0.5"), ("RANDOMSOUND0_MAXTIME", "1")));
        var sound = world.FindAll("SND")[0];
        Assert.Equal("SND:amb_wind", world.Resources.NameOf(sound.Core.Sound0));
        Assert.Equal(ObjectFlags.None, sound.Core.Flags & (ObjectFlags.Invisible | ObjectFlags.NoRefresh));
        var birds = 0;
        for (var tick = 0; tick < 60; tick++)
        {
            world.Simulate();
            foreach (var played in world.Sounds)
            {
                Assert.Equal("SND:bird", world.Resources.NameOf(played.Sound));
                Assert.Equal(new Vector3(10, 20, 30), played.Position);
                birds++;
            }
        }

        Assert.InRange(birds, 3, 6);
    }

    [Fact]
    public void ARandomSoundWithoutTimesPlaysEveryHalfToWholeMinute()
    {
        var world = Room(TestWorld.Node("snd", ("CLASSNAME", "sound"), ("TARGETNAME", "snd"), ("RANDOMSOUND0_SOUND", "dog")));
        var start = world.Tick;
        var ticks = new List<int>();
        for (var tick = 0; tick < 2500; tick++)
        {
            world.Simulate();
            ticks.AddRange(world.Sounds.Select(_ => world.Tick));
        }

        Assert.InRange(ticks.Count, 2, 5);
        Assert.InRange(ticks[0] - start, 1, 1200);
        Assert.All(ticks.Zip(ticks.Skip(1), (a, b) => b - a), gap => Assert.InRange(gap, 600, 1200));
    }

    [Fact]
    public void AStaticLoopsItsSound()
    {
        // SOUND is SOUND0: the engine read it and left the slot empty (Р15).
        var world = Room(TestWorld.Node("rock", ("CLASSNAME", "static"), ("TARGETNAME", "rock"), ("SOUND", "amb_water"), ("SOUND1", "amb_wind")));
        var rock = world.FindAll("ROCK")[0];
        Assert.Equal("SND:amb_water", world.Resources.NameOf(rock.Core.Sound0));
        Assert.Equal("SND:amb_wind", world.Resources.NameOf(rock.Core.Sound1));
    }

    [Fact]
    public void AWaitingSoundIsQuietUntilSpawned()
    {
        var world = Room(TestWorld.Node("snd", ("CLASSNAME", "sound"), ("TARGETNAME", "snd"), ("SOUND1", "hum"), ("WAITSPAWN", "1")));
        var sound = world.FindAll("SND")[0];
        Assert.Equal(0, sound.Core.Sound1);
        Assert.Equal(1, world.Send(sound.Index, new ObjectMessage(GameMessages.WaitSpawn)));
        Assert.Equal("SND:hum", world.Resources.NameOf(sound.Core.Sound1));
        Assert.Equal(ObjectFlags.NoRefresh, sound.Core.Flags & (ObjectFlags.Invisible | ObjectFlags.NoRefresh));
    }

    [Fact]
    public void SoundRecordsKeepWholeUnitsAndTheDirectionOfASegment()
    {
        var sound = new SoundEvent(new Vector3(1.9f, -2.5f, 40000), 7, SoundRecord.Segment, 1.5f, new Vector3(0, 0, 64));
        var writer = new NetWriter(16);
        sound.ToRecord().Write(ref writer);
        var reader = new NetReader(writer.Written);
        var back = SoundEvent.FromRecord(SoundRecord.Read(ref reader));
        Assert.True(reader.End);
        Assert.Equal(new SoundEvent(new Vector3(1, -2, short.MaxValue), 7, 2, 1, new Vector3(0, 0, 64)), back);
    }

    [Fact]
    public void UpdatesBringTheTicksSoundsAndClientsKeepTheLoops()
    {
        using var harness = new Harness(1, level:
        [
            TestWorld.Node("snd", ("CLASSNAME", "sound"), ("TARGETNAME", "snd"), ("ORIGIN", "10,20,30"), ("SOUND", "amb_wind")),
            TestWorld.Node("probe", ("CLASSNAME", "Probe"), ("TARGETNAME", "probe"), ("ORIGIN", "5,5,5")),
        ]);
        var output = new RecordingSound();
        harness.Clients[0].World.Sound = output;
        harness.Load();
        var loop = harness.World.FindAll("SND")[0];
        var probe = harness.World.FindAll("PROBE")[0];
        harness.Frame();
        Assert.Equal((loop.Core.Sound0, new Vector3(10, 20, 30)), output.Loops[(loop.Index, 0)]);
        Assert.Empty(output.Played);

        harness.World.Send(probe.Index, new ObjectMessage(ObjectMessages.PlaySound, Data: "door_creak"));
        harness.World.PlaySound(new Vector3(1, 2, 3), harness.World.SoundNumber("bell"), 1, 0.5f);
        harness.Frame();
        Assert.Equal(2, output.Played.Count);
        Assert.Equal("SND:door_creak", harness.Clients[0].World.Resources.NameOf(output.Played[0].Sound));
        Assert.Equal(new Vector3(5, 5, 5), output.Played[0].Position);
        Assert.Equal(1, output.Played[1].Mode);
        Assert.Equal(127 / 255f, output.Played[1].Volume);

        harness.World.Destroy(loop.Index);
        harness.Frame();
        Assert.False(output.Loops.ContainsKey((loop.Index, 0)));
    }

    private static ServerWorld Room(params RegistryNode[] objects) => PhysicsTests.Room(objects);

    [Fact]
    public void LoopVelocityUsesNetworkTicksAndStopsOnTheNextStationaryTick()
    {
        using var harness = new Harness(1, level:
        [TestWorld.Node("snd", ("CLASSNAME", "sound"), ("TARGETNAME", "snd"), ("ORIGIN", "10,20,30"), ("SOUND", "amb_wind"))]);
        var output = new RecordingSound();
        harness.Clients[0].World.Sound = output;
        harness.Load();
        var loop = harness.World.FindAll("SND")[0];
        loop.Core.Flags &= ~ObjectFlags.NoRefresh;
        harness.Frame();
        Assert.Equal(Vector3.Zero, output.Velocities[(loop.Index, 0)]);
        loop.Core.Position += new Vector3(3, 4, 0);
        harness.Frame();
        Assert.Equal(new Vector3(60, 80, 0), output.Velocities[(loop.Index, 0)]);
        harness.Frame();
        Assert.Equal(Vector3.Zero, output.Velocities[(loop.Index, 0)]);
    }

    private sealed class RecordingSound : ISoundOutput
    {
        public List<SoundEvent> Played { get; } = [];

        public Dictionary<(int Index, int Slot), (int Sound, Vector3 Position)> Loops { get; } = [];
        public Dictionary<(int Index, int Slot), Vector3> Velocities { get; } = [];
        public void Loop(int index, int slot, int sound, Vector3 position, Vector3 velocity)
        {
            Loop(index, slot, sound, position);
            Velocities[(index, slot)] = velocity;
        }

        public List<(string Sound, Vector3 Position)> Own { get; } = [];

        public List<(int Index, int Sound, Vector3 Position)> Spoken { get; } = [];

        public void Play(in SoundEvent sound) => Played.Add(sound);

        public void PlayOwn(string sound, Vector3 position) => Own.Add((sound, position));

        public void Speak(int index, int sound, Vector3 position) => Spoken.Add((index, sound, position));

        public void Loop(int index, int slot, int sound, Vector3 position)
        {
            if (sound == 0)
            {
                Loops.Remove((index, slot));
            }
            else
            {
                Loops[(index, slot)] = (sound, position);
            }
        }
    }
}
