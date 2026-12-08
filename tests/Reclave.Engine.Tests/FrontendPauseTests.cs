using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class FrontendPauseTests
{
    private static FrontendWindow Window() => new(RegistryText.Parse("""
        *WINDOW GAMEMENU_CAMPAIGN { *CLASSNAME P3GameMenu
            *WINDOW { *CLASSNAME P3Button *ID Restart *RGN 210,290,220,20 *P3COMMAND 1 *NO_PAINT_BACKGROUND }
            *WINDOW { *CLASSNAME P3Button *ID Map *RGN 210,315,220,20 *P3COMMAND 2 *NO_PAINT_BACKGROUND }
            *WINDOW { *CLASSNAME P3Button *ID Exit *RGN 210,390,220,20 *P3COMMAND 3 *NO_PAINT_BACKGROUND }
        }
        *WINDOW DIALOG { *CLASSNAME MemCardDialog
            *WINDOW { *CLASSNAME DialogButton *ID Yes *RGN 245,240,50,22 *TEXT "§Z20§LMENU_YES" }
            *WINDOW { *CLASSNAME DialogButton *ID No *RGN 370,240,50,22 *TEXT "§Z20§LMENU_NO" }
        }
        """), new TextLocalization(new Dictionary<string, string>
        {
            ["STD_PAUSED"] = "Пауза", ["MENU_YES"] = "Да", ["MENU_NO"] = "Нет",
            ["MENU_EXIT_R_Q"] = "Начать задание с начала?",
            ["MENU_EXIT_E_Q"] = "Выйти из задания?",
            ["MENU_EXIT_Q_Q"] = "Выйти в меню?",
        }));

    [Fact]
    public void PauseUsesOriginalPanelAndTitleOverDimmedWorld()
    {
        var window = Window(); window.OpenPause(true, 2, worldReady: true); var sink = new Overlay(); window.Render(sink, 0);
        var panel = Assert.Single(sink.Images);
        Assert.Equal(("GUI_InGameMenu01", new Vector4(64, 20, 512, 480), 0xFF808080u, (Vector4?)new Vector4(0, 0, 512, 512)), panel);
        var title = Assert.Single(sink.Labels);
        Assert.Equal("Пауза", title.Value); Assert.Equal(new Vector2(320, 200), title.Position);
        Assert.Equal(28, title.Size); Assert.False(title.Outline);
        Assert.Equal([(new Vector4(0, 0, 640, 480), 0xC0000000u)], sink.Rectangles);
    }

    [Theory]
    [InlineData("Restart", "Начать задание с начала?", "endchallenge", "2")]
    [InlineData("Map", "Выйти из задания?", "endchallenge", "4")]
    [InlineData("Exit", "Выйти в меню?", "quitcampaign", "")]
    public void PauseConfirmationUsesLocalizedQuestionAndDarkBand(string button, string question, string command, string argument)
    {
        var window = Window(); window.OpenPause(true, 2, worldReady: true); window.Update(1); window.Select(button);
        Assert.Equal("No", window.DialogFocus); window.Update(1.25);
        var sink = new Overlay(); window.Render(sink, 0);
        var label = Assert.Single(sink.Labels, label => label.Value == question);
        Assert.Equal(new Vector2(320, 204), label.Position); Assert.Equal(22, label.Size);
        Assert.Equal(0x69B4C8FAu, label.Color); Assert.False(label.Outline);
        Assert.Contains((new Vector4(1, 181, 638, 118), 0xFA000000u), sink.Rectangles);
        Assert.DoesNotContain(sink.Rectangles, rectangle => rectangle.Bounds == new Vector4(0, 180, 640, 120));
        Assert.Contains(sink.Images, image => image.Name == "GUI_Button_A_32");
        Assert.Contains(sink.Images, image => image.Name == "GUI_Button_B_32");
        window.MoveFocus(-1);
        Assert.Equal(new FrontendAction(command, argument), window.Confirm());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    public void CampaignPauseCannotOpenOutsideGameplayEvenWithLoadedWorld(int phase)
    {
        var window = Window();
        Assert.False(window.OpenPause(campaign: true, phase, worldReady: true));
        Assert.False(window.CapturesInput); Assert.Equal("", window.Name);
        var sink = new Overlay(); window.Render(sink, 0);
        Assert.DoesNotContain(sink.Images, image => image.Name == "GUI_InGameMenu01");
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 0)]
    [InlineData(false, 2)]
    public void PauseRequiresReadyGameplayAndCannotReplaceAnOpenFrontend(bool campaign, int phase)
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3Menu }
            *WINDOW GAMEMENU { *CLASSNAME P3Menu }
            *WINDOW GAMEMENU_CAMPAIGN { *CLASSNAME P3Menu }
            """), new TextLocalization([]));
        Assert.False(window.OpenPause(campaign, phase, worldReady: false));
        Assert.Equal("", window.Name);
        window.Open("MENU");
        Assert.False(window.OpenPause(campaign, phase, worldReady: true)); Assert.Equal("MENU", window.Name);
        window.Close();
        Assert.True(window.OpenPause(campaign, phase, worldReady: true));
        Assert.Equal(campaign ? "GAMEMENU_CAMPAIGN" : "GAMEMENU", window.Name);
        Assert.False(window.OpenPause(campaign, phase, worldReady: true));
        window.Cancel(); Assert.False(window.CapturesInput);
    }

    [Fact]
    public void QuittingAMatchToTheMenuAsksTheHostToLeaveTheGame()
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3Menu }
            *WINDOW GAMEMENU { *CLASSNAME P3Menu
                *WINDOW { *CLASSNAME P3Button *ID quit *RGN 210,390,220,25 *SCRIPT_PRESSED "initcampaign 2" } }
            *WINDOW OTHER { *CLASSNAME P3Menu
                *WINDOW { *CLASSNAME P3Button *ID quit *RGN 210,390,220,25 *SCRIPT_PRESSED "initcampaign 2" } }
            """), new TextLocalization([]));
        Assert.True(window.OpenPause(campaign: false, 0, worldReady: true));
        // The host decides: a guest disconnects, an open arena closes, then MENU opens.
        Assert.Equal(new FrontendAction("quittomenu"), window.Select("quit"));
        Assert.Equal("GAMEMENU", window.Name);

        window.Open("OTHER");
        Assert.Null(window.Select("quit"));
        Assert.Equal("MENU", window.Name);
    }

    private sealed class Overlay : IOverlaySink
    {
        public float HudScale => 1;
        public List<(Vector4 Bounds, uint Color)> Rectangles { get; } = [];
        public List<(string Name, Vector4 Bounds, uint Color, Vector4? Source)> Images { get; } = [];
        public List<(string Value, Vector2 Position, float Size, uint Color, bool Outline)> Labels { get; } = [];
        public void Rectangle(Vector4 rectangle, uint color) => Rectangles.Add((rectangle, color));
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { }
        public void Image(string name, Vector4 rectangle, uint color, Vector4? source = null) => Images.Add((name, rectangle, color, source));
        public void Model(string name, Vector4 rectangle, float time) { }
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true) =>
            Labels.Add((text, position, size, color, outline));
    }
}
