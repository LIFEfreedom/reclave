using System.Numerics;
using Reclave.Formats.Models;

namespace Reclave.Engine.Client;

/// <summary>
/// What a model is drawn with besides its matrix: the original's animation state CXR_AnimState (76
/// bytes, made by 10025F60 / 1002FA70; analysis/work/stage57/research-carriers.md §A). Each carrier
/// fills it its own way — an Ext_Model by 100DC580, a <c>model</c> by 10037A80, the attach family,
/// projectiles, items, the character, a light's flare — and the backend hands it to the model. A new
/// state (<c>new()</c>) has the original's defaults: colours 0xFFFFFFFF, no slot, everything else 0;
/// <c>default</c> is not one — its colours are 0.
/// </summary>
public readonly record struct ModelAnimation()
{
    /// <summary>+4 time0: seconds of the carrier's animation, as a rule its age with the frame's fraction.</summary>
    public float Time0 { get; init; }

    /// <summary>+8 time1: as a rule the carrier's DURATION in seconds, 0 for none (the fade-out never comes).</summary>
    public float Time1 { get; init; }

    /// <summary>+12 anim0 (i16): the seed most procedural models take their random numbers from.</summary>
    public short Anim0 { get; init; }

    /// <summary>+14 anim1 (i16).</summary>
    public short Anim1 { get; init; }

    /// <summary>+16 ANIMATTR0.</summary>
    public float Attribute0 { get; init; }

    /// <summary>+20 ANIMATTR1.</summary>
    public float Attribute1 { get; init; }

    /// <summary>+24 COLORS0.</summary>
    public uint Colors0 { get; init; } = uint.MaxValue;

    /// <summary>+28 COLORS1.</summary>
    public uint Colors1 { get; init; } = uint.MaxValue;

    /// <summary>+32 COLORS2.</summary>
    public uint Colors2 { get; init; } = uint.MaxValue;

    /// <summary>+36 COLORS3: the model's render parameter (0x1012), a trail segment's state.</summary>
    public uint Colors3 { get; init; } = uint.MaxValue;

    /// <summary>
    /// The carrier's core flags, which the original does not put in the state but its carriers act
    /// on (NoRot, ZRot, RandomPerModel, Attached of Game's ExtModelObjectFlags); 0 for a carrier without.
    /// </summary>
    public ObjectFlags Flags { get; init; }

    /// <summary>The carrier's model slot this state is for (0…2; 1…3 of an item's attach models), −1 for none.</summary>
    public int Slot { get; init; } = -1;

    /// <summary>+68: the model's state kept for the carrier and slot (CXR_ModelInstance), null without one.</summary>
    public IModelInstance? Instance { get; init; }

    /// <summary>+72: what the carrier keeps for the model (the original's client data of the slot), or null.</summary>
    public object? ClientData { get; init; }

    /// <summary>Поверхность стены на обломке SurfaceDebris (+52 оригинального состояния).</summary>
    public Reclave.Formats.Surfaces.Surface? SurfaceOverride { get; init; }

    /// <summary>+44: a skeleton the model reads points of — an item's own for its attach models (a blade's trail); null for none.</summary>
    public Skeleton? Skeleton { get; init; }

    /// <summary>Точка внутри корпуса носителя: свет факела не должен пересекать стену или пол.</summary>
    public Vector3? LightOrigin { get; init; }

    /// <summary>+48: the node matrices of that skeleton's pose, when the carrier has one; empty otherwise.</summary>
    public ReadOnlyMemory<Matrix4x4> Pose { get; init; }
}

/// <summary>Путь носителя модели: выборки и бокс в мировых координатах, время в секундах.</summary>
public interface IModelPath
{
    float Duration { get; }
    int KeyCount { get; }
    Reclave.Engine.Physics.Box3 Bounds { get; }
    bool TryMatrix(float time, out Matrix4x4 matrix);
}

/// <summary>
/// The state a model keeps for one carrier and slot (CXR_ModelInstance, created by the model's slot 28):
/// the emitter's matrix history of particles, a trail's points. The client creates it when an update
/// brings the slot a new model (GameClasses.dll 10035AF0) and disposes of it when the model changes or
/// the carrier goes; once a client tick the carrier hands it its matrix (vt+28, 100DDEA0 and its kin).
/// Implemented by the rendering backend's procedural models; the client core only keeps and refreshes it.
/// </summary>
public interface IModelInstance : IDisposable
{
    /// <summary>
    /// Whether the carrier should refresh it now (vt+32), asked before the carrier works out its
    /// matrix: always by default; a weapon's trail asks its owner whether an attack is under way
    /// (client message 0x1041). <paramref name="owner"/> is the object whose tick it is.
    /// </summary>
    bool NeedsRefresh(ClientObject? owner, ClientWorld world) => true;

    /// <summary>A client tick of the carrier (vt+28): record what the model needs from it.</summary>
    void Refresh(in ModelInstanceRefresh refresh);
}

