using System.Buffers.Binary;
using Reclave.Formats.Registry;
using Reclave.Formats.Videos;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class BinkInfoTests
{
    [Theory]
    [InlineData("End_Credits_L", 1)]
    [InlineData("end_credits_d", 2)]
    [InlineData("STD01", 0)]
    public void CampaignCreditsUseTheVideoNameRatherThanTheStorybookId(string video, int kind)
    { Assert.Equal(kind, new StorybookData(RegistryText.Parse("*VIDEO " + video)).CreditsKind); }

    [Fact]
    public void SelectsTrackIdRatherThanOrdinalAndFallsBackToZero()
    {
        using var stream = new MemoryStream(File()); var info = BinkInfo.Read(stream);
        Assert.Equal(16, info.Width); Assert.Equal(8, info.Height); Assert.Equal(512, info.FrameBytes);
        Assert.Equal(25, info.FrameRate); Assert.Equal(0.08, info.Duration);
        Assert.Equal(2, info.SelectAudio(1)!.Value.StreamIndex);
        Assert.Equal(1, info.SelectAudio(999)!.Value.StreamIndex);
        Assert.Equal(44100, info.Audio[1].SampleRate); Assert.Equal(2, info.Audio[1].Channels);
    }

    [Theory]
    [InlineData(20, 0)]
    [InlineData(32, 0)]
    [InlineData(40, 257)]
    [InlineData(68, 2)]
    public void RejectsUnsafeHeaderOrFrameIndex(int offset, uint value)
    {
        var file = File(); BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(offset), value);
        using var stream = new MemoryStream(file);
        Assert.Throws<InvalidDataException>(() => BinkInfo.Read(stream));
    }

    [Fact]
    public void RejectsTruncatedContainerAndBadSignature()
    {
        var file = File(); using var shortFile = new MemoryStream(file[..32]);
        Assert.Throws<InvalidDataException>(() => BinkInfo.Read(shortFile));
        file[0] = (byte)'X'; using var bad = new MemoryStream(file);
        Assert.Throws<InvalidDataException>(() => BinkInfo.Read(bad));
    }

    [Fact]
    public void StorybookKeepsOverlappingLinesAndRepairsKnownMissingDecimal()
    {
        var book = new StorybookData(RegistryText.Parse("""
            *STORYBOOK { *VIDEO STD01_01 *STRBASE prefix_ *SOUND ignored
                *SUBTITLES { *0 "10|20" *1 "16|20" *21 "92 0|100" }
            }
            """));
        Assert.Equal(["prefix_0", "prefix_1"], book.ActiveSubtitles(20));
        Assert.Empty(book.ActiveSubtitles(20.01)); Assert.True(book.RepairedDecimal);
        Assert.Equal(["prefix_21"], book.ActiveSubtitles(92));
        Assert.Equal("STD01_01", book.Video);
    }

    [Theory]
    [InlineData("*VIDEO ../outside")]
    [InlineData("*VIDEO movie *SUBTITLES { *0 NaN|2 }")]
    [InlineData("*VIDEO movie *SUBTITLES { *0 2|1 }")]
    public void StorybookRejectsInvalidPathAndTime(string text) =>
        Assert.Throws<InvalidDataException>(() => new StorybookData(RegistryText.Parse(text)));

    private static byte[] File()
    {
        var file = new byte[128];
        var header = new uint[] { 0x694B4942, 120, 2, 30, 0, 16, 8, 25, 1, 0, 2, 1024, 1024, 0x2000AC44, 0x2000AC44, 0, 1, 80, 100 };
        for (var i = 0; i < header.Length; i++) { BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(i * 4), header[i]); }
        return file;
    }
}
