using Reclave.Formats.DataFiles;
using Reclave.Formats.Skies;
using Reclave.Formats.Surfaces;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Reclave.Rendering;

/// <summary>
/// Draws a world's sky (CXR_Model_Sky, analysis/formats/sky.md) around the camera before the level:
/// layers in order of priority, each a fill box, a cloud plane or a sky box textured by its surface
/// from Surf_Sky_*.xtx. Sky faces of the level stay unrasterized (Invisible).
/// </summary>
public sealed class SkyRenderer
{
    private readonly SkyDefinition _sky;
    private readonly Dictionary<string, SurfaceMaterial> _materials = new(StringComparer.OrdinalIgnoreCase);
    private (SkyLayerKey? Key, SkyLayer Layer, int Order)[] _sorted = [];
    private readonly LayerVertex[] _quad = new LayerVertex[6];

    private SkyRenderer(SkyDefinition sky, SurfaceContainer surfaces, TextureCache textures, Texture2D white, MaterialStateCache states, SceneSettings? settings)
    {
        _sky = sky;
        foreach (var key in sky.Layers.SelectMany(layer => layer.Keys))
        {
            if (!_materials.ContainsKey(key.Surface) && surfaces.Find(key.Surface) is { } surface)
            {
                _materials[key.Surface] = new SurfaceMaterial(surface, textures, white, states, settings);
            }
        }
    }

    public string Name { get; private init; } = "";

    /// <summary>The sky named by the world's SKY_INDOOR object, or null when there is none or it is not installed.</summary>
    public static SkyRenderer? Load(string skiesDirectory, string? skyName, TextureCache textures, Texture2D white, MaterialStateCache states, SceneSettings? settings = null)
    {
        if (string.IsNullOrWhiteSpace(skyName) || !Directory.Exists(skiesDirectory))
        {
            return null;
        }

        var file = Directory.EnumerateFiles(skiesDirectory, skyName + ".xrg")
            .FirstOrDefault() ?? DataPath.EnumerateFiles(skiesDirectory, "*.xrg")
            .FirstOrDefault(path => string.Equals(Path.GetFileNameWithoutExtension(path), skyName, StringComparison.OrdinalIgnoreCase));
        if (file is null)
        {
            return null;
        }

        // The engine loads Surf_<sky>.xtx (MXR.dll 10037810); the other sky files fill any gaps.
        var surfaces = new SurfaceContainer();
        if (DataPath.Find(skiesDirectory, "Surf_" + Path.GetFileNameWithoutExtension(file) + ".xtx") is { } own)
        {
            surfaces.Add(SurfaceText.Load(own));
        }

        foreach (var path in DataPath.EnumerateFiles(skiesDirectory, "*.xtx"))
        {
            surfaces.Add(SurfaceText.Load(path));
        }

        return new SkyRenderer(SkyDefinition.Load(file), surfaces, textures, white, states, settings) { Name = Path.GetFileNameWithoutExtension(file) };
    }

    /// <summary>
    /// The frame's own vertical field of view, in degrees: the sky shares the world
    /// projection so clouds and boxes scale with the game camera (zoom included).
    /// </summary>
    internal static float ProjectionFieldOfViewDegrees(Matrix projection)
        => MathHelper.ToDegrees(2 * MathF.Atan(1 / projection.M22));

    public void Draw(GraphicsDevice device, LayerEffect effect, Matrix view, float aspectRatio, float time, float fieldOfViewDegrees)
    {
        // Centred on the camera: only the camera's rotation, and a far plane beyond the cloud planes.
        var rotation = view with { Translation = Vector3.Zero };
        var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(fieldOfViewDegrees), aspectRatio, 1f, 1_000_000f);
        effect.WorldViewProjection = rotation * projection;
        effect.EyePosition = Vector3.Zero;
        effect.ReflectionTransform = Matrix.Identity;
        effect.SetLightmap(null);
        effect.SetFog(0, 1, 0, Vector3.Zero);
        device.DepthStencilState = DepthStencilState.None;
        device.RasterizerState = RasterizerState.CullNone;
        device.SamplerStates[0] = SamplerState.LinearWrap;
        device.SamplerStates[1] = SamplerState.LinearWrap;

