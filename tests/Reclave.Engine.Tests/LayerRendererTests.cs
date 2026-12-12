using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>ReviewV11 I11-5: what the passes of a surface leave in the picture, on a real device.</summary>
public sealed class LayerRendererTests
{
    private static readonly Color Background = new(0, 0, 100);

    [GraphicsFact]
    public void TheWorldsThirtyTwoLightsReachTheShader() => GraphicsHost.Run((device, effect) =>
    {
        // ReviewV9 R9-6: only the budget's number had a test, not that the shader holds as many lights
        // and the effect hands them over.
        Assert.Equal(DynamicLights.Capacity, SceneRenderer.DynamicLightBudget(worldMesh: true));
        Assert.Equal(DynamicLights.Capacity, effect.Parameters["LightPositions"].Elements.Count);
        Assert.Equal(DynamicLights.Capacity, effect.Parameters["LightColors"].Elements.Count);
        var lights = Enumerable.Range(0, DynamicLights.Capacity)
            .Select(i => new FlickerLight(new System.Numerics.Vector3(i, 0, 0), new System.Numerics.Vector3(i / 64f), 4)).ToArray();
        new LayerEffect(effect).SetLights(lights, Matrix.Identity);
        Assert.Equal(DynamicLights.Capacity, effect.Parameters["LightCount"].GetValueSingle());
        var positions = effect.Parameters["LightPositions"].GetValueVector4Array();
        var colors = effect.Parameters["LightColors"].GetValueVector4Array();
        Assert.Equal(new Vector4(31, 0, 0, 0.25f), positions[^1]);
        Assert.Equal(new Vector4(31 / 64f, 31 / 64f, 31 / 64f, 0), colors[^1]);
    });

    [GraphicsFact]
    public void AnUnlitPassLetsGoOfTheLightmapBefore() => GraphicsHost.Run((device, effect) =>
    {
        // ReviewV9 R9-5: the page stayed in the effect's parameter after SetLightmap(null).
        var layer = new LayerEffect(effect);
        using var page = new Texture2D(device, 1, 1);
        layer.SetLightmap(page);
        Assert.Same(page, effect.Parameters["Lightmap"].GetValueTexture2D());
        layer.SetLightmap(null);
        Assert.Null(effect.Parameters["Lightmap"].GetValueTexture2D());
    });

    [GraphicsFact]
    public void ALayerDrawsItsTextureInItsTint() => Draw("WALL", (layers, batch) =>
    {
        Assert.Equal(new Color(200, 100, 0), Picture(layers, batch, Vector4.One));
        Near(new Color(100, 100, 0), Picture(layers, batch, new Vector4(0.5f, 1, 1, 1)));
        // An opaque pass of a body about to go fades over what is behind it.
        Near(new Color(100, 50, 50), Picture(layers, batch, new Vector4(1, 1, 1, 0.5f)));
    });

    [GraphicsFact]
    public void AnAddingLayerAddsToWhatIsBehind() => Draw("GLOW", (layers, batch) =>
        Near(new Color(200, 100, 100), Picture(layers, batch, Vector4.One)));

    [GraphicsFact]
    public void TheDepthFogMixesItsColourAndStopsAtItsMaximum() => Draw("WALL", (layers, batch) =>
    {
        // The quad is at the depth 1, the end of the fog.
        Near(new Color(0, 200, 0), Picture(layers, batch, Vector4.One, new DepthFog(true, 0, 1, 1, new Vector3(0, 200 / 255f, 0))));
        Near(new Color(100, 150, 0), Picture(layers, batch, Vector4.One, new DepthFog(true, 0, 1, 0.5f, new Vector3(0, 200 / 255f, 0))));
        Near(new Color(200, 100, 0), Picture(layers, batch, Vector4.One, new DepthFog(false, 0, 1, 1, new Vector3(0, 200 / 255f, 0))));
    });

    [GraphicsFact]
    public void ALightmapDarkensOnlyALitLayer()
    {
        Draw("LIT", (layers, batch) =>
        {
            using var black = Page(layers.White.GraphicsDevice, Color.Black);
            Near(Color.Black, Picture(layers, batch, Vector4.One, lightmap: black));
            using var white = Page(layers.White.GraphicsDevice, Color.White);
            var lit = Picture(layers, batch, Vector4.One, lightmap: white);
            Assert.True(lit is { R: > 100, B: 0 }, lit.ToString());
            // The lightmaps alone: the texture's colour is gone.
            layers.LightmapsOnly = true;
            var alone = Picture(layers, batch, Vector4.One, lightmap: white);
            Assert.True(alone.R == alone.G && alone.G == alone.B && alone.R > 100, alone.ToString());
        });
        Draw("WALL", (layers, batch) =>
        {
            using var black = Page(layers.White.GraphicsDevice, Color.Black);
            Near(new Color(200, 100, 0), Picture(layers, batch, Vector4.One, lightmap: black));
        });
    }

    [GraphicsFact]
    public void ASurfaceShowsItsBackOnlyWithoutCulling()
    {
        Draw("WALL", (layers, batch) => Assert.Equal(Background, Picture(layers, batch, Vector4.One)), back: true);
        Draw("LEAF", (layers, batch) => Near(new Color(200, 100, 0), Picture(layers, batch, Vector4.One)), back: true);
    }

