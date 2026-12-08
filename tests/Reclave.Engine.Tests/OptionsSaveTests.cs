using System.Numerics;
using Reclave.Engine;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class OptionsSaveTests
{
    [Fact]
    public void RootExitShowsInfoThenRequestsSaveOnceStrictlyAfterOneSecond()
    {
        var window = OptionsWindowTests.Window(new PlayerPreferences()); var animation = window.OptionsAnimation!;
        var intro = animation.Background; window.Update(10); window.Back();
        Assert.True(window.SavingOptions); Assert.Equal("INFOSCREEN", window.ActiveWindow);
        Assert.True(animation.Ready); Assert.False(animation.Exiting); Assert.Equal(intro, animation.Background);
        Assert.Null(window.Update(11)); Assert.Equal(new FrontendAction("saveoptions"), window.Update(11.0001));
        Assert.Null(window.Update(50)); Assert.True(window.SavingOptions); Assert.False(animation.Exiting);
        window.CompleteOptionsSave(true); Assert.False(window.InfoScreenOpen); Assert.True(animation.Exiting);
        Assert.Equal("OPTIONS", window.Name); Assert.Equal("*VIDEO_GUI_Options_01B", animation.Background.Surface);
        window.CompleteMenuVideo(intro,51); Assert.Equal("OPTIONS", window.Name);
        window.CompleteMenuVideo(animation.Background,52); Assert.Equal("MENU", window.Name);
    }

    [Fact]
    public void SavingBlocksControlsAndCannotBeDismissedBeforeTheHostAcknowledges()
    {
        var preferences = new PlayerPreferences(); var window = OptionsWindowTests.Window(preferences);
        window.Select("OPTION_GROUP_4"); window.Back(); window.Update(2); window.Back();
        Assert.True(window.SavingOptions); Assert.Null(window.Confirm()); Assert.Null(window.Cancel()); window.Back();
        window.MoveFocus(1); window.Hover(new Vector2(80,90));
        Assert.Null(window.Pointer(new Vector2(80,90),true)); Assert.Null(window.Select("OPTION_GROUP_0"));
        Assert.Null(window.AdjustOption(1)); Assert.Equal(4, window.OptionsGroup); Assert.True(window.SavingOptions);
        window.CompleteOptionsSave(true); Assert.True(window.SavingOptions); Assert.True(window.AnimationReady);
        Assert.Equal(new FrontendAction("saveoptions"),window.Update(4));
        window.CompleteOptionsSave(true); Assert.False(window.SavingOptions);
    }

    [Fact]
    public void FailedSaveLeavesOptionsReadyAndAllowsASecondAttempt()
    {
        var window = OptionsWindowTests.Window(new PlayerPreferences()); var animation = window.OptionsAnimation!;
        window.Update(2); window.Back(); Assert.Equal(new FrontendAction("saveoptions"),window.Update(4));
        window.CompleteOptionsSave(false); window.Error = "Ошибка записи";
        Assert.Equal("OPTIONS",window.Name); Assert.True(animation.Ready); Assert.False(animation.Exiting);
        Assert.False(window.InfoScreenOpen); window.Back(); Assert.Equal("",window.Error);
        Assert.Null(window.Update(5)); Assert.Equal(new FrontendAction("saveoptions"),window.Update(6));
        window.CompleteOptionsSave(true); Assert.True(animation.Exiting);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ClosingOrReplacingWindowDiscardsPendingSaveAndLateAcknowledgement(bool replace)
    {
        var window = OptionsWindowTests.Window(new PlayerPreferences()); window.Back(); window.Update(2);
        if (replace) { window.Open("OPTIONS"); } else { window.Close(); }
        window.CompleteOptionsSave(true); Assert.False(window.SavingOptions); Assert.Null(window.Update(10));
        Assert.Equal(replace ? "OPTIONS" : "",window.Name);
        if (replace) { Assert.False(window.AnimationReady); }
    }

    [Fact]
    public void LeavingValuesAndPendingVideoApplyDoNotStartSaving()
    {
        var window = OptionsWindowTests.Window(new PlayerPreferences()); window.Select("OPTION_GROUP_1"); window.Select("OPTION_13"); window.AdjustOption(-1);
        window.Back(); Assert.False(window.SavingOptions); window.Back(); Assert.False(window.SavingOptions);
        Assert.Equal(new FrontendAction("applyvideomode"),window.Update(3));
        window.BeginVideoModeConfirmation(3); window.Cancel();
        window.Back(); Assert.True(window.SavingOptions);
    }

    [Fact]
    public void InGameExitReturnsToItsGameMenuAfterSaveAndOutro()
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW GAMEMENU_CAMPAIGN { *CLASSNAME P3Menu }
            *WINDOW OPTIONS { *CLASSNAME P3MenuOptions }
            """),new TextLocalization([]));
        window.OpenPause(true, 2, worldReady: true); window.Open("OPTIONS");
        window.CompleteMenuVideo(window.OptionsAnimation!.Background,2); window.Update(2); window.Back();
        Assert.Equal(new FrontendAction("saveoptions"),window.Update(4)); window.CompleteOptionsSave(true);
        window.CompleteMenuVideo(window.OptionsAnimation.Background,5);
        Assert.Equal("GAMEMENU_CAMPAIGN",window.Name); Assert.False(window.MenuMusic);
    }
}
