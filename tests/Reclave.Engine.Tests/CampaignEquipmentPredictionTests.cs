using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The guest's equipment screen shows its own commands before the server answers them, and gives
/// way to the server once the server's count of taken equipment commands reaches them.
/// </summary>
public sealed class CampaignEquipmentPredictionTests
{
    private const string Catalog = "*EQUIPMENT { *stock { *TYPE 256 *PRICE 100 *OWNED 0 *AVAILABLE 1 } *owned { *TYPE 256 *PRICE 60 *OWNED 1 *AVAILABLE 1 } *other { *TYPE 512 *PRICE 20 *OWNED 0 *AVAILABLE 1 } }";

    private static (CampaignWindow View, ClientRegistry Registry) Window()
    {
        var definition = CampaignEquipmentTests.Definition(); var registry = new ClientRegistry();
        var progress = new CampaignProgress(definition, definition.NewGame("light", 1));
        Assert.True(progress.Select("mission", "paladin"));
        registry.Channel(2).Add(progress.SaveState()); registry.Touch(2);
        registry.Channel(3).Add(RegistryText.Parse(Catalog).Find("EQUIPMENT")!); registry.Touch(3);
        registry.Set(0, "WINDOW", "equipcharacter"); registry.Set(0, "CAMPAIGNPHASE", 8); registry.Set(0, "CAMPAIGNHOST", 0);
        registry.Set(0, "CHARACTER", "paladin"); registry.Set(0, "FREEGOLD", 40);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equipcharacter { *CLASSNAME P3EquipCharacter }"), new TextLocalization([]));
        view.Synchronize(registry, 1);
        return (view, registry);
    }

    private static string Owned(CampaignWindow view, string key) => view.Equipment.Single(item => item.Key == key).GetValue("OWNED")!;

    [Fact]
    public void BuyAndSellShowAtOnceAndTheServerAnswerReplacesThem()
    {
        var (view, registry) = Window();
        view.Sent("equip_buy stock");
        Assert.Equal("1", Owned(view, "stock")); Assert.Equal("0", Owned(view, "owned"));
        Assert.Equal(0, view.FreeGold); // 40 + 60 back for the same type − 100.
        view.Sent("equip_sell stock");
        Assert.Equal("0", Owned(view, "stock")); Assert.Equal(100, view.FreeGold);

        // The server took the buy: its catalog and count arrive together; the sale is still shown.
        var server = registry.Channel(3).Find("EQUIPMENT")!;
        server.Find("stock")!.SetValue("OWNED", "1"); server.Find("owned")!.SetValue("OWNED", "0"); registry.Touch(3);
        registry.Set(0, "FREEGOLD", 0); registry.Set(0, "EQUIPCOMMANDS", 1); view.Synchronize(registry, 1);
        Assert.Equal("0", Owned(view, "stock")); Assert.Equal(100, view.FreeGold);

        // It refused the sale: the count alone comes, and the server's view stands.
        registry.Set(0, "EQUIPCOMMANDS", 2); view.Synchronize(registry, 1);
        Assert.Equal("1", Owned(view, "stock")); Assert.Equal(0, view.FreeGold);
        Assert.Equal("1", server.Find("stock")!.GetValue("OWNED"));
    }

    [Fact]
    public void HeroChangesAtOnceAndANextCommandCountsFromTheLastAnswer()
    {
        var (view, registry) = Window();
        view.Sent("cmd nextcharacter");
        Assert.Equal("archer", view.Character);
        view.Sent("cmd nextcharacter");
        Assert.Equal("paladin", view.Character);
        registry.Set(0, "CHARACTER", "archer"); registry.Set(0, "EQUIPCOMMANDS", 1); view.Synchronize(registry, 1);
        Assert.Equal("paladin", view.Character);
        registry.Set(0, "CHARACTER", "paladin"); registry.Set(0, "EQUIPCOMMANDS", 2); view.Synchronize(registry, 1);
        Assert.Equal("paladin", view.Character);

        view.Sent("cmd prevcharacter");
        Assert.Equal("archer", view.Character);
        registry.Set(0, "CHARACTER", "archer"); registry.Set(0, "EQUIPCOMMANDS", 3); view.Synchronize(registry, 1);
        Assert.Equal("archer", view.Character);
    }

