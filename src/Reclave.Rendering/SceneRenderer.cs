using System.Diagnostics;
using System.Globalization;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Client;
using Reclave.Formats.Images;
using Reclave.Formats.Worlds;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Numerics = System.Numerics;

namespace Reclave.Rendering;

/// <summary>A frame's camera: view and projection matrices, the eye, and the game time surfaces and the sky animate by.</summary>
public readonly record struct FrameView(Matrix View, Matrix Projection, Vector3 Eye, float Time, float FieldOfViewDegrees = 90, float FarPlane = 0)
{
    /// <summary>MXR100D0C60: исходный порядок произведений, float сохраняется после всей суммы.</summary>
    internal Numerics.Vector3 WorldToCamera(in Numerics.Vector3 origin) => new(
        (float)((View.M21 * (double)origin.Y) + (View.M31 * (double)origin.Z) + (View.M11 * (double)origin.X) + View.M41),
        (float)((View.M22 * (double)origin.Y) + (View.M12 * (double)origin.X) + (View.M32 * (double)origin.Z) + View.M42),
        (float)((View.M23 * (double)origin.Y) + (View.M13 * (double)origin.X) + (View.M33 * (double)origin.Z) + View.M43));

    /// <summary>MXR1004B253: начало модели в камере, длина, XR_LODOFFSET и исходный FOV/90; x87. XR_LODSCALEBIAS не читается.</summary>
    public float ModelLodDistance(in Numerics.Vector3 origin, float offset = 0)
    {
        var camera = WorldToCamera(origin);
        var x = camera.X; var y = camera.Y; var z = camera.Z;
        var distance = (float)Math.Sqrt((z * (double)z) + (y * (double)y) + (x * (double)x));
        var scale = FieldOfViewDegrees * (1f / 90f);
        return (float)((distance + (double)offset) * scale);
    }

    /// <summary>Исходная дальняя плоскость камеры; без неё — оценка M43/(M33+1), затем 4096.</summary>
    public float Far
    {
        get
        {
            if (FarPlane > 0 && float.IsFinite(FarPlane)) { return FarPlane; }
            var d = Projection.M33 + 1;
            var far = Math.Abs(d) > 1e-9f ? Projection.M43 / d : 0;
            return far > 0 && float.IsFinite(far) ? far : 4096;
        }
    }
}

/// <summary>
/// What the last frame drew: models (BSP and .xmd instances) drawn and culled, procedural models drawn
/// and culled, the milliseconds their geometry took to build, particles, batches drawn, the vertices
/// of the dynamic geometry.
/// </summary>
public readonly record struct SceneStatistics(int Drawn, int Culled, int Procedural, int ProceduralCulled, double GeometryMilliseconds, int Particles, int Batches, int DynamicVertices, int FlatRebuilds);

/// <summary>What the scene draws; the host can switch parts off, as the viewer's keys do.</summary>
public sealed class SceneSettings
{
    /// <summary>Диагностическое сравнение того же кадра без клиентского отсечения.</summary>
    public bool PortalCulling { get; set; } = true;

    public bool Sky { get; set; } = true;

    public bool Fog { get; set; } = true;

    public bool Lightmaps { get; set; } = true;

    public bool DynamicLights { get; set; } = true;

    public bool Wallmarks { get; set; } = true;
    /// <summary>XR_SHADOWDECALS: 0 — простые тени, 1 — силуэты игроков, 2 — также NPC.</summary>
    public int CharacterShadows { get; set; } = 1;
    /// <summary>Вспышки уровней: настройка ремейка со страницы «Remake», по умолчанию включена (#37).</summary>
    public bool Flares { get; set; } = true;
    /// <summary>Подсветка союзников-игроков за стенами: настройка ремейка со страницы «Remake», по умолчанию включена.</summary>
    public bool AllyHighlight { get; set; } = true;
    /// <summary>Свечение магии посохов: настройка ремейка со страницы «Remake», по умолчанию включена (decisions.md 58).</summary>
    public bool MagicGlow { get; set; } = true;
    public int SurfaceOptions { get; set; } = 0x10;
    /// <summary>Исходное XR_LODOFFSET; прибавляется к расстоянию перед масштабом FOV.</summary>
    public float ModelLodOffset { get; init; }

    /// <summary>Tessellation of curved brushes (XR_SPLINETESSLEVEL).</summary>
    public float SplineDetail { get; init; } = 0.5f;

    /// <summary>
    /// Переносит в кадр настройки страницы «Remake» (своих у ремейка, в оригинале их нет); хост зовёт
    /// при каждой смене опции в меню, так что переключатель действует сразу.
    /// </summary>
    public void ApplyRemakeOptions(PlayerPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        Flares = preferences.Flares;
        AllyHighlight = preferences.AllyHighlight;
        MagicGlow = preferences.MagicGlow;
    }

    /// <summary>The glow of magic goes to <paramref name="lights"/> as a light, or nowhere with the option off.</summary>
    internal void AddMagicGlow(IRenderSink lights, Numerics.Vector3 position, Numerics.Vector3 color, float radius)
    {
        if (MagicGlow) { lights.AddLight(position, color, radius); }
    }
}

/// <summary>
/// The client's MonoGame backend (docs/architecture.md, Rendering): client classes add the world,
/// the sky, the fog and models by world resource numbers during the frame's passes
/// (<see cref="IRenderSink"/>), and <see cref="End"/> draws them as the level viewer did — the sky,
/// the world's sky mask, opaque surfaces, then translucent ones back to front. BSP models draw with
/// the lightmaps of their world file; .xmd models are lit from LIGHTOCTTREE. Resources come
/// from the process's shared <see cref="ResourceManager"/>; GPU buffers are built once per name.
/// Procedural models (CTM resources) build their geometry into the frame's
/// <see cref="DynamicGeometry"/> as they are added; transparent batches of meshes and of that geometry
/// then draw together by ascending priority (<see cref="DrawPriority"/>): 16 − depth / far plus the
/// model's offset, farther ones first.
/// </summary>
public sealed partial class SceneRenderer : IRenderSink, IClientPrecache, IDisposable
{
    public (int Records, int Vertices, int Indices) WallmarkGeometry { get; private set; }
    private readonly GraphicsDevice _device;
    private readonly Wallmarks _dropShadow = new();
    /// <summary>Диагностика простой тени последнего кадра; постоянные следы считаются отдельно.</summary>
    public (int Requests, int Vertices) DropShadowGeometry { get; private set; }
    private readonly ResourceManager _files;
    private readonly SceneSettings _settings;
    private readonly TextureContainer _container;
    private readonly TextureCache _textures;
    private readonly Texture2D _white;
    private readonly MaterialStateCache _states = new();
    private readonly LayerRenderer _layers;
    private readonly Dictionary<string, BspFile?> _bspFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, BspMesh?> _bspModels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ModelMesh?[]> _models = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SkinnedModel?[]> _skinnedModels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(int Instance, int Model), Skinned> _skinned = [];
    private readonly Dictionary<string, SkyRenderer?> _skies = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Instance> _instances = [];
    private readonly Dictionary<string, ProceduralModel?> _localModels = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Reclave.Formats.Surfaces.Surface, SurfaceMaterial> _surfaceOverrides = [];
    private int _localModelWorldNumber = -1;
    private readonly List<ProceduralRequest> _procedurals = [];
    private readonly List<Queued> _translucent = [];
    private readonly List<Queued> _opaqueDynamic = [];
    private readonly List<(string Surface, Vector3 Position, float Radius, float Time)> _billboards = [];
    private readonly List<(int Instance, int Model)> _stale = [];
    private readonly SurfaceLibrary _library;
    private readonly ProceduralModelClasses _classes;
    private readonly DynamicGeometry _geometry = new();
    private readonly ProceduralFrame _procedural;
    private readonly FlareRenderer _flares;
    private readonly DynamicBuffers _buffers;
    private readonly BoundingFrustum _frustum = new(Matrix.Identity);
    private readonly HashSet<string> _unknown = new(StringComparer.OrdinalIgnoreCase);
    private ClientModelRegistry? _registered;
    private int _proceduralDrawn;
    private int _proceduralCulled;
    private long _geometryTicks;

