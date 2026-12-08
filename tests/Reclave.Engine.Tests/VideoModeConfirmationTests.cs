using Reclave.Engine;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class VideoModeConfirmationTests
{
    private static FrontendWindow Pending()
    {
        var window = OptionsWindowTests.Window(new PlayerPreferences());
        window.Update(2); window.Select("OPTION_GROUP_1"); window.Select("OPTION_13"); window.AdjustOption(-1);
        window.Back();
        Assert.Equal(new FrontendAction("applyvideomode"), window.Update(3));
        Assert.Null(window.Update(3));
        window.BeginVideoModeConfirmation(3);
        return window;
    }

    [Fact]
    public void DeviceChangeIsRequestedOnlyWhenLeavingChangedGroup()
    {
        var window = OptionsWindowTests.Window(new PlayerPreferences());
        window.Select("OPTION_GROUP_1"); window.Select("OPTION_13"); window.AdjustOption(-1);
        Assert.Null(window.Update(2)); Assert.True(window.EditingOptions);
        window.Back(); Assert.Equal("OPTIONS", window.Name); Assert.False(window.EditingOptions);
        Assert.Equal(new FrontendAction("applyvideomode"), window.Update(3));
        Assert.Null(window.Update(4));
        window.RejectVideoMode(); Assert.Equal(new VideoMode(1920,1080,144), window.SelectedVideoMode);
        window.Select("OPTION_GROUP_1"); window.Back(); Assert.Null(window.Update(5));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void NoAndEscapeRestorePriorModeAndNeverAcceptByDefault(bool escape)
    {
        var window = Pending();
        Assert.Equal("DIALOG", window.ActiveWindow); Assert.Equal("No", window.DialogFocus);
        Assert.Equal(10, window.VideoModeConfirmationSeconds);
        Assert.Null(window.AdjustOption(1)); Assert.Null(window.Select("OPTION_GROUP_0"));
        window.Update(3.21);
        Assert.Equal(new FrontendAction("revertvideomode"), escape ? window.Cancel() : window.Confirm());
        Assert.False(window.DialogOpen); Assert.False(window.VideoModeConfirmationOpen);
        Assert.Equal(new VideoMode(1920,1080,144), window.SelectedVideoMode);
        Assert.Null(window.Update(20));
    }

    [Fact]
    public void TimeoutRestoresEvenWhenHostClockSkipsManyFrames()
    {
        var window = Pending();
        Assert.Null(window.Update(12.99)); Assert.Equal(1, window.VideoModeConfirmationSeconds);
        Assert.Equal(new FrontendAction("revertvideomode"), window.Update(13));
        Assert.Equal(new VideoMode(1920,1080,144), window.SelectedVideoMode);
        window = Pending(); Assert.Equal(new FrontendAction("revertvideomode"), window.Update(1000));
    }

    [Fact]
    public void ExplicitYesCommitsBaselineAndLaterRejectedChangeReturnsToIt()
    {
        var window = Pending(); window.Update(3.21);
        Assert.Equal(new FrontendAction("keepvideomode"), window.Select("Yes"));
        Assert.False(window.VideoModeConfirmationOpen); Assert.False(window.DialogOpen);
        Assert.Equal(new VideoMode(800,600,60), window.SelectedVideoMode);
        Assert.Null(window.Update(30));
        window.Select("OPTION_GROUP_1"); window.Back(); Assert.Null(window.Update(31));
        window.Select("OPTION_GROUP_1"); window.Select("OPTION_13"); window.AdjustOption(1); window.Back();
        Assert.Equal(new FrontendAction("applyvideomode"), window.Update(32));
        window.BeginVideoModeConfirmation(32);
        Assert.Equal(new FrontendAction("revertvideomode"), window.Cancel());
        Assert.Equal(new VideoMode(800,600,60), window.SelectedVideoMode);
    }

    [Fact]
    public void CatalogCannotBeReplacedDuringPendingOrConfirmedDeviceChange()
    {
        var window = OptionsWindowTests.Window(new PlayerPreferences());
        window.Select("OPTION_GROUP_1"); window.Select("OPTION_13"); window.AdjustOption(-1); window.Back();
        Assert.Throws<InvalidOperationException>(() => window.SetVideoModes([],default,0));
        window.Update(3); window.BeginVideoModeConfirmation(3);
        Assert.Throws<InvalidOperationException>(() => window.SetVideoModes([],default,0));
        Assert.Equal(new VideoMode(800,600,60), window.SelectedVideoMode);
        window.Cancel(); window.SetVideoModes([],default,0);
    }

    [Fact]
    public void InvalidClockOrMissingChangeCannotOpenConfirmation()
    {
        var window = OptionsWindowTests.Window(new PlayerPreferences());
        Assert.Throws<InvalidOperationException>(() => window.BeginVideoModeConfirmation(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => window.BeginVideoModeConfirmation(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => window.BeginVideoModeConfirmation(double.PositiveInfinity));
        Assert.False(window.DialogOpen);
    }

    [Fact]
    public void ClosingOrReplacingMenuDropsPendingConfirmationWithoutAcceptingMode()
    {
        var window = Pending(); window.Close();
        Assert.False(window.VideoModeConfirmationOpen); Assert.Null(window.Update(20));
        window = Pending(); window.Open("MENU");
        Assert.False(window.VideoModeConfirmationOpen); Assert.False(window.DialogOpen);
        Assert.Equal(new VideoMode(1920,1080,144), window.SelectedVideoMode);
    }

    [Fact]
    public void VideoPreferenceRoundTripsAndRejectedInputDoesNotOverwriteIt()
    {
        var path = Path.Combine(Path.GetTempPath(), "reclave-video-" + Guid.NewGuid().ToString("N") + ".cfg");
        try
        {
            var preferences = new PlayerPreferences(); Assert.Null(preferences.VideoMode);
            preferences.SetVideoMode(1920,1080,144); preferences.Save(path);
            Assert.Contains("VID_MODE=1920 1080 32 144", File.ReadAllLines(path));
            Assert.Equal(preferences.VideoMode, PlayerPreferences.Load(path).VideoMode);
            File.AppendAllLines(path,["VID_MODE=Desktop", "VID_MODE=0 600 32 60", "VID_MODE=800 600 8 60", "VID_MODE=800 600 32 -1", "VID_MODE=999999999999 600 32 60"]);
            Assert.Equal(preferences.VideoMode, PlayerPreferences.Load(path).VideoMode);
            Assert.Throws<ArgumentOutOfRangeException>(() => preferences.SetVideoMode(0,1080,144));
            Assert.Throws<ArgumentOutOfRangeException>(() => preferences.SetVideoMode(1920,-1,144));
            Assert.Throws<ArgumentOutOfRangeException>(() => preferences.SetVideoMode(1920,1080,-1));
            Assert.Equal("1920 1080 32 144",preferences.VideoMode);
        }
        finally { File.Delete(path); }
    }
}
