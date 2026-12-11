using System.Globalization;
using Reclave.Formats.Images;
using Reclave.Formats.Registry;
using Reclave.Formats.Skies;
using Reclave.Formats.Worlds;
using Reclave.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Reclave.LevelViewer;

/// <summary>
/// Free-fly viewer of an .xw world as the original draws it: surfaces layer by layer with
/// lightmaps, curved brushes, the sky and depth fog of the world's SKY_INDOOR object, placed models
/// and the characters, animated at rest.
/// </summary>
internal sealed class ViewerGame : Microsoft.Xna.Framework.Game
{
    private readonly ViewerOptions _options;
    private readonly FreeCamera _camera = new();
    private readonly List<string> _worlds;

    private TextureContainer? _container;
    private TemplateLibrary? _templates;
    private TemplateLibrary? _items;
    private TextureCache? _textures;
    private Texture2D? _white;
    private LayerEffect? _effect;
    private readonly MaterialStateCache _states = new();
    private LayerRenderer? _layers;
    private LevelMesh? _mesh;
    private LightmapPages? _pages;
    private SkyRenderer? _sky;
    private CharacterScene? _characters;
    private DepthFog _fog;
    private string _world;
    private int _worldIndex;
    private bool _lightmaps = true;
    private bool _showSky = true;
    private bool _showFog = true;
    private bool _showCharacters = true;
    private bool _paused;
    private float _time;
    private KeyboardState _previousKeys;

