using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Reclave.Engine.Physics;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Protocol;

namespace Reclave.Engine.Server;

/// <summary>A world object slot together with the generation that occupied it.</summary>
public readonly record struct ObjectReference(int Index, ushort Generation)
{
    public static ObjectReference None => new(-1, 0);
}

/// <summary>Typed, server-only data supplied while code creates an object.</summary>
public abstract record ObjectSpawnData;

/// <summary>
/// An object of the server's world (CWObject). <see cref="Core"/> goes to clients, everything else
/// stays on the server. The original's vtable slots are the virtual methods below, and the world
/// calls them in the original's order (analysis/gameplay/objects.md §Жизненный цикл, §Слоты
/// CWObject). A class that sends clients more than the core derives from
/// <see cref="ServerObject{TState}"/>. An object knows no clients and no network: it writes its
/// fields, the replicator does the rest (docs/architecture.md §Классы геймплея).
/// </summary>
public abstract class ServerObject
{
    /// <summary>
    /// What goes to clients. The place and the physics state change through
    /// <see cref="ServerWorld.Physics"/>, which keeps the world matrix, the box and the hash with them.
    /// </summary>
    public ObjectCore Core;

    // The physics state PHYSPRIM keys build until OnFinishEvalKeys applies it (+476).
    private PhysicsState? _keyPhysics;

    protected ServerObject()
    {
        Core.ResetPhysics();
    }

    public int Index { get; internal set; }

    /// <summary>How many objects this slot has held; a new one tells clients it is not the old object.</summary>
    public ushort Generation { get; internal set; }

    public ServerWorld World { get; internal set; } = null!;

    /// <summary>The class the object was created as (the end of its template chain).</summary>
    public string ClassName { get; internal set; } = "";

    /// <summary>Исходное имя шаблона до разрешения CLASSNAME; ключ локализации CHAR_….</summary>
    public string TemplateName { get; internal set; } = "";

    /// <summary>The world resource number of <c>CLS:ClassName</c> (+320).</summary>
    public int ClassNumber { get; internal set; }

    /// <summary>Unique in the world, from 1 (+448).</summary>
    public int Guid { get; internal set; }

    /// <summary>The object that created this one, including its slot generation (+456).</summary>
    public ObjectReference OwnerReference { get; internal set; } = ObjectReference.None;

    /// <summary>Index of the live owner, or −1 after its slot has been reused.</summary>
    public int Owner => World.Resolve(OwnerReference);

    /// <summary>TARGETNAME in upper case (+401), or null.</summary>
    public string? Name { get; internal set; }

    /// <summary>TARGET in upper case (+468), or null.</summary>
    public string? Target { get; set; }

    /// <summary>PARENT in upper case: the object to hang on once the world is spawned.</summary>
    public string? ParentName { get; set; }

    /// <summary>SERVERFLAGS (+460): the modes that create the object at load; 0xFF for all.</summary>
    public int ServerFlags { get; set; } = 0xFF;

    /// <summary>The tick of the next OnRefresh (+464): the world adds one after each.</summary>
    public int NextRefreshTick { get; set; }

    /// <summary>Клиентские кадры определяют время обновления объекта; самостоятельный контроллер может их игнорировать.</summary>
    public virtual bool UsesClientControlFrames => true;

    /// <summary>Whether the class reads its IMPACT contact: the physics attaches the CollisionInfo only then (projectiles). Not replicated: clients never want it.</summary>
    public virtual bool WantsImpactData => false;

    /// <summary>Дополнительный мировой бокс отображаемого пути для серверного PVS.</summary>
    public virtual Box3? VisibilityBounds => null;

    /// <summary>
    /// INTERSECTNOTIFY (+452): the objects whose OBJECT_FLAGS meet it send this one 0x03 when it
    /// touches them, and those whose INTERSECTNOTIFY meets its OBJECT_FLAGS get 0x03 from it
    /// (analysis/engine/physics.md §Уведомления о пересечении).
    /// </summary>
    public CollisionFlags IntersectNotify { get; set; }

