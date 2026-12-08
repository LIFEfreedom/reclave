using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;
using Reclave.Protocol;

namespace Reclave.Engine.Client;

/// <summary>
/// The client's copy of a server object (CWObject_Client): the core and class state the server
/// sent, the class that draws it, and the world matrices of this update and the one before, which
/// the frame interpolates between (analysis/engine/client.md §Объекты на клиенте).
/// </summary>
public sealed class ClientObject
{
    internal ClientObject(int index, ushort generation, int classNumber, string className, ClientClass objectClass)
    {
        Index = index;
        Generation = generation;
        ClassNumber = classNumber;
        ClassName = className;
        Class = objectClass;
        State = objectClass.StateSize > 0 ? new byte[objectClass.StateSize] : [];
    }

    private readonly int[] _instanceModels = new int[3];
    private readonly IModelInstance?[] _instances = new IModelInstance?[3];
    private readonly object?[] _slotData = new object?[3];

    public int Index { get; }

    public ushort Generation { get; }

    public int ClassNumber { get; }

    public string ClassName { get; }

    public ClientClass Class { get; }

    public ObjectCore Core;

    /// <summary>The class state as bytes; <see cref="ClientClass{TState}"/> reads it as its struct.</summary>
    public byte[] State { get; }

    /// <summary>The matrix in the world after the last update (+168): where the class put it, or <see cref="CoreMatrix"/>.</summary>
    public Matrix4x4 WorldMatrix { get; internal set; } = Matrix4x4.Identity;

    /// <summary>The matrix the core gives: its local matrix times the parent's world matrix.</summary>
    public Matrix4x4 CoreMatrix { get; internal set; } = Matrix4x4.Identity;

    /// <summary>What the class keeps with the copy on the client (the original's client data pointers).</summary>
    public object? ClassData { get; set; }

    /// <summary>
    /// The copy's parent has not come yet (or waits itself): it is neither drawn nor collided with
    /// until it does (docs/architecture.md §Сервер, «Репликация»).
    /// </summary>
    public bool WaitsForParent { get; internal set; }

    /// <summary>The matrix in the world one update before (+232); equal to <see cref="WorldMatrix"/> when there is nothing to interpolate.</summary>
    public Matrix4x4 PreviousWorldMatrix { get; internal set; } = Matrix4x4.Identity;

    /// <summary>
    /// A client-only object (<see cref="ClientWorld.CreateClientObject"/>, places from
    /// <see cref="WorldLimits.Objects"/>): the server knows nothing of it.
    /// </summary>
    public bool IsClientOnly => Index >= WorldLimits.Objects;

    /// <summary>Gone from its world: removed by an update, replaced, destroyed or left with its world.</summary>
    public bool IsDestroyed { get; private set; }

    /// <summary>
    /// The state the model in <paramref name="slot"/> (0…2) keeps for this object (+428 + 4·slot), made
    /// when an update brought the slot its model (GameClasses.dll 10035AF0); null when the model keeps none.
    /// </summary>
    public IModelInstance? ModelInstance(int slot) => _instances[slot];

    /// <summary>What a class keeps for the model in <paramref name="slot"/> (the client data cell +388 + 4·slot).</summary>
    public object? SlotData(int slot) => _slotData[slot];

    public void SetSlotData(int slot, object? data) => _slotData[slot] = data;

    public override string ToString() => $"{Index} {ClassName}";

    /// <summary>
    /// The refreshes that waited while the copy was outside the camera's PVS (#30): runs of ticks
    /// with the matrices each tick's refresh would have seen; <see cref="ClientWorld"/> plays them
    /// before the copy is refreshed or drawn again. Null or empty — none.
    /// </summary>
    internal List<MissedRefresh>? MissedRefreshes { get; set; }

    // Whether the next SyncModelInstances would dispose of an instance or make one.
    internal bool InstancesChange()
    {
        for (var slot = 0; slot < 3; slot++)
        {
            if (Core.Model(slot) != _instanceModels[slot] && (_instances[slot] is not null || Core.Model(slot) > 0))
            {
                return true;
            }
        }

        return false;
    }

