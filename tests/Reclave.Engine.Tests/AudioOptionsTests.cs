using System.Numerics;
using Reclave.Audio;
using Reclave.Formats.Sounds;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AudioOptionsTests
{
    [Theory]
    [InlineData(0, 1)] [InlineData(10, 1)] [InlineData(55, .25f)] [InlineData(100, 0)] [InlineData(101, 0)]
    public void SoftwareDistanceRetainsOriginalSquaredFalloff(float distance, float gain)
    {
        var placement = SoundPlacement.Calculate(new(distance, 0, 0), Vector3.UnitX, 10, 100, true, true, false);
        Assert.Equal(gain, placement.Gain, 6);
        Assert.False(placement.Native3D);
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(2, .2f)] [InlineData(10, .5f)] [InlineData(-10, -.5f)]
    public void SoftwarePanWeakensInsideMinimumAndClamps(float position, float pan)
    {
        Assert.Equal(pan, SoundPlacement.Calculate(new(position, 0, 0), Vector3.UnitX, 10, 100, true, true, false).Pan, 6);
    }

    [Theory]
    [InlineData(0, 1)] [InlineData(70, 1)] [InlineData(85, .5f)] [InlineData(100, 0)] [InlineData(101, 0)]
    public void NativeMonoUsesNormalizedPositionAndOriginalOuterTail(float distance, float gain)
    {
        var placement = SoundPlacement.Calculate(new(distance, 0, 0), Vector3.UnitX, 10, 100, true, true, true);
        Assert.True(placement.Native3D);
        Assert.Equal(gain, placement.Gain, 6);
        Assert.Equal(new Vector3(distance / 10, 0, 0), placement.Offset);
    }

    [Fact]
    public void StereoAndUiUseSoftwareFallbackWithOriginalPointSixGain()
    {
        var stereo = SoundPlacement.Calculate(new(55, 0, 0), Vector3.UnitX, 10, 100, true, false, true);
        Assert.False(stereo.Native3D); Assert.Equal(.15f, stereo.Gain, 6); Assert.Equal(.5f, stereo.Pan);
        var ui = SoundPlacement.Calculate(new(1000, 0, 0), Vector3.UnitX, 10, 100, false, true, true);
        Assert.False(ui.Native3D); Assert.Equal(.6f, ui.Gain); Assert.Equal(0, ui.Pan);
        Assert.Equal(1, SoundPlacement.Calculate(Vector3.Zero, Vector3.UnitX, 200, 100, true, true, false).Gain);
    }

    [Fact]
    public void SavedAudioPreferencesApplyToFreshAndExistingOutput()
    {
        var directory = Path.Combine(Path.GetTempPath(), "enclave-audio-options-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "User.cfg");
            var preferences = new PlayerPreferences();
            preferences.SetOption(4, 2); preferences.SetOption(5, 9); preferences.SetOption(27, 1);
            preferences.Save(path);
            using var output = new SoundSystem(SoundCatalog.Load(directory), _ => "");
            output.ApplyPreferences(LevelsOf(PlayerPreferences.Load(path)));
            Assert.Equal(.2f, output.Volume); Assert.Equal(.9f, output.MusicVolume, 6); Assert.True(output.Sound3D);
            preferences.SetOption(4, 0); preferences.SetOption(5, 0); preferences.SetOption(27, 0);
            output.ApplyPreferences(LevelsOf(preferences));
            Assert.Equal(0, output.Volume); Assert.Equal(0, output.MusicVolume); Assert.False(output.Sound3D);
        }
        finally { Directory.Delete(directory, true); }
    }

    private static SoundLevels LevelsOf(PlayerPreferences preferences) =>
        new(preferences.SoundVolume, preferences.MusicVolume, preferences.Sound3D);
}
