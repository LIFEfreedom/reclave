using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Formats.Models;

namespace Reclave.Rendering;

/// <summary>What a procedural model draws into during a frame: the frame's geometry, its camera, the materials.</summary>
public sealed class ProceduralFrame(DynamicGeometry geometry, IProceduralMaterials materials)
{
    public DynamicGeometry Geometry { get; } = geometry;

    public IProceduralMaterials Materials { get; } = materials;

    public GeometryView View => Geometry.View;

    /// <summary>
    /// Запечённый Light_Point без нормали: LIGHTOCTTREE, до насыщения каналов. Null — белый.
    /// </summary>
    public Func<Vector3, Vector3>? Light { get; init; }

    /// <summary>Направленный запечённый свет для процедурной геометрии с нормалями.</summary>
    public Func<Vector3, Reclave.Formats.Worlds.BspLightSample>? ModelLight { get; init; }

    /// <summary>The buffer Particles systems compute in, one system after another.</summary>
    public ParticleWorkspace Particles { get; } = new();

    public DynamicLights Lights { get; init; } = new();

    /// <summary>Геометрия текущего клиентского мира для ограничения света переносного факела.</summary>
    public PhysicsWorld? Physics { get; set; }
    internal List<FlareRequest> Flares { get; } = [];
}

/// <summary>A light a model asks for (CXR_Model_Custom 1003C430): where, its colour and radius. <see cref="DynamicLights"/> takes it.</summary>
public readonly record struct FlickerLight(Vector3 Position, Vector3 Color, float Radius);

/// <summary>
/// A procedural model, the original's CXR_Model_Custom (GameClasses.dll 1003C260; slots in
/// analysis/gameplay/effects.md §Интерфейс): made once per CTM resource by its class, then
/// <see cref="OnCreate"/> gets the text after the first ':' (slot 35). It answers the client core as an
/// <see cref="IClientModel"/> — its time, its state per carrier and slot (slot 28) — and the backend:
/// its bounds with an animation state (slots 13 and 14), what to load before the first frame (slot
/// 17) and its geometry for a frame (slot 33, <see cref="Render"/>). The helpers are those of the class
/// the models share: fade in and out by time and by fog, a flickering light, Catmull–Rom weights,
/// attach points of a skeleton.
/// </summary>
public abstract class ProceduralModel : IClientModel
{
    // CXR_Model_Custom's radius (+36): the cube ±radius is the box unless the class has its own.
    private const float CustomRadius = 16;

    private readonly List<string> _surfaces = [];
    private readonly List<string> _textures = [];
    private ProceduralModelBounds? _bounds;
    private float _fadeTime;
    private float _fadeInverse;

    /// <summary>The model's resource name without its prefix, <c>Class:parameters</c>.</summary>
    public string Name { get; private set; } = "";

    /// <summary>The class part of <see cref="Name"/>, as the resource names it.</summary>
    public string ClassName { get; private set; } = "";

    /// <summary>+36: the radius of the default sphere and box.</summary>
    protected float Radius { get; set; } = CustomRadius;

    /// <summary>+40: seconds the time fade takes to come in and to go out; 0 for none (+44 holds its inverse).</summary>
    protected float FadeTime
    {
        get => _fadeTime;
        set
        {
            _fadeTime = value;
            _fadeInverse = value > 0 ? 1 / value : 0;
        }
    }

    /// <summary>Surfaces loaded before the first frame (+20, slot 17).</summary>
    public IReadOnlyList<string> PrecacheSurfaces => _surfaces;

    /// <summary>The widest wave padding of the model's surfaces (ReviewV4 #242: computed over the
    /// own list — the IReadOnlyList view boxed an enumerator on every frame's visibility check).</summary>
    internal float WavePadding(Func<string, float> paddingOf)
    {
        var padding = 0f;
        foreach (var surface in _surfaces) { padding = Math.Max(padding, paddingOf(surface)); }
        return padding;
    }

    /// <summary>Textures loaded before the first frame (+28, slot 17).</summary>
    public IReadOnlyList<string> PrecacheTextures => _textures;

