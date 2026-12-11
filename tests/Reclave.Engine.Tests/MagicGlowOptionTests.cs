using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Game.Client;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// Ремейк (decisions.md 58): переключатель «Magic glow» страницы «Remake» — свет снарядов, лучей и
/// щитов посохов; по умолчанию включён, хранится в REMAKE_MAGICGLOW.
/// </summary>
public sealed class MagicGlowOptionTests
{
    [Fact]
    public void RemakeOptionStartsOnAndRoundTripsLocally()
    {
        Assert.True(new PlayerPreferences().MagicGlow);
        Assert.Equal(1, new PlayerPreferences().OptionValue(32));
        Assert.True(new SceneSettings().MagicGlow);
        var root = Path.Combine(Path.GetTempPath(), "reclave-magic-glow-" + Guid.NewGuid());
        try
        {
            var original = Path.Combine(root, "Sbz1"); Directory.CreateDirectory(original);
            var local = Path.Combine(root, "local.cfg");
            var preferences = PlayerPreferences.Load(local, original);
            Assert.True(preferences.MagicGlow);
            preferences.SetOption(32, 0); Assert.False(preferences.MagicGlow);
            preferences.Save(local); Assert.Contains("REMAKE_MAGICGLOW=0", File.ReadAllLines(local));
            Assert.False(PlayerPreferences.Load(local, original).MagicGlow);
            File.WriteAllText(local, "REMAKE_MAGICGLOW=1\n"); Assert.True(PlayerPreferences.Load(local, original).MagicGlow);
            var settings = new SceneSettings();
            settings.ApplyRemakeOptions(preferences); Assert.False(settings.MagicGlow);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void RemakeSectionSwitchesMagicGlowOnAndOff()
    {
        var preferences = new PlayerPreferences(); var window = OptionsWindowTests.Window(preferences);
        window.Select("OPTION_GROUP_6"); window.Select("OPTION_32");
        Assert.Null(window.AdjustOption(1));
        Assert.Equal(new FrontendAction("option", "32"), window.AdjustOption(-1)); Assert.False(preferences.MagicGlow);
        Assert.Null(window.AdjustOption(-1));
        Assert.Equal(new FrontendAction("option", "32"), window.AdjustOption(1)); Assert.True(preferences.MagicGlow);
    }

    [Fact]
    public void AMagicGlowIsALightUnlessTheBackendDropsIt()
    {
        // A sink that does not know the option takes the glow as any light.
        var sink = new LightSink();
        ((IRenderSink)sink).AddMagicGlow(new Vector3(1, 2, 3), new Vector3(0.5f), 100);
        Assert.Equal((new Vector3(1, 2, 3), new Vector3(0.5f), 100f), Assert.Single(sink.Lights));
    }

    // ReviewV10 R-6: the switch of the option in the renderer.
    [Fact]
    public void TheRendererDropsTheGlowWhenTheOptionIsOff()
    {
        var sink = new LightSink();
        new SceneSettings { MagicGlow = false }.AddMagicGlow(sink, new Vector3(1, 2, 3), new Vector3(0.5f), 100);
        Assert.Empty(sink.Lights);
        new SceneSettings { MagicGlow = true }.AddMagicGlow(sink, new Vector3(1, 2, 3), new Vector3(0.5f), 100);
        Assert.Equal((new Vector3(1, 2, 3), new Vector3(0.5f), 100f), Assert.Single(sink.Lights));
    }

    private sealed class LightSink : IRenderSink
    {
        public List<(Vector3 Position, Vector3 Color, float Radius)> Lights { get; } = [];

        public void AddWorld(int model) { }

        public void AddSky(int model, int flags) { }

        public void SetFog(in ViewFog fog) { }

        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) { }

        public void AddModel(string model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) { }

        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) { }

        public void AddLight(Vector3 position, Vector3 color, float radius, bool force = false) => Lights.Add((position, color, radius));
    }
}
