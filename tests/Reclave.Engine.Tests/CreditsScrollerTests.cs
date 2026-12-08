using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Formats.Videos;
using Reclave.Engine;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class CreditsScrollerTests
{
    [Fact]
    public void VideoDoesNotAdvanceAtScrollTimeAndWaitsAfterDrainedEnd()
    {
        var scroller = new CreditsScroller(RegistryText.Parse("""
            *SCROLL_BG_NAME End_Credits_01 *SCROLL_BG_IS_BINK 1
            *SCROLL_TIME 1 *SCROLL_TIME_WAIT_BEFORE 2 *SCROLL_TIME_WAIT_AFTER 2
            """), []);
        Assert.False(scroller.Update(100, false)); Assert.False(scroller.PlayMovie);
        Assert.False(scroller.Update(101, false)); Assert.False(scroller.PlayMovie);
        Assert.False(scroller.Update(105, false)); Assert.True(scroller.PlayMovie);
        Assert.False(scroller.Update(300, false));
        Assert.False(scroller.Update(301, true)); Assert.False(scroller.Update(302.9, true));
        Assert.True(scroller.Update(303, true));
    }

    [Fact]
    public void TextScrollUsesOriginalSpeedAndIncludesAllLinesBeforeExit()
    {
        var scroller = new CreditsScroller(RegistryText.Parse("""
            *SCROLL_TIME 21 *SCROLL_TIME_WAIT_BEFORE 2 *SCROLL_TIME_WAIT_AFTER 2 *SCROLL_FONT_SIZE 26
            """), Enumerable.Repeat("test", 98).ToArray());
        scroller.Update(0, false); Assert.Equal(480, scroller.TextY);
        Assert.False(scroller.Update(23, false)); Assert.Equal(0, scroller.TextY, 4);
        Assert.False(scroller.Update(134, false));
        Assert.True(scroller.Update(137, false));
    }

    [Fact]
    public void StyledLinesChangeScrollExtentRatherThanUsingTheDefaultSizeForEveryRow()
    {
        var scroller = new CreditsScroller(RegistryText.Parse("""
            *SCROLL_TIME 21 *SCROLL_TIME_WAIT_BEFORE 2 *SCROLL_TIME_WAIT_AFTER 2 *SCROLL_FONT_SIZE 26
            """), Enumerable.Repeat("§Z18small", 49).Concat(Enumerable.Repeat("§Z32heading", 2)).Concat(Enumerable.Repeat("", 47)).ToArray());
        scroller.Update(0, false);
        // Исходные размеры: 49×18 + 2×32 + 47×26 = 2168; конец = 2+21×(1+2168/480)+2.
        Assert.False(scroller.Update(119.84, false));
        Assert.True(scroller.Update(119.86, false));
    }

    [Fact]
    public void OriginalStyleChainSkipsVideoLoadsTextOnceAndReachesQuit()
    {
        var loads = 0;
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW CREDITS_MENU { *CLASSNAME P3MenuScroller *SCROLL_BG_NAME Movie *SCROLL_BG_IS_BINK 1
                *SCROLL_START_SCRIPT "stream_stop 1; stream_play \"End_Light\",\"\",1"
                *SCROLL_EXIT_SCRIPT "cg_menu \"CREDITS_PC_STARBREEZE_M\"" *SCROLL_CANCEL_SCRIPT quit }
            *WINDOW CREDITS_PC_STARBREEZE_M { *CLASSNAME P3MenuScrollerPC
                *SCROLL_EXIT_SCRIPT "cg_menu \"CREDITS_LICENCE_M\"" *SCROLL_CANCEL_SCRIPT quit }
            *WINDOW CREDITS_LICENCE_M { *CLASSNAME P3MenuScrollerUS
                *SCROLL_EXIT_SCRIPT "cg_menu \"CREDITS_COPYRIGHT_M\"" }
            *WINDOW CREDITS_COPYRIGHT_M { *CLASSNAME P3MenuScroller *SCROLL_EXIT_SCRIPT "cg_menu \"CREDITS_BINK_M\"" }
            *WINDOW CREDITS_BINK_M { *CLASSNAME P3MenuScroller *SCROLL_EXIT_SCRIPT quit }
            """), new TextLocalization([]), () => { loads++; return ["line", "", "last"]; });
        window.Open("CREDITS_MENU"); Assert.False(window.MenuMusic); Assert.True(window.CapturesInput);
        Assert.Equal("End_Light", window.CreditsMusic);
        Assert.Null(window.Confirm()); Assert.Equal("CREDITS_PC_STARBREEZE_M", window.Name);
        Assert.Equal(1, loads); Assert.Equal("End_Light", window.CreditsMusic);
        window.Confirm(); Assert.Equal("CREDITS_LICENCE_M", window.Name);
        window.Confirm(); Assert.Equal("CREDITS_COPYRIGHT_M", window.Name);
        window.Confirm(); Assert.Equal("CREDITS_BINK_M", window.Name);
        Assert.Equal(new FrontendAction("quit"), window.Confirm());
        window.Open("CREDITS_PC_STARBREEZE_M"); Assert.Equal(1, loads);
        Assert.Equal(new FrontendAction("quit"), window.Cancel());
    }

    [Fact]
    public void CampaignCancelStopsCreditsMusicAndReturnsToMenu()
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW CREDITS_LIGHT { *CLASSNAME P3MenuScroller *SCROLL_START_SCRIPT "stream_play \"End_Light\",\"\",1"
                *SCROLL_CANCEL_SCRIPT "stream_stop 1; cg_menu \"MENU\"" }
            *WINDOW MENU { *CLASSNAME P3MainMenu }
            """), new TextLocalization([]));
        window.Open("CREDITS_LIGHT"); Assert.Equal("End_Light", window.CreditsMusic);
        Assert.Null(window.Cancel()); Assert.Equal("MENU", window.Name);
        Assert.Empty(window.CreditsMusic); Assert.True(window.MenuMusic);
    }

    [Fact]
    public void UnavailableOriginalTextKeepsSkipAndCancelWorking()
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW CREDITS_PC { *CLASSNAME P3MenuScrollerPC *SCROLL_EXIT_SCRIPT "cg_menu \"CREDITS_BINK_M\"" *SCROLL_CANCEL_SCRIPT quit }
            *WINDOW CREDITS_BINK_M { *CLASSNAME P3MenuScroller *SCROLL_EXIT_SCRIPT quit }
            """), new TextLocalization([]), () => throw new InvalidDataException("unsupported"));
        window.Open("CREDITS_PC"); Assert.NotEmpty(window.Error); Assert.NotNull(window.Scroller);
        Assert.Equal(new FrontendAction("quit"), window.Cancel());
        Assert.Null(window.Confirm()); Assert.Equal("CREDITS_BINK_M", window.Name);
        Assert.Equal(new FrontendAction("quit"), window.Confirm());
    }

    [Fact]
    public void CampaignRegistryOpensCreditsOnceAfterSceneTransitionAndAllowsANewCampaign()
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW CREDITS_LIGHT { *CLASSNAME P3MenuScroller *SCROLL_CANCEL_SCRIPT "cg_menu \"MENU\"" }
            *WINDOW CREDITS_DARK { *CLASSNAME P3MenuScroller *SCROLL_CANCEL_SCRIPT "cg_menu \"MENU\"" }
            *WINDOW MENU { *CLASSNAME P3MainMenu }
            """), new TextLocalization([]));
        var registry = new ClientRegistry(); registry.Set(0, "MAINMENU_ENDCREDITS", 1); registry.Set(0, "ENDCREDITSSCENE", 9);
        registry.Set(0, "CAMPAIGNPHASE", 6); window.SynchronizeCampaignCredits(registry); Assert.Equal("", window.Name);
        registry.Set(0, "CAMPAIGNPHASE", 5); window.SynchronizeCampaignCredits(registry); Assert.Equal("CREDITS_LIGHT", window.Name);
        window.Cancel(); window.SynchronizeCampaignCredits(registry); Assert.Equal("MENU", window.Name);
        registry.Set(0, "MAINMENU_ENDCREDITS", 0); window.SynchronizeCampaignCredits(registry);
        registry.Set(0, "MAINMENU_ENDCREDITS", 2); registry.Set(0, "ENDCREDITSSCENE", 1);
        window.SynchronizeCampaignCredits(registry); Assert.Equal("CREDITS_DARK", window.Name);
    }

    [Fact]
    public void CampaignMenuEventWaitsForMapDoesNotReopenAndCreditsKeepPriority()
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3MainMenu }
            *WINDOW CREDITS_LIGHT { *CLASSNAME P3MenuScroller }
            """), new TextLocalization([]));
        var registry = new ClientRegistry(); registry.Set(0, "CAMPAIGNMENU", 1); registry.Set(0, "CAMPAIGNPHASE", 6);
        window.SynchronizeCampaignCredits(registry); Assert.Equal("", window.Name);
        registry.Set(0, "CAMPAIGNPHASE", 5); window.SynchronizeCampaignCredits(registry); Assert.Equal("MENU", window.Name);
        window.Close(); window.SynchronizeCampaignCredits(registry); Assert.Equal("", window.Name);
        registry.Set(0, "CAMPAIGNMENU", 0); window.SynchronizeCampaignCredits(registry);
        registry.Set(0, "CAMPAIGNMENU", 1); registry.Set(0, "MAINMENU_ENDCREDITS", 1); registry.Set(0, "ENDCREDITSSCENE", 9);
        window.SynchronizeCampaignCredits(registry); Assert.Equal("CREDITS_LIGHT", window.Name);
    }

    [Theory]
    // GUI_EndCredsSbz 512×384 со scale 0.8 заливает весь экран 640×480.
    [InlineData("*SCROLL_BG_SCALE_X 0.8 *SCROLL_BG_SCALE_Y 0.8", 0, 0, 640, 480, 0, 0, 512, 384)]
    [InlineData("*SCROLL_BG_CLIP 0, 0, 640, 480", 0, 0, 640, 480, 0, 0, 640, 480)]
    [InlineData("*SCROLL_BG_CLIP 100, 50, 300, 250 *SCROLL_BG_ORIGO 200,120 *SCROLL_BG_SCALE_X 2 *SCROLL_BG_SCALE_Y 0.5",
        100, 50, 200, 200, -200, -35, 400, 100)]
    public void StaticBackgroundFillsTheClippedWindowWithScaleAsTexelsPerPixel(string keys,
        float x, float y, float width, float height, float u, float v, float sourceWidth, float sourceHeight)
    {
        var scroller = new CreditsScroller(RegistryText.Parse("*SCROLL_BG_NAME GUI_EndCredsSbz " + keys), []);
        scroller.Update(0, false); var sink = new Overlay(); scroller.Render(sink, 0);
        var image = Assert.Single(sink.Images);
        Assert.Equal("GUI_EndCredsSbz", image.Name);
        Assert.Equal(new System.Numerics.Vector4(x, y, width, height), image.Bounds);
        Assert.Equal(new System.Numerics.Vector4(u, v, sourceWidth, sourceHeight), image.Source);
    }

    [Theory]
    [InlineData("*SCROLL_FONT SYSTEM", "Clairvaux")]
    [InlineData("*SCROLL_FONT_NAME SYSTEM", "Minifont2")]
    [InlineData("", "Clairvaux")]
    public void OnlyScrollFontNameChoosesTheFontLikeTheOriginal(string keys, string font)
    {
        var scroller = new CreditsScroller(RegistryText.Parse("*SCROLL_TIME_WAIT_BEFORE 0 " + keys), ["Starbreeze"]);
        scroller.Update(0, false); scroller.Update(5, false); var sink = new Overlay(); scroller.Render(sink, 0);
        Assert.Equal(font, Assert.Single(sink.Texts).Font);
    }

    [Theory]
    // Данные CREDITS_PC_STARBREEZE_*: четыре копии на 0.8, затем белая строка; общего контура нет.
    [InlineData("*SCROLL_TEXT_SHADOW UP, RIGHT, DOWN, LEFT *SCROLL_TEXT_SHADOW_THICKNESS 0.8", "0,-0.8 0.8,0 0,0.8 -0.8,0")]
    // UP присваивает, а не добавляет: названное до него пропадает.
    [InlineData("*SCROLL_TEXT_SHADOW LEFT, UP, DOWNRIGHT", "0,-1 1,1")]
    [InlineData("*SCROLL_TEXT_SHADOW ALL *SCROLL_TEXT_SHADOW_THICKNESS 2", "0,-2 2,-2 2,0 2,2 0,2 -2,2 -2,0 -2,-2")]
    [InlineData("", "")]
    public void TextShadowDrawsBlackCopiesInFlagOrderBeforeTheLine(string keys, string offsets)
    {
        var scroller = new CreditsScroller(RegistryText.Parse("*SCROLL_TIME_WAIT_BEFORE 0 *SCROLL_FADE_TIME 0 *SCROLL_OFFSET 320 "
            + "*SCROLL_FONT_COLOR 0xffffffff *SCROLL_FONT_ALIGNMENT CENTER " + keys), ["Starbreeze"]);
        scroller.Update(0, false); scroller.Update(5, false); var sink = new Overlay(); scroller.Render(sink, 0);
        var expected = offsets.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(pair => pair.Split(','))
            .Select(pair => new System.Numerics.Vector2(320 + float.Parse(pair[0], System.Globalization.CultureInfo.InvariantCulture), scroller.TextY
                + float.Parse(pair[1], System.Globalization.CultureInfo.InvariantCulture))).ToArray();
        Assert.Equal(expected.Length + 1, sink.Texts.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].X, sink.Texts[i].Position.X, 4); Assert.Equal(expected[i].Y, sink.Texts[i].Position.Y, 4);
            Assert.Equal(0xFF000000u, sink.Texts[i].Color);
        }
        Assert.Equal(new System.Numerics.Vector2(320, scroller.TextY), sink.Texts[^1].Position);
        Assert.Equal(0xFFFFFFFFu, sink.Texts[^1].Color);
        Assert.All(sink.Texts, text => { Assert.False(text.Outline); Assert.True(text.Centered); });
    }

    private sealed class Overlay : IOverlaySink
    {
        public float HudScale => 1;
        public List<(string Name, System.Numerics.Vector4 Bounds, System.Numerics.Vector4? Source)> Images { get; } = [];
        public List<(string Font, System.Numerics.Vector2 Position, uint Color, bool Centered, bool Outline)> Texts { get; } = [];
        public void Image(string name, System.Numerics.Vector4 rectangle, uint color, System.Numerics.Vector4? source = null) => Images.Add((name, rectangle, source));
        public void Rectangle(System.Numerics.Vector4 rectangle, uint color) { }
        public void Surface(string name, System.Numerics.Vector4 rectangle, uint color, float time, float fill = 1) { }
        public void Model(string name, System.Numerics.Vector4 rectangle, float time) { }
        public void Text(string font, string text, System.Numerics.Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true) => Texts.Add((font, position, color, centered, outline));
    }

    [Fact]
    public void CreditsReaderRejectsUnknownBinaryBeforeReadingAnyAddresses()
    {
        var path = Path.GetTempFileName();
        try { File.WriteAllBytes(path, [0x4D, 0x5A]); Assert.Throws<InvalidDataException>(() => CreditsText.Load(path)); }
        finally { File.Delete(path); }
    }
}