    /// <summary>GetParam(10): animated by its carrier's own time; false for CXR_Model_Custom.</summary>
    public virtual bool TakesCarrierTime => false;

    /// <summary>GetParam(8): wants the attach family's path as its client data.</summary>
    public virtual bool WantsCarrierPath => false;

    /// <summary>Slot 28: the state kept per carrier and slot; none by default (1003CCA0).</summary>
    public virtual IModelInstance? CreateInstance(in ModelInstanceRequest request) => null;

    /// <summary>Slot 13: the bounding sphere's radius with an animation state.</summary>
    public virtual float BoundRadius(in ModelAnimation animation) => Radius;

    /// <summary>
    /// Slot 14: the local box with an animation state, culled against the view. By default the box the
    /// server links the object with (<see cref="ProceduralModelBounds"/>, the same function), else the
    /// cube ±<see cref="Radius"/> (1003BD50). Classes with a box of their state (Particles' history)
    /// override it.
    /// </summary>
    public virtual Box3 Box(in ModelAnimation animation) =>
        _bounds?.Box(new ModelBoundsState(animation.Anim0, animation.Anim1, animation.Colors3, animation.Time1))
            ?? new Box3(new Vector3(-Radius), new Vector3(Radius));

    /// <summary>Бокс истории в координатах матрицы текущего кадра до отсечения геометрии.</summary>
    public virtual Box3 Box(in ModelAnimation animation, in Matrix4x4 matrix) => Box(animation);

    /// <summary>Loads the surfaces and textures the model named (slot 17, 1003BDB0).</summary>
    public void Precache(IProceduralMaterials materials)
    {
        foreach (var surface in _surfaces)
        {
            materials.Surface(surface);
        }

        foreach (var texture in _textures)
        {
            materials.PrecacheTexture(texture);
        }
    }

    /// <summary>
    /// Slot 33: the model's geometry for a frame at <paramref name="matrix"/> (model to world) with the
    /// carrier's <paramref name="animation"/> state, into <paramref name="frame"/>'s geometry.
    /// </summary>
    public abstract void Render(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix);

    /// <summary>Источники собираются до геометрии: свет не зависит от порядка моделей кадра.</summary>
    public virtual void RenderLights(ProceduralFrame frame, in ModelAnimation animation, in Matrix4x4 matrix) { }

    /// <summary>Makes the model of a resource name: class, parameters, then <see cref="OnCreate"/>.</summary>
    internal void Create(string className, string parameters)
    {
        ClassName = className;
        Name = parameters.Length > 0 ? $"{className}:{parameters}" : className;
        _bounds = ProceduralModelBounds.Of(Name);
        OnCreate(parameters);
    }

    /// <summary>Slot 35: the parameter string, the text after the first ':' of the name.</summary>
    protected virtual void OnCreate(string parameters)
    {
    }

    /// <summary>
    /// Hands every key of the parameter string to <see cref="OnEvaluateKey"/>, as the classes that
    /// call 1003B7B0 from their slot 35 do (<see cref="ProceduralModelParameters"/>).
    /// </summary>
    protected void EvaluateKeys(string parameters)
    {
        foreach (var parameter in ProceduralModelParameters.Parse(parameters))
        {
            OnEvaluateKey(parameter);
        }
    }

    /// <summary>Slot 30: one key of the parameter string.</summary>
    protected virtual void OnEvaluateKey(in ProceduralModelParameter parameter)
    {
    }

    protected void AddSurface(string name) => _surfaces.Add(name);

    protected void AddTexture(string name) => _textures.Add(name);

    /// <summary>
    /// 1003BFD0: in over <see cref="FadeTime"/> from time0 · <paramref name="timeScale"/> = 0, out
    /// over it before time1 when time1 is above 0 (0 at or after it), the smaller of the two; 1 when
    /// the model has no fade time.
    /// </summary>
    protected float Fade(in ModelAnimation animation, float timeScale = 1)
    {
        if (_fadeTime <= 0)
        {
            return 1;
        }

        var time = timeScale * animation.Time0;
        var duration = animation.Time1;
        var left = duration - time;
        var fadeIn = time <= 0 ? 0 : time >= _fadeTime ? 1 : time * _fadeInverse;
        var fadeOut = 1f;
        if (duration > 0)
        {
            fadeOut = left <= 0 ? 0 : left < _fadeTime ? left * _fadeInverse : 1;
        }

        return Math.Min(fadeIn, fadeOut);
    }

