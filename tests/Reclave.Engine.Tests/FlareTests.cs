using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Rendering;
using Microsoft.Xna.Framework.Graphics;
using Xunit;
using System.Text.Json;
using Xna = Microsoft.Xna.Framework;

namespace Reclave.Engine.Tests;

public sealed class FlareTests
{
    [Theory]
    [InlineData("Flare.json", 152)]
    [InlineData("FlareCamera.json", 0)]
    public void ProjectionAndOcclusionMatchOriginalX86(string fixture, int callbacks)
    {
        using var stream = typeof(FlareTests).Assembly.GetManifestResourceStream(fixture)!;
        using var data = JsonDocument.Parse(stream);
        var errors = new List<string>();
        foreach (var row in Fixture.Rows(data.RootElement, "Projection"))
        {
            var width = row.GetProperty("Width").GetInt32(); var height = row.GetProperty("Height").GetInt32();
            var near = row.GetProperty("Near").GetSingle(); var far = row.GetProperty("Far").GetSingle();
            var projection = Xna.Matrix.CreatePerspectiveFieldOfView(1, (float)width / height, near, far);
            projection.M11 = row.GetProperty("ScaleX").GetSingle() / width;
            projection.M22 = row.GetProperty("ScaleY").GetSingle() / height;
            var camera = Xna.Matrix.Identity;
            if (row.TryGetProperty("View", out var matrix))
            {
                var v = matrix.EnumerateArray().Select(n => n.GetSingle()).ToArray();
                camera = new(v[0],v[1],v[2],v[3],v[4],v[5],v[6],v[7],v[8],v[9],v[10],v[11],v[12],v[13],v[14],v[15]);
            }
            var view = new FrameView(camera, projection, Xna.Vector3.Zero, 0, FarPlane: far);
            var position = Fixture.Rows(row, "Position").Select(v => v.GetSingle()).ToArray();
            var animation = new ModelAnimation { Anim0 = row.GetProperty("Size").GetInt16(), Anim1 = row.GetProperty("Range").GetInt16(), Colors0 = row.GetProperty("Color").GetUInt32(), Colors1 = 8 };
            var accepted = FlareModel.Project(new(position[0],position[1],position[2]), animation, view, new Viewport(10,20,width,height), out var quad);
            var label = $"{width}x{height}/{position[0]},{position[1]},{position[2]}/range{animation.Anim1}";
            if (accepted != row.GetProperty("Accepted").GetBoolean()) { errors.Add($"{label}: acceptance {accepted}"); continue; }
            if (!accepted) { continue; }
            var expectedColor = row.GetProperty("OutputColor").GetUInt32();
            if (quad.Color != expectedColor) { errors.Add($"{label}: color {quad.Color:X8}, expected {expectedColor:X8}"); }
            var relative = Fixture.Rows(row, "Relative").Select(v => v.GetSingle()).ToArray();
            Assert.InRange(MathF.Abs(quad.Relative.X - relative[0]), 0, .0003f);
            Assert.InRange(MathF.Abs(quad.Relative.Y - relative[1]), 0, .0003f);
            Assert.InRange(MathF.Abs(quad.HalfSize - row.GetProperty("HalfSize").GetSingle()), 0, .0003f);
            Assert.Equal(row.GetProperty("Depth").GetSingle(), quad.Depth);
            Assert.Equal(row.GetProperty("DepthOffset").GetSingle(), quad.DepthOffset);
        }
        var callbackRows = data.RootElement.GetProperty("Callbacks");
        Assert.True(callbackRows.ValueKind == JsonValueKind.Array);
        Assert.Equal(callbacks, callbackRows.GetArrayLength());
        foreach (var row in callbackRows.EnumerateArray())
        {
            var visible = row.GetProperty("Visible").GetInt32(); var samples = row.GetProperty("Samples").GetInt32();
            Assert.Equal(visible > 0, row.GetProperty("Drawn").GetBoolean());
            if (visible == 0) { continue; }
            var actual = FlareModel.OccludedColor(row.GetProperty("InitialColor").GetUInt32(), visible, samples * samples);
            var expected = row.GetProperty("OutputColor").GetUInt32();
            if (actual != expected) { errors.Add($"callback {visible}/{samples*samples}: color {actual:X8}, expected {expected:X8}"); }
        }
        Assert.True(errors.Count == 0, string.Join('\n', errors));
    }

    [Theory]
    [InlineData(640, 480, 90)]
    [InlineData(1280, 720, 45)]
    [InlineData(1920, 1080, 120)]
    public void ScreenSizeScalesWithViewportAndRangeFadeUsesCameraDepth(int width, int height, int fov)
    {
        var view = View(width, height, fov);
        var animation = new ModelAnimation { Anim0 = 64, Anim1 = 100, Colors0 = 0xFF204060, Colors1 = 8 };
        Assert.True(FlareModel.Project(new Vector3(0, 0, -25), animation, view, new Viewport(10, 20, width, height), out var quad));
        Assert.Equal(new Xna.Vector2(10 + (width / 2), 20 + (height / 2)), quad.Center);
        Assert.Equal(width / 20f, quad.HalfSize);
        Assert.Equal(0xBF204060u, quad.Color);
        Assert.Equal(25, quad.Depth);
        Assert.Equal(8, quad.DepthOffset);
    }

