using Reclave.Desktop;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class DesktopOptionsTests
{
    [Fact]
    public void NoKeyWritesIntoTheInstall()
    {
        // ReviewV9 I9-9: only the install's own save folder was refused.
        var install = Directory.CreateTempSubdirectory("reclave-install-").FullName;
        try
        {
            Assert.Null(DesktopOptions.Parse(["--settings", Path.Combine(install + "-other", "User.cfg")]).WritesIntoInstall(install));
            Assert.Equal("--settings", DesktopOptions.Parse(["--settings", Path.Combine(install, "User.cfg")]).WritesIntoInstall(install));
            Assert.Equal("--save-root", DesktopOptions.Parse(["--save-root", Path.Combine(install, "Sbz1", "Mine")]).WritesIntoInstall(install));
            Assert.Equal("--save-root", DesktopOptions.Parse(["--save-root", install]).WritesIntoInstall(install));
        }
        finally { Directory.Delete(install, true); }
    }

    [Theory]
    [InlineData("--find", "NaN")]
    [InlineData("--find", "Infinity")]
    [InlineData("--find", "0")]
    [InlineData("--link", "NaN")]
    [InlineData("--link", "0.1,Infinity")]
    public void ANumberThatIsNoTimeIsRefused(string key, string value)
    {
        // ReviewV9 I9-8.
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(key == "--link" ? ["--world", "Csd01", key, value] : [key, value]));
    }

    [Fact]
    public void MenuCanCarryTheCampaignRouteUsedAfterContinue()
    {
        var options = DesktopOptions.Parse(["--menu", "--menu-route", "menu.route", "--gui-route", "map.route"]);
        Assert.True(options.Menu); Assert.Equal("menu.route", options.MenuRoute); Assert.Equal("map.route", options.GuiRoute);
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(["--world", "Csd01", "--gui-route", "map.route"]));
    }

    // ReviewV12 C12-1: PageDown changed the world of a campaign for everyone, and P stopped it silently.
    [Fact]
    public void DebugKeysWorkInASingleWorldAndElsewhereOnlyWhenAskedFor()
    {
        using var harness = CampaignServerTests.Create();
        harness.Load();
        var game = Assert.IsType<Reclave.Game.Server.GameObject>(harness.World[Reclave.Engine.Server.ServerWorld.GameObjectIndex]);
        var plain = DesktopOptions.Parse(["--world", "Csd01"]);
        var asked = DesktopOptions.Parse(["--world", "Csd01", "--debug-keys"]);
        Assert.True(plain.DebugKeysWork(game));
        game.StartCampaign(CampaignTests.Definition(), "Light", 1);
        Assert.False(plain.DebugKeysWork(game));
        Assert.True(asked.DebugKeysWork(game));

        // Another's game: there is no server here to ask.
        Assert.False(plain.DebugKeysWork(null));
        Assert.True(asked.DebugKeysWork(null));
    }

    [Fact]
    public void ModeNamesTheGameOfTheServerHere()
    {
        var options = DesktopOptions.Parse(["--world", "Eam2", "--host", "--mode", "teamdm", "--mode-key", "timelimit=300", "--team", "Dark"]);
        Assert.Equal("TeamDM", options.Mode);
        Assert.Equal([new KeyValuePair<string, string>("timelimit", "300")], options.ModeKeys);
        Assert.Equal("Dark", options.Team);
        Assert.False(options.Menu);
        Assert.Equal("Dark", DesktopOptions.Parse(["--connect", "127.0.0.1", "--team", "Dark"]).Team);
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(["--mode", "Survival"]));
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(["--connect", "127.0.0.1", "--mode", "DM"]));
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(["--world", "Eam4", "--mode-key", "timelimit=300"]));
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(["--world", "Eam4", "--mode", "DM", "--mode-key", "timelimit"]));
    }

    [Theory]
    [InlineData("192.168.001.010", "192.168.1.10:28000")]
    [InlineData("010.000.000.009:29000", "10.0.0.9:29000")]
    [InlineData("127.0.0.1", "127.0.0.1:28000")]
    [InlineData("[::1]:29000", "[::1]:29000")]
    public void AnAddressWithLeadingZerosIsDecimal(string typed, string expected) =>
        Assert.Equal(expected, DesktopOptions.ParseAddress(typed).ToString());

    [Fact]
    public void ScreenshotsOverrideTheDefaultFolder()
    {
        Assert.Equal("shots", DesktopOptions.Parse(["--menu", "--screenshots", "shots"]).Screenshots);
        Assert.Null(DesktopOptions.Parse(["--menu"]).Screenshots);
    }

    [Fact]
    public void ScriptedCutsceneDiagnosticRequiresLocalCamera()
    {
        Assert.True(DesktopOptions.Parse(["--world", "Csd01", "--cutscene", "Cam01", "--cutscene-scripted"]).CutsceneScripted);
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(["--cutscene-scripted"]));
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(["--connect", "127.0.0.1:28001", "--cutscene", "Cam01", "--cutscene-scripted"]));
    }
    [Fact]
    public void CutsceneSkipDiagnosticRequiresLocalCamera()
    {
        Assert.True(DesktopOptions.Parse(["--world", "Csd01", "--cutscene", "Cam01", "--cutscene-skip"]).CutsceneSkip);
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(["--cutscene-skip"]));
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(["--connect", "127.0.0.1:28001", "--cutscene", "Cam01", "--cutscene-skip"]));
    }
    [Fact]
    public void VideoDiagnosticsValidatePhaseAndPreserveDecoderPath()
    {
        var options = DesktopOptions.Parse(["--campaign", "Dark", "--screenshot-phase", "8", "--ffmpeg", "C:/Program Files/ffmpeg/bin/ffmpeg.exe"]);
        Assert.Equal(8, options.ScreenshotPhase); Assert.Equal("C:/Program Files/ffmpeg/bin/ffmpeg.exe", options.Ffmpeg);
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(["--screenshot-phase", "1"]));
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(["--screenshot-phase", "13"]));
    }

    [Fact]
    public void UdpClientKeepsPredictionAndDiagnosticsWithCityLink()
    {
        var options = DesktopOptions.Parse(["--connect", "127.0.0.1:28001", "--name", "Client1",
            "--model", "Player_Paladin", "--show-misses", "--link", "0.08,0.04,0.01,0.3"]);
        Assert.Null(options.Host);
        Assert.Equal(28001, options.Connect!.Port);
        Assert.Equal("Client1", options.Name);
        Assert.Equal("Player_Paladin", options.Model);
        Assert.True(options.Predict);
        Assert.True(options.ShowMisses);
        Assert.Equal(0.08, options.Link!.Latency);
        Assert.Equal(0.04, options.Link.Jitter);
        Assert.Equal(0.01, options.Link.StallChance);
        Assert.Equal(0.3, options.Link.StallSeconds);
    }

    [Fact]
    public void UdpHostBindsOnlyLoopbackAndDoesNotEnableCheats()
    {
        var options = DesktopOptions.Parse(["--host", "127.0.0.1:28001", "--show-misses"]);
        Assert.Equal(System.Net.IPAddress.Loopback, options.Host!.Address);
        Assert.Null(options.Connect);
        Assert.True(options.ShowMisses);
        Assert.False(options.Cheats);
        Assert.False(options.CheatsRemote);
        Assert.False(DesktopOptions.Parse([]).ShowMisses);
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(["--host", "--connect", "127.0.0.1"]));
    }

    [Fact]
    public void CampaignHostAndRemoteClientUseDifferentLaunchOptions()
    {
        Assert.Equal("final.route", DesktopOptions.Parse(["--load-campaign", "seed.save", "--menu-route", "final.route"]).MenuRoute);
        var host = DesktopOptions.Parse(["--campaign", "Dark", "--difficulty", "2", "--host", "127.0.0.1:28001"]);
        Assert.Equal("Campaign", host.World);
        Assert.Equal("Dark", host.Campaign);
        Assert.Equal(2, host.Difficulty);
        Assert.NotNull(host.Host);
        var loaded = DesktopOptions.Parse(["--load-campaign", "original.save", "--save-campaign", "remake.save"]);
        Assert.Equal("Campaign", loaded.World);
        Assert.Equal("original.save", loaded.LoadCampaign);
        Assert.Equal("remake.save", loaded.SaveCampaign);
        Assert.Null(DesktopOptions.Parse(["--connect", "127.0.0.1"]).Campaign);
    }

    [Theory]
    [InlineData("--campaign Light --connect 127.0.0.1")]
    [InlineData("--campaign Light --world Csd01")]
    [InlineData("--campaign Light --load-campaign save")]
    [InlineData("--load-campaign save --difficulty 0")]
    [InlineData("--campaign Dark --difficulty 3")]
    [InlineData("--campaign unknown")]
    [InlineData("--difficulty 0")]
    [InlineData("--save-campaign save")]
    [InlineData("--campaign Light --find")]
    public void CampaignLaunchRejectsConflictingParameters(string command) =>
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(command.Split(' ')));

    [Theory]
    [InlineData("--ticks 99999999999")]
    [InlineData("--ticks -1")]
    [InlineData("--ticks lots")]
    [InlineData("--screenshot-phase 99999999999")]
    [InlineData("--difficulty 99999999999")]
    [InlineData("--connect 127.0.0.1:70000")]
    [InlineData("--connect 127.0.0.1:99999999999")]
    [InlineData("--host 70000")]
    [InlineData("--host 0")]
    public void OutOfRangeNumbersAreUsageErrorsNotCrashes(string command) =>
        Assert.Throws<ArgumentException>(() => DesktopOptions.Parse(command.Split(' ')));

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void CommandLineSubtitlesOffSurvivesMenuChanges(bool commandLine, bool preferences, bool expected) =>
        Assert.Equal(expected, DesktopOptions.MergeSubtitlesOff(commandLine, preferences));

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void CommandLineNoVsyncSurvivesMenuChanges(bool commandLine, bool preferences, bool expected) =>
        Assert.Equal(expected, DesktopOptions.MergeVSync(commandLine, preferences));

    [Fact]
    public void ValidNumbersStillParse()
    {
        Assert.Equal(1500, DesktopOptions.Parse(["--ticks", "1500"]).Ticks);
        Assert.Equal(28001, DesktopOptions.Parse(["--connect", "127.0.0.1:28001"]).Connect!.Port);
        Assert.Equal(28001, DesktopOptions.Parse(["--host", "28001"]).Host!.Port);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("--world Csd01 --help --bogus")]
    public void HelpShortCircuitsParsing(string command) =>
        Assert.Throws<HelpRequestedException>(() => DesktopOptions.Parse(command.Split(' ')));
}
