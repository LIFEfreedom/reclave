using Reclave.Desktop;
using Reclave.Engine;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Reclave.Game;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class CampaignGuiRouteTests
{
    [Fact]
    public void NaturalStorybookRouteCanWaitPastThreeMinutesAndStillHasABoundedDeadline()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["6 wait", "5 wait"]);
            var route = new CampaignGuiRoute(path); var definition = CampaignTests.Definition();
            var registry = new ClientRegistry(); registry.Set(0, "CAMPAIGNPHASE", 6);
            var view = new CampaignWindow(definition, RegistryText.Parse(""), new TextLocalization([]));
            view.Synchronize(registry, 0);
            Assert.Null(route.Update(view, 0)); Assert.Null(route.Update(view, 2));
            Assert.Null(route.Update(view, 225)); Assert.False(route.Complete);
            Assert.Throws<InvalidDataException>(() => route.Update(view, 661));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void CaptureLabelIsConsumedOnceAndLongReplayRouteIsAccepted()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["5 capture win-1", .. Enumerable.Repeat("5 wait", 40)]);
            var route = new CampaignGuiRoute(path); var registry = new ClientRegistry();
            registry.Channel(2).Add(CampaignTests.Definition().NewGame("light", 1)); registry.Touch(2);
            registry.Set(0, "CAMPAIGNPHASE", 5);
            var view = new CampaignWindow(CampaignTests.Definition(), RegistryText.Parse(""), new TextLocalization([]));
            view.Synchronize(registry, 0); Assert.Null(route.Update(view, 0));
            Assert.Equal("win-1", route.TakeCapture()); Assert.Null(route.TakeCapture());
            File.WriteAllLines(path, ["5 capture ../outside"]);
            Assert.Throws<InvalidDataException>(() => new CampaignGuiRoute(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void GameplayRouteWaitsForVisibleUnexpiredCheckpointHudAndDoesNotInjectControls()
    {
        var lines = RegistryText.Parse("*dialogue { *1 { *TEXT \"spent §p0\" *SUBTITLEDURATION 3.5 } }").Find("dialogue")!;
        using var game = GamePlay.With([], files => files.AddDialogue("checkpoint", Reclave.Formats.Sounds.Dialogue.Merge("checkpoint", ["checkpoint"], [lines]))); game.Frame(4);
        var actor = Assert.IsType<Reclave.Game.Server.CharacterObject>(game.Server[game.Client.PlayerObject]);
        var dialogue = game.Server.Resources.GetOrAdd("DLG:checkpoint");
        using var route = new CampaignPlayRoute(["2", "await-hud", "1"]);
        var input = new Reclave.Engine.Client.ControlInput(game.Client.Controls);
        Assert.False(route.Update(game.Client, input, 1, 2, 0));
        game.Server.Send(actor.Index, new ObjectMessage(GameMessages.HudText, dialogue, 1, Data: 10));
        actor.Core.Flags |= Reclave.Game.Characters.CharacterFlags.CutsceneCamera; game.Frame();
        Assert.True(route.Update(game.Client, input, 2, 2, 0));
        actor.Core.Flags &= ~Reclave.Game.Characters.CharacterFlags.CutsceneCamera; game.Frame();
        Assert.True(route.Update(game.Client, input, 3, 2, 0));
        var control = Assert.IsType<Reclave.Game.Server.GameObject>(game.Server[Reclave.Engine.Server.ServerWorld.GameObjectIndex]);
        control.State.FadeFrom = control.State.FadeTo = 0xFF000000; game.Frame();
        Assert.False(route.Update(game.Client, input, 3.1, 2, 0));
        control.State.FadeFrom = control.State.FadeTo = 0; game.Frame();
        Assert.True(route.Update(game.Client, input, 3.2, 2, 0));
        for (var tick = 0; tick < 70; tick++) { game.Frame(); }
        Assert.False(route.Update(game.Client, input, 4, 2, 0));
        Assert.Equal(System.Numerics.Vector3.Zero, input.Move); Assert.Equal(ControlButtons.None, input.Buttons);
    }

    [Fact]
    public void GameplayRouteReadsActualCharacterReplicaAndWaitsForReplicatedModel()
    {
        using var game = GamePlay.In([], objects: [TestWorld.Node("target", ("CLASSNAME", "Static"), ("TARGETNAME", "target"), ("BSPMODELINDEX", "0"))]);
        game.Frame(4);
        var target = game.Server.FindAll("target").Single();
        Assert.True(game.Client[target.Index]!.Core.Model0 > 0);
        Assert.Equal(System.Runtime.CompilerServices.Unsafe.SizeOf<Reclave.Game.Characters.CharacterState>(), game.Client[game.Client.PlayerObject]!.State.Length);
        using var route = new CampaignPlayRoute(["2", "await-model", target.Index.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        var input = new Reclave.Engine.Client.ControlInput(game.Client.Controls);
        Assert.True(route.Update(game.Client, input, 1, 2, 0));
        Assert.Equal(System.Numerics.Vector3.Zero, input.Move); Assert.Equal(ControlButtons.None, input.Buttons);
    }
    [Fact]
    public void ConsecutiveCutscenesEachWaitBeforeSendingTheirOwnConfirm()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["6 enter", "6 enter"]);
            var route = new CampaignGuiRoute(path); var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
            registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
            registry.Set(0, "CAMPAIGNPHASE", 6); registry.Set(0, "WINDOW", "cutscene"); registry.Set(0, "CAMPAIGNHOST", 0);
            registry.Set(0, "CAMPAIGNSCENE", 1);
            var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW cutscene { *CLASSNAME P3Menu }"), new TextLocalization([]));
            view.Synchronize(registry, 0);
            Assert.Null(route.Update(view, 0)); Assert.Equal("cutscene_next 1", route.Update(view, 1.25));
            registry.Set(0, "CAMPAIGNSCENE", 2); view.Synchronize(registry, 0);
            Assert.Null(route.Update(view, 2)); Assert.Null(route.Update(view, 3.24)); Assert.False(route.Complete);
            Assert.Equal("cutscene_next 2", route.Update(view, 3.25)); Assert.True(route.Complete);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("5 unknown")]
    [InlineData("8 click NaN 0")]
    [InlineData("1 wait")]
    [InlineData("5 result 1")]
    [InlineData("2 result 4")]
    [InlineData("10 page 0")]
    [InlineData("5 equip")]
    [InlineData("5 back")]
    [InlineData("5 die 0")]
    [InlineData("2 die -1")]
    [InlineData("2 die nope")]
    [InlineData("2 coins -1")]
    [InlineData("2 coins nope")]
    [InlineData("5 checkpoint target")]
    [InlineData("10 wait 0")]
    [InlineData("10 wait NaN")]
    [InlineData("10 wait 31")]
    public void DiagnosticRouteRejectsInvalidActionsBeforePlaying(string action)
    {
        var path = Path.GetTempFileName();
        try { File.WriteAllText(path, action); Assert.Throws<InvalidDataException>(() => new CampaignGuiRoute(path)); }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("1", 1)]
    [InlineData("all", -1)]
    public void DiagnosticDeathIsConsumedOnceInTheMissionPhase(string target, int expected)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "2 die " + target); var route = new CampaignGuiRoute(path);
            var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
            registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
            registry.Set(0, "CAMPAIGNPHASE", 2);
            var view = new CampaignWindow(definition, new RegistryNode("root", ""), new TextLocalization([]));
            view.Synchronize(registry, 0);
            Assert.Null(route.Update(view, 0)); Assert.Equal(expected, route.TakeDeath());
            Assert.Null(route.TakeDeath()); Assert.Null(route.TakeResult()); Assert.True(route.Complete);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    public void DiagnosticCoinsAndOriginalCheckpointAreConsumedOnce(int amount)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["2 coins " + amount, "2 checkpoint 510_CPZX_TRG1"]);
            var route = new CampaignGuiRoute(path); var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
            registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2); registry.Set(0, "CAMPAIGNPHASE", 2);
            var view = new CampaignWindow(definition, new RegistryNode("root", ""), new TextLocalization([])); view.Synchronize(registry, 0);
            Assert.Null(route.Update(view, 0)); Assert.Equal(amount, route.TakeCoins()); Assert.Null(route.TakeCoins());
            Assert.Null(route.Update(view, 1)); Assert.Equal("510_CPZX_TRG1", route.TakeCheckpoint());
            Assert.Null(route.TakeCheckpoint()); Assert.Null(route.TakeDeath()); Assert.True(route.Complete);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(8, "equip_fadecharacter 0")]
    [InlineData(9, null)]
    [InlineData(12, null)]
    public void EquipmentStepAcceptsOriginalNoEquipSkip(int phase, string? command)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "8 equip"); var route = new CampaignGuiRoute(path);
            var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
            registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
            registry.Set(0, "CAMPAIGNPHASE", phase); registry.Set(0, "WINDOW", phase == 8 ? "equipcharacter" : "briefing");
            var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equipcharacter { *CLASSNAME P3EquipCharacter } *WINDOW briefing { *CLASSNAME P3Menu }"), new TextLocalization([]));
            view.Synchronize(registry, 0);
            if (phase == 8)
            {
                Assert.Null(route.Update(view, 0)); Assert.False(route.Complete);
                view.CompleteEquipmentVideo(Assert.Single(view.CampaignVideos));
            }
            Assert.Equal(command, route.Update(view, 1)); Assert.True(route.Complete);
            if (phase == 8) { Assert.Equal(CampaignEquipmentScreen.Outro, view.EquipmentScreen); }
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void EquipmentRouteWaitsForVideosAndAcceptsLocalNavigation()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["8 enter", "8 down", "8 up", "8 enter"]);
            var route = new CampaignGuiRoute(path); var view = EquipmentView();
            Assert.False(view.EquipmentInputReady);
            Assert.Null(route.Update(view, 0)); Assert.False(route.Complete);

            view.CompleteEquipmentVideo(Assert.Single(view.CampaignVideos));
            Assert.Null(route.Update(view, 0.3));
            Assert.Equal(CampaignEquipmentScreen.OpeningEquipment, view.EquipmentScreen);
            Assert.Null(route.Update(view, 0.6)); Assert.False(route.Complete);
            view.CompleteEquipmentVideo(view.CampaignVideos[^1]);
            Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);

            Assert.Null(route.Update(view, 0.9)); Assert.Null(route.Update(view, 1.2));
            Assert.Equal("equip_fadecharacter 0", route.Update(view, 1.5));
            Assert.Equal(CampaignEquipmentScreen.Outro, view.EquipmentScreen);
            Assert.True(route.Complete);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void EquipmentRouteMapsHorizontalAndBackInputToWindowCommands()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["8 right", "8 left", "8 back", "8 back"]);
            var route = new CampaignGuiRoute(path); var view = EquipmentView();
            Assert.Null(route.Update(view, 0));
            view.CompleteEquipmentVideo(Assert.Single(view.CampaignVideos));
            Assert.Equal("cmd nextcharacter", route.Update(view, 0.3));
            Assert.Equal("cmd prevcharacter", route.Update(view, 0.6));

            Assert.Null(view.ConfirmCommand());
            view.CompleteEquipmentVideo(view.CampaignVideos[^1]);
            Assert.Equal(CampaignEquipmentScreen.Equipment, view.EquipmentScreen);
            Assert.Null(route.Update(view, 0.9));
            Assert.Equal(CampaignEquipmentScreen.Character, view.EquipmentScreen);
            Assert.Equal("gui_prev 8", route.Update(view, 1.2));
            Assert.True(route.Complete);
        }
        finally { File.Delete(path); }
    }

    private static CampaignWindow EquipmentView()
    {
        var definition = CampaignEquipmentTests.Definition();
        var progress = new CampaignProgress(definition, definition.NewGame("light", 1));
        Assert.True(progress.Select("mission", "paladin"));
        Assert.True(progress.SelectPlayerCharacter(0, "paladin"));
        var registry = new ClientRegistry(); registry.Channel(2).Add(progress.SaveState()); registry.Touch(2);
        registry.Set(0, "CAMPAIGNPHASE", 8); registry.Set(0, "WINDOW", "equipcharacter"); registry.Set(0, "CAMPAIGNHOST", 0);
        var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW equipcharacter { *CLASSNAME P3EquipCharacter }"), new TextLocalization([]));
        view.Synchronize(registry, 0); return view;
    }

    [Fact]
    public void ResultIsConsumedOnceAndLocalPageConfirmDoesNotRequireServerCommand()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["2 result 1", "10 enter", "10 page 1"]);
            var route = new CampaignGuiRoute(path); var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
            registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
            registry.Set(0, "CAMPAIGNPHASE", 2);
            var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW scoreboard { *CLASSNAME P3ScoreBoard }"), new TextLocalization([]));
            view.Synchronize(registry, 0); Assert.Null(route.Update(view, 0));
            Assert.Equal(1, route.TakeResult()); Assert.Null(route.TakeResult());
            registry.Set(0, "WINDOW", "scoreboard"); registry.Set(0, "CAMPAIGNPHASE", 10);
            registry.Channel(ClientRegistry.Scoreboard).Add(RegistryText.Parse("*SCOREBOARD { *SEQUENCE 1 *PAGE {} *PAGE {} }").Find("SCOREBOARD")!);
            registry.Touch(ClientRegistry.Scoreboard); view.Synchronize(registry, 0);
            Assert.Null(route.Update(view, 1)); Assert.Equal(1, view.ScoreboardPage);
            Assert.Null(route.Update(view, 2)); Assert.Equal(0, view.ScoreboardPage); Assert.True(route.Complete);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void MapRouteSelectsAnotherPointDirectlyThenUsesBothArrowAxes()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["5 select b", "5 right", "5 down", "5 left", "5 up", "5 enter"]);
            var definition = new CampaignDefinition(RegistryText.Parse("""
                *campaigns { *light {} }
                *challenges { *a { *location x } *a2 { *location x } *b { *location y } }
                *newgame_light { *campaign light { *a "" *a2 "" *b "" } *characters {} }
                """));
            var registry = new ClientRegistry(); registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
            registry.Set(0, "WINDOW", "selectchallenge"); registry.Set(0, "CAMPAIGNPHASE", 5); registry.Set(0, "CAMPAIGNHOST", 0);
            var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW selectchallenge { *CLASSNAME P3SelectChallenge }"), new TextLocalization([]));
            view.Synchronize(registry, 0); var route = new CampaignGuiRoute(path);
            Assert.Null(route.Update(view, 0)); Assert.Equal("b", view.SelectedChallenge);
            Assert.Null(route.Update(view, 1)); Assert.Equal("b", view.SelectedChallenge);
            view.CompleteMapVideo(view.MapVideo!.Value);
            Assert.Null(route.Update(view, 2)); Assert.Equal("a", view.SelectedChallenge);
            Assert.Null(route.Update(view, 3)); Assert.Equal("a2", view.SelectedChallenge);
            Assert.Null(route.Update(view, 4)); Assert.Equal("b", view.SelectedChallenge);
            Assert.Null(route.Update(view, 5)); Assert.Equal("a", view.SelectedChallenge);
            Assert.Equal("challenge a", route.Update(view, 6)); Assert.True(route.Complete);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void RouteWaitsForReplicaPhaseThenConfirmsUsingWindowCommand()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(path, ["# клиентский сценарий", "5 select l_m1", "5 enter", "8 wait"]);
            var route = new CampaignGuiRoute(path); var definition = CampaignTests.Definition(); var registry = new ClientRegistry();
            registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
            registry.Set(0, "WINDOW", "selectchallenge"); registry.Set(0, "CAMPAIGNPHASE", 5); registry.Set(0, "CAMPAIGNHOST", 0);
            var view = new CampaignWindow(definition, RegistryText.Parse("*WINDOW selectchallenge { *CLASSNAME P3SelectChallenge } *WINDOW equipcharacter { *CLASSNAME P3EquipCharacter }"), new TextLocalization([]));
            view.Synchronize(registry, 0);
            Assert.Null(route.Update(view, 0)); Assert.Null(route.Update(view, 0.1));
            Assert.Null(route.Update(view, 0.3)); Assert.False(route.Complete);
            view.CompleteMapVideo(view.MapVideo!.Value);
            Assert.Equal("challenge l_m1", route.Update(view, 0.6)); Assert.False(route.Complete);
            Assert.Null(route.Update(view, 1)); Assert.False(route.Complete);
            registry.Set(0, "WINDOW", "equipcharacter"); registry.Set(0, "CAMPAIGNPHASE", 8); view.Synchronize(registry, 0);
            Assert.Null(route.Update(view, 2)); Assert.True(route.Complete);
            Assert.Null(route.Update(view, 1000));
        }
        finally { File.Delete(path); }
    }
}
