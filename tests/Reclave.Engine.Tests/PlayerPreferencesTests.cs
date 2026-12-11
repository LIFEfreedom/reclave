using Reclave.Engine;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class PlayerPreferencesTests
{
    // ReviewV12 C12-6: the exit writes the options only when one changed since the last write.
    [Fact]
    public void ChangedTellsOfAnOptionNotYetWritten()
    {
        var path = Path.GetTempFileName();
        try
        {
            var settings = PlayerPreferences.Load(path);
            Assert.False(settings.Changed);
            settings.MusicVolume = 0.25f;
            Assert.True(settings.Changed);
            settings.Save(path);
            Assert.False(settings.Changed);
            settings.SetHostPort(29000);
            Assert.True(settings.Changed);
            settings.SetHostPort(PlayerPreferences.DefaultHostPort);
            Assert.False(settings.Changed);
        }
        finally { File.Delete(path); }
    }

    // ReviewV10 I-11: each copy wrote the whole file as it knew it, over what the other had changed.
    [Fact]
    public void TwoCopiesOfTheGameKeepEachOthersSettings()
    {
        var path = Path.GetTempFileName();
        try
        {
            new PlayerPreferences().Save(path);
            var first = PlayerPreferences.Load(path); var second = PlayerPreferences.Load(path);
            first.MusicVolume = 0.25f; first.SetPlayerName("Ann"); first.SetBinding("KB_JUMP", "V"); first.Save(path);
            second.SoundVolume = 0.5f; second.SetHostPort(29000); second.Save(path);
            var read = PlayerPreferences.Load(path);
            Assert.Equal((0.25f, "Ann", "V"), (read.MusicVolume, read.PlayerName, read.Binding("KB_JUMP")));
            Assert.Equal((0.5f, 29000), (read.SoundVolume, read.HostPort));

            // Its own later change still wins, a return to the default too.
            second.SetHostPort(PlayerPreferences.DefaultHostPort); second.MusicVolume = 1; second.Save(path);
            read = PlayerPreferences.Load(path);
            Assert.Equal((PlayerPreferences.DefaultHostPort, 1f, "Ann"), (read.HostPort, read.MusicVolume, read.PlayerName));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("\"Ann\"")]
    [InlineData("\"Ann")]
    [InlineData("Ann = \"the Red\"")]
    public void APlayerNameKeepsItsQuotesThroughASave(string name)
    {
        var path = Path.GetTempFileName();
        try
        {
            var preferences = new PlayerPreferences();
            preferences.SetPlayerName(name);
            preferences.Save(path);
            Assert.Equal(name, PlayerPreferences.Load(path).PlayerName);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ThePlayerNameIsTheSystemUserOrARandomPlayerAndSurvivesASave()
    {
        var named = new PlayerPreferences();
        Assert.True(named.EnsurePlayerName(() => "  Ann\tSmith§ ", new Random(1)));
        Assert.Equal("AnnSmith", named.PlayerName);
        Assert.False(named.EnsurePlayerName(() => "Other", new Random(1)));

        var anonymous = new PlayerPreferences();
        Assert.True(anonymous.EnsurePlayerName(() => throw new InvalidOperationException(), new Random(7)));
        Assert.Matches("^Player_[0-9]{5}$", anonymous.PlayerName);
        var empty = new PlayerPreferences();
        empty.EnsurePlayerName(() => "", new Random(7));
        Assert.Equal(anonymous.PlayerName, empty.PlayerName);

        Assert.Throws<ArgumentException>(() => named.SetPlayerName(" § "));
        named.SetPlayerName(new string('x', 40));
        Assert.Equal(PlayerPreferences.MaxPlayerName, named.PlayerName.Length);

        var root = Path.Combine(Path.GetTempPath(), "enclave-player-name-" + Guid.NewGuid());
        try
        {
            var path = Path.Combine(root, "User.cfg");
            Assert.Empty(PlayerPreferences.Load(path).PlayerName);
            var settings = new PlayerPreferences(); settings.SetPlayerName("Иван = Грозный"); settings.Save(path);
            Assert.Equal("Иван = Грозный", PlayerPreferences.Load(path).PlayerName);
        }
        finally { if (Directory.Exists(root)) { Directory.Delete(root, true); } }
    }

    [Fact]
    public void SaveGamePreferenceDefaultsOnAndLocalValueOverridesOriginalWithoutChangingIt()
    {
        var root = Path.Combine(Path.GetTempPath(), "enclave-save-preference-" + Guid.NewGuid());
        try
        {
            var original = Path.Combine(root, "original"); Directory.CreateDirectory(original);
            var source = Path.Combine(original, "User.cfg"); File.WriteAllText(source, "SAVE_GAME=0\n");
            var path = Path.Combine(root, "local.cfg"); var settings = PlayerPreferences.Load(path, original);
            Assert.True(new PlayerPreferences().SaveGame); Assert.False(settings.SaveGame);
            settings.SaveGame = true; settings.Save(path); Assert.True(PlayerPreferences.Load(path, original).SaveGame);
            Assert.Equal("SAVE_GAME=0\n", File.ReadAllText(source));
            File.WriteAllText(path, "SAVE_GAME=NaN\n"); Assert.False(PlayerPreferences.Load(path, original).SaveGame);
        }
        finally { if (Directory.Exists(root)) { Directory.Delete(root, true); } }
    }
    [Fact]
    public void LocalSettingsOverrideOriginalAndRejectInvalidValuesWithoutWritingTheOriginal()
    {
        var root = Path.Combine(Path.GetTempPath(), "enclave-preferences-" + Guid.NewGuid());
        try
        {
            var original = Path.Combine(root, "original"); Directory.CreateDirectory(original);
            var source = Path.Combine(original, "User.cfg");
            const string initial = "SND_VOLUMESFX=0.25\nSND_VOLUMEMUSIC=0.3\nMOUSESENS=20\nCONTROLLER_INVERTYAXIS=1\nSUBTITLES_OFF=1\nVID_VSYNC=0\nKB_MOVE_FWD=R\n";
            File.WriteAllText(source, initial);
            var local = Path.Combine(root, "User.cfg");
            File.WriteAllText(local, "SND_VOLUMESFX=NaN\nSND_VOLUMEMUSIC=0.9\nMOUSESENS=-1\nCONTROLLER_INVERTYAXIS=0\nSUBTITLES_OFF=0\nVID_VSYNC=1\nKB_MOVE_FWD=T\nKB_WEAPON_USE=bad token\nKB_MOVE_BWD=ESC\n");
            var settings = PlayerPreferences.Load(local, original);
            Assert.Equal(0.25f, settings.SoundVolume); Assert.Equal(0.9f, settings.MusicVolume);
            Assert.Equal(0, settings.MouseSensitivity); Assert.False(settings.InvertMouseY); Assert.False(settings.SubtitlesOff); Assert.True(settings.VSync);
            Assert.Equal("T", settings.Binding("KB_MOVE_FWD")); Assert.Equal("S", settings.Binding("KB_MOVE_BWD")); Assert.Equal("MOUSE1", settings.Binding("KB_WEAPON_USE"));
            Assert.Equal(initial, File.ReadAllText(source));
        }
        finally { if (Directory.Exists(root)) { Directory.Delete(root, true); } }
    }

    [Fact]
    public void RebindingUnassignsConflictsAndRoundTripsSettingsAndEmptyBindings()
    {
        var root = Path.Combine(Path.GetTempPath(), "enclave-preferences-" + Guid.NewGuid());
        try
        {
            var path = Path.Combine(root, "remake", "User.cfg");
            var settings = new PlayerPreferences { SoundVolume = 0.2f, MusicVolume = 0.9f, MouseSensitivity = 20, InvertMouseY = true, SubtitlesOff = true, VSync = false };
            settings.SetBinding("KB_MOVE_FWD", "s"); settings.SetBinding("KB_WEAPON_USE", "MOUSE3");
            settings.SetBinding("KB_CROUCH", "LSHIFT"); settings.SetBinding("KB_JUMP", "LeftShift");
            Assert.Equal("", settings.Binding("KB_MOVE_BWD")); Assert.Equal("", settings.Binding("KB_CROUCH"));
            Assert.True(settings.UsesBinding("LSHIFT")); Assert.True(settings.UsesBinding("LeftShift")); Assert.False(settings.UsesBinding("C"));
            Assert.Throws<ArgumentException>(() => settings.SetBinding("KB_JUMP", "ESCAPE"));
            Assert.Throws<ArgumentException>(() => settings.SetBinding("not-an-action", "R"));
            settings.Save(path); settings.MusicVolume = 0.4f; settings.Save(path);
            var loaded = PlayerPreferences.Load(path);
            Assert.Equal(0.2f, loaded.SoundVolume); Assert.Equal(0.4f, loaded.MusicVolume); Assert.Equal(20, loaded.MouseSensitivity);
            Assert.True(loaded.InvertMouseY); Assert.True(loaded.SubtitlesOff); Assert.False(loaded.VSync);
            Assert.Equal("S", loaded.Binding("KB_MOVE_FWD")); Assert.Equal("", loaded.Binding("KB_MOVE_BWD"));
            Assert.Equal("MOUSE3", loaded.Binding("KB_WEAPON_USE")); Assert.Equal("LEFTSHIFT", loaded.Binding("KB_JUMP")); Assert.Equal("", loaded.Binding("KB_CROUCH"));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
            loaded.ResetBindings(); Assert.Equal("W", loaded.Binding("KB_MOVE_FWD")); Assert.Equal("S", loaded.Binding("KB_MOVE_BWD")); Assert.Equal("SPACE", loaded.Binding("KB_JUMP"));
        }
        finally { if (Directory.Exists(root)) { Directory.Delete(root, true); } }
    }

    [Fact]
    public void SavingRejectsResolvedOriginalPathsAndKeepsExistingDataOnFailure()
    {
        var root = Path.Combine(Path.GetTempPath(), "enclave-preferences-" + Guid.NewGuid());
        try
        {
            var original = Path.Combine(root, "original"); Directory.CreateDirectory(original);
            var source = Path.Combine(original, "User.cfg"); File.WriteAllText(source, "MOUSESENS=7");
            var settings = PlayerPreferences.Load(Path.Combine(root, "local.cfg"), original);
            Assert.Throws<ArgumentException>(() => settings.Save(Path.Combine(root, "original", "..", "original", "User.cfg")));
            Assert.Throws<ArgumentException>(() => settings.Save(Path.Combine(original, "subdir", "User.cfg")));
            Assert.Equal("MOUSESENS=7", File.ReadAllText(source)); Assert.False(Directory.Exists(Path.Combine(original, "subdir")));
            settings.Save(Path.Combine(root, "original-remake", "User.cfg"));
            var target = Path.Combine(root, "existing-directory"); Directory.CreateDirectory(target);
            var error = Record.Exception(() => settings.Save(target)); Assert.True(error is IOException or UnauthorizedAccessException);
            Assert.True(Directory.Exists(target)); Assert.Empty(Directory.GetFiles(root, "*.tmp"));
        }
        finally { if (Directory.Exists(root)) { Directory.Delete(root, true); } }
    }

    [Fact]
    public void LockedFileFallsBackToDefaultsAndLogs()
    {
        // ReviewV2 №172: заблокированный файл — настройки по умолчанию и запись в журнал.
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".cfg");
        File.WriteAllText(path, "MOUSESENS=3\n");
        try
        {
            string? logged = null;
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var preferences = PlayerPreferences.Load(path, log: message => logged = message);
                Assert.Equal(10, preferences.MouseSensitivity);
                Assert.Equal(1, preferences.SoundVolume);
                Assert.NotNull(logged);
            }
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ReadableFileLoadsAndStaysSilent()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".cfg");
        File.WriteAllText(path, "MOUSESENS=3\n");
        try
        {
            var logged = 0;
            var preferences = PlayerPreferences.Load(path, log: _ => logged++);
            Assert.Equal(3, preferences.MouseSensitivity);
            Assert.Equal(0, logged);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void RepeatedUsesBindingOfAMixedCaseKeyAllocatesNothing()
    {
        // ReviewV6 #287 (R6-4): the host asks this for PageUp/PageDown and the other
        // debug keys every frame; upper-casing the mixed-case name each time cost about
        // 80 B a frame. After the first call the normalized name comes from the cache.
        var preferences = new PlayerPreferences();
        Assert.False(preferences.UsesBinding("PageUp"));
        Assert.False(preferences.UsesBinding("PageDown"));
        var (silent, report) = FrameAllocationTests.Measure(() =>
        {
            preferences.UsesBinding("PageUp");
            preferences.UsesBinding("PageDown");
        });
        Assert.True(silent, report);
    }
}
