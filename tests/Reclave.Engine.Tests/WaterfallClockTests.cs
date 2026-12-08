using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Formats.Worlds;
using Reclave.Formats.Surfaces;
using Reclave.Game.Client;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class WaterfallClockTests
{
    private const string Drops = "particles:SU=p_waterbeed05,DU=1.08,AX=0 0 -400,PP=3,FL=align";
    private const string Spray = "particles:SU=p_smokeblob01b,DU=1.08,AX=0 0 -400,PP=2";

    [Theory]
    [InlineData(233, Drops)]
    [InlineData(234, Spray)]
    public void WaterfallParticlesKeepContinuousAgeAcrossPathLoops(int path, string model)
    {
        using var game = Scene("Zuranas_Mansion", path, model);
        foreach (var session in game.Clients) { ProceduralModelClasses.CreateDefault().RegisterWith(session.World.Models); }
        game.Load();
        var source = game.World.FindAll("waterfall").Single();
        var previous = new[] { -1f, -1f };
        for (var tick = 0; tick < 100; tick++)
        {
            game.Frame();
            for (var clientIndex = 0; clientIndex < 2; clientIndex++)
            {
                var client = game.Clients[clientIndex].World; var copy = client[source.Index]!;
                var sink = new Sink(); copy.Class.OnRender(copy, client, sink);
                Assert.True(sink.Animation.Time0 > previous[clientIndex], $"tick={tick}, previous={previous[clientIndex]}, now={sink.Animation.Time0}");
                previous[clientIndex] = sink.Animation.Time0;
                if (tick < 40) { continue; }
                var particles = Assert.IsType<ParticlesModel>(client.Models.Find(client.Resources, copy.Core.Model0));
                var frame = new ProceduralFrame(new DynamicGeometry { View = new GeometryView(new(0, -200, 50), Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, 4000, default) { ViewportScale = 640 } }, new NoMaterials());
                particles.Render(frame, sink.Animation, copy.WorldMatrix);
                Assert.True(frame.Geometry.Particles > 10);
                var history = Assert.IsType<ParticleHistory>(copy.ModelInstance(0));
                Assert.True(history.Count > 5);
            }
        }
    }

    [Theory]
    [InlineData("Other", 233, Drops, true)]
    [InlineData("Zuranas_Mansion", 235, Drops, true)]
    [InlineData("Zuranas_Mansion", 233, "particles:SU=Other,FL=align", true)]
    [InlineData("Zuranas_Mansion", 233, "particles:SU=p_waterbeed05,FL=align+ct", false)]
    public void OtherCarriersAndExplicitClockSettingsArePreserved(string world, int path, string model, bool takesCarrierTime)
    {
        using var game = Scene(world, path, model);
        var source = game.World.FindAll("waterfall").Single();
        var name = game.World.Resources.NameOf(source.Core.Model0);
        Assert.Equal("CTM:" + model, name);
        var registry = new ClientModelRegistry(); ProceduralModelClasses.CreateDefault().RegisterWith(registry);
        Assert.Equal(takesCarrierTime, registry.Find(name)!.TakesCarrierTime);
    }

    private static Harness Scene(string world, int path, string model)
    {
        var paths = Enumerable.Range(0, 236).Select(_ => new[] { new[] {
            new PathKey(0, new(0, 0, 50), Quaternion.Identity), new PathKey(1, new(0, 0, 50), Quaternion.Identity) } }).ToArray();
        var files = TestWorld.Files(); files.AddWorld(world, TestBsp.RoomWorld(paths));
        return new Harness(2, files: files, world: world, level: [
            TestWorld.Node("world", ("CLASSNAME", "worldspawn"), ("BSPMODELINDEX", "0")),
            TestWorld.Node("waterfall", ("CLASSNAME", "engine_path"), ("TARGETNAME", "waterfall"),
                ("RESOURCEDATA", path.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("MODEL", model), ("FLAGS", "autostart+loop"))]);
    }

    private sealed class Sink : IRenderSink
    {
        public ModelAnimation Animation;
        public void AddWorld(int model) { }
        public void AddSky(int model, int flags) { }
        public void SetFog(in ViewFog fog) { }
        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) => Animation = animation;
        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) { }
    }

    private sealed class NoMaterials : IProceduralMaterials
    {
        public SurfaceMaterial? Surface(string name) => null;
        public SurfaceMaterial? Texture(string name, RasterMode mode, bool depthWrite = false) => null;
        public void PrecacheTexture(string name) { }
    }
}
