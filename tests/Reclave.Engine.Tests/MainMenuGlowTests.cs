using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Game.Client;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class MainMenuGlowTests
{
    [Theory]
    [InlineData(1, 258, 152)] [InlineData(2, 165, 316)] [InlineData(3, 351, 316)]
    [InlineData(4, 500, 39)] [InlineData(5, 16, 40)]
    public void GlowClipsTenPixelsWithoutMovingTheTextureRelativeToItsButton(int icon, int x, int y)
    {
        var surface = $"*VIDEO_Gui_Main_A-{icon:00}";
        var button = new RegistryNode("WINDOW", "");
        button.SetValue("RGN", $"{x},{y},128,128"); button.SetValue("ICON_SURFACE", surface);
        var menu = new MainMenuAnimation(); menu.Complete(menu.Background, 0); menu.Focus(button);
        var enter = menu.Videos.Single(video => video.Surface == surface);
        var bounds = new Vector4(x, y, 128, 128);
        var sink = new Overlay(); menu.Render(sink, new TextLocalization([]), 0);
        Assert.Equal(bounds, Assert.Single(sink.Surfaces).Bounds);

        menu.Complete(enter, 1); sink = new Overlay();
        menu.Render(sink, new TextLocalization([]), (float)(1 + Math.PI / 5));
        Assert.Equal((surface, bounds), Assert.Single(sink.Surfaces)); // Последний кадр A остаётся на месте.
        var glow = Assert.Single(sink.Glow);
        Assert.Equal(surface + "G", glow.Name);
        Assert.Equal(new Vector4(x + 10, y + 10, 118, 118), glow.Bounds);
        Assert.Equal(new Vector4(10, 10, 118, 118), glow.Source);
        Assert.Equal(0xFFFFFFFFu, glow.Color);
        // Координаты текстуры сохраняются: отступ назначения равен отступу UV.
        Assert.Equal(new Vector2(x, y), new Vector2(glow.Bounds.X - glow.Source!.Value.X, glow.Bounds.Y - glow.Source.Value.Y));

        menu.Focus(null); sink = new Overlay(); menu.Render(sink, new TextLocalization([]), 2);
        Assert.Empty(sink.Glow); Assert.Equal((surface + "C", bounds), Assert.Single(sink.Surfaces));
    }

    private sealed class Overlay : IOverlaySink
    {
        public float HudScale => 1;
        public List<(string Name, Vector4 Bounds)> Surfaces { get; } = [];
        public List<(string Name, Vector4 Bounds, Vector4? Source, uint Color)> Glow { get; } = [];
        public void Rectangle(Vector4 rectangle, uint color) { }
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) => Surfaces.Add((name, rectangle));
        public void AdditiveSurface(string name, Vector4 rectangle, uint color, float time) => Glow.Add((name, rectangle, null, color));
        public void AdditiveImage(string name, Vector4 rectangle, uint color, Vector4? source = null) => Glow.Add((name, rectangle, source, color));
        public void Image(string name, Vector4 rectangle, uint color, Vector4? source = null) { }
        public void Model(string name, Vector4 rectangle, float time) { }
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600,
            bool centered = true, bool outline = true) { }
    }
}
