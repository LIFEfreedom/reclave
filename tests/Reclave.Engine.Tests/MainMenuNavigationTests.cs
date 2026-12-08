using System.Numerics;
using Reclave.Engine;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class MainMenuNavigationTests
{
    private static FrontendWindow Window(bool ready = true)
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3MainMenu
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID NewGame *RGN 258,152,128,128 *ICON_SURFACE "*VIDEO_Gui_Main_A-01" }
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID Options *RGN 165,316,128,128 *ICON_SURFACE "*VIDEO_Gui_Main_A-02" }
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID Exit *RGN 351,316,128,128 *ICON_SURFACE "*VIDEO_Gui_Main_A-03" }
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID LoadGame *RGN 500,39,128,128 *ICON_SURFACE "*VIDEO_Gui_Main_A-04" }
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID Continue *RGN 16,40,128,128 *ICON_SURFACE "*VIDEO_Gui_Main_A-05" }
            }
            """), new TextLocalization([]));
        window.Open("MENU");
        if (ready) { window.CompleteMenuVideo(window.MenuAnimation!.Background, 1); }
        return window;
    }

    private static string Surface(string id) => "*VIDEO_Gui_Main_A-" + (id switch
    { "NewGame" => "01", "Options" => "02", "Exit" => "03", "LoadGame" => "04", "Continue" => "05", _ => throw new ArgumentException(id) });

    private static void Hover(FrontendWindow window, string id) => window.Hover(id switch
    {
        "Continue" => new Vector2(80, 100), "NewGame" => new Vector2(320, 210), "LoadGame" => new Vector2(560, 100),
        "Options" => new Vector2(230, 370), "Exit" => new Vector2(415, 370), _ => throw new ArgumentException(id),
    });

    private static void Focused(FrontendWindow window, string id) => Assert.Equal(Surface(id),
        Assert.Single(window.MenuVideos, video => video.Surface.StartsWith("*VIDEO_Gui_Main_A-", StringComparison.Ordinal)
            && char.IsAsciiDigit(video.Surface[^1])).Surface);

    [Theory]
    [InlineData("Continue", "Options")] [InlineData("NewGame", "Options")] [InlineData("LoadGame", "Exit")]
    [InlineData("Options", "NewGame")] [InlineData("Exit", "NewGame")]
    public void BothVerticalDirectionsSwitchRowsByTheRequestedMapping(string from, string to)
    {
        foreach (var direction in new[] { -1, 1 })
        {
            var window = Window(); Hover(window, from);
            Assert.Null(window.Navigate(direction, horizontal: false)); Focused(window, to);
        }
    }

    [Theory]
    [InlineData("Continue", -1, "Continue")] [InlineData("Continue", 1, "NewGame")]
    [InlineData("NewGame", -1, "Continue")] [InlineData("NewGame", 1, "LoadGame")]
    [InlineData("LoadGame", -1, "NewGame")] [InlineData("LoadGame", 1, "LoadGame")]
    [InlineData("Options", -1, "Options")] [InlineData("Options", 1, "Exit")]
    [InlineData("Exit", -1, "Options")] [InlineData("Exit", 1, "Exit")]
    public void HorizontalDirectionsStayWithinTheCurrentRowAndStopAtItsEdges(string from, int direction, string to)
    {
        var window = Window(); Hover(window, from);
        Assert.Null(window.Navigate(direction, horizontal: true)); Focused(window, to);
    }

    [Theory]
    [InlineData("Continue")] [InlineData("NewGame")] [InlineData("LoadGame")] [InlineData("Options")] [InlineData("Exit")]
    public void EmptySpaceHoverAndClickKeepTheLastFocusedIconAndItsGlow(string id)
    {
        var window = Window(); Hover(window, id); Focused(window, id);
        window.CompleteMenuVideo(window.MenuVideos.Single(video => video.Surface == Surface(id)), 2);
        var videos = window.MenuVideos.ToArray();
        foreach (var point in new[] { Vector2.Zero, new Vector2(320, 450), new Vector2(-1, -1), new Vector2(640, 480) })
        {
            window.Hover(point); Assert.Null(window.Pointer(point, true)); Assert.Null(window.Pointer(point, false));
            Assert.Equal(videos, window.MenuVideos);
        }
    }

    [Fact]
    public void ArrowsWaitForIntroAndZeroDirectionKeepsFocus()
    {
        var window = Window(ready: false);
        foreach (var horizontal in new[] { false, true })
        { window.Navigate(-1, horizontal); window.Navigate(1, horizontal); }
        Assert.Single(window.MenuVideos);
        window.CompleteMenuVideo(window.MenuAnimation!.Background, 1); Focused(window, "NewGame");
        window.Navigate(0, false); window.Navigate(0, true); Focused(window, "NewGame");
    }

    [Fact]
    public void TabAlwaysLeavesAnIconFocusedAndEmptyHoverDoesNotClearIt()
    {
        var window = Window();
        for (var i = 0; i < 10; i++)
        {
            window.MoveFocus(i < 5 ? 1 : -1);
            var videos = window.MenuVideos.ToArray(); window.Hover(Vector2.Zero);
            Assert.Equal(videos, window.MenuVideos);
            Assert.Contains(videos, video => video.Surface.StartsWith("*VIDEO_Gui_Main_A-", StringComparison.Ordinal)
                && char.IsAsciiDigit(video.Surface[^1]));
        }
    }

    [Fact]
    public void MenuWithoutItsDefaultButtonFallsBackToAnAvailableButton()
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3MainMenu
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID Exit *RGN 351,316,128,128 *ICON_SURFACE "*VIDEO_Gui_Main_A-03" }
            }
            """), new TextLocalization([]));
        window.Open("MENU"); window.CompleteMenuVideo(window.MenuAnimation!.Background, 1); Focused(window, "Exit");
    }
}
