using System.Numerics;
using Reclave.Desktop;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class BindingWindowTests
{
    private static FrontendWindow Window(PlayerPreferences settings)
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3Menu }
            *WINDOW OPTIONS { *CLASSNAME P3MenuOptions }
            *WINDOW BINDINGS { *CLASSNAME P3MenuBindings
                *WINDOW { *CLASSNAME P3BindingEdit *RGN 374,60,113,20 *ID KB_MOVE_FWD }
                *WINDOW { *CLASSNAME P3BindingEdit *RGN 374,88,113,20 *ID KB_MOVE_BWD }
            }
            *WINDOW DIALOG { *CLASSNAME MemCardDialog
                *WINDOW { *CLASSNAME DialogButton *RGN 245,240,50,22 *ID Yes *TEXT Yes }
                *WINDOW { *CLASSNAME DialogButton *RGN 370,240,50,22 *ID No *TEXT No }
            }
            """), new TextLocalization([]));
        window.SetPreferences(settings); window.Open("OPTIONS"); window.CompleteMenuVideo(window.OptionsAnimation!.Background, 0);
        window.Select("OPTION_GROUP_0"); window.Select("OPTION_BINDINGS"); window.CompleteMenuVideo(window.OptionsAnimation.Background, 0); return window;
    }

    [Fact]
    public void EditingCapturesOneFieldAndUpdatesTheOriginalActionWithoutActivatingOtherControls()
    {
        var settings = new PlayerPreferences(); var window = Window(settings); Assert.Equal("BINDINGS", window.Name);
        window.Select("KB_MOVE_FWD"); Assert.Equal("KB_MOVE_FWD", window.BindingCapture);
        window.MoveFocus(1); window.Hover(new Vector2(380, 90)); Assert.Null(window.Select("KB_MOVE_BWD")); Assert.Null(window.Confirm());
        Assert.Equal(new FrontendAction("binding", "KB_MOVE_FWD"), window.CaptureBinding("S"));
        Assert.Equal("", window.BindingCapture); Assert.Equal("S", settings.Binding("KB_MOVE_FWD")); Assert.Equal("", settings.Binding("KB_MOVE_BWD"));
        Assert.Null(window.CaptureBinding("T")); Assert.Equal("S", settings.Binding("KB_MOVE_FWD"));
        window.Cancel(); Assert.Equal("INFOSCREEN", window.ActiveWindow); Assert.Equal("BINDINGS", window.Name);
        window.Confirm(); window.Select("KB_MOVE_BWD"); window.CaptureBinding("R");
        window.Cancel(); Assert.Equal("OPTIONS", window.Name);
    }

    [Fact]
    public void EscapeCancelsEditingBeforeLeavingAndStalePointerCannotCommitAnotherField()
    {
        var settings = new PlayerPreferences(); var window = Window(settings);
        window.Pointer(new Vector2(380, 60), true); window.Pointer(new Vector2(380, 60), false);
        Assert.Equal("KB_MOVE_FWD", window.BindingCapture); window.Cancel(); Assert.Equal("BINDINGS", window.Name);
        Assert.Equal("W", settings.Binding("KB_MOVE_FWD")); Assert.Equal("", window.BindingCapture);
        Assert.Null(window.Pointer(new Vector2(380, 90), false)); Assert.Equal("", window.BindingCapture);
        window.Select("KB_MOVE_BWD"); Assert.Null(window.CaptureBinding("ENTER")); Assert.Equal("KB_MOVE_BWD", window.BindingCapture);
        window.Close(); Assert.Null(window.CaptureBinding("R")); Assert.Equal("S", settings.Binding("KB_MOVE_BWD"));
    }

    [Fact]
    public void DiagnosticRouteAssignsThroughTheSameWindowAndRejectsReservedTokens()
    {
        var path = Path.Combine(Path.GetTempPath(), "enclave-binding-route-" + Guid.NewGuid() + ".txt");
        try
        {
            File.WriteAllText(path, "BINDINGS select KB_MOVE_FWD\nBINDINGS bind R\n");
            var settings = new PlayerPreferences(); var window = Window(settings); var route = new FrontendGuiRoute(path);
            Assert.Null(route.Update(window, 1)); Assert.Equal(new FrontendAction("binding", "KB_MOVE_FWD"), route.Update(window, 1.3));
            Assert.True(route.Complete); Assert.Equal("R", settings.Binding("KB_MOVE_FWD"));
            File.WriteAllText(path, "BINDINGS bind ESC\n"); Assert.Throws<ArgumentException>(() => new FrontendGuiRoute(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void DefaultBindingsDialogRequiresConfirmationAndDoesNotResetOtherPreferences()
    {
        var settings = new PlayerPreferences { SoundVolume = 0.2f, MouseSensitivity = 20 };
        settings.SetBinding("KB_MOVE_FWD", "R");
        var window = Window(settings); window.Cancel(); window.CompleteMenuVideo(window.OptionsAnimation!.Background, 0);
        window.Select("OPTION_GROUP_0"); window.Select("OPTION_DEFAULTBINDING");
        Assert.Equal("DIALOG", window.ActiveWindow); Assert.Equal("No", window.DialogFocus); Assert.Null(window.Select("Yes"));
        window.Update(1); window.Confirm(); Assert.False(window.DialogOpen); Assert.Equal("R", settings.Binding("KB_MOVE_FWD"));
        window.Select("OPTION_DEFAULTBINDING"); window.Update(1.3);
        Assert.Equal(new FrontendAction("binding", "default"), window.Select("Yes")); Assert.Equal("W", settings.Binding("KB_MOVE_FWD"));
        Assert.Equal("S", settings.Binding("KB_MOVE_BWD")); Assert.Equal(0.2f, settings.SoundVolume); Assert.Equal(20, settings.MouseSensitivity);
    }

    [Fact]
    public void WrappedResetQuestionFinishesAboveTheAnswerButtons()
    {
        var window = Window(new PlayerPreferences()); window.Cancel(); window.CompleteMenuVideo(window.OptionsAnimation!.Background, 0);
        window.Select("OPTION_GROUP_0"); window.Select("OPTION_DEFAULTBINDING"); window.Update(1);
        var sink = new QuestionOverlay(); window.Render(sink, 1);
        var question = Assert.Single(sink.Texts, t => t.Text == "MENU_DEFAULTBINDING_Q");
        Assert.True(question.Y + 44 <= 230); Assert.Equal("No", window.DialogFocus);
    }

    [Fact]
    public void BindingSaveErrorUsesTheFooterBelowTheLastField()
    {
        var window = Window(new PlayerPreferences()); window.Error = "Настройки ремейка нельзя записывать в каталог оригинала.";
        var sink = new QuestionOverlay(); window.Render(sink, 1);
        var error = Assert.Single(sink.Texts, t => t.Text == window.Error);
        Assert.Equal(460, error.Y); Assert.Equal(12, error.Size); Assert.Equal(620, error.Width);
    }

    [Fact]
    public void IncompleteWarningBlocksControlsExpiresWithoutLeavingAndCanBeShownAgain()
    {
        var settings = new PlayerPreferences(); settings.SetBinding("KB_MOVE_BWD", "");
        var window = Window(settings); window.Update(10);
        window.Pointer(new Vector2(380, 60), true); window.Cancel();
        Assert.True(window.InfoScreenOpen); Assert.False(settings.BindingsComplete);
        Assert.Equal("INFOSCREEN", window.ActiveWindow); Assert.Equal("BINDINGS", window.Name);
        window.MoveFocus(1); window.Hover(new Vector2(380, 90)); window.Pointer(new Vector2(380, 60), false);
        window.Select("KB_MOVE_FWD"); Assert.Null(window.CaptureBinding("R"));
        Assert.Equal("", window.BindingCapture); Assert.Equal("W", settings.Binding("KB_MOVE_FWD"));
        var sink = new QuestionOverlay(); window.Render(sink, 10);
        var warning = Assert.Single(sink.Texts, t => t.Text == "§Z22MENU_BINDING_INCOMPLETE");
        Assert.Equal(193, warning.Y); Assert.Equal(22, warning.Size); Assert.Equal(640, warning.Width);
        window.Update(11); Assert.True(window.InfoScreenOpen);
        window.Update(11.001); Assert.False(window.InfoScreenOpen); Assert.Equal("BINDINGS", window.Name);
        window.Pointer(new Vector2(380, 60), false); Assert.Equal("", window.BindingCapture);
        window.Cancel(); Assert.True(window.InfoScreenOpen);
        while (window.TakeSound() is not null) { }
        window.Cancel(); Assert.False(window.InfoScreenOpen); Assert.Equal("BINDINGS", window.Name);
        Assert.Equal("menu_ok", window.TakeSound()); Assert.Null(window.TakeSound());
        window.Select("KB_MOVE_BWD"); window.CaptureBinding("S"); Assert.True(settings.BindingsComplete);
        window.Cancel(); Assert.Equal("OPTIONS", window.Name);
    }

    [Fact]
    public void ClosingOrOpeningAnotherWindowClearsTheIncompleteWarning()
    {
        var settings = new PlayerPreferences(); settings.SetBinding("KB_MOVE_FWD", "");
        var window = Window(settings); window.Cancel(); Assert.True(window.InfoScreenOpen);
        window.Open("OPTIONS"); Assert.False(window.InfoScreenOpen); Assert.Equal("OPTIONS", window.ActiveWindow);
        window.Open("BINDINGS"); window.Cancel(); Assert.True(window.InfoScreenOpen);
        window.Close(); Assert.False(window.InfoScreenOpen); Assert.False(window.CapturesInput);
        window.Open("BINDINGS"); Assert.False(window.InfoScreenOpen);
    }

    private sealed class QuestionOverlay : IOverlaySink
    {
        public float HudScale => 1;
        public List<(string Text, float Y, float Size, float Width)> Texts { get; } = [];
        public float TextHeight(string font, string text, float size, float width = 600) => 44;
        public void Rectangle(Vector4 rectangle, uint color) { }
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { }
        public void Model(string name, Vector4 rectangle, float time) { }
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true) => Texts.Add((text, position.Y, size, width));
    }
}
