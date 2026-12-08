using Reclave.Audio;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AudioRateTests
{
    [Theory]
    [InlineData(7999, false)]
    [InlineData(8000, true)]
    [InlineData(44100, true)]
    [InlineData(48000, true)]
    [InlineData(48001, false)]
    [InlineData(0, false)]
    [InlineData(-11025, false)]
    public void SupportedRateMatchesTheDeviceRange(int sampleRate, bool expected)
    {
        // ReviewV4 No.236 (R4-1): DynamicSoundEffectInstance throws outside 8000-48000 Hz;
        // a damaged WAVEDESC must skip the voice, not the session.
        Assert.Equal(expected, SoundSystem.IsSupportedRate(sampleRate));
    }
}