    private ClientWorld? _world;
    private readonly Wallmarks _wallmarks = new();
    private string? _wallmarkWorld;
    private int _wallmarkWorldNumber = -1;
    private int _wallmarksSeen;
    private FrameView _view;
    private BspDrawing? _worldMesh;
    private PortalView? _portalView;
    private Func<Reclave.Engine.Physics.Box3, bool>? _portalSees;

    /// <summary>ReviewV2 №151: метод вместо замыкания — делегат кэшируется и не выделяется на кадр.</summary>
    private bool PortalSees(Reclave.Engine.Physics.Box3 box) => _portalView is not null && _portalView.Sees(box);
    private BspModel? _portalModel;
    private readonly Dictionary<int, (Box3? Box, ProceduralModelBounds? Procedural, float Wave)> _portalBoxes = [];
    private int _splineRebuilds;
    private int _flatRebuilds;
    private SkyRenderer? _sky;
    // The surface clocks the world's and the sky's objects give (1002BCF0, 1002C1B0); the view's
    // clock until they say.
    private SurfaceClock? _worldClock;
    private float? _skyTime;
    private ViewFog _viewFog;
    private DepthFog _fog;
    private string _lightWorld = "";
    private int _frame;
    private int _batches;

    public SceneRenderer(GraphicsDevice device, Effect layerEffect, ResourceManager files, SceneSettings settings, ProceduralModelClasses? classes = null)
    {
        _device = device;
        _files = files;
        _settings = settings;
        SplineDetail = settings.SplineDetail;
        _container = TextureContainer.Open(files.FindFile("CompiledTextures.xtc") ?? throw new FileNotFoundException("No Sbz1\\CompiledTextures.xtc."));
        _textures = new TextureCache(device, _container);
        _white = new Texture2D(device, 1, 1);
        _white.SetData(new[] { Color.White });
        TextureBindings.Invalidate(device);
        _layers = new LayerRenderer(device, new LayerEffect(layerEffect), _white);
        _library = new SurfaceLibrary(files, _textures, _white, _states, settings);
        _classes = classes ?? ProceduralModelClasses.CreateDefault();
        _flares = new FlareRenderer(device);
        _procedural = new ProceduralFrame(_geometry, _library)
        {
            Lights = new DynamicLights { Visible = (point, radius) => _frustum.Intersects(new BoundingSphere(new Vector3(point.X, point.Y, point.Z), radius)) },
            Light = point =>
            {
                var light = Light(new Vector3(point.X, point.Y, point.Z));
                return new Numerics.Vector3(light.X, light.Y, light.Z);
            },
            ModelLight = point => Probe()?.SampleLight(new Vector3(point.X, point.Y, point.Z)) ?? default,
        };
        _buffers = new DynamicBuffers(device);
        Overlay = new OverlayRenderer(device, _layers, _textures, _library, _states, files, Xmd, settings);
    }

    public LayerRenderer Layers => _layers;

    public OverlayRenderer Overlay { get; }

    /// <summary>Surfaces by name and texture materials, shared by the scene, the HUD and procedural models.</summary>
    public SurfaceLibrary Surfaces => _library;

    /// <summary>Where messages go: a procedural model class the backend lacks, once per resource.</summary>
    public Action<string>? Log { get; set; }

    /// <summary>Обновляет общий выбор версий материалов и пересоздаёт буферы, зависящие от видимости и UV.</summary>
    public void SetSurfaceOptions(int options)
    {
        var changed = _settings.SurfaceOptions != options;
        if (changed)
        {
            _settings.SurfaceOptions = options;
            foreach (var mesh in _bspModels.Values) { mesh?.Dispose(); }
            _bspModels.Clear();
            _worldMesh = null;
            foreach (var levels in _models.Values) { foreach (var model in levels) { model?.Dispose(); } }
            _models.Clear();
            foreach (var drawing in _skinned.Values) { drawing.Mesh.Dispose(); }
            _skinned.Clear();
            foreach (var levels in _skinnedModels.Values) { foreach (var model in levels) { model?.Dispose(); } }
            _skinnedModels.Clear();
        }
        Log?.Invoke($"Версии материалов: XR_SURFOPTIONS {options}; кровь {((options & 8) == 0 ? 1 : 0)}; сложные {((options & 16) != 0 ? 1 : 0)}; пересборка {(changed ? 1 : 0)}.");
    }

    public void SetTexturePicmip(int textureClass, int level)
    {
        _textures.SetPicmip(textureClass, level);
        Log?.Invoke($"Качество текстур: класс {textureClass}; picmip {level}; загружено {_textures.Loaded}.");
    }

    public void SetAnisotropy(int level)
    {
        _textures.SetAnisotropy(level);
        Log?.Invoke($"Фильтр текстур: анизотропия {level}; загружено {_textures.Loaded}.");
    }

    public float SplineDetail { get; private set; }

    /// <summary>Меняет тесселяцию и освобождает старые BSP-буферы; следующий кадр строит новые.</summary>
    public void SetSplineDetail(float detail)
    {
        detail = Math.Clamp(detail, 0, 1);
        if (detail == SplineDetail) { return; }
        SplineDetail = detail;
        var count = _bspModels.Count;
        foreach (var mesh in _bspModels.Values) { mesh?.Dispose(); }
        _bspModels.Clear();
        Log?.Invoke(string.Create(CultureInfo.InvariantCulture,
            $"Детализация поверхностей: значение {detail:R}; сброшено BSP {count}."));
    }

    /// <summary>Число вершин и треугольников GPU-буферов текущей модели мира.</summary>
    public (int Vertices, int Triangles) WorldGeometry => _worldMesh is { } mesh
        ? (mesh.Batches.Sum(batch => batch.Vertices.VertexCount), mesh.Batches.Sum(batch => batch.Triangles)) : default;

    /// <summary>Экземпляры BSP, адаптивные кисти и пересборки в текущем кадре.</summary>
    public (int Instances, int AdaptiveBrushes, int Rebuilt) SplineGeometry =>
        (_bspModels.Values.Sum(mesh => mesh?.Uses ?? 0),
            _bspModels.Values.Where(mesh => mesh is not null).Sum(mesh => mesh!.Drawings.Take(mesh.Uses).Sum(drawing => drawing.AdaptiveBrushes)), _splineRebuilds);

    /// <summary>What the last frame drew.</summary>
    public SceneStatistics LastFrame { get; private set; }

    /// <summary>Starts a frame of a client world seen from <paramref name="view"/>.</summary>
    public void Begin(ClientWorld world, in FrameView view)
    {
        PrepareWorld(world);
        _procedural.Physics = world.Physics;
        _view = view;
        _worldMesh = null;
        _splineRebuilds = 0;
        _flatRebuilds = 0;
        _sky = null;
        _worldClock = null;
        _skyTime = null;
        _viewFog = default;
        _fog = default;
        _instances.Clear();
        _highlighted.Clear();
        _highlight = Vector4.Zero;
        DropShadowGeometry = default;
        _dropShadow.Clear();
        _characterShadows.Clear();
        ShadowDecalGeometry = default;
        foreach (var mesh in _bspModels.Values) { if (mesh is not null) { mesh.Uses = 0; } }
        _procedurals.Clear();
        _procedural.Flares.Clear();
        _procedural.Lights.Clear();
        _procedural.Lights.Enabled = _settings.DynamicLights;
        _billboards.Clear();
        _frame++;
        _stale.Clear();
        foreach (var (key, skinned) in _skinned)
        {
            if (skinned.Frame < _frame - 2)
            {
                _stale.Add(key);
            }
        }

        foreach (var key in _stale)
        {
            _skinned[key].Mesh.Dispose();
            _skinned.Remove(key);
        }

        RegisterModels(world.Models);
        _frustum.Matrix = view.View * view.Projection;
        _geometry.Clear();

        // The fog stays the last frame's until the frame's passes set it (the sky's object may come
        // after models that fade by it).
        _geometry.View = GeometryView.Of(view.View, view.Far, _geometry.View.Fog) with
        {
            ViewportScale = _device.Viewport.Width * view.Projection.M11,
        };
        _proceduralDrawn = 0;
        _proceduralCulled = 0;
        _geometryTicks = 0;

        if (!string.Equals(_lightWorld, world.WorldName, StringComparison.OrdinalIgnoreCase))
        {
            // Another world: its objects and resources are numbered anew, so no drawing carries over.
            _lightWorld = world.WorldName;
            foreach (var skinned in _skinned.Values)
            {
                skinned.Mesh.Dispose();
            }

            _skinned.Clear();
        }
    }