    /// <summary>
    /// 1003C120: how much of the model the depth fog leaves at <paramref name="position"/> — 1 without
    /// fog, 0 behind the camera's plane, else (1 − clamp((depth − near) / (far − near))) · the fog's
    /// density.
    /// </summary>
    public static float FogFade(in GeometryView view, Vector3 position) => (float)FogFactor(view, position);

    /// <summary><see cref="FogFade"/> as the x87 leaves it on its stack, before a caller rounds it to a float.</summary>
    internal static double FogFactor(in GeometryView view, Vector3 position)
    {
        var fog = view.Fog;
        if (!fog.Enabled)
        {
            return 1;
        }

        var eye = view.Eye;
        var forward = view.Forward;
        var depth = (((double)position.Z - eye.Z) * forward.Z) + (((double)position.Y - eye.Y) * forward.Y) + (((double)position.X - eye.X) * forward.X);
        if (depth < 0)
        {
            return 0;
        }

        var x = (depth - fog.Near) / ((double)fog.Far - fog.Near);
        return (1 - ((Math.Abs(x) - Math.Abs(x - 1) + 1) * 0.5)) * fog.Maximum;
    }

    /// <summary>
    /// 1003C430: a light flickering by the MFloat table at time0 · 512 — colour = base + r · variation,
    /// radius = <see cref="Fade"/> · r · <paramref name="radiusVariation"/> + <paramref name="radius"/>.
    /// </summary>
    protected FlickerLight Flicker(in ModelAnimation animation, Vector3 position, Vector3 color, Vector3 colorVariation, float radius, float radiusVariation)
    {
        var r = MFloatRandom.GetRand((int)(ulong)(animation.Time0 * 512.0));
        return new FlickerLight(position, (r * colorVariation) + color, (Fade(animation) * r * radiusVariation) + radius);
    }

    /// <summary>
    /// 1003BBA0: the Catmull–Rom weights of four points at <paramref name="t"/> in [0, 1] between the
    /// middle two, computed in the x87's doubles and stored as floats.
    /// </summary>
    public static Vector4 CatmullRom(float t)
    {
        double x = t;
        var t2 = x * x;
        var t3 = t2 * x;
        var zero = x * 0.0;
        return new Vector4(
            (float)(t2 - ((x + t3) * 0.5)),
            (float)((t3 * 1.5) - (t2 * 2.5) + zero + 1),
            (float)((t2 + t2) - (t3 * 1.5) + (x * 0.5)),
            (float)((t3 * 0.5) - (t2 * 0.5) + zero));
    }

    /// <summary>
    /// 1003BF40: smooth noise from the MFloat table — the four numbers from <paramref name="seed"/> +
    /// the cell of <paramref name="time"/> on, weighted by <paramref name="weights"/> (Catmull–Rom
    /// weights of the time's fraction, as the caller made them). Left in the x87's double.
    /// </summary>
    public static double SmoothRandom(in Vector4 weights, int seed, float time)
    {
        var i = X87.Cell(time) + seed;
        var r0 = MFloatRandom.GetRand(i);
        var r1 = MFloatRandom.GetRand(i + 1);
        var r2 = MFloatRandom.GetRand(i + 2);
        var r3 = MFloatRandom.GetRand(i + 3);
        return ((double)r3 * weights.W) + ((double)r2 * weights.Z) + ((double)r1 * weights.Y) + ((double)r0 * weights.X);
    }

    /// <summary>1003C4D0: attach point <paramref name="point"/> of a skeleton at <paramref name="matrix"/>; false when there is none.</summary>
    public static bool AttachPoint(Skeleton? skeleton, int point, in Matrix4x4 matrix, out Vector3 position)
    {
        if (skeleton is null || point < 0 || point >= skeleton.AttachPoints.Count)
        {
            position = default;
            return false;
        }

        position = Vector3.Transform(skeleton.AttachPoints[point], matrix);
        return true;
    }

