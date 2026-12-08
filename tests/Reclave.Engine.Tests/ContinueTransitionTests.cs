using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class ContinueTransitionTests
{
    private static FrontendWindow Frontend()
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3MainMenu
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID Continue *RGN 16,40,128,128
                    *ICON_SURFACE "*VIDEO_Gui_Main_A-05" *OUTRO "*VIDEO_Gui_Main_E3" }
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID NewGame *RGN 258,152,128,128
                    *ICON_SURFACE "*VIDEO_Gui_Main_A-01" *OUTRO "*VIDEO_Gui_Main_E1" }
            }
            """), new TextLocalization([]));
        window.SetSaves([new("Game", "local-save", "Light", 1, 100)]);
        return window;
    }

    private static (CampaignWindow Window, ClientRegistry Registry) Map(int client = 0)
    {
        var definition = new CampaignDefinition(RegistryText.Parse("""
            *campaigns { *light {} }
            *locations { *town { *position 400,200 } }
            *challenges { *one { *location town } }
            *newgame_light { *CAMPAIGN light { *one "" } *CHARACTERS {} }
            """));
        var registry = new ClientRegistry(); registry.Channel(2).Add(definition.NewGame("light", 1)); registry.Touch(2);
        registry.Set(0, "WINDOW", "selectchallenge"); registry.Set(0, "CAMPAIGNPHASE", 5); registry.Set(0, "CAMPAIGNHOST", 0);
        var window = new CampaignWindow(definition, RegistryText.Parse("*WINDOW selectchallenge { *CLASSNAME P3SelectChallenge }"), new TextLocalization([]));
        window.Synchronize(registry, client); window.Update(10, registry); return (window, registry);
    }

    [Fact]
    public void ContinueOutroIgnoresEscapeAndEnterFadesBeforeDispatchingExactlyOnce()
    {
        var window = Frontend(); window.Open("MENU"); window.CompleteMenuVideo(window.MenuAnimation!.Background, 1); window.Update(1);
        window.Select("Continue"); var menu = window.MenuAnimation!; var outro = menu.Background;
        Assert.False(window.HandleCampaignBack(false, null)); Assert.Null(window.Cancel()); Assert.True(menu.Exiting);
        Assert.Null(window.Confirm()); Assert.Null(window.Update(1.2));
        Assert.InRange(menu.VideoVolume(1.2), .49f, .51f);
        var sink = new Overlay(); window.Render(sink, 1.2f);
        Assert.Contains(sink.Rectangles, item => item.Bounds == new Vector4(0, 0, 640, 480) && (item.Color >> 24) is >= 126 and <= 128);
        Assert.Null(window.CompleteMenuVideo(outro, 1.25)); Assert.True(menu.Exiting);
        Assert.Null(window.Confirm()); Assert.Null(window.Cancel()); Assert.Null(window.Update(1.39));
        Assert.Equal(new FrontendAction("continue"), window.Update(1.401));
        Assert.False(menu.Exiting); Assert.Null(window.Update(1.5));
    }

    [Fact]
    public void EscapeIsConsumedThroughoutLoadingAndMapIntroThenReturnsToMainMenu()
    {
        var frontend = Frontend();
        Assert.True(frontend.HandleCampaignBack(true, null)); Assert.Equal("", frontend.Name);
        var (map, registry) = Map();
        Assert.True(frontend.HandleCampaignBack(true, map)); Assert.Equal("", frontend.Name);
        Assert.True(frontend.HandleCampaignBack(false, map)); Assert.Equal("", frontend.Name);
        map.CompleteMapVideo(map.MapVideo!.Value);
        Assert.True(frontend.HandleCampaignBack(false, map)); Assert.Equal("MENU", frontend.Name);
        Assert.False(frontend.HandleCampaignBack(false, map)); // В открытом меню действует собственный ESC.
        frontend.Close(); registry.Set(0, "CAMPAIGNPHASE", 2); map.Synchronize(registry, 0);
        Assert.False(frontend.HandleCampaignBack(false, map)); Assert.Equal("", frontend.Name);
    }

    [Theory]
    [InlineData(0)] [InlineData(1)]
    public void EnterSkipsMapLocallyThroughFadeAndASeparateFinalFrameDecoder(int client)
    {
        var (map, registry) = Map(client); var first = map.MapVideo!.Value;
        Assert.Null(map.ConfirmCommand()); Assert.False(map.MapVideoReady);
        map.Update(10.2, registry); Assert.InRange(map.MapVideoVolume(10.2), .49f, .51f);
        var sink = new Overlay(); map.Render(registry, sink, 0);
        Assert.Contains(sink.Rectangles, item => (item.Color >> 24) is >= 126 and <= 128);
        Assert.Null(map.ConfirmCommand()); map.CompleteMapVideo(first); Assert.False(map.MapVideoReady);
        map.Update(10.39, registry); Assert.Equal(first, map.MapVideo); Assert.False(map.MapVideoSeekEnd);
        map.Update(10.401, registry); var last = map.MapVideo!.Value;
        Assert.NotEqual(first, last); Assert.True(map.MapVideoSeekEnd); Assert.False(last.Sound);
        Assert.False(map.MapVideoReady); Assert.Equal(0, map.MapVideoVolume(10.5));
        map.CompleteMapVideo(first); Assert.False(map.MapVideoReady);
        Assert.Null(map.ConfirmCommand()); Assert.Null(map.Update(10.6, registry)); Assert.Equal(last, map.MapVideo);
        map.CompleteMapVideo(last); Assert.True(map.MapVideoReady);
        Assert.Null(map.Update(11, registry)); // Пропуск не запускает миссию и не посылает серверную команду.
    }

    [Fact]
    public void MapWorldChangeResetsSkipAndRejectsOldCompletion()
    {
        var (map, registry) = Map(); map.ConfirmCommand(); map.Update(10.5, registry); var old = map.MapVideo!.Value;
        map.Synchronize(registry, 0, worldNumber: 1); Assert.False(map.MapVideoSeekEnd); Assert.False(map.MapVideoReady);
        Assert.Equal(1, map.MapVideoVolume(11)); map.CompleteMapVideo(old); Assert.False(map.MapVideoReady);
        map.CompleteMapVideo(map.MapVideo!.Value); Assert.True(map.MapVideoReady);
    }

    private sealed class Overlay : IOverlaySink
    {
        public float HudScale => 1;
        public List<(Vector4 Bounds, uint Color)> Rectangles { get; } = [];
        public void Rectangle(Vector4 rectangle, uint color) => Rectangles.Add((rectangle, color));
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { }
        public void Model(string name, Vector4 rectangle, float time) { }
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600,
            bool centered = true, bool outline = true) { }
    }
}