    /// <summary>The world with worldspawn's state (1002BCF0): its surfaces run by it.</summary>
    public void AddWorld(int model, in ModelAnimation animation)
    {
        _worldClock = SurfaceClock.Of(animation);
        AddWorld(model);
    }

    public void AddWorld(int model)
    {
        if (_world is not null && Drawing(_world.Resources.NameOf(model), Matrix.Identity) is { } mesh)
        {
            _worldMesh = mesh;
            if (!ReferenceEquals(_portalModel, mesh.Model))
            {
                _portalModel = mesh.Model;
                _portalView = WorldVisibility.Of(mesh.Model) is not null ? new PortalView(mesh.Model) : null;
            }
        }
    }

    public void SetUserPortal(int portal, bool open) => _portalView?.SetState(portal, open);

    public (int Leaf, int VisibleLeaves, int TestedPortals, int VisibleFaces) PortalStatistics =>
        _portalView is { } view ? (view.CameraLeaf, view.VisibleLeafCount, view.TestedPortals, view.VisibleFaceCount) : default;

    public void PrepareView()
    {
        if (_worldMesh is not { } mesh) return;
        if (_settings.PortalCulling && _portalView is { } view)
        {
            var matrix = _view.View * _view.Projection;
            var projection = new Numerics.Matrix4x4(matrix.M11, matrix.M12, matrix.M13, matrix.M14,
                matrix.M21, matrix.M22, matrix.M23, matrix.M24, matrix.M31, matrix.M32, matrix.M33, matrix.M34,
                matrix.M41, matrix.M42, matrix.M43, matrix.M44);
            // XR_FOGCULLOFFSET (MXR100C9530): under depth fog the world's back plane comes in to the
            // fog's end plus the offset; its portals and faces past it are not drawn.
            var far = _view.Far;
            var back = FogCull.BackPlane(_viewFog, _settings.Fog, far);
            WorldBackPlane = back;
            if (back < far)
            {
                var near = _view.Projection.M33 != 0 ? _view.Projection.M43 / _view.Projection.M33 : 1;
                var pulled = _view.View * WithFarPlane(_view.Projection, near, back);
                projection = new Numerics.Matrix4x4(pulled.M11, pulled.M12, pulled.M13, pulled.M14,
                    pulled.M21, pulled.M22, pulled.M23, pulled.M24, pulled.M31, pulled.M32, pulled.M33, pulled.M34,
                    pulled.M41, pulled.M42, pulled.M43, pulled.M44);
                var forward = Vector3.Normalize(Matrix.Invert(_view.View).Forward);
                view.Update(new Numerics.Vector3(_view.Eye.X, _view.Eye.Y, _view.Eye.Z), projection,
                    new Numerics.Vector3(forward.X, forward.Y, forward.Z), back);
            }
            else view.Update(new Numerics.Vector3(_view.Eye.X, _view.Eye.Y, _view.Eye.Z), projection);
            _flatRebuilds += mesh.Cull(_device, view, SplineDetail);
        }
        else mesh.Cull(_device, null, SplineDetail);
    }

    public bool IsVisible(ClientObject obj)
    {
        if (!_settings.PortalCulling || _portalView is not { } view || _world is null) return true;
        var matrix = obj.WorldMatrix;
        var box = _world.Physics.StateBounds(obj.Core.Physics, matrix);
        foreach (var model in (ReadOnlySpan<ushort>)[obj.Core.Model0, obj.Core.Model1, obj.Core.Model2])
        {
            if (model == 0) continue;
            if (!_portalBoxes.TryGetValue(model, out var source))
            {
                var name = _world.Resources.NameOf(model);
                var wave = ResourceNames.ClassOf(name) switch
                {
                    ResourceClass.Bsp => _files.GetBsp(name)?.Surfaces.Select(SurfaceWave.Padding).DefaultIfEmpty().Max() ?? 0,
                    ResourceClass.Xmd => _files.GetXmd(name)?.Levels.SelectMany(level => level.Surfaces).Select(SurfaceWave.Padding).DefaultIfEmpty().Max() ?? 0,
                    ResourceClass.Custom => _world.Models.Find(_world.Resources, model) is ProceduralModel custom ? WavePadding(custom) : 0,
                    _ => 0,
                };
                source = _files.ProceduralBounds(name) is { } procedural ? (null, procedural, wave)
                    : (_files.ModelBounds(name) is { } modelBounds ? VisibilityBox.Of(modelBounds) : null, null, wave);
                _portalBoxes[model] = source;
            }
            // Бокс видимости в единицах по 8, как его привязывает граф оригинала (GW:100DAD90).
            var local = source.Procedural is { } bounds ? VisibilityBox.Of(bounds.Box(ModelBoundsState.Of(obj.Core))) : source.Box;
            if (local is not { } modelBox) continue;
            // Консервативное объединение физики и всех слотов, включая повёрнутый bbox.
            var min = new Numerics.Vector3(float.MaxValue);
            var max = new Numerics.Vector3(float.MinValue);
            for (var corner = 0; corner < 8; corner++)
            {
                var point = new Numerics.Vector3((corner & 1) != 0 ? modelBox.Max.X : modelBox.Min.X,
                    (corner & 2) != 0 ? modelBox.Max.Y : modelBox.Min.Y, (corner & 4) != 0 ? modelBox.Max.Z : modelBox.Min.Z);
                point = (obj.Core.Flags & ObjectFlags.BoundsByMatrix) != 0 ? Numerics.Vector3.Transform(point, matrix) : point + matrix.Translation;
                min = Numerics.Vector3.Min(min, point); max = Numerics.Vector3.Max(max, point);
            }
            var padding = new Numerics.Vector3(source.Wave * Math.Max(1, MatrixScale(Xna(matrix))));
            box = Box3.Union(box, new Box3(min - padding, max + padding));
        }
        return view.Sees(box);
    }

    /// <summary>The sky with worldsky's state (1002C1B0): layers, keys and surfaces by its time0 (100768B0).</summary>
    public void AddSky(int model, int flags, in ModelAnimation animation)
    {
        _skyTime = animation.Time0;
        AddSky(model, flags);
    }

    public void AddSky(int model, int flags)
    {
        if (_world is not null && Sky(_world.Resources.NameOf(model)) is { } sky)
        {
            _sky = sky;
        }
    }

    /// <summary>The world's back plane the last view took (<see cref="FogCull"/>).</summary>
    public float WorldBackPlane { get; private set; }

    /// <summary>A perspective projection (XNA's, depth 0…1) with another far plane.</summary>
    internal static Matrix WithFarPlane(Matrix projection, float near, float far)
    {
        projection.M33 = far / (near - far);
        projection.M43 = near * far / (near - far);
        return projection;
    }

    public void SetFog(in ViewFog fog)
    {
        _viewFog = fog;
        _fog = DepthFog.From(fog.Near, fog.Far, fog.Color, fog.Density);
        _geometry.View = _geometry.View with { Fog = _settings.Fog ? _fog : default };
    }

    public void AddBillboard(string surface, Numerics.Vector3 position, float radius, float time) =>
        _billboards.Add((surface, new Vector3(position.X, position.Y, position.Z), radius, time));

    public void AddLight(Numerics.Vector3 position, Numerics.Vector3 color, float radius, bool force = false) =>
        _procedurals.Add(new ProceduralRequest(null, default, default, 1, new FlickerLight(position, color, radius), force));

    public void AddMagicGlow(Numerics.Vector3 position, Numerics.Vector3 color, float radius) =>
        _settings.AddMagicGlow(this, position, color, radius);

    /// <summary>GC1015BB40: S_DROPSHADOW размер40, допуск40, затухание1300…1400 через время поверхности.</summary>
    public void AddDropShadow(Numerics.Vector3 position, float alpha)
    {
        DropShadowGeometry = (DropShadowGeometry.Requests + 1, DropShadowGeometry.Vertices);
        alpha *= DropShadowFade(position, new Numerics.Vector3(_view.Eye.X, _view.Eye.Y, _view.Eye.Z));
        if (!_settings.Wallmarks || alpha <= 0.001f || _world is null || BspFileOf(_world.Resources.WorldFile) is not { World.Models: [var model, ..] }) { return; }
        var material = _library.Surface("S_DROPSHADOW");
        if (material is null) { return; }
        // +0 дескриптора — double time: оригинал задаёт 1-alpha, а не цвет вершины.
        _dropShadow.Add(model, new WallmarkRequest("S_DROPSHADOW", Numerics.Matrix4x4.CreateTranslation(position), 40, 40, 0, 1 - alpha), material);
    }

