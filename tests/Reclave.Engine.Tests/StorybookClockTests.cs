using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(UdpCollection.Name)]
public sealed class StorybookClockTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LateGuestKeepsTheOriginalStartAndCanSkipOnlyTheCurrentStorybook(bool udp)
    {
        var files = TestWorld.Files();
        files.AddWorld("Campaign", TestBsp.RoomWorld([("CLASSNAME", "WorldSpawn")], [("CLASSNAME", "Info_Player_Start")]));
        using var harness = new Harness(1, files: files, world: "Campaign", level: [], udp: udp);
        harness.Load();
        var definition = new CampaignDefinition(RegistryText.Parse("""
            *campaigns { *Light {} }
            *challenges { *book { *TYPE cutscene *CUTSCENE_STORYBOOKID stl01 *CHARACTER paladin {} } }
            *newgame_light { *CAMPAIGN Light { *book } *GOLD 123 *CHARACTERS { *paladin { *AVAILABLE 1 *ITEMS {} } } }
            """));
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(definition, "Light", 1); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.True(harness.WaitFor(() => !harness.World.PausedForLoading));
        Assert.True(game.SelectCampaignChallenge(0, "book")); harness.Frame(4);
        var start = harness.World.PlayerOf(0)!.Registry.GetInt(0, "STORYBOOKSTART");
        var scene = harness.World.PlayerOf(0)!.Registry.GetInt(0, "CAMPAIGNSCENE");
        harness.Frame(80);
        Assert.True(harness.World.Tick >= start + 80);
        var late = harness.Connect("late"); harness.Load();
        Assert.True(harness.WaitFor(() => late.World.Registry.GetInt(0, "CAMPAIGNSCENE") == scene
            && late.World.ServerTick >= start + 80));
        Assert.Equal(start, late.World.Registry.GetInt(0, "STORYBOOKSTART"));
        Assert.True((late.World.ServerTick - start) * TickTime.Seconds >= 4);
        var window = new CampaignWindow(definition, RegistryText.Parse("*WINDOW cutscene { *CLASSNAME P3Menu }"),
            new TextLocalization(new Dictionary<string, string>()));
        window.Synchronize(late.World.Registry, late.ClientId);
        Assert.False(window.CanAdvance); Assert.Equal("cutscene_next " + scene, window.ConfirmCommand());
        late.GameCommand("cutscene_next " + (scene + 1)); harness.Frame(0);
        Assert.False(game.Campaign!.IsCompleted("book"));
        late.GameCommand(window.ConfirmCommand()!);
        Assert.True(harness.WaitFor(() => game.Campaign.IsCompleted("book")));
        harness.Load();
        Assert.Equal(5, game.CampaignPhase); Assert.Equal(123, game.Campaign.Gold);
        late.GameCommand("cutscene_next " + scene); harness.Frame(0); Assert.Equal(5, game.CampaignPhase);
    }
}