    [Fact]
    public void ProjectionRejectsNearFarAndRangeButZeroRangeDoesNotFade()
    {
        var view = View(640, 480, 90);
        var viewport = new Viewport(0, 0, 640, 480);
        var animation = new ModelAnimation { Anim0 = 64, Anim1 = 20, Colors0 = 0xFFABCDEF };
        Assert.False(FlareModel.Project(new Vector3(0, 0, -.1f), animation, view, viewport, out _));
        Assert.False(FlareModel.Project(new Vector3(0, 0, -21), animation, view, viewport, out _));
        Assert.False(FlareModel.Project(new Vector3(0, 0, -2001), animation with { Anim1 = 0 }, view, viewport, out _));
        Assert.True(FlareModel.Project(new Vector3(0, 0, -25), animation with { Anim1 = 0 }, view, viewport, out var quad));
        Assert.Equal(0xFFABCDEFu, quad.Color);
    }

    [Fact]
    public void OcclusionMultipliesAlreadyFadedAlphaAndPreservesRgb()
    {
        Assert.Equal(0x7F204060u, FlareModel.OccludedColor(0xBF204060, 6, 9));
        Assert.Equal(0x00204060u, FlareModel.OccludedColor(0xBF204060, 0, 9));
        Assert.Equal(0xBF204060u, FlareModel.OccludedColor(0xBF204060, 9, 9));
    }

    [Fact]
    public void RemakeFlaresOptionStartsOnIgnoresOriginalXrFlaresAndRoundTripsLocally()
    {
        // #37: вспышки — настройка страницы «Remake» (REMAKE_FLARES), по умолчанию включена;
        // XR_FLARES=0 установки (environment.cfg), её User.cfg и старых файлов ремейка не действует.
        Assert.True(new PlayerPreferences().Flares); Assert.Equal(1, new PlayerPreferences().OptionValue(30));
        Assert.True(new SceneSettings().Flares);
        var root = Path.Combine(Path.GetTempPath(), "enclave-flare-preference-" + Guid.NewGuid());
        try
        {
            var original = Path.Combine(root, "Sbz1"); Directory.CreateDirectory(original);
            var source = Path.Combine(root, "environment.cfg");
            File.WriteAllText(source, "XR_FLARES=0\nSND_VOLUMEMUSIC=0.1\n");
            File.WriteAllText(Path.Combine(original, "User.cfg"), "XR_FLARES=0\n");
            var local = Path.Combine(root, "local.cfg");
            File.WriteAllText(local, "XR_FLARES=0\n");
            var settings = PlayerPreferences.Load(local, original);
            Assert.True(settings.Flares); Assert.Equal(.7f, settings.MusicVolume);
            settings.Save(local);
            Assert.Contains("REMAKE_FLARES=1", File.ReadAllLines(local));
            Assert.DoesNotContain(File.ReadAllLines(local), line => line.StartsWith("XR_FLARES", StringComparison.Ordinal));
            settings.SetOption(30, 0); Assert.False(settings.Flares); Assert.Equal(0, settings.OptionValue(30));
            settings.Save(local); Assert.Contains("REMAKE_FLARES=0", File.ReadAllLines(local));
            Assert.False(PlayerPreferences.Load(local, original).Flares);
            File.WriteAllText(local, "REMAKE_FLARES=1\n"); Assert.True(PlayerPreferences.Load(local, original).Flares);
            File.WriteAllText(local, "REMAKE_FLARES=0\nREMAKE_FLARES=NaN\n"); Assert.False(PlayerPreferences.Load(local, original).Flares);
            Assert.Equal("XR_FLARES=0\nSND_VOLUMEMUSIC=0.1\n", File.ReadAllText(source));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ModelRegistryRecognizesOriginalFlareTextureAndBounds()
    {
        var model = Assert.IsType<FlareModel>(ProceduralModelClasses.CreateDefault().Create("FLARE", ""));
        Assert.Equal("EFFECTS_FLARE01", model.Texture);
        Assert.Equal(32, model.BoundRadius(default));
        Assert.Equal(new Vector3(-32), model.Box(default).Min);
        Assert.Contains("EFFECTS_FLARE01", model.PrecacheTextures);
    }

    [Fact]
    public void StaleGlErrorsDrainBeforeOwnCallsAndLogOnce()
    {
        var pending = new Queue<uint>(new uint[] { 0x500, 0x501 });
        var log = new List<string>();
        var policy = new GlErrorPolicy(() => pending.Count > 0 ? pending.Dequeue() : 0) { Log = log.Add };
        policy.DrainStale();

        Assert.Empty(pending);
        var entry = Assert.Single(log);
        Assert.Contains("0x500", entry, StringComparison.Ordinal);
        Assert.Contains("0x501", entry, StringComparison.Ordinal);

        // Повторная чужая ошибка очередь чистит, но в журнал больше не пишется.
        pending.Enqueue(0x502);
        policy.DrainStale();
        Assert.Empty(pending);
        Assert.Single(log);
    }

    [Fact]
    public void StaleGlDrainIsBounded()
    {
        var pending = new Queue<uint>(Enumerable.Repeat(0x500u, GlErrorPolicy.MaxDrainedErrors + 4));
        var policy = new GlErrorPolicy(() => pending.Count > 0 ? pending.Dequeue() : 0) { Log = _ => { } };
        policy.DrainStale();

        Assert.Equal(4, pending.Count);
    }

    [Fact]
    public void OwnGlErrorMeansInvisibleAndLogsOnce()
    {
        var log = new List<string>();
        var policy = new GlErrorPolicy(() => 0) { Log = log.Add };

        Assert.False(policy.OwnFailed(0));
        Assert.Empty(log);
        Assert.True(policy.OwnFailed(0x502));
        Assert.True(policy.OwnFailed(0x503));
        var entry = Assert.Single(log);
        Assert.Contains("0x502", entry, StringComparison.Ordinal);
    }

    private static FrameView View(int width, int height, int fov) => new(Xna.Matrix.Identity,
        Xna.Matrix.CreatePerspectiveFieldOfView(Xna.MathHelper.ToRadians(fov), (float)width / height, 1, 2000),
        Xna.Vector3.Zero, 0);
}
