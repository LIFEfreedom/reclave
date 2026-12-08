using System.Numerics;
using Reclave.Desktop;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class OptionsWindowTests
{
    private static readonly VideoMode[] Modes = [new(800, 600, 60), new(1920, 1080, 60), new(1920, 1080, 144)];
    private static RegistryNode Data() => RegistryText.Parse("""
        *WINDOW MENU { *CLASSNAME P3Menu }
        *WINDOW OPTIONS { *CLASSNAME P3MenuOptions
            *WINDOW { *CLASSNAME P3Button *ID Old *TEXT Original *RGN 0,0,10,10 }
        }
        *WINDOW BINDINGS { *CLASSNAME P3MenuBindings }
        *WINDOW DIALOG { *CLASSNAME MemCardDialog
            *WINDOW { *CLASSNAME DialogButton *RGN 245,240,50,22 *ID Yes *TEXT Yes }
            *WINDOW { *CLASSNAME DialogButton *RGN 370,240,50,22 *ID No *TEXT No }
        }
        """);
    internal static FrontendWindow Window(PlayerPreferences preferences)
    {
        var window = new FrontendWindow(Data(), new TextLocalization([]));
        window.SetPreferences(preferences); window.SetVideoModes(Modes, Modes[2], 8); window.Open("OPTIONS");
        window.CompleteMenuVideo(window.OptionsAnimation!.Background, 2); return window;
    }

    internal static void SaveForExit(FrontendWindow window)
    { Assert.Equal(new FrontendAction("saveoptions"), window.Update(100)); window.CompleteOptionsSave(true); }

    [Theory]
    [InlineData(0, 23)] [InlineData(0, 6)] [InlineData(1, 25)] [InlineData(1, 7)]
    [InlineData(2, 18)] [InlineData(2, 19)] [InlineData(2, 20)] [InlineData(2, 21)] [InlineData(2, 22)]
    [InlineData(3, 15)] [InlineData(3, 16)] [InlineData(3, 26)]
    [InlineData(4, 4)] [InlineData(4, 5)] [InlineData(4, 27)]
    [InlineData(5, 8)] [InlineData(5, 9)] [InlineData(5, 10)]
    [InlineData(6, 30)]
    public void EveryScalarIsReachedThroughItsOriginalCategoryAndChangesTheSelectedValue(int group, int id)
    {
        var preferences = new PlayerPreferences(); var window = Window(preferences);
        Assert.Null(window.Select("OPTION_" + id)); Assert.False(window.EditingOptions);
        Assert.Null(window.AdjustOption(-1));
        window.Select("OPTION_GROUP_" + group); Assert.True(window.EditingOptions); Assert.Equal(group, window.OptionsGroup);
        window.Select("OPTION_" + id);
        var initial = preferences.OptionValue(id, 8); var direction = initial == 0 ? 1 : -1;
        Assert.Equal(new FrontendAction("option", id.ToString(System.Globalization.CultureInfo.InvariantCulture)), window.Navigate(direction, horizontal: true));
        Assert.Equal(initial + direction, preferences.OptionValue(id, 8));
        window.Back(); Assert.False(window.EditingOptions); Assert.Equal("OPTIONS", window.Name);
        window.Back(); SaveForExit(window); window.CompleteMenuVideo(window.OptionsAnimation!.Background, 101); Assert.Equal("MENU", window.Name);
    }

    [Fact]
    public void CategoriesPreviewOnKeyboardAndHoverButCannotBeActivatedWhileEditingValues()
    {
        var preferences = new PlayerPreferences(); var window = Window(preferences);
        window.Navigate(1, horizontal: false); Assert.Equal(1, window.OptionsGroup); Assert.False(window.EditingOptions);
        window.Hover(new Vector2(80, 84 + 55 * 4 + 10)); Assert.Equal(4, window.OptionsGroup);
        window.Confirm(); Assert.True(window.EditingOptions);
        Assert.Equal(new FrontendAction("option", "4"), window.AdjustOption(-1));
        window.Select("OPTION_GROUP_5"); Assert.Equal(4, window.OptionsGroup);
        window.Back(); window.Confirm(); Assert.True(window.EditingOptions); Assert.Equal(4, window.OptionsGroup);
    }

    [Fact]
    public void RemakeSectionHoldsLevelFlaresThatStartOnAndSwitchTheRendererSetting()
    {
        // #37: седьмая категория ремейка в том же столбце под шестью исходными, один пункт — вспышки.
        var preferences = new PlayerPreferences(); var window = Window(preferences);
        var settings = new SceneSettings { Flares = false };
        settings.ApplyRemakeOptions(preferences); Assert.True(settings.Flares);
        window.Hover(new Vector2(80, 84 + 55 * 6 + 10)); Assert.Equal(6, window.OptionsGroup);
        var texts = Texts(window);
        var section = Assert.Single(texts, text => text.Text == "§Z16Remake");
        Assert.InRange(section.Position.X, 40, 169); Assert.InRange(section.Position.Y, 414, 434);
        Assert.Single(texts, text => text.Text == "§Z16Level flares");
        Assert.Contains(texts, text => text.Text == "§Z18MENU_ON");
        window.Confirm(); Assert.True(window.EditingOptions); Assert.Null(window.AdjustOption(1));
        Assert.Equal(new FrontendAction("option", "30"), window.AdjustOption(-1));
        Assert.False(preferences.Flares); Assert.Contains(Texts(window), text => text.Text == "§Z18MENU_OFF");
        settings.ApplyRemakeOptions(preferences); Assert.False(settings.Flares);
        Assert.Null(window.AdjustOption(-1));
        Assert.Equal(new FrontendAction("option", "30"), window.AdjustOption(1)); Assert.True(preferences.Flares);
        settings.ApplyRemakeOptions(preferences); Assert.True(settings.Flares);
    }

    private static List<(string Text, Vector2 Position)> Texts(FrontendWindow window)
    { var sink = new TextSink(); window.Render(sink, 2); return sink.Texts; }

    private sealed class TextSink : IOverlaySink
    {
        public float HudScale => 1;
        public List<(string Text, Vector2 Position)> Texts { get; } = [];
        public void Rectangle(Vector4 rectangle, uint color) { }
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { }
        public void Model(string name, Vector4 rectangle, float time) { }
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true)
            => Texts.Add((text, position));
    }

    [Fact]
    public void ControlCommandsOpenBindingsOrDefaultNoDialogAndBlockValueChangesBehindIt()
    {
        var preferences = new PlayerPreferences(); var window = Window(preferences);
        window.Select("OPTION_BINDINGS"); Assert.Equal("OPTIONS", window.Name);
        window.Select("OPTION_GROUP_0"); window.Select("OPTION_BINDINGS");
        window.CompleteMenuVideo(window.OptionsAnimation!.Background, 3); Assert.Equal("BINDINGS", window.Name);
        window.Back(); window.CompleteMenuVideo(window.OptionsAnimation!.Background, 4);
        window.Select("OPTION_GROUP_0"); window.Select("OPTION_DEFAULTBINDING");
        Assert.True(window.DialogOpen); Assert.Equal("No", window.DialogFocus);
        window.Select("OPTION_23"); Assert.Null(window.AdjustOption(1)); Assert.Equal(10, preferences.MouseSensitivity);
        window.Cancel(); Assert.False(window.DialogOpen); Assert.True(window.EditingOptions);
    }

    [Fact]
    public void ResolutionSelectionResetsRefreshToFirstSubmodeAndRefreshCannotCrossResolution()
    {
        var window = Window(new PlayerPreferences()); window.Select("OPTION_GROUP_1"); window.Select("OPTION_13");
        Assert.Equal(new FrontendAction("videomode"), window.AdjustOption(-1));
        Assert.Equal(Modes[0], window.SelectedVideoMode);
        Assert.Null(window.AdjustOption(-1));
        Assert.Equal(new FrontendAction("videomode"), window.AdjustOption(1)); Assert.Equal(Modes[1], window.SelectedVideoMode);
        window.Select("OPTION_14"); Assert.Equal(new FrontendAction("videomode"), window.AdjustOption(1));
        Assert.Equal(Modes[2], window.SelectedVideoMode); Assert.Null(window.AdjustOption(1));
        Assert.Equal(new FrontendAction("videomode"), window.AdjustOption(-1)); Assert.Equal(Modes[1], window.SelectedVideoMode);
    }

    [Fact]
    public void MissingDeviceCatalogAndZeroAnisotropyLimitHaveNoInventedChoices()
    {
        var preferences = new PlayerPreferences(); var window = Window(preferences);
        window.SetVideoModes([], default, 0); window.Select("OPTION_GROUP_1");
        // Разрешение/частота недоступны, режим окна остаётся доступен.
        Assert.Equal("*VIDEO_GUI_Options_A2A", window.OptionsAnimation!.LeftArrow!.Value.Surface);
        Assert.Null(window.AdjustOption(1));
        window.Back(); window.Select("OPTION_GROUP_3"); window.Select("OPTION_26"); Assert.Null(window.AdjustOption(1));
        Assert.Equal(0, preferences.Anisotropy);
    }

    [Fact]
    public void WindowBuildDoesNotMutateSourceAndFailedCatalogUpdatePreservesSelection()
    {
        var source = Data(); var window = new FrontendWindow(source, new TextLocalization([]));
        window.SetVideoModes(Modes.Reverse().Concat(Modes), Modes[2], 8); window.Open("OPTIONS");
        window.Select("OPTION_GROUP_2"); window.Back(); window.Open("OPTIONS");
        Assert.Equal("Original", source.FindAll("WINDOW").Single(node => node.Value == "OPTIONS").Find("WINDOW")!.GetValue("TEXT"));
        Assert.Throws<ArgumentException>(() => window.SetVideoModes(Modes, new VideoMode(1, 1, 1), 8));
        Assert.Throws<ArgumentOutOfRangeException>(() => window.SetVideoModes(Modes, Modes[0], -1));
        Assert.Equal(Modes[2], window.SelectedVideoMode);
    }

    [Fact]
    public void WindowsDeviceCatalogContainsCurrentModeAndValidDriverDimensions()
    {
        var modes = DisplayModes.Read(out var current);
        if (!OperatingSystem.IsWindows()) { Assert.Empty(modes); return; }
        Assert.True(current.Width > 0 && current.Height > 0, "Windows должен сообщить действующий видеорежим.");
        Assert.Contains(current, modes); Assert.All(modes, mode => Assert.True(mode.Width > 0 && mode.Height > 0 && mode.RefreshRate >= 0));
        Assert.Equal(modes.Count, modes.Distinct().Count());
    }
}
