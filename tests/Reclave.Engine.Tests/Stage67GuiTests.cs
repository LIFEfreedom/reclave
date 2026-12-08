using System.Numerics;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Xunit;
using Reclave.Desktop;

namespace Reclave.Engine.Tests;

public sealed class Stage67GuiTests
{
    private static FrontendWindow Window() => new(RegistryText.Parse("""
        *WINDOW MENU { *CLASSNAME P3Menu }
        *WINDOW GAMEMENU_CAMPAIGN { *CLASSNAME P3GameMenu *RGN 0,0,640,480
            *WINDOW { *CLASSNAME P3Button *RGN 10,10,100,20 *P3COMMAND 1 *SCRIPT_PRESSED "endchallenge 4" }
            *WINDOW { *CLASSNAME P3Button *RGN 10,40,100,20 *P3COMMAND 2 *SCRIPT_PRESSED "quit" }
            *WINDOW { *CLASSNAME P3Button *RGN 10,70,100,20 *P3COMMAND 3 }
        }
        *WINDOW LOADGAME { *CLASSNAME P3Loadgame *RGN 0,0,640,480 }
        *WINDOW ingame_briefing { *CLASSNAME P3Menu *RGN 0,0,640,480 }
        *WINDOW DIALOG { *CLASSNAME MemCardDialog *RGN 0,0,640,480
            *WINDOW { *CLASSNAME DialogButton *ID Yes *RGN 245,240,50,22 *TEXT Yes }
            *WINDOW { *CLASSNAME DialogButton *ID No *RGN 370,240,50,22 *TEXT No }
        }
        """), new TextLocalization([]));

    [Theory]
    [InlineData(20, "endchallenge", "2")]
    [InlineData(50, "endchallenge", "4")]
    [InlineData(80, "quitcampaign", "")]
    public void PauseCommandsRequireModalConfirmationAndIgnoreResourceScript(int y, string command, string argument)
    {
        var window = Window(); window.OpenPause(true, 2, worldReady: true); window.Update(1);
        Assert.Null(window.Pointer(new Vector2(20, y), true));
        Assert.Null(window.Pointer(new Vector2(20, y), false));
        Assert.True(window.DialogOpen); Assert.Equal("No", window.DialogFocus);
        Assert.Null(window.Select("Yes")); Assert.True(window.DialogOpen);
        window.Update(1.25); window.Cancel(); Assert.False(window.DialogOpen);
        Assert.Equal("GAMEMENU_CAMPAIGN", window.Name);
        window.Pointer(new Vector2(20, y), true); window.Pointer(new Vector2(20, y), false);
        window.Update(1.5);
        window.Navigate(1, horizontal: false); Assert.Equal("No", window.DialogFocus);
        window.Navigate(-1, horizontal: true); Assert.Equal("Yes", window.DialogFocus);
        Assert.Equal(new FrontendAction(command, argument), window.Confirm());
        Assert.False(window.DialogOpen);
        Assert.Null(window.Pointer(new Vector2(20, y), false));
    }

    [Fact]
    public void DeleteConfirmationKeepsChosenNameAndCancelLeavesTheListOpen()
    {
        var window = Window(); window.SetSaves([new("Game", "local-slot", "Light", 1, 0)]);
        window.OpenPause(true, 2, worldReady: true); window.Open("LOADGAME"); window.Update(1);
        window.CompleteMenuVideo(window.LoadAnimation!.Background, 1);
        window.Navigate(-1, horizontal: true); Assert.True(window.LoadDeleteFocused);
        Assert.Null(window.Confirm()); Assert.True(window.DialogOpen); Assert.Equal("No", window.DialogFocus);
        window.SetSaves([new("Other", "other-slot", "Dark", 2, 10)]);
        window.Update(1.25);
        window.Navigate(-1, horizontal: true);
        Assert.Equal(new FrontendAction("delete", "Game"), window.Confirm());
        Assert.False(window.LoadAnimation.Exiting);
        window.RequestDelete(); window.Update(1.5); window.Cancel();
        Assert.Equal("LOADGAME", window.Name); Assert.False(window.DialogOpen); Assert.True(window.LoadAnimation.Ready);
        window.Back(); Assert.Equal("GAMEMENU_CAMPAIGN", window.Name);
    }

    [Fact]
    public void BriefingRemainsModalAndReturnsToPauseWithKeyboardOrMouse()
    {
        var window = Window(); window.OpenPause(true, 2, worldReady: true); window.Open("ingame_briefing");
        Assert.True(window.CapturesInput); Assert.Equal("INGAME_BRIEFING", window.Name);
        Assert.Null(window.Confirm()); Assert.Equal("GAMEMENU_CAMPAIGN", window.Name);
        window.Open("ingame_briefing"); window.Pointer(new Vector2(300, 445), true);
        Assert.Null(window.Pointer(new Vector2(300, 445), false)); Assert.Equal("GAMEMENU_CAMPAIGN", window.Name);
        window.Open("ingame_briefing"); window.Cancel(); Assert.Equal("GAMEMENU_CAMPAIGN", window.Name);
    }

    [Fact]
    public void DiagnosticPauseWaitsForMissionAndDoesNotClaimPhysicalInput()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "GAME pause 8"); var route = new FrontendGuiRoute(path); var window = Window();
            Assert.Null(route.Update(window, 1, 5)); Assert.False(route.Complete);
            window.Open("MENU"); Assert.Null(route.Update(window, 2, 8)); Assert.False(route.Complete);
            window.Close(); Assert.Equal(new FrontendAction("pausemenu"), route.Update(window, 3, 8)); Assert.True(route.Complete);

            File.WriteAllText(path, "GAME pause"); route = new FrontendGuiRoute(path);
            Assert.Null(route.Update(window, 4, 8)); Assert.False(route.Complete);
            Assert.Equal(new FrontendAction("pausemenu"), route.Update(window, 5, 2)); Assert.True(route.Complete);

            File.WriteAllText(path, "GAME pause 3");
            Assert.Throws<ArgumentException>(() => new FrontendGuiRoute(path));
        }
        finally { File.Delete(path); }
    }
}
