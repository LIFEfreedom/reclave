using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class OptionsWidgetsTests
{
    [Theory]
    [InlineData(0,23,2,20,190)] [InlineData(1,7,5,10,353)]
    [InlineData(2,20,2,10,190)] [InlineData(2,21,3,10,244)]
    [InlineData(3,15,0,3,82)] [InlineData(3,16,1,3,135)]
    [InlineData(4,4,0,10,82)] [InlineData(4,5,1,10,135)]
    public void OriginalScalarRangesPlaceOneSharedMarkerAtBothEnds(int group, int id, int row, int maximum, int y)
    {
        var preferences = new PlayerPreferences(); var window = OptionsWindowTests.Window(preferences);
        window.Select("OPTION_GROUP_" + group); window.Select("OPTION_" + id);
        var marker = window.OptionsAnimation!.SliderVideo;
        Assert.Equal("*VIDEO_GUI_Options_M", marker!.Value.Surface); Assert.False(marker.Value.Sound); Assert.False(marker.Value.Loop);
        foreach (var value in new[] { 0,maximum })
        {
            preferences.SetOption(id,value,8); window.SetPreferences(preferences);
            Assert.Equal(marker,window.OptionsAnimation.SliderVideo);
            var sink = new Overlay(); window.Render(sink,2);
            var image = Assert.Single(sink.Images, image => image.Name == marker.Value.Surface && image.Bounds.Y == y);
            Assert.Equal(new Vector4(value == 0 ? 448 : 550,y,32,32),image.Bounds);
            Assert.Equal(0xFF7F7F7Fu,image.Color);
        }
        Assert.Equal("*VIDEO_GUI_Options_A" + (row+1) + "A",window.OptionsAnimation.LeftArrow!.Value.Surface);
    }

    [Fact]
    public void ArrowPairFollowsValueRowAndIsAbsentForCommandsOrRootPreview()
    {
        var window = OptionsWindowTests.Window(new PlayerPreferences()); var animation = window.OptionsAnimation!;
        Assert.Null(animation.LeftArrow); Assert.NotNull(animation.SliderVideo);
        window.Select("OPTION_GROUP_0"); Assert.Null(animation.LeftArrow);
        window.Select("OPTION_DEFAULTBINDING"); Assert.Null(animation.LeftArrow); window.Cancel();
        window.Select("OPTION_23");
        Assert.Equal("*VIDEO_GUI_Options_A3A",animation.LeftArrow!.Value.Surface);
        Assert.Equal("*VIDEO_GUI_Options_A3B",animation.RightArrow!.Value.Surface);
        var arrow = animation.LeftArrow; window.AdjustOption(1); Assert.Equal(arrow,animation.LeftArrow);
        var sink = new Overlay(); window.Render(sink,2);
        Assert.Contains(sink.Images,image => image.Name == arrow!.Value.Surface && image.Bounds == new Vector4(440,190,32,32));
        Assert.Contains(sink.Images,image => image.Name == animation.RightArrow!.Value.Surface && image.Bounds == new Vector4(560,190,32,32));
        window.Back(); Assert.Null(animation.LeftArrow);
        window.Select("OPTION_GROUP_3"); Assert.Equal("*VIDEO_GUI_Options_A1A",animation.LeftArrow!.Value.Surface);
        window.Select("OPTION_16"); Assert.Equal("*VIDEO_GUI_Options_A2A",animation.LeftArrow!.Value.Surface);
    }

    [Theory]
    [InlineData(0)] [InlineData(3)]
    public void MarkerAtScaleEndIsDrawnOverTheArrowItOverlaps(int value)
    {
        var preferences = new PlayerPreferences(); var window = OptionsWindowTests.Window(preferences);
        window.Select("OPTION_GROUP_3"); window.Select("OPTION_15");
        preferences.SetOption(15,value,8); window.SetPreferences(preferences);
        var animation = window.OptionsAnimation!; var sink = new Overlay(); window.Render(sink,2);
        var arrow = value == 0 ? animation.LeftArrow!.Value.Surface : animation.RightArrow!.Value.Surface;
        var arrowIndex = sink.Images.FindIndex(image => image.Name == arrow && image.Bounds.Y == 82);
        var markerIndex = sink.Images.FindIndex(image => image.Name == animation.SliderVideo!.Value.Surface && image.Bounds.Y == 82);
        Assert.InRange(arrowIndex,0,int.MaxValue); Assert.True(markerIndex > arrowIndex);
    }

    [Fact]
    public void UnsupportedChoicesAndOutroDoNotKeepValueDecoders()
    {
        var window = OptionsWindowTests.Window(new PlayerPreferences()); var animation = window.OptionsAnimation!;
        window.SetVideoModes([],default,0); window.Select("OPTION_GROUP_1");
        Assert.Equal("*VIDEO_GUI_Options_A2A", animation.LeftArrow!.Value.Surface);
        window.Back(); window.Select("OPTION_GROUP_3"); window.Select("OPTION_26"); Assert.Null(animation.LeftArrow);
        window.Back(); window.Select("OPTION_GROUP_5"); Assert.Null(animation.SliderVideo);
        window.Back(); window.Back(); OptionsWindowTests.SaveForExit(window); Assert.Null(animation.SliderVideo); Assert.Null(animation.LeftArrow);
        Assert.Single(animation.Videos); Assert.True(animation.Exiting);
    }

    private sealed class Overlay : IOverlaySink
    {
        public float HudScale => 1;
        public List<(string Name,Vector4 Bounds,uint Color)> Images { get; } = [];
        public void Image(string name,Vector4 rectangle,uint color,Vector4? source = null) => Images.Add((name,rectangle,color));
        public void Rectangle(Vector4 rectangle,uint color) { }
        public void Surface(string name,Vector4 rectangle,uint color,float time,float fill = 1) { }
        public void Model(string name,Vector4 rectangle,float time) { }
        public void Text(string font,string text,Vector2 position,float size,uint color,float width = 600,bool centered = true,bool outline = true) { }
    }
}
