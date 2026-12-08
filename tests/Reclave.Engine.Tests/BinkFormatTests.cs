using Reclave.Formats.Videos;
using Reclave.Media;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>ReviewV6 #287 (#258 rest): an out-of-range Bink track is resampled into
/// the playable format instead of going silent.</summary>
public sealed class BinkFormatTests
{
    [Theory]
    [InlineData(96000, 2, 48000, 2)]
    [InlineData(4000, 1, 8000, 1)]
    [InlineData(44100, 2, 44100, 2)]
    [InlineData(22050, 6, 22050, 2)]
    [InlineData(96000, 6, 48000, 2)]
    [InlineData(4000, 0, 8000, 1)]
    public void PlaybackFormatClampsIntoThePlayableRange(int rate, int channels, int expectedRate, int expectedChannels)
    {
        var format = BinkDecoder.PlaybackFormat(new BinkAudioTrack(1, 1, rate, channels));
        Assert.Equal((expectedRate, expectedChannels), format);
    }

    [Fact]
    public void AudioArgumentsCarryTheClampedFormat()
    {
        // ReviewV6 #287 (#258 rest): the -ar/-ac ffmpeg is actually given are
        // the clamped values - feeding it the track's own 96000/6 used to pass
        // every PlaybackFormat test above.
        var args = BinkDecoder.AudioArguments(["-i", "x.bik"], new BinkAudioTrack(1, 1, 96000, 6));
        Assert.Equal("48000", args[Array.IndexOf(args, "-ar") + 1]);
        Assert.Equal("2", args[Array.IndexOf(args, "-ac") + 1]);
    }
}