    public bool IsDestroyed => (Core.Flags & ObjectFlags.Destroyed) != 0;

    /// <summary>The first child (+298), 0 for none; the parent is <see cref="ObjectCore.Parent"/>.</summary>
    public int FirstChild { get; internal set; }

    /// <summary>The previous child of the same parent (+300), 0 for none.</summary>
    public int PreviousSibling { get; internal set; }

    /// <summary>The next child of the same parent (+302), 0 for none.</summary>
    public int NextSibling { get; internal set; }

    // The class's own state for clients; none here, ServerObject<TState> has one.
    internal virtual int StateSize => 0;

    /// <summary>Реплицируемое состояние класса и срок обновления; переопределения дописывают скрытые поля симуляции.</summary>
    public virtual void WriteSimulationState(BinaryWriter writer)
    {
        writer.Write(NextRefreshTick);
        var state = new byte[StateSize];
        CopyState(state, ObjectFlags.HighPrecision);
        writer.Write(state.Length); writer.Write(state);
    }

    public override string ToString() => $"{Index} {ClassName}{(Name is null ? "" : " '" + Name + "'")}";

    internal virtual void CopyState(Span<byte> destination, ObjectFlags clientFlags)
    {
    }

    internal virtual bool WriteStateDelta(ref NetWriter writer, ReadOnlySpan<byte> baseline, ObjectFlags clientFlags) => false;

    /// <summary>Slot 17: first call after the object got its index and place; stamps the creation tick.</summary>
    protected internal virtual void OnCreate()
    {
        Core.AnimationTick = World.Tick;
        NextRefreshTick = World.Tick + 1;
    }

    /// <summary>
    /// Slot 16, once per key except CLASSNAME, in the order of the object's keys; the key is upper
    /// case. True when the key was understood. The base takes the keys every object has
    /// (GameClasses.dll 10038240) and passes over those of the level compiler and blocks ('$').
    /// </summary>
    protected internal virtual bool OnEvalKey(string key, RegistryNode node)
    {
        if (key.StartsWith('$') || key.StartsWith("BRUSH_PLANE", StringComparison.Ordinal) || key.StartsWith("OGR", StringComparison.Ordinal))
        {
            return true;
        }

        var value = node.Value;
        switch (key)
        {
            case "ORIGIN":
            case "ANGLE":
            case "ANGLES":
            case "ROTATION":
                return true; // the world placed the object by them before OnCreate
            case "TARGETNAME":
                World.SetName(this, value);
                return true;
            case "TARGET":
                Target = World.Name(value);
                return true;
            case "PARENT":
                ParentName = World.Name(value);
                return true;
            case "CLIENTFLAGS":
                Core.Flags = (ObjectFlags)KeyFlags.Parse(value, KeyFlags.ClientFlags);
                return true;
            case "SERVERFLAGS":
                ServerFlags = ServerWorld.SpawnFlags(value);
                return true;
            case "ANIM0":
                Core.Anim0 = (short)KeyFlags.Number(value);
                return true;
            case "ANIM1":
                Core.Anim1 = (short)KeyFlags.Number(value);
                return true;
            case "ANIM2":
                Core.Anim2 = (short)KeyFlags.Number(value);
                return true;
            case "ANIMTIME":
                Core.AnimationTick = World.Tick - ObjectPlacement.ParseFloat(value);
                return true;
            case "INTERSECTNOTIFY":
                IntersectNotify = (CollisionFlags)KeyFlags.Parse(value, PhysicsKeyFlags.Collision);
                return true;
            case "PHYSPRIM0":
            case "PHYSPRIM1":
            case "PHYSPRIM2":
                AddKeyPrimitive(value);
                return true;
            case "BRUSHFLAGS":
            case "LIGHT_MINLEVEL":
            case "LIGHT_FLAGS":
            case "LIGHT_SHADOWMODEL":
            case "NAME":
            case "COMMENT":
                return true;
            default:
                return false;
        }
    }

