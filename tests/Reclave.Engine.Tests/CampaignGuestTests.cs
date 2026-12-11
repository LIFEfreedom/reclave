using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>ReviewV2 №164: ни одно действие гостя в UI кампании не оставляет
/// его без выхода и не блокирует хост.</summary>
public sealed class CampaignGuestTests
{
    private static FrontendWindow Windows(bool guest)
    {
        var gui = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3Menu }
            *WINDOW GAMEMENU_CAMPAIGN { *CLASSNAME P3Menu }
            """), new TextLocalization([]));
        gui.IsGuest = guest;
        return gui;
    }

    private static CampaignWindow MapWindow()
    {
        var view = new CampaignWindow(CampaignTests.Definition(), RegistryText.Parse(""), new TextLocalization([]));
        var registry = new ClientRegistry();
        registry.Set(0, "CAMPAIGNPHASE", 5);
        view.Synchronize(registry, 0);
        view.CompleteMapVideo(view.MapVideo!.Value);
        Assert.True(view.MapVideoReady);
        return view;
    }

    [Fact]
    public void GuestEscapeOnMapOpensPauseInsteadOfMenu()
    {
        var guest = Windows(true);
        Assert.True(guest.HandleCampaignBack(false, MapWindow()));
        Assert.Equal("GAMEMENU_CAMPAIGN", guest.Name);

        var host = Windows(false);
        Assert.True(host.HandleCampaignBack(false, MapWindow()));
        Assert.Equal("MENU", host.Name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QuitToMenuFromCampaignPauseLeavesTheGame(bool guest)
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3Menu }
            *WINDOW GAMEMENU_CAMPAIGN { *CLASSNAME P3Menu
                *WINDOW { *CLASSNAME P3Button *ID quit *RGN 210,390,220,25 *SCRIPT_PRESSED "initcampaign 2" } }
            """), new TextLocalization([])) { IsGuest = guest };
        Assert.True(window.OpenPause(campaign: true, 2, worldReady: true));
        // The host decides: a coop guest disconnects, a coop host closes the game, single play opens MENU.
        Assert.Equal(new FrontendAction("quittomenu"), window.Select("quit"));
        Assert.Equal("GAMEMENU_CAMPAIGN", window.Name);
    }

    [Theory]
    [InlineData(true, false, "quittomenu")]
    [InlineData(false, true, "quittomenu")]
    [InlineData(false, false, "quitcampaign")]
    public void TheShippedQuitButtonLeavesACoopGame(bool guest, bool host, string command)
    {
        // ReviewV10 C-10: the button of the game's P3Wnd.xrg has P3COMMAND 3 besides its script, and the
        // command wins; quitcampaign kept a guest in the mission and the host's sessions open.
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3Menu }
            *WINDOW GAMEMENU_CAMPAIGN { *CLASSNAME P3Menu
                *WINDOW { *CLASSNAME P3Button *ID quit *RGN 210,390,220,25 *SCRIPT_PRESSED "initcampaign 2" *P3COMMAND 3 } }
            *WINDOW DIALOG { *CLASSNAME MemCardDialog *RGN 0,0,640,480
                *WINDOW { *CLASSNAME DialogButton *ID Yes *RGN 245,240,50,22 *TEXT Yes }
                *WINDOW { *CLASSNAME DialogButton *ID No *RGN 370,240,50,22 *TEXT No } }
            """), new TextLocalization([])) { IsGuest = guest, IsNetworkHost = host };
        Assert.True(window.OpenPause(campaign: true, 2, worldReady: true));
        window.Update(1);
        Assert.Null(window.Select("quit"));
        Assert.True(window.DialogOpen);
        window.Update(1.25);
        Assert.Equal(new FrontendAction(command), window.Select("Yes"));
    }

    [Fact]
    public void CampaignMenuBroadcastDoesNotTrapGuest()
    {
        var registry = new ClientRegistry();
        registry.Set(0, "CAMPAIGNPHASE", 5);
        registry.Set(0, "CAMPAIGNMENU", 1);

        var guest = Windows(true);
        guest.SynchronizeCampaignCredits(registry);
        Assert.Equal("", guest.Name);

        var host = Windows(false);
        host.SynchronizeCampaignCredits(registry);
        Assert.Equal("MENU", host.Name);
    }

    [Fact]
    public void GuestBackInMenuClosesWindow()
    {
        var guest = Windows(true);
        guest.Open("MENU"); guest.Back();
        Assert.Equal("", guest.Name);

        var host = Windows(false);
        host.Open("MENU"); host.Back();
        Assert.Equal("MENU", host.Name);
    }

    [Fact]
    public void EquipmentDeadlineRestartsWhenAReadyPlayerBuys()
    {
        using var harness = CampaignEquipmentTests.Harness();
        harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignEquipmentTests.Definition(), "light", 1);
        harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission"));
        harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        harness.Clients[0].GameCommand("cmd equipnext"); harness.Frame(4);
        harness.Frame(3000);
        Assert.Equal(8, game.CampaignPhase);
        // The purchase un-readies the host: the deadline restarts from here, so the
        // silent guest is not forced at the old deadline (3600 from the first ready).
        Assert.True(game.BuyCampaignItem(0, "ammo_small"));
        harness.Clients[0].GameCommand("cmd equipnext"); harness.Frame(4);
        harness.Frame(1000);
        Assert.Equal(8, game.CampaignPhase);
        for (var i = 0; i < 40 && game.CampaignPhase == 8; i++) { harness.Frame(100); }
        Assert.Equal(12, game.CampaignPhase);
    }

    [Fact]
    public void EquipmentDeadlineRestartsWhenAReadyPlayerSells()
    {
        using var harness = CampaignEquipmentTests.Harness();
        harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignEquipmentTests.Definition(), "light", 1);
        harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission"));
        harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        Assert.True(game.BuyCampaignItem(0, "ammo_small"));
        harness.Clients[0].GameCommand("cmd equipnext"); harness.Frame(4);
        harness.Frame(3000);
        Assert.Equal(8, game.CampaignPhase);
        // The sale un-readies the host: the deadline restarts from here, so the
        // silent guest is not forced at the old deadline (3600 from the first ready).
        Assert.True(game.SellCampaignItem(0, "ammo_small"));
        harness.Clients[0].GameCommand("cmd equipnext"); harness.Frame(4);
        harness.Frame(1000);
        Assert.Equal(8, game.CampaignPhase);
        for (var i = 0; i < 40 && game.CampaignPhase == 8; i++) { harness.Frame(100); }
        Assert.Equal(12, game.CampaignPhase);
    }

    [Fact]
    public void EquipmentDeadlineRestartsWhenAReadyPlayerSwitchesCharacter()
    {
        using var harness = CampaignEquipmentTests.Harness();
        harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignEquipmentTests.Definition(), "light", 1);
        harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission"));
        harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        harness.Clients[0].GameCommand("cmd equipnext"); harness.Frame(4);
        harness.Frame(3000);
        Assert.Equal(8, game.CampaignPhase);
        // The switch un-readies the host: the deadline restarts from here, so the
        // silent guest is not forced at the old deadline (3600 from the first ready).
        var character = game.Records[0].Character;
        Assert.True(game.SelectCampaignCharacter(0, "archer"));
        Assert.NotEqual(character, game.Records[0].Character);
        harness.Clients[0].GameCommand("cmd equipnext"); harness.Frame(4);
        harness.Frame(1000);
        Assert.Equal(8, game.CampaignPhase);
        for (var i = 0; i < 40 && game.CampaignPhase == 8; i++) { harness.Frame(100); }
        Assert.Equal(12, game.CampaignPhase);
    }

    [Fact]
    public void EquipmentDeadlineNeverForcesTheHost()
    {
        using var harness = CampaignEquipmentTests.Harness();
        harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignEquipmentTests.Definition(), "light", 1);
        harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission"));
        harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        harness.Clients[1].GameCommand("cmd equipnext"); harness.Frame(4);
        for (var i = 0; i < 40 && game.CampaignPhase == 8; i++) { harness.Frame(100); }
        Assert.Equal(8, game.CampaignPhase);
        Assert.False(game.Records[0].EquipmentReady);
        harness.Clients[0].GameCommand("cmd equipnext"); harness.Frame(4);
        Assert.Equal(12, game.CampaignPhase);
    }

    [Fact]
    public void EquipmentPhaseDoesNotWaitForSilentClientForever()
    {
        using var harness = CampaignEquipmentTests.Harness();
        harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignEquipmentTests.Definition(), "light", 1);
        harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission"));
        harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        harness.Clients[0].GameCommand("cmd equipnext");
        harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        harness.Frame(1000);
        Assert.Equal(8, game.CampaignPhase);
        for (var i = 0; i < 40 && game.CampaignPhase == 8; i++) { harness.Frame(100); }
        Assert.Equal(12, game.CampaignPhase);
    }

    // ReviewV4 #228 (W4-1a): A readies, then leaves: with nobody ready the clock stops,
    // so the remaining guest is not forced on the leaver's deadline.
    [Fact]
    public void EquipmentDeadlineStopsWhenTheOnlyReadyPlayerLeaves()
    {
        using var harness = CampaignEquipmentTests.Harness(3);
        harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignEquipmentTests.Definition(), "light", 1);
        harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission"));
        harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        harness.Clients[1].GameCommand("cmd equipnext"); harness.Frame(4);
        harness.Clients[1].Disconnect("bye"); harness.Frame(4);
        harness.Frame(3700);
        Assert.Equal(8, game.CampaignPhase);
        Assert.False(game.Records[2].EquipmentReady);
    }

    // ReviewV4 #228 (W4-1b): the deadline expires while only the host is silent: the clock
    // drops, so a guest joining in phase 8 gets his own full 3 minutes.
    [Fact]
    public void EquipmentDeadlineGivesALateGuestHisOwnThreeMinutes()
    {
        using var harness = CampaignEquipmentTests.Harness(2);
        harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignEquipmentTests.Definition(), "light", 1);
        harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission"));
        harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        harness.Clients[1].GameCommand("cmd equipnext"); harness.Frame(4);
        harness.Frame(3600);
        Assert.Equal(8, game.CampaignPhase);
        harness.Connect("player2"); harness.Load(); harness.Frame(4);
        harness.Frame(3500);
        Assert.Equal(8, game.CampaignPhase);
        Assert.Equal(2, game.Records.Values.Count(r => !r.EquipmentReady));
    }

    // ReviewV5 W5-2 (filed under ReviewV4 #228): a guest who joins while the clock is
    // already running gets his own 3600 ticks from joining, not the running remainder.
    [Fact]
    public void EquipmentDeadlineRunsPerGuestFromJoining()
    {
        using var harness = CampaignEquipmentTests.Harness(2);
        harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignEquipmentTests.Definition(), "light", 1);
        harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission"));
        harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        harness.Clients[1].GameCommand("cmd equipnext"); harness.Frame(4);
        harness.Frame(3000);
        harness.Connect("player2"); harness.Load(); harness.Frame(4);
        harness.Frame(700);
        Assert.Equal(8, game.CampaignPhase);
        Assert.False(game.Records.Values.Single(r => r.Name == "player2").EquipmentReady);
        harness.Frame(3000);
        Assert.True(game.Records.Values.Single(r => r.Name == "player2").EquipmentReady);
    }

    // ReviewV11 I11-1: a mission started past the wait for a slow guest gave him a hero nobody held,
    // and the hero's death failed the mission for all.
    [Fact]
    public void AGuestStillLoadingGetsHisHeroOnlyWhenHeEnters()
    {
        var now = TimeSpan.FromSeconds(1);
        using var harness = CampaignEquipmentTests.Harness(2, clock: () => now);
        var (game, guest) = StartWithoutTheGuest(harness, () => now += TimeSpan.FromSeconds(31));
        Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        Assert.Equal(0, game.Records[1].Object);
        Assert.Equal(0, harness.World.PlayerOf(1)!.Object);
        Assert.Single(harness.World.Objects.OfType<CharacterObject>(), hero => !hero.IsDestroyed);
        harness.Frame(100);
        Assert.Equal(2, game.CampaignPhase);
        Assert.Equal(0, game.Records[1].Object);

        harness.Clients.Add(guest); harness.Load(); harness.Frame(4);
        var late = Assert.IsType<CharacterObject>(harness.World[game.Records[1].Object]);
        Assert.False(late.IsSpectator); Assert.False(late.IsDead);
        Assert.Equal(0, (int)(late.Core.Flags & CharacterFlags.Immobile));
        Assert.Contains(late.Rpg.Inventories[0].Items, item => item.Name == "item_basic");
        Assert.Equal(late.Index, harness.World.PlayerOf(1)!.Object);
        Assert.Equal(2, game.CampaignPhase);
    }

    // The scoreboard's bodies are for those in the game too: the guest gets his own when he enters.
    [Fact]
    public void AMissionMayEndBeforeASlowGuestEnters()
    {
        var now = TimeSpan.FromSeconds(1);
        using var harness = CampaignEquipmentTests.Harness(2, clock: () => now);
        var (game, guest) = StartWithoutTheGuest(harness, () => now += TimeSpan.FromSeconds(31));
        harness.World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(0x128, 1));
        harness.Frame(40);
        Assert.Equal(10, game.CampaignPhase);
        Assert.Equal(0, game.Records[1].Object);

        harness.Clients.Add(guest); harness.Load(); harness.Frame(4);
        Assert.IsType<CharacterObject>(harness.World[game.Records[1].Object]);
        Assert.Equal(10, game.CampaignPhase);
    }

    // Both choose their equipment, the guest stops answering on the way into the mission, the host waits
    // the limit out and starts.
    private static (GameObject Game, ServerSession Guest) StartWithoutTheGuest(Harness harness, Action waitOut)
    {
        harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignEquipmentTests.Definition(), "light", 1);
        harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission"));
        harness.Frame(0); harness.Load(); harness.Frame(4);
        harness.Clients[1].GameCommand("cmd equipnext"); harness.Frame(4);
        harness.Clients[0].GameCommand("cmd equipnext"); harness.Frame(4);
        Assert.Equal(12, game.CampaignPhase);

        var guest = harness.Clients[1];
        harness.Clients.Remove(guest);
        Assert.True(game.AdvanceCampaign(0, 12));
        harness.Frame(0); harness.Load();
        Assert.Equal(9, game.CampaignPhase);
        Assert.True(harness.World.PausedForLoading);
        Assert.False(game.AdvanceCampaign(0, 9));
        waitOut();
        harness.Frame(0);
        Assert.False(harness.World.PausedForLoading);
        Assert.True(game.AdvanceCampaign(0, 9));
        harness.Frame(4);
        Assert.Equal(2, game.CampaignPhase);
        return (game, guest);
    }

    // ReviewV4 #228 (W4-1, mutant :71): with two guests ready, the first one's purchase
    // restarts the clock - the buyer himself, now silent, is not forced on the old deadline.
    [Fact]
    public void EquipmentDeadlineRestartsWhenAReadyGuestBuys()
    {
        using var harness = CampaignEquipmentTests.Harness(3);
        harness.Load();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(CampaignEquipmentTests.Definition(), "light", 1);
        harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission"));
        harness.Frame(0); harness.Load(); harness.Frame(4);
        Assert.Equal(8, game.CampaignPhase);
        harness.Clients[1].GameCommand("cmd equipnext"); harness.Frame(4);
        harness.Clients[2].GameCommand("cmd equipnext"); harness.Frame(4);
        harness.Frame(3000);
        Assert.True(game.BuyCampaignItem(1, "ammo_small"));
        harness.Frame(700);
        Assert.Equal(8, game.CampaignPhase);
        Assert.False(game.Records[1].EquipmentReady);
        Assert.True(game.Records[2].EquipmentReady);
    }

    // X-6: a guest who never entered the mission took part in its statistics, and the host who played
    // alone got their page. One who enters late does take part, without a blow or a coin too.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheStatisticsAreOfThoseWhoEnteredTheMission(bool enters)
    {
        var now = TimeSpan.FromSeconds(1);
        using var harness = CampaignEquipmentTests.Harness(2, clock: () => now);
        var (game, guest) = StartWithoutTheGuest(harness, () => now += TimeSpan.FromSeconds(31));
        if (enters) { harness.Clients.Add(guest); harness.Load(); harness.Frame(4); }
        harness.World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(0x128, 1));
        harness.Frame(40);
        Assert.Equal(10, game.CampaignPhase);
        var board = harness.World.PlayerOf(0)!.Registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD")!;
        var page = board.FindAll("PAGE").SingleOrDefault(p => p.GetValue("TYPE") == "4");
        Assert.Equal(enters, page is not null);
        if (page is not null) { Assert.Equal(2, page.Find("PLAYERS")!.FindAll("PLAYER").Count()); }
    }

    // ReviewV10 W-4: an activated checkpoint was a life only for the heroes of that moment, and the death
    // of a guest who came later failed the mission for all. A life already spent is not given again.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALateGuestGetsTheLifeOfAnActiveCheckpoint(bool spent)
    {
        var now = TimeSpan.FromSeconds(1);
        using var harness = CampaignEquipmentTests.Harness(2, clock: () => now);
        var (game, guest) = StartWithoutTheGuest(harness, () => now += TimeSpan.FromSeconds(31));
        var host = Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]);
        var checkpoint = Assert.IsType<CheckpointObject>(harness.World[harness.World.Create(TestWorld.Node("checkpoint",
            ("CLASSNAME", "Trigger_Checkpoint"), ("COST", "10"), ("ORIGIN", "40,0,0")))]);
        game.State.CoinLimit = 100;
        harness.World.Send(host.Index, new ObjectMessage(GameMessages.AddCoins, 50));
        harness.World.Send(checkpoint.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: host.Index));
        Assert.True(checkpoint.IsActive);
        if (spent) { host.Die(-1, DamageType.None); Assert.False(host.IsDead); Assert.False(checkpoint.IsActive); }
        var purse = game.PartyCoins;

        harness.Clients.Add(guest); harness.Load(); harness.Frame(4);
        var late = Assert.IsType<CharacterObject>(harness.World[game.Records[1].Object]);
        Assert.Equal(purse, game.PartyCoins);
        late.Die(-1, DamageType.None);
        Assert.Equal(spent, late.IsDead);
        Assert.Equal(spent ? purse : purse - 10, game.PartyCoins);
        harness.Frame(4);
        Assert.Equal(spent ? 3 : 2, game.CampaignPhase);
    }
}