    internal static float DropShadowFade(Numerics.Vector3 position, Numerics.Vector3 eye)
    {
        var delta = eye - position;
        var distance = (float)Math.Sqrt(delta.Z * (double)delta.Z + delta.Y * (double)delta.Y + delta.X * (double)delta.X);
        return (float)Math.Clamp((1400 - (double)distance) * 0.01f, 0, 1);
    }

    public void AddModel(int model, in Numerics.Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1)
    {
        if (_world is null)
        {
            return;
        }

        var name = _world.Resources.NameOf(model);
        AddModel(name, matrix, animation, alpha);
    }

    public void AddModelLights(int model, in Numerics.Matrix4x4 matrix, in ModelAnimation animation)
    {
        if (_world is not null && ResourceNames.ClassOf(_world.Resources.NameOf(model)) == ResourceClass.Custom)
        { AddProcedural(model, _world.Resources.NameOf(model), matrix, animation, 0); }
    }

    public void AddModel(string name, in Numerics.Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1)
    {
        if (_world is null) return;
        var world = Xna(matrix);
        SurfaceMaterial? surfaceOverride = null;
        if (animation.SurfaceOverride is { } surface)
        {
            if (!_surfaceOverrides.TryGetValue(surface, out surfaceOverride))
                _surfaceOverrides[surface] = surfaceOverride = new SurfaceMaterial(surface, _textures, _white, _states, _settings);
        }
        // MXR10069C60 and the triangle mesh: the model's surfaces run by its animation state.
        var clock = SurfaceClock.Of(animation);
        switch (ResourceNames.ClassOf(name))
        {
            case ResourceClass.Bsp when Drawing(name, world) is { } mesh:
                // LIGHTINGMODE (MXR1006B690): ANIMATTR0 above 0 draws the model without lightmaps, lit
                // like a mesh by the world's light volume at its origin (100DB510) and the dynamic lights.
                var dynamicLit = DrawsWithoutLightmaps(animation);
                _instances.Add(new Instance(mesh.Batches, mesh.Bounds, mesh.File.Pages, world, new Vector4(1, 1, 1, alpha), clock,
                    ModelLight: dynamicLit ? Probe()?.SampleLight(world.Translation) ?? default : default, DynamicLit: dynamicLit));
                break;
            case ResourceClass.Xmd when Xmd(name, ModelLevel(name, matrix.Translation)) is { } mesh:
                _instances.Add(new Instance(mesh.Batches, mesh.Bounds, null, world, new Vector4(1, 1, 1, alpha), clock, surfaceOverride,
                    Probe()?.SampleLight(world.Translation) ?? default, Highlight: CurrentHighlight));
                break;
            case ResourceClass.Custom:
                var number = _world.Resources.Find(name);
                if (number != 0) AddProcedural(number, name, matrix, animation, alpha);
                else
                {
                    if (!_localModels.TryGetValue(name, out var procedural))
                    {
                        var (className, parameters) = ProceduralModelParameters.Split(name[4..]);
                        _localModels[name] = procedural = _classes.Create(className, parameters);
                    }
                    if (procedural is not null) _procedurals.Add(new ProceduralRequest(procedural, matrix, animation, alpha, default, false));
                    else Unknown(name);
                }
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// An .xmd skinned on the CPU by the node matrices of a pose (a character), its vertices kept per
    /// instance while it is drawn; lit by LIGHTOCTTREE at <paramref name="origin"/> and culled by
    /// the box of its posed vertices. A model whose weights name nodes the pose lacks is not drawn; a
    /// drawing whose instance now names another model is made again.
    /// </summary>
    public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Numerics.Matrix4x4> nodes, Numerics.Vector3 origin, float alpha = 1) =>
        AddSkinned(instance, model, nodes, origin, SurfaceClock.Of(_view.Time), alpha);

    /// <summary>The same with the carrier's state (1015BB40): the model's surfaces run by it.</summary>
    public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Numerics.Matrix4x4> nodes, Numerics.Vector3 origin, in ModelAnimation animation, float alpha = 1) =>
        AddSkinned(instance, model, nodes, origin, SurfaceClock.Of(animation), alpha);

    private void AddSkinned(int instance, int model, ReadOnlySpan<Numerics.Matrix4x4> nodes, Numerics.Vector3 origin, SurfaceClock clock, float alpha)
    {
        if (_world is null || _world.Resources.ClassOf(model) != ResourceClass.Xmd)
        {
            return;
        }
        var name = _world.Resources.NameOf(model);
        if (Skin(name, ModelLevel(name, origin)) is not { } skinned || !skinned.Fits(nodes.Length))
        {
            return;
        }

        if (!_skinned.TryGetValue((instance, model), out var drawing) || drawing.Mesh.Model != skinned)
        {
            drawing?.Mesh.Dispose();
            drawing = new Skinned(skinned.CreateInstance(_device));
            _skinned[(instance, model)] = drawing;
        }

        drawing.Frame = _frame;
        drawing.Mesh.Skin(nodes, Color.White);
        drawing.Mesh.Upload();
        var at = new Vector3(origin.X, origin.Y, origin.Z);
        var box = drawing.Mesh.Bounds;
        var bounds = box.Max.X >= box.Min.X ? BoundingSphere.CreateFromBoundingBox(box) : new BoundingSphere(at, skinned.Radius);
        _instances.Add(new Instance(drawing.Mesh.Batches, bounds, null, Matrix.Identity, new Vector4(1, 1, 1, alpha), clock,
            ModelLight: Probe()?.SampleLight(at) ?? default, Highlight: CurrentHighlight, Character: true));
    }

    /// <summary>Loads what the world's resources need before the first frame (the client's precache).</summary>
    public Action? LoadingFrame { get; set; }

    public void Precache(ClientWorld world)
    {
        LoadingFrame?.Invoke();
        PrepareWorld(world);
        RegisterModels(world.Models);
        for (var number = 1; number < world.Resources.Count; number++)
        {
            var name = world.Resources.NameOf(number);
            switch (world.Resources.ClassOf(number))
            {
                case ResourceClass.Bsp:
                    Bsp(name);
                    break;
                case ResourceClass.Xmd:
                    Xmd(name);
                    break;
                case ResourceClass.CustomFile:
                    Sky(name);
                    break;
                case ResourceClass.Custom when world.Models.Find(world.Resources, number) is ProceduralModel procedural:
                    procedural.Precache(_library);
                    break;
                case ResourceClass.Custom:
                    Unknown(name);
                    break;
                default:
                    break;
            }
            LoadingFrame?.Invoke();
        }
    }

    /// <summary>Draws what the frame's passes added.</summary>
    public void End(Color? clearColor = null)
    {
        if (_world is not null) MarkWalls(_world);
        foreach (var entry in _procedurals)
        {
            if (entry.Model is { } model) model.RenderLights(_procedural, entry.Animation, entry.Matrix);
            else _procedural.Lights.Add(entry.Light, entry.Force);
        }
        foreach (var entry in _procedurals)
        {
            if (entry.Model is null || entry.Alpha <= 0) continue;
            if (!Visible(entry.Model.Box(entry.Animation, entry.Matrix), entry.Matrix, WavePadding(entry.Model)))
            {
                _proceduralCulled++;
                continue;
            }
            _proceduralDrawn++;
            var started = Stopwatch.GetTimestamp();
            _geometry.Tint = new Vector4(1, 1, 1, entry.Alpha);
            entry.Model.Render(_procedural, entry.Animation, entry.Matrix);
            _geometry.End();
            _geometry.Tint = Vector4.One;
            _geometryTicks += Stopwatch.GetTimestamp() - started;
        }
        DrawCharacterShadows();
        var shadowVertices = _geometry.VertexCount;
        _dropShadow.Emit(_geometry, _settings.Wallmarks);
        _geometry.End();
        DropShadowGeometry = (DropShadowGeometry.Requests, _geometry.VertexCount - shadowVertices);
        var fog = _settings.Fog ? _fog : default;
        var viewProjection = _view.View * _view.Projection;
        _device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil,
            clearColor ?? (fog.Enabled ? new Color(fog.Color) : new Color(24, 24, 28)), 1, 0);
        if (_settings.Sky && _sky is not null)
        {
            _sky.Draw(_device, _layers.Effect, _view.View, _device.Viewport.AspectRatio, _skyTime ?? _view.Time,
                SkyRenderer.ProjectionFieldOfViewDegrees(_view.Projection));
        }