    // The models of the three slots the instances were made for; a slot whose number changed gets a
    // new instance (the old one is disposed of), an empty one none.
    internal void SyncModelInstances(ClientWorld world)
    {
        for (var slot = 0; slot < 3; slot++)
        {
            var model = Core.Model(slot);
            if (model == _instanceModels[slot])
            {
                continue;
            }

            _instances[slot]?.Dispose();
            _instances[slot] = null;
            _instanceModels[slot] = model;
            if (model > 0 && world.Models.Find(world.Resources, model) is { } found)
            {
                _instances[slot] = found.CreateInstance(new ModelInstanceRequest(world, this, slot, model, world.Resources.NameOf(model)));
            }
        }
    }

    // The object goes: its class hears it first, then the instances are disposed of.
    internal void Destroy(ClientWorld world)
    {
        if (IsDestroyed)
        {
            return;
        }

        IsDestroyed = true;
        Class.OnDestroy(this, world);
        if (MissedRefreshes is { } missed)
        {
            MissedRefreshes = null;
            world.Spare(missed);
        }

        for (var slot = 0; slot < 3; slot++)
        {
            _instances[slot]?.Dispose();
            _instances[slot] = null;
            _instanceModels[slot] = 0;
            _slotData[slot] = null;
        }
    }

}

/// <summary>Ticks <paramref name="First"/>…<paramref name="Last"/> whose refreshes waited, with the matrices they would have seen.</summary>
internal readonly record struct MissedRefresh(int First, int Last, Matrix4x4 World, Matrix4x4 Previous);

/// <summary>
/// The view the object a client plays gives the frame (messages 32 and 36 to its class): the eye's
/// matrix in the object's axes — X forward, Y left, Z up, the translation where the eye is —, the
/// field of view in degrees and the far plane.
/// </summary>
public readonly record struct ClientCamera(Matrix4x4 Matrix, float FieldOfView, float FarPlane);

/// <summary>
/// What the client does with objects of a class: the original's 16 static functions of a class
/// (analysis/gameplay/objects.md §Клиентские функции класса) as virtual methods of one shared,
/// stateless instance per class (docs/architecture.md §Классы геймплея). A class with its own
/// state derives from <see cref="ClientClass{TState}"/>. Client messages come with the stages that
/// need them.
/// </summary>
public abstract class ClientClass
{
    /// <summary>Bytes of the class state; 0 without one.</summary>
    public virtual int StateSize => 0;

    /// <summary>Reads the class state's delta (the codec part of static 9).</summary>
    public virtual void ReadStateDelta(ref NetReader reader, Span<byte> state) =>
        throw new ProtocolException($"{GetType().Name} has no state, yet an update sent one.");

    /// <summary>A new copy arrived (static 2 for client objects; the copy's first update here).</summary>
    public virtual void OnCreate(ClientObject obj, ClientWorld world)
    {
    }

    /// <summary>An update changed the copy (static 9 after its codec).</summary>
    public virtual void OnUpdated(ClientObject obj, ClientWorld world)
    {
    }

    /// <summary>
    /// A client-only object made by <see cref="ClientWorld.CreateClientObject"/> with the data its
    /// creator gave (static 2 of client objects); <see cref="OnCreate"/> by default.
    /// </summary>
    public virtual void OnCreateClientObject(ClientObject obj, ClientWorld world, object? data) => OnCreate(obj, world);

    /// <summary>
    /// The copy goes — an update removed it, a new object took its place, the world changed, or a
    /// client-only object was destroyed —, before its model instances are disposed of.
    /// </summary>
    public virtual void OnDestroy(ClientObject obj, ClientWorld world)
    {
    }

    /// <summary>
    /// Once per server tick an update covers (static 4), and once per client tick for a client-only
    /// object: carriers hand their model instances the tick's matrix here (100DDEA0).
    /// </summary>
    public virtual void OnRefresh(ClientObject obj, ClientWorld world)
    {
    }