        // ReviewV2 №151: сортировка вставками в переиспользуемый буфер — были Select/Where/OrderBy/ThenBy на кадр.
        var layers = _sky.Layers;
        if (_sorted.Length < layers.Count) { _sorted = new (SkyLayerKey?, SkyLayer, int)[layers.Count]; }
        var count = 0;
        for (var order = 0; order < layers.Count; order++)
        {
            var key = KeyAt(layers[order], time);
            if (key is not null) { _sorted[count++] = (key, layers[order], order); }
        }
        for (var i = 1; i < count; i++)
        {
            var item = _sorted[i];
            var j = i;
            while (j > 0 && _sorted[j - 1].Key!.Priority > item.Key!.Priority) { _sorted[j] = _sorted[j - 1]; j--; }
            _sorted[j] = item;
        }
        Span<SkyQuad> quads = stackalloc SkyQuad[6];
        var vertices = _quad;
        for (var i = 0; i < count; i++)
        {
            var (key, layer, _) = _sorted[i];
            if (key!.Color >> 24 == 0 || !_materials.TryGetValue(key.Surface, out var material))
            {
                continue;
            }

            var tint = new Vector4(((key.Color >> 16) & 0xFF) / 255f, ((key.Color >> 8) & 0xFF) / 255f, (key.Color & 0xFF) / 255f, (key.Color >> 24) / 255f);
            var quadsCount = SkyGeometry.Build(layer.Type, key, time, quads);
            for (var q = 0; q < quadsCount; q++)
            {
                var quad = quads[q];
                // Box faces take the texture of keyframe i: the engine evaluates the surface at time i + 0.1.
                var passes = material.Passes(layer.Type == SkyLayerType.Box ? quad.Frame + 0.1f : time, Vector2.One);
                Vertices(quad, vertices);
                foreach (var pass in passes)
                {
                    device.BlendState = pass.Blend;
                    effect.SetUnits(pass.Unit0, pass.Unit1);
                    effect.SetProgram(pass.Program, pass.ProgramParameters, pass.Normalization);
                    effect.LayerColor = pass.Color * tint;
                    effect.AlphaReference = pass.AlphaReference;
                    effect.AlphaFunction = pass.AlphaFunction;
                    effect.Apply();
                    device.DrawUserPrimitives(PrimitiveType.TriangleList, vertices, 0, 2);
                }
            }
        }
    }

    // The key in effect at the time: keys follow each other by duration and the track loops.
    // ReviewV4 #242: index loops - a foreach over the IReadOnlyList boxed an enumerator, two
    // per layer a frame.
    internal static SkyLayerKey? KeyAt(SkyLayer layer, float time)
    {
        var keys = layer.Keys;
        if (keys.Count == 0)
        {
            return null;
        }

        var total = 0f;
        for (var i = 0; i < keys.Count; i++) { total += Math.Max(keys[i].Duration, 0.0001f); }
        var t = time % total;
        for (var i = 0; i < keys.Count; i++)
        {
            t -= Math.Max(keys[i].Duration, 0.0001f);
            if (t < 0)
            {
                return keys[i];
            }
        }

        return keys[^1];
    }

    private static void Vertices(SkyQuad quad, Span<LayerVertex> vertices)
    {
        LayerVertex V(Vector3 position, Vector2 uv) => new(position, Vector3.UnitZ, uv, Vector2.Zero, Color.White);
        vertices[0] = V(quad.A, quad.UvA);
        vertices[1] = V(quad.B, quad.UvB);
        vertices[2] = V(quad.C, quad.UvC);
        vertices[3] = V(quad.A, quad.UvA);
        vertices[4] = V(quad.C, quad.UvC);
        vertices[5] = V(quad.D, quad.UvD);
    }
}
