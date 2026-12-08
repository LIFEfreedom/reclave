using System.Numerics;
using Reclave.Desktop;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Reclave.Game;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class CampaignWindowTests
{
    [Fact]
    public void InGameCutsceneWindowCapturesInputWithoutPaintingAnOverlayOrAdvancingCampaign()
    {
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "ingame_cutscene"); registry.Set(0, "CAMPAIGNPHASE", 2); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW ingame_cutscene { *CLASSNAME P3Menu *STYLE HIDDENFOCUS }"),
            new TextLocalization(new Dictionary<string, string>()));
        view.Synchronize(registry, 1); var sink = new Overlay(); view.Render(registry, sink, 1);
        Assert.True(view.CapturesInput); Assert.Null(view.ConfirmCommand());
        Assert.Empty(sink.Rectangles); Assert.Empty(sink.Texts); Assert.Empty(sink.Surfaces);
        registry.Set(0, "WINDOW", ""); view.Synchronize(registry, 1); Assert.False(view.CapturesInput);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(5, false)]
    [InlineData(8, false)]
    [InlineData(9, false)]
    [InlineData(10, false)]
    [InlineData(12, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(6, true)]
    public void GameWorldAndHudAreHiddenUntilTheMissionStarts(int phase, bool expected)
    {
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", ""); registry.Set(0, "CAMPAIGNPHASE", phase); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW scoreboard { *CLASSNAME P3ScoreBoard }"),
            new TextLocalization(new Dictionary<string, string>()));
        view.Synchronize(registry, 1);
        Assert.Equal(expected, view.ShowsGameWorld);
    }

    [Fact]
    public void ResultNavigationIsLocalUntilLastPageAndIndexedParametersResolveNestedNames()
    {
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "scoreboard"); registry.Set(0, "CAMPAIGNPHASE", 10); registry.Set(0, "CAMPAIGNHOST", 0);
        var board = RegistryText.Parse("""
            *SCOREBOARD { *SEQUENCE 1
                *PAGE { *TYPE 0 *TITLE first *TEXT0 "§LGOLD§p050§p1100§pq" }
                *PAGE { *TYPE 1 *TITLE second *TEXT0 "§LMISSION§p0§LCHALLENGE_L_M2§pq" }
            }
            """).Find("SCOREBOARD")!;
        registry.Channel(ClientRegistry.Scoreboard).Add(board); registry.Touch(ClientRegistry.Scoreboard);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW scoreboard { *CLASSNAME P3ScoreBoard }"),
            new TextLocalization(new Dictionary<string, string> { ["GOLD"] = "Gold §p0/§p1", ["MISSION"] = "Unlocked §p0", ["CHALLENGE_L_M2"] = "Outpost" }));
        view.Synchronize(registry, 1); var sink = new Overlay(); Reveal(view, registry, sink);
        Assert.Contains("Gold 50/100", sink.Texts);
        Assert.Null(view.ConfirmCommand()); Assert.Equal(1, view.ScoreboardPage);
        sink = new Overlay(); Reveal(view, registry, sink); Assert.Contains("Unlocked Outpost", sink.Texts);
        Assert.Null(view.ConfirmCommand()); // Гость прочитал всё, но не меняет мир.
        registry.Touch(ClientRegistry.Scoreboard); view.Synchronize(registry, 0);
        Assert.Equal(1, view.ScoreboardPage); Assert.Null(view.ConfirmCommand());
        Assert.Equal("gui_next 10 1 1", view.Update(0.41, registry));
        board.SetValue("SEQUENCE", "2"); registry.Touch(ClientRegistry.Scoreboard); view.Synchronize(registry, 0);
        Assert.Equal(0, view.ScoreboardPage); Assert.Null(view.ConfirmCommand());
    }

    [Fact]
    public void ReturningToTheSameWindowAfterEmptyRebuildsTheLayout()
    {
        // ReviewV3 №190: окно X → "" → X при неизменном состоянии пересобирает раскладку.
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "scoreboard"); registry.Set(0, "CAMPAIGNPHASE", 10); registry.Set(0, "CAMPAIGNHOST", 0);
        var board = RegistryText.Parse("*SCOREBOARD { *SEQUENCE 1 *PAGE { *TYPE 0 *TITLE first *TEXT0 \"§LGOLD§p050§p1100§pq\" } }").Find("SCOREBOARD")!;
        registry.Channel(ClientRegistry.Scoreboard).Add(board); registry.Touch(ClientRegistry.Scoreboard);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW scoreboard { *CLASSNAME P3ScoreBoard }"),
            new TextLocalization(new Dictionary<string, string> { ["GOLD"] = "Gold §p0/§p1" }));
        view.Synchronize(registry, 1); var sink = new Overlay(); Reveal(view, registry, sink);
        Assert.Contains("Gold 50/100", sink.Texts);
        registry.Set(0, "WINDOW", ""); view.Synchronize(registry, 1);
        sink = new Overlay(); Reveal(view, registry, sink); Assert.Empty(sink.Texts);
        registry.Set(0, "WINDOW", "scoreboard"); view.Synchronize(registry, 1);
        sink = new Overlay(); Reveal(view, registry, sink);
        // Кнопки рисует только построенный _gui: без пересборки их нет.
        Assert.Contains(sink.Texts, t => t.Contains("SCOREREPLAY", StringComparison.Ordinal));
    }

    [Fact]
    public void VictoryUsesOriginalColumnsWrappedLineStepAndAwardIconWithoutExtraCampaignLabels()
    {
        var (view, registry, _) = Scoreboard("""
            *SCOREBOARD { *SEQUENCE 1 *SCOREBOARDMODE 1
                *PAGE { *TYPE 0 *TITLE "Victory|second line" *TEXT0 collected *TEXT1 pool *TEXT2 mission *TEXT3 award *SURFACE gold }
            }
            """);
        var sink = new Overlay(); Reveal(view, registry, sink);
        Assert.Contains(sink.Labels, l => l.Value == "Victory\nsecond line" && l.Position == new Vector2(75, 140) && l.Size == 22 && l.Width == 220 && !l.Centered);
        Assert.Contains(sink.Labels, l => l.Value == "collected" && l.Position == new Vector2(75, 209) && l.Size == 18 && (l.Color & 0xFFFFFF) == 0xB4C8FA);
        Assert.Contains(sink.Labels, l => l.Value == "pool" && l.Position == new Vector2(75, 231) && l.Size == 20 && (l.Color & 0xFFFFFF) == 0xDCDCDC);
        Assert.Contains(sink.Labels, l => l.Value == "mission" && l.Position == new Vector2(355, 190) && l.Width == 215);
        Assert.Contains(sink.Labels, l => l.Value == "award" && l.Position == new Vector2(355, 212) && l.Size == 20);
        Assert.Contains(("gold", new Vector4(397, 170, 130, 127), 0xFF808080u), sink.Icons);
        Assert.DoesNotContain(sink.Texts, value => value.Contains("MENU_GOLD", StringComparison.Ordinal) || value == "1/1" || value == "light");
        Assert.Null(sink.Clips[^1]);
    }

    [Fact]
    public void DefeatUsesCenteredTitleAndOriginalFollowingRowAfter125PixelGap()
    {
        var (view, registry, _) = Scoreboard("*SCOREBOARD { *SEQUENCE 1 *SCOREBOARDMODE 0 *PAGE { *TYPE 0 *TITLE defeat *TEXT0 died *TEXT1 unused } }");
        var sink = new Overlay(); Reveal(view, registry, sink);
        Assert.Contains(sink.Labels, l => l.Value == "defeat" && l.Position == new Vector2(320, 230) && l.Size == 22 && l.Centered && l.Width == 640);
        Assert.Contains(sink.Labels, l => l.Value == "died" && l.Position == new Vector2(320, 377) && l.Size == 18 && l.Centered);
        Assert.DoesNotContain("unused", sink.Texts);
    }

    [Fact]
    public void VideoCompletionIsBoundToResultAndPagesDoNotRestartIntro()
    {
        var (view, registry, board) = Scoreboard("""
            *SCOREBOARD { *SEQUENCE 1 *VIDEO GUI_Scoreboard_1 *SCOREBOARDMODE 1
                *PAGE { *TYPE 1 *TITLE first } *PAGE { *TYPE 3 *TITLE second *MODEL Hero }
            }
            """);
        var video = view.ScoreboardVideo!.Value;
        var sink = new Overlay(); view.Render(registry, sink, 0); view.Render(registry, sink, 2);
        Assert.DoesNotContain("first", sink.Texts);
        Assert.Contains((video.Surface, new Vector4(0, 0, 640, 480), 0xFF7F7F7Fu, (Vector4?)new Vector4(0, 0, 512, 480)), sink.Images);
        view.CompleteScoreboardVideo(video); Reveal(view, registry, sink);
        Assert.Contains("first", sink.Texts);
        Assert.Null(view.ConfirmCommand()); Assert.Equal(video, view.ScoreboardVideo);
        Reveal(view, registry, sink); Assert.Contains("second", sink.Texts);
        Assert.Contains(("Hero", new Vector4(280, 80, 350, 350)), sink.Models);
        board.SetValue("SEQUENCE", "2"); registry.Touch(ClientRegistry.Scoreboard); view.Synchronize(registry, 0);
        Assert.NotEqual(video, view.ScoreboardVideo);
        view.CompleteScoreboardVideo(video); sink = new Overlay(); Reveal(view, registry, sink);
        Assert.DoesNotContain("first", sink.Texts);
        registry.Set(0, "CAMPAIGNPHASE", 5); view.Synchronize(registry, 0); Assert.Null(view.ScoreboardVideo);
        registry.Set(0, "CAMPAIGNPHASE", 10); view.Synchronize(registry, 0); Assert.NotEqual(video, view.ScoreboardVideo);
    }

    [Fact]
    public void PageChangeResetsRevealButRetainsWindowStartDelay()
    {
        var (view, registry, _) = Scoreboard("*SCOREBOARD { *SEQUENCE 1 *SCOREBOARDMODE 1 *PAGE { *TITLE first } *PAGE { *TITLE second *TEXT0 gold } }");
        var sink = new Overlay(); view.Render(registry, sink, 0); view.Render(registry, sink, 1);
        Assert.DoesNotContain("first", sink.Texts);
        Reveal(view, registry, sink); Assert.Contains("first", sink.Texts);
        view.ConfirmCommand(); sink = new Overlay(); view.Render(registry, sink, 2);
        Assert.Contains(sink.Labels, l => l.Value == "second" && (l.Color >> 24) == 0);
        Assert.DoesNotContain("gold", sink.Texts);
        view.Render(registry, sink, 2); Assert.Contains(sink.Labels, l => l.Value == "second" && (l.Color >> 24) > 0);
    }

    [Fact]
    public void ExitFadeFollowsTheUpdateClockAcrossShiftedRenderTime()
    {
        var (view, registry, _) = Scoreboard("*SCOREBOARD { *SEQUENCE 1 *SAVE 1 *PAGE { *TITLE won } }");
        view.Update(10, registry); Assert.Null(view.ConfirmCommand()); Assert.True(view.SavingCampaign);
        Assert.Equal("campaign_savegame 1 1", view.Update(11.01, registry));
        registry.Set(0, "CAMPAIGNACTIONREPLY", "save 1 1 1"); Assert.Null(view.Update(12.3, registry)); Assert.False(view.SavingCampaign);
        Assert.True(view.ScoreboardBusy);
        var sink = new Overlay();
        view.Render(registry, sink, 1012.3f);
        Assert.Contains(sink.Rectangles, r => r.Bounds == new Vector4(0, 0, 640, 480) && r.Color >> 24 is 0 && (r.Color & 0xFFFFFF) == 0);
        Assert.Null(view.Update(12.5, registry));
        sink = new Overlay(); view.Render(registry, sink, 1012.5f);
        Assert.Contains(sink.Rectangles, r => r.Bounds == new Vector4(0, 0, 640, 480) && r.Color >> 24 is >= 120 and <= 135 && (r.Color & 0xFFFFFF) == 0);
        sink = new Overlay(); view.Render(registry, sink, 2500f);
        Assert.Contains(sink.Rectangles, r => r.Bounds == new Vector4(0, 0, 640, 480) && r.Color >> 24 is >= 120 and <= 135 && (r.Color & 0xFFFFFF) == 0);
        view.Update(12.7, registry);
        sink = new Overlay(); view.Render(registry, sink, 12.7f);
        Assert.Contains(sink.Rectangles, r => r.Bounds == new Vector4(0, 0, 640, 480) && r.Color >> 24 == 255 && (r.Color & 0xFFFFFF) == 0);
    }

    private static (CampaignWindow View, ClientRegistry Registry, RegistryNode Board) Scoreboard(string source)
    {
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "scoreboard"); registry.Set(0, "CAMPAIGNPHASE", 10); registry.Set(0, "CAMPAIGNHOST", 0);
        var board = RegistryText.Parse(source).Find("SCOREBOARD")!;
        registry.Channel(ClientRegistry.Scoreboard).Add(board); registry.Touch(ClientRegistry.Scoreboard);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW scoreboard { *CLASSNAME P3ScoreBoard }"), new TextLocalization([]));
        view.Synchronize(registry, 0);
        return (view, registry, board);
    }

    private static (CampaignWindow View, ClientRegistry Registry, CampaignDefinition Definition) MapForInput()
    {
        var definition = new CampaignDefinition(RegistryText.Parse("""
            *campaigns { *light {} }
            *locations { *town { *position 400,200 *iconsurface town_icon } *forest { *position 500,200 *iconsurface forest_icon } }
            *challenges { *one { *location town } *two { *location town } *three { *location forest } }
            *newgame_light { *CAMPAIGN light { *one "" *two "" *three "" } *CHARACTERS {} }
            """));
        var registry = new ClientRegistry(); registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "selectchallenge"); registry.Set(0, "CAMPAIGNPHASE", 5); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW selectchallenge { *CLASSNAME P3SelectChallenge }"), new TextLocalization([]));
        view.Synchronize(registry, 0);
        return (view, registry, definition);
    }

    [Theory]
    [InlineData("MELEE_SWORD", 340, 100, 250)]
    [InlineData("RANGED_BOW", 340, 100, 250)]
    [InlineData("SHIELD_MAGIC", 405, 175, 125)]
    [InlineData("", 280, 80, 350)]
    public void AwardModelRegionUsesOriginalAiTypeCategory(string type, int x, int y, int size)
    {
        var (view, registry, _) = Scoreboard("*SCOREBOARD { *SEQUENCE 1 *SCOREBOARDMODE 1 *PAGE { *TYPE 2 *MODEL prize } }");
        var board = registry.Channel(ClientRegistry.Scoreboard).Find("SCOREBOARD")!;
        board.Find("PAGE")!.SetValue("ITEM_TYPE", type); registry.Touch(ClientRegistry.Scoreboard); view.Synchronize(registry, 0);
        var sink = new Overlay(); Reveal(view, registry, sink);
        Assert.Contains(("prize", new Vector4(x, y, size, size)), sink.Models);
    }

    private static void Reveal(CampaignWindow view, ClientRegistry registry, Overlay sink)
    {
        view.Render(registry, sink, 0);
        for (var i = 0; i < 100; i++) { view.Render(registry, sink, 2); }
    }

    [Fact]
    public void AwardAnimationUsesReplicatedSequenceAndResultClockAcrossPages()
    {
        var (view, registry, board) = Scoreboard("""
            *SCOREBOARD { *SEQUENCE 1 *SCOREBOARDMODE 1
                *PAGE { *TYPE 3 *MODEL hero *ANIM "Main\Default" *ANIM_SEQ 7 }
                *PAGE { *TYPE 2 *MODEL weapon *ANIM "Main\Default" *ANIM_SEQ 0 }
            }
            """);
        var sink = new Overlay(); view.Render(registry, sink, 10); view.Render(registry, sink, 12);
        Assert.Contains(("hero", @"Main\Default", 7, 2f), sink.Animations);
        view.MoveSelection(1); view.Render(registry, sink, 15);
        Assert.Contains(("weapon", @"Main\Default", 0, 5f), sink.Animations);
        board.SetValue("SEQUENCE", "2"); registry.Touch(ClientRegistry.Scoreboard); view.Synchronize(registry, 0);
        view.Render(registry, sink, 20); view.Render(registry, sink, 22);
        Assert.Equal(("hero", @"Main\Default", 7, 2f), sink.Animations[^1]);
    }

    [Fact]
    public void ResultSaveWaitsOneSecondAndMatchingServerReplyBeforeOneShotOutro()
    {
        var (view, registry, _) = Scoreboard("*SCOREBOARD { *SEQUENCE 1 *SAVE 1 *PAGE { *TITLE won } }");
        view.Update(10, registry); Assert.Null(view.ConfirmCommand()); Assert.True(view.SavingCampaign);
        var sink = new Overlay(); view.Render(registry, sink, 10.5f);
        Assert.Contains("§Z22MENU_SAVING", sink.Texts);
        Assert.Null(view.Update(11, registry)); Assert.Equal("campaign_savegame 1 1", view.Update(11.01, registry));
        Assert.Null(view.ConfirmCommand()); view.ReplayCommand(); view.MoveSelection(1);
        Assert.Null(view.Update(12, registry));
        registry.Set(0, "CAMPAIGNACTIONREPLY", "save 2 1 1"); Assert.Null(view.Update(12.1, registry)); Assert.True(view.SavingCampaign);
        registry.Set(0, "CAMPAIGNACTIONREPLY", "save 1 2 1"); Assert.Null(view.Update(12.2, registry)); Assert.True(view.SavingCampaign);
        registry.Set(0, "CAMPAIGNACTIONREPLY", "save 1 1 1"); Assert.Null(view.Update(12.3, registry)); Assert.False(view.SavingCampaign);
        Assert.True(view.ScoreboardBusy); Assert.Null(view.Update(12.5, registry)); Assert.InRange(view.ScoreboardVolume, 0.49f, 0.51f);
        sink = new Overlay(); view.Render(registry, sink, 12.5f); Assert.Contains(sink.Rectangles, r => r.Bounds == new Vector4(0, 0, 640, 480) && r.Color >> 24 is >= 126 and <= 128 && (r.Color & 0xFFFFFF) == 0);
        Assert.Equal("gui_next 10 1 2", view.Update(12.71, registry)); Assert.Null(view.Update(20, registry));
        registry.Set(0, "CAMPAIGNPHASE", 5); view.Synchronize(registry, 0); view.Update(21, registry); Assert.False(view.ScoreboardBusy);
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("1", false)]
    public void SaveFlagAndUserPreferenceBothGateSaveInfoScreen(string flag, bool enabled)
    {
        var (view, registry, _) = Scoreboard("*SCOREBOARD { *SEQUENCE 7 *SAVE " + flag + " *PAGE {} }");
        view.SaveGame = enabled; view.Update(1, registry); view.ConfirmCommand();
        Assert.False(view.SavingCampaign); Assert.Null(view.Update(1.4, registry));
        Assert.Equal("gui_next 10 7 1", view.Update(1.41, registry));
    }

    [Fact]
    public void FailedSaveRestoresInputAndRetryUsesNewRequestWhileGuestCannotExit()
    {
        var (view, registry, _) = Scoreboard("*SCOREBOARD { *SEQUENCE 1 *SAVE 1 *PAGE {} }");
        view.Update(0, registry); view.ConfirmCommand(); Assert.Equal("campaign_savegame 1 1", view.Update(1.01, registry));
        registry.Set(0, "CAMPAIGNACTIONREPLY", "save 1 1 0"); view.Update(1.1, registry);
        Assert.False(view.ScoreboardBusy); Assert.NotEmpty(view.ScoreboardError);
        view.ConfirmCommand(); Assert.Equal("campaign_savegame 1 2", view.Update(2.11, registry));
        registry.Set(0, "CAMPAIGNHOST", 1); view.Synchronize(registry, 0); view.Update(3, registry);
        Assert.False(view.ScoreboardBusy); Assert.Null(view.ConfirmCommand()); view.ReplayCommand(); Assert.Null(view.Update(5, registry));
    }

    [Fact]
    public void ReplayButtonKeyboardAndBackUseOriginalFadeAndRestoreAfterWriteFailure()
    {
        var (view, registry, _) = Scoreboard("*SCOREBOARD { *SEQUENCE 1 *SAVE 1 *PAGE {} }");
        view.Update(4, registry); view.FocusScoreboard(replay: true); Assert.Null(view.ConfirmCommand());
        Assert.False(view.SavingCampaign); Assert.True(view.ScoreboardBusy);
        Assert.Equal("gui_prev 10 1 1", view.Update(4.41, registry));
        registry.Set(0, "CAMPAIGNACTIONREPLY", "replay 1 1 0"); view.Update(4.5, registry);
        Assert.False(view.ScoreboardBusy); Assert.NotEmpty(view.ScoreboardError);
        view.Pointer(new Vector2(50, 430), true); Assert.Null(view.Pointer(new Vector2(50, 430), false));
        Assert.Equal("gui_prev 10 1 2", view.Update(4.91, registry));
    }

    [Fact]
    public void ScoreboardRendersReplicatedFrenzyKillsOrSurvivalDefeated()
    {
        var definition = CampaignTests.Definition(); var state = definition.NewGame("light", 1);
        state.SetValue("LASTCHALLENGE", "l_m1");
        state.Find("CAMPAIGN")!.SetValue("l_m1", "3,40,100");
        var registry = new ClientRegistry(); registry.Channel(2).Add(state); registry.Touch(2);
        registry.Set(0, "WINDOW", "scoreboard"); registry.Set(0, "CAMPAIGNPHASE", 10);
        registry.Set(0, "CAMPAIGNENEMYCOUNT", 1); registry.Set(0, "CAMPAIGNENEMYKILLS", 7);
        // The game's strings: «Gold:» and «§p0 enemies killed» (one enemy — the singular line).
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW scoreboard { *CLASSNAME P3ScoreBoard }"), new TextLocalization(new Dictionary<string, string>
        {
            ["MENU_GOLD"] = "Gold:", ["GAME_CAMP_FRENZY"] = "§p0 enemies killed", ["GAME_CAMP_FRENZY_S"] = "§p0 enemy killed",
            ["GAME_CAMP_MISSIONCOMPLETE"] = "Mission completed", ["GAME_CAMP_MISSIONFAIL"] = "Mission failed",
        }, cp1251: false));
        view.Synchronize(registry, 0); var sink = new Overlay(); view.Render(registry, sink, 0);
        Assert.Contains("7 enemies killed", sink.Texts); Assert.Contains("Gold: 40/100", sink.Texts);
        Assert.Contains("Mission failed", sink.Texts);
        registry.Set(0, "CAMPAIGNENEMYCOUNT", 0); registry.Set(0, "CAMPAIGNSURVIVAL", 1); registry.Set(0, "SURVIVALDEFEATED", 1);
        registry.Set(0, "CAMPAIGNRESULT", 1);
        view.Synchronize(registry, 0); sink = new Overlay(); view.Render(registry, sink, 0);
        Assert.Contains("1 enemy killed", sink.Texts); Assert.DoesNotContain("7 enemies killed", sink.Texts);
        Assert.Contains("Mission completed", sink.Texts);
    }

    [Fact]
    public void DiagnosticCutsceneRequiresOpenCutsceneAndHostMapWindow()
    {
        var definition = new CampaignDefinition(RegistryText.Parse("""
            *campaigns { *Light {} }
            *challenges { *hidden { *TYPE cutscene *HIDEFROMMAP 1 } *closed { *TYPE cutscene } *mission { *TYPE mission } }
            *newgame_light { *CAMPAIGN Light { *hidden *mission } *CHARACTERS {} }
            """));
        var registry = new ClientRegistry(); registry.Channel(2).Add(definition.NewGame("Light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "selectchallenge"); registry.Set(0, "CAMPAIGNPHASE", 5); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW selectchallenge { *CLASSNAME P3SelectChallenge }"), new TextLocalization([]));
        view.Synchronize(registry, 0);
        Assert.DoesNotContain(view.Choices, c => c.Key == "hidden");
        Assert.Equal("challenge hidden", view.CutsceneCommand("hidden"));
        Assert.Null(view.CutsceneCommand("closed")); Assert.Null(view.CutsceneCommand("mission")); Assert.Null(view.CutsceneCommand("missing"));
        view.Synchronize(registry, 1); Assert.Null(view.CutsceneCommand("hidden"));
        registry.Set(0, "CAMPAIGNPHASE", 6); view.Synchronize(registry, 0); Assert.Null(view.CutsceneCommand("hidden"));
    }

    [Fact]
    public void CutsceneSkipBindsToReplicatedSceneAndAllowsGuest()
    {
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "cutscene"); registry.Set(0, "CAMPAIGNPHASE", 6);
        registry.Set(0, "CAMPAIGNHOST", 0); registry.Set(0, "CAMPAIGNSCENE", 41);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW cutscene { *CLASSNAME P3Menu }"), new TextLocalization(new Dictionary<string, string>()));
        view.Synchronize(registry, 1); Assert.Equal("cutscene_next 41", view.ConfirmCommand());
        view.Synchronize(registry, 0); Assert.Equal("cutscene_next 41", view.ConfirmCommand());
        registry.Set(0, "CAMPAIGNSCENE", 42); view.Synchronize(registry, 0);
        Assert.Equal("cutscene_next 42", view.ConfirmCommand());
    }

    [Fact]
    public void BriefingReadsLocalizedStoryAndRestoresClipAfterBothBookPages()
    {
        var definition = CampaignTests.Definition(); var state = definition.NewGame("light", 1);
        state.SetValue("LASTCHALLENGE", "l_m1");
        var registry = new ClientRegistry(); registry.Channel(2).Add(state); registry.Touch(2);
        registry.Set(0, "WINDOW", "briefing"); registry.Set(0, "CAMPAIGNPHASE", 12); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW briefing { *CLASSNAME P3Menu }"),
            new TextLocalization(new Dictionary<string, string> { ["BRIEFING_L_M1"] = "Title||Paragraph", ["STORY_L_M1"] = "Objectives|Keep alive" }));
        view.Synchronize(registry, 0); var overlay = new Overlay(); view.Render(registry, overlay, 0);
        Assert.Contains("Title\n\nParagraph", overlay.Texts); Assert.Contains("Objectives\nKeep alive", overlay.Texts);
        Assert.Contains(new Vector4(83, 99, 192, 246), overlay.Clips); Assert.Contains(new Vector4(384, 99, 167, 246), overlay.Clips);
        Assert.Null(overlay.Clips[^1]);
    }
    [Fact]
    public void OriginalMapVideoGatesMarkersAndPlacesTheSelectedLocationCard()
    {
        var definition = new CampaignDefinition(RegistryText.Parse("""
            *campaigns { *light {} }
            *locations { *town { *position 400,200 *iconsurface town_icon } *forest { *position 500,200 *iconsurface forest_icon } }
            *challenges { *one { *location town } *two { *location town } *three { *location forest } }
            *newgame_light { *CAMPAIGN light { *one "" *two "" *three "" } *CHARACTERS {} }
            """));
        var registry = new ClientRegistry(); registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "selectchallenge"); registry.Set(0, "CAMPAIGNPHASE", 5); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW selectchallenge { *CLASSNAME P3SelectChallenge }"), new TextLocalization([]));
        view.Synchronize(registry, 0);
        var initial = new Overlay(); view.Render(registry, initial, 0);
        var video = view.MapVideo!.Value;
        Assert.False(view.MapVideoReady);
        Assert.Contains((video.Surface, new Vector4(0, 0, 640, 480), 0xFF7F7F7Fu, (Vector4?)new Vector4(0, 0, 512, 480)), initial.Images);
        Assert.Equal(2, initial.Calls.Count); Assert.Equal("rectangle", initial.Calls[0]); Assert.Equal("image", initial.Calls[1]);
        Assert.Empty(initial.Icons); Assert.Empty(initial.Labels);
        Assert.Contains((new Vector4(0, 0, 640, 480), 0xFF000000u), initial.Rectangles);
        Assert.DoesNotContain("one", initial.Texts); Assert.DoesNotContain("Gold", initial.Texts);

        view.CompleteMapVideo(video); var sink = new Overlay(); view.Render(registry, sink, 0);
        Assert.True(view.MapVideoReady);
        Assert.Contains(("town_icon", new Vector4(30, 301, 127, 127), 0xFF7F7F7Fu), sink.Icons);
        Assert.Contains(sink.Labels, l => l.Value == "LOCATION_TOWN" && l.Position == new Vector2(320, 421) && l.Size == 26 && l.Width == 640 && l.Centered);
        Assert.Contains(sink.Labels, l => l.Value == "CHALLENGE_ONE");
        Assert.Contains(sink.Labels, l => l.Value == "CHALLENGE_TWO");
        Assert.DoesNotContain(sink.Texts, value => value.Contains("Gold", StringComparison.Ordinal) || value.Contains("Help", StringComparison.Ordinal)
            || value.Contains("Enter", StringComparison.Ordinal) || value == "light");
        AssertMarker(400);
        view.HorizontalCommand(1); AssertMarker(500);
        view.Hover(new Vector2(400, 200)); AssertMarker(400);
        sink = new Overlay(); view.Render(registry, sink, 0);
        Assert.Contains(("town_icon", new Vector4(30, 301, 127, 127), 0xFF7F7F7Fu), sink.Icons);
        Assert.Contains(sink.Labels, l => l.Value == "LOCATION_TOWN" && l.Position == new Vector2(320, 421) && l.Size == 26 && l.Width == 640 && l.Centered);

        void AssertMarker(float x)
        {
            var sink = new Overlay(); view.Render(registry, sink, 0);
            var markers = sink.Images.Where(i => i.Name == "GUI_GenericLocation3_1").ToArray();
            Assert.Equal(2, markers.Length);
            Assert.All(markers, marker => Assert.Equal(new Vector4(0, 0, 32, 32), marker.Source));
            var selected = Assert.Single(sink.Images, i => i.Name == "GUI_GenericLocation3_3");
            Assert.Equal(x - 15, selected.Bounds.X);
            Assert.Equal(new Vector4(0, 0, 32, 32), selected.Source);
        }
    }

    [Fact]
    public void CompletedMissionWithABonusMissionIsMarkedOnTheMapUntilAndAfterItsItemIsFound()
    {
        var definition = new CampaignDefinition(RegistryText.Parse("""
            *campaigns { *light {} }
            *locations { *town { *position 400,200 } *forest { *position 500,200 } }
            *challenges
            {
                *one { *location town *character paladin { *specialaward_0 challenge:bonus } }
                *two { *location town } *three { *location forest *specialaward_0 challenge:bonus } *bonus { *location forest }
            }
            *newgame_light { *CAMPAIGN light { *one "3,0,0" *two "3,0,0" *three "1,0,0" } *CHARACTERS {} }
            """));
        var registry = new ClientRegistry(); registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "selectchallenge"); registry.Set(0, "CAMPAIGNPHASE", 5); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW selectchallenge { *CLASSNAME P3SelectChallenge }"), new TextLocalization([]));
        view.Synchronize(registry, 0);
        // Непройденная three с доп. миссией и пройденная two без неё — без метки.
        Assert.Equal(CampaignBonus.Hidden, view.Bonus("one"));
        Assert.Equal(CampaignBonus.None, view.Bonus("two")); Assert.Equal(CampaignBonus.None, view.Bonus("three"));
        var hidden = new Overlay(); view.Render(registry, hidden, 0);
        Assert.DoesNotContain(hidden.Images, i => i.Bounds.Z == 14);
        view.CompleteMapVideo(view.MapVideo!.Value);
        hidden = new Overlay(); view.Render(registry, hidden, 0);
        // Строка one (панель города слева от маркера: 400 − 301) и малая метка у маркера города.
        var row = new Vector4(374, 213, 14, 14); var badge = new Vector4(406, 182, 14, 14);
        Assert.Contains(hidden.Images, i => i.Name == "GUI_GenericLocation3_1" && i.Bounds == row && i.Color == 0xFF7F7F7F);
        Assert.Contains(hidden.Images, i => i.Name == "GUI_GenericLocation3_3" && i.Bounds == row);
        Assert.Contains(hidden.Images, i => i.Name == "GUI_GenericLocation3_3" && i.Bounds == badge);
        Assert.Equal(4, hidden.Images.Count(i => i.Bounds.Z == 14));

        registry.Channel(2).Find("GAMESTATE")!.Find("CAMPAIGN")!.SetValue("bonus", ""); registry.Touch(2);
        view.Synchronize(registry, 0);
        Assert.Equal(CampaignBonus.Found, view.Bonus("one"));
        var found = new Overlay(); view.Render(registry, found, 0);
        var mark = Assert.Single(found.Images, i => i.Bounds.Z == 14);
        Assert.Equal(("GUI_GenericLocation3_1", row, 0xFF404040u), (mark.Name, mark.Bounds, mark.Color));
    }

    [Fact]
    public void MapRejectsPointerUntilCurrentOpeningVideoCompletes()
    {
        var (view, registry, _) = MapForInput();
        AssertOpeningBlocked();
        var first = view.MapVideo!.Value;
        view.CompleteMapVideo(first);
        Assert.Equal("challenge one", view.ConfirmCommand());

        view.Synchronize(registry, 0, worldNumber: 1);
        view.CompleteMapVideo(first);
        AssertOpeningBlocked();
        view.CompleteMapVideo(view.MapVideo!.Value);
        Assert.Equal("challenge one", view.ConfirmCommand());
        view.Pointer(new Vector2(500, 200), true); view.Pointer(new Vector2(500, 200), false);
        Assert.Equal("three", view.SelectedChallenge);
        var missions = new Overlay(); view.Render(registry, missions, 0);
        Assert.Contains("CHALLENGE_THREE", missions.Texts);

        void AssertOpeningBlocked()
        {
            Assert.False(view.MapVideoReady);
            Assert.Null(view.Pointer(new Vector2(500, 200), true));
            Assert.Null(view.Pointer(new Vector2(500, 200), false));
            Assert.Equal("one", view.SelectedChallenge);
        }
    }

    [Fact]
    public void MapVideoCompletionRejectsStaleVersionsAndResetsOnPhaseReentry()
    {
        var (view, registry, _) = MapForInput();
        var first = view.MapVideo!.Value;
        view.CompleteMapVideo(first); Assert.True(view.MapVideoReady);
        view.Synchronize(registry, 0, worldNumber: 0);
        Assert.Equal(first, view.MapVideo); Assert.True(view.MapVideoReady);
        view.Pointer(new Vector2(500, 200), true); view.Pointer(new Vector2(500, 200), false);
        var popup = new Overlay(); view.Render(registry, popup, 0);
        Assert.Contains(popup.Rectangles, rectangle => rectangle.Bounds.Z == 301);

        view.Synchronize(registry, 0, worldNumber: 1);
        var second = view.MapVideo!.Value;
        Assert.NotEqual(first, second); Assert.False(view.MapVideoReady);
        view.CompleteMapVideo(first); Assert.False(view.MapVideoReady);
        view.CompleteMapVideo(second); Assert.True(view.MapVideoReady);

        registry.Set(0, "CAMPAIGNPHASE", 9); view.Synchronize(registry, 0, worldNumber: 1);
        Assert.Null(view.MapVideo);
        registry.Set(0, "CAMPAIGNPHASE", 5); view.Synchronize(registry, 0, worldNumber: 1);
        var third = view.MapVideo!.Value;
        Assert.NotEqual(second, third); Assert.False(view.MapVideoReady);
        view.CompleteMapVideo(second); Assert.False(view.MapVideoReady);
        view.CompleteMapVideo(third); Assert.True(view.MapVideoReady);
    }

    [Fact]
    public void MapAlwaysShowsSelectedLocationMissionsForHostAndGuest()
    {
        var (view, registry, _) = MapForInput(); view.CompleteMapVideo(view.MapVideo!.Value);
        view.Pointer(new Vector2(500, 200), true); Assert.Null(view.Pointer(new Vector2(500, 200), false));
        Assert.Equal("three", view.SelectedChallenge);
        var popup = new Overlay(); view.Render(registry, popup, 0);
        Assert.Contains((new Vector4(199, 200, 301, 40), 0xF0181818u), popup.Rectangles);

        view.Pointer(new Vector2(400, 200), true); Assert.Null(view.Pointer(new Vector2(400, 200), false));
        popup = new Overlay(); view.Render(registry, popup, 0);
        Assert.Contains((new Vector4(99, 200, 301, 60), 0xF0181818u), popup.Rectangles);
        Assert.Contains(popup.Labels, l => l.Value == "CHALLENGE_ONE" && l.Position == new Vector2(249.5f, 211));
        Assert.Contains(popup.Labels, l => l.Value == "CHALLENGE_TWO" && l.Position == new Vector2(249.5f, 231));
        view.Hover(new Vector2(500, 200)); Assert.Equal("three", view.SelectedChallenge);

        view.Pointer(new Vector2(400, 200), true); view.Pointer(new Vector2(400, 200), false);
        var visible = new Overlay(); view.Render(registry, visible, 0);
        Assert.Contains(visible.Rectangles, r => r.Bounds.Z == 301);

        view.Synchronize(registry, 1); view.Pointer(new Vector2(400, 200), true); view.Pointer(new Vector2(400, 200), false);
        view.Pointer(new Vector2(109, 230), true); Assert.Null(view.Pointer(new Vector2(109, 230), false));
        Assert.Equal("two", view.SelectedChallenge); Assert.Null(view.ConfirmCommand());

        Assert.Null(view.Pointer(new Vector2(109, 230), false));
    }

    [Fact]
    public void MouseMapGroupsMissionsAtLocationsAndNeverStartsHiddenOrNonHostChoice()
    {
        var definition = new Reclave.Game.CampaignDefinition(RegistryText.Parse("""
            *campaigns { *light {} }
            *locations { *town { *position 400,200 *iconsurface town_icon } *forest { *position 500,200 } }
            *challenges { *one { *location town } *two { *location town } *three { *location forest } *hidden { *location town *hidefrommap 1 } }
            *newgame_light { *CAMPAIGN light { *one "" *two "" *three "" *hidden "" } *CHARACTERS {} }
            """));
        var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "selectchallenge"); registry.Set(0, "CAMPAIGNPHASE", 5); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW selectchallenge { *CLASSNAME P3SelectChallenge }"), new TextLocalization([]));
        view.Synchronize(registry, 0);
        view.CompleteMapVideo(view.MapVideo!.Value);
        Assert.Equal(3, view.Choices.Count);
        view.Pointer(new Vector2(500, 200), true); Assert.Null(view.Pointer(new Vector2(500, 200), false));
        Assert.Equal("three", view.SelectedChallenge);
        view.Pointer(new Vector2(199, 200), true); Assert.Null(view.Pointer(new Vector2(199, 200), false));
        view.Pointer(new Vector2(209, 210), true); Assert.Equal("challenge three", view.Pointer(new Vector2(209, 210), false));
        view.Pointer(new Vector2(400, 200), true); view.Pointer(new Vector2(400, 200), false);
        Assert.Equal("one", view.SelectedChallenge);
        view.Pointer(new Vector2(99, 200), true); view.Pointer(new Vector2(99, 200), false);
        view.Pointer(new Vector2(109, 230), true); Assert.Equal("challenge two", view.Pointer(new Vector2(109, 230), false));
        var original = registry.Channel(2).Find("GAMESTATE")!.Clone();
        view.Synchronize(registry, 1);
        view.Pointer(new Vector2(99, 200), true); view.Pointer(new Vector2(99, 200), false);
        view.Pointer(new Vector2(109, 210), true); Assert.Null(view.Pointer(new Vector2(109, 210), false));
        Assert.Equal(original.Find("CAMPAIGN")!.Children.Count, registry.Channel(2).Find("GAMESTATE")!.Find("CAMPAIGN")!.Children.Count);
    }

    [Fact]
    public void MouseEquipmentWaitsForIntroAndPersonalCommandsStopWhenReady()
    {
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Channel(3).Add(RegistryText.Parse("*EQUIPMENT { *owned { *OWNED 1 *AVAILABLE 0 } *stock { *OWNED 0 *AVAILABLE 1 } }").Find("EQUIPMENT")!);
        registry.Set(0, "WINDOW", "equipcharacter"); registry.Set(0, "CAMPAIGNPHASE", 8); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equipcharacter { *CLASSNAME P3EquipCharacter }"), new TextLocalization([]));
        view.Synchronize(registry, 1);
        var characterVideo = Assert.Single(view.CampaignVideos);
        view.Pointer(new Vector2(100, 276), true); Assert.Null(view.Pointer(new Vector2(100, 276), false));
        Assert.Equal(CampaignEquipmentScreen.Intro, view.EquipmentScreen);
        view.CompleteEquipmentVideo(characterVideo);
        view.Pointer(new Vector2(100, 276), true); Assert.Null(view.Pointer(new Vector2(100, 276), false));
        Assert.Equal(CampaignEquipmentScreen.OpeningEquipment, view.EquipmentScreen);
        var equipmentVideo = Assert.Single(view.CampaignVideos, video => video.Surface == "*VIDEO_Gui_CharBird_02B");
        view.CompleteEquipmentVideo(equipmentVideo);
        Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
        view.MoveSelection(1);
        view.ConfirmCommand(); Assert.Equal(CampaignEquipmentScreen.Items, view.EquipmentScreen);
        Assert.Equal("equip_sell owned", view.ItemCommand(false)); Assert.Null(view.ItemCommand(true));
        view.HorizontalCommand(1); Assert.Equal("stock", view.SelectedItem);
        Assert.Equal("equip_buy stock", view.ItemCommand(true));
        registry.Set(0, "EQUIPMENTREADY", 1); view.Synchronize(registry, 1);
        Assert.Null(view.Pointer(new Vector2(100, 100), false)); Assert.Null(view.ConfirmCommand());
        Assert.Null(view.ItemCommand(true)); Assert.Null(view.CharacterCommand(1));
        // Readiness forced by the server turns the list into the waiting screen; its «Отменить» waits a second.
        Assert.True(view.EquipmentWaiting); Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
        view.Update(1, registry);
        Assert.Equal(CampaignWindow.LeaveGameCommand, view.ConfirmCommand());
    }

    [Fact]
    public void ReplacingWindowCancelsMouseCaptureFromPreviousPhase()
    {
        var registry = new ClientRegistry(); var definition = CampaignTests.Definition();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "selectchallenge"); registry.Set(0, "CAMPAIGNPHASE", 5); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW selectchallenge { *CLASSNAME P3SelectChallenge } *WINDOW briefing { *CLASSNAME P3Menu }"), new TextLocalization([]));
        view.Synchronize(registry, 0); view.Pointer(new Vector2(100, 250), true);
        registry.Set(0, "WINDOW", "briefing"); registry.Set(0, "CAMPAIGNPHASE", 9); view.Synchronize(registry, 0);
        Assert.Null(view.Pointer(new Vector2(100, 250), false)); Assert.Equal("gui_next 9", view.ConfirmCommand());
        view.Pointer(new Vector2(320, 414), true); Assert.Equal("gui_next 9", view.Pointer(new Vector2(320, 414), false));
    }

    [Fact]
    public void WindowReadsReplicaCapturesInputAndAuthorizesHostCommands()
    {
        var definition = CampaignTests.Definition();
        var windows = RegistryText.Parse("*WINDOW selectchallenge { *CLASSNAME P3SelectChallenge } *WINDOW briefing { *CLASSNAME P3Menu }");
        var view = new CampaignWindow(definition, windows, new TextLocalization([]));
        var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "selectchallenge"); registry.Set(0, "CAMPAIGNPHASE", 5); registry.Set(0, "CAMPAIGNHOST", 0);
        view.Synchronize(registry, 1);
        view.CompleteMapVideo(view.MapVideo!.Value);
        Assert.True(view.CapturesInput); Assert.False(view.CanAdvance); Assert.Null(view.ConfirmCommand());
        Assert.DoesNotContain(view.Choices, c => c.Key == "l_m2");
        view.Synchronize(registry, 0);
        Assert.Equal("challenge l_m1", view.ConfirmCommand());
        view.MoveSelection(-1); Assert.Equal("l_m1", view.SelectedChallenge);
        registry.Set(0, "WINDOW", "briefing"); registry.Set(0, "CAMPAIGNPHASE", 12);
        view.Synchronize(registry, 0); Assert.Null(view.ConfirmCommand());
        Assert.Equal("cmd loadinginforeceived", view.Update(0, registry));
        registry.Set(0, "CAMPAIGNPHASE", 9);
        view.Synchronize(registry, 0); Assert.Equal("gui_next 9", view.ConfirmCommand());
        registry.Set(0, "WINDOW", ""); registry.Set(0, "CAMPAIGNPHASE", 2);
        view.Synchronize(registry, 0); Assert.False(view.CapturesInput); Assert.Null(view.ConfirmCommand());
    }

    [Theory]
    [InlineData(9, 0)]
    [InlineData(9, 1)]
    [InlineData(12, 0)]
    [InlineData(12, 1)]
    public void LoadingHidesContinuationAndRejectsKeyboardAndCapturedPointerUntilReady(int phase, int client)
    {
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("Light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "briefing"); registry.Set(0, "CAMPAIGNPHASE", phase); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW briefing { *CLASSNAME P3Menu }"), new TextLocalization([]));
        view.Synchronize(registry, client); view.Pointer(new Vector2(320, 414), true);
        view.Synchronize(registry, client, worldReady: false);
        Assert.Null(view.ConfirmCommand()); Assert.Null(view.Pointer(new Vector2(320, 414), false));
        view.MoveFocus(1); Assert.Null(view.ConfirmCommand());
        var loading = new Overlay(); view.Render(registry, loading, 0);
        Assert.Contains("STD_LOADING", loading.Texts);
        Assert.Null(view.Update(0, registry));
        Assert.DoesNotContain(loading.Texts, s => s.Contains("Enter", StringComparison.Ordinal) || s is "MENU_CONTINUE" or "Загрузить миссию");
        view.Synchronize(registry, client, worldReady: true); view.MoveFocus(1);
        var ready = new Overlay(); view.Render(registry, ready, 0);
        if (phase == 12)
        {
            Assert.Contains("STD_LOADING", ready.Texts); Assert.Null(view.ConfirmCommand());
            Assert.Equal(client == 0 ? "cmd loadinginforeceived" : null, view.Update(1, registry));
            return;
        }
        Assert.DoesNotContain("STD_LOADING", ready.Texts);
        if (client == 0)
        {
            Assert.Contains("MENU_CONTINUE", ready.Texts);
            Assert.Equal("gui_next " + phase, view.ConfirmCommand());
        }
        else { Assert.Contains("Ожидание ведущего", ready.Texts); Assert.Null(view.ConfirmCommand()); }
    }

    [Fact]
    public void BriefingRequestsLoadingOnceAndCanLoadAnotherMissionAfterReturningToMap()
    {
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("Light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "briefing"); registry.Set(0, "CAMPAIGNPHASE", 12); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW briefing { *CLASSNAME P3Menu }"), new TextLocalization([]));
        view.Synchronize(registry, 1); Assert.Null(view.Update(0, registry));
        view.Synchronize(registry, 0);
        Assert.Equal("cmd loadinginforeceived", view.Update(1, registry));
        view.Synchronize(registry, 0); Assert.Null(view.Update(2, registry));
        Assert.Null(view.ConfirmCommand());
        view.Pointer(new Vector2(320, 414), true); Assert.Null(view.Pointer(new Vector2(320, 414), false));
        registry.Set(0, "CAMPAIGNPHASE", 5); view.Synchronize(registry, 0);
        registry.Set(0, "CAMPAIGNPHASE", 12); view.Synchronize(registry, 0);
        Assert.Equal("cmd loadinginforeceived", view.Update(3, registry));
    }

    [Fact]
    public void ReplicatedProgressRebuildsChoicesWithoutMutatingState()
    {
        var definition = CampaignTests.Definition();
        var registry = new ClientRegistry(); var state = definition.NewGame("light", 1);
        registry.Channel(2).Add(state); registry.Touch(2);
        registry.Set(0, "WINDOW", "selectchallenge"); registry.Set(0, "CAMPAIGNPHASE", 5); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW selectchallenge { *CLASSNAME P3SelectChallenge }"), new TextLocalization([]));
        view.Synchronize(registry, 0);
        view.CompleteMapVideo(view.MapVideo!.Value);
        state.Find("CAMPAIGN")!.SetValue("l_m2", ""); registry.Touch(2);
        view.Synchronize(registry, 0); view.MoveSelection(1);
        Assert.Equal("challenge l_m2", view.ConfirmCommand());
        view.MoveSelection(1); Assert.Equal("l_m1", view.SelectedChallenge);
        var overlay = new Overlay(); view.Render(registry, overlay, 0);
        Assert.Contains("*VIDEO_Gui_Map_01", overlay.Surfaces);
        Assert.Equal("", state.Find("CAMPAIGN")!.GetValue("l_m2"));
        registry.Set(0, "WINDOW", "unsupported"); view.Synchronize(registry, 0);
        Assert.False(view.CapturesInput);
    }

    [Fact]
    public void EquipmentUsesPersonalReplicaAndAllowsNonHostToReady()
    {
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Channel(3).Add(RegistryText.Parse("*EQUIPMENT { *owned { *OWNED 1 *AVAILABLE 0 } *stock { *OWNED 0 *AVAILABLE 1 } }").Find("EQUIPMENT")!);
        registry.Touch(3);
        registry.Set(0, "WINDOW", "equipcharacter"); registry.Set(0, "CAMPAIGNPHASE", 8); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equipcharacter { *CLASSNAME P3EquipCharacter }"), new TextLocalization([]));
        view.Synchronize(registry, 1);
        Assert.False(view.CanAdvance); Assert.Null(view.ReadyCommand());
        var characterVideo = Assert.Single(view.CampaignVideos); view.CompleteEquipmentVideo(characterVideo);
        Assert.Equal(CampaignEquipmentScreen.Character, view.EquipmentScreen);
        Assert.Null(view.ConfirmCommand());
        var equipmentVideo = Assert.Single(view.CampaignVideos, video => video.Surface == "*VIDEO_Gui_CharBird_02B");
        view.CompleteEquipmentVideo(equipmentVideo);
        view.MoveSelection(1);
        view.ConfirmCommand(); Assert.Equal(CampaignEquipmentScreen.Items, view.EquipmentScreen);
        Assert.Null(view.ItemCommand(true)); Assert.Equal("equip_sell owned", view.ItemCommand(false));
        view.HorizontalCommand(1); Assert.Equal("equip_buy stock", view.ItemCommand(true)); Assert.Null(view.ItemCommand(false));
        Assert.True(view.Back(out var back)); Assert.Null(back);
        Assert.True(view.Back(out back)); Assert.Null(back);
        Assert.Equal("cmd nextcharacter", view.CharacterCommand(1));
        registry.Set(0, "EQUIPMENTREADY", 1); view.Synchronize(registry, 1);
        Assert.Null(view.ConfirmCommand()); Assert.Null(view.ItemCommand(true)); Assert.Null(view.CharacterCommand(1));
        Assert.Equal("1", registry.Channel(3).Find("EQUIPMENT")!.Find("stock")!.GetValue("AVAILABLE"));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(512, false)]
    [InlineData(512, true)]
    public void EquipmentEmptySlotCanBeConfirmedAndSurvivesReplicaUpdates(int type, bool mouse)
    {
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Channel(3).Add(RegistryText.Parse($"*EQUIPMENT {{ *owned {{ *TYPE {type} *PRICE 40 *OWNED 1 *AVAILABLE 1 }} *stock {{ *TYPE {type} *PRICE 70 *OWNED 0 *AVAILABLE 1 }} }}").Find("EQUIPMENT")!);
        registry.Set(0, "WINDOW", "equipcharacter"); registry.Set(0, "CAMPAIGNPHASE", 8); registry.Set(0, "FREEGOLD", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equipcharacter { *CLASSNAME P3EquipCharacter }"),
            new TextLocalization([new("MENU_EMPTYSLOT", "Empty slot")]));
        view.Synchronize(registry, 1); view.CompleteEquipmentVideo(Assert.Single(view.CampaignVideos));
        view.ConfirmCommand(); view.CompleteEquipmentVideo(view.CampaignVideos[^1]);
        view.MoveSelection(1); view.ConfirmCommand();
        Assert.Equal("owned", view.SelectedItem);
        var choices = new Overlay(); view.Render(registry, choices, 0);
        Assert.Contains(choices.Labels, label => label.Value == "Empty slot");
        string? command;
        if (mouse)
        {
            view.Pointer(new Vector2(100, 70), true);
            command = view.Pointer(new Vector2(100, 70), false);
        }
        else
        {
            view.MoveSelection(-1); Assert.Equal("", view.SelectedItem);
            view.Synchronize(registry, 1); Assert.Equal("", view.SelectedItem);
            command = view.ConfirmCommand();
        }
        Assert.Equal("equip_sell owned", command);
        Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
        registry.Channel(3).Find("EQUIPMENT")!.Find("owned")!.SetValue("OWNED", "0");
        registry.Set(0, "FREEGOLD", 40); registry.Touch(3); view.Synchronize(registry, 1);
        var empty = new Overlay(); view.Render(registry, empty, 0);
        Assert.Contains(empty.Labels, label => label.Value == "Empty slot");
        view.ConfirmCommand(); Assert.Equal("", view.SelectedItem);
        Assert.Null(view.ConfirmCommand()); Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
        view.ConfirmCommand(); view.MoveSelection(1);
        Assert.Equal("equip_buy owned", view.ConfirmCommand());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void EquipmentWithOneItemCanCycleBackToEmptySlot(int direction)
    {
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Channel(3).Add(RegistryText.Parse("*EQUIPMENT { *owned { *TYPE 0 *PRICE 40 *OWNED 1 *AVAILABLE 1 } }").Find("EQUIPMENT")!);
        registry.Set(0, "WINDOW", "equipcharacter"); registry.Set(0, "CAMPAIGNPHASE", 8);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equipcharacter { *CLASSNAME P3EquipCharacter }"), new TextLocalization([]));
        view.Synchronize(registry, 0); view.CompleteEquipmentVideo(Assert.Single(view.CampaignVideos));
        view.ConfirmCommand(); view.CompleteEquipmentVideo(view.CampaignVideos[^1]); view.MoveSelection(1);
        var equipment = new Overlay(); view.Render(registry, equipment, 0);
        Assert.Equal(["<", ">"], equipment.Labels.Where(label => label.Value is "<" or ">").Select(label => label.Value));
        Assert.Equal("equip_sell owned", view.HorizontalCommand(direction));
        Assert.Equal("", view.SelectedItem);
    }

    [Theory]
    [InlineData("item_upgrade", 0, 90)]
    [InlineData("armour_level1", 2, 50)]
    public void EquipmentEmptySlotCommandRefundsOnlyItsOwnerAndPersists(string item, int row, int price)
    {
        using var harness = CampaignEquipmentTests.Harness(); harness.Load();
        var definition = CampaignEquipmentTests.Definition();
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        game.StartCampaign(definition, "light", 1); harness.Load();
        Assert.True(game.SelectCampaignChallenge(0, "mission")); harness.Frame(0); harness.Load();
        var session = harness.Clients[0];
        session.GameCommand("equip_buy " + item); harness.Frame(4);
        Assert.Contains(item, game.Campaign!.PlayerItems(0));
        Assert.Equal(0, session.World.Registry.GetInt(0, "FREEGOLD"));
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equipcharacter { *CLASSNAME P3EquipCharacter }"), new TextLocalization([]));
        view.Synchronize(session.World.Registry, 0); view.CompleteEquipmentVideo(Assert.Single(view.CampaignVideos));
        view.ConfirmCommand(); view.CompleteEquipmentVideo(view.CampaignVideos[^1]);
        view.MoveSelection(row + 1); view.ConfirmCommand();
        Assert.Equal(item, view.SelectedItem);
        view.Pointer(new Vector2(100, 70), true);
        var command = view.Pointer(new Vector2(100, 70), false);
        Assert.Equal("equip_sell " + item, command);
        session.GameCommand(command!); harness.Frame(4);
        view.Synchronize(session.World.Registry, 0);
        Assert.Equal("", view.SelectedItem); Assert.Equal(price, view.FreeGold);
        Assert.Equal(100, game.Campaign.Gold);
        Assert.DoesNotContain(item, game.Campaign.PlayerItems(0));
        Assert.Equal(["item_basic", "item_shield"], game.Campaign.PlayerItems(1));
        Assert.Equal(50, harness.Clients[1].World.Registry.GetInt(0, "FREEGOLD"));
        Assert.Equal("Player_paladin", game.Records[0].Character);
        Assert.DoesNotContain(Assert.IsType<CharacterObject>(harness.World[game.Records[0].Object]).Rpg.Inventories.SelectMany(inventory => inventory.Items), owned => owned.Name == item);
        var restored = new CampaignProgress(definition, CampaignSave.Decode(CampaignSave.Encode(game.Campaign.SaveState())));
        Assert.Equal(game.Campaign.PlayerItems(0), restored.PlayerItems(0));
        Assert.Equal(game.Campaign.PlayerItems(1), restored.PlayerItems(1));
    }

    [Fact]
    public void EquipmentTransitionsKeepTheCompletedBackgroundUnderTheNextMovie()
    {
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "equipcharacter"); registry.Set(0, "CAMPAIGNPHASE", 8);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equipcharacter { *CLASSNAME P3EquipCharacter }"), new TextLocalization([]));
        view.Synchronize(registry, 0);
        view.CompleteEquipmentVideo(Assert.Single(view.CampaignVideos)); view.ConfirmCommand();
        var opening = new Overlay(); view.Render(registry, opening, 0);
        // Пока у02B нет текстуры, Image пропускает его, сохраняя завершённый02A.
        Assert.Equal(["*VIDEO_Gui_CharBird_02A", "*VIDEO_Gui_CharBird_02B", "*VIDEO_Gui_CharBird_00LA"], opening.Images.Select(image => image.Name));
        view.CompleteEquipmentVideo(view.CampaignVideos[^1]); view.ReadyCommand();
        var departure = new Overlay(); view.Render(registry, departure, 0);
        Assert.Equal(["*VIDEO_Gui_CharBird_02A", "*VIDEO_Gui_CharBird_02B", "*VIDEO_Gui_CharBird_02C"], departure.Images.Select(image => image.Name));
    }

    [Fact]
    public void EquipmentSceneLiesBetweenTheBackgroundAndTheForegroundWing()
    {
        // GW1005C0D0: фон окна позади героя из мира campaign.xw, кадр 01LA (нижнее крыло, рамка) и текст — поверх.
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "equipcharacter"); registry.Set(0, "CAMPAIGNPHASE", 8);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equipcharacter { *CLASSNAME P3EquipCharacter }"), new TextLocalization([]));
        view.Synchronize(registry, 0);
        var intro = new Overlay(); view.Render(registry, intro, 0, sink => intro.Calls.Add("scene"));
        Assert.False(view.EquipmentSceneVisible);
        Assert.DoesNotContain("scene", intro.Calls);
        view.CompleteEquipmentVideo(Assert.Single(view.CampaignVideos));
        // GC:10040895: мир с героем появляется лишь после ответа сервера на equip_fadecharacter 1.
        var hidden = new Overlay(); view.Render(registry, hidden, 0, sink => hidden.Calls.Add("scene"));
        Assert.DoesNotContain("scene", hidden.Calls);
        registry.Set(0, "EQUIPCHARACTERSHOWN", 1); view.Synchronize(registry, 0);
        var character = new Overlay(); view.Render(registry, character, 0, sink => character.Calls.Add("scene"));
        Assert.True(view.EquipmentSceneVisible);
        Assert.Equal(["rectangle", "image", "scene", "image", "rectangle"], character.Calls.Take(5));
        Assert.Equal("*VIDEO_Gui_CharBird_01LA", character.Images[1].Name);
        Assert.Contains(view.EquipmentStills, video => video.Surface == "*VIDEO_Gui_CharBird_01LA");
        Assert.NotEmpty(character.Texts);
        view.ConfirmCommand();
        var opening = new Overlay(); view.Render(registry, opening, 0, sink => opening.Calls.Add("scene"));
        Assert.Equal(["rectangle", "image", "image", "scene", "image"], opening.Calls);
        Assert.Equal(("*VIDEO_Gui_CharBird_00LA", new Vector4(350, 0, 290, 480), 0xFF7F7F7Fu, (Vector4?)new Vector4(24, 0, 232, 480)), opening.Images[^1]);
        view.CompleteEquipmentVideo(view.CampaignVideos[^1]);
        var equipment = new Overlay(); view.Render(registry, equipment, 0, sink => equipment.Calls.Add("scene"));
        Assert.Equal(["rectangle", "image", "image", "scene", "image"], equipment.Calls.Take(5));
        Assert.Equal("*VIDEO_Gui_CharBird_02LA", equipment.Images[2].Name);
    }

    [Fact]
    public void EquipmentForegroundStillsAreLoadedFromTheIntroAndKeptThroughEveryState()
    {
        // Кадры 01LA/00LA/02LA и стрелки — однокадровые ролики. Декодер, открытый при смене состояния,
        // первые мгновения не давал кадра, и герой мигал перед нижним крылом: они открыты на всю фазу.
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "equipcharacter"); registry.Set(0, "CAMPAIGNPHASE", 8);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equipcharacter { *CLASSNAME P3EquipCharacter }"), new TextLocalization([]));
        view.Synchronize(registry, 0);
        string[] surfaces = ["*VIDEO_Gui_CharBird_LA", "*VIDEO_Gui_CharBird_RA", "*VIDEO_Gui_CharBird_01LA", "*VIDEO_Gui_CharBird_00LA", "*VIDEO_Gui_CharBird_02LA"];
        var stills = view.EquipmentStills.ToArray();
        Assert.Equal(surfaces, stills.Select(still => still.Surface));
        Assert.All(stills, still => Assert.DoesNotContain(still, view.CampaignVideos));
        foreach (var still in stills) { view.CompleteEquipmentVideo(still); }
        Assert.Equal(CampaignEquipmentScreen.Intro, view.EquipmentScreen);
        view.CompleteEquipmentVideo(Assert.Single(view.CampaignVideos));
        Assert.Equal(stills, view.EquipmentStills);
        view.ConfirmCommand();
        Assert.Equal(CampaignEquipmentScreen.OpeningEquipment, view.EquipmentScreen);
        Assert.Equal(stills, view.EquipmentStills);
        view.CompleteEquipmentVideo(view.CampaignVideos[^1]);
        Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
        Assert.Equal(stills, view.EquipmentStills);
        Assert.True(view.Back(out _));
        Assert.Equal(CampaignEquipmentScreen.Character, view.EquipmentScreen);
        Assert.Equal(stills, view.EquipmentStills);
        registry.Set(0, "CAMPAIGNPHASE", 5); view.Synchronize(registry, 0);
        Assert.Empty(view.EquipmentStills);
    }

    [Fact]
    public void EquipmentFadesTheCharacterInAfterTheIntroAndOutOnStart()
    {
        // GW1005C0D0: конец 02A — equip_fadecharacter 1 (один раз); GW10059B60: «Начать игру» — equip_fadecharacter 0.
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "equipcharacter"); registry.Set(0, "CAMPAIGNPHASE", 8);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equipcharacter { *CLASSNAME P3EquipCharacter }"), new TextLocalization([]));
        view.Synchronize(registry, 0);
        Assert.Null(view.Update(0, registry));
        view.CompleteEquipmentVideo(Assert.Single(view.CampaignVideos));
        Assert.Equal("equip_fadecharacter 1", view.Update(0, registry));
        Assert.Null(view.Update(0, registry));
        view.ConfirmCommand(); view.CompleteEquipmentVideo(view.CampaignVideos[^1]);
        Assert.Equal("equip_fadecharacter 0", view.ReadyCommand());
        Assert.Equal(CampaignEquipmentScreen.Outro, view.EquipmentScreen);
    }

    [Fact]
    public void EquipmentChevronsOnlyFollowSelectedRowAndCharacterHasNoArrowOverlay()
    {
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Channel(3).Add(RegistryText.Parse("*EQUIPMENT { *bolts { *TYPE 272 *OWNED 1 *AVAILABLE 1 } *morebolts { *TYPE 272 *OWNED 0 *AVAILABLE 1 } *potion { *TYPE 262 *OWNED 1 *AVAILABLE 1 } *morepotions { *TYPE 262 *OWNED 0 *AVAILABLE 1 } }").Find("EQUIPMENT")!);
        registry.Touch(3); registry.Set(0, "WINDOW", "equipcharacter"); registry.Set(0, "CAMPAIGNPHASE", 8);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equipcharacter { *CLASSNAME P3EquipCharacter }"), new TextLocalization([]));
        view.Synchronize(registry, 0); view.CompleteEquipmentVideo(Assert.Single(view.CampaignVideos));
        var character = new Overlay(); view.Render(registry, character, 0);
        var highlight = Assert.Single(character.Rectangles, rectangle => rectangle.Bounds.Y == 264);
        var arrows = character.Images.Where(image => image.Name is "*VIDEO_Gui_CharBird_LA" or "*VIDEO_Gui_CharBird_RA").ToArray();
        Assert.Equal(2, arrows.Length);
        Assert.All(arrows, arrow =>
        {
            Assert.Equal(0xFF7F7F7Fu, arrow.Color);
            Assert.True(arrow.Bounds.X + arrow.Bounds.Z <= highlight.Bounds.X || arrow.Bounds.X >= highlight.Bounds.X + highlight.Bounds.Z);
        });
        view.ConfirmCommand();
        view.CompleteEquipmentVideo(view.CampaignVideos[^1]);
        var equipment = new Overlay(); view.Render(registry, equipment, 0);
        Assert.Contains("GUI_ICON_ARROWS32", equipment.AdditiveImages);
        Assert.DoesNotContain(equipment.Labels, label => label.Value is "<" or ">");
        Assert.Equal(1, equipment.AdditiveImages.Count(name => name == "GUI_ICON_ARROWS32"));

        view.MoveSelection(1); AssertChevrons(60);
        view.MoveSelection(1); AssertChevrons(85);
        view.MoveSelection(1);
        var start = new Overlay(); view.Render(registry, start, 0);
        Assert.DoesNotContain(start.Labels, label => label.Value is "<" or ">");

        void AssertChevrons(float y)
        {
            var sink = new Overlay(); view.Render(registry, sink, 0);
            Assert.Equal(["<", ">"], sink.Labels.Where(label => label.Value is "<" or ">").Select(label => label.Value));
            Assert.All(sink.Labels.Where(label => label.Value is "<" or ">"), label => Assert.Equal(y, label.Position.Y));
            Assert.DoesNotContain(sink.Images, image => image.Name is "*VIDEO_Gui_CharBird_LA" or "*VIDEO_Gui_CharBird_RA");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EquipmentTextAndSelectionPulseWithOriginalIndependentPhases(bool equipment)
    {
        var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
        registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "equipcharacter"); registry.Set(0, "CAMPAIGNPHASE", 8);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equipcharacter { *CLASSNAME P3EquipCharacter }"), new TextLocalization([]));
        view.Synchronize(registry, 0); view.CompleteEquipmentVideo(Assert.Single(view.CampaignVideos));
        if (equipment) { view.ConfirmCommand(); view.CompleteEquipmentVideo(view.CampaignVideos[^1]); }
        var first = new Overlay(); view.Render(registry, first, 0);
        var expected = ((uint)((Math.Sin(0.002f + 30.0) + 1) * 128 * 0.14285715 + 105) << 24) | 0xB4C8FA;
        Assert.Equal(expected, first.Labels[0].Color);
        Assert.Equal(0x15FFFFFFu, Assert.Single(first.Rectangles, rectangle => rectangle.Bounds.Y is 264 or 273).Color);
        var bright = new Overlay(); view.Render(registry, bright, MathF.PI / 8);
        Assert.Equal(0x1BFFFFFFu, Assert.Single(bright.Rectangles, rectangle => rectangle.Bounds.Y is 264 or 273).Color);
        var dim = new Overlay(); view.Render(registry, dim, 3 * MathF.PI / 8);
        Assert.Equal(0x0FFFFFFFu, Assert.Single(dim.Rectangles, rectangle => rectangle.Bounds.Y is 264 or 273).Color);
        Assert.All(bright.Images.Where(image => image.Name is "*VIDEO_Gui_CharBird_LA" or "*VIDEO_Gui_CharBird_RA"), arrow => Assert.Equal(0xFF7F7F7Fu, arrow.Color));
        Overlay later = first;
        for (var frame = 0; frame < 100; frame++) { later = new Overlay(); view.Render(registry, later, 0); }
        Assert.NotEqual(first.Labels[0].Color, later.Labels[0].Color);
        Assert.All(later.Labels, label => Assert.InRange(label.Color >> 24, 105u, 141u));
    }

    [Fact]
    public void LoadingCopiesOriginalProgressAndGuardsSourceAndInstallWrites()
    {
        var directory = Path.Combine(Path.GetTempPath(), "campaign-launch-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(directory, "registry"));
            // Реестр данных без XOR; fixture достаточно для проверки загрузки и пути назначения.
            File.WriteAllText(Path.Combine(directory, "registry", "Campaign.xrg"), "*campaigns { *light {} } *challenges {} *newgame_light { *CAMPAIGN light {} *CHARACTERS {} }");
            var original = Path.Combine(directory, "original");
            CampaignSave.Save(original, CampaignTests.Definition().NewGame("light", 2));
            var bytes = File.ReadAllBytes(original);
            var files = new ResourceManager(directory,
                TemplateLibrary.FromNodes(RegistryText.Parse("*Player_paladin {} *Player_archer {}").Children),
                TemplateLibrary.FromNodes(RegistryText.Parse("*shield { *ITEMTYPE 0x101 } *sword { *ITEMTYPE 0 }").Children));
            var options = DesktopOptions.Parse(["--game", directory, "--load-campaign", original]);
            var progress = options.OpenCampaign(files)!;
            Assert.Equal(2, progress.Difficulty); Assert.Equal(bytes, File.ReadAllBytes(original));
            Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), options.SaveCampaign!);
            Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(["--game", directory, "--campaign", "Light", "--save-campaign", original]).OpenCampaign(files));
            Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(["--load-campaign", original, "--save-campaign", original]).OpenCampaign(files));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData("GUI_BriefingL_01", 400)]
    [InlineData("GUI_BriefingD_01", 406)]
    public void BriefingCentersBookExtendsBothEdgesAndUsesPaintedButton(string texture, int buttonY)
    {
        var definition = new CampaignDefinition(RegistryText.Parse($$"""
            *campaigns { *light { *briefingtexture {{texture}} } }
            *challenges { *one {} }
            *newgame_light { *campaign light { *one } *characters {} }
            """));
        var registry = new ClientRegistry(); registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "briefing"); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW briefing { *CLASSNAME P3Menu }"),
            new TextLocalization(new Dictionary<string, string> { ["MENU_CONTINUE"] = "Продолжить", ["STD_LOADING"] = "Загрузка", ["MENU_GOLD"] = "Золото:" }));
        foreach (var phase in new[] { 12, 9 })
        {
            registry.Set(0, "CAMPAIGNPHASE", phase); view.Synchronize(registry, 0);
            var overlay = new Overlay(); view.Render(registry, overlay, 0);
            var book = overlay.Images.Where(image => image.Name == texture).ToArray();
            Assert.DoesNotContain(overlay.Texts, value => value.StartsWith("Золото:", StringComparison.Ordinal));
            Assert.Equal(3, book.Length);
            Assert.Equal(new Vector4(0, 0, 64, 480), book[0].Bounds);
            Assert.Equal(new Vector4(0, 0, 1, 480), book[0].Source);
            Assert.Equal(new Vector4(64, 0, 512, 480), book[1].Bounds);
            Assert.Equal(new Vector4(0, 0, 512, 480), book[1].Source);
            Assert.Equal(new Vector4(576, 0, 64, 480), book[2].Bounds);
            Assert.Equal(new Vector4(511, 0, 1, 480), book[2].Source);
            var label = Assert.Single(overlay.Labels, l => l.Value == (phase == 12 ? "Загрузка" : "Продолжить"));
            Assert.Equal(new Vector2(320, buttonY + 7), label.Position);
            Assert.Equal(108, label.Width); Assert.True(label.Centered);
            view.Pointer(new Vector2(320, 370), true); Assert.Null(view.Pointer(new Vector2(320, 370), false));
            view.Pointer(new Vector2(320, buttonY + 14), true);
            Assert.Equal(phase == 9 ? "gui_next 9" : null, view.Pointer(new Vector2(320, buttonY + 14), false));
        }
        var paused = new Overlay(); view.RenderInGameBriefing(paused);
        Assert.Equal(new Vector4(64, 0, 512, 480), paused.Images[1].Bounds);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void MapArrowsSwitchLocationsOrLocalMissionsAndEnterStartsSelection(int client)
    {
        var (view, registry, _) = MapForInput(); view.Synchronize(registry, client);
        view.MoveSelection(1); view.HorizontalCommand(1); view.MoveFocus(1);
        Assert.Equal("one", view.SelectedChallenge);
        view.CompleteMapVideo(view.MapVideo!.Value);
        var initial = new Overlay(); view.Render(registry, initial, 0);
        Assert.Contains("CHALLENGE_ONE", initial.Texts); Assert.Contains("CHALLENGE_TWO", initial.Texts);
        view.MoveSelection(1); Assert.Equal("two", view.SelectedChallenge);
        Assert.Equal(client == 0 ? "challenge two" : null, view.ConfirmCommand());
        view.MoveSelection(1); Assert.Equal("one", view.SelectedChallenge);
        view.MoveSelection(-1); Assert.Equal("two", view.SelectedChallenge);
        view.HorizontalCommand(1); Assert.Equal("three", view.SelectedChallenge);
        view.MoveSelection(-1); Assert.Equal("one", view.SelectedChallenge);
        view.HorizontalCommand(-1); Assert.Equal("three", view.SelectedChallenge);
        view.MoveSelection(1); Assert.Equal("one", view.SelectedChallenge);
        view.MoveFocus(1); Assert.Equal("two", view.SelectedChallenge);
        view.Hover(new Vector2(0, 0)); Assert.Equal("two", view.SelectedChallenge);
        Assert.Equal(client == 0 ? "challenge two" : null, view.ConfirmCommand());
    }

    [Fact]
    public void MapPointsFollowUnlockOrderAcrossReplicatedUpdatesAndSkipHiddenMissions()
    {
        var definition = new CampaignDefinition(RegistryText.Parse("""
            *campaigns { *light {} }
            *locations { *a { *position 100,100 } *b { *position 300,100 } *c { *position 500,100 } }
            *challenges { *a1 { *location a } *c1 { *location c } *a2 { *location a } *b1 { *location b } *hidden { *location c *hidefrommap 1 } }
            *newgame_light { *campaign light { *b1 "" *a1 "" *a2 "" *hidden "" } *characters {} }
            """));
        var state = definition.NewGame("light", 1); var registry = new ClientRegistry();
        registry.Channel(2).Add(state); registry.Touch(2);
        registry.Set(0, "WINDOW", "selectchallenge"); registry.Set(0, "CAMPAIGNPHASE", 5); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW selectchallenge { *CLASSNAME P3SelectChallenge }"), new TextLocalization([]));
        view.Synchronize(registry, 0); view.CompleteMapVideo(view.MapVideo!.Value);
        Assert.Equal("b1", view.SelectedChallenge);
        view.HorizontalCommand(1); Assert.Equal("a1", view.SelectedChallenge);
        view.MoveSelection(1); Assert.Equal("a2", view.SelectedChallenge);
        state.Find("CAMPAIGN")!.SetValue("c1", ""); registry.Touch(2); view.Synchronize(registry, 0);
        Assert.Equal("a2", view.SelectedChallenge);
        view.HorizontalCommand(1); Assert.Equal("c1", view.SelectedChallenge);
        view.HorizontalCommand(1); Assert.Equal("b1", view.SelectedChallenge);
        view.HorizontalCommand(-1); Assert.Equal("c1", view.SelectedChallenge);
        Assert.False(view.SelectMapChallenge("hidden")); Assert.False(view.SelectMapChallenge("missing"));
        Assert.Equal(5, state.Find("CAMPAIGN")!.Children.Count);
    }

    [Fact]
    public void MapHoverSelectsMissionAndKeepsItAcrossEmptySpaceAndMarkerHover()
    {
        var (view, registry, _) = MapForInput(); view.CompleteMapVideo(view.MapVideo!.Value);
        view.Hover(new Vector2(109, 231)); Assert.Equal("two", view.SelectedChallenge);
        view.Hover(new Vector2(400, 200)); view.Hover(new Vector2(0, 0));
        Assert.Equal("two", view.SelectedChallenge); Assert.Equal("challenge two", view.ConfirmCommand());
        view.Hover(new Vector2(500, 200)); Assert.Equal("three", view.SelectedChallenge);
        var forest = new Overlay(); view.Render(registry, forest, 0);
        Assert.Contains("CHALLENGE_THREE", forest.Texts); Assert.DoesNotContain("CHALLENGE_TWO", forest.Texts);
    }

    [Theory]
    [InlineData("GUI_BriefingL_01", 99, 326, 190, 244, 282, 327)]
    [InlineData("GUI_BriefingD_01", 100, 334, 192, 250, 283, 333)]
    public void LoadingLightsCycleOriginalFragmentsOnlyWhileLoading(string texture, int leftX, int leftY, int topX, int topY, int rightX, int rightY)
    {
        var definition = new CampaignDefinition(RegistryText.Parse($$"""
            *campaigns { *light { *briefingtexture {{texture}} } }
            *challenges { *one {} }
            *newgame_light { *campaign light { *one "" } *characters {} }
            """));
        var registry = new ClientRegistry(); registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "briefing"); registry.Set(0, "CAMPAIGNPHASE", 12); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW briefing { *CLASSNAME P3Menu }"), new TextLocalization([]));
        view.Synchronize(registry, 0, worldReady: false);
        var positions = new[] { new Vector2(leftX, leftY), new Vector2(topX, topY), new Vector2(rightX, rightY), new Vector2(leftX, leftY) };
        for (var i = 0; i < positions.Length; i++)
        {
            var overlay = new Overlay(); view.Render(registry, overlay, i * 0.34f);
            var name = Assert.Single(overlay.AdditiveImages);
            Assert.Equal(texture + "_GRAYS" + (i % 3 + 1), name);
            var image = Assert.Single(overlay.Images, image => image.Name == name);
            Assert.Equal(new Vector4(64 + positions[i].X, positions[i].Y, 128, 128), image.Bounds);
            Assert.Equal(new Vector4(0, 0, 128, 128), image.Source); Assert.Equal(0x80FF370Fu, image.Color);
        }
        view.Synchronize(registry, 0, worldReady: true);
        var waiting = new Overlay(); view.Render(registry, waiting, 0.34f); Assert.Single(waiting.AdditiveImages);
        registry.Set(0, "CAMPAIGNPHASE", 9); view.Synchronize(registry, 0, worldReady: false);
        var loading = new Overlay(); view.Render(registry, loading, 0.68f); Assert.Single(loading.AdditiveImages);
        view.Synchronize(registry, 0, worldReady: true);
        var ready = new Overlay(); view.Render(registry, ready, 1.02f); Assert.Empty(ready.AdditiveImages);
        var paused = new Overlay(); view.RenderInGameBriefing(paused); Assert.Empty(paused.AdditiveImages);
    }

    [Fact]
    public void EquipmentClonesOnlyOnChannelChange()
    {
        // ReviewV2 №174: клон EQUIPMENT — только когда канал 3 прислал новые данные.
        var definition = CampaignTests.Definition();
        var registry = new ClientRegistry();
        var equipment = RegistryText.Parse("*EQUIPMENT { *sword { *OWNED 1 *AVAILABLE 1 } }").Find("EQUIPMENT")!;
        registry.Channel(3).Add(equipment); registry.Touch(3);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equip { *CLASSNAME P3Menu }"), new TextLocalization([]));
        view.Synchronize(registry, 0);
        var first = Assert.Single(view.Equipment);
        Assert.Equal("1", first.GetValue("OWNED"));
        view.Synchronize(registry, 0);
        Assert.Same(first, Assert.Single(view.Equipment));
        equipment.Find("sword")!.SetValue("OWNED", "0"); registry.Touch(3);
        view.Synchronize(registry, 0);
        var updated = Assert.Single(view.Equipment);
        Assert.NotSame(first, updated);
        Assert.Equal("0", updated.GetValue("OWNED"));
    }

    [Fact]
    public void SteadySynchronizeAllocatesNothing()
    {
        // ReviewV2 №174: повторная синхронизация без изменений — ни одного байта.
        // Ловушка: общее замыкание лямбд Roslyn поднимал на вход метода (32 байт/вызов) —
        // поиск окна теперь ручным циклом без замыканий.
        var definition = CampaignTests.Definition();
        var registry = new ClientRegistry();
        var equipment = RegistryText.Parse("*EQUIPMENT { *sword { *OWNED 1 *AVAILABLE 1 } }").Find("EQUIPMENT")!;
        registry.Channel(3).Add(equipment); registry.Touch(3);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equip { *CLASSNAME P3Menu }"), new TextLocalization([]));
        var (silent, report) = FrameAllocationTests.Measure(() => view.Synchronize(registry, 0), warmup: 200);
        Assert.True(silent, report);
    }

    private sealed class Overlay : IOverlaySink
    {
        public float HudScale => 1;
        public List<string> Surfaces { get; } = [];
        public List<string> AdditiveImages { get; } = [];
        public List<string> Texts { get; } = [];
        public List<Vector4?> Clips { get; } = [];
        public List<(string Name, Vector4 Bounds, uint Color)> Icons { get; } = [];
        public List<(string Name, Vector4 Bounds, uint Color, Vector4? Source)> Images { get; } = [];
        public List<(string Name, Vector4 Bounds)> Models { get; } = [];
        public List<(string Name, string Animation, int Sequence, float Time)> Animations { get; } = [];
        public List<(Vector4 Bounds, uint Color)> Rectangles { get; } = [];
        public List<(string Value, Vector2 Position, float Size, uint Color, float Width, bool Centered)> Labels { get; } = [];
        public List<string> Calls { get; } = [];
        public void Clip(Vector4? rectangle) => Clips.Add(rectangle);
        public void Rectangle(Vector4 rectangle, uint color) { Calls.Add("rectangle"); Rectangles.Add((rectangle, color)); }
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { Surfaces.Add(name); Icons.Add((name, rectangle, color)); }
        public void Image(string name, Vector4 rectangle, uint color, Vector4? source = null)
        { Calls.Add("image"); Surfaces.Add(name); Images.Add((name, rectangle, color, source)); }
        public void AdditiveImage(string name, Vector4 rectangle, uint color, Vector4? source = null)
        { AdditiveImages.Add(name); Image(name, rectangle, color, source); }
        public void Model(string name, Vector4 rectangle, float time) => Models.Add((name, rectangle));
        public void Model(string name, Vector4 rectangle, float time, string animation, int sequence, float animationTime, string itemType = "")
        { Model(name, rectangle, time); Animations.Add((name, animation, sequence, animationTime)); }
        public int TextLines(string font, string text, float size, float width = 600) => text.Split('\n').Length;
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true)
        { Texts.Add(text); Labels.Add((text, position, size, color, width, centered)); }
    }
}