    /// <summary>1003C520: two attach points at once; each is written only when the skeleton has it.</summary>
    public static void AttachPoints(Skeleton? skeleton, in Matrix4x4 matrix, int first, int second, ref Vector3 a, ref Vector3 b)
    {
        if (AttachPoint(skeleton, first, matrix, out var p))
        {
            a = p;
        }

        if (AttachPoint(skeleton, second, matrix, out p))
        {
            b = p;
        }
    }
}

/// <summary>
/// The procedural model classes of the rendering backend by name (GameWorld.dll 1009BD90, 1008C040: the
/// part of a CTM name before ':' names the class, matched without regard to case). Registered with a
/// client's <see cref="ClientModelRegistry"/>, which makes each model once per resource name; a class
/// that is not here gives no model, and the scene logs it once per resource.
/// </summary>
public sealed class ProceduralModelClasses
{
    private readonly Dictionary<string, Func<ProceduralModel>> _classes = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<string> Names => _classes.Keys;

    /// <summary>The classes the remake draws so far; the steps of part 5.7 add theirs here.</summary>
    public static ProceduralModelClasses CreateDefault()
    {
        var classes = new ProceduralModelClasses();
        classes.Add("Particles", static () => new ParticlesModel());
        classes.Add("Particles_TorchFire", static () => new ParticlesTorchFireModel());
        classes.Add("Particles_Explosion2b", ParticlesExplosion2Model.Explosion2b);
        classes.Add("Fire", static () => new FireModel());
        classes.Add("FireTorch", static () => new FireTorchModel());
        classes.Add("Smoke", static () => new SmokeModel());
        classes.Add("WaterTile", WaterTileModel.First);
        classes.Add("WaterTile2", WaterTileModel.Second);
        classes.Add("Sphere", static () => new SphereModel());
        classes.Add("LeafDripper", static () => new LeafDripperModel());
        classes.Add("DustCloud", static () => new DustCloudModel());
        classes.Add("Electric", static () => new ElectricModel());
        classes.Add("Butterfly", static () => new ButterflyModel());
        classes.Add("Sprite", static () => new SpriteModel());
        classes.Add("Flare", static () => new FlareModel());
        classes.Add("SpeedTrail", static () => new SpeedTrailModel());
        classes.Add("InstantTrail", static () => new InstantTrailModel());
        classes.Add("DoubleTrail", static () => new DoubleTrailModel());
        classes.Add("Rail", static () => new RailModel());
        classes.Add("Fuse", static () => new FuseModel());
        classes.Add("FuseSparks", static () => new FuseSparksModel());
        classes.Add("FlameTounge", static () => new TongueModel());
        classes.Add("IceTounge", static () => new TongueModel(ice: true));
        classes.Add("LightningSphere", static () => new LightningSphereModel());
        classes.Add("Blizzard", static () => new BlizzardModel());
        classes.Add("ExpandRing", static () => new ExpandRingModel());
        classes.Add("SurfaceDebris", static () => new SurfaceDebrisModel());
        classes.Add("Explosion", static () => new ExplosionModel());
        classes.Add("Glimmer2", static () => new Glimmer2Model());
        classes.Add("ExpandSphere", static () => new ExpandSphereModel());
        classes.Add("DynLight", static () => new DynLightModel());
        return classes;
    }

    public void Add(string className, Func<ProceduralModel> create) => _classes[className] = create;

    /// <summary>A model of a class and parameter string, or null for a class that is not here.</summary>
    public ProceduralModel? Create(string className, string parameters)
    {
        if (!_classes.TryGetValue(className, out var create))
        {
            return null;
        }

        var model = create();
        model.Create(className, parameters);
        return model;
    }

    /// <summary>Lets the client's registry make models of these classes.</summary>
    public void RegisterWith(ClientModelRegistry models)
    {
        foreach (var name in _classes.Keys)
        {
            models.Register(name, Create);
        }
    }
}