    public ViewerGame(ViewerOptions options, IEnumerable<string> worlds)
    {
        _options = options;
        _worlds = [.. worlds];
        _world = options.World;
        _worldIndex = _worlds.FindIndex(path => string.Equals(path, _world, StringComparison.OrdinalIgnoreCase));
        _time = options.Time;
        _showSky = options.Sky;
        _showFog = options.Fog;
        _lightmaps = options.Lightmaps;
        _ = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = 1280,
            PreferredBackBufferHeight = 720,
            GraphicsProfile = GraphicsProfile.HiDef,
            SynchronizeWithVerticalRetrace = true,
            // ReviewV9 R9-1: no MSAA, as in the game (DesktopGame).
            PreferMultiSampling = false,
        };
        Content.RootDirectory = Path.Combine(AppContext.BaseDirectory, "Content");
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
    }

    protected override void LoadContent()
    {
        _container = TextureContainer.Open(Path.Combine(_options.GameDirectory, "Sbz1", "CompiledTextures.xtc"));
        _textures = new TextureCache(GraphicsDevice, _container);
        _white = new Texture2D(GraphicsDevice, 1, 1);
        _white.SetData(new[] { Color.White });
        _effect = new LayerEffect(Content.Load<Effect>("Layer"));
        _layers = new LayerRenderer(GraphicsDevice, _effect, _white) { LightmapsOnly = _options.LightmapsOnly };
        _templates = TemplateLibrary.Load(Path.Combine(_options.GameDirectory, "Sbz1"));
        _items = TemplateLibrary.Load(Path.Combine(_options.GameDirectory, "Sbz1"), "rpgtemplates");
        LoadWorld(_options.Camera);
    }

    protected override void Update(GameTime gameTime)
    {
        var keys = Keyboard.GetState();
        if (keys.IsKeyDown(Keys.Escape))
        {
            Exit();
        }

        if (Pressed(keys, Keys.PageDown) || Pressed(keys, Keys.PageUp))
        {
            if (SelectWorld(Pressed(keys, Keys.PageDown)) is not null)
            {
                // A broken file leaves the last level on the screen; the next key goes past it.
                try { LoadWorld(null); }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                { Console.Error.WriteLine($"{Path.GetFileName(_world)}: {e.Message}"); }
            }
        }

        _lightmaps ^= Pressed(keys, Keys.L);
        _showSky ^= Pressed(keys, Keys.K);
        _showFog ^= Pressed(keys, Keys.F);
        _showCharacters ^= Pressed(keys, Keys.N);
        _paused ^= Pressed(keys, Keys.P);
        if (Pressed(keys, Keys.F12))
        {
            try { SaveScreenshot(string.Create(CultureInfo.InvariantCulture, $"screenshot-{DateTime.Now:yyyyMMdd-HHmmss}.png")); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"screenshot: {e.Message}"); }
        }

        _previousKeys = keys;
        _time += _paused ? 0 : (float)gameTime.ElapsedGameTime.TotalSeconds;
        _camera.Update(gameTime, keys, Mouse.GetState());
        if (_showCharacters)
        {
            _characters?.Update(_time, new BoundingFrustum(_camera.View * Projection()));
        }

        Window.Title = string.Create(CultureInfo.InvariantCulture,
            $"Reclave viewer - {Path.GetFileNameWithoutExtension(_world)} - camera {_camera.Position.X:0},{_camera.Position.Y:0},{_camera.Position.Z:0},{_camera.Yaw:0},{_camera.Pitch:0}");
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        if (_options.Screenshot is { } path)
        {
            SaveScreenshot(path);
            Exit();
            return;
        }

        DrawScene();
        base.Draw(gameTime);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _mesh?.Dispose();
            _characters?.Dispose();
            _pages?.Dispose();
            _layers?.Dispose();
            _states.Dispose();
            _textures?.Dispose();
            _container?.Dispose();
            _white?.Dispose();
        }

        base.Dispose(disposing);
    }

    private void LoadWorld(float[]? camera)
    {
        // Read before anything of the last level is let go.
        var world = World.Open(_world);
        _mesh?.Dispose();
        _characters?.Dispose();
        _characters = null;
        _pages?.Dispose();
        // The textures of the last world stayed in video memory, each level adding its own (ReviewV12 R12-1).
        _effect!.SetLightmap(null);
        _textures!.Clear();
        TextureBindings.Invalidate(GraphicsDevice);
        _pages = new LightmapPages(GraphicsDevice, world.Models.Count > 0 ? world.Models[0].Lightmaps : null);
        var materials = new MaterialLibrary(_textures!, _white!, _states);
        _mesh = LevelMesh.Build(GraphicsDevice, world, materials, _pages, _options.SplineDetail);
        var instances = 0;
        var probe = new LightProbe(world.Models.Count > 0 ? world.Models[0] : null);
        if (_options.Models)
        {
            _mesh.Add(ModelScene.Build(GraphicsDevice, world, _templates!, Path.Combine(_options.GameDirectory, "Sbz1", "Models"), _textures!, _white!, _states, probe, out instances));
        }

        if (_options.Characters)
        {
            _characters = CharacterScene.Build(
                GraphicsDevice, world, Path.GetFileName(_world), _templates!, _items!, Path.Combine(_options.GameDirectory, "Sbz1"), _textures!, _white!, _states, probe);
        }

        var skyObject = world.Objects.FirstOrDefault(o => string.Equals(o.GetValue("CLASSNAME"), "SKY_INDOOR", StringComparison.OrdinalIgnoreCase));
        // worldsky falls back to Sky_Default without SKY_NAME (GameClasses.dll 10028E80).
        _sky = SkyRenderer.Load(Path.Combine(_options.GameDirectory, "Sbz1", "skies"), skyObject is null ? null : skyObject.GetValue("SKY_NAME") ?? "Sky_Default", _textures!, _white!, _states);
        _fog = FogKeys(skyObject);
        List<MeshBatch> characterBatches = [.. _characters?.Batches ?? []];
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{Path.GetFileName(_world)}: {_mesh.Faces} faces, {_mesh.SplineFaces} spline faces, {_mesh.Hidden} hidden, {instances} models, {_characters?.Count ?? 0} characters with {_characters?.Items ?? 0} items, {_mesh.Triangles + characterBatches.Sum(batch => batch.Triangles)} triangles, {_mesh.Batches.Count + characterBatches.Count} batches, {materials.Count} surfaces, {_pages.Count} lightmap pages, sky {_sky?.Name ?? "none"}, fog {(_fog.Enabled ? $"{_fog.Near}-{_fog.Far}" : "off")}"));
        if (camera is not null)
        {
            _camera.Position = new Vector3(camera[0], camera[1], camera[2]);
            _camera.Yaw = camera[3];
            _camera.Pitch = camera[4];
        }
        else
        {
            _camera.Position = LevelMesh.PlayerStart(world) ?? ((_mesh.Bounds.Min + _mesh.Bounds.Max) / 2);
            _camera.Yaw = 0;
            _camera.Pitch = 0;
        }
    }

    private void DrawScene()
    {
        var device = GraphicsDevice;
        var layers = _layers!;
        var fog = _showFog ? _fog : default;
        device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, fog.Enabled ? new Color(fog.Color) : new Color(24, 24, 28), 1, 0);
        if (_showSky && _sky is not null)
        {
            _sky.Draw(device, _effect!, _camera.View, device.Viewport.AspectRatio, _time, 75);
        }

        layers.SetTransform(_camera.View * Projection(), _camera.Position);
        layers.SetSamplers();
        // Sky faces are not rasterized (as in the game, SceneRenderer): the sky around
        // the camera shows through the openings on its own.

        // The characters' batches are read each frame: their boxes follow the pose, which orders
        // the translucent ones.
        var shown = _mesh!.Batches.ToList();
        if (_showCharacters && _characters is not null)
        {
            shown.AddRange(_characters.Batches);
        }

        foreach (var batch in shown.Where(batch => !batch.Material.IsSky && !batch.Material.Transparent))
        {
            layers.DrawMaterial(batch, _time, Lightmap(batch), fog, Vector4.One);
        }

        var eye = _camera.Position;
        foreach (var batch in shown
            .Where(batch => !batch.Material.IsSky && batch.Material.Transparent)
            .OrderByDescending(batch => Vector3.DistanceSquared(eye, (batch.Bounds.Min + batch.Bounds.Max) / 2)))
        {
            layers.DrawMaterial(batch, _time, Lightmap(batch), fog, Vector4.One);
        }
    }

    private Texture2D? Lightmap(MeshBatch batch) => _lightmaps && batch.Page >= 0 ? _pages![batch.Page] : null;

    private void SaveScreenshot(string path)
    {
        var width = GraphicsDevice.PresentationParameters.BackBufferWidth;
        var height = GraphicsDevice.PresentationParameters.BackBufferHeight;
        using var target = new RenderTarget2D(GraphicsDevice, width, height, false, SurfaceFormat.Color, DepthFormat.Depth24, 4, RenderTargetUsage.DiscardContents);
        GraphicsDevice.SetRenderTarget(target);
        DrawScene();
        GraphicsDevice.SetRenderTarget(null);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var file = File.Create(path);
        target.SaveAsPng(file, width, height);
        Console.WriteLine($"saved {path}");
    }

    private Matrix Projection() =>
        Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(75), GraphicsDevice.Viewport.AspectRatio, 4f, 65536f);

    // Из ресурса вне списка переходим на первый или последний уровень.
    private string? SelectWorld(bool forward)
    {
        if (_worlds.Count == 0)
        {
            return null;
        }

        _worldIndex = _worldIndex < 0
            ? (forward ? 0 : _worlds.Count - 1)
            : (_worldIndex + (forward ? 1 : _worlds.Count - 1)) % _worlds.Count;
        _world = _worlds[_worldIndex];
        return _world;
    }

    private bool Pressed(KeyboardState keys, Keys key) => keys.IsKeyDown(key) && _previousKeys.IsKeyUp(key);

    /// <summary>
    /// The depth fog of the world's SKY_INDOOR object read straight from its keys: FOG_DEPTHNEAR to
    /// FOG_DEPTHFAR in FOG_DEPTHCOLOR, FOG_DEPTHDENSITY as the strongest fog (the game hands the same
    /// values to its clients through the worldsky object).
    /// </summary>
    private static DepthFog FogKeys(Formats.Registry.RegistryNode? sky)
    {
        var far = SkyDefinition.Float(sky?.GetValue("FOG_DEPTHFAR"), float.NaN);
        return sky is null || float.IsNaN(far)
            ? default
            : DepthFog.From(
                SkyDefinition.Float(sky.GetValue("FOG_DEPTHNEAR"), 0),
                far,
                SkyDefinition.Integer(sky.GetValue("FOG_DEPTHCOLOR"), 0xFF000000),
                SkyDefinition.Float(sky.GetValue("FOG_DEPTHDENSITY"), 1));
    }
}
