using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Formats.Tests;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// ReviewV11 I11-5: whole frames of a synthetic level on a real device — from the server's world through
/// the client's passes to the pixels — and what the renderer keeps of a level when it goes.
/// </summary>
public sealed class SceneRendererTests : IDisposable
{
    private static readonly Color Clear = new(1, 2, 3);
    private readonly string _install = Directory.CreateTempSubdirectory("reclave-scene-").FullName;

    public SceneRendererTests() => File.WriteAllBytes(Path.Combine(_install, "CompiledTextures.xtc"),
        XtcBuilder.Build(("WALL_TEX", [TextureCacheTests.Mip(1, 1, 0, 100, 200, 255)])));

    public void Dispose() => Directory.Delete(_install, true);

    [GraphicsFact]
    public void AFrameShowsTheLevelAroundTheEye() => GraphicsHost.Run((device, effect) =>
    {
        using var level = new Level(_install, device, effect);

        // From inside the room its wall fills the picture; from outside, the walls turn their backs.
        Assert.All(level.Frame(new Vector3(0, 0, 100), Vector3.UnitX), pixel => Assert.Equal(new Color(200, 100, 0), pixel));
        Assert.Equal((36, 12), level.Renderer.WorldGeometry);
        Assert.Equal((1, 1, 0, 1), level.Renderer.ResidentResources);
        Assert.All(level.Frame(new Vector3(500, 0, 100), Vector3.UnitX), pixel => Assert.Equal(Clear, pixel));
        Assert.Empty(level.Log);
    });

    [GraphicsFact]
    public void ALevelThatGoesLeavesNothingOnTheDevice() => GraphicsHost.Run((device, effect) =>
    {
        using var level = new Level(_install, device, effect);
        level.Frame(new Vector3(0, 0, 100), Vector3.UnitX);
        level.Renderer.UnloadWorld();
        Assert.Equal((0, 0, 0, 0), level.Renderer.ResidentResources);
        Assert.Contains(level.Log, line => line.StartsWith("Ресурсы карты выгружены", StringComparison.Ordinal));
        Assert.DoesNotContain(level.Log, line => line.StartsWith("После выгрузки карты", StringComparison.Ordinal));

        // The next level is drawn anew, with the eye where the one before had no room.
        level.Change("Hall");
        Assert.All(level.Frame(new Vector3(300, 0, 100), Vector3.UnitX), pixel => Assert.Equal(new Color(200, 100, 0), pixel));
        Assert.Equal((1, 1, 0, 1), level.Renderer.ResidentResources);

        // A level that changes under the renderer takes the old one's resources with it.
        level.Change("Room");
        level.Frame(new Vector3(0, 0, 100), Vector3.UnitX);
        Assert.Equal((1, 1, 0, 1), level.Renderer.ResidentResources);
    });

    [GraphicsFact]
    public void TheOptionsOfTheMenuReachTheLoadedLevel() => GraphicsHost.Run((device, effect) =>
    {
        using var level = new Level(_install, device, effect);
        level.Frame(new Vector3(0, 0, 100), Vector3.UnitX);

        level.Renderer.SetSplineDetail(5);
        Assert.Equal(1, level.Renderer.SplineDetail);
        Assert.Equal(0, level.Renderer.ResidentResources.BspMeshes);
        level.Frame(new Vector3(0, 0, 100), Vector3.UnitX);
        Assert.Equal(1, level.Renderer.ResidentResources.BspMeshes);

        level.Renderer.SetSurfaceOptions(0);
        Assert.Equal(0, level.Renderer.ResidentResources.BspMeshes);
        level.Renderer.SetTexturePicmip(0, 1);
        level.Renderer.SetAnisotropy(4);
        Assert.All(level.Frame(new Vector3(0, 0, 100), Vector3.UnitX), pixel => Assert.Equal(new Color(200, 100, 0), pixel));
    });

    private sealed class Level : IDisposable
    {
        private static readonly RegistryNode[] Objects = [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))];
        private readonly GraphicsDevice _device;
        private readonly Harness _harness;

        public Level(string install, GraphicsDevice device, Effect effect)
        {
            _device = device;
            var files = new ResourceManager(install, TestWorld.Templates());
            files.AddWorld("Room.xw", TestBsp.RoomWorld());
            files.AddWorld("Hall.xw", TestBsp.RoomWorld(half: 400));
            _harness = new Harness(1, files: files, level: [.. Objects], world: "Room");
            _harness.Load();
            Renderer = new SceneRenderer(device, effect, files, new SceneSettings()) { Log = Log.Add };
            Renderer.RegisterModels(Client.Models);
        }

        public List<string> Log { get; } = [];

        public SceneRenderer Renderer { get; }

        private ClientWorld Client => _harness.Clients[0].World;

        public void Change(string world)
        {
            _harness.World.ChangeWorld(world, [.. Objects]);
            _harness.Load();
        }

        public Color[] Frame(Vector3 eye, Vector3 forward)
        {
            _harness.Frame();
            using var target = new RenderTarget2D(_device, 8, 8, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8);
            _device.SetRenderTarget(target);
            try
            {
                var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.PiOver2, 1, 4, 4096);
                Renderer.Begin(Client, new FrameView(Matrix.CreateLookAt(eye, eye + forward, Vector3.UnitZ), projection, eye, Client.SurfaceTime, 90, 4096));
                Client.Render(Renderer, new System.Numerics.Vector3(eye.X, eye.Y, eye.Z));
                Renderer.End(Clear);
            }
            finally { _device.SetRenderTarget(null); }

            var pixels = new Color[64];
            target.GetData(pixels);
            return pixels;
        }

        public void Dispose()
        {
            Renderer.Dispose();
            _harness.Dispose();
        }
    }
}
