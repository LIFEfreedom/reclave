using Reclave.Engine.Client;
using Reclave.Formats.Surfaces;
using Reclave.Game;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// #31: the depth fog of the view by the medium at the eye (GameClasses.dll 1002C1B0) and the overbright
/// setting the halved colour counts on (analysis/engine/client.md §Мир, небо, туман).
/// </summary>
public sealed class ViewFogTests
{
    private static ObjectCore Sky()
    {
        var core = default(ObjectCore);
        core.Anim0 = (short)WorldSkyData.DepthFog;
        // FOG_*: density 0.5 as 16.16, 100…2000, colour; FOGWATER_*: 1.0, 0…500, the default 0xFF2C3236.
        core.SetData(0, 0x8000);
        core.SetData(1, 100);
        core.SetData(2, 2000);
        core.SetData(3, unchecked((int)0xFF8090A1));
        core.SetData(4, 0x10000);
        core.SetData(5, 0);
        core.SetData(6, 500);
        core.SetData(7, unchecked((int)0xFF2C3236));
        return core;
    }

    [Fact]
    public void InAirTheFogIsTheKeysWithEveryByteHalved()
    {
        var fog = WorldSkyClient.ViewFog(Sky(), MediumDescription.DefaultAir);
        Assert.Equal(new ViewFog(100, 2000, 0x7F404850u, 0.5f), fog);
    }

    [Fact]
    public void UnderWaterTheFogIsTheWaterKeysHalved()
    {
        var water = MediumDescription.DefaultAir with { Flags = (uint)(MediumFlags.Liquid | MediumFlags.Visible | MediumFlags.DualSided) };
        var fog = WorldSkyClient.ViewFog(Sky(), water);
        Assert.Equal(new ViewFog(0, 500, 0x7F16191Bu, 1f), fog);
    }

    [Fact]
    public void InADepthFogMediumTheFogIsTheMediumsOwnAndNotHalved()
    {
        // *PHYSLAVA: liquid and depthfog; the medium wins over the water keys. The file keeps
        // 1/attenuation, the fog runs from 0 to the attenuation.
        var lava = MediumDescription.DefaultAir with
        {
            Flags = (uint)(MediumFlags.Liquid | MediumFlags.Visible | MediumFlags.DepthFog),
            FogDensity = 0.75f,
            FogAttenuation = 1 / 256f,
            FogColor = 0xFF601000,
        };
        var fog = WorldSkyClient.ViewFog(Sky(), lava);
        Assert.Equal(new ViewFog(0, 256, 0xFF601000u, 0.75f), fog);
    }

    [Fact]
    public void TheDepthFogColourComesThroughAFloat()
    {
        // 0xFF2C3236 needs 32 bits; a float keeps 24: the low byte rounds to 0x00 (0x36 < 0x80).
        var medium = MediumDescription.DefaultAir with { Flags = (uint)MediumFlags.DepthFog, FogAttenuation = 0.01f, FogColor = 0xFF2C3236 };
        Assert.Equal(0xFF2C3200u, WorldSkyClient.ViewFog(Sky(), medium).Color);
        // 0xFFFFFFC0 rounds up to 2^32, whose low 32 bits are 0.
        Assert.Equal(0u, WorldSkyClient.ViewFog(Sky(), medium with { FogColor = 0xFFFFFFC0 }).Color);
        Assert.Equal(0x00123456u, WorldSkyClient.ViewFog(Sky(), medium with { FogColor = 0x00123456 }).Color);
    }

    [Fact]
    public void OverbrightIsTwoUnlessUserCfgSetsIt()
    {
        var directory = Path.Combine(Path.GetTempPath(), "reclave-overbright-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "User.cfg");
            Assert.Equal(2f, PlayerPreferences.Load(path).Overbright);
            File.WriteAllText(path, "VID_OVERBRIGHT=1\n");
            var preferences = PlayerPreferences.Load(path);
            Assert.Equal(1f, preferences.Overbright);
            preferences.Save(path);
            Assert.Contains("VID_OVERBRIGHT=1", File.ReadAllLines(path));
            File.WriteAllText(path, "VID_OVERBRIGHT=9\n");
            Assert.Equal(4f, PlayerPreferences.Load(path).Overbright);
            File.WriteAllText(path, "VID_OVERBRIGHT=0\n");
            Assert.Equal(1f, PlayerPreferences.Load(path).Overbright);
            // The default is not written, as the original never writes it.
            new PlayerPreferences().Save(path);
            Assert.DoesNotContain(File.ReadAllLines(path), line => line.StartsWith("VID_OVERBRIGHT", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
