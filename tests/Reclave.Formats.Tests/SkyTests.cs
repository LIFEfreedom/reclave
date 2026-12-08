using System.Numerics;
using Reclave.Formats.Registry;
using Reclave.Formats.Skies;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class SkyTests
{
    [Fact]
    public void EntityText_KeepsPairsAndAnonymousBlocksInOrder()
    {
        const string text = """
            {
                "XR_PARSE" "0"
                "classname" "surfaces"
                /* a comment */
                {
                    "CLASSNAME" "SURFACE"
                    "NAME" "sky_clear" // trailing comment
                    {
                        "CLASSNAME" "TLAYER"
                        "COLOR" "0xff000000"
                    }
                }
            }
            """;

        var root = EntityText.Parse(text);

        var block = Assert.Single(root.Children);
        Assert.Equal("surfaces", block.GetValue("CLASSNAME"));
        var surface = Assert.Single(block.FindAll(""));
        Assert.Equal("sky_clear", surface.GetValue("name"));
        Assert.Equal("0xff000000", Assert.Single(surface.FindAll("")).GetValue("COLOR"));
    }

    [Fact]
    public void EntityText_RejectsAKeyWithoutValue()
    {
        Assert.Throws<InvalidDataException>(() => EntityText.Parse("""{ "NAME" }"""));
    }

    [Fact]
    public void SkyDefinition_ReadsLayersKeysAndDefaults()
    {
        const string text = """
            *skytrack
            {
                *skylayer
                {
                    *type envbox
                    *key
                    {
                        *duration 20
                        *flags 1
                        *surface "sky_clear"
                        *params 3, 100000
                    }
                }
                *skylayer
                {
                    *type sky
                    *key
                    {
                        *params 2000, 100000, 1, 0.5f
                        *surface "sky_clouds"
                        *color 0x80ff0000
                        *depthfogscale 0.001
                        *priority 2
                    }
                }
            }
            """;

        var sky = SkyDefinition.Read(RegistryText.Parse(text));

        Assert.Equal([SkyLayerType.EnvBox, SkyLayerType.Sky], sky.Layers.Select(layer => layer.Type));
        var fill = Assert.Single(sky.Layers[0].Keys);
        Assert.Equal((1, 20f, "sky_clear", uint.MaxValue, 1f, 0f), (fill.Flags, fill.Duration, fill.Surface, fill.Color, fill.DepthFogScale, fill.Priority));
        Assert.Equal(new Vector4(3, 100000, 0, 0), fill.Parameters);
        var clouds = Assert.Single(sky.Layers[1].Keys);
        Assert.Equal(new Vector4(2000, 100000, 1, 0.5f), clouds.Parameters);
        Assert.Equal((1f, 0x80FF0000u, 0.001f, 2f), (clouds.Duration, clouds.Color, clouds.DepthFogScale, clouds.Priority));
    }

    [Fact]
    public void SkyDefinition_RequiresASkyTrack()
    {
        Assert.Throws<InvalidDataException>(() => SkyDefinition.Read(RegistryText.Parse("*something 1")));
    }
}
