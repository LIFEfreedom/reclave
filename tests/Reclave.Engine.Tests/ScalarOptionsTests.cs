using Reclave.Engine;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class ScalarOptionsTests
{
    private static readonly int[] WorldMediumWithCharacterLow = [1, 3, 1, 1, 1, 0, 1, 1];
    private static readonly int[] WorldLowWithCharacterHigh = [3, 0, 3, 3, 3, 2, 3, 3];
    // GW1003EDA0: значения отсутствующих переменных; ID13/14 зависят от устройства.
    [Theory]
    [InlineData(4, 10)] [InlineData(5, 7)] [InlineData(6, 0)] [InlineData(7, 5)]
    [InlineData(8, 1)] [InlineData(9, 1)] [InlineData(10, 1)] [InlineData(15, 2)]
    [InlineData(16, 2)] [InlineData(18, 1)] [InlineData(19, 1)] [InlineData(20, 10)]
    [InlineData(21, 5)] [InlineData(22, 1)] [InlineData(23, 10)] [InlineData(25, 1)]
    [InlineData(26, 0)] [InlineData(27, 0)]
    public void OriginalScalarDefaults(int id, int expected)
        => Assert.Equal(expected, new PlayerPreferences().OptionValue(id));

    [Theory]
    [InlineData(4, 10)] [InlineData(5, 10)] [InlineData(6, 1)] [InlineData(7, 10)]
    [InlineData(8, 1)] [InlineData(9, 1)] [InlineData(10, 1)] [InlineData(15, 3)]
    [InlineData(16, 3)] [InlineData(18, 1)] [InlineData(19, 2)] [InlineData(20, 10)]
    [InlineData(21, 10)] [InlineData(22, 1)] [InlineData(23, 20)] [InlineData(25, 1)]
    [InlineData(26, 16)] [InlineData(27, 1)] [InlineData(30, 1)] [InlineData(31, 1)]
    public void EveryScalarAcceptsItsEntireRangeAndClampsOutsideIt(int id, int maximum)
    {
        var settings = new PlayerPreferences();
        settings.SetOption(id, -1); Assert.Equal(0, settings.OptionValue(id));
        settings.SetOption(id, maximum + 1); Assert.Equal(maximum, settings.OptionValue(id));
        for (var value = 0; value <= maximum; value++)
        { settings.SetOption(id, value); Assert.Equal(value, settings.OptionValue(id)); }
    }

    [Fact]
    public void WorldTextureQualityUsesWorstWorldClassAndDoesNotChangeCharacterTextures()
    {
        WithConfig("R_PICMIP0=1\nR_PICMIP2=2\nR_PICMIP5=3\nR_PICMIP1=3\n", settings =>
        {
            Assert.Equal(1, settings.OptionValue(15));
            Assert.Equal(0, settings.OptionValue(16));
            settings.SetOption(15, 2);
            Assert.Equal(WorldMediumWithCharacterLow, Enumerable.Range(0, 8).Select(settings.TexturePicmip));
            settings.SetOption(16, 3);
            Assert.Equal(0, settings.TexturePicmip(1));
            Assert.Equal(2, settings.OptionValue(15));
            settings.SetOption(15, -1);
            Assert.Equal(WorldLowWithCharacterHigh, Enumerable.Range(0, 8).Select(settings.TexturePicmip));
            settings.SetOption(15, 4);
            Assert.All(Enumerable.Range(0, 8), index => Assert.Equal(0, settings.TexturePicmip(index)));
        });
    }

    [Fact]
    public void UnknownPicmipClassFiveIsNotInventedDuringSave()
    {
        var defaults = new PlayerPreferences();
        Assert.Throws<InvalidOperationException>(() => defaults.TexturePicmip(5));
        Assert.False(defaults.TryTexturePicmip(5, out _));
        Assert.True(defaults.TryTexturePicmip(1, out var characterPicmip));
        Assert.Equal(1, characterPicmip);
        Assert.Throws<ArgumentOutOfRangeException>(() => defaults.TexturePicmip(8));
        WithSaved(defaults, path =>
        {
            Assert.Equal(56, File.ReadAllLines(path).Length); // Включая REMAKE_FLARES, REMAKE_ALLYHIGHLIGHT, REMAKE_MAGICGLOW, разблокировку Dark и 13 строк пада.
            Assert.Contains("REMAKE_FLARES=1", File.ReadAllLines(path));
            Assert.DoesNotContain(File.ReadAllLines(path), line => line.StartsWith("R_PICMIP5=", StringComparison.Ordinal));
        });
        WithConfig("R_PICMIP5=2\n", settings => WithSaved(settings, path =>
        {
            Assert.Equal(2, PlayerPreferences.Load(path).TexturePicmip(5));
            Assert.Contains("R_PICMIP5=2", File.ReadAllLines(path));
        }));
    }

    [Fact]
    public void SurfaceTogglePreservesUnrelatedIntegerBitsExactly()
    {
        WithConfig("XR_SURFOPTIONS=1073741857\nXR_SURFOPTIONS=2147483648\n", settings =>
        {
            Assert.Equal(0, settings.OptionValue(22));
            settings.SetOption(22, 1);
            Assert.Equal(1, settings.OptionValue(22));
            WithSaved(settings, path => Assert.Contains("XR_SURFOPTIONS=1073741872", File.ReadAllLines(path)));
            settings.SetOption(22, 0);
            WithSaved(settings, path => Assert.Contains("XR_SURFOPTIONS=1073741857", File.ReadAllLines(path)));
        });
    }

    [Fact]
    public void BloodUpdatesOnlySurfaceBitEightAndPersistsEffectiveFlags()
    {
        WithConfig("XR_SURFOPTIONS=1073741872\n", settings =>
        {
            Assert.Equal(1073741872, settings.SurfaceOptions);
            settings.SetOption(8, 0);
            Assert.Equal(1073741880, settings.SurfaceOptions);
            settings.SetOption(22, 0);
            Assert.Equal(1073741865, settings.SurfaceOptions);
            WithSaved(settings, path => Assert.Contains("XR_SURFOPTIONS=1073741865", File.ReadAllLines(path)));
            settings.SetOption(8, 1);
            Assert.Equal(1073741857, settings.SurfaceOptions);
            settings.SetOption(22, 1);
            Assert.Equal(1073741872, settings.SurfaceOptions);
        });
    }

    [Theory]
    [InlineData(0, 1.375f)] [InlineData(5, 1f)] [InlineData(10, .625f)]
    public void BrightnessUsesOriginalDeviceConversion(int level, float expected)
    {
        var settings = new PlayerPreferences(); settings.SetOption(7, level);
        Assert.Equal(expected, settings.DeviceBrightness, 6);
    }

    [Fact]
    public void AnisotropyUsesCallerDeviceLimitAndHandlesUnsupportedDevice()
    {
        var settings = new PlayerPreferences(); settings.SetOption(26, 4, 8);
        Assert.Equal(.5f, settings.Anisotropy);
        Assert.Equal(4, settings.OptionValue(26, 8)); Assert.Equal(8, settings.OptionValue(26, 16));
        Assert.Throws<ArgumentOutOfRangeException>(() => settings.SetOption(26, 7, -1));
        Assert.Equal(.5f, settings.Anisotropy);
        settings.SetOption(26, 7, 0);
        Assert.Equal(0, settings.Anisotropy); Assert.Equal(0, settings.OptionValue(26, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => settings.OptionValue(26, -1));
    }

    [Fact]
    public void ScalarOptionsRoundTripAndKeepEveryRawVariableUnique()
    {
        var settings = new PlayerPreferences();
        var values = new Dictionary<int, int>
        { [4] = 3, [5] = 9, [6] = 1, [7] = 2, [8] = 0, [9] = 0, [10] = 0,
          [15] = 1, [16] = 3, [18] = 0, [19] = 2, [20] = 0, [21] = 8, [22] = 0,
          [23] = 17, [25] = 0, [26] = 6, [27] = 1, [30] = 0, [31] = 0, [32] = 0, [33] = 3, [34] = 1, [35] = 7 };
        foreach (var pair in values) { settings.SetOption(pair.Key, pair.Value, 8); }
        WithSaved(settings, path =>
        {
            var loaded = PlayerPreferences.Load(path);
            foreach (var pair in values) { Assert.Equal(pair.Value, loaded.OptionValue(pair.Key, 8)); }
            var lines = File.ReadAllLines(path);
            Assert.Equal(57, lines.Length); // Включая REMAKE_FLARES, REMAKE_ALLYHIGHLIGHT, REMAKE_MAGICGLOW, разблокировку Dark и 13 строк пада.
            Assert.Equal(lines.Length, lines.Select(line => line.Split('=')[0]).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Contains("REMAKE_FLARES=0", lines);
            Assert.Contains("REMAKE_ALLYHIGHLIGHT=0", lines);
            Assert.Contains("REMAKE_MAGICGLOW=0", lines);
            Assert.Contains("SAVE_GAME=1", lines);
            Assert.Contains("XR_SPLINETESSLEVEL=0.8", lines);
            Assert.Contains("R_ANISOTROPY=0.75", lines);
            Assert.Contains("XR_SURFOPTIONS=9", lines);
            Assert.DoesNotContain(lines, line => line.StartsWith("XR_SPLINETESSLE=", StringComparison.Ordinal));
            Assert.False(loaded.Presentation.DamageIndication);
            Assert.True(loaded.Presentation.SubtitlesOff); Assert.True(loaded.Presentation.InvertMouseY);
            Assert.Equal(17, loaded.Presentation.MouseSensitivity);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
        });
    }

    [Fact]
    public void ModelLodOffsetKeepsSignedDistanceThroughSaveAndReload()
    {
        Assert.Equal(0, new PlayerPreferences().ModelLodOffset);
        foreach (var value in new[] { -100f, 128f, .125f })
        {
            WithConfig(FormattableString.Invariant($"xr_lodoffset={value:R}\nXR_LODOFFSET=NaN\nXR_LODOFFSET=Infinity\n"), settings =>
            {
                Assert.Equal(value, settings.ModelLodOffset);
                WithSaved(settings, path => Assert.Equal(value, PlayerPreferences.Load(path).ModelLodOffset));
            });
        }
    }

    [Fact]
    public void ConfigurationRejectsNonFiniteNumbersAndNormalizesBoundedValues()
    {
        WithConfig("video_brightness=0.25\nVIDEO_BRIGHTNESS=NaN\nGAME_BLOOD=-4\nGAME_DAMAGEINDICATION=0\n" +
            "XR_SHADOWDECALS=9\nXR_LODSCALEBIAS=-1\nXR_SPLINETESSLEVEL=Infinity\nR_ANISOTROPY=2\n" +
            "R_PICMIP2=1.9\nR_PICMIP3=9\nSND_USE3D=-1\n", settings =>
        {
            Assert.Equal(2, settings.OptionValue(7)); Assert.Equal(.25f, settings.Brightness);
            Assert.True(settings.Blood); Assert.False(settings.DamageIndication);
            Assert.Equal(2, settings.CharacterShadows); Assert.Equal(-1, settings.CharacterLodBias);
            Assert.Equal(.5f, settings.SplineDetail); Assert.Equal(1, settings.Anisotropy);
            Assert.Equal(1, settings.TexturePicmip(2)); Assert.Equal(3, settings.TexturePicmip(3));
            Assert.True(settings.Sound3D);
        });
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(13)] [InlineData(14)] [InlineData(-1)]
    public void CommandsAndVideoCatalogAreNotScalarOptions(int id)
    {
        var settings = new PlayerPreferences();
        Assert.Throws<ArgumentOutOfRangeException>(() => settings.OptionValue(id));
        Assert.Throws<ArgumentOutOfRangeException>(() => settings.SetOption(id, 1));
        Assert.Equal(5, settings.OptionValue(7));
    }

    private static void WithConfig(string contents, Action<PlayerPreferences> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "enclave-scalar-options-" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(root); var path = Path.Combine(root, "User.cfg"); File.WriteAllText(path, contents);
            check(PlayerPreferences.Load(path)); Assert.Equal(contents, File.ReadAllText(path));
        }
        finally { if (Directory.Exists(root)) { Directory.Delete(root, true); } }
    }

    private static void WithSaved(PlayerPreferences settings, Action<string> check)
    {
        var root = Path.Combine(Path.GetTempPath(), "enclave-scalar-save-" + Guid.NewGuid());
        try { var path = Path.Combine(root, "User.cfg"); settings.Save(path); check(path); }
        finally { if (Directory.Exists(root)) { Directory.Delete(root, true); } }
    }
}
