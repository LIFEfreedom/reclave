using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Reclave.Desktop;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class FrontendWindowTests
{
    private static FrontendWindow Cinema() => new(RegistryText.Parse("""
        *WINDOW INTRO { *CLASSNAME P3Intro }
        *WINDOW LOGO { *CLASSNAME P3EnclaveLogo }
        *WINDOW MENU { *CLASSNAME P3MainMenu }
        """), new TextLocalization([]));

    [Fact]
    public void IntroDrainsBothFilmsThenLogoLoopsUntilConfirmation()
    {
        var window = Cinema(); window.Open("INTRO");
        Assert.True(window.CapturesInput); Assert.False(window.MenuMusic); Assert.Equal("Swing_logo", window.Scroller!.Movie);
        window.Update(1, false); window.Update(100, false); Assert.Equal("Swing_logo", window.Scroller.Movie);
        window.Update(101, true); Assert.Equal("SBZ", window.Scroller.Movie);
        window.Update(102, false); window.Update(103, true);
        Assert.Equal("LOGO", window.Name); Assert.Equal("Gui_Logo_01", window.Scroller!.Movie); Assert.False(window.MovieLoop);
        window.Update(104, false); window.Update(105, true);
        Assert.Equal("Gui_Logo_02", window.Scroller!.Movie); Assert.True(window.MovieLoop);
        window.Update(106, false); window.Update(1000, false); Assert.Equal("LOGO", window.Name);
        window.Confirm(); Assert.Equal("MENU", window.Name); Assert.Null(window.Scroller); Assert.True(window.MenuMusic);
    }

    [Fact]
    public void IntroSkipAdvancesOneFilmAndMenuIdleRestartsLogoAfterThirtySecondsWithoutInput()
    {
        var window = Cinema(); window.Open("INTRO"); window.Confirm(); Assert.Equal("SBZ", window.Scroller!.Movie);
        window.Cancel(); Assert.Equal("LOGO", window.Name); window.Cancel(); Assert.Equal("MENU", window.Name);
        window.CompleteMenuVideo(window.MenuAnimation!.Background, 10);
        window.Update(10); window.Update(40); Assert.Equal("MENU", window.Name);
        window.Activity(40); window.Update(69.99); Assert.Equal("MENU", window.Name);
        window.Update(70.01); Assert.Equal("LOGO", window.Name); Assert.Equal("Gui_Logo_01", window.Scroller!.Movie);
        window.Confirm(); window.CompleteMenuVideo(window.MenuAnimation!.Background, 80); window.Update(80); window.Update(110); Assert.Equal("MENU", window.Name);
        window.Update(110.01); Assert.Equal("LOGO", window.Name);
    }

    [Fact]
    public void MenuPreservesOriginalVideoSurfacesWithoutMutatingWindowData()
    {
        var data = RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3MainMenu *RGN 0,0,640,480
                *WINDOW { *CLASSNAME P3MainMenuIconButton *RGN 1,2,3,4 *ICON_SURFACE "*VIDEO_Gui_Main_A-01" }
                *WINDOW { *CLASSNAME P3MainMenuIconButton *RGN 1,2,3,4 *ICON_SURFACE "*VIDEO_Gui_Main_A-01" }
            }
            *WINDOW OPTIONS { *CLASSNAME P3Menu }
            """);
        var before = data.FindAll("WINDOW").Select(w => w.GetValue("ICON_SURFACE")).ToArray();
        var frontend = new FrontendWindow(data, new TextLocalization(new Dictionary<string, string>()));
        frontend.Open("MENU"); Assert.Equal("*VIDEO_Gui_MainA01", Assert.Single(frontend.MenuAnimation!.Videos).Surface);
        frontend.Open("OPTIONS"); Assert.Null(frontend.MenuAnimation);
        frontend.Open("MENU"); Assert.Single(frontend.MenuAnimation!.Videos);
        Assert.Equal(before, data.FindAll("WINDOW").Select(w => w.GetValue("ICON_SURFACE")));
        Assert.All(data.FindAll("WINDOW"), w => Assert.Null(w.GetValue("COLOR_BG")));
    }

    [Fact]
    public void MainMenuWaitsForBackgroundPlaysHoverLeaveAndGlowAndDispatchesOneOutro()
    {
        var data = RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3MainMenu
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID NewGame *RGN 10,10,128,128
                    *ICON_SURFACE "*VIDEO_Gui_Main_A-01" *OUTRO "*VIDEO_Gui_Main_E1" *SCRIPT_PRESSED "cg_menu OPTIONS" }
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID Options *RGN 200,10,128,128
                    *ICON_SURFACE "*VIDEO_Gui_Main_A-02" *OUTRO "*VIDEO_Gui_Main_E4" *SCRIPT_PRESSED "cg_menu OPTIONS" }
            }
            *WINDOW OPTIONS { *CLASSNAME P3Menu }
            """);
        var window = new FrontendWindow(data, new TextLocalization([])); window.Open("MENU");
        var menu = window.MenuAnimation!;
        window.Hover(new Vector2(20, 20)); Assert.Single(menu.Videos);
        Assert.Null(window.Select("NewGame")); Assert.False(menu.Exiting);
        window.Update(100); Assert.Equal("MENU", window.Name);
        window.CompleteMenuVideo(menu.Background, 100); Assert.True(menu.Ready);
        window.Hover(new Vector2(20, 20));
        var first = menu.Videos.Single(v => v.Surface == "*VIDEO_Gui_Main_A-01");
        window.CompleteMenuVideo(first, 101);
        Assert.Contains(menu.Videos, v => v.Surface == "*VIDEO_Gui_Main_A-01G" && v.Loop);
        Assert.Contains(first, menu.Videos);
        window.Hover(new Vector2(210, 20));
        var leave = menu.Videos.Single(v => v.Surface == "*VIDEO_Gui_Main_A-01C");
        window.CompleteMenuVideo(leave, 102); Assert.DoesNotContain(menu.Videos, v => v.Surface.Contains("-01"));
        Assert.Null(window.Select("Options")); Assert.True(menu.Exiting); Assert.False(menu.Ready);
        Assert.Equal("*VIDEO_Gui_Main_E4", Assert.Single(menu.Videos).Surface);
        window.Cancel(); window.Select("NewGame"); Assert.Equal("MENU", window.Name); Assert.Equal("*VIDEO_Gui_Main_E4", menu.Background.Surface);
        window.CompleteMenuVideo(menu.Background, 103); Assert.Equal("OPTIONS", window.Name); Assert.Null(window.MenuAnimation);
        window.CompleteMenuVideo(first, 104); Assert.Equal("OPTIONS", window.Name);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void MainMenuDefaultsToContinueWithSavesAndNewGameWithoutSaves(bool hasSaves, bool fromLogo)
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW LOGO { *CLASSNAME P3EnclaveLogo }
            *WINDOW MENU { *CLASSNAME P3MainMenu
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID Options *RGN 200,10,128,128
                    *ICON_SURFACE "*VIDEO_Gui_Main_A-02" *OUTRO "*VIDEO_Gui_Main_E4" }
                *WINDOW { *CLASSNAME P3MainMenuIconButton *RGN 10,10,128,128
                    *ICON_SURFACE "*VIDEO_Gui_Main_A-01" *OUTRO "*VIDEO_Gui_Main_E1" *SCRIPT_PRESSED "cg_menu SELECTDIFFICULTY" }
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID Continue *RGN 400,10,128,128
                    *ICON_SURFACE "*VIDEO_Gui_Main_A-05" *OUTRO "*VIDEO_Gui_Main_E3" }
            }
            *WINDOW SELECTDIFFICULTY { *CLASSNAME P3SelectDifficulty }
            """), new TextLocalization([]));
        window.SetSaves(hasSaves ? [new("Game", "remake-save", "Light", 1, 100)] : []);
        window.Open(fromLogo ? "LOGO" : "MENU");
        if (fromLogo) { window.Confirm(); }
        var menu = window.MenuAnimation!;
        Assert.Null(window.Confirm()); Assert.False(menu.Exiting);
        window.CompleteMenuVideo(menu.Background, 1);
        var icon = hasSaves ? "*VIDEO_Gui_Main_A-05" : "*VIDEO_Gui_Main_A-01";
        Assert.Contains(menu.Videos, video => video.Surface == icon);
        var sounds = new List<string>(); while (window.TakeSound() is { } sound) { sounds.Add(sound); }
        Assert.Equal(1, sounds.Count(sound => sound == "menu_select"));
        Assert.Null(window.Confirm()); Assert.True(menu.Exiting);
        Assert.Equal(hasSaves ? "*VIDEO_Gui_Main_E3" : "*VIDEO_Gui_Main_E1", menu.Background.Surface);
        var action = window.CompleteMenuVideo(menu.Background, 2);
        if (hasSaves) { Assert.Equal(new FrontendAction("continue"), action); }
        else { Assert.Null(action); Assert.Equal("SELECTDIFFICULTY", window.Name); }
    }

    [Fact]
    public void MenuWithoutSavesRejectsContinueBeforeOutroAndKeepsInputAvailable()
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3MainMenu
                *WINDOW { *CLASSNAME P3MainMenuIconButton *ID Continue *RGN 1,2,128,128
                    *ICON_SURFACE "*VIDEO_Gui_Main_A-05" *OUTRO "*VIDEO_Gui_Main_E3" }
            }
            """), new TextLocalization([]));
        window.Open("MENU"); window.CompleteMenuVideo(window.MenuAnimation!.Background, 1);
        Assert.Null(window.Select("Continue")); Assert.False(window.MenuAnimation.Exiting); Assert.True(window.MenuAnimation.Ready);
        Assert.NotEmpty(window.Error);
        var sounds = new List<string>(); while (window.TakeSound() is { } sound) { sounds.Add(sound); }
        Assert.Contains("gui_error", sounds); Assert.DoesNotContain("menu_ok", sounds);
    }

    [Fact]
    public void ExitDialogDefaultsToNoBlocksEarlyInputAndKeepsTheSameMenuAndIdleDeadline()
    {
        var window = ExitMenu(); window.Open("MENU");
        var menu = window.MenuAnimation!; window.CompleteMenuVideo(menu.Background, 10); window.Update(10);
        window.Select("Exit"); Assert.True(window.DialogOpen); Assert.Equal("DIALOG", window.ActiveWindow);
        Assert.Equal("No", window.DialogFocus); Assert.False(window.DialogReady);
        Assert.Null(window.Select("Yes")); Assert.Null(window.Confirm()); Assert.True(window.DialogOpen);
        window.Update(10.19); window.Hover(new Vector2(250, 245)); Assert.False(window.DialogReady); Assert.Equal("No", window.DialogFocus);
        window.Update(10.21); Assert.True(window.DialogReady);
        window.Hover(new Vector2(250, 245)); Assert.Equal("Yes", window.DialogFocus);
        window.Hover(new Vector2(500, 400)); Assert.Equal("Yes", window.DialogFocus);
        window.Hover(new Vector2(390, 245)); Assert.Equal("No", window.DialogFocus);
        var videos = menu.Videos.ToArray();
        window.Hover(new Vector2(500, 400)); window.Update(100);
        Assert.Equal(videos, menu.Videos); Assert.Same(menu, window.MenuAnimation);
        Assert.Equal("MENU", window.Name); Assert.True(window.DialogOpen); Assert.True(window.DialogReady);
        window.Confirm(); Assert.False(window.DialogOpen); Assert.Same(menu, window.MenuAnimation);
        window.Update(130); Assert.Equal("MENU", window.Name);
        window.Update(130.01); Assert.Equal("LOGO", window.Name);
    }

    [Fact]
    public void ExitDialogYesReturnsCreditsDirectlyWithoutE5AndCancelConsumesTheModalPointer()
    {
        var window = ExitMenu(); window.Open("MENU"); window.CompleteMenuVideo(window.MenuAnimation!.Background, 1); window.Update(1);
        window.Select("Exit"); window.Cancel(); Assert.False(window.DialogOpen);
        Assert.Equal("MENU", window.Name); Assert.False(window.MenuAnimation.Exiting);
        window.Select("Exit"); window.Update(1.25);
        window.Pointer(new Vector2(250, 245), true); window.Cancel();
        Assert.Null(window.Pointer(new Vector2(250, 245), false)); Assert.False(window.MenuAnimation.Exiting);
        window.Select("Exit"); window.Update(1.5);
        window.MoveFocus(1); Assert.Equal("Yes", window.DialogFocus);
        Assert.Equal(new FrontendAction("credits", "CREDITS_MENU"), window.Confirm());
        Assert.False(window.DialogOpen); Assert.False(window.MenuAnimation.Exiting);
        Assert.DoesNotContain(window.MenuAnimation.Videos, v => v.Surface == "*VIDEO_Gui_Main_E5");
    }

    private static FrontendWindow ExitMenu() => new(RegistryText.Parse("""
        *WINDOW MENU { *CLASSNAME P3MainMenu
            *WINDOW { *CLASSNAME P3MainMenuIconButton *ID Exit *RGN 351,316,128,128
                *ICON_SURFACE "*VIDEO_Gui_Main_A-03" *OUTRO "*VIDEO_Gui_Main_E5" *SCRIPT_PRESSED "cg_menu CREDITS_MENU" }
        }
        *WINDOW DIALOG { *CLASSNAME MemCardDialog *RGN 0,0,640,480
            *WINDOW { *CLASSNAME DialogButton *ID Yes *RGN 245,240,50,22 *TEXT Yes }
            *WINDOW { *CLASSNAME DialogButton *ID No *RGN 370,240,50,22 *TEXT No }
        }
        *WINDOW LOGO { *CLASSNAME P3EnclaveLogo }
        """), new TextLocalization([]));

    [Fact]
    public void DialogArrowsUseHorizontalAxisAndTabStillCyclesButtons()
    {
        var window = ExitMenu(); window.Open("MENU"); window.CompleteMenuVideo(window.MenuAnimation!.Background, 1); window.Update(1);
        window.Select("Exit"); window.Navigate(-1, horizontal: true); Assert.Equal("No", window.DialogFocus);
        window.Update(1.25);
        window.Navigate(-1, horizontal: false); window.Navigate(1, horizontal: false); Assert.Equal("No", window.DialogFocus);
        window.Navigate(-1, horizontal: true); Assert.Equal("Yes", window.DialogFocus);
        window.Navigate(1, horizontal: true); Assert.Equal("No", window.DialogFocus);
        window.MoveFocus(1); Assert.Equal("Yes", window.DialogFocus);
        Assert.Equal(new FrontendAction("credits", "CREDITS_MENU"), window.Confirm());
    }

    [Fact]
    public void NewGameSelectsDifficultyEditsNameAndReturnsTypedCampaignAction()
    {
        var frontend = Window();
        // Мера Clairvaux: «§Z22» и по 30 пикселей на символ, предел 120 — не больше пяти символов.
        frontend.MeasureName = name => (name.Length - 4) * 30f;
        frontend.Open("MENU");
        Click(frontend, 20, 20); Assert.Equal("SELECTDIFFICULTY", frontend.Name);
        var difficulty = frontend.DifficultyAnimation!;
        Assert.Equal(["*VIDEO_GUI_Difficulty_1"], frontend.MenuVideos.Select(video => video.Surface));
        // GW:10047640: вход не даёт выбрать, Enter перематывает его к последнему кадру.
        Assert.Null(frontend.Select("HARD")); Assert.Equal(1, frontend.Difficulty);
        Assert.Null(frontend.Confirm()); Assert.True(difficulty.Ready); Assert.True(difficulty.Background.SeekEnd);
        Assert.Equal("MEDIUM", frontend.Focus);
        Assert.Contains(frontend.MenuVideos, video => video.Surface == "*VIDEO_GUI_Diff_focus3");
        var drawing = new Drawing(); frontend.Render(drawing, 1);
        Assert.Contains(drawing.Images, image => image.Name == "*VIDEO_GUI_Diff_focus2" && image.Bounds == new Vector4(213, 220, 256, 64));
        Assert.Equal(3, drawing.Texts.Count);
        Sounds(frontend);
        frontend.Navigate(1, horizontal: false); Assert.Equal("HARD", frontend.Focus); Assert.Equal(["menu_select"], Sounds(frontend));
        frontend.Navigate(1, horizontal: true); Assert.Equal("HARD", frontend.Focus);
        Assert.Null(frontend.Confirm()); Assert.Equal(2, frontend.Difficulty); Assert.True(difficulty.Exiting);
        Assert.Equal("*VIDEO_GUI_Difficulty_2", Assert.Single(frontend.MenuVideos).Surface);
        Assert.Null(frontend.CompleteMenuVideo(difficulty.Background, 1)); Assert.Equal("NEWGAME", frontend.Name);

        var game = frontend.NewGameAnimation!;
        Assert.Equal("*VIDEO_Gui_NewTp_01", Assert.Single(frontend.MenuVideos).Surface);
        frontend.TypeText('x'); Assert.Equal("Game", frontend.SaveName);
        frontend.CompleteMenuVideo(game.Background, 2); Assert.Equal(NewGameAnimation.Stage.Typing, game.Current);
        // Панель: TPKC 4 очищает, 5 не принимает пустое имя, 2 — пробел (не первым), 1 — символ, 3 — стирает.
        frontend.Select("EDIT_4"); frontend.Select("EDIT_5"); Assert.Equal(NewGameAnimation.Stage.Typing, game.Current);
        Assert.Equal(["menu_ok", "menu_ok", "gui_error"], Sounds(frontend));
        frontend.Select("EDIT_2"); Assert.Equal("", frontend.SaveName);
        frontend.Select("KEY_A"); frontend.Select("KEY_1"); frontend.Select("EDIT_2"); frontend.Select("KEY_B");
        frontend.Select("EDIT_3"); Assert.Equal("A1 ", frontend.SaveName);
        Assert.Equal(4, frontend.MenuVideos.Count(video => video.Surface.StartsWith("*VIDEO_GUI_Particle_0", StringComparison.Ordinal)));
        // Клавиатура сохраняет регистр; символ ставит фокус на свою клавишу.
        frontend.TypeText('e'); Assert.Equal("A1 e", frontend.SaveName); Assert.Equal("KEY_E", frontend.Focus);
        drawing = new Drawing(); frontend.Render(drawing, 1);
        Assert.Contains(drawing.Images, image => image.Name == "*VIDEO_Gui_NewTP_F1" && image.Bounds == new Vector4(341, 79, 64, 64));
        Assert.Contains(drawing.Texts, line => line.Text == "§Z22A1 e" && line.At == new Vector2(320, 364));
        // Подписаны все девять клавиш окна, и четыре плашки управления тоже (Р15), плюс имя и подсказка.
        Assert.Equal(11, drawing.Texts.Count);
        Assert.Contains(drawing.Texts, line => line.At.X == 536);
        Assert.Contains(drawing.Images, image => image.Name == "*VIDEO_GUI_Particle_01" && image.Bounds == new Vector4(301, 39, 128, 256));
        Sounds(frontend);
        frontend.Navigate(1, horizontal: false); Assert.Equal("KEY_M", frontend.Focus); Assert.Equal(["menu_select"], Sounds(frontend));
        frontend.TypeText('\b'); Assert.Equal("A1 ", frontend.SaveName);
        frontend.TypeText('\x7f'); frontend.TypeText(' '); Assert.Equal("", frontend.SaveName);
        foreach (var c in "Run 2x!") { frontend.TypeText(c); }
        Assert.Equal("Run 2", frontend.SaveName);

        // Выбор кампании в том же окне: Тьма закрыта — ролики с клеткой и gui_error.
        Assert.Null(frontend.Confirm()); Assert.Equal(NewGameAnimation.Stage.CampaignIntro, game.Current);
        Assert.Equal("*VIDEO_GUI_ESDL_01", Assert.Single(frontend.MenuVideos).Surface);
        frontend.CompleteMenuVideo(game.Background, 3);
        Assert.Equal("*VIDEO_Gui_NewES_Light", game.Side!.Value.Surface); Assert.Contains("guilight", Sounds(frontend));
        frontend.CompleteMenuVideo(game.Side.Value, 3); Assert.Equal(new MenuVideo("*VIDEO_Gui_NewES_LightG", game.Side!.Value.Version, Loop: true), game.Side!.Value);
        drawing = new Drawing(); frontend.Render(drawing, 3);
        Assert.Contains(drawing.Images, image => image.Name == "*VIDEO_Gui_NewES_LightG" && image.Bounds == new Vector4(0, 0, 320, 480));
        frontend.Navigate(1, horizontal: true); Assert.True(game.SideDark); Assert.Equal("*VIDEO_GUI_ESDL_Dark", game.Side.Value.Surface);
        Assert.Equal(["menu_select", "guidark"], Sounds(frontend));
        frontend.Update(4); Assert.Null(frontend.Confirm()); Assert.False(game.Leaving); Assert.Equal(["gui_error"], Sounds(frontend));
        // Секрет imevil открывает Тьму лишь в этом окне и начинает выбор заново.
        foreach (var c in "imevil") { frontend.TypeText(c); }
        Assert.Equal("*VIDEO_Gui_NewES_01", Assert.Single(frontend.MenuVideos).Surface);
        Assert.False(frontend.DarkCampaignUnlocked); Assert.True(frontend.DarkCampaignAllowed);
        frontend.CompleteMenuVideo(game.Background, 4); frontend.Navigate(1, horizontal: true);
        Assert.Equal("*VIDEO_Gui_NewES_Dark", game.Side!.Value.Surface);
        Assert.Null(frontend.Confirm()); Assert.True(game.Leaving); Assert.False(frontend.AnimationReady);
        Assert.Null(frontend.Update(4.3)); Assert.Equal(0.75f, game.FadeAlpha(4.3), 3);
        Assert.Equal(new FrontendAction("new", "Dark"), frontend.Update(4.5));
    }

    [Fact]
    public void NewGameProposesAFreeNameAndAsksBeforeOverwritingOne()
    {
        var frontend = Window();
        frontend.SetSaves([new("Game", "a", "Light", 1, 0), new("game1", "b", "Light", 1, 0, Original: true)]);
        frontend.Open("SELECTDIFFICULTY"); var difficulty = frontend.DifficultyAnimation!;
        frontend.CompleteMenuVideo(difficulty.Background, 1); frontend.Select("EASY");
        frontend.CompleteMenuVideo(difficulty.Background, 2);
        // GW:1003AC30: Game, Game1… пока такое имя уже есть (без учёта регистра).
        Assert.Equal("Game2", frontend.SaveName);
        var game = frontend.NewGameAnimation!; frontend.CompleteMenuVideo(game.Background, 3);
        frontend.Select("EDIT_3"); frontend.Select("EDIT_3"); frontend.Select("EDIT_3");
        frontend.Select("KEY_M"); frontend.Select("KEY_E"); Assert.Equal("GaME", frontend.SaveName);
        // GW:1003B630: занятое имя — DIALOG §LMENU_NEWGAME_GAMEEXISTS с фокусом на «Нет».
        frontend.Select("EDIT_5");
        Assert.True(frontend.DialogOpen); Assert.Equal(NewGameAnimation.Stage.Typing, game.Current);
        frontend.Update(1); frontend.Cancel(); Assert.False(frontend.DialogOpen); Assert.Equal(NewGameAnimation.Stage.Typing, game.Current);
        frontend.Select("EDIT_5"); frontend.Update(2); frontend.Navigate(-1, horizontal: true);
        Assert.Null(frontend.Confirm()); Assert.False(frontend.DialogOpen); Assert.Equal(NewGameAnimation.Stage.CampaignIntro, game.Current);
        frontend.CompleteMenuVideo(game.Background, 3);
        Assert.Null(frontend.Select("CAMPAIGN_LIGHT"));
        Assert.Equal(new FrontendAction("new", "Light"), frontend.Update(2.5));
    }

    [Fact]
    public void TheMenuReadsTheSavesAgainHoweverItIsReached()
    {
        // ReviewV10 C-3: после титров и отмены кооператива список оставался прежним, и новая игра молча
        // перезаписывала сохранение, сделанное за это время.
        var frontend = Window(); IReadOnlyList<CampaignSaveEntry> disk = [];
        frontend.RefreshSaves = () => frontend.SetSaves(disk);
        frontend.Open("MENU"); Assert.False(frontend.HasLoadableSave);
        disk = [new("Game", "played", "Light", 1, 0)];
        frontend.Close(); frontend.Open("MENU"); Assert.True(frontend.HasLoadableSave);
        frontend.Open("SELECTDIFFICULTY"); var difficulty = frontend.DifficultyAnimation!;
        frontend.CompleteMenuVideo(difficulty.Background, 1); frontend.Select("EASY");
        frontend.CompleteMenuVideo(difficulty.Background, 2);
        Assert.Equal("Game1", frontend.SaveName);
        disk = [.. disk, new("Other", "later", "Light", 1, 0)];
        frontend.Open("LOADGAME");
        frontend.CompleteMenuVideo(frontend.LoadAnimation!.Background, 3); frontend.Navigate(1, horizontal: false);
        Assert.Null(frontend.Confirm());
        Assert.Equal(new FrontendAction("load", "later"), frontend.CompleteMenuVideo(frontend.LoadAnimation.Background, 4));
    }

    [Fact]
    public void ANewGameNeverTakesANameThatAppearedSinceTheMenuWasOpened()
    {
        var frontend = Window(); IReadOnlyList<CampaignSaveEntry> disk = [];
        frontend.RefreshSaves = () => frontend.SetSaves(disk);
        frontend.Open("SELECTDIFFICULTY"); var difficulty = frontend.DifficultyAnimation!;
        frontend.CompleteMenuVideo(difficulty.Background, 1); frontend.Select("EASY");
        // Имя по умолчанию выбирается по каталогу на этот миг, а не на миг открытия окна.
        disk = [new("Game", "first", "Light", 1, 0)];
        frontend.CompleteMenuVideo(difficulty.Background, 2); Assert.Equal("Game1", frontend.SaveName);
        var game = frontend.NewGameAnimation!; frontend.CompleteMenuVideo(game.Background, 3);
        // То же с «Готово»: игра появилась, пока окно имени было открыто.
        disk = [.. disk, new("Game1", "second", "Light", 1, 0)];
        frontend.Select("EDIT_5");
        Assert.True(frontend.DialogOpen); Assert.Equal(NewGameAnimation.Stage.Typing, game.Current);
    }

    [Fact]
    public void AGameThatTookTheNameDuringTheChoiceOfTheSideIsAskedAboutToo()
    {
        // X-10: имя проверялось на «Готово», а запись шла после выбора стороны: второй экземпляр игры за это
        // время мог занять имя, и новая игра молча затирала его сохранение.
        var frontend = Window(); IReadOnlyList<CampaignSaveEntry> disk = [];
        frontend.RefreshSaves = () => frontend.SetSaves(disk);
        frontend.Open("SELECTDIFFICULTY"); var difficulty = frontend.DifficultyAnimation!;
        frontend.CompleteMenuVideo(difficulty.Background, 1); frontend.Select("EASY");
        frontend.CompleteMenuVideo(difficulty.Background, 2); Assert.Equal("Game", frontend.SaveName);
        var game = frontend.NewGameAnimation!; frontend.CompleteMenuVideo(game.Background, 3);
        frontend.Select("EDIT_5"); frontend.CompleteMenuVideo(game.Background, 3);
        Assert.Equal(NewGameAnimation.Stage.Campaign, game.Current);
        foreach (var c in "imevil") { frontend.TypeText(c); }
        frontend.CompleteMenuVideo(game.Background, 3);
        disk = [new("Game", "other", "Light", 1, 0)];
        frontend.Update(4); frontend.Select("CAMPAIGN_DARK");
        Assert.Null(frontend.Update(4.5)); Assert.True(frontend.DialogOpen);
        // «Нет» оставляет на выборе стороны, игра не начинается.
        frontend.Cancel(); Assert.False(frontend.DialogOpen); Assert.Null(frontend.Update(5));
        Assert.Equal(NewGameAnimation.Stage.Campaign, game.Current);
        // «Да» начинает игру той стороны, о которой спросили, и второй раз не спрашивает.
        frontend.Select("CAMPAIGN_DARK"); Assert.Null(frontend.Update(5.5)); Assert.True(frontend.DialogOpen);
        frontend.Update(6); frontend.Navigate(-1, horizontal: true);
        Assert.Equal(new FrontendAction("new", "Dark"), frontend.Confirm());
        frontend.Select("CAMPAIGN_DARK"); Assert.Equal(new FrontendAction("new", "Dark"), frontend.Update(7));
    }

    [Fact]
    public void TheMultiplayerWindowReadsTheSavesAgain()
    {
        // X-9: туда возвращает отмена кооператива.
        var frontend = Window(); var read = 0;
        frontend.RefreshSaves = () => read++;
        frontend.Open("MENU"); Assert.Equal(1, read);
        frontend.Open(FrontendWindow.MultiplayerWindow); Assert.Equal(2, read);
    }

    [Fact]
    public void NewGameBackKeepsTheNameAndMouseChoosesDifficultyAndSide()
    {
        var frontend = Window();
        // GW:10047640: «Назад» уходит в MENU и во время входа.
        frontend.Open("SELECTDIFFICULTY"); frontend.Cancel(); Assert.Equal("MENU", frontend.Name);
        frontend.Open("SELECTDIFFICULTY"); var difficulty = frontend.DifficultyAnimation!;
        frontend.CompleteMenuVideo(difficulty.Background, 1);
        frontend.Hover(new Vector2(300, 300)); Assert.Equal("HARD", frontend.Focus);
        frontend.Hover(new Vector2(5, 5)); Assert.Equal("HARD", frontend.Focus);
        // Нажатие плашки сразу выбирает её (Р15); Enter на выходе сразу открывает NEWGAME.
        Click(frontend, 300, 180); Assert.Equal(0, frontend.Difficulty); Assert.True(difficulty.Exiting);
        Assert.Null(frontend.Confirm()); Assert.Equal("NEWGAME", frontend.Name);
        var game = frontend.NewGameAnimation!;
        frontend.Cancel(); Assert.Same(game, frontend.NewGameAnimation);
        frontend.CompleteMenuVideo(game.Background, 2);
        frontend.TypeText('Z'); Assert.Equal("GameZ", frontend.SaveName);
        Assert.Null(frontend.Confirm()); frontend.CompleteMenuVideo(game.Background, 3);
        frontend.Hover(new Vector2(500, 240)); Assert.True(game.SideDark);
        // Выбор кампании возвращает к вводу имени (оригинал открывает NEWGAME заново), имя ремейк сохраняет.
        frontend.Cancel(); Assert.Equal("NEWGAME", frontend.Name); Assert.NotSame(game, frontend.NewGameAnimation);
        Assert.Equal("GameZ", frontend.SaveName);
        game = frontend.NewGameAnimation!; frontend.CompleteMenuVideo(game.Background, 4);
        Assert.Null(frontend.Confirm()); frontend.CompleteMenuVideo(game.Background, 5);
        frontend.Update(6); Click(frontend, 100, 240); Assert.True(game.Leaving); Assert.False(game.SideDark);
        Assert.Equal(new FrontendAction("new", "Light"), frontend.Update(6.5));
        frontend.Open("NEWGAME"); frontend.CompleteMenuVideo(frontend.NewGameAnimation!.Background, 7);
        frontend.Cancel(); Assert.Equal("SELECTDIFFICULTY", frontend.Name);
    }

    [Fact]
    public void LoadListUsesCatalogPathsAndBackReturnsToPauseRatherThanMainMenu()
    {
        var frontend = Window();
        frontend.SetSaves([new("Game", "read-only-original", "Light", 1, 9550)]);
        frontend.OpenPause(campaign: true, phase: 2, worldReady: true); Assert.False(frontend.MenuMusic);
        frontend.Open("LOADGAME");
        frontend.Back(); Assert.Equal("LOADGAME", frontend.Name);
        frontend.CompleteMenuVideo(frontend.LoadAnimation!.Background, 1);
        Assert.Null(frontend.Confirm()); Assert.False(frontend.DialogOpen);
        Assert.Equal(new FrontendAction("load", "read-only-original"), frontend.CompleteMenuVideo(frontend.LoadAnimation.Background, 2));
        frontend.CompleteMenuVideo(frontend.LoadAnimation!.Background, 3);
        frontend.Back(); Assert.Equal("GAMEMENU_CAMPAIGN", frontend.Name);
        frontend.Back(); Assert.False(frontend.CapturesInput);
    }

    [Fact]
    public void OpeningAnotherScreenCancelsCapturedButtonAndOptionsStayLocal()
    {
        var frontend = Window(); frontend.Open("MENU");
        frontend.Pointer(new Vector2(20, 20), down: true);
        frontend.Open("OPTIONS");
        Assert.Null(frontend.Pointer(new Vector2(20, 20), down: false));
        frontend.Select("OPTION_GROUP_4"); frontend.Select("OPTION_5");
        Assert.Equal(new FrontendAction("option", "5"), frontend.AdjustOption(-1));
        frontend.Back(); Assert.Equal("OPTIONS", frontend.Name);
        frontend.Back(); Assert.Equal("MENU", frontend.Name); Assert.True(frontend.MenuMusic);
    }

    [Fact]
    public void CatalogFlagsBadCrcPreservesOriginalAndAllocatesSeparateSafeSlots()
    {
        var directory = Path.Combine(Path.GetTempPath(), "Reclave-menu-" + Guid.NewGuid().ToString("N"));
        var original = Path.Combine(directory, "original"); var local = Path.Combine(directory, "remake");
        try
        {
            Directory.CreateDirectory(original);
            var path = Path.Combine(original, "Game", "gamestate.xrg");
            var definition = CampaignTests.Definition(); CampaignSave.Save(path, definition.NewGame("Light", 1));
            var before = File.ReadAllBytes(path); File.WriteAllBytes(Path.Combine(original, "broken.xrg"), [1, 2, 3, 4]);
            var catalog = new CampaignSaveCatalog(definition, original, local);
            var save = Assert.Single(catalog.Read(), entry => !entry.Broken); Assert.Equal(path, save.Path); Assert.Empty(catalog.Error);
            Assert.Equal("broken", Assert.Single(catalog.Read(), entry => entry.Broken).Name);
            // Слот как в оригинале: Save\<имя>, без суффикса; одноимённая игра пишется туда же.
            var first = catalog.NewPath("Game"); Assert.Equal(first, catalog.NewPath(" Game "));
            Assert.Equal(Path.Combine(Path.GetFullPath(local), "Game", "gamestate.xrg"), first);
            Assert.ThrowsAny<ArgumentException>(() => catalog.NewPath("nul")); Assert.ThrowsAny<ArgumentException>(() => catalog.NewPath("COM1"));
            Assert.EndsWith(Path.Combine("COM10", "gamestate.xrg"), catalog.NewPath("COM10"));
            CampaignSave.Save(first, CampaignSave.Load(path)); Assert.Equal(before, File.ReadAllBytes(path));
            Assert.ThrowsAny<ArgumentException>(() => catalog.NewPath("../escape"));
            Assert.ThrowsAny<ArgumentException>(() => catalog.NewPath(""));
            Assert.ThrowsAny<ArgumentException>(() => new CampaignSaveCatalog(definition, original, original).NewPath("Game"));
        }
        finally { if (Directory.Exists(directory)) { Directory.Delete(directory, recursive: true); } }
    }

    [Fact]
    public void DiagnosticRouteWaitsForWindowAndRejectsNonfinitePointer()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "MENU click NaN 20");
            Assert.Throws<ArgumentException>(() => new FrontendGuiRoute(path));
            File.WriteAllText(path, "DIALOG delay NaN");
            Assert.Throws<ArgumentException>(() => new FrontendGuiRoute(path));
            File.WriteAllText(path, "MENU enter\nSELECTDIFFICULTY select EASY\nNEWGAME select EDIT_5\nNEWGAME select CAMPAIGN_LIGHT");
            var route = new FrontendGuiRoute(path); var window = Window();
            Assert.Null(route.Update(window, 1)); Assert.False(route.Complete);
            window.Open("MENU"); route.Update(window, 1.3); Assert.Equal("SELECTDIFFICULTY", window.Name);
            // Шаги ждут конца роликов окна.
            route.Update(window, 1.6); Assert.False(window.DifficultyAnimation!.Exiting);
            window.CompleteMenuVideo(window.DifficultyAnimation.Background, 1.6);
            route.Update(window, 1.9); Assert.True(window.DifficultyAnimation.Exiting);
            window.CompleteMenuVideo(window.DifficultyAnimation.Background, 1.9); Assert.Equal("NEWGAME", window.Name);
            route.Update(window, 2.2); Assert.Equal(NewGameAnimation.Stage.TypingIntro, window.NewGameAnimation!.Current);
            window.CompleteMenuVideo(window.NewGameAnimation.Background, 2.2);
            route.Update(window, 2.5); Assert.Equal(NewGameAnimation.Stage.CampaignIntro, window.NewGameAnimation.Current);
            window.CompleteMenuVideo(window.NewGameAnimation.Background, 2.5);
            window.Update(2.8); Assert.Null(route.Update(window, 2.8)); Assert.True(route.Complete);
            Assert.Equal(new FrontendAction("new", "Light"), window.Update(3.3));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void NormalLaunchOpensMenuButWorldCampaignAndNetworkDiagnosticsKeepTheirModes()
    {
        var normal = DesktopOptions.Parse([]); Assert.True(normal.Menu); Assert.True(normal.Intro); Assert.Equal("Campaign", normal.World);
        Assert.False(DesktopOptions.Parse(["--menu"]).Intro);
        Assert.True(DesktopOptions.Parse(["--intro", "--screenshot", "intro.png"]).Intro);
        Assert.False(DesktopOptions.Parse(["--world", "Csd01"]).Menu);
        Assert.False(DesktopOptions.Parse(["--campaign", "Light"]).Menu);
        Assert.False(DesktopOptions.Parse(["--connect", "127.0.0.1"]).Menu);
        Assert.False(DesktopOptions.Parse(["--screenshot", "diagnostic.png"]).Menu);
        Assert.True(DesktopOptions.Parse(["--menu", "--screenshot", "menu.png"]).Menu);
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(["--menu", "--world", "Csd01"]));
    }

    private static FrontendWindow Window()
    {
        var windows = new RegistryNode("", "");
        foreach (var name in new[] { "MENU", "LOADGAME", "OPTIONS", "GAMEMENU_CAMPAIGN", "GAMEMENU" })
        {
            var window = new RegistryNode("WINDOW", name); window.SetValue("CLASSNAME", "P3Menu");
            if (name == "MENU")
            {
                var button = new RegistryNode("WINDOW", ""); button.SetValue("CLASSNAME", "P3Button");
                button.SetValue("RGN", "10,10,100,40"); button.SetValue("SCRIPT_PRESSED", "cg_menu \"SELECTDIFFICULTY\""); window.Add(button);
            }
            windows.Add(window);
        }
        // Окна P3Wnd.xrg: плашки сложности и часть клавиш панели имени.
        foreach (var window in RegistryText.Parse("""
            *WINDOW SELECTDIFFICULTY { *CLASSNAME P3SelectDifficulty *RGN 0,0,640,480 *STYLE HIDDENFOCUS
                *WINDOW { *CLASSNAME P3SelectDifficultyButton *ID MEDIUM *RGN 213,220,256,64 *TEXTURE GUI_Diff_focus2
                    *TEXT "§Z22§LMENU_SELECT_MEDIUM" *TEXTPOS 0,0 *TEXTSIZE 220,38 }
                *WINDOW { *CLASSNAME P3SelectDifficultyButton *ID EASY *RGN 210,163,256,64 *TEXTURE GUI_Diff_focus1
                    *TEXT "§Z22§LMENU_SELECT_EASY" *TEXTPOS 0,0 *TEXTSIZE 220,38 }
                *WINDOW { *CLASSNAME P3SelectDifficultyButton *ID HARD *RGN 210,278,256,64 *TEXTURE GUI_Diff_focus3
                    *TEXT "§Z22§LMENU_SELECT_HARD" *TEXTPOS 0,0 *TEXTSIZE 220,38 }
            }
            *WINDOW NEWGAME { *CLASSNAME P3NewGame *RGN 0,0,640,480 *STYLE HIDDENFOCUS
                *WINDOW { *CLASSNAME P3NewGameButton *RGN 496,313,80,30 *ID DONE *STYLE HIDDENFOCUS *TPK "" *TPKC 5 }
                *WINDOW { *CLASSNAME P3NewGameButton *RGN 380,313,80,30 *STYLE HIDDENFOCUS *TPK "" *TPKC 4 }
                *WINDOW { *CLASSNAME P3NewGameButton *RGN 179,313,80,30 *STYLE HIDDENFOCUS *TPK "" *TPKC 3 }
                *WINDOW { *CLASSNAME P3NewGameButton *RGN 64,313,80,30 *STYLE HIDDENFOCUS *TPK "" *TPKC 2 }
                *WINDOW { *CLASSNAME P3NewGameButton *RGN 89,85,30,30 *TPK "A" *ID "A" *TPKC 1 }
                *WINDOW { *CLASSNAME P3NewGameButton *RGN 146,85,30,30 *TPK "B" *ID "B" *TPKC 1 }
                *WINDOW { *CLASSNAME P3NewGameButton *RGN 347,85,30,30 *TPK "E" *ID "E" *TPKC 1 }
                *WINDOW { *CLASSNAME P3NewGameButton *RGN 347,130,30,30 *TPK "M" *ID "M" *TPKC 1 }
                *WINDOW { *CLASSNAME P3NewGameButton *RGN 262,220,30,30 *TPK "1" *ID "1" *TPKC 1 }
            }
            """).FindAll("WINDOW")) { windows.Add(window); }
        windows.Add(RegistryText.Parse("""
            *WINDOW DIALOG { *CLASSNAME MemCardDialog *RGN 0,0,640,480
                *WINDOW { *CLASSNAME DialogButton *ID Yes *RGN 245,240,50,22 }
                *WINDOW { *CLASSNAME DialogButton *ID No *RGN 370,240,50,22 }
            }
            """).Find("WINDOW")!);
        return new FrontendWindow(windows, new TextLocalization([]));
    }

    private static void Click(FrontendWindow window, float x, float y)
    { window.Pointer(new Vector2(x, y), down: true); window.Pointer(new Vector2(x, y), down: false); }

    private static List<string> Sounds(FrontendWindow window)
    {
        var sounds = new List<string>();
        while (window.TakeSound() is { } sound) { sounds.Add(sound); }
        return sounds;
    }

    /// <summary>Запись отрисовки: размеры кадров роликов P3Wnd (частица 64×128, F2 128×64, F1 64×64, фон 512×512).</summary>
    private sealed class Drawing : IOverlaySink
    {
        public float HudScale => 1;
        public List<(string Name, Vector4 Bounds)> Images { get; } = [];
        public List<(string Text, Vector2 At)> Texts { get; } = [];
        public Vector2 SurfaceSize(string name) => name.Contains("Particle", StringComparison.Ordinal) ? new(64, 128)
            : name.EndsWith("_F2", StringComparison.Ordinal) ? new(128, 64) : name.EndsWith("_F1", StringComparison.Ordinal) ? new(64, 64)
            : name.Contains("Diff_focus", StringComparison.Ordinal) ? new(256, 64) : new(512, 512);
        public void Rectangle(Vector4 rectangle, uint color) { }
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { }
        public void Image(string name, Vector4 rectangle, uint color, Vector4? source = null) => Images.Add((name, rectangle));
        public void AdditiveImage(string name, Vector4 rectangle, uint color, Vector4? source = null) => Images.Add((name, rectangle));
        public void Model(string name, Vector4 rectangle, float time) { }
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600,
            bool centered = true, bool outline = true) => Texts.Add((text, position));
    }

    [Fact]
    public void SecondConsecutiveFailedSaveShowsTheErrorAndStillLeaves()
    {
        var window = new FrontendWindow(RegistryText.Parse("""
            *WINDOW MENU { *CLASSNAME P3Menu }
            *WINDOW OPTIONS { *CLASSNAME P3MenuOptions }
            """), new TextLocalization([]));
        window.Open("OPTIONS"); window.CompleteMenuVideo(window.OptionsAnimation!.Background, 0);
        window.Update(10); window.Back();
        Assert.True(window.SavingOptions);
        Assert.Equal(new FrontendAction("saveoptions"), window.Update(11.5));
        window.Error = "Не удалось сохранить настройки: отказано в доступе.";
        window.CompleteOptionsSave(false);
        Assert.Equal("OPTIONS", window.Name); Assert.False(window.SavingOptions);
        Assert.Equal("Не удалось сохранить настройки: отказано в доступе.", window.Error);
        Assert.Equal("gui_error", window.TakeSound());
        window.Back();
        Assert.Equal(new FrontendAction("saveoptions"), window.Update(13.5));
        window.CompleteOptionsSave(false);
        window.CompleteMenuVideo(window.OptionsAnimation.Background, 14);
        Assert.Equal("MENU", window.Name);
    }
}