    /// <summary>
    /// Whether <see cref="OnRefresh"/> runs every tick wherever the object is (#30). False — as the
    /// original (GW:100C60C0), only while the object is in the PVS of the last frame's camera; the
    /// ticks it waited are played before it is refreshed or drawn again, so what comes into view is up
    /// to date. True for a class whose refresh is heard or keeps the object alive — animation sounds,
    /// a lifetime, a flight or an extrapolation that decides where it is —, or does nothing.
    /// </summary>
    public virtual bool RefreshesOutOfView => false;

    /// <summary>
    /// Ремейк: объект виден сквозь стены (<see cref="IRenderSink.HighlightsOccluded"/>), поэтому
    /// рисуется и вне портального графа вида — союзник в соседнем помещении.
    /// </summary>
    public virtual bool SeenThroughWalls(ClientObject obj, ClientWorld world) => false;

    /// <summary>Once a frame before the frame is drawn, with the seconds since the last frame (<see cref="ClientWorld.Frame"/>).</summary>
    public virtual void OnFrame(ClientObject obj, ClientWorld world, float seconds)
    {
    }

    /// <summary>Draws the object through the sink (static 6); the frame calls it for every visible object.</summary>
    public virtual void OnRender(ClientObject obj, ClientWorld world, IRenderSink sink)
    {
    }

    /// <summary>
    /// Where the class puts the copy at the update's tick instead of where its core says (static 4
    /// moving it, as the attach family does along its path); its children follow. False — the core.
    /// </summary>
    public virtual bool TryPlace(ClientObject obj, ClientWorld world, out Matrix4x4 matrix)
    {
        matrix = default;
        return false;
    }

    /// <summary>
    /// A message to the copy on the client (static 7): the physics' IMPACT (0x02) while the client
    /// moves it, the frame's camera and viewport requests. The answer goes back as the server's
    /// does; 0 — not taken.
    /// </summary>
    public virtual int OnMessage(ClientObject obj, ClientWorld world, in ObjectMessage message) => 0;

    /// <summary>
    /// A net message from the server object (static 8, OnClientNetMsg), with the update of its tick;
    /// the first byte is its type (a character's 0x23 — a voice line).
    /// </summary>
    public virtual void OnNetMessage(ClientObject obj, ClientWorld world, ReadOnlySpan<byte> data)
    {
    }

    /// <summary>
    /// A net message to the class itself, with no object (the server's +804, GW:100B39B0 → the
    /// client's class by name), after the update's object messages: the point it is about and the
    /// bytes, the first of them its type (ClientDebris '@' and 'A').
    /// </summary>
    public virtual void OnClassMessage(ClientWorld world, Vector3 point, ReadOnlySpan<byte> data)
    {
    }

    /// <summary>Physics event 0 of a copy the client moves (static 15): its acceleration; none by default.</summary>
    public virtual Vector3 OnPhysicsAcceleration(ClientObject obj, ClientWorld world, float step) => Vector3.Zero;

    /// <summary>Physics events 2–6 of a copy the client moves or hits (static 15); a still obstacle answers 0.</summary>
    public virtual int OnPhysicsEvent(ClientObject obj, ClientWorld world, PhysicsEvent code, int other, float time, float step, Vector3 value, in CollisionInfo info) => 0;

    /// <summary>A segment against the copy (static 14): its primitive by default.</summary>
    public virtual bool OnIntersectLine(ClientObject obj, ClientWorld world, Vector3 from, Vector3 to, MediumFlags mask, bool wantInfo, ref CollisionInfo info) =>
        world.Physics.IntersectPrimitiveLine(obj.Index, from, to, mask, wantInfo, ref info);

    /// <summary>
    /// The frame's camera and viewport from the object the client plays (messages 32 and 36, static
    /// 7); false — the class gives none.
    /// </summary>
    public virtual bool OnCamera(ClientObject obj, ClientWorld world, out ClientCamera camera)
    {
        camera = default;
        return false;
    }

