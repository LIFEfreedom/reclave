using System.Runtime.InteropServices;
using Reclave.Audio;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(UdpCollection.Name)]
public sealed class MusicTests
{
    [Fact]
    public void ClientBlockDefersPairAndRelationUntilLoadingFinishes()
    {
        using var game = GamePlay.In([]); var output = new Output(); game.Client.Music = output;
        game.Client.Registry.Set(0, "MUSIC", "A;B");
        var own = game.Client[game.Client.PlayerObject]!;
        var state = MemoryMarshal.Read<CharacterState>(own.State); state.BattleIntensity = 255;
        MemoryMarshal.Write(own.State.AsSpan(), in state);
        MusicBlock.Update(game.Client, loaded: false); Assert.Equal(0, output.Calls);
        MusicBlock.Update(game.Client, loaded: true);
        Assert.Equal(1, output.Calls); Assert.Equal("A;B", output.Pair); Assert.Equal(1, output.Intensity);
        game.Client.Music = null; MusicBlock.Update(game.Client, loaded: true);
    }

    private sealed class Output : IMusicOutput
    {
        public float MusicVolume { get; set; }
        public int Calls { get; private set; }
        public string? Pair { get; private set; }
        public float Intensity { get; private set; }
        public void PlayMusic(string atmosphere, string battle, bool fade = true) { }
        public void StopMusic(bool fade = true) { }
        public void UpdateMusic(string? pair, float intensity) { Calls++; Pair = pair; Intensity = intensity; }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(30)]
    [InlineData(50)]
    public void RealTimeAccumulatorKeepsSpringRateIndependentOfWakeFrequency(int milliseconds)
    {
        var mix = new MusicMixer(); var pair = mix.Play("A", "", true, false)!;
        for (var elapsed = 0; elapsed < 150; elapsed += milliseconds) { mix.Advance(TimeSpan.FromMilliseconds(milliseconds)); }
        Assert.Equal(0.10780889f, pair.Gain, 7);
        Assert.Throws<ArgumentOutOfRangeException>(() => mix.Advance(TimeSpan.FromTicks(-1)));
    }

    [Fact]
    public void SpringUsesOriginalFiftyMillisecondStepAndLinearAmplitude()
    {
        var mix = new MusicMixer(); var first = mix.Play("menu", "", true, false, fade: false)!;
        var next = mix.Play("atmosphere", "battle", true, true)!;
        for (var i = 0; i < 3; i++) { mix.Step(); }
        Assert.Equal(0.10780889f, next.AtmosphereGain, 7);
        Assert.Equal(1 - 0.10780889f, first.AtmosphereGain, 6);
        Assert.Equal(1, mix.Pairs.Sum(p => p.AtmosphereGain + p.BattleGain), 6);
        mix.Relation(1, smooth: false);
        Assert.Equal(next.Gain, next.BattleGain); Assert.Equal(0, next.AtmosphereGain);
        Assert.Throws<ArgumentOutOfRangeException>(() => mix.Relation(float.NaN));
    }

    [Fact]
    public void RepeatedPairDoesNotRestartAndSingleTrackResetsBattleRelation()
    {
        var mix = new MusicMixer(); var pair = mix.Play("A", "B", true, true, fade: false)!;
        mix.Relation(1, smooth: false);
        Assert.Null(mix.Play("a", "b", true, true)); Assert.Same(pair, mix.Current);
        var single = mix.Play("menu", "", true, false)!;
        Assert.Equal(0, single.Relation); mix.Relation(1); mix.Step();
        Assert.Equal(0.0225f, single.AtmosphereGain, 7); Assert.Equal(0, single.BattleGain);
    }

    [Fact]
    public void RapidThirdPairPreservesFadingVoicesAndEventuallyReleasesThem()
    {
        var mix = new MusicMixer(); var first = mix.Play("first", "", true, false, fade: false)!;
        var second = mix.Play("second", "", true, false)!;
        for (var i = 0; i < 11; i++) { mix.Step(); }
        var before = first.Gain; var other = second.Gain;
        var third = mix.Play("third", "", true, false)!;
        Assert.Equal(before, first.Gain); Assert.Equal(other, second.Gain); Assert.Equal(0, third.Gain);
        Assert.Equal(3, mix.Pairs.Count);
        for (var i = 0; i < 90; i++)
        {
            mix.Step();
            // Удаление двух неслышимых хвостов допускает потерю менее 0,0001 на каждый.
            Assert.InRange(mix.Pairs.Sum(p => p.Gain), 0.9998f, 1.000001f);
        }
        mix.Step(); Assert.Same(third, Assert.Single(mix.Pairs));
        Assert.True(third.Gain > 0.9999f);
    }

    [Fact]
    public void SilenceFadesInsteadOfCuttingAndMissingTracksIgnoreRelation()
    {
        var mix = new MusicMixer(); var first = mix.Play("menu", "", true, false, fade: false)!;
        mix.Play("", "", false, false); Assert.Equal(1, first.AtmosphereGain);
        mix.Step(); Assert.Equal(0.9775f, first.AtmosphereGain, 7);
        for (var i = 0; i < 90; i++) { mix.Step(); }
        Assert.Equal(0, Assert.Single(mix.Pairs).AtmosphereGain);
        var missing = mix.Play("not_found", "B", false, true, fade: false)!;
        mix.Relation(1); mix.Step(); Assert.Equal(0, missing.Relation); Assert.Equal(0, missing.BattleGain);
    }

    [Fact]
    public void ImmediateStopDuringFadeReleasesPairsAndAllowsSameTrackAgain()
    {
        var mix = new MusicMixer(); mix.Play("menu", "", true, false, fade: false);
        mix.Stop(); mix.Step(); Assert.Equal(2, mix.Pairs.Count);
        mix.Stop(fade: false); Assert.Empty(mix.Pairs); Assert.Null(mix.Current);
        Assert.NotNull(mix.Play("menu", "", true, false));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(128)]
    [InlineData(255)]
    public void ClientMusicUsesConfirmedIntensityInsteadOfPrediction(byte intensity)
    {
        using var game = GamePlay.In([]);
        var own = game.Client[game.Client.PlayerObject]!;
        var state = MemoryMarshal.Read<CharacterState>(own.State); state.BattleIntensity = intensity;
        MemoryMarshal.Write(own.State.AsSpan(), in state);
        var predicted = state; predicted.BattleIntensity = intensity == 0 ? (byte)255 : (byte)0;
        MemoryMarshal.Write(game.Client.Prediction.State, in predicted);
        Assert.Equal(intensity / 255f, MusicBlock.Intensity(game.Client));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LateClientReceivesCurrentCampaignPairAndWorldTransitionsRetainIt(bool udp)
    {
        using var harness = CampaignEquipmentTests.Harness(1, udp); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignEquipmentTests.Definition(music: "Light_01"), "light", 1); harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission")); harness.Frame(0); harness.Load();
        Assert.True(game.AdvanceCampaign(0, 8)); Assert.True(game.AdvanceCampaign(0, 12)); harness.Frame(0); harness.Load();
        Assert.True(game.AdvanceCampaign(0, 9)); harness.Frame(4);
        Assert.True(harness.WaitFor(() => harness.Clients[0].World.Registry.Get(0, "MUSIC") == "Light_01_A;Light_01_B"));
        var late = harness.Connect("late"); harness.Load(); harness.Frame(4);
        Assert.True(harness.WaitFor(() => late.World.Registry.Get(0, "MUSIC") == "Light_01_A;Light_01_B"));
        Assert.Equal(2, late.World.Registry.GetInt(0, "CAMPAIGNPHASE"));
    }
}
