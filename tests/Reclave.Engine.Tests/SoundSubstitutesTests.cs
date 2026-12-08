using System.Reflection;
using Reclave.Audio;
using Reclave.Desktop;
using Reclave.Formats.Sounds;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// Archive issue #28, variant В (2026-11-12): a sound name without an SFX plays the stand-in of
/// <see cref="SoundSubstitutes"/>; a name with its own SFX keeps it; any other name stays silent.
/// </summary>
public sealed class SoundSubstitutesTests
{
    // A catalog with these sound names only (no containers: lookups never touch the waves).
    private static SoundCatalog CatalogOf(params string[] names)
    {
        var catalog = (SoundCatalog)typeof(SoundCatalog)
            .GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, [typeof(IReadOnlyList<WaveContainer>)])!
            .Invoke([Array.Empty<WaveContainer>()]);
        var sounds = (Dictionary<string, (WaveContainer, SoundDescription)>)typeof(SoundCatalog)
            .GetField("_sounds", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(catalog)!;
        foreach (var name in names)
        {
            sounds[name] = (null!, new SoundDescription(name, ["w"], 100, 10, 0, 0, 1, 1, 0, 1, 0, 0, 0));
        }

        return catalog;
    }

    private static string Resource(int index) => index switch
    {
        1 => "SND:firebolt1",
        2 => "SND:FIREBOLT1",
        3 => "SND:0, door_ri03op",
        4 => "SND:picksuper",
        5 => "SND:TELEPORT3",
        6 => "SND:Zapp1",
        _ => "SND:Stave_Fire01",
    };

    [Fact]
    public void ANameWithoutSfxPlaysItsStandInAndAnUnmappedOneStaysSilent()
    {
        using var system = new SoundSystem(CatalogOf("Stave_Fire01", "Stave_Fire02", "door_ri03op", "Forc_Ether01b"), Resource);

        // Variant В: the cast plays the fire staff's attack, as a loop the fire projectile's flight.
        Assert.Equal("Stave_Fire01", system.Find(1)?.Sound.Name);
        Assert.Equal("Stave_Fire01", system.Find(2)?.Sound.Name);
        Assert.Equal("Stave_Fire02", system.FindLoop(1)?.Sound.Name);

        // Р15: a misspelt name plays the SFX it meant.
        Assert.Equal("door_ri03op", system.Find(3)?.Sound.Name);

        // A name without a loop stand-in loops its one stand-in.
        Assert.Equal("Forc_Ether01b", system.FindLoop(5)?.Sound.Name);
        Assert.Equal("Forc_Ether01b", system.Find(5)?.Sound.Name);

        // Silence: a name outside the table, and a name whose stand-in the containers lack.
        Assert.Null(system.Find(4));
        Assert.Null(system.FindLoop(4));
        Assert.Null(system.Find(6));
        Assert.Null(SoundSubstitutes.Find(CatalogOf("Stave_Fire01"), "picksuper"));
        Assert.Null(SoundSubstitutes.TargetOf("picksuper"));
    }

    [Fact]
    public void ANamesOwnSfxWinsOverItsStandIn()
    {
        var catalog = CatalogOf("firebolt1", "Stave_Fire01", "Stave_Fire02");
        Assert.Equal("firebolt1", SoundSubstitutes.Find(catalog, "firebolt1")?.Sound.Name);
        Assert.Equal("firebolt1", SoundSubstitutes.Find(catalog, "FireBolt1", loop: true)?.Sound.Name);
    }

    [Fact]
    public void SubstitutedLookupsAllocateNothing()
    {
        // The loop lookup runs on a name slice (ReviewV4 R4-3); the table's lookup keeps it that way.
        using var system = new SoundSystem(CatalogOf("Stave_Fire01", "Stave_Fire02", "door_ri03op"), Resource);
        // Windowed (FrameAllocationTests.Measure): in the parallel suite a late tier-up can land a
        // one-off allocation in a single window; what a lookup allocates every time shows in each.
        var (silent, report) = FrameAllocationTests.Measure(() =>
        {
            system.Find(1);
            system.FindLoop(1);
            system.Find(3);
            system.Find(4);
        }, warmup: 100);
        Assert.True(silent, report);
    }

    [Fact]
    public void TheTableHasNoChainsAndNoSelfMaps()
    {
        var names = SoundSubstitutes.All.Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Equal(SoundSubstitutes.All.Length, names.Count);
        foreach (var substitute in SoundSubstitutes.All)
        {
            // A stand-in is played as is: it may not itself need a stand-in.
            Assert.DoesNotContain(substitute.Target, names);
            Assert.True(substitute.LoopTarget is null || !names.Contains(substitute.LoopTarget), substitute.Name);
            Assert.NotEqual(substitute.LoopTarget, substitute.Target, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(substitute.Target, SoundSubstitutes.TargetOf(substitute.Name.ToUpperInvariant()));
            Assert.Equal(substitute.LoopTarget ?? substitute.Target, SoundSubstitutes.TargetOf(substitute.Name, loop: true));
        }
    }

    [Fact]
    public void EveryStandInExistsInTheInstalledGame()
    {
        // Runs only where the game is installed (RECLAVE_GAME or a Steam/GOG library); elsewhere it has nothing to read.
        if (GameLocator.Find(null) is not { } game)
        {
            return;
        }

        var catalog = SoundCatalog.Load(Path.Combine(game, "Sbz1"));
        Assert.NotEmpty(catalog.Containers);
        foreach (var substitute in SoundSubstitutes.All)
        {
            // An entry applies only to a name without an SFX, and plays an SFX that exists.
            Assert.True(catalog.Find(substitute.Name) is null, $"{substitute.Name} has its own SFX");
            Assert.True(catalog.Find(substitute.Target) is not null, $"{substitute.Name} -> {substitute.Target}: no such SFX");
            Assert.True(substitute.LoopTarget is null || catalog.Find(substitute.LoopTarget) is not null, $"{substitute.Name} -> loop {substitute.LoopTarget}: no such SFX");
        }

        // Names the document leaves silent stay silent.
        foreach (var silent in new[] { "picksuper", "mar_aidete", "mor_aispot", "CSL01_001", "Arrow2", "0", "gui_load01" })
        {
            Assert.Null(SoundSubstitutes.Find(catalog, silent));
        }
    }
}
