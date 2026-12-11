using Reclave.Desktop;
using Reclave.Engine;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class CampaignSaveCatalogTests
{
    [Fact]
    public void MetadataUsesHighestOpenMissionAndDoesNotMutateLiveState()
    {
        var definition = CampaignTests.Definition();
        var progress = new CampaignProgress(definition, definition.NewGame("Light", 2));
        var state = progress.SaveState(); state.Find("CAMPAIGN")!.Add(new("L_M12", ""));
        state.Find("CAMPAIGN")!.Add(new("l_c99", "")); state.Find("CAMPAIGN")!.Add(new("d_m20", ""));
        state.SetValue("unknown", "keep"); progress = new CampaignProgress(definition, state);
        var saved = progress.SaveFileState(new DateTime(2026, 10, 12, 14, 5, 9));
        Assert.Equal("2026-10-12", saved.GetValue("Date")); Assert.Equal("14:05:09", saved.GetValue("Time"));
        Assert.Equal("11", saved.GetValue("Level")); Assert.Equal("keep", saved.GetValue("unknown"));
        Assert.Null(progress.SaveState().GetValue("Date"));
        state.Find("CAMPAIGN")!.Value = "Dark";
        Assert.Equal("19", new CampaignProgress(definition, state).SaveFileState(DateTime.UnixEpoch).GetValue("Level"));
    }

    [Fact]
    public void CatalogGloballyOrdersSlotsShowsFriendlyNamesAndKeepsSourceMetadata()
    {
        var root = Temporary();
        try
        {
            var definition = CampaignTests.Definition(); var original = Path.Combine(root, "original"); var local = Path.Combine(root, "local");
            var catalog = new CampaignSaveCatalog(definition, original, local);
            var originalPath = Path.Combine(original, "Game", "gamestate.xrg");
            var localPath = catalog.NewPath("My Game");
            var state = new CampaignProgress(definition, definition.NewGame("Light", 1)).SaveFileState(new DateTime(2026, 10, 12, 14, 5, 9));
            state.SetValue("DARKCAMPAIGNUNLOCKED", "1");
            CampaignSave.Save(originalPath, state); CampaignSave.Save(localPath, state);
            File.SetLastWriteTimeUtc(localPath, DateTime.UnixEpoch); File.SetLastWriteTimeUtc(originalPath, DateTime.UnixEpoch.AddDays(1));
            var entries = catalog.Read(); Assert.Empty(catalog.Error); Assert.Equal(2, entries.Count);
            Assert.Equal("Game", entries[0].Name); Assert.True(entries[0].Original); Assert.True(entries[0].DarkUnlocked);
            Assert.Equal("2026-10-12", entries[0].Date); Assert.Equal("14:05:09", entries[0].Time);
            Assert.Equal("My Game", entries[1].Name); Assert.False(entries[1].Original);
            Assert.Single(new CampaignSaveCatalog(definition, local, local).Read());
            Assert.Equal("Current-continued", CampaignSaveCatalog.SlotName(Path.Combine(local, "Current-continued.xrg")));
            Assert.Contains("Current-continued", catalog.NewPath("Current-continued"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void ReadFailuresRemainVisibleAndDoNotHideHealthySlotsOrReplaceLockedFiles()
    {
        if (!OperatingSystem.IsWindows()) { return; }
        var root = Temporary();
        try
        {
            var definition = CampaignTests.Definition(); var catalog = new CampaignSaveCatalog(definition, Path.Combine(root, "absent"), root);
            var state = definition.NewGame("Light", 1); var good = Path.Combine(root, "good.xrg"); CampaignSave.Save(good, state);
            File.WriteAllBytes(Path.Combine(root, "crc.xrg"), [1, 2, 3, 4]);
            File.WriteAllBytes(Path.Combine(root, "short.xrg"), [1]);
            CampaignSave.Save(Path.Combine(root, "registry.xrg"), new RegistryNode("OTHER", ""));
            var invalid = state.Clone(); invalid.SetValue("GOLD", "NaN"); CampaignSave.Save(Path.Combine(root, "state.xrg"), invalid);
            using (var oversized = File.Create(Path.Combine(root, "oversize.xrg"))) { oversized.SetLength(4 * 1024 * 1024 + 1); }
            var before = File.ReadAllBytes(good);
            using (File.Open(good, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                // GW10034400: непрочитанный слот остаётся в списке с FILESTATUS 1, ошибка каталога пуста.
                Assert.DoesNotContain(catalog.Read(), entry => !entry.Broken); Assert.Empty(catalog.Error);
                Assert.Contains(catalog.Read(), entry => entry.Name == "good" && entry.Broken);
                var error = Record.Exception(() => CampaignSave.Save(good, state));
                Assert.True(error is IOException or UnauthorizedAccessException);
            }
            Assert.Equal(before, File.ReadAllBytes(good)); Assert.Single(catalog.Read(), entry => !entry.Broken);
            var broken = catalog.Read().Where(entry => entry.Broken).Select(entry => entry.Name).ToHashSet();
            foreach (var name in new[] { "crc", "short", "registry", "state", "oversize" }) { Assert.Contains(name, broken); }
            Assert.Empty(Directory.GetFiles(root, "*.tmp"));
            Assert.Throws<UnauthorizedAccessException>(() => CampaignSave.Save(root, state));
            Assert.Throws<InvalidDataException>(() => CampaignSave.Load(Path.Combine(root, "oversize.xrg")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void GuiBlocksDarkUntilUnlockedAndKeepsCatalogErrorsAfterReopening()
    {
        var windows = RegistryText.Parse("""
            *WINDOW NEWGAME { *CLASSNAME P3NewGame } *WINDOW LOADGAME { *CLASSNAME P3Menu }
            *WINDOW DIALOG { *CLASSNAME MemCardDialog
                *WINDOW { *CLASSNAME DialogButton *ID Yes *RGN 245,240,50,22 }
                *WINDOW { *CLASSNAME DialogButton *ID No *RGN 370,240,50,22 }
            }
            """);
        var gui = new FrontendWindow(windows, new TextLocalization([]));
        Assert.Null(ChooseCampaign(gui, dark: true)); Assert.True(gui.NewGameAnimation!.DarkLocked);
        Assert.Contains("gui_error", Sounds(gui));
        gui.SetSaves([new("Game", "source", "Light", 2, 50, DarkUnlocked: true)], "Неверный CRC: damaged");
        Assert.Equal(new FrontendAction("new", "Dark"), ChooseCampaign(gui, dark: true));
        gui.Open("LOADGAME"); Assert.Contains("damaged", gui.Error);
        gui.CompleteMenuVideo(gui.LoadAnimation!.Background, 1); Assert.Contains("damaged", gui.Error);
        Assert.Null(gui.Confirm()); Assert.True(gui.LoadAnimation.Exiting);
        Assert.Equal(new FrontendAction("load", "source"), gui.CompleteMenuVideo(gui.LoadAnimation.Background, 2));
    }

    [Fact]
    public void DeleteRemovesEveryLocalCopyAndHidesTheInstallWithoutTouchingIt()
    {
        var root = Temporary();
        try
        {
            var definition = CampaignTests.Definition(); var original = Path.Combine(root, "original"); var local = Path.Combine(root, "local");
            var catalog = new CampaignSaveCatalog(definition, original, local);
            var state = definition.NewGame("Light", 1);
            var installed = Path.Combine(original, "Game", "gamestate.xrg"); CampaignSave.Save(installed, state);
            var before = File.ReadAllBytes(installed); var originalFiles = Directory.GetFileSystemEntries(original, "*", SearchOption.AllDirectories);
            // Вторая копия — слот прежних версий ремейка Имя-<GUID>.
            var first = catalog.NewPath("Game"); var second = Path.Combine(local, "Game-" + Guid.NewGuid().ToString("N"), "gamestate.xrg");
            var other = catalog.NewPath("Other");
            CampaignSave.Save(first, state); CampaignSave.Save(second, state); CampaignSave.Save(other, state);
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(second)!, "keep.txt"), "x");
            Assert.Equal((2, 1), catalog.Delete("Game"));
            Assert.False(File.Exists(first)); Assert.False(Directory.Exists(Path.GetDirectoryName(first)));
            Assert.False(File.Exists(second)); Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(second)!, "keep.txt")));
            Assert.Equal(before, File.ReadAllBytes(installed)); Assert.True(File.Exists(other));
            Assert.Equal(originalFiles, Directory.GetFileSystemEntries(original, "*", SearchOption.AllDirectories));
            Assert.Equal(["Other"], catalog.Read().Select(entry => entry.Name));
            Assert.Equal((0, 0), catalog.Delete("Game"));
            // Скрыт путь установки, а не имя: новая игра с тем же именем снова видна.
            CampaignSave.Save(catalog.NewPath("Game"), state);
            Assert.Equal(["Game", "Other"], catalog.Read().Select(entry => entry.Name).Order(StringComparer.Ordinal));
            Assert.ThrowsAny<ArgumentException>(() => new CampaignSaveCatalog(definition, original, Path.Combine(original, "remake")).Delete("Game"));
            Assert.True(File.Exists(installed));
        }
        finally { Directory.Delete(root, true); }
    }

    // ReviewV12 C12-4: on Linux a slot copied from Windows may say GameState.XRG, and Game is not game.
    [Fact]
    public void SlotsAreTheFoldersOfTheSystem()
    {
        var root = Temporary();
        try
        {
            var definition = CampaignTests.Definition(); var local = Path.Combine(root, "local");
            var catalog = new CampaignSaveCatalog(definition, Path.Combine(root, "original"), local);
            var state = definition.NewGame("Light", 1);
            CampaignSave.Save(Path.Combine(local, "Copied", "GameState.XRG"), state);
            CampaignSave.Save(Path.Combine(local, "Game", "gamestate.xrg"), state);
            Assert.Equal(["Copied", "Game"], catalog.Read().Select(entry => entry.Name).Order(StringComparer.Ordinal));
            Assert.Equal("copied", Path.GetFileName(Path.GetDirectoryName(catalog.LoadPath(Path.Combine(local, "Copied", "GameState.XRG"))))!, ignoreCase: true);
            Assert.True(File.Exists(catalog.LoadPath(Path.Combine(local, "Copied", "GameState.XRG"))));
            Assert.Equal((OperatingSystem.IsWindows() ? 1 : 0, 0), catalog.Delete("game"));
        }
        finally { Directory.Delete(root, true); }
    }

    // ReviewV10 I-10: only the strings of the paths were compared, and through a link to the install's
    // saves «Delete» erased the install's own file.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALinkToTheInstallsSavesIsTheInstall(bool slot)
    {
        var root = Temporary();
        try
        {
            var definition = CampaignTests.Definition(); var original = Path.Combine(root, "original"); var local = Path.Combine(root, "local");
            var installed = Path.Combine(original, "Game", "gamestate.xrg");
            CampaignSave.Save(installed, definition.NewGame("Light", 1));
            if (slot) { Directory.CreateDirectory(local); }
            if (!Link(slot ? Path.Combine(local, "Game") : local, slot ? Path.Combine(original, "Game") : original)) { return; }

            var catalog = new CampaignSaveCatalog(definition, original, local);
            if (slot) { Assert.Equal((0, 1), catalog.Delete("Game")); }
            else { Assert.Throws<RemakeException>(() => catalog.Delete("Game")); }
            Assert.True(File.Exists(installed));
            Assert.Throws<RemakeException>(() => catalog.NewPath("Game"));
            if (!slot) { Assert.True(Assert.Single(catalog.Read()).Original); }
        }
        finally { Directory.Delete(root, true); }
    }

    // A junction needs no rights on Windows, a symbolic link does.
    private static bool Link(string path, string target)
    {
        if (!OperatingSystem.IsWindows()) { Directory.CreateSymbolicLink(path, target); return true; }
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", path, target])
        { CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        process.WaitForExit();
        return process.ExitCode == 0;
    }

    [Fact]
    public void LoadWritesToTheSlotNamedLikeTheGame()
    {
        var root = Temporary();
        try
        {
            var definition = CampaignTests.Definition(); var original = Path.Combine(root, "original"); var local = Path.Combine(root, "local");
            var catalog = new CampaignSaveCatalog(definition, original, local);
            var mine = catalog.NewPath("Game"); CampaignSave.Save(mine, definition.NewGame("Light", 1));
            Assert.Equal(Path.Combine(Path.GetFullPath(local), "Game", "gamestate.xrg"), mine);
            Assert.Equal(mine, catalog.LoadPath(mine));
            // Сохранение установки и слот прежних версий Имя-<GUID> продолжаются в Save\<имя>.
            Assert.Equal(mine, catalog.LoadPath(Path.Combine(original, "Game", "gamestate.xrg")));
            Assert.Equal(mine, catalog.LoadPath(Path.Combine(local, "Game-" + Guid.NewGuid().ToString("N"), "gamestate.xrg")));
            Assert.ThrowsAny<ArgumentException>(() => new CampaignSaveCatalog(definition, local, local).LoadPath(mine));
        }
        finally { Directory.Delete(root, true); }
    }

    // ReviewV10 I-1: «Игра» is the default name of the Russian edition; its save was listed and did not load.
    [Theory]
    [InlineData("Игра")]
    [InlineData("A name of more than twenty four letters")]
    [InlineData("Ann's game (2)")]
    public void ASaveOfTheInstallLoadsWhateverItsName(string name)
    {
        var root = Temporary();
        try
        {
            var definition = CampaignTests.Definition(); var original = Path.Combine(root, "original"); var local = Path.Combine(root, "local");
            var catalog = new CampaignSaveCatalog(definition, original, local);
            CampaignSave.Save(Path.Combine(original, name, "gamestate.xrg"), definition.NewGame("Light", 1));
            var entry = Assert.Single(catalog.Read());
            Assert.Equal(name, entry.Name);
            var slot = catalog.LoadPath(entry.Path);
            Assert.Equal(Path.Combine(Path.GetFullPath(local), name, "gamestate.xrg"), slot);
            CampaignSave.Save(slot, definition.NewGame("Light", 1));
            Assert.Equal(slot, catalog.LoadPath(slot));
            Assert.Equal([name, name], catalog.Read().Select(found => found.Name));
            Assert.ThrowsAny<ArgumentException>(() => catalog.NewPath(name));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void UnlockPersistsInLocalPreferencesAcrossRestart()
    {
        var root = Temporary();
        try
        {
            var path = Path.Combine(root, "User.cfg"); var preferences = new PlayerPreferences { DarkCampaignUnlocked = true };
            preferences.Save(path); Assert.True(PlayerPreferences.Load(path).DarkCampaignUnlocked);
            var gui = new FrontendWindow(RegistryText.Parse("*WINDOW NEWGAME { *CLASSNAME P3NewGame }"), new TextLocalization([]));
            gui.SetPreferences(PlayerPreferences.Load(path));
            Assert.Equal(new FrontendAction("new", "Dark"), ChooseCampaign(gui, dark: true));
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>NEWGAME до выбора стороны: вход, «Готово» (занятое имя — «Да»), вход выбора, сторона и затемнение.</summary>
    private static FrontendAction? ChooseCampaign(FrontendWindow gui, bool dark)
    {
        gui.Open("NEWGAME"); var game = gui.NewGameAnimation!;
        gui.Update(1); gui.CompleteMenuVideo(game.Background, 1); gui.Confirm();
        if (gui.DialogOpen) { gui.Update(2); gui.Select("Yes"); }
        gui.CompleteMenuVideo(game.Background, 2);
        return gui.Select(dark ? "CAMPAIGN_DARK" : "CAMPAIGN_LIGHT") ?? gui.Update(3);
    }

    private static List<string> Sounds(FrontendWindow gui)
    {
        var sounds = new List<string>();
        while (gui.TakeSound() is { } sound) { sounds.Add(sound); }
        return sounds;
    }

    private static string Temporary()
    {
        var root = Path.Combine(Path.GetTempPath(), "Reclave-stage62-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root); return root;
    }
}