    /// <summary>Матрица цели FORCECAMERATARGET; отказ возвращает камеру игрока.</summary>
    public virtual bool TryCameraTarget(ClientObject obj, ClientWorld world, out Matrix4x4 matrix)
    {
        // ReviewV9 C9-3: the drawn matrix; a lerp by Fraction ran backwards over an update of k ticks (Fraction from 1 − k).
        matrix = world.InterpolatedMatrix(obj);
        return !obj.WaitsForParent;
    }

    /// <summary>
    /// Whether the client predicts the copy it plays now (static 5, docs/architecture.md §Клиент,
    /// <c>Prediction</c>); a class that does gives <see cref="CreatePredictionData"/> and
    /// <see cref="PredictFrame"/>.
    /// </summary>
    public virtual bool Predicts(ClientObject obj, ClientWorld world) => false;

    /// <summary>Последнее непредсказуемое воздействие сервера на свою копию; −1, если класс его не сообщает.</summary>
    public virtual int PredictionImpactTick(ClientObject obj) => -1;

    /// <summary>Граница непрерывного движения: появление, телепорт или смена режима физики.</summary>
    public virtual ulong PredictionPlacementRevision(ClientObject obj) => 0;

    /// <summary>The class's own data for a prediction of the copy: what the server does not send.</summary>
    public virtual IPredictionData? CreatePredictionData(ClientObject obj, ClientWorld world) => null;

    /// <summary>
    /// One frame of the prediction (the frame step, GameClasses.dll 1015A720) on the copy
    /// <see cref="ClientWorld.Prediction"/> holds: the object's refresh with the frame's records up
    /// to <paramref name="end"/>/128 of the tick.
    /// </summary>
    public virtual void PredictFrame(ClientObject obj, ClientWorld world, ControlFrame frame, int end)
    {
    }

    /// <summary>Whether the prediction may put this copy elsewhere for its frames (<see cref="PlaceForPrediction"/>).</summary>
    public virtual bool ArrangesForPrediction(ClientObject obj) => false;

    /// <summary>
    /// Where the copy stands, and how fast it moves, while the server takes a frame at
    /// <paramref name="tick"/> (docs/architecture.md §Физика: a gamephysics platform by its path);
    /// false — where the server has it now.
    /// </summary>
    public virtual bool PlaceForPrediction(ClientObject obj, ClientWorld world, int tick, out Matrix4x4 local, out Motion motion)
    {
        local = default;
        motion = default;
        return false;
    }
}

/// <summary>A client class whose objects carry a state of <typeparamref name="TState"/>.</summary>
public abstract class ClientClass<TState> : ClientClass
    where TState : unmanaged, IReplicated<TState>
{
    public sealed override int StateSize => Unsafe.SizeOf<TState>();

    [WireFormat]
    public sealed override void ReadStateDelta(ref NetReader reader, Span<byte> state) =>
        TState.ReadDelta(ref reader, ref MemoryMarshal.AsRef<TState>(state));

    /// <summary>The object's state as the struct, to read or change on the client.</summary>
    protected static ref TState StateOf(ClientObject obj) => ref MemoryMarshal.AsRef<TState>(obj.State.AsSpan());

    /// <summary>The state of the prediction's copy as the struct.</summary>
    protected static ref TState PredictedStateOf(ClientWorld world) => ref MemoryMarshal.AsRef<TState>(world.Prediction.State);
}

/// <summary>Client classes by the name of the server's class (the CLS: resource a copy is created with).</summary>
public sealed class ClientClassRegistry
{
    private readonly Dictionary<string, ClientClass> _classes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ClientClass _basic = new BasicClientClass();

    public void Register(string name, ClientClass objectClass) => _classes[name] = objectClass;

    /// <summary>The class registered under the name, or one that does nothing (the original's empty statics).</summary>
    public ClientClass Find(string name) => _classes.GetValueOrDefault(name) ?? _basic;

    private sealed class BasicClientClass : ClientClass
    {
        public override bool RefreshesOutOfView => true;
    }
}
