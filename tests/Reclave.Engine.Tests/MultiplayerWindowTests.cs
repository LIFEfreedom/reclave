using System.Numerics;
using Reclave.Engine;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class MultiplayerWindowTests
{
    private static readonly Vector2 MultiplayerButton = new(
        MainMenuAnimation.MultiplayerBounds.X + MainMenuAnimation.MultiplayerBounds.Z / 2,
        MainMenuAnimation.MultiplayerBounds.Y + MainMenuAnimation.MultiplayerBounds.W / 2);

    private static Vector2 Left(int row) => new(40 + 64, 84 + 55 * row + 10);
    private static Vector2 Middle(int row) => new(238 + 94, 86 + 55 * row + 10);
    private static Vector2 Right(int row) => new(436 + 80, OptionsAnimation.ValueY(row) + 16);

    private static FrontendWindow Window(PlayerPreferences? preferences = null)
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3MainMenu *RGN 0,0,640,480
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID NewGame *RGN 258,152,128,128 *ICON_SURFACE "*VIDEO_Gui_Main_A-01" }
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID Options *RGN 165,316,128,128 *ICON_SURFACE "*VIDEO_Gui_Main_A-02" }
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID Exit *RGN 351,316,128,128 *ICON_SURFACE "*VIDEO_Gui_Main_A-03" }
            }
            *WINDOW OPTIONS { *CLASSNAME P3MenuOptions *RGN 0,0,640,480 }
            *WINDOW SELECTDIFFICULTY { *CLASSNAME P3Menu }
            """), new TextLocalization([], cp1251: false, language: RemakeStrings.English));
        window.SetPreferences(preferences ?? new PlayerPreferences());
        return window;
    }

    private static FrontendWindow MainMenu(PlayerPreferences? preferences = null)
    {
        var window = Window(preferences);
        window.Open("MENU"); window.CompleteMenuVideo(window.MenuAnimation!.Background, 0); window.Update(0);
        return window;
    }

    private static FrontendWindow Multiplayer(PlayerPreferences? preferences = null)
    {
        var window = MainMenu(preferences ?? Named("Alice"));
        Click(window, MultiplayerButton);
        Assert.Equal(FrontendWindow.MultiplayerWindow, window.Name);
        window.CompleteMenuVideo(window.OptionsAnimation!.Background, 1);
        Assert.True(window.AnimationReady);
        return window;
    }

    private static PlayerPreferences Named(string name)
    {
        var preferences = new PlayerPreferences(); preferences.SetPlayerName(name); return preferences;
    }

    private static FrontendAction? Click(FrontendWindow window, Vector2 point)
    {
        window.Hover(point);
        Assert.Null(window.Pointer(point, true));
        return window.Pointer(point, false);
    }

    [Fact]
    public void TheMultiplayerButtonOpensOnlyByMouse()
    {
        var window = MainMenu();
        // Клавиатура обходит ряды меню и нажимает выбранное — до кнопки «Мультиплеер» она не доходит.
        foreach (var (direction, horizontal) in new[] { (1, true), (1, true), (1, false), (1, true), (1, true), (-1, false), (1, false) })
        {
            window.Navigate(direction, horizontal);
            Assert.NotEqual(FrontendWindow.MultiplayerWindow, window.Name);
        }
        for (var i = 0; i < 8; i++) { window.MoveFocus(1); }
        Assert.Equal("MENU", window.Name);

        // Нажатие над кнопкой и отпускание мимо неё ничего не открывает.
        window.Pointer(MultiplayerButton, true);
        window.Pointer(new Vector2(10, 10), false);
        Assert.Equal("MENU", window.Name);

        window.Hover(MultiplayerButton);
        Assert.True(window.MenuAnimation!.MultiplayerHover);
        Assert.Null(window.Pointer(MultiplayerButton, true));
        Assert.Null(window.Pointer(MultiplayerButton, false));
        Assert.Equal(FrontendWindow.MultiplayerWindow, window.Name);
        Assert.NotNull(window.OptionsAnimation);
    }

    [Fact]
    public void TheFirstOpeningGivesThePlayerANameToSave()
    {
        var preferences = new PlayerPreferences();
        var window = MainMenu(preferences);
        Click(window, MultiplayerButton);
        Assert.NotEmpty(preferences.PlayerName);
        Assert.True(window.TakePreferencesDirty());
        Assert.False(window.TakePreferencesDirty());

        window.Open("MENU"); window.CompleteMenuVideo(window.MenuAnimation!.Background, 2);
        Click(window, MultiplayerButton);
        Assert.False(window.TakePreferencesDirty());
    }

    [Fact]
    public void HostChoosesCoopOrAnArenaModeAndMap()
    {
        var window = Multiplayer();
        Assert.Null(Click(window, Left(0)));
        Assert.Equal(FrontendWindow.MultiplayerView.Host, window.MultiplayerMode);

        Assert.Null(Click(window, Middle(0)));
        Assert.Equal(new FrontendAction("hostcoop", "new"), Click(window, Right(0)));
        // Без сохранений «Загрузить» неактивна.
        Assert.Null(Click(window, Right(1)));

        // Арена: левая колонка — цепочка «Создать», «PvP Arena» без выбора; режим — в средней.
        Assert.Null(Click(window, Middle(1)));
        Assert.Null(Click(window, Left(0)));
        Assert.Null(Click(window, Left(1)));
        Assert.Null(Click(window, Right(0)));
        Assert.Null(Click(window, Middle(1)));
        // Затем карта — тоже в средней; дуэль только для DM, Lexe только для TeamDM.
        Assert.Null(Click(window, Middle(3)));
        Assert.Equal(["Eam2", "Eam3", "Lexe"], FrontendWindow.ArenaMapsFor("TeamDM").Select(map => map.World));
        Assert.Equal(["Eam2", "Eam3", "Eam4"], FrontendWindow.ArenaMapsFor("DM").Select(map => map.World));
        Assert.Null(Click(window, Right(0)));
        Assert.Null(Click(window, Middle(1)));
        // После карты справа «Запуск»; порт по умолчанию 28000.
        Assert.Equal(new FrontendAction("hostarena", "TeamDM|Eam3|28000"), Click(window, Right(0)));
        Assert.Equal(FrontendWindow.MultiplayerView.Host, window.MultiplayerMode);

        // «Назад» снимает карту, затем режим.
        window.Cancel();
        Assert.Null(Click(window, Right(0)));
        window.Cancel();
        Assert.Null(Click(window, Middle(0)));
        Assert.Null(Click(window, Middle(2)));
        Assert.Equal(new FrontendAction("hostarena", "DM|Eam4|28000"), Click(window, Right(0)));

        // Ещё три шага назад — к «Кооператив / PvP Arena», окно остаётся открытым.
        window.Cancel(); window.Cancel(); window.Cancel();
        Assert.Equal(FrontendWindow.MultiplayerWindow, window.Name);
        Assert.Null(Click(window, Middle(0)));
        Assert.Equal(new FrontendAction("hostcoop", "new"), Click(window, Right(0)));
    }

    [Fact]
    public void TheArenaPortTakesDigitsAndIsSaved()
    {
        var preferences = Named("Alice");
        var window = Multiplayer(preferences);
        window.TakePreferencesDirty();
        Click(window, Left(0)); Click(window, Middle(1)); Click(window, Middle(0)); Click(window, Middle(0));

        // Третья строка справа — поле порта, как имя игрока: только цифры, не больше пяти.
        Assert.Null(Click(window, Right(2)));
        Assert.Equal("PORT", window.EditingField);
        for (var i = 0; i < 5; i++) { window.EraseText(); }
        foreach (var c in "7a0.0:01") { window.TypeText(c); }
        Assert.Null(window.Confirm());
        Assert.False(window.TextEditing);
        Assert.NotEmpty(window.Error);
        Assert.Equal(28000, preferences.HostPort);

        Click(window, Right(2));
        for (var i = 0; i < 5; i++) { window.EraseText(); }
        foreach (var c in "28123") { window.TypeText(c); }
        Assert.Null(window.Confirm());
        Assert.Empty(window.Error);
        Assert.Equal(28123, preferences.HostPort);
        Assert.True(window.TakePreferencesDirty());
        Assert.Equal(new FrontendAction("hostarena", "DM|Eam2|28123"), Click(window, Right(0)));

        // Неверный порт при щелчке на «Запуск» не запускает арену.
        Click(window, Right(2));
        for (var i = 0; i < 5; i++) { window.EraseText(); }
        window.TypeText('0');
        Assert.Null(Click(window, Right(0)));
        Assert.NotEmpty(window.Error);
        Assert.Equal(28123, preferences.HostPort);

        Assert.True(FrontendWindow.ValidPort("65535", out var top) && top == 65535);
        Assert.False(FrontendWindow.ValidPort("65536", out _));
        Assert.False(FrontendWindow.ValidPort("", out _));
        Assert.Equal(Reclave.Transport.LiteNetLib.LiteNetLibOptions.DefaultPort, PlayerPreferences.DefaultHostPort);

        var directory = Path.Combine(Path.GetTempPath(), "reclave-port-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "options.cfg");
            preferences.Save(path);
            Assert.Equal(28123, PlayerPreferences.Load(path).HostPort);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void JoinListsLanGamesAndSkipsAnotherVersion()
    {
        var window = Multiplayer();
        Assert.False(window.LanSearchActive);
        Click(window, Left(1));
        Assert.True(window.LanSearchActive);
        Assert.Null(Click(window, Middle(1)));

        window.SetLanGames(
        [
            new LanGame("192.168.0.5:28000", "Bob's server", "DM", "Eam2", 1, 16, true),
            new LanGame("192.168.0.6:28000", "192.168.0.6:28000", "", "", 0, 0, false),
        ], complete: true);
        Assert.Equal(new FrontendAction("join", "192.168.0.5:28000"), Click(window, Middle(1)));
        Assert.Null(Click(window, Middle(2)));
        // The first row is the «Game list» title, not a game.
        Assert.Null(Click(window, Middle(0)));

        window.Open("MENU");
        Assert.False(window.LanSearchActive);
    }

    [Fact]
    public void AHostAnsweringOverIpv4AndIpv6IsListedOnce()
    {
        var games = LanGame.WithoutDuplicates(
        [
            new LanGame("192.168.1.8:28000", "LIFEf's server", "DM", "Eam2", 1, 16, true),
            new LanGame("[fe80::3cd5:97d7:3b85:2abe%10]:28000", "LIFEf's server", "DM", "Eam2", 1, 16, true),
            // Another game of the same name on another IPv4 address stays.
            new LanGame("192.168.1.9:28000", "LIFEf's server", "DM", "Eam2", 0, 16, true),
            // A host seen over IPv6 only stays, and so does an IPv6 game on another port.
            new LanGame("[fe80::1%10]:28000", "IPv6 only", "DM", "Eam3", 1, 16, true),
            new LanGame("[fe80::3cd5:97d7:3b85:2abe%10]:28123", "LIFEf's server", "DM", "Eam2", 1, 16, true),
        ]);
        Assert.Equal(["192.168.1.8:28000", "192.168.1.9:28000", "[fe80::1%10]:28000", "[fe80::3cd5:97d7:3b85:2abe%10]:28123"],
            games.Select(game => game.Address));
    }

    [Fact]
    public void TheIpFieldTakesDigitsAndDotsAndConnectsOnEnter()
    {
        var window = Multiplayer();
        Click(window, Left(1));
        Assert.Null(Click(window, Middle(5)));
        Assert.True(window.TextEditing);
        Assert.Equal("IP", window.EditingField);

        foreach (var c in "1a9-2.168.0.1x0") { window.TypeText(c); }
        Assert.Equal("192.168.0.10", window.IpAddress);
        window.EraseText();
        Assert.Equal("192.168.0.1", window.IpAddress);

        // Клавиатура в поле не уводит фокус.
        window.MoveFocus(1);
        Assert.True(window.TextEditing);

        Assert.Equal(new FrontendAction("join", "192.168.0.1"), window.Confirm());
        Assert.False(window.TextEditing);

        Click(window, Right(5));
        Assert.True(window.TextEditing);
        foreach (var _ in "0.1") { window.EraseText(); }
        Assert.Null(window.Confirm());
        Assert.NotEmpty(window.Error);

        // Арену на другом порту находят по «IP:порт».
        Click(window, Right(5));
        foreach (var c in "0.1:28123") { window.TypeText(c); }
        Assert.Equal(new FrontendAction("join", "192.168.0.1:28123"), window.Confirm());
        Assert.True(FrontendWindow.ValidIp("192.168.0.1:1"));
        Assert.False(FrontendWindow.ValidIp("192.168.0.1:"));
        Assert.False(FrontendWindow.ValidIp("192.168.0.1:70000"));
        Assert.False(FrontendWindow.ValidIp("192.168.0:1"));
    }

    [Fact]
    public void ClickingAwayFromTheIpFieldDoesNotConnect()
    {
        var window = Multiplayer();
        Click(window, Left(1));
        Click(window, Middle(5));
        foreach (var c in "10.0.0.1") { window.TypeText(c); }
        Assert.Null(Click(window, Left(0)));
        Assert.False(window.TextEditing);
        Assert.Equal(FrontendWindow.MultiplayerView.Host, window.MultiplayerMode);
    }

    [Fact]
    public void TheNameFieldSavesACleanNameAndEscapeCancels()
    {
        var preferences = Named("Alice");
        var window = Multiplayer(preferences);
        window.TakePreferencesDirty();

        Click(window, Left(5));
        Assert.Equal("NAME", window.EditingField);
        for (var i = 0; i < 5; i++) { window.EraseText(); }
        foreach (var c in "Bob§\n Ё") { window.TypeText(c); }
        window.Cancel();
        Assert.False(window.TextEditing);
        Assert.Equal("Alice", preferences.PlayerName);
        Assert.Equal(FrontendWindow.MultiplayerWindow, window.Name);

        Click(window, Left(5));
        for (var i = 0; i < 5; i++) { window.EraseText(); }
        foreach (var c in "Bob§\n Ё") { window.TypeText(c); }
        Assert.Null(window.Confirm());
        Assert.Equal("Bob Ё", preferences.PlayerName);
        Assert.True(window.TakePreferencesDirty());

        Click(window, Left(5));
        for (var i = 0; i < 10; i++) { window.EraseText(); }
        Assert.Null(window.Confirm());
        Assert.Equal("Bob Ё", preferences.PlayerName);
        Assert.NotEmpty(window.Error);
    }

    [Fact]
    public void BackLeavesForTheMainMenuAfterTheOutro()
    {
        var window = Multiplayer();
        window.Cancel();
        var outro = window.OptionsAnimation!.Background;
        Assert.Equal("*VIDEO_GUI_Options_01B", outro.Surface);
        window.CompleteMenuVideo(outro, 3);
        Assert.Equal("MENU", window.Name);
    }

    // ReviewV10 C-6: the game was opened to others before the campaign was chosen, and stayed open when
    // the player went back to the menu instead.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GoingBackToTheMenuGivesUpTheCooperativeGame(bool closed)
    {
        var window = Multiplayer();
        window.Open("SELECTDIFFICULTY"); window.HostingCoop = true;
        Assert.True(window.HostingCoop);
        if (closed) { window.Close(); } else { window.Cancel(); Assert.Equal("MENU", window.Name); }
        Assert.False(window.HostingCoop);
    }

    // ReviewV10 C-4: while the window said «Connecting...», Esc went to the main menu and the game was
    // still joined behind it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BackDuringTheConnectionCancelsIt(bool click)
    {
        var window = Multiplayer();
        Click(window, Left(1));
        window.ShowConnecting();
        Assert.NotEmpty(window.Status);
        Click(window, Left(0));
        Assert.Equal(FrontendWindow.MultiplayerView.Join, window.MultiplayerMode);

        Assert.Equal(new FrontendAction("canceljoin"), click ? Click(window, new Vector2(320, 434)) : window.Cancel());
        Assert.Equal(FrontendWindow.MultiplayerWindow, window.Name);
        Assert.Equal("", window.Status);
        Assert.Null(window.Cancel());
        Assert.Equal("*VIDEO_GUI_Options_01B", window.OptionsAnimation!.Background.Surface);
    }

    [Fact]
    public void AFailedConnectionReopensTheJoinListWithTheReason()
    {
        var window = MainMenu(Named("Alice"));
        window.Close();
        window.ShowMultiplayerError("timeout");
        Assert.Equal(FrontendWindow.MultiplayerWindow, window.Name);
        Assert.Equal(FrontendWindow.MultiplayerView.Join, window.MultiplayerMode);
        Assert.Equal("Connection failed: timeout", window.Error);
    }
}
