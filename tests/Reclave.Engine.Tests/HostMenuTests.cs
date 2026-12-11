using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Reclave.Desktop;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// ReviewV11 I11-5: what the game does with the menu's commands that need no level and no window, and the
/// sizes its window takes. The game is made without its constructor, which opens the window; the network's
/// commands are in <see cref="HostNetworkTests"/>.
/// </summary>
public sealed class HostMenuTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("reclave-menu-").FullName;
    private readonly PlayerPreferences _preferences = new();
    private readonly SceneSettings _settings = new();
    private readonly FrontendWindow _window = new(RegistryText.Parse("*WINDOW MENU { *CLASSNAME P3MainMenu *RGN 0,0,640,480 }"),
        new TextLocalization([], cp1251: false, language: RemakeStrings.English));
    private readonly DesktopGame _game = (DesktopGame)RuntimeHelpers.GetUninitializedObject(typeof(DesktopGame));

    public HostMenuTests()
    {
        GC.SuppressFinalize(_game);
        _window.SetPreferences(_preferences);
        _window.Open("MENU");
        Set("_options", DesktopOptions.Parse([]));
        Set("_preferences", _preferences);
        Set("_preferencesPath", Path.Combine(_root, "User.cfg"));
        Set("_settings", _settings);
        Set("_frontend", _window);
        Set("_saveCatalog", new CampaignSaveCatalog(CampaignTests.Definition(), Path.Combine(_root, "install"), Path.Combine(_root, "saves")));
    }

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void ContinueWithoutAGameSavedSaysSo()
    {
        _game.FrontendCommand(new FrontendAction("continue"));
        Assert.Equal(_window.Format("§LREMAKE_NOSAVES"), _window.Error);
        Assert.Equal("MENU", _window.Name);
    }

    [Theory]
    [InlineData("new", "Light")]
    [InlineData("load", "any.sav")]
    public void AGuestStartsNoCampaign(string command, string argument)
    {
        _game.FrontendCommand(new FrontendAction(command, argument));
        Assert.Equal(_window.Format("§LREMAKE_HOSTONLY"), _window.Error);
        Assert.False(Directory.Exists(Path.Combine(_root, "saves")));
    }

    [Fact]
    public void AnOptionReachesTheFrameAtOnce()
    {
        _preferences.SetOption(18, 0);
        _preferences.SetOption(19, 0);
        _preferences.SetOption(30, 0);
        Assert.Equal((true, 1, true), (_settings.Wallmarks, _settings.CharacterShadows, _settings.Flares));
        _game.FrontendCommand(new FrontendAction("option", "18"));
        Assert.Equal((false, 1, false), (_settings.Wallmarks, _settings.CharacterShadows, _settings.Flares));
        _game.FrontendCommand(new FrontendAction("option", "19"));
        Assert.Equal(0, _settings.CharacterShadows);
        _game.FrontendCommand(new FrontendAction("option", "a page")); // No number: nothing to do.
        Assert.Equal("", _window.Error);
    }

    [Fact]
    public void OptionsAreSavedOrTheMenuSaysWhyNot()
    {
        _preferences.SetPlayerName("Alice");
        _game.FrontendCommand(new FrontendAction("saveoptions"));
        Assert.Equal("", _window.Error);
        Assert.Equal("Alice", PlayerPreferences.Load(Path.Combine(_root, "User.cfg")).PlayerName);

        Directory.CreateDirectory(Path.Combine(_root, "taken"));
        Set("_preferencesPath", Path.Combine(_root, "taken"));
        _game.FrontendCommand(new FrontendAction("saveoptions"));
        Assert.NotEqual("", _window.Error);
    }

    [Theory]
    // A window keeps its own size, whatever mode is chosen, and fits between the panels of the desktop.
    [InlineData(WindowDisplayMode.Windowed, 1280, 720, 1920, 1040, 1280, 720)]
    [InlineData(WindowDisplayMode.Windowed, 2560, 1440, 1920, 1040, 1888, 976)]
    [InlineData(WindowDisplayMode.Borderless, 1280, 720, 1920, 1080, 1920, 1080)]
    [InlineData(WindowDisplayMode.Fullscreen, 1280, 720, 1920, 1080, 800, 600)]
    public void TheWindowTakesTheSizeOfItsMode(WindowDisplayMode output, int windowWidth, int windowHeight, int displayWidth, int displayHeight, int width, int height) =>
        Assert.Equal(new Point(width, height), DesktopGame.VideoSize(new VideoMode(800, 600, 60), output, new Point(windowWidth, windowHeight),
            new DisplayModes.SdlBounds { Width = displayWidth, Height = displayHeight }));

    [Theory]
    [InlineData(null, 1920, 1080, 60)]
    [InlineData("800 600 32 75", 800, 600, 75)]
    [InlineData("800 600 32 60", 1920, 1080, 60)] // The display has no such rate.
    public void ASavedModeHoldsOnlyWhereTheDisplayHasIt(string? saved, int width, int height, int rate)
    {
        var desktop = new VideoMode(1920, 1080, 60);
        Assert.Equal(new VideoMode(width, height, rate), DesktopGame.SavedMode(saved, new VideoDisplay(0, "", desktop, [desktop, new VideoMode(800, 600, 75)])));
    }

    private void Set(string field, object value) =>
        typeof(DesktopGame).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_game, value);
}
