using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class DisplayOptionsTests
{
    private static readonly VideoMode Small = new(1280, 720, 60), Large = new(2560, 1440, 144);
    private static readonly VideoDisplay[] Displays =
    [new(0, "1: First", Small, [Small]), new(1, "2: Second", Large, [new(1920, 1080, 60), Large])];

    private static FrontendWindow Window(WindowDisplayMode mode = WindowDisplayMode.Windowed)
    {
        var window = OptionsWindowTests.Window(new PlayerPreferences());
        window.SetDisplays(Displays, 0, mode); window.Select("OPTION_GROUP_1"); return window;
    }

    [Fact]
    public void DisplaySelectionUsesThePhysicalMonitorCatalogAndItsOwnModes()
    {
        var window = Window(WindowDisplayMode.Fullscreen);
        Assert.Null(window.AdjustOption(-1));
        Assert.Equal(new FrontendAction("videomode"), window.AdjustOption(1));
        Assert.Equal(1, window.SelectedDisplay); Assert.Equal(Large, window.SelectedVideoMode);
        Assert.Null(window.AdjustOption(1)); window.Select("OPTION_13"); window.AdjustOption(-1);
        Assert.Equal(new VideoMode(1920, 1080, 60), window.SelectedVideoMode);
        window.Back(); Assert.Equal(new FrontendAction("applyvideomode"), window.Update(3));
        window.BeginVideoModeConfirmation(3); window.Cancel();
        Assert.Equal(0, window.SelectedDisplay); Assert.Equal(Small, window.SelectedVideoMode);
        window.Select("OPTION_GROUP_1"); window.Select("OPTION_13"); Assert.Null(window.AdjustOption(1));
    }

    [Fact]
    public void WindowedDisablesResolutionAndRefreshForKeyboardAndPointer()
    {
        var window = Window(); window.Select("OPTION_29");
        Assert.Equal("*VIDEO_GUI_Options_A2A", window.OptionsAnimation!.LeftArrow!.Value.Surface);
        foreach (var y in new[] { 206, 261 })
        {
            window.Hover(new Vector2(300, y));
            window.Pointer(new Vector2(300, y), true); window.Pointer(new Vector2(300, y), false);
            Assert.Equal("*VIDEO_GUI_Options_A2A", window.OptionsAnimation.LeftArrow!.Value.Surface);
        }
        window.MoveFocus(1); // VSync: отключённые строки не входят в tab-order.
        Assert.Equal("*VIDEO_GUI_Options_A5A", window.OptionsAnimation.LeftArrow!.Value.Surface);
        Assert.Equal(new FrontendAction("option", "25"), window.AdjustOption(-1));
        Assert.Equal(Small, window.SelectedVideoMode);
        var sink = new Overlay(); window.Render(sink, 2);
        Assert.Equal(4, sink.Texts.Count(item => item.Color == 0xFF888888));
        Assert.Contains(sink.Texts, item => item.Text.Contains("Display mode", StringComparison.Ordinal));
    }

    [Fact]
    public void BorderlessDisablesResolutionAndVSyncButAllowsRefresh()
    {
        var preferences = new PlayerPreferences(); var window = OptionsWindowTests.Window(preferences);
        window.SetDisplays([new VideoDisplay(0, "1: First", Large,
            [new(1920, 1080, 60), new(2560, 1440, 60), Large]), Displays[1]], 0, WindowDisplayMode.Borderless);
        window.Select("OPTION_GROUP_1"); window.Select("OPTION_29");
        foreach (var y in new[] { 206, 316 })
        {
            window.Hover(new Vector2(300, y));
            window.Pointer(new Vector2(300, y), true); window.Pointer(new Vector2(300, y), false);
            Assert.Equal("*VIDEO_GUI_Options_A2A", window.OptionsAnimation!.LeftArrow!.Value.Surface);
        }
        window.MoveFocus(1); // Разрешение пропущено, частота доступна.
        Assert.Equal("*VIDEO_GUI_Options_A4A", window.OptionsAnimation!.LeftArrow!.Value.Surface);
        Assert.Equal(new FrontendAction("videomode"), window.AdjustOption(-1));
        Assert.Equal(new VideoMode(2560, 1440, 60), window.SelectedVideoMode);
        window.MoveFocus(1); // VSync пропущен, следующая строка — яркость.
        Assert.Equal("*VIDEO_GUI_Options_A6A", window.OptionsAnimation.LeftArrow!.Value.Surface);
        Assert.True(preferences.VSync);
        window.Hover(new Vector2(300, 261));
        window.Pointer(new Vector2(300, 261), true); window.Pointer(new Vector2(300, 261), false);
        Assert.Equal("*VIDEO_GUI_Options_A4A", window.OptionsAnimation.LeftArrow!.Value.Surface);
        Assert.Equal(new FrontendAction("videomode"), window.AdjustOption(1));
        Assert.Equal(Large, window.SelectedVideoMode);
        var sink = new Overlay(); window.Render(sink, 2);
        Assert.Equal(4, sink.Texts.Count(item => item.Color == 0xFF888888));
        window.AdjustOption(-1); window.Back(); Assert.Equal(new FrontendAction("applyvideomode"), window.Update(3));
        window.BeginVideoModeConfirmation(3); window.Cancel();
        Assert.Equal(WindowDisplayMode.Borderless, window.SelectedDisplayMode); Assert.Equal(Large, window.SelectedVideoMode);
    }

    [Fact]
    public void ThreeOutputModesAreBoundedAndFullscreenEnablesResolution()
    {
        var window = Window(); window.Select("OPTION_29"); Assert.Null(window.AdjustOption(-1));
        window.AdjustOption(1); Assert.Equal(WindowDisplayMode.Borderless, window.SelectedDisplayMode);
        window.AdjustOption(1); Assert.Equal(WindowDisplayMode.Fullscreen, window.SelectedDisplayMode);
        Assert.Null(window.AdjustOption(1)); window.MoveFocus(1);
        Assert.Equal("*VIDEO_GUI_Options_A3A", window.OptionsAnimation!.LeftArrow!.Value.Surface);
        window.MoveFocus(1); Assert.Equal("*VIDEO_GUI_Options_A4A", window.OptionsAnimation.LeftArrow!.Value.Surface);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void OutputOnlyChangeRequiresConfirmationAndRevertsOnNoOrTimeout(bool timeout)
    {
        var window = Window(); window.Select("OPTION_29"); window.AdjustOption(1); window.Back();
        Assert.Equal(new FrontendAction("applyvideomode"), window.Update(3)); window.BeginVideoModeConfirmation(3);
        Assert.Equal(new FrontendAction("revertvideomode"), timeout ? window.Update(13) : window.Cancel());
        Assert.Equal(WindowDisplayMode.Windowed, window.SelectedDisplayMode);
        Assert.Equal(Small, window.SelectedVideoMode); Assert.Equal(0, window.SelectedDisplay);
    }

    [Fact]
    public void AcceptKeepsMonitorAndOutputAsTheBaselineForLaterRollback()
    {
        var window = Window(); window.AdjustOption(1); window.Select("OPTION_29"); window.AdjustOption(1); window.Back();
        window.Update(3); window.BeginVideoModeConfirmation(3); window.Update(3.21);
        Assert.Equal(new FrontendAction("keepvideomode"), window.Select("Yes"));
        window.Select("OPTION_GROUP_1"); window.AdjustOption(-1); window.Select("OPTION_29"); window.AdjustOption(1);
        window.Back(); window.Update(4); window.BeginVideoModeConfirmation(4); window.Cancel();
        Assert.Equal(1, window.SelectedDisplay); Assert.Equal(WindowDisplayMode.Borderless, window.SelectedDisplayMode);
        Assert.Equal(Large, window.SelectedVideoMode);
        window.Open("MENU"); Assert.Equal(1, window.SelectedDisplay);
    }

    [Fact]
    public void SingleMonitorIsVisibleButDisabledAndReplacementDuringApplyIsRejected()
    {
        var window = Window(); window.Back(); window.SetDisplays([Displays[0]], 0, WindowDisplayMode.Windowed);
        window.Select("OPTION_GROUP_1");
        Assert.Equal("*VIDEO_GUI_Options_A2A", window.OptionsAnimation!.LeftArrow!.Value.Surface);
        window.AdjustOption(1); window.Back();
        Assert.Throws<InvalidOperationException>(() => window.SetDisplays(Displays, 1, WindowDisplayMode.Fullscreen));
        window.RejectVideoMode(); Assert.Equal(0, window.SelectedDisplay);
        Assert.Throws<ArgumentOutOfRangeException>(() => window.SetDisplays(Displays, 10, WindowDisplayMode.Windowed));
    }

    [Theory]
    [InlineData(WindowDisplayMode.Windowed)] [InlineData(WindowDisplayMode.Borderless)] [InlineData(WindowDisplayMode.Fullscreen)]
    public void DisplayPreferencesRoundTripAndIgnoreMalformedSettings(WindowDisplayMode mode)
    {
        var path = Path.Combine(Path.GetTempPath(), "reclave-display-" + Guid.NewGuid().ToString("N") + ".cfg");
        try
        {
            var preferences = new PlayerPreferences(); preferences.SetDisplay(1, mode); preferences.Save(path);
            File.AppendAllLines(path, ["VID_DISPLAY=-1", "VID_DISPLAY=999999999999", "VID_DISPLAYMODE=3", "VID_DISPLAYMODE=invalid"]);
            var loaded = PlayerPreferences.Load(path);
            Assert.Equal(1, loaded.DisplayIndex); Assert.Equal(mode, loaded.DisplayMode);
            Assert.Throws<ArgumentOutOfRangeException>(() => preferences.SetDisplay(-1, mode));
            Assert.Throws<ArgumentOutOfRangeException>(() => preferences.SetDisplay(0, (WindowDisplayMode)3));
            Assert.Equal(1, preferences.DisplayIndex); Assert.Equal(mode, preferences.DisplayMode);
        }
        finally { File.Delete(path); }
    }

    private sealed class Overlay : IOverlaySink
    {
        public float HudScale => 1;
        public List<(string Text, uint Color)> Texts { get; } = [];
        public void Rectangle(Vector4 bounds, uint color) { }
        public void Image(string name, Vector4 bounds, uint color, Vector4? source = null) { }
        public void Surface(string name, Vector4 bounds, uint color, float time, float fill = 1) { }
        public void Model(string name, Vector4 bounds, float time) { }
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600,
            bool centered = true, bool outline = true) => Texts.Add((text, color));
    }
}
