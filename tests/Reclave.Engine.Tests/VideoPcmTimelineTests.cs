using Reclave.Audio;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class VideoPcmTimelineTests
{
    [Theory]
    [InlineData(1)] [InlineData(2)]
    public void RecoverySkipsPastButRetainsFutureSamples(int channels)
    {
        var time = new VideoPcmTimeline(16000, channels, 10);
        var bytes = 1600 * channels * 2;
        Assert.Equal(0, time.Offset(9, bytes));
        Assert.Equal(800 * channels * 2, time.Offset(10.05, bytes));
        Assert.Equal(bytes, time.Offset(11, bytes));
        Assert.Equal(10.1, time.EndSeconds(bytes), 10);
        Assert.True(time.EndSeconds(bytes) > 10.05); // Без устройства эту порцию пока нельзя выбрасывать.
        time.Advance(bytes);
        Assert.Equal(10.1, time.Seconds, 10);
        Assert.Equal(0, time.Offset(10.05, bytes));
    }

    [Fact]
    public void ManyPacketsKeepSampleClockWithoutAccumulatedRounding()
    {
        var time = new VideoPcmTimeline(44100, 2, 3.2);
        for (var i = 0; i < 10000; i++) { time.Advance(441 * 4); }
        Assert.Equal(103.2, time.Seconds);
    }

    [Theory]
    [InlineData(-1)] [InlineData(1)] [InlineData(3)]
    public void RejectsUnalignedStereoPacket(int bytes)
    {
        var time = new VideoPcmTimeline(16000, 2);
        Assert.Throws<ArgumentOutOfRangeException>(() => time.Advance(bytes));
        Assert.Throws<ArgumentOutOfRangeException>(() => time.Offset(0, bytes));
    }
}