    /// <summary>Slot 19: the parameters code created the object with (a projectile's shooter and damage).</summary>
    protected internal virtual void OnInitInstance(ReadOnlySpan<int> parameters, ObjectSpawnData? data)
    {
    }

    /// <summary>
    /// Slot 18: all keys are read. The base (GameClasses.dll 10034F00) gives the object the physics
    /// state its PHYSPRIM keys built, if they added a primitive; a class that overrides it calls it
    /// first.
    /// </summary>
    protected internal virtual void OnFinishEvalKeys()
    {
        if (_keyPhysics is { Primitive: not PrimitiveType.None } state && !World.Physics.SetPhysics(Index, state))
        {
            World.Log?.Invoke($"(CWObject::OnFinishEvalKeys) {this}: unable to set the physics state.");
        }

        _keyPhysics = null;
    }

    /// <summary>Slot 20: the object was created under an outer matrix (a prefab, a template spawned by code).</summary>
    protected internal virtual void OnTransform(in Matrix4x4 matrix)
    {
    }

    /// <summary>Slot 22, for every object once the world is spawned: the base hangs the object on its PARENT.</summary>
    protected internal virtual void OnSpawnWorld()
    {
        if (string.IsNullOrEmpty(ParentName))
        {
            return;
        }

        if (World.FindRandom(ParentName) is { } parent)
        {
            World.SetParent(Index, parent.Index);
        }
        else
        {
            World.Log?.Invoke($"(CWObject::OnSpawnWorld) Parent object '{ParentName}' not found.");
        }
    }

    /// <summary>Slot 23: the second pass after every object's <see cref="OnSpawnWorld"/>.</summary>
    protected internal virtual void OnSpawnWorldLate()
    {
    }

    /// <summary>Slot 24: the object is being destroyed (not called when the world closes).</summary>
    protected internal virtual void OnDestroy()
    {
    }

    /// <summary>
    /// Slot 25: a message; the answer goes back to the sender. The base (GameClasses.dll 10035E20)
    /// gives its world matrix on 0x20, destroys the object on 0x30, plays a sound where it stands on
    /// 0x31, registers the resource a precached message names on 0x32 and fills a model or sound slot
    /// by name on 0x35 and 0x33.
    /// </summary>
    protected internal virtual int OnMessage(in ObjectMessage message)
    {
        switch (message.Code)
        {
            case ObjectMessages.GetWorldMatrix when message.Data is StrongBox<Matrix4x4> box:
                box.Value = World.WorldMatrix(Index);
                return 1;
            case ObjectMessages.Destroy:
                World.Destroy(Index);
                return 1;
            case ObjectMessages.PlaySound:
                if (message.Data is string { Length: > 0 } played)
                {
                    World.PlaySound(World.WorldMatrix(Index).Translation, World.SoundNumber(played));
                }

                return 1;
            case ObjectMessages.Precache when message.Data is ObjectMessage inner:
                return inner switch
                {
                    { Code: ObjectMessages.PlaySound or ObjectMessages.SetSound, Data: string { Length: > 0 } name } => World.SoundNumber(name) > 0 ? 1 : 0,
                    { Code: ObjectMessages.SetModel, Data: string { Length: > 0 } name } => World.Resources.Model(name) > 0 ? 1 : 0,
                    _ => 1,
                };
            case ObjectMessages.SetModel when message.Param0 is >= 0 and < 3:
                Core.SetModel(message.Param0, message.Data is string { Length: > 0 } model ? World.Resources.Model(model) : 0);
                return 1;
            case ObjectMessages.SetSound when message.Param0 is >= 0 and < 2:
                Core.SetSound(message.Param0, World.SoundNumber(message.Data as string));
                return 1;
            default:
                return 0;
        }
    }

    /// <summary>
    /// The objects a client needs beside this one to show it where it is — the targets it hangs on,
    /// the object whose time it follows —: whoever gets it gets them too (the interest's closure, as
    /// with parents). None by default.
    /// </summary>
    protected internal virtual void ClientNeeds(List<int> objects)
    {
    }

