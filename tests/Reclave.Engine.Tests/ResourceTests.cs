using Reclave.Engine;
using Xunit;

namespace Reclave.Engine.Tests;

public class ResourceTests
{
    [Fact]
    public void ModelNamesPickTheirClassLikeTheEngine()
    {
        Assert.Equal("XMD:flora\\bush01_01", ResourceNames.Model("flora\\bush01_01"));
        Assert.Equal("CTM:Particles:Torch", ResourceNames.Model("Particles:Torch"));
        Assert.Equal("CTM:FLARE", ResourceNames.Model("FLARE"));
        Assert.Equal("CTM:butterfly:12", ResourceNames.Model("butterfly:12"));
        Assert.Equal("BSP:world\\flora\\P_Tree01.xw", ResourceNames.Model("world\\flora\\P_Tree01.xw"));
        Assert.Equal("XMD:ConcaveSprite:x", ResourceNames.Model("ConcaveSprite:x"));
    }

    [Fact]
    public void PrefixesNameClasses()
    {
        Assert.Equal(ResourceClass.Bsp, ResourceNames.ClassOf("bsp:Csd01.XW:3"));
        Assert.Equal(ResourceClass.CustomFile, ResourceNames.ClassOf("CMF:Sky:Skies\\Sky_Default.xrg"));
        Assert.Equal(ResourceClass.NavigationGraph, ResourceNames.ClassOf("XNG:$WORLD"));
        Assert.Throws<ArgumentException>(() => ResourceNames.ClassOf("QQQ:x"));
        Assert.Throws<ArgumentException>(() => ResourceNames.ClassOf("CLSx"));
    }

    [Fact]
    public void TheServerNumbersNamesAndTheClientCopiesThem()
    {
        var server = new MapResources("Csd01");
        Assert.Equal(1, server.Class("model"));
        Assert.Equal(2, server.WorldModel(3));
        Assert.Equal("BSP:Csd01.XW:3", server.NameOf(2));
        Assert.Equal(2, server.GetOrAdd("BSP:$WORLD:3"));
        Assert.Equal(1, server.GetOrAdd("cls:MODEL"));
        Assert.Equal(3, server.GetOrAdd("BSP:$WORLD"));
        Assert.Equal("BSP:Csd01.XW:0", server.NameOf(3));
        Assert.Equal(0, server.Find("XMD:missing"));

        var client = new MapResources("Csd01");
        for (var number = server.Count - 1; number >= 1; number--)
        {
            client.Set(number, server.ClassOf(number), server.NameOf(number));
        }

        Assert.Equal(server.Count, client.Count);
        Assert.Equal(2, client.Find("bsp:csd01.xw:3"));
    }

    [Fact]
    public void FlagListsTakeNamesAndNumbers()
    {
        Assert.Equal(0x8 | 0x4, KeyFlags.Parse("NoRefresh+NoUpdate", KeyFlags.ClientFlags));
        Assert.Equal(0x2, KeyFlags.Parse(" linkinfinite ", KeyFlags.ClientFlags));
        Assert.Equal(0x1 | 0x2 | 0x8 | 0x10, KeyFlags.Parse("s0,s1 s3+0x10 unknown", KeyFlags.ServerFlags));
        Assert.Equal(0, KeyFlags.Parse("", KeyFlags.ServerFlags));
        Assert.Equal(-1, KeyFlags.Number("-1"));
        Assert.Equal(unchecked((int)0xFF7293BD), KeyFlags.Number("0xff7293bd"));
        Assert.Equal(12, KeyFlags.Number("12abc"));
        Assert.Equal(0, KeyFlags.Number("abc"));

        // strtoul with base 0: a leading 0 is octal, past 32 bits is 0.
        Assert.Equal(8, KeyFlags.Number("010"));
        Assert.Equal(0, KeyFlags.Number("08"));
        Assert.Equal(0, KeyFlags.Number("0x"));
        Assert.Equal(-1, KeyFlags.Number("4294967295"));
        Assert.Equal(0, KeyFlags.Number("4294967296"));

        // Seconds become ticks by truncation.
        Assert.Equal(143, KeyFlags.Ticks("7.2"));
        Assert.Equal(6, KeyFlags.Ticks("0.35"));
        Assert.Equal(35, KeyFlags.Ticks("1.8"));
        Assert.Equal(-20, KeyFlags.Ticks("-1"));
    }
}
