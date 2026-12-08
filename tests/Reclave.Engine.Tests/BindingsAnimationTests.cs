using System.Numerics;
using Reclave.Desktop;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class BindingsAnimationTests
{
    private static FrontendWindow Window(PlayerPreferences? settings = null)
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3Menu }
            *WINDOW OPTIONS { *CLASSNAME P3MenuOptions }
            *WINDOW BINDINGS { *CLASSNAME P3MenuBindings
                *BACKGROUND_INTROBINK GUI_OPT_KEYB *BACKGROUND_OUTROBINK GUI_OPT_KEYB2
                *WINDOW { *CLASSNAME P3BindingText *RGN 163,60,190,32 *COLOR YELLOW *TEXT Forward }
                *WINDOW { *CLASSNAME P3BindingEdit *RGN 374,60,113,20 *ID KB_MOVE_FWD *COLOR BLUE
                    *VIDEO_FOCUS GUI_OptFocus_1A *VIDEO_FOCUSEDIT GUI_OptFocus_1B }
                *WINDOW { *CLASSNAME P3BindingEdit *RGN 374,88,114,20 *ID KB_MOVE_BWD *COLOR BLUE
                    *VIDEO_FOCUS GUI_OptFocus_1A *VIDEO_FOCUSEDIT GUI_OptFocus_1B }
            }
            """), new TextLocalization([]));
        if (settings is not null) { window.SetPreferences(settings); }
        window.Open("BINDINGS"); return window;
    }

    [Fact]
    public void IntroHidesFieldsUntilItsLastFrameAndBlocksTransitionInput()
    {
        var window = Window(); var animation = window.BindingsAnimation!; var sink = new Overlay();
        Assert.False(window.AnimationReady); Assert.Equal("*VIDEO_GUI_OPT_KEYB", animation.Background.Surface);
        Assert.True(animation.Background.Sound); Assert.False(animation.Background.Loop); Assert.Null(animation.FocusVideo);
        window.Render(sink, 0); Assert.Empty(sink.Texts);
        var background = Assert.Single(sink.Images); Assert.Equal(new Vector4(0, 0, 512, 480), background.Source);
        Assert.Null(window.Confirm()); Assert.Null(window.Select("KB_MOVE_FWD")); Assert.Null(window.Cancel());
        window.MoveFocus(1); window.Hover(new Vector2(380, 90)); Assert.Equal("BINDINGS", window.Name);
        window.CompleteMenuVideo(new MenuVideo(animation.Background.Surface, 99), 1); Assert.False(window.AnimationReady);
        window.CompleteMenuVideo(animation.Background, 1.4); Assert.True(window.AnimationReady);
        Assert.Equal("*VIDEO_GUI_OptFocus_1A", animation.FocusVideo!.Value.Surface);
        window.Render(sink, 1.4f); Assert.Contains(sink.Texts, t => t.Text == "Forward");
    }

    [Fact]
    public void FocusUsesOriginalQuadAndReusesTheSingleFrameWhenMovingBetweenFields()
    {
        var window = Window(); var animation = window.BindingsAnimation!; window.CompleteMenuVideo(animation.Background, 1.4);
        var video = animation.FocusVideo!.Value; var sink = new Overlay(); window.Render(sink, 1.4f);
        var first = Assert.Single(sink.Images, i => i.Name == video.Surface);
        Assert.Equal(new Vector4(365, 52, 137, 40), first.Bounds);
        Assert.Equal(new Vector4(0, 0, 137f * 128 / 113, 40), first.Source);
        Assert.False(video.Loop); Assert.False(video.Sound); Assert.Empty(sink.FocusRectangles);
        window.Hover(new Vector2(380, 90)); Assert.Equal(video, animation.FocusVideo);
        sink = new Overlay(); window.Render(sink, 1.4f);
        var second = Assert.Single(sink.Images, i => i.Name == video.Surface);
        Assert.Equal(new Vector4(365, 80, 137, 40), second.Bounds);
        Assert.Equal(new Vector4(0, 0, 137f * 128 / 114, 40), second.Source);
    }

    [Fact]
    public void EditingChangesTheFrameAndCancelRestoresFocusWithoutLeaving()
    {
        var window = Window(); var animation = window.BindingsAnimation!; window.CompleteMenuVideo(animation.Background, 1.4);
        var initialFocus = animation.FocusVideo;
        window.Select("KB_MOVE_FWD"); Assert.Equal("*VIDEO_GUI_OptFocus_1B", animation.FocusVideo!.Value.Surface);
        window.MoveFocus(1); window.Hover(new Vector2(380, 90)); Assert.Equal("KB_MOVE_FWD", window.BindingCapture);
        window.Cancel(); Assert.Equal("BINDINGS", window.Name); Assert.Equal("", window.BindingCapture);
        Assert.Equal("*VIDEO_GUI_OptFocus_1A", animation.FocusVideo!.Value.Surface); Assert.NotEqual(initialFocus, animation.FocusVideo);
        window.Select("KB_MOVE_FWD"); Assert.Equal(new FrontendAction("binding", "KB_MOVE_FWD"), window.CaptureBinding("R"));
        Assert.Equal("*VIDEO_GUI_OptFocus_1A", animation.FocusVideo!.Value.Surface);
    }

    [Fact]
    public void OutroHidesFieldsAndReturnsToOptionsOnlyWhenItsOwnVideoFinishes()
    {
        var window = Window(); var animation = window.BindingsAnimation!; var intro = animation.Background;
        window.CompleteMenuVideo(intro, 1.4); window.Cancel(); var outro = animation.Background;
        Assert.Equal("*VIDEO_GUI_OPT_KEYB2", outro.Surface); Assert.True(outro.Sound); Assert.True(animation.Exiting);
        Assert.False(window.AnimationReady); Assert.Null(animation.FocusVideo); Assert.Equal("BINDINGS", window.Name);
        var sink = new Overlay(); window.Render(sink, 2); Assert.Empty(sink.Texts);
        window.Select("KB_MOVE_FWD"); window.Confirm(); window.Cancel(); Assert.Equal("", window.BindingCapture);
        window.CompleteMenuVideo(intro, 2); Assert.Equal("BINDINGS", window.Name);
        window.CompleteMenuVideo(outro, 3); Assert.Equal("OPTIONS", window.Name); Assert.Null(window.BindingsAnimation);
        window.CompleteMenuVideo(outro, 3.1); Assert.Equal("OPTIONS", window.Name);
    }

    [Fact]
    public void CloseRemovesAllVideosAndReopeningCreatesAnotherOwner()
    {
        var window = Window(); var previous = window.BindingsAnimation; window.Close();
        Assert.Empty(window.MenuVideos); Assert.Null(window.BindingsAnimation); Assert.False(window.CapturesInput);
        window.Open("BINDINGS"); Assert.NotSame(previous, window.BindingsAnimation); Assert.False(window.AnimationReady);
    }

    [Fact]
    public void IncompleteBindingsKeepTheReadyBackgroundUntilRepairedBeforeOutro()
    {
        var settings = new PlayerPreferences(); settings.SetBinding("KB_MOVE_FWD", "S");
        var window = Window(settings); var animation = window.BindingsAnimation!;
        window.Back(); Assert.False(window.InfoScreenOpen); Assert.False(animation.Exiting);
        var intro = animation.Background; window.CompleteMenuVideo(intro, 1.4); var focus = animation.FocusVideo;
        window.Cancel(); Assert.True(window.InfoScreenOpen); Assert.True(animation.Ready);
        Assert.Equal(intro, animation.Background); Assert.Equal(focus, animation.FocusVideo); Assert.False(animation.Exiting);
        window.CompleteMenuVideo(intro, 2); Assert.True(window.InfoScreenOpen); Assert.Equal("BINDINGS", window.Name);
        window.Confirm(); Assert.False(window.InfoScreenOpen); Assert.Equal("BINDINGS", window.Name);
        window.Select("KB_MOVE_BWD"); window.CaptureBinding("R"); window.Cancel();
        Assert.True(animation.Exiting); Assert.Equal("*VIDEO_GUI_OPT_KEYB2", animation.Background.Surface);
        window.CompleteMenuVideo(animation.Background, 3); Assert.Equal("OPTIONS", window.Name);
    }

    [Fact]
    public void DiagnosticRouteDoesNotConsumeAnAssignmentWhileIntroIsPlaying()
    {
        var path = Path.Combine(Path.GetTempPath(), "enclave-binding-video-route-" + Guid.NewGuid() + ".txt");
        try
        {
            File.WriteAllText(path, "BINDINGS ready\nBINDINGS select KB_MOVE_FWD\nBINDINGS bind R\n");
            var window = Window(); var route = new FrontendGuiRoute(path); route.Update(window, 1);
            Assert.False(route.Complete); Assert.Equal("", window.BindingCapture);
            window.CompleteMenuVideo(window.BindingsAnimation!.Background, 1.4); route.Update(window, 1.4);
            Assert.Equal("", window.BindingCapture); route.Update(window, 1.7);
            Assert.Equal("KB_MOVE_FWD", window.BindingCapture);
            Assert.Equal(new FrontendAction("binding", "KB_MOVE_FWD"), route.Update(window, 2)); Assert.True(route.Complete);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void BindingTextUsesOriginalPaletteAndSeparateValueAndLabelPhases()
    {
        var window = Window(); window.CompleteMenuVideo(window.BindingsAnimation!.Background, 1.4);
        var sink = new Overlay(); window.Render(sink, 0);
        Assert.Equal(0x69F5D7BEu, Assert.Single(sink.Texts, t => t.Text == "Forward").Color);
        Assert.Equal(0x87B4C8FAu, Assert.Single(sink.Texts, t => t.Text == "§Z20W").Color);
    }

    private sealed class Overlay : IOverlaySink
    {
        public float HudScale => 1;
        public List<(string Name, Vector4 Bounds, Vector4? Source)> Images { get; } = [];
        public List<(string Text, uint Color)> Texts { get; } = [];
        public List<Vector4> FocusRectangles { get; } = [];
        public Vector2 SurfaceSize(string name) => name.Contains("OptFocus", StringComparison.Ordinal) ? new(256, 64) : new(512, 512);
        public void Image(string name, Vector4 rectangle, uint color, Vector4? source = null) => Images.Add((name, rectangle, source));
        public void Rectangle(Vector4 rectangle, uint color) { if (color == 0xFFFFCC66) { FocusRectangles.Add(rectangle); } }
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { }
        public void Model(string name, Vector4 rectangle, float time) { }
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true) => Texts.Add((text, color));
    }
}
