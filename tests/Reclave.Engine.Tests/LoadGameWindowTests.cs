using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>CMWnd_P3LoadGame (GW:10034970…100361E0): список имён, панель выбранной игры, «Удалить»/«Загрузить».</summary>
public sealed class LoadGameWindowTests
{
    private static FrontendWindow Window(params CampaignSaveEntry[] saves)
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3Menu }
            *WINDOW LOADGAME { *CLASSNAME P3Loadgame *RGN 0,0,640,480 *STYLE HIDDENFOCUS }
            *WINDOW DIALOG { *CLASSNAME MemCardDialog *RGN 0,0,640,480
                *WINDOW { *CLASSNAME DialogButton *ID Yes *RGN 245,240,50,22 *TEXT Yes }
                *WINDOW { *CLASSNAME DialogButton *ID No *RGN 370,240,50,22 *TEXT No }
            }
            """), new TextLocalization([
                new("MENU_EASY", "Easy"), new("MENU_MEDIUM", "Medium"), new("MENU_HARD", "Hard"),
                new("MENU_LEVEL", "Level:"), new("MENU_GOLD", "Gold:"), new("MENU_DATEANDTIME", "Date and time"),
                new("MENU_LASTCHALLENGE", "Last map"), new("CHALLENGE_L_M3", "3 Escort"),
                new("MENU_CONTENTLOADFAILED", "Cannot load '§p0'."), new("MENU_LOADGAME", "Load"), new("MENU_DELETEGAME", "Delete")],
                cp1251: false));
        window.SetSaves(saves);
        window.Open("LOADGAME");
        return window;
    }

    private static CampaignSaveEntry Save(string name, string path, int minutes = 0, bool original = false, bool broken = false) =>
        new(name, path, "Light", 1, 10, ModifiedUtc: DateTime.UnixEpoch.AddMinutes(minutes), Original: original, Broken: broken);

    private static void Ready(FrontendWindow window, double now = 1) => window.CompleteMenuVideo(window.LoadAnimation!.Background, now);

    private static List<string> Sounds(FrontendWindow window)
    {
        var sounds = new List<string>(); while (window.TakeSound() is { } sound) { sounds.Add(sound); }
        return sounds;
    }

    [Fact]
    public void ListShowsEachNameOnceByStrcmpWithTheNewestReadableCopy()
    {
        var window = Window(Save("beta", "b"), Save("Game", "old", 1), Save("Game", "new", 5), Save("game", "broken", 9, broken: true),
            Save("Alpha", "a", original: true));
        Assert.Equal(["Alpha", "Game", "beta"], window.LoadNames);
        Ready(window);
        window.Navigate(1, horizontal: false);
        Assert.Null(window.Confirm());
        Assert.Equal(new FrontendAction("load", "new"), window.CompleteMenuVideo(window.LoadAnimation!.Background, 2));
    }

    [Fact]
    public void VideosOpenTheWindowThenCloseItBeforeTheLoad()
    {
        var window = Window(Save("Game", "slot"));
        var load = window.LoadAnimation!;
        Assert.Equal(["*VIDEO_Gui_Load_01"], load.Videos.Select(video => video.Surface));
        Assert.False(window.AnimationReady);
        window.Navigate(1, horizontal: true); Assert.False(window.LoadDeleteFocused);
        Assert.Null(window.Confirm()); Assert.True(load.Ready); Assert.False(load.Exiting);
        Assert.Equal(["*VIDEO_Gui_Load_01", "*VIDEO_Gui_Load_01G", "*VIDEO_Gui_Load_01L", "*VIDEO_Gui_Load_01D"],
            load.Videos.Select(video => video.Surface));
        Assert.Null(window.Confirm());
        Assert.Equal(["*VIDEO_Gui_Load_01B"], load.Videos.Select(video => video.Surface));
        window.Back(); Assert.Equal("LOADGAME", window.Name);
        Assert.Equal(new FrontendAction("load", "slot"), window.Confirm());
        Assert.Contains("menu_ok", Sounds(window));
    }

    [Fact]
    public void ArrowsWrapAndScrollAWindowOfTenRows()
    {
        var saves = Enumerable.Range(0, 12).Select(i => Save("G" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture), "p" + i)).ToArray();
        var window = Window(saves); Ready(window);
        window.Navigate(-1, horizontal: false);
        Assert.Equal(11, window.LoadSelection); Assert.Equal("G11", window.LoadSelectedName);
        Assert.Contains("menu_select", Sounds(window));
        window.Navigate(1, horizontal: false); Assert.Equal(0, window.LoadSelection);
        for (var i = 0; i < 11; i++) { window.Navigate(1, horizontal: false); }
        Assert.Equal(11, window.LoadSelection);
        // Строка 9 видимого окна: верх списка — G02, щелчок по первой строке выбирает её.
        window.Hover(new Vector2(150, 160)); Assert.Equal("G02", window.LoadSelectedName);
        window.Hover(new Vector2(150, 157 + 26 * 9 + 5)); Assert.Equal("G11", window.LoadSelectedName);
    }

    [Fact]
    public void AShorterListFillsThePageFromItsTop()
    {
        // ReviewV9 C9-7: G05 to G14 on the page, the selection on its row 7; three saves go.
        var saves = Enumerable.Range(0, 15).Select(i => Save("G" + i.ToString("00", System.Globalization.CultureInfo.InvariantCulture), "p" + i)).ToArray();
        var window = Window(saves); Ready(window);
        for (var i = 0; i < 14; i++) { window.Navigate(1, horizontal: false); }
        window.Navigate(-1, horizontal: false); window.Navigate(-1, horizontal: false);
        Assert.Equal("G12", window.LoadSelectedName);

        window.SetSaves(saves[3..]);

        Assert.Equal("G14", window.LoadSelectedName);
        // The page shows ten names, G05 to G14, not G07 to G14 and two empty rows.
        window.Hover(new Vector2(150, 160)); Assert.Equal("G05", window.LoadSelectedName);
    }

    [Fact]
    public void BrokenOrMissingSaveAnswersGuiErrorAndShowsTheFailure()
    {
        var window = Window(Save("Bad", "bad", broken: true)); Ready(window); Sounds(window);
        Assert.Null(window.Confirm()); Assert.False(window.LoadAnimation!.Exiting);
        Assert.Equal(["gui_error"], Sounds(window));
        var sink = new Overlay(); window.Render(sink, 2);
        Assert.Contains(sink.Texts, text => text.Text.Contains("Cannot load 'Bad'.", StringComparison.Ordinal) && text.Position == new Vector2(390, 163));
        var empty = Window(); Ready(empty); Sounds(empty);
        Assert.Null(empty.Confirm()); empty.RequestDelete(); Assert.False(empty.DialogOpen);
        Assert.Equal(["gui_error", "gui_error"], Sounds(empty));
    }

    [Fact]
    public void DeleteAsksFirstForLocalAndInstallSaves()
    {
        var window = Window(Save("Installed", "install", original: true), Save("Mine", "mine")); Ready(window); Sounds(window);
        window.RequestDelete(); Assert.True(window.DialogOpen);
        window.Update(1); window.Navigate(-1, horizontal: true);
        Assert.Equal(new FrontendAction("delete", "Installed"), window.Confirm()); Assert.False(window.DialogOpen);
        window.Navigate(1, horizontal: false); window.Navigate(-1, horizontal: true); Assert.True(window.LoadDeleteFocused);
        Assert.Null(window.Confirm()); Assert.True(window.DialogOpen);
        window.Update(2); window.Navigate(-1, horizontal: true);
        Assert.Equal(new FrontendAction("delete", "Mine"), window.Confirm());
        window.SetSaves([Save("Installed", "install", original: true)]);
        Assert.Equal(0, window.LoadSelection); Assert.True(window.LoadAnimation!.Ready);
    }

    [Fact]
    public void MouseLoadsTheClickedRowAndReachesBothButtons()
    {
        var window = Window(Save("A", "a"), Save("B", "b")); Ready(window);
        Assert.Null(window.Pointer(new Vector2(150, 157 + 26 + 5), true));
        Assert.Null(window.Pointer(new Vector2(150, 157 + 26 + 5), false));
        Assert.Equal("B", window.LoadSelectedName); Assert.True(window.LoadAnimation!.Exiting);
        Assert.Equal(new FrontendAction("load", "b"), window.CompleteMenuVideo(window.LoadAnimation.Background, 2));
        Ready(window, 3);
        window.Pointer(new Vector2(60, 445), true); window.Pointer(new Vector2(60, 445), false);
        Assert.True(window.DialogOpen); Assert.True(window.LoadDeleteFocused);
        Assert.Null(window.Pointer(new Vector2(150, 160), true)); Assert.Equal("A", window.LoadSelectedName);
    }

    [Fact]
    public void PanelDrawsTheOriginalLinesAndCampaignPicture()
    {
        var window = Window(new CampaignSaveEntry("Game", "p", "Dark", 2, 9550, "2026-12-03", "15:37:10", 11, LastChallenge: "L_M3"));
        Ready(window);
        var sink = new Overlay(); window.Render(sink, 2);
        Assert.Contains(("§Z18Hard", new Vector2(390, 163)), sink.Texts.Select(t => (t.Text, t.Position)));
        Assert.Contains(("§Z16Last map", new Vector2(390, 180)), sink.Texts.Select(t => (t.Text, t.Position)));
        Assert.Contains(("§Z183 Escort", new Vector2(390, 195)), sink.Texts.Select(t => (t.Text, t.Position)));
        Assert.Contains(("§Z16Date and time", new Vector2(390, 250)), sink.Texts.Select(t => (t.Text, t.Position)));
        Assert.Contains(("§Z182026-12-03", new Vector2(390, 265)), sink.Texts.Select(t => (t.Text, t.Position)));
        Assert.Contains(("§Z1815:37:10", new Vector2(390, 282)), sink.Texts.Select(t => (t.Text, t.Position)));
        Assert.Contains(("§Z16Level: 12", new Vector2(390, 299)), sink.Texts.Select(t => (t.Text, t.Position)));
        Assert.Contains(("§Z16Gold: 9550", new Vector2(390, 314)), sink.Texts.Select(t => (t.Text, t.Position)));
        Assert.Contains(("*VIDEO_Gui_Load_01D", new Vector4(400, 310, 100, 140), (Vector4?)new Vector4(320, 310, 80, 140)), sink.Images);
        Assert.Contains(sink.Images, image => image.Name == "GUI_Button_A_32" && image.Bounds == new Vector4(592, 433, 32, 32));
        Assert.Contains(sink.Images, image => image.Name == "GUI_Button_B_32" && image.Bounds == new Vector4(15, 433, 32, 32));
        Assert.Contains(sink.Texts, text => text.Text == "§Z20Game" && text.Position.X == 128 + 69);
    }

    private sealed class Overlay : IOverlaySink
    {
        public float HudScale => 1;
        public List<(string Name, Vector4 Bounds, Vector4? Source)> Images { get; } = [];
        public List<(string Text, Vector2 Position)> Texts { get; } = [];
        public Vector2 SurfaceSize(string name) => new(512, 512);
        public void Image(string name, Vector4 rectangle, uint color, Vector4? source = null) => Images.Add((name, rectangle, source));
        public void AdditiveImage(string name, Vector4 rectangle, uint color, Vector4? source = null) => Images.Add((name, rectangle, source));
        public void Rectangle(Vector4 rectangle, uint color) { }
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { }
        public void Model(string name, Vector4 rectangle, float time) { }
        public float TextHeight(string font, string text, float size, float width = 600) => size;
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true) =>
            Texts.Add((text, position));
    }
}
