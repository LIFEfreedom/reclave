using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class OptionsAnimationTests
{
    private static FrontendWindow Window()
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3Menu }
            *WINDOW OPTIONS { *CLASSNAME P3MenuOptions }
            *WINDOW BINDINGS { *CLASSNAME P3MenuBindings
                *BACKGROUND_INTROBINK GUI_OPT_KEYB *BACKGROUND_OUTROBINK GUI_OPT_KEYB2 }
            """), new TextLocalization([]));
        window.Open("OPTIONS"); return window;
    }

    [Fact]
    public void IntroHidesControlsAndBlocksAllTransitionInputUntilDecoderCompletes()
    {
        var window = Window(); var animation = window.OptionsAnimation!; var sink = new Overlay();
        Assert.Equal("*VIDEO_GUI_Options_01A", animation.Background.Surface);
        Assert.True(animation.Background.Sound); Assert.False(animation.Background.Loop);
        window.Render(sink, 0); Assert.Empty(sink.Texts);
        Assert.Equal(new Vector4(0, 0, 512, 480), Assert.Single(sink.Images).Source);
        Assert.Null(window.Select("OPTION_GROUP_4")); Assert.Null(window.Confirm()); Assert.Null(window.Cancel());
        window.MoveFocus(1); window.Hover(new Vector2(80, 310)); window.Back();
        Assert.Null(window.Pointer(new Vector2(80, 90), true)); Assert.Equal(0, window.OptionsGroup);
        window.CompleteMenuVideo(animation.Background with { Version = 99 }, 2); Assert.False(window.AnimationReady);
        window.CompleteMenuVideo(animation.Background, 2); Assert.True(window.AnimationReady);
        window.Render(sink, 2); Assert.NotEmpty(sink.Texts);
    }

    [Fact]
    public void BindingsTransitionWaitsForOptionsOutroAndReturnsThroughANewIntro()
    {
        var window = Window(); var intro = window.OptionsAnimation!.Background;
        window.CompleteMenuVideo(intro, 2); window.Select("OPTION_GROUP_0"); window.Select("OPTION_BINDINGS");
        var outro = window.OptionsAnimation.Background;
        Assert.Equal("OPTIONS", window.Name); Assert.False(window.AnimationReady);
        Assert.Equal("*VIDEO_GUI_Options_01B", outro.Surface); Assert.True(outro.Sound);
        window.CompleteMenuVideo(intro, 3); Assert.Equal("OPTIONS", window.Name);
        window.CompleteMenuVideo(outro, 3); Assert.Equal("BINDINGS", window.Name);
        window.CompleteMenuVideo(window.BindingsAnimation!.Background, 5); window.Back();
        window.CompleteMenuVideo(window.BindingsAnimation.Background, 7);
        Assert.Equal("OPTIONS", window.Name); Assert.False(window.AnimationReady);
        window.CompleteMenuVideo(outro, 8); Assert.False(window.AnimationReady);
        window.CompleteMenuVideo(window.OptionsAnimation!.Background, 9); Assert.True(window.AnimationReady);
    }

    [Fact]
    public void LeavingValuesKeepsBackgroundButLeavingRootWaitsForOutro()
    {
        var window = Window(); var animation = window.OptionsAnimation!;
        window.CompleteMenuVideo(animation.Background, 2); window.Select("OPTION_GROUP_4"); window.Back();
        Assert.Same(animation, window.OptionsAnimation); Assert.True(animation.Ready);
        window.Back(); Assert.Equal("OPTIONS", window.Name); Assert.True(window.SavingOptions);
        OptionsWindowTests.SaveForExit(window); Assert.True(animation.Exiting);
        window.Back(); window.Select("OPTION_GROUP_0"); Assert.Equal("MENU", animation.Target);
        window.CompleteMenuVideo(animation.Background, 4); Assert.Equal("MENU", window.Name);
        Assert.Null(window.OptionsAnimation); Assert.Empty(window.MenuVideos);
    }

    [Fact]
    public void CloseDiscardsTheAnimationAndItsLateCompletion()
    {
        var window = Window(); var intro = window.OptionsAnimation!.Background; window.Close();
        window.CompleteMenuVideo(intro, 3); Assert.Null(window.OptionsAnimation); Assert.Empty(window.MenuVideos);
        Assert.Equal("", window.Name);
    }

    [Fact]
    public void CategoryAndValueFocusUseOriginalSurfacesAndReuseStaticFrames()
    {
        var window = Window(); var animation = window.OptionsAnimation!;
        window.CompleteMenuVideo(animation.Background, 2);
        var category = animation.FocusVideo!.Value;
        Assert.Equal("*VIDEO_GUI_OptFocus_1B", category.Surface); Assert.False(category.Sound); Assert.False(category.Loop);
        window.MoveFocus(1); Assert.Equal(category, animation.FocusVideo);
        window.Select("OPTION_GROUP_1");
        Assert.Equal("*VIDEO_GUI_OptFocus_2", animation.FocusVideo!.Value.Surface);
        Assert.Equal("*VIDEO_GUI_OptFocus_1A", animation.CategoryVideo!.Value.Surface);
        var value = animation.FocusVideo; window.MoveFocus(1); Assert.Equal(value, animation.FocusVideo);
        window.Back(); Assert.Null(animation.CategoryVideo); Assert.Equal(category.Surface, animation.FocusVideo!.Value.Surface);
    }

    [Fact]
    public void FocusStepsOntoBackKeepAVisibleFrame()
    {
        var window = Window(); window.CompleteMenuVideo(window.OptionsAnimation!.Background, 2);
        window.Select("OPTION_GROUP_3");
        for (var step = 0; step < 3; step++) { window.MoveFocus(1); }
        var sink = new Overlay(); window.Render(sink, 2);
        var focus = Assert.Single(sink.Images, image => image.Additive);
        Assert.Equal("*VIDEO_GUI_OptFocus_2", focus.Name);
        Assert.Equal(new Vector4(206, 412, 270, 72), focus.Bounds);
        window.MoveFocus(1); sink.Images.Clear(); window.Render(sink, 2);
        Assert.Equal(new Vector4(224, 78, 270, 72), Assert.Single(sink.Images, image => image.Additive).Bounds);
    }

    [Fact]
    public void FocusUsesAdditiveRasterAndOriginalLocalEdgesWithoutGenericBorder()
    {
        var window = Window(); window.CompleteMenuVideo(window.OptionsAnimation!.Background, 2);
        var sink = new Overlay(); window.Render(sink, 2);
        var focus = Assert.Single(sink.Images, image => image.Additive);
        Assert.Equal(new Vector4(32, 75, 264, 73), focus.Bounds);
        Assert.Equal(new Vector4(0, 0, 264, 73), focus.Source);
        Assert.Equal(0xBFFFFFFFu, focus.Color); Assert.Empty(sink.FocusRectangles);
        sink.Images.Clear(); window.Select("OPTION_GROUP_0"); window.Render(sink, 2);
        focus = Assert.Single(sink.Images, image => image.Additive);
        Assert.Equal(new Vector4(224, 78, 270, 72), focus.Bounds);
        Assert.Contains(sink.Images, image => image.Name == "*VIDEO_GUI_OptFocus_1A" && !image.Additive);
    }

    private sealed class Overlay : IOverlaySink
    {
        public float HudScale => 1;
        public List<(string Name, Vector4 Bounds, uint Color, Vector4? Source, bool Additive)> Images { get; } = [];
        public List<string> Texts { get; } = [];
        public List<Vector4> FocusRectangles { get; } = [];
        public Vector2 SurfaceSize(string name) => new(512, 512);
        public void Image(string name, Vector4 rectangle, uint color, Vector4? source = null) => Images.Add((name, rectangle, color, source, false));
        public void AdditiveImage(string name, Vector4 rectangle, uint color, Vector4? source = null) => Images.Add((name, rectangle, color, source, true));
        public void Rectangle(Vector4 rectangle, uint color) { if (color == 0xFFFFCC66) { FocusRectangles.Add(rectangle); } }
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { }
        public void Model(string name, Vector4 rectangle, float time) { }
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true) => Texts.Add(text);
    }
}