    /// <summary>Slot 27: once a tick while <see cref="NextRefreshTick"/> is due and NOREFRESH is not set.</summary>
    protected internal virtual void OnRefresh()
    {
    }

    /// <summary>Physics event 0 (class static 15): the acceleration for a step; the base has none (GameClasses.dll 10034F60).</summary>
    protected internal virtual Vector3 OnPhysicsAcceleration(float step) => Vector3.Zero;

    /// <summary>Physics events 2–6 (class static 15); the base answers 0.</summary>
    protected internal virtual int OnPhysicsEvent(PhysicsEvent code, int other, float time, float step, Vector3 value, in CollisionInfo info) => 0;

    /// <summary>A segment against the object (class static 14); the base tests its primitive.</summary>
    protected internal virtual bool OnIntersectLine(Vector3 from, Vector3 to, MediumFlags mask, bool wantInfo, ref CollisionInfo info) =>
        World.Physics.IntersectPrimitiveLine(Index, from, to, mask, wantInfo, ref info);

    // Takes the next comma-separated field (GetStrSep); the last field takes the rest.
    private static string TakeField(ref string rest)
    {
        var comma = rest.IndexOf(',', StringComparison.Ordinal);
        var field = comma < 0 ? rest : rest[..comma];
        rest = comma < 0 ? "" : rest[(comma + 1)..];
        return field;
    }

    // A number field (GetStrSep_Float): a field that does not read as a number ends the string and counts 0.
    private static float TakeNumber(ref string rest)
    {
        var field = TakeField(ref rest).Trim();
        if (float.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return number;
        }

        rest = "";
        return 0;
    }

    // PHYSPRIMn = TYPE,d0,d1,d2,o0,o1,o2[,MODEL][,PHYSFLAGS,OBJECTFLAGS,INTERSECTFLAGS][,EXCLUDEOWNER]
    // (Phys_AddPrimitive, GameClasses.dll 10037E30): the keys' state starts as the default with
    // OBJECT_FLAGS PHYSOBJECT (10037D20); one primitive only; a MODEL that names no BSP model adds
    // none, but the flags after it still count.
    private void AddKeyPrimitive(string value)
    {
        var state = _keyPhysics ?? (PhysicsState.Default with { Collision = CollisionFlags.PhysObject });
        if (state.Primitive != PrimitiveType.None)
        {
            World.Log?.Invoke($"(CWObject::Phys_AddPrimitive) {this}: too many physics primitives.");
            return;
        }

        var rest = value;
        var typeName = TakeField(ref rest).Trim();
        var type = typeName.Length > 0 && (char.IsAsciiDigit(typeName[0]) || typeName.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            ? KeyFlags.Number(typeName)
            : PhysicsKeyFlags.Primitives.IndexOf(typeName.ToUpperInvariant());
        if (type is not (1 or 2 or 6 or 7))
        {
            World.Log?.Invoke($"(CWObject::Phys_AddPrimitive) {this}: invalid primitive '{value}'.");
            _keyPhysics = state;
            return;
        }

        var size = new Vector3(TakeNumber(ref rest), TakeNumber(ref rest), TakeNumber(ref rest));
        var offset = new Vector3(TakeNumber(ref rest), TakeNumber(ref rest), TakeNumber(ref rest));
        var added = (PrimitiveType)type;
        var model = 0;
        if (added == PrimitiveType.Model)
        {
            var name = TakeField(ref rest).Trim();
            model = name.Length > 0 ? World.Resources.Model(name) : 0;
            if (model == 0 || World.Resources.ClassOf(model) != ResourceClass.Bsp || World.Files.GetBsp(World.Resources.NameOf(model)) is null)
            {
                World.Log?.Invoke($"(CWObject::Phys_AddPrimitive) {this}: '{name}' is not a physical model.");
                added = PrimitiveType.None;
            }
        }

        state.SetPrimitive(added, size, offset, model);
        if (rest.Length > 0)
        {
            state.Flags = (PhysicsFlags)KeyFlags.Parse(TakeField(ref rest), PhysicsKeyFlags.Physics);
            state.Collision = (CollisionFlags)KeyFlags.Parse(TakeField(ref rest), PhysicsKeyFlags.Collision);
            state.Intersection = (CollisionFlags)KeyFlags.Parse(TakeField(ref rest), PhysicsKeyFlags.Collision);
        }

        while (rest.Length > 0)
        {
            if (KeyFlags.Parse(TakeField(ref rest), PhysicsKeyFlags.ExcludeOwner) == 1)
            {
                state.ExcludeObject = (short)Owner;
            }
        }

        _keyPhysics = state;
    }
}

/// <summary>A class that sends clients a state of its own besides the core (Р8, Р13).</summary>
public abstract class ServerObject<TState> : ServerObject
    where TState : unmanaged, IReplicated<TState>
{
    /// <summary>What goes to clients besides <see cref="ServerObject.Core"/>.</summary>
    public TState State;

    internal sealed override int StateSize => Unsafe.SizeOf<TState>();

    /// <summary>
    /// The state as a client with <paramref name="clientFlags"/> for the object gets it: all of it by
    /// default. A class keeps from the others what only the owner's prediction reads (the owner's
    /// flag 0x20, as the character's buttons, GameClasses.dll 101499F0).
    /// </summary>
    public virtual TState StateFor(ObjectFlags clientFlags) => State;

    [WireFormat]
    internal sealed override void CopyState(Span<byte> destination, ObjectFlags clientFlags)
    {
        var state = StateFor(clientFlags);
        MemoryMarshal.Write(destination, in state);
    }

    [WireFormat]
    internal sealed override bool WriteStateDelta(ref NetWriter writer, ReadOnlySpan<byte> baseline, ObjectFlags clientFlags)
    {
        var state = StateFor(clientFlags);
        return TState.WriteDelta(ref writer, in state, MemoryMarshal.Read<TState>(baseline));
    }
}

/// <summary>An object of a class the remake does not implement yet: the base behaviour only.</summary>
public sealed class BasicObject : ServerObject
{
}

/// <summary>Message codes the engine and the base object use (analysis/gameplay/objects.md §Каталог кодов).</summary>
public static class ObjectMessages
{
    /// <summary>To the game object: a client connected (P0 — the client).</summary>
    public const int ClientConnected = 0x10;