        _layers.SetSamplers();
        _layers.SetTransform(viewProjection, _view.Eye);
        _translucent.Clear();
        _opaqueDynamic.Clear();
        _batches = 0;
        var view = _geometry.View;
        if (_worldMesh is { } level)
        {
            var instance = new Instance(level.Batches, level.Bounds, level.File.Pages, Matrix.Identity, Vector4.One, _worldClock ?? SurfaceClock.Of(_view.Time));
            // Sky faces stay unrasterized: flagged Invisible, the original never draws them; the sky
            // around the camera shows through the openings on its own (DrawOpaque skips IsSky too).
            DrawOpaque(instance, fog, identity: true, view);
        }

        var drawn = 0;
        foreach (var instance in _instances)
        {
            var center = Vector3.Transform(instance.Bounds.Center, instance.World);
            // ReviewV2 №151: максимум вручную — было три объекта LINQ на экземпляр за кадр.
            var wave = instance.SurfaceOverride?.WavePadding ?? 0;
            if (instance.SurfaceOverride is null)
            {
                for (var i = 0; i < instance.Batches.Count; i++)
                {
                    if (instance.Batches[i].Material.WavePadding > wave) { wave = instance.Batches[i].Material.WavePadding; }
                }
            }
            if (!_frustum.Intersects(new BoundingSphere(center, (instance.Bounds.Radius + wave) * MatrixScale(instance.World))))
            {
                continue;
            }

            drawn++;
            // Ремейк: подсвеченные модели и все персонажи ждут, пока в глубине кадра будет вся непрозрачная
            // геометрия, кроме персонажей: союзника подсвечивают стены и предметы, но не другие тела.
            if (_settings.AllyHighlight && (instance.Highlight.W > 0 || instance.Character)) { _highlighted.Add(instance); continue; }
            DrawOpaque(instance, fog, identity: false, view);
        }

        // The procedural geometry: one upload, opaque batches now, transparent ones with the meshes'.
        var dynamic = _buffers.Upload(_geometry, out var vertices, out var indices, out var baseVertex, out var baseIndex);
        var batches = _geometry.Batches;
        if (dynamic)
        {
            for (var i = 0; i < batches.Count; i++)
            {
                var batch = batches[i];
                if (batch.Material is null)
                {
                    continue;
                }

                var queued = new Queued(batch.Priority.Key(view), _translucent.Count + _opaqueDynamic.Count, null, null, i);
                (batch.Priority.Transparent || batch.Tint.W < 1 ? _translucent : _opaqueDynamic).Add(queued);
            }

            _opaqueDynamic.Sort(Compare);
            foreach (var queued in _opaqueDynamic)
            {
                if (WaitsForBodies(batches[queued.Dynamic])) { continue; }
                DrawDynamic(batches[queued.Dynamic], vertices, indices, baseVertex, baseIndex, fog);
            }
        }

        DrawHighlighted(fog, view);
        foreach (var queued in _opaqueDynamic)
        {
            if (!WaitsForBodies(batches[queued.Dynamic])) { continue; }
            DrawDynamic(batches[queued.Dynamic], vertices, indices, baseVertex, baseIndex, fog);
        }

        DrawFogVolumes();
        _translucent.Sort(Compare);
        foreach (var queued in _translucent)
        {
            if (queued.Batch is { } batch)
            {
                var instance = queued.Instance!.Value;
                SetInstance(instance.World, instance.World == Matrix.Identity);
                SetLights(instance);
                _layers.DrawMaterial(batch, instance.Clock, Lightmap(instance, batch), fog, instance.Tint, instance.SurfaceOverride);
                _batches++;
            }
            else
            {
                DrawDynamic(batches[queued.Dynamic], vertices, indices, baseVertex, baseIndex, fog);
            }
        }

