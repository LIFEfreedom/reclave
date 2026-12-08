using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(UdpCollection.Name)]
public sealed class CharacterWaterSoundTests
{
    private static readonly TestBrush Pool = TestBrush.Box(new(-90, -90, 0), new(90, 90, 40), TestBsp.Water);

    [Theory]
    [InlineData(-0.5001f, 1)]
    [InlineData(-0.5f, 0)]
    [InlineData(0, 0)]
    [InlineData(2, 0)]
    public void OnlyAnArmedDownwardCrossingSounds(float velocity, int count)
    {
        var world = PhysicsTests.Level([Pool]);
        var sounds = new CharacterSounds(); var output = new Recorder();
        Tick(100); Tick(10); Tick(10); Tick(10);
        Assert.Equal(count, output.Own.Count);
        if (count != 0)
        {
            var sound = Assert.Single(output.Own);
            Assert.Equal("imp_water02b", sound.Name);
            Assert.Equal(0, sound.Position.X); Assert.Equal(0, sound.Position.Y);
            Assert.InRange(sound.Position.Z, 39.8f, 40.001f);
        }
        void Tick(float z) => sounds.TickWater(output, world.Physics, new ObjectCore { Velocity = new(0, 0, velocity) }, CharacterState.Default, new(0, 0, z));
    }

    [Theory]
    [InlineData(100)] // Сухая полоса.
    [InlineData(-20)] // Вся полоса в жидкости.
    [InlineData(38)] // Вода ниже 0,1H, хотя ступни ещё в ней.
    public void NoSurfaceMeansNoSplash(float z)
    {
        var world = PhysicsTests.Level([Pool]); var sounds = new CharacterSounds(); var output = new Recorder();
        sounds.TickWater(output, world.Physics, Falling, CharacterState.Default, new(0, 0, 100));
        sounds.TickWater(output, world.Physics, Falling, CharacterState.Default, new(0, 0, z));
        Assert.Empty(output.Own);
    }

    [Fact]
    public void InitialSurfaceAndUpwardExitStaySilentButReentrySounds()
    {
        var world = PhysicsTests.Level([Pool]); var sounds = new CharacterSounds(); var output = new Recorder();
        Tick(10, -2); Tick(10, -2); // Появление внутри полосы: таймер 0, затем +0,05, затем 0.
        Tick(100, 2); Tick(10, 2); // Выход и возвращение вверх не звучат.
        Tick(100, 2); Tick(10, -2); Tick(10, -2);
        Assert.Single(output.Own);
        void Tick(float z, float v) => sounds.TickWater(output, world.Physics, new ObjectCore { Velocity = new(0, 0, v) }, CharacterState.Default, new(0, 0, z));
    }

    [Fact]
    public void PositiveRippleTimerNeedsTwoOutsideTicksToArm()
    {
        var world = PhysicsTests.Level([Pool]); var sounds = new CharacterSounds(); var output = new Recorder();
        Tick(10); Tick(100); Tick(10); Assert.Empty(output.Own); // +0,05 → 0 вне полосы.
        Tick(100); Tick(100); Tick(10); Assert.Single(output.Own);
        void Tick(float z) => sounds.TickWater(output, world.Physics, Falling, CharacterState.Default, new(0, 0, z));
    }

    [Fact]
    public void DeadTicksDoNotArmOrConsumeTheTimer()
    {
        var world = PhysicsTests.Level([Pool]); var sounds = new CharacterSounds(); var output = new Recorder();
        var dead = Falling; dead.Flags |= CharacterFlags.Dead;
        sounds.TickWater(output, world.Physics, dead, CharacterState.Default, new(0, 0, 100));
        sounds.TickWater(output, world.Physics, Falling, CharacterState.Default, new(0, 0, 10));
        Assert.Empty(output.Own);
        sounds.TickWater(output, world.Physics, Falling, CharacterState.Default, new(0, 0, 100));
        sounds.TickWater(output, world.Physics, Falling, CharacterState.Default, new(0, 0, 100));
        sounds.TickWater(output, world.Physics, dead, CharacterState.Default, new(0, 0, 10));
        sounds.TickWater(output, world.Physics, Falling, CharacterState.Default, new(0, 0, 10));
        Assert.Single(output.Own);
    }

