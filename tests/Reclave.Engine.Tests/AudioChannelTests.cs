using Reclave.Audio;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AudioChannelTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(6, false)]
    [InlineData(7, false)]
    [InlineData(-1, false)]
    public void SupportedChannelsAcceptsOnlyMonoAndStereo(int channels, bool expected)
    {
        // ReviewV5 #257 (R5-1): DynamicSoundEffectInstance takes Mono or Stereo only;
        // with 3+ channels the submitted buffer is not a whole number of frames and
        // SubmitBuffer throws ArgumentException on the game thread, ending the session.
        Assert.Equal(expected, SoundSystem.IsSupportedChannels(channels));
    }
}