    [Fact]
    public void AReadyPlayerWaitsOnTheEquipmentScreenAndCancelLeavesTheGame()
    {
        var (view, registry) = Window();
        registry.Set(0, "EQUIPMENTWAITING", 1); view.Synchronize(registry, 1); view.Update(10, registry);
        Assert.Null(view.ReadyCommand());
        OpenEquipmentList(view);

        // The others still choose: equipnext at once, no departure video, the list stays.
        Assert.Equal("cmd equipnext", view.ReadyCommand());
        Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
        Assert.True(view.EquipmentWaiting); Assert.False(view.EquipmentInputReady);
        Assert.DoesNotContain(view.CampaignVideos, v => v.Surface.Contains("02C", StringComparison.Ordinal));
        Assert.Null(view.ItemCommand(buy: true));
        // The Enter of «Войти в игру» repeated at once does not leave the game; a later one does.
        Assert.Null(view.ConfirmCommand());
        registry.Set(0, "EQUIPMENTREADY", 1); view.Synchronize(registry, 1);
        Assert.True(view.EquipmentWaiting);
        view.Update(11.5, registry);
        Assert.Equal(CampaignWindow.LeaveGameCommand, view.ConfirmCommand());

        // The others got ready: the briefing replaces the waiting screen.
        registry.Set(0, "CAMPAIGNPHASE", 12); view.Synchronize(registry, 1);
        Assert.False(view.EquipmentWaiting);
    }

    // ReviewV10 C-11: the window waited for good for an answer to a readiness the server had dropped.
    [Fact]
    public void AReadinessTheServerDoesNotConfirmIsSentAgain()
    {
        var (view, registry) = Window();
        registry.Set(0, "EQUIPMENTWAITING", 1); view.Synchronize(registry, 1); view.Update(10, registry);
        OpenEquipmentList(view);
        Assert.Equal("equip_fadecharacter 1", view.Update(10, registry));
        Assert.Equal("cmd equipnext", view.ReadyCommand()); Assert.Null(view.Update(10, registry));
        Assert.Null(view.Update(10 + CampaignWindow.EquipmentPredictionSeconds - 0.1, registry));
        Assert.Equal("cmd equipnext", view.Update(10 + CampaignWindow.EquipmentPredictionSeconds + 0.1, registry));
        Assert.Null(view.Update(10 + CampaignWindow.EquipmentPredictionSeconds + 0.2, registry));
        Assert.True(view.EquipmentWaiting);

        registry.Set(0, "EQUIPMENTREADY", 1); view.Synchronize(registry, 1);
        Assert.Null(view.Update(60, registry));
    }

    [Fact]
    public void TheLastReadyPlayerLeavesWithTheDepartureVideo()
    {
        var (view, registry) = Window();
        view.Update(10, registry);
        OpenEquipmentList(view);
        Assert.Equal("equip_fadecharacter 0", view.ReadyCommand());
        Assert.Equal(CampaignEquipmentScreen.Outro, view.EquipmentScreen);
        Assert.False(view.EquipmentWaiting);
    }

    private static void OpenEquipmentList(CampaignWindow view)
    {
        view.CompleteEquipmentVideo(view.CampaignVideos[0]);
        Assert.Equal(CampaignEquipmentScreen.Character, view.EquipmentScreen);
        Assert.Null(view.ConfirmCommand());
        view.CompleteEquipmentVideo(view.CampaignVideos.Single(v => v.Surface.Contains("02B", StringComparison.Ordinal)));
        Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
    }

    [Fact]
    public void AnUnansweredCommandLapsesAndOtherCommandsAreNotPredicted()
    {
        var (view, registry) = Window();
        view.Update(10, registry);
        view.Sent("equip_fadecharacter 1"); view.Sent("gui_prev 8"); view.Sent("cmd equipnext");
        Assert.Equal("paladin", view.Character); Assert.Equal("1", Owned(view, "owned"));

        view.Sent("cmd nextcharacter");
        view.Update(10 + CampaignWindow.EquipmentPredictionSeconds - 0.1, registry);
        Assert.Equal("archer", view.Character);
        view.Update(10 + CampaignWindow.EquipmentPredictionSeconds + 0.1, registry);
        Assert.Equal("paladin", view.Character);

        view.Sent("cmd nextcharacter");
        registry.Set(0, "CAMPAIGNPHASE", 9); view.Synchronize(registry, 1);
        Assert.Equal("paladin", view.Character);
    }