    [GraphicsFact]
    public void DynamicGeometryDrawsItsOwnRange() => GraphicsHost.Run((device, effect) =>
    {
        using var scene = new Scene(device, effect);
        // The range asked for is the second quad; the first one would show the back and nothing.
        LayerVertex[] source = [.. Quad(back: true), .. Quad(back: false)];
        using var vertices = new VertexBuffer(device, LayerVertex.VertexDeclaration, source.Length, BufferUsage.None);
        vertices.SetData(source);
        using var indices = new IndexBuffer(device, IndexElementSize.SixteenBits, 12, BufferUsage.None);
        indices.SetData((short[])[0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4, 5]);
        var wall = scene.Material("WALL");
        Color Range(int baseVertex, int startIndex) => scene.Picture(() => scene.Layers.DrawDynamic(wall, 0, default, Vector4.One,
            new DynamicDraw(vertices, indices, PrimitiveType.TriangleList, baseVertex, startIndex, 2), source));
        Assert.Equal(new Color(200, 100, 0), Range(6, 6));
        Assert.Equal(Background, Range(0, 6));
        Assert.Equal(Background, Range(6, 0));
    });

    private static void Draw(string surface, Action<LayerRenderer, MeshBatch> test, bool back = false) => GraphicsHost.Run((device, effect) =>
    {
        using var scene = new Scene(device, effect);
        using var vertices = new VertexBuffer(device, LayerVertex.VertexDeclaration, 6, BufferUsage.None);
        vertices.SetData(Quad(back));
        test(scene.Layers, new MeshBatch(scene.Material(surface), -1, vertices, 2, default, Vector2.One));
    });

    private static Color Picture(LayerRenderer layers, MeshBatch batch, Vector4 tint, DepthFog fog = default, Texture2D? lightmap = null) =>
        Scene.Picture(layers.White.GraphicsDevice, layers, () => layers.DrawMaterial(batch, 0, lightmap, fog, tint));

    // Two triangles over the whole target, clockwise from the front.
    private static LayerVertex[] Quad(bool back)
    {
        Vector3[] corners = [new(-1, -1, 0.5f), new(-1, 1, 0.5f), new(1, 1, 0.5f), new(-1, -1, 0.5f), new(1, 1, 0.5f), new(1, -1, 0.5f)];
        if (back) { Array.Reverse(corners); }
        return [.. corners.Select(corner => new LayerVertex(corner, Vector3.Backward, new Vector2(0.5f), new Vector2(0.5f), Color.White))];
    }

    private static Texture2D Page(GraphicsDevice device, Color color)
    {
        var page = new Texture2D(device, 1, 1);
        page.SetData([color]);
        return page;
    }

    // Blending rounds differently from card to card.
    private static void Near(Color expected, Color actual) => Assert.True(
        Math.Abs(expected.R - actual.R) <= 2 && Math.Abs(expected.G - actual.G) <= 2 && Math.Abs(expected.B - actual.B) <= 2, $"{actual}, not {expected}");

    private sealed class Scene : IDisposable
    {
        private readonly GraphicsDevice _device;
        private readonly Texture2D _white;
        private readonly TextureCache _textures;
        private readonly MaterialStateCache _states = new();
        private readonly Reclave.Formats.Images.TextureContainer _container;
        private readonly Surface[] _surfaces;

        public Scene(GraphicsDevice device, Effect effect)
        {
            _device = device;
            _white = Page(device, Color.White);
            _container = TextureCacheTests.Container(0, 0, ("ORANGE", [TextureCacheTests.Mip(1, 1, 0, 100, 200, 255)]));
            _textures = new TextureCache(device, _container);
            TextureBindings.Invalidate(device);
            Layers = new LayerRenderer(device, new LayerEffect(effect), _white);
            _surfaces =
            [
                Surface("WALL", "", ""),
                Surface("LIT", "LIGHTING", "LIGHTING"),
                Surface("GLOW", "TRANSPARENT", "", "ADD"),
                Surface("LEAF", "NOCULL", ""),
            ];
        }

        public LayerRenderer Layers { get; }

        public SurfaceMaterial Material(string name) => new(_surfaces.Single(surface => surface.Name == name), _textures, _white, _states);

        public Color Picture(Action draw) => Picture(_device, Layers, draw);

        public static Color Picture(GraphicsDevice device, LayerRenderer layers, Action draw)
        {
            using var target = new RenderTarget2D(device, 4, 4, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8);
            device.SetRenderTarget(target);
            try
            {
                device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Background, 1, 0);
                layers.SetSamplers();
                layers.SetTransform(Matrix.Identity, Vector3.Zero);
                draw();
            }
            finally { device.SetRenderTarget(null); }

            var pixels = new Color[16];
            target.GetData(pixels);
            Assert.All(pixels, pixel => Assert.Equal(pixels[0], pixel));
            return new Color(pixels[0].R, pixels[0].G, pixels[0].B);
        }

        public void Dispose()
        {
            Layers.Dispose();
            _states.Dispose();
            _textures.Dispose();
            _container.Dispose();
            _white.Dispose();
        }

        private static Surface Surface(string name, string flags, string layerFlags, string mode = "REPLACE")
        {
            var surface = new TestSurface(name, flags, layerFlags, mode);
            return surface.Read();
        }
    }

    private sealed record TestSurface(string Name, string Flags, string LayerFlags, string Mode)
    {
        public Surface Read() => Assert.Single(SurfaceText.Read(EntityText.Parse($$"""
            {
                "CLASSNAME" "SURFACE"
                "NAME" "{{Name}}"
                "FLAGS" "{{Flags}}"
                {
                    "CLASSNAME" "TLAYER"
                    "TEXTURE" "ORANGE"
                    "FLAGS" "{{LayerFlags}}"
                    "RASTERMODE" "{{Mode}}"
                }
            }
            """)));
    }
}