/// <summary>
/// One refresh of a model instance (vt+28 of CXR_ModelInstance: object, world, ticks, matrix, count, flags).
/// </summary>
/// <param name="Owner">The carrier; null for an item in hand, whose instance was made without one.</param>
/// <param name="World">The client's world.</param>
/// <param name="Ticks">Whole ticks of the carrier's time (the model's time is Ticks · 0.05).</param>
/// <param name="Matrix">The carrier's matrix at the tick, as its drawing would take it.</param>
/// <param name="Count">The original's fifth argument, 1 from every carrier.</param>
/// <param name="Flags">The carrier's word for the model — as a rule its COLORS3.</param>
public readonly record struct ModelInstanceRefresh(ClientObject? Owner, ClientWorld World, int Ticks, Matrix4x4 Matrix, int Count, uint Flags);

/// <summary>
/// What the client core asks of a model resource besides drawing it (the CXR_Model's GetParam and
/// slot 28): whether it runs by its carrier's own time, and the state it keeps per carrier and slot.
/// </summary>
public interface IClientModel
{
    /// <summary>
    /// GetParam(10): animated by its carrier's own time — an attach family's path — rather than the
    /// clock; true for BSP and .xmd models, Particles without <c>ct</c>, Fuse.
    /// </summary>
    bool TakesCarrierTime { get; }

    /// <summary>GetParam(8): wants the attach family's own client data (the path) instead of the slot's.</summary>
    bool WantsCarrierPath => false;

    /// <summary>Slot 28: the state kept for a carrier and slot, or null for a model without one.</summary>
    IModelInstance? CreateInstance(in ModelInstanceRequest request) => null;
}

/// <summary>A request for a model instance: the carrier (null for an item in hand), the slot and the model.</summary>
public readonly record struct ModelInstanceRequest(ClientWorld World, ClientObject? Owner, int Slot, int Resource, string Name);

/// <summary>
/// The client's models by resource (the original's resource table of CXR_Model objects, as far as the
/// client core needs them): BSP and .xmd models run by their carrier's time and keep no state; a
/// procedural model (<c>CTM:Class:parameters</c>) is made once per name by the factory registered for
/// its class, matched without regard to case — the rendering backend registers its own. A class without
/// one gives null: such a model keeps no state and runs by the clock.
/// </summary>
public sealed class ClientModelRegistry
{
    private readonly Dictionary<string, Func<string, string, IClientModel?>> _factories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IClientModel?> _models = new(StringComparer.OrdinalIgnoreCase);
    private readonly IClientModel _mesh = new MeshModel();

    /// <summary>
    /// The factory of a procedural model class: it gets the class name and the parameter string
    /// (the text after the first ':' of the name without its prefix) and gives the model, or null.
    /// </summary>
    public void Register(string modelClass, Func<string, string, IClientModel?> factory)
    {
        _factories[modelClass] = factory;
        _models.Clear();
    }

    /// <summary>Освобождает модели предыдущей карты, сохраняя регистрации классов.</summary>
    public void ClearWorld() => _models.Clear();

    /// <summary>The model of a resource number of <paramref name="resources"/>, or null.</summary>
    public IClientModel? Find(MapResources resources, int resource)
    {
        if (resource <= 0 || resource >= resources.Count)
        {
            return null;
        }

        return resources.ClassOf(resource) switch
        {
            ResourceClass.Bsp or ResourceClass.Bsp2 or ResourceClass.Xmd => _mesh,
            ResourceClass.Custom => Find(resources.NameOf(resource)),
            _ => null,
        };
    }

    /// <summary>The procedural model of a full resource name (<c>CTM:Class:parameters</c>), made once.</summary>
    public IClientModel? Find(string name)
    {
        if (_models.TryGetValue(name, out var model))
        {
            return model;
        }

        var (className, parameters) = ProceduralModelParameters.Split(ResourceNames.Rest(name));
        model = _factories.TryGetValue(className.Trim(), out var factory) ? factory(className.Trim(), parameters) : null;
        _models[name] = model;
        return model;
    }

    // BSP and .xmd models: GetParam(10) holds, no instance.
    private sealed class MeshModel : IClientModel
    {
        public bool TakesCarrierTime => true;
    }
}

/// <summary>
/// A mark to project onto the world (CXR_WallmarkDesc and the arguments of the interface's Create,
/// MXR.dll 100C49E0 → 100C5CA0): the surface by name; the matrix whose Z points out of the wall, its
/// place the mark's centre; the side of the square; how far from the place along Z a face may lie;
/// the flags (1 — white, 2 — fade in the colour instead of alpha, 4 — both sides); the time the
/// surface is drawn at.
/// </summary>
public readonly record struct WallmarkRequest(string Surface, Matrix4x4 Matrix, float Size, float Tolerance, int Flags, float Time);