    [Fact]
    public void ServerCountsEveryEquipmentCommandOfTheClientRefusedOnesToo()
    {
        using var harness = CampaignEquipmentTests.Harness(); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignEquipmentTests.Definition(), "light", 1); harness.Load();
        harness.Clients[0].GameCommand("challenge mission"); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);

        harness.Clients[1].GameCommand("equip_buy armour_level1"); harness.Frame(4);
        harness.Clients[1].GameCommand("equip_buy no_such_item"); harness.Frame(4);
        harness.Clients[1].GameCommand("cmd nextcharacter"); harness.Frame(4);
        harness.Clients[1].GameCommand("equip_fadecharacter 1"); harness.Frame(4);
        Assert.Equal(3, harness.Clients[1].World.Registry.GetInt(0, "EQUIPCOMMANDS"));
        Assert.Equal(0, harness.Clients[0].World.Registry.GetInt(0, "EQUIPCOMMANDS"));
        Assert.Equal(3, game.Records[1].EquipmentCommands);
    }

    [Fact]
    public void EveryPlayerSeesOnlyItsOwnHeroOnTheEquipmentScreen()
    {
        using var harness = CampaignEquipmentTests.Harness(); harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignEquipmentTests.Definition(), "light", 1); harness.Load();
        harness.Clients[0].GameCommand("challenge mission"); harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);

        AssertOwnHeroOnly();
        // A hero made anew (another template after a buy) is hidden from the other player as well.
        harness.Clients[1].GameCommand("equip_buy armour_level1"); harness.Frame(4);
        Assert.True(game.Records[1].Object > 0);
        AssertOwnHeroOnly();

        void AssertOwnHeroOnly()
        {
            for (var client = 0; client < 2; client++)
            {
                for (var owner = 0; owner < 2; owner++)
                {
                    var hero = harness.Clients[client].World[game.Records[owner].Object];
                    Assert.NotNull(hero);
                    Assert.Equal(client != owner, (hero.Core.Flags & ObjectFlags.Invisible) != 0);
                }
            }
        }
    }

    [Fact]
    public void TheHeroWaitsForTheWindowsOwnIntroNotForTheHosts()
    {
        var (view, registry) = Window();
        // The host's intro ended first: the game's flag is set while the guest's 02A still runs.
        registry.Set(0, "EQUIPCHARACTERSHOWN", 1); view.Synchronize(registry, 1);
        Assert.Equal(CampaignEquipmentScreen.Intro, view.EquipmentScreen);
        Assert.False(view.EquipmentSceneVisible);
        view.CompleteEquipmentVideo(Assert.Single(view.CampaignVideos));
        Assert.True(view.EquipmentSceneVisible);
    }

    // X-1: Escape before the server's answer led back to the heroes, and the repeated readiness then
    // started the mission for a player who was still choosing.
    [Fact]
    public void EscapeWhileTheReadinessIsOnItsWayKeepsThePlayerWaiting()
    {
        var (view, registry) = Window();
        registry.Set(0, "EQUIPMENTWAITING", 1); view.Synchronize(registry, 1); view.Update(10, registry);
        OpenEquipmentList(view); view.Update(10, registry);
        Assert.Equal("cmd equipnext", view.ReadyCommand());
        Assert.True(view.Back(out var command)); Assert.Null(command);
        Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
        Assert.True(view.EquipmentWaiting);
        Assert.Null(view.CharacterCommand(1));

        // The answer changes nothing in that: Escape is as idle as it is for a confirmed player.
        registry.Set(0, "EQUIPMENTREADY", 1); view.Synchronize(registry, 1);
        Assert.True(view.Back(out command)); Assert.Null(command);
        Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
    }

    // X-3: the error of an earlier save was taken for the answer to a readiness sent after it.
    [Fact]
    public void OnlyASaveThatFailedSinceTheReadinessEndsTheWait()
    {
        var (view, registry) = Window();
        registry.Set(0, "EQUIPMENTWAITING", 1); registry.Set(0, "CAMPAIGNSAVEERROR", "failed"); registry.Set(0, "CAMPAIGNSAVEFAILURES", 1);
        view.Synchronize(registry, 1); view.Update(10, registry);
        OpenEquipmentList(view); view.Update(10, registry);
        Assert.Equal("cmd equipnext", view.ReadyCommand());
        view.Synchronize(registry, 1); view.Update(10, registry);
        Assert.True(view.EquipmentWaiting);
        Assert.Equal("cmd equipnext", view.Update(10 + CampaignWindow.EquipmentPredictionSeconds + 0.1, registry));

        registry.Set(0, "CAMPAIGNSAVEFAILURES", 2); view.Synchronize(registry, 1);
        Assert.False(view.EquipmentWaiting); Assert.True(view.EquipmentInputReady);
        Assert.Null(view.Update(60, registry));
    }

    // X-8: the window's clock stands while the host holds the game, and the readiness pressed then was
    // sent twice as soon as the game went on.
    [Fact]
    public void AReadinessSentInThePauseIsNotRepeatedRightAfterIt()
    {
        var (view, registry) = Window();
        registry.Set(0, "EQUIPMENTWAITING", 1); view.Synchronize(registry, 1); view.Update(10, registry);
        OpenEquipmentList(view); view.Update(10, registry);
        Assert.Equal("cmd equipnext", view.ReadyCommand());
        Assert.Null(view.Update(60, registry));
        Assert.Null(view.Update(60 + CampaignWindow.EquipmentPredictionSeconds - 0.1, registry));
        Assert.Equal("cmd equipnext", view.Update(60 + CampaignWindow.EquipmentPredictionSeconds + 0.1, registry));
    }
}