        LastFrame = new SceneStatistics(
            drawn,
            _instances.Count - drawn,
            _proceduralDrawn,
            _proceduralCulled,
            _geometryTicks * 1000.0 / Stopwatch.Frequency,
            _geometry.Particles,
            _batches,
            _geometry.VertexCount,
            _flatRebuilds);
        foreach (var (surface, position, radius, time) in _billboards)
        { Overlay.Billboard(surface, position, radius, time, _view); }
        _flares.Log = Log;
        FlaresDrawn = _settings.Flares ? _flares.Draw(_procedural.Flares, _view) : 0;
    }

    /// <summary>Число источников бликов, принятых для последнего кадра.</summary>
    public int FlareRequests => _procedural.Flares.Count;

    /// <summary>Число бликов последнего кадра после проверки глубины и настройки <see cref="SceneSettings.Flares"/>.</summary>
    public int FlaresDrawn { get; private set; }

    /// <summary>Диагностика источников последнего кадра для --trace-hud; не меняет отрисовку.</summary>
    public void TraceFlares(string phase)
    {
        if (Log is null) { return; }
        var viewport = _device.Viewport;
        Log(FormattableString.Invariant($"Flare frame {phase}: frame {_frame}; time {_view.Time:R}; viewport {viewport.X},{viewport.Y},{viewport.Width},{viewport.Height}; eye {_view.Eye.X:R},{_view.Eye.Y:R},{_view.Eye.Z:R}; projection {_view.Projection.M11:R},{_view.Projection.M22:R},{_view.Projection.M33:R},{_view.Projection.M43:R}."));
        foreach (var entry in _procedurals)
        {
            if (entry.Model is not FlareModel) { continue; }
            var position = entry.Matrix.Translation;
            var accepted = Visible(entry.Model.Box(entry.Animation, entry.Matrix), entry.Matrix);
            Log(FormattableString.Invariant($"Flare source {phase}: {position.X:R},{position.Y:R},{position.Z:R}; accepted {accepted}; animation {entry.Animation.Anim0},{entry.Animation.Anim1},{entry.Animation.Colors0:X8},{entry.Animation.Colors1}; alpha {entry.Alpha:R}."));
        }
    }

    public void Dispose()
    {
        UnloadWorld();
        Overlay.Dispose();
        _layers.Dispose();
        _states.Dispose();
        foreach (var slot in _shadowSlots) { slot?.Target.Dispose(); }
        _shadowEffect?.Dispose();
        _highlightEffect?.Dispose();
        _behindWorld?.Dispose();
        _flares.Dispose();
        _fogRenderer?.Dispose();
        _buffers.Dispose();
        _textures.Dispose();
        _container.Dispose();
        _white.Dispose();
    }

    private static Matrix Xna(in Numerics.Matrix4x4 m) =>
        new(m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44);

    // A procedural model: culled by its box with the carrier's state (1003C860), then its geometry.
    private void AddProcedural(int model, string name, in Numerics.Matrix4x4 matrix, in ModelAnimation animation, float alpha)
    {
        if (_world!.Models.Find(_world.Resources, model) is not ProceduralModel procedural)
        {
            Unknown(name);
            return;
        }

        _procedurals.Add(new ProceduralRequest(procedural, matrix, animation, alpha, default, false));
    }

    // Whether a local box at a matrix touches the view: its corners' world box against the frustum.
    private bool Visible(in Box3 box, in Numerics.Matrix4x4 matrix, float padding = 0)
    {
        var min = new Numerics.Vector3(float.MaxValue);
        var max = new Numerics.Vector3(float.MinValue);
        for (var corner = 0; corner < 8; corner++)
        {
            var point = Numerics.Vector3.Transform(
                new Numerics.Vector3((corner & 1) == 0 ? box.Min.X : box.Max.X, (corner & 2) == 0 ? box.Min.Y : box.Max.Y, (corner & 4) == 0 ? box.Min.Z : box.Max.Z),
                matrix);
            min = Numerics.Vector3.Min(min, point);
            max = Numerics.Vector3.Max(max, point);
        }

        var extra = new Vector3(padding * Math.Max(1, MatrixScale(Xna(matrix))));
        return _frustum.Intersects(new BoundingBox(new Vector3(min.X, min.Y, min.Z) - extra, new Vector3(max.X, max.Y, max.Z) + extra));
    }

    private readonly Dictionary<ProceduralModel, float> _wavePaddings = [];

    // ReviewV4 #242: a model's surfaces are fixed at creation, so its wave padding is computed
    // once per world instead of on every frame's visibility check.
    private float WavePadding(ProceduralModel model)
    {
        if (_wavePaddings.TryGetValue(model, out var padding)) { return padding; }
        padding = model.WavePadding(name => _library.Surface(name)?.WavePadding ?? 0);
        _wavePaddings[model] = padding;
        return padding;
    }

    // Верхняя граница масштаба для поворота/неравномерного масштаба без увеличения при единичной матрице.
    private static float MatrixScale(in Matrix matrix)
    {
        var x = new Vector3(matrix.M11, matrix.M12, matrix.M13);
        var y = new Vector3(matrix.M21, matrix.M22, matrix.M23);
        var z = new Vector3(matrix.M31, matrix.M32, matrix.M33);
        return MathF.Sqrt(Math.Max(x.LengthSquared() + Math.Abs(Vector3.Dot(x, y)) + Math.Abs(Vector3.Dot(x, z)),
            Math.Max(y.LengthSquared() + Math.Abs(Vector3.Dot(x, y)) + Math.Abs(Vector3.Dot(y, z)),
                z.LengthSquared() + Math.Abs(Vector3.Dot(x, z)) + Math.Abs(Vector3.Dot(y, z)))));
    }

    // A procedural class the backend lacks: one message per resource.
    private void Unknown(string name)
    {
        if (_unknown.Add(name))
        {
            Log?.Invoke($"No procedural model class for {name}; it is not drawn.");
        }
    }

    /// <summary>
    /// Lets a client's registry make models of the backend's procedural classes. The host calls it when
    /// it makes the client, before the first update creates model instances; the scene repeats it for
    /// the world it draws.
    /// </summary>
    public void RegisterModels(ClientModelRegistry models)
    {
        if (!ReferenceEquals(_registered, models))
        {
            _classes.RegisterWith(models);
            _registered = models;
        }
    }

    // Opaque batches now, translucent ones queued by the transparent priority of their centre.
    private void DrawOpaque(Instance instance, in DepthFog fog, bool identity, in GeometryView view)
    {
        SetInstance(instance.World, identity);
        SetLights(instance);
        for (var batchAt = 0; batchAt < instance.Batches.Count; batchAt++)
        {
            var batch = instance.Batches[batchAt];
            var material = instance.SurfaceOverride ?? batch.Material;
            if (material.IsSky)
            {
                continue;
            }

            if (material.Transparent || instance.Tint.W < 1)
            {
                var center = Vector3.Transform((batch.Bounds.Min + batch.Bounds.Max) / 2, instance.World);
                var key = DrawPriority.TransparentBase(view, new Numerics.Vector3(center.X, center.Y, center.Z));
                _translucent.Add(new Queued(key, _translucent.Count, batch, instance, -1));
                continue;
            }

            _layers.DrawMaterial(batch, instance.Clock, Lightmap(instance, batch), fog, instance.Tint, instance.SurfaceOverride);
            _batches++;
        }
    }

    private void DrawDynamic(in GeometryBatch batch, VertexBuffer vertices, IndexBuffer indices, int baseVertex, int baseIndex, in DepthFog fog)
    {
        SetInstance(Matrix.Identity, identity: true);
        var draw = new DynamicDraw(vertices, indices, batch.Primitive, baseVertex + batch.FirstVertex, baseIndex + batch.FirstIndex, batch.Primitives, batch.DepthBias);
        _layers.DrawDynamic(batch.Material!, batch.Time, fog, batch.Tint, draw, _geometry.Vertices.Slice(batch.FirstVertex, batch.VertexCount));
        _batches++;
    }

    // Ascending priority; equal ones in the order they were queued (the original's qsort is not stable).
    private static int Compare(Queued a, Queued b) => a.Key != b.Key ? a.Key.CompareTo(b.Key) : a.Order.CompareTo(b.Order);

    private void SetInstance(Matrix world, bool identity)
    {
        var viewProjection = _view.View * _view.Projection;
        _layers.SetTransform(identity ? viewProjection : world * viewProjection, identity ? _view.Eye : Vector3.Transform(_view.Eye, Matrix.Invert(world)), world);
    }

    /// <summary>World mesh instances run the 32-light world path (LightPositions[32]); every other model uses the two mesh-light slots of the vertex shader (MXR100DB510/100E6500).</summary>
    internal static int DynamicLightBudget(bool worldMesh) => worldMesh ? 32 : 2;

    /// <summary>
    /// LIGHTINGMODE of a BSP model (MXR1006B690, analysis/engine/client.md §LIGHTINGMODE): ANIMATTR0
    /// above 0 — mode 2, or an attach family's path once it has moved in mode 0 — draws it without
    /// lightmaps.
    /// </summary>
    public static bool DrawsWithoutLightmaps(in ModelAnimation animation) => animation.Attribute0 > 0;

    private void SetLights(Instance instance)
    {
        var bsp = instance.Pages is not null && !instance.DynamicLit;
        var worldMesh = bsp && ReferenceEquals(instance.Batches, _worldMesh?.Batches);
        Span<FlickerLight> lights = stackalloc FlickerLight[instance.DynamicLit ? BspVertexLighting.DynamicWithLightmaps : DynamicLightBudget(worldMesh)];
        var center = Vector3.Transform(instance.Bounds.Center, instance.World);
        // 100DA320 takes the lights by the model's origin and radius; for a BSP model drawn without
        // lightmaps 1006B690 gathers 32 when it has lightmaps, else 2.
        if (instance.DynamicLit && !HasLightmaps(instance.Batches)) { lights = lights[..BspVertexLighting.DynamicWithoutLightmaps]; }
        var count = _procedural.Lights.Select(new Numerics.Vector3(center.X, center.Y, center.Z), instance.Bounds.Radius, lights);
        var inverse = Matrix.Invert(instance.World);
        if (instance.DynamicLit)
        {
            // LIGHTINGMODE (1006B690 → 100E8A80 → vp.xrg): the dynamic lights, then the light tree's
            // parallel and ambient light, the first eight.
            Span<VertexLight> device = stackalloc VertexLight[BspVertexLighting.DeviceLights];
            var used = BspVertexLighting.Build(lights[..count], instance.ModelLight, device);
            _layers.LightingMode = 3;
            _layers.Effect.SetVertexLights(device[..used], inverse);
            return;
        }

        _layers.LightingMode = bsp ? count == 0 ? 0 : 1 : 2;
        _layers.Effect.SetLights(lights[..count], inverse);
        _layers.Effect.SetModelLight(instance.ModelLight, inverse);
    }

    // ReviewV9 R9-2: by index - a foreach over the interface boxed its enumerator, for a translucent
    // instance on every batch: 2816 B a frame in Zuranas_Mansion, the whole of "alloc renderer-end".
    internal static bool HasLightmaps(IReadOnlyList<MeshBatch> batches)
    {
        for (var i = 0; i < batches.Count; i++)
        {
            if (batches[i].Page >= 0) return true;
        }

        return false;
    }

    private readonly record struct ProceduralRequest(ProceduralModel? Model, Numerics.Matrix4x4 Matrix, ModelAnimation Animation,
        float Alpha, FlickerLight Light, bool Force);

    private Texture2D? Lightmap(Instance instance, MeshBatch batch) =>
        _settings.Lightmaps && !instance.DynamicLit && batch.Page >= 0 && instance.Pages is { } pages && batch.Page < pages.Count ? pages[batch.Page] : null;

    // The world's new marks projected onto its model 0 (once each), then the ring into the frame.
    private void MarkWalls(ClientWorld world)
    {
        if (!string.Equals(_wallmarkWorld, world.WorldName, StringComparison.OrdinalIgnoreCase) || _wallmarkWorldNumber != world.WorldNumber
            || world.Wallmarks.Count < _wallmarksSeen)
        {
            _wallmarks.Clear();
            _wallmarkWorld = world.WorldName;
            _wallmarkWorldNumber = world.WorldNumber;
            _wallmarksSeen = 0;
        }

        if (world.Wallmarks.Count > _wallmarksSeen && BspFileOf(world.Resources.WorldFile) is { World.Models: [var model, ..] })
        {
            for (; _wallmarksSeen < world.Wallmarks.Count; _wallmarksSeen++)
            {
                var request = world.Wallmarks[_wallmarksSeen];
                _wallmarks.Add(model, request, _library.Surface(request.Surface));
            }
        }

        _wallmarks.Emit(_geometry, _settings.Wallmarks, _settings.PortalCulling && _portalView is not null ? _portalSees ??= PortalSees : null);
        _geometry.End();
        WallmarkGeometry = (_wallmarks.Count, _geometry.VertexCount, _geometry.IndexCount);
    }

    // Выборка в точной позиции: округление выполняет исходный LIGHTOCTTREE.
    private Vector3 Light(Vector3 point)
    {
        return Probe()?.Sample(point) ?? new Vector3(0.5f);
    }

    private LightProbe? Probe() => _world is null ? null : BspFileOf(_world.Resources.WorldFile)?.Probe;

    // A BSP model by name, BSP:file:n, drawn with its file's lightmap pages.
    private BspMesh? Bsp(string name)
    {
        if (_bspModels.TryGetValue(name, out var mesh))
        {
            return mesh;
        }

        var rest = ResourceNames.Rest(name);
        var colon = rest.LastIndexOf(':');
        var index = colon > 0 && int.TryParse(rest.AsSpan(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
        var fileName = colon > 0 ? rest[..colon] : rest;
        if (BspFileOf(fileName) is { } file && index >= 0 && index < file.World.Models.Count)
        {
            var builder = new BspMeshBuilder(file.Materials, file.Pages, SplineDetail);
            var model = file.World.Models[index];
            builder.AddFlat(model, Vector3.Zero);
            var batches = builder.Build(_device);
            var min = builder.Bounds.Min;
            var max = builder.Bounds.Max;
            var splines = new List<MeshBatch>[model.SplineBrushes.Count];
            for (var i = 0; i < splines.Length; i++)
            {
                var brush = model.SplineBrushes[i];
                var splineBuilder = new BspMeshBuilder(file.Materials, file.Pages, SplineDetail);
                splineBuilder.AddSpline(model, brush, Vector3.Zero);
                splines[i] = splineBuilder.Build(_device);
                min = Vector3.Min(min, new Vector3(brush.Bounds.Min.X, brush.Bounds.Min.Y, brush.Bounds.Min.Z));
                max = Vector3.Max(max, new Vector3(brush.Bounds.Max.X, brush.Bounds.Max.Y, brush.Bounds.Max.Z));
            }
            var bounds = min.X <= max.X ? BoundingSphere.CreateFromBoundingBox(new BoundingBox(min, max)) : new BoundingSphere(Vector3.Zero, 0);
            var edgeGroups = SplineEdgeLevels.GroupEdges(model.SplineBrushes, out var groupCount);
            mesh = new BspMesh(file, model, batches, splines, bounds, builder.FlatFaceRanges, edgeGroups, groupCount);
        }

        _bspModels[name] = mesh;
        return mesh;
    }

    private BspDrawing? Drawing(string name, Matrix world)
    {
        if (Bsp(name) is not { } mesh) { return null; }
        // Порядковый номер выделяет отдельный буфер каждому экземпляру в кадре.
        // Матрица может меняться; пересборка определяется локальными уровнями рёбер.
        if (mesh.Uses == mesh.Drawings.Count) { mesh.Drawings.Add(new BspDrawing(mesh)); }
        var drawing = mesh.Drawings[mesh.Uses++];
        var eye = Vector3.Transform(_view.Eye, Matrix.Invert(world));
        _splineRebuilds += drawing.Update(_device, new Numerics.Vector3(eye.X, eye.Y, eye.Z), SplineDetail);
        return drawing;
    }

    private BspFile? BspFileOf(string fileName)
    {
        if (!_bspFiles.TryGetValue(fileName, out var file))
        {
            file = _files.GetWorld(fileName) is { } world
                ? new BspFile(
                    world,
                    new LightmapPages(_device, world.Models.Count > 0 ? world.Models[0].Lightmaps : null),
                    new MaterialLibrary(_textures, _white, _states, _settings),
                    new LightProbe(world.Models.Count > 0 ? world.Models[0] : null))
                : null;
            _bspFiles[fileName] = file;
        }

        return file;
    }

    private int ModelLevel(string name, in Numerics.Vector3 origin) =>
        _files.GetXmd(name)?.SelectLevel(_view.ModelLodDistance(origin, _settings.ModelLodOffset)) ?? 0;

    private ModelMesh? Xmd(string name) => Xmd(name, 0);

    private ModelMesh? Xmd(string name, int level)
    {
        if (!_models.TryGetValue(name, out var levels))
        {
            _models[name] = levels = new ModelMesh?[_files.GetXmd(name)?.Levels.Count ?? 0];
        }
        if (levels.Length == 0) { return null; }
        return levels[level] ??= ModelMesh.Build(_device, _files.GetXmd(name)!, _textures, _white, _states, _settings, level);
    }

    private SkinnedModel? Skin(string name, int level)
    {
        if (!_skinnedModels.TryGetValue(name, out var levels))
        {
            _skinnedModels[name] = levels = new SkinnedModel?[_files.GetXmd(name)?.Levels.Count ?? 0];
        }
        if (levels.Length == 0) { return null; }
        return levels[level] ??= SkinnedModel.Build(_device, _files.GetXmd(name)!, _textures, _white, _states, _settings, level);
    }

    // A sky resource, CMF:Sky:Skies\<name>.xrg (GameClasses.dll 1002BE10).
    private SkyRenderer? Sky(string name)
    {
        if (_skies.TryGetValue(name, out var sky))
        {
            return sky;
        }

        var rest = ResourceNames.Rest(name);
        var colon = rest.IndexOf(':', StringComparison.Ordinal);
        if (colon > 0 && rest[..colon].Equals("Sky", StringComparison.OrdinalIgnoreCase) && _files.FindFile(rest[(colon + 1)..]) is { } path)
        {
            sky = SkyRenderer.Load(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path), _textures, _white, _states, _settings);
        }

        _skies[name] = sky;
        return sky;
    }

    private sealed record BspFile(World World, LightmapPages Pages, MaterialLibrary Materials, LightProbe Probe);

    private sealed record BspMesh(BspFile File, BspModel Model, List<MeshBatch> Batches, List<MeshBatch>[] Splines, BoundingSphere Bounds, IReadOnlyDictionary<(SurfaceMaterial, int), List<FlatFaceRange>> FlatRanges, int[][] EdgeGroups, int GroupCount) : IDisposable
    {
        public List<BspDrawing> Drawings { get; } = [];
        public int Uses { get; set; }

        public void Dispose()
        {
            foreach (var drawing in Drawings) { drawing.Dispose(); }
            foreach (var batches in Splines) { foreach (var batch in batches) { batch.Vertices.Dispose(); } }
            foreach (var batch in Batches) { batch.Vertices.Dispose(); }
        }
    }

    private sealed class BspDrawing : IDisposable
    {
        private readonly BspMesh _mesh;
        private readonly List<MeshBatch>?[] _adaptive;
        private readonly SplineEdgeLevels _splineLevels;

        public BspDrawing(BspMesh mesh)
        {
            _mesh = mesh;
            _adaptive = new List<MeshBatch>?[mesh.Splines.Length];
            _splineLevels = new SplineEdgeLevels(mesh.Model.SplineBrushes, mesh.EdgeGroups, mesh.GroupCount);
        }

        public BspModel Model => _mesh.Model;
        private bool[]? _lastFaces;
        // ReviewV4 R4-4: the culled list is reused across visibility changes (MeshBatch is a
        // value type, so refilling it allocates nothing); R4-5: per-brush wave padding is
        // static per material and computed once.
        private readonly List<MeshBatch> _culledBatches = [];
        private float[]? _brushPadding;
        private readonly Dictionary<(SurfaceMaterial, int), DynamicIndexBuffer> _flatIndices = [];
        private int[] _indexScratch = [];
        private BspMeshBuilder? _builder;
        private readonly Stack<List<MeshBatch>> _spareBatches = new();
        private VertexBufferPool? _pool;

        public int Cull(GraphicsDevice device, PortalView? view, float detail)
        {
            if (view is null)
            {
                ReleaseFlat();
                _lastFaces = null;
                return 0;
            }
            // Вершинные буферы общие со статическими батчами мира: этот путь их не создаёт.
            // Индексный буфер группы строится сразу под VertexCount и переживает смену
            // видимости без пересборок; счётчик считает только новые буферы, а не кадры.
            var rebuilt = 0;
            if (_lastFaces is null || !_lastFaces.AsSpan().SequenceEqual(view.VisibleFaces))
            {
                BuildCulledFlat(device, view.VisibleFaces, _culledBatches, out rebuilt);
                // ReviewV4 R4-4: the snapshot is copied into the reused buffer instead of Clone.
                if (_lastFaces is null || _lastFaces.Length != view.VisibleFaces.Length) { _lastFaces = new bool[view.VisibleFaces.Length]; }
                view.VisibleFaces.AsSpan().CopyTo(_lastFaces);
            }
            Batches.Clear();
            Batches.AddRange(_culledBatches);
            // ReviewV4 R4-5: wave padding is static per material, so the per-brush maximum is
            // computed once — no per-face Materials.Get and no enumerator boxing per frame.
            if (_brushPadding is null || _brushPadding.Length != _adaptive.Length)
            {
                _brushPadding = new float[_adaptive.Length];
                for (var brush = 0; brush < _adaptive.Length; brush++)
                {
                    var brushFaces = Model.SplineBrushes[brush].Faces;
                    var max = 0f;
                    for (var f = 0; f < brushFaces.Count; f++)
                    {
                        var faceWave = File.Materials.Get(Model.Surfaces[brushFaces[f].Surface]).WavePadding;
                        if (faceWave > max) { max = faceWave; }
                    }
                    _brushPadding[brush] = max;
                }
            }
            for (var i = 0; i < _adaptive.Length; i++)
            {
                var bounds = Model.SplineBrushes[i].Bounds;
                var extra = new Numerics.Vector3(_brushPadding[i]);
                if (view.Sees(new Box3(bounds.Min - extra, bounds.Max + extra))) Batches.AddRange(_adaptive[i] ?? _mesh.Splines[i]);
            }
            return rebuilt;
        }

        private void ReleaseFlat()
        {
            _culledBatches.Clear();
            foreach (var indices in _flatIndices.Values) { indices.Dispose(); }
            _flatIndices.Clear();
        }

        // ReviewV2 №150: вершинные буферы общие со статическими батчами мира;
        // на смену видимости пересобирается только индексный буфер (32 бита: группы больше 65 тысяч вершин).
        private void BuildCulledFlat(GraphicsDevice device, bool[] visible, List<MeshBatch> batches, out int created)
        {
            created = 0;
            // ReviewV4 R4-4: the caller lends its reused list (MeshBatch is a value type).
            batches.Clear();
            foreach (var batch in _mesh.Batches)
            {
                if (!_mesh.FlatRanges.TryGetValue((batch.Material, batch.Page), out var ranges)) { continue; }
                if (_indexScratch.Length < batch.Vertices.VertexCount) { _indexScratch = new int[batch.Vertices.VertexCount]; }
                var includeWaves = batch.Material.WavePadding != 0;
                var total = FlatIndexSelector.Gather(ranges, visible, includeWaves, _indexScratch);
                if (total == 0) { continue; }
                var key = (batch.Material, batch.Page);
                if (!_flatIndices.TryGetValue(key, out var indices) || FlatIndexSelector.NeedsNewBuffer(indices.IndexCount, total))
                {
                    indices?.Dispose();
                    indices = new DynamicIndexBuffer(device, IndexElementSize.ThirtyTwoBits, Math.Max(total, batch.Vertices.VertexCount), BufferUsage.WriteOnly);
                    _flatIndices[key] = indices;
                    created++;
                }
                indices.SetData(_indexScratch, 0, total, SetDataOptions.Discard);
                // Bounds of the visible faces only, as the rebuilt geometry had: transparent
                // batches are sorted by their bounds centre.
                var (min, max) = FlatIndexSelector.VisibleBounds(ranges, visible, includeWaves, _mesh.Model.Faces, _mesh.Model.Vertices, _mesh.Model.VertexIndices);
                batches.Add(batch with
                {
                    Triangles = total / 3, Indices = indices,
                    Bounds = new BoundingBox(new Vector3(min.X, min.Y, min.Z), new Vector3(max.X, max.Y, max.Z)),
                });
            }
        }

        public BspFile File => _mesh.File;
        public BoundingSphere Bounds => _mesh.Bounds;
        public List<MeshBatch> Batches { get; } = [];
        public int AdaptiveBrushes => _adaptive.Count(batches => batches is not null);

        /// <summary>
        /// A spline face as this drawing draws it: the levels of its adaptive batches, or the stored
        /// tessellation at <paramref name="detail"/>; false for a hidden surface, which is never drawn.
        /// </summary>
        public bool SplineFace(int brush, int face, SplineGrid grid, float detail)
        {
            var model = _mesh.Model;
            var spline = model.SplineBrushes[brush];
            if (File.Materials.Get(model.Surfaces[spline.Faces[face].Surface]).Hidden) { return false; }
            if (_adaptive[brush] is not null) { SplineEdgeLevels.Tessellate(spline, face, _splineLevels.BuiltLevels(brush), grid); }
            else { spline.Tessellate(face, detail, grid); }
            return true;
        }

        public int Update(GraphicsDevice device, Numerics.Vector3 eye, float detail)
        {
            var rebuilt = 0;
            Batches.Clear();
            Batches.AddRange(_mesh.Batches);
            for (var i = 0; i < _adaptive.Length; i++)
            {
                var brush = _mesh.Model.SplineBrushes[i];
                for (var f = 0; f < brush.Faces.Count; f++)
                {
                    var material = File.Materials.Get(_mesh.Model.Surfaces[brush.Faces[f].Surface]);
                    _splineLevels.Visible[i][f] = !material.Hidden && (material.NoCull || material.WavePadding > 0 || brush.IsFacing(f, eye));
                }
            }

            _splineLevels.Resolve(eye, detail);
            for (var i = 0; i < _adaptive.Length; i++)
            {
                var step = _splineLevels.Step(i);
                if (step == SplineBrushStep.Stored) { Release(i); }
                else if (step == SplineBrushStep.Rebuild)
                {
                    // ReviewV4 #242: one builder and the released batch lists serve every rebuild.
                    if (_builder is null || _builder.SplineDetail != detail) { _builder = new BspMeshBuilder(File.Materials, File.Pages, detail); }
                    _builder.Reset();
                    _builder.AddSpline(_mesh.Model, _mesh.Model.SplineBrushes[i], Vector3.Zero, _splineLevels.Next(i));
                    Release(i);
                    // Archive issue #242: and their vertex buffers come from the released ones.
                    _pool ??= new VertexBufferPool(device);
                    var batches = _builder.Build(device, _spareBatches.Count > 0 ? _spareBatches.Pop() : [], _pool);
                    _adaptive[i] = batches;
                    rebuilt++;
                    _splineLevels.Built(i);
                }

                Batches.AddRange(_adaptive[i] ?? _mesh.Splines[i]);
            }
            return rebuilt;
        }

        private void Release(int i)
        {
            if (_adaptive[i] is not { } batches) { return; }
            for (var b = 0; b < batches.Count; b++) { _pool!.Return(batches[b].Vertices); }
            batches.Clear();
            _spareBatches.Push(batches);
            _adaptive[i] = null;
        }

        public void Dispose()
        {
            ReleaseFlat();
            for (var i = 0; i < _adaptive.Length; i++) { Release(i); }
            _pool?.Dispose();
        }
    }

    // A value, not a heap object: AddModel runs per model per frame.
    private readonly record struct Instance(IReadOnlyList<MeshBatch> Batches, BoundingSphere Bounds, LightmapPages? Pages, Matrix World, Vector4 Tint,
        SurfaceClock Clock, SurfaceMaterial? SurfaceOverride = null, BspLightSample ModelLight = default, bool DynamicLit = false, Vector4 Highlight = default, bool Character = false);

    // A draw waiting for its turn: a mesh batch of an instance, or the dynamic batch of that number.
    private readonly record struct Queued(float Key, int Order, MeshBatch? Batch, Instance? Instance, int Dynamic);

    // A skinned drawing and the last frame it was drawn in.
    private sealed class Skinned(SkinnedInstance mesh)
    {
        public SkinnedInstance Mesh { get; } = mesh;

        public int Frame { get; set; }
    }
}
