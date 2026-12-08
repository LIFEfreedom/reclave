using Reclave.Engine;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class CharacterLodOptionTests
{
    // Результаты исходного GW1003FAA2..1003FAE5, FPCW027F, включая отрицательный остаток при OPTIONS20=10.
    [Theory]
    [InlineData(0, 1065353216u)]
    [InlineData(1, 1063675494u)]
    [InlineData(2, 1061997773u)]
    [InlineData(3, 1060320051u)]
    [InlineData(4, 1058642330u)]
    [InlineData(5, 1056964608u)]
    [InlineData(6, 1053609164u)]
    [InlineData(7, 1050253721u)]
    [InlineData(8, 1045220556u)]
    [InlineData(9, 1036831947u)]
    [InlineData(10, 2994733056u)]
    [InlineData(-1, 1065353216u)]
    [InlineData(11, 2994733056u)]
    public void OriginalX87BiasSurvivesSaveAndReload(int option, uint expectedBits)
    {
        var settings = new PlayerPreferences();
        settings.SetOption(20, option);
        Assert.Equal(expectedBits, BitConverter.SingleToUInt32Bits(settings.CharacterLodBias));
        Assert.Equal(Math.Clamp(option, 0, 10), settings.OptionValue(20));
        var directory = Path.Combine(Path.GetTempPath(), "reclave-lod-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "options.cfg");
            settings.Save(path);
            var loaded = PlayerPreferences.Load(path);
            Assert.Equal(expectedBits, BitConverter.SingleToUInt32Bits(loaded.CharacterLodBias));
            Assert.Equal(Math.Clamp(option, 0, 10), loaded.OptionValue(20));
            loaded.SetOption(20, 0);
            loaded.SetOption(20, option);
            Assert.Equal(expectedBits, BitConverter.SingleToUInt32Bits(loaded.CharacterLodBias));
            Assert.Equal(settings.ModelLodOffset, loaded.ModelLodOffset);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