    [Fact]
    public void PredictionCopyKeepsTheTimerAndMutedReplayConsumesItsCrossing()
    {
        var world = PhysicsTests.Level([Pool]); var sounds = new CharacterSounds(); var output = new Recorder();
        sounds.TickWater(null, world.Physics, Falling, CharacterState.Default, new(0, 0, 100));
        var copy = new CharacterSounds(); copy.CopyFrom(sounds);
        copy.TickWater(output, world.Physics, Falling, CharacterState.Default, new(0, 0, 10));
        Assert.Single(output.Own);
        sounds.TickWater(null, world.Physics, Falling, CharacterState.Default, new(0, 0, 10));
        sounds.TickWater(output, world.Physics, Falling, CharacterState.Default, new(0, 0, 10));
        Assert.Single(output.Own);
    }

    [Theory]
    [InlineData(10, 0)]
    [InlineData(28, 1)]
    [InlineData(80, 1)]
    public void TheProbeUsesStandingHeightAndWorldCoordinates(byte height, int count)
    {
        var world = PhysicsTests.Level([Pool]); var sounds = new CharacterSounds(); var output = new Recorder();
        var state = CharacterState.Default with { Height = height, CrouchHeight = 8 };
        var core = Falling; core.Flags |= CharacterFlags.Crouching;
        sounds.TickWater(output, world.Physics, core, state, new(12, -9, 100));
        sounds.TickWater(output, world.Physics, core, state, new(12, -9, 10));
        Assert.Equal(count, output.Own.Count);
        if (count != 0) { Assert.Equal(new Vector2(12, -9), new Vector2(output.Own[0].Position.X, output.Own[0].Position.Y)); }
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 3)]
    [InlineData(false, 3)]
    public void ThePlayedCharacterSoundsOnceThroughLagAndRepeatedPrediction(bool predicted, int frames)
    {
        using var game = GamePlay.With([], files => files.AddWorld("Room.xw", TestBsp.Level(1000, 500, [Pool])), lag: 2, frames: frames);
        game.Client.Prediction.Enabled = predicted;
        var output = new Recorder(); game.Client.Sound = output;
        var player = game.Server.Players[0]!.Object;
        Assert.True(game.Server.Physics.Place(player, Matrix4x4.CreateTranslation(0, 0, 150)));
        game.Server.Physics.SetVelocity(player, new(0, 0, -2));
        for (var t = 0; t < 90; t++) { game.Frame(); }
        Assert.Single(output.Own, s => s.Name == "imp_water02b");
        Assert.Empty(output.Server);
        var obj = game.Client[player]!;
        for (var repeat = 0; repeat < 4; repeat++) { obj.Class.OnRefresh(obj, game.Client); }
        Assert.Single(output.Own, s => s.Name == "imp_water02b");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachObserverGetsOneLocalSplashAndNoServerSound(bool udp)
    {
        var files = TestWorld.Files(); files.AddWorld("Pool.xw", TestBsp.Level(100, 500, [Pool]));
        using var harness = new Harness(2, files: files, world: "Pool", udp: udp, level:
        [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        harness.Load();
        var outputs = new[] { new Recorder(), new Recorder() };
        for (var i = 0; i < 2; i++) { harness.Clients[i].World.Sound = outputs[i]; }
        var actor = harness.World.Create(TestWorld.Node("npc", ("CLASSNAME", "Character"), ("ORIGIN", "0,0,150"), ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Hold"), ("AI_PERSONALITY", "Passive"), ("WATERSPLASHSOUND", "wrong_sound")));
        for (var t = 0; t < 100; t++)
        {
            harness.Frame();
            if (udp) { Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World.ServerTick == harness.World.Tick))); }
        }
        Assert.All(outputs, output => { Assert.Single(output.Own, s => s.Name == "imp_water02b"); Assert.Empty(output.Server); });
        var first = outputs[0].Own.Single(s => s.Name == "imp_water02b");
        Assert.Equal(first, outputs[1].Own.Single(s => s.Name == "imp_water02b"));
        Assert.NotNull(harness.Clients[0].World[actor]);
    }

    private static ObjectCore Falling => new() { Velocity = new(0, 0, -2) };
    private sealed class Recorder : ISoundOutput
    {
        public List<(string Name, Vector3 Position)> Own { get; } = [];
        public List<SoundEvent> Server { get; } = [];
        public void PlayOwn(string sound, Vector3 position) => Own.Add((sound, position));
        public void Play(in SoundEvent sound) => Server.Add(sound);
        public void Loop(int index, int slot, int sound, Vector3 position) { }
        public void Speak(int index, int sound, Vector3 position) { }
    }
}
