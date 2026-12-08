using Reclave.Engine;
using Xunit;

namespace Reclave.Engine.Tests;

public class ProceduralModelParameterTests
{
    private static (string Key, string Value, int Position)[] Keys(string? parameters) =>
        [.. ProceduralModelParameters.Parse(parameters).Select(p => (p.Key, p.Value, p.Position))];

    [Fact]
    public void KeysAreUpperCaseAndBothSidesTrimmed()
    {
        Assert.Equal(
            [("SURFACE", "arrowtrail01", 0), ("DURATION", "2.0", 1), ("FLAGS", "tailfade+texfit", 2)],
            Keys(" surface = arrowtrail01 , duration=2.0,\tFlags=tailfade+texfit \r\n"));
        Assert.Equal([("SU", "FireBallFire#-1", 0)], Keys("su=FireBallFire#-1"));
        Assert.Equal([("ÉTÿ", "x", 0)], Keys("étÿ=x"));
    }

    [Fact]
    public void AnEmptyKeyGetsThePositionOfItsPartAmongAllParts()
    {
        Assert.Equal([("0", "128", 0), ("1", "1", 1)], Keys("=128,=1"));
        Assert.Equal([("MP", "50", 1), ("2", "x", 2)], Keys(",MP=50,=x"));
        Assert.Equal([("A", "1", 0), ("3", "y", 3)], Keys("a=1,,,=y"));
    }

    [Fact]
    public void APartWithoutEqualsIsAKeyWithNoValue()
    {
        Assert.Equal([("TRAIL_SWORD02", "", 0), ("2", "", 1), ("3", "", 2)], Keys("Trail_Sword02,2,3"));
        Assert.Equal([("X", "a=b", 0)], Keys("x=a=b"));
    }

    [Fact]
    public void EmptyPartsAreSkippedButCounted()
    {
        Assert.Equal([("MP", "50", 1), ("SU", "p", 2), ("DU", "0.3", 6)], Keys(",MP=50,SU=p,,,,DU=0.3,,"));
        Assert.Empty(Keys(","));
        Assert.Empty(Keys(",,,"));
        Assert.Empty(Keys("   "));
    }

    [Fact]
    public void BlankPartsAfterTheFirstGiveAnEmptyKeyAsInTheOriginal()
    {
        Assert.Equal([("A", "1", 0), ("", "", 1), ("B", "2", 2)], Keys("a=1, ,b=2"));
        Assert.Equal([("B", "2", 1)], Keys(" ,b=2"));
        Assert.Equal([("A", "1", 0), ("", "x", 1)], Keys("a=1, =x"));
        Assert.Equal([("0", "x", 0)], Keys(" =x"));
    }

    [Fact]
    public void NoParametersGiveNoKeys()
    {
        Assert.Empty(Keys(null));
        Assert.Empty(Keys(""));
        Assert.Equal(("Fire", ""), ProceduralModelParameters.Split("Fire"));
        Assert.Equal(("Fire", ""), ProceduralModelParameters.Split("Fire:"));
        Assert.Empty(ProceduralModelParameters.OfModel("Fire:"));
        Assert.Equal(("Particles", "MP=1:2,SU=a"), ProceduralModelParameters.Split("Particles:MP=1:2,SU=a"));
        Assert.Equal([("MP", "1:2", 0), ("SU", "a", 1)],
            ProceduralModelParameters.OfModel("Particles:MP=1:2,SU=a").Select(p => (p.Key, p.Value, p.Position)));
    }

    [Fact]
    public void ProceduralClassesAreKnownByTheirNamePart()
    {
        Assert.True(ResourceNames.IsProceduralModelClass("PARTICLES:MP=1"));
        Assert.True(ResourceNames.IsProceduralModelClass("fire"));
        Assert.False(ResourceNames.IsProceduralModelClass("ConcaveSprite:x"));
        Assert.False(ResourceNames.IsProceduralModelClass(@"flora\bush01_01"));
        Assert.Contains("DoubleTrail", ResourceNames.ProceduralModelClasses);
    }
}
