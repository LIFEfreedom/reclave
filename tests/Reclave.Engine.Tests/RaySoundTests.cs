using System.Numerics;
using Reclave.Audio;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Protocol;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(UdpCollection.Name)]
public sealed class RaySoundTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void InstantTraceReachesBothObserversOnceWithItsFullSegment(bool udp, bool hit)
    {
        using var harness = new Harness(2, udp: udp);
        var outputs = harness.Clients.Select(_ => new Recorder()).ToArray();
        for (var i = 0; i < outputs.Length; i++) harness.Clients[i].World.Sound = outputs[i];
        harness.Load();
        harness.Frame();
        if (hit) harness.World.Create(TestWorld.Node("wall", ("CLASSNAME", "Probe"),
            ("ORIGIN", "30,0,50"), ("PHYSPRIM0", "BOX,1,10,10,0,0,0,,PHYSMODEL,0")));
        harness.World.Create(TestWorld.Node("shot", ("CLASSNAME", "Instant"), ("ORIGIN", "2.75,0,50"),
            ("MOVEOUT", "3"), ("STARTOFFSET", "4"), ("SOUND_LRP", "LRP01"), ("SOUND_HITWORLD", "impact")));
        var source = Assert.Single(harness.World.Sounds, sound => sound.Sound == harness.World.SoundNumber("LRP01"));
        Assert.Equal(2, source.Mode);
        Assert.Equal(new Vector3(2.75f, 0, 50), source.Position);
        Assert.Equal(new Vector3(hit ? 26.25f : 500, 0, 0), source.Direction);
        Assert.Equal(1, source.Volume);
        harness.Frame();
        Assert.True(harness.WaitFor(() => outputs.All(output => output.Played.Any(sound => sound.Mode == 2))));
        for (var i = 0; i < outputs.Length; i++)
        {
            var sound = Assert.Single(outputs[i].Played, sound => sound.Mode == 2);
            Assert.Equal(SoundEvent.FromRecord(source.ToRecord()), sound);
            Assert.Equal("SND:LRP01", harness.Clients[i].World.Resources.NameOf(sound.Sound));
            if (hit)
            {
                var impact = Assert.Single(outputs[i].Played, sound => sound.Mode == 0);
                Assert.Equal(new Vector3(29, 0, 50), impact.Position);
                Assert.Equal(1, impact.Volume);
                Assert.Equal(sound, outputs[i].Played[0]);
            }
        }
        harness.Frame(3);
        Assert.True(harness.WaitFor(() => harness.Clients.All(client => client.World.ServerTick == harness.World.Tick)));
        Assert.All(outputs, output => Assert.Single(output.Played, sound => sound.Mode == 2));
    }

    [Theory]
    [InlineData(0, -20, 7, 0)]
    [InlineData(0, 0, 7, 0)]
    [InlineData(0, 25, 7, 25)]
    [InlineData(0, 100, 7, 100)]
    [InlineData(0, 120, 7, 100)]
    [InlineData(0, 25, 0, 25)]
    [InlineData(0, 25, -7, 25)]
    [InlineData(10, 5, 1, 5)]
    [InlineData(10, -5, 1, 0)]
    public void SegmentSourceClampsToTheNearestEndpointOrSide(float start, float x, float y, float expectedX)
    {
        var direction = new Vector3(start == 10 ? -10 : 100, 0, 0);
        var position = new Vector3(start, 0, 0);
        var listener = new Vector3(x, y, 0);
        var point = SoundPlacement.SegmentPoint(position, direction, listener);
        Assert.Equal(new Vector3(expectedX, 0, 0), point);
    }

    [Fact]
    public void DegenerateSegmentUsesItsStartWithoutNaN()
    {
        Assert.Equal(new Vector3(2, 3, 4), SoundPlacement.SegmentPoint(new(2, 3, 4), Vector3.Zero, new(99)));
        Assert.Equal(new Vector3(1, 2, 3), SoundPlacement.SegmentPoint(Vector3.Zero, new(2, 4, 6), new(1, 2, 3)));
    }

    [Fact]
    public void LongSegmentKeepsTheOriginalX87IntermediatePrecision()
    {
        var point = SoundPlacement.SegmentPoint(new(-32000, 10, 500), new(30000, -200, 900), new(-2000, -170, 1400));
        Assert.Equal(new Vector3(-2000.13232421875f, -189.99911499023438f, 1399.9959716796875f), point);
    }

    private sealed class Recorder : ISoundOutput
    {
        public List<SoundEvent> Played { get; } = [];
        public void Play(in SoundEvent sound) => Played.Add(sound);
        public void PlayOwn(string sound, Vector3 position) { }
        public void Speak(int index, int sound, Vector3 position) { }
        public void Loop(int index, int slot, int sound, Vector3 position) { }
    }
}