    /// <summary>To the game object: a client left (P0 — the client).</summary>
    public const int ClientLeft = 0x11;

    /// <summary>To the game object: a client entered the game (P0 — the client).</summary>
    public const int ClientEntered = 0x12;

    /// <summary>To the game object: the world is loaded.</summary>
    public const int WorldLoaded = 0x13;

    /// <summary>To the game object: a client changed its variables (P0 — the client).</summary>
    public const int ClientVariables = 0x14;

    /// <summary>A client's chat line to the game object: P0 the client, P1 1 for the team only, Data the text.</summary>
    public const int Chat = 0x15;

    /// <summary>To the game object: the world closes.</summary>
    public const int WorldClosing = 0x16;

    /// <summary>Команда окна: P0 — клиент аутентифицированной сессии, Data — текст.</summary>
    public const int ClientGameCommand = 0x18;

    /// <summary>Data — a <c>StrongBox&lt;Matrix4x4&gt;</c> that gets the object's world matrix.</summary>
    public const int GetWorldMatrix = 0x20;

    public const int Destroy = 0x30;

    /// <summary>Data — a sound name, played where the object stands.</summary>
    public const int PlaySound = 0x31;

    /// <summary>Data — a message whose sound or model to register before it is needed (<see cref="SimpleMessage.SendPrecache"/>).</summary>
    public const int Precache = 0x32;

    /// <summary>P0 — sound slot, data — sound name ("" switches it off).</summary>
    public const int SetSound = 0x33;

    /// <summary>P0 — model slot, data — model name.</summary>
    public const int SetModel = 0x35;

    /// <summary>The impulse of level scripts: P0 — its value, sender — the activator.</summary>
    public const int Impulse = 0x110;
}
