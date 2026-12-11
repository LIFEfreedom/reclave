using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;
using Reclave.Protocol;

namespace Reclave.Engine.Client;

/// <summary>
/// The world as the client knows it, only from the server's messages (CWorld_ClientCore,
/// analysis/engine/client.md): copies of the server's objects under the same indices, the world's
/// resources under the server's numbers, the last server tick, the physics of the copies and the
/// frame passes that let each object's class draw it; and the client's own objects — debris, sparks —
/// in the places after the server's (<see cref="CreateClientObject"/>), which no update knows of.
/// </summary>
public sealed class ClientWorld
{
    /// <summary>The places of client-only objects, after the server's (docs/architecture.md §Клиент).</summary>
    public const int ClientObjectSlots = 512;

    private const int MaxDepth = 64;

    private readonly ClientClassRegistry _classes;
    private readonly ResourceManager? _files;
    /// <summary>Resource numbers the server may name; models and sounds address them by ushort.</summary>
    private const int MaxResources = 65535;

    private readonly ClientObject?[] _objects = new ClientObject?[WorldLimits.Objects];
    private readonly Dictionary<int, RetiredReplica> _retiredReplicas = [];

    // ReviewV9 C9-1: object instances (index, generation) whose one-shot client effect is done. The
    // copy that leaves the area of interest is deleted with its state, and the copy that comes back
    // with the same generation must not do it again; the original froze the copy instead.
    private readonly HashSet<(int Index, ushort Generation)> _doneOnce = [];
    private readonly int[] _computed = new int[WorldLimits.Objects];
    private readonly int[] _linked = new int[WorldLimits.Objects];
    private readonly int[] _firstChild = new int[WorldLimits.Objects];
    private readonly int[] _nextSibling = new int[WorldLimits.Objects];
    private readonly ClientObject?[] _clientObjects = new ClientObject?[ClientObjectSlots];
    private readonly ushort[] _clientGenerations = new ushort[ClientObjectSlots];
    // ReviewV3 №186: временные списки и массивы применения обновления — поля, переиспользуемые
    // между пакетами (вместо выделений на пакет).
    private readonly List<ClientObject> _createdUpdate = [], _updatedUpdate = [];
    private SoundRecord[] _soundRecordsUpdate = [];
    private SoundEvent[] _playedUpdate = [];
    private (int Index, byte[] Data)[] _messagesUpdate = [];
    private (int ClassNumber, Vector3 Point, byte[] Data)[] _classMessagesUpdate = [];
    private readonly Dictionary<Type, object> _services = [];
    private readonly List<WallmarkRequest> _wallmarks = [];
    private int _stamp;
    private bool _clientSlotsFullLogged;

    // #30: the scene graph of the refresh, made once per world when a frame has given an eye.
    private ClientSceneGraph? _graph;
    private bool _graphLoaded;
    private bool _eyeKnown;

    /// <summary>
    /// Ticks of refreshes a copy outside the camera's PVS keeps to play (#30), 10 s: more than the
    /// histories of particles and trails reach back (20 records of a life / 15 apart).
    /// </summary>
    public const int MaxMissedRefreshes = 200;

    private const int MaxSpareMissed = 64;
    private readonly Stack<List<MissedRefresh>> _spareMissed = new();

    public ClientWorld(ClientClassRegistry classes, ResourceManager? files = null, ClientModelRegistry? models = null)
    {
        _classes = classes;
        _files = files;
        Models = models ?? new ClientModelRegistry();
        Physics = new PhysicsWorld(new PhysicsObjects(this), server: false) { Log = message => Log?.Invoke(message) };
        Prediction = new ClientPrediction(this);
    }

    /// <summary>The process's files the client reads beside the server's messages (paths), or null.</summary>
    public ResourceManager? Files => _files;

    /// <summary>Console output of the client.</summary>
    public Action<string>? Log { get; set; }

    /// <summary>What the client core knows of the world's models: their kind of time and their instances.</summary>
    public ClientModelRegistry Models { get; }

    /// <summary>
    /// The physics of the copies (the client's slots 20–22, analysis/gameplay/physics.md §Мир
    /// клиента): each copy where the server holds it — its core under its parent's, not where its
    /// class draws it — without notifications; the copies' classes answer its events and lines.
    /// Prediction moves the client's own character in it.
    /// </summary>
    public PhysicsWorld Physics { get; }

    /// <summary>The prediction of the object the client plays (<see cref="PlayerObject"/>).</summary>
    public ClientPrediction Prediction { get; }

    /// <summary>Where sounds go: the server's sounds as updates bring them, and the objects' loops after each update.</summary>
    public ISoundOutput? Sound { get; set; }
    public IMusicOutput? Music { get; set; }
    /// <summary>Сервер перематывает сцену: обновления применяются без ожидания реального времени.</summary>
    public bool TimeLeap { get; set; }

    /// <summary>
    /// The marks put on the world's model 0 in this world, in order (CWorld_ClientCore slot 178, GameWorld.dll
    /// 100D0680 → the BSP's wallmark interface, slot 3): the renderer projects each once onto the faces it
    /// covers. A new world starts with none.
    /// </summary>
    public IReadOnlyList<WallmarkRequest> Wallmarks => _wallmarks;

    /// <summary>Puts a mark on the world (slot 178): <see cref="Wallmarks"/>.</summary>
    public void AddWallmark(in WallmarkRequest request) => _wallmarks.Add(request);

    /// <summary>A helper client classes keep per world, made by <paramref name="create"/> on first use.</summary>
    public T Service<T>(Func<ClientWorld, T> create)
        where T : class
    {
        if (!_services.TryGetValue(typeof(T), out var service))
        {
            service = create(this);
            _services[typeof(T)] = service;
        }

        return (T)service;
    }

    /// <summary>
    /// The client's control records (+1820): numbered as they are added, sent every frame, dropped
    /// when an update confirms them; prediction replays what is left.
    /// </summary>
    public ControlQueue Controls { get; } = new();

    /// <summary>The header of the last applied update.</summary>
    public UpdateHeader LastHeader { get; private set; }

    /// <summary>The client's registry as the server sends it (+748): PLAYEROBJ, GAMEOBJ, windows, HUD.</summary>
    public ClientRegistry Registry { get; } = new();

    /// <summary>The index of the client's own object by its registry (PLAYEROBJ), 0 for none.</summary>
    public int PlayerObject => Registry.GetInt(ClientRegistry.Main, ClientRegistry.PlayerObject);

    public MapResources Resources { get; private set; } = new("");

    public string WorldName { get; private set; } = "";

    /// <summary>The server's number of the world (message World); Loaded gives it back.</summary>
    public int WorldNumber { get; private set; } = -1;

    /// <summary>The server tick of the last applied update.</summary>
    public int ServerTick { get; private set; }

    /// <summary>
    /// The tick a class's refresh stands for: while an update's refreshes run, each server tick it
    /// covers in turn (they run before its records, 100CC750); <see cref="ServerTick"/> otherwise.
    /// </summary>
    public int RefreshTick { get; private set; }

    /// <summary>The fraction of a tick past <see cref="ServerTick"/> the frame shows, set by the clock.</summary>
    public float Fraction { get; set; }

    /// <summary>Game time the frame shows, in seconds.</summary>
    public double Time => (ServerTick + Fraction) * (double)TickTime.Seconds;

    /// <summary><see cref="Time"/> for the animation of surfaces, as <see cref="SurfaceClock"/> gives it.</summary>
    public float SurfaceTime => SurfaceClock(Time);

    /// <summary>
    /// A game time as a float that still moves smoothly (ReviewV11 F11-4): after three days of a
    /// server's life the float's step was 31 ms. It starts again every 8192 s, where a surface's
    /// animation may jump once; the step stays under 1 ms.
    /// </summary>
    public static float SurfaceClock(double time) => (float)(time % 8192);

    /// <summary>Активные серверные копии; завершённые локально сетевые остатки сюда не входят.</summary>
    public int Count { get; private set; }

    /// <summary>Updates applied since the world began.</summary>
    public int UpdatesApplied { get; private set; }

    /// <summary>
    /// Each update once applied, with the digest of what the client holds (<see cref="UpdateDigest"/>,
    /// client −1: the session knows its number): xdfdump net-check compares it with the server's. Null —
    /// no digests are computed.
    /// </summary>
    public Action<UpdateDigestRecord>? UpdateApplied { get; set; }

    /// <summary>A server object's copy (1…2 047) or a client-only object (2 048…2 559) by its index, or null.</summary>
    public ClientObject? this[int index] => (uint)index < WorldLimits.Objects
        ? _objects[index]
        : (uint)(index - WorldLimits.Objects) < ClientObjectSlots ? _clientObjects[index - WorldLimits.Objects] : null;

    /// <summary>The client-only objects there are now, in the order of their places.</summary>
    public ClientObjectSet ClientObjects => new(_clientObjects, 0);

    /// <summary>How many client-only objects there are.</summary>
    public int ClientObjectCount { get; private set; }

    /// <summary>Where the frame being drawn looks from (<see cref="Render(IRenderSink, Vector3)"/>); a light's flare is sized by it.</summary>
    public Vector3 Eye { get; private set; }

    /// <summary>The server objects' copies there are now, in the order of their slots (1…2 047).</summary>
    public ClientObjectSet Objects => new(_objects, 1);

    /// <summary>
    /// The matrix to draw an object with (GameWorld.dll 100D1BF0): between the previous and the
    /// current world matrix by the frame's place in the last update's span — <see cref="Fraction"/>
    /// runs 0 → 1 over an update of one tick and 1 − k → 1 over one of k ticks (UPDATEDIVIDE, or a
    /// link that held ticks back), so the move of k ticks takes k ticks to show.
    /// </summary>
    public Matrix4x4 InterpolatedMatrix(ClientObject obj)
    {
        var ticks = Math.Max(1, LastHeader.Ticks);
        return Interpolation.Interpolate(obj.PreviousWorldMatrix, obj.WorldMatrix, (Fraction + ticks - 1) / ticks);
    }

    /// <summary>
    /// How far a copy hung on the predicted object — as its child or further down — stands from
    /// where the frame draws that object: the head with its <see cref="ClientPrediction.VisualOffset"/>
    /// less the server's copy, interpolated or at the whole tick (<paramref name="whole"/>). Zero
    /// without a head or for a copy not hung on it. The copies' own matrices are composed from the
    /// server's copy, so without this a guest's shield or flame trails its model by the lead.
    /// </summary>
    public Vector3 PredictionLead(ClientObject obj, bool whole)
    {
        var head = Prediction.Index;
        if (!Prediction.HasHead || head == 0 || obj.Index == head || this[head] is not { } predicted)
        {
            return Vector3.Zero;
        }

        var parent = obj.Core.Parent;
        for (var depth = 0; parent != head; depth++)
        {
            if (parent == 0 || depth >= MaxDepth || this[parent] is not { } holder)
            {
                return Vector3.Zero;
            }

            parent = holder.Core.Parent;
        }

        var server = whole ? predicted.WorldMatrix : InterpolatedMatrix(predicted);
        return Prediction.WorldMatrix.Translation + Prediction.VisualOffset - server.Translation;
    }

    /// <summary>Seconds of an object's animation: (tick − animation tick + fraction) · 0.05 (GameClasses.dll 10037A80).</summary>
    public float AnimationTime(ClientObject obj) => (ServerTick - obj.Core.AnimationTick + Fraction) * TickTime.Seconds;

    /// <summary>
    /// Проходы кадра (GW100D2110): сначала FirstPass — мир, небо и пользовательские порталы,
    /// затем подготовка вида и проход 0. Клиентские объекты идут после зеркальных.
    /// INVISIBLE и копии без родителя пропускаются. Отсечение прохода 0 делегируется sink;
    /// LINKINFINITE видим всегда, без графа видимы все объекты.
    /// </summary>
    public void Render(IRenderSink sink)
    {
        for (var pass = 1; pass >= 0; pass--)
        {
            Render(_objects, sink, pass);
            Render(_clientObjects, sink, pass);
            if (pass == 1) sink.PrepareView();
        }
    }

    /// <summary>
    /// The frame's passes as seen from <paramref name="eye"/> (<see cref="Eye"/>). From then on the
    /// updates of this world refresh only what the PVS of the last such eye sees (#30, <see cref="ClientClass.RefreshesOutOfView"/>).
    /// </summary>
    public void Render(IRenderSink sink, Vector3 eye)
    {
        Eye = eye;
        _eyeKnown = true;
        Render(sink);
    }

    /// <summary>Refreshes the last update let wait outside the camera's PVS (#30): objects × ticks.</summary>
    public int RefreshesWaited { get; private set; }

    // A refresh of a tick (static 4): a copy outside the PVS of the last frame's camera keeps the tick
    // to play later, others play what they kept first. The matrix becomes the previous one either way,
    // so a copy coming into view is interpolated from where it was a tick ago (the original kept the
    // old one, client.md §Клиентский Simulate).
    private void Refresh(ClientObject obj, ClientSceneGraph? graph, ReadOnlySpan<byte> row)
    {
        var current = obj.WorldMatrix;
        if (graph is not null && !RefreshesAlways(obj) && !graph.Sees(row, obj))
        {
            Miss(obj, current);
            RefreshesWaited++;
        }
        else
        {
            CatchUp(obj);
            if (!obj.IsDestroyed)
            {
                obj.Class.OnRefresh(obj, this);
            }
        }

        obj.PreviousWorldMatrix = current;
    }

    // What is refreshed wherever it is: by its class, the world, sky and portals of the first pass,
    // the played object and the predicted one.
    private bool RefreshesAlways(ClientObject obj) =>
        obj.Class.RefreshesOutOfView || (obj.Core.Flags & ObjectFlags.FirstPass) != 0
        || obj.Index == PlayerObject || obj.Index == Prediction.Index;

    private void Miss(ClientObject obj, in Matrix4x4 world)
    {
        var tick = RefreshTick;
        var missed = obj.MissedRefreshes ??= TakeMissed();
        if (missed.Count > 0 && missed[^1] is var last && last.Last == tick - 1 && last.World == world && last.Previous == obj.PreviousWorldMatrix)
        {
            missed[^1] = last with { Last = tick };
        }
        else
        {
            missed.Add(new MissedRefresh(tick, tick, world, obj.PreviousWorldMatrix));
        }

        var oldest = tick - MaxMissedRefreshes + 1;
        while (missed[0].Last < oldest)
        {
            missed.RemoveAt(0);
        }

        if (missed[0].First < oldest)
        {
            missed[0] = missed[0] with { First = oldest };
        }
    }

    // ReviewV4 #242: the lists of copies that went serve the next copies that wait, grown as they
    // are - effects and projectiles come and go out of view all the time, and each new copy grew
    // a list of its own (MaxSpareMissed are kept).
    internal List<MissedRefresh> TakeMissed() => _spareMissed.Count > 0 ? _spareMissed.Pop() : [];

    internal void Spare(List<MissedRefresh> missed)
    {
        if (_spareMissed.Count >= MaxSpareMissed) { return; }
        missed.Clear();
        _spareMissed.Push(missed);
    }

    // The refreshes a copy kept, tick by tick with the matrices and the tick each would have seen.
    private void CatchUp(ClientObject obj)
    {
        if (obj.MissedRefreshes is not { Count: > 0 } missed)
        {
            return;
        }

        var (tick, world, previous) = (RefreshTick, obj.WorldMatrix, obj.PreviousWorldMatrix);
        obj.MissedRefreshes = null;
        foreach (var run in missed)
        {
            for (var t = run.First; t <= run.Last && !obj.IsDestroyed; t++)
            {
                RefreshTick = t;
                obj.WorldMatrix = run.World;
                obj.PreviousWorldMatrix = run.Previous;
                obj.Class.OnRefresh(obj, this);
            }
        }

        RefreshTick = tick;
        obj.WorldMatrix = world;
        obj.PreviousWorldMatrix = previous;
        missed.Clear();
        obj.MissedRefreshes ??= missed;
    }

    // A slot's model changes: the old instances get the ticks they waited for before they go, as they
    // would have had them tick by tick.
    private void CatchUpBeforeNewInstances(ClientObject obj)
    {
        if (obj.MissedRefreshes is { Count: > 0 } && obj.InstancesChange())
        {
            CatchUp(obj);
        }
    }

    // The refresh's graph and the leaf of the last frame's eye; null — every object is refreshed: no
    // frame gave an eye yet, the world has no PVS, or the eye is outside the leaves (GW:100C60C0).
    private ClientSceneGraph? RefreshGraph(out int leaf)
    {
        leaf = -1;
        if (!_eyeKnown)
        {
            return null;
        }

        if (!_graphLoaded)
        {
            _graphLoaded = true;
            var model = WorldName.Length > 0 && _files?.GetWorld(WorldName) is { Models.Count: > 0 } file ? file.Models[0] : null;
            _graph = WorldVisibility.Of(model) is { } visibility ? new ClientSceneGraph(this, visibility) : null;
        }

        if (_graph is null)
        {
            return null;
        }

        leaf = _graph.Visibility.LeafOf(Eye);
        return leaf > 0 ? _graph : null;
    }

    /// <summary>
    /// The frame's step before it is drawn: every object's class (<see cref="ClientClass.OnFrame"/>)
    /// with the seconds since the last frame, the server's copies first, a copy waiting for its parent skipped.
    /// </summary>
    public void Frame(float seconds)
    {
        foreach (var obj in _objects)
        {
            if (obj is { WaitsForParent: false })
            {
                obj.Class.OnFrame(obj, this, seconds);
            }
        }

        for (var place = 0; place < ClientObjectSlots; place++)
        {
            if (_clientObjects[place] is { } obj)
            {
                obj.Class.OnFrame(obj, this, seconds);
            }
        }
    }

    /// <summary>
    /// A client-only object of the client class <paramref name="className"/> at <paramref name="matrix"/>
    /// in the lowest free place from 2 048 (the original's client objects): it counts its time from
    /// this tick, is refreshed once a client tick, drawn after the server's copies and goes with the
    /// world or by <see cref="DestroyClientObject"/>; no update, digest or check of the server sees it.
    /// The class hears <see cref="ClientClass.OnCreateClientObject"/> with <paramref name="data"/>.
    /// With every place taken nothing is made: null, and one line in the log per world.
    /// </summary>
    public ClientObject? CreateClientObject(string className, in Matrix4x4 matrix, object? data = null)
    {
        var place = Array.IndexOf(_clientObjects, null);
        if (place < 0)
        {
            if (!_clientSlotsFullLogged)
            {
                _clientSlotsFullLogged = true;
                Log?.Invoke($"(ClientWorld::CreateClientObject) All {ClientObjectSlots} client object places are taken; {className} is not created.");
            }

            return null;
        }

        var generation = ++_clientGenerations[place];
        var obj = new ClientObject(WorldLimits.Objects + place, generation, 0, className, _classes.Find(className));
        obj.Core.AnimationTick = RefreshTick;
        obj.CoreMatrix = matrix;
        obj.WorldMatrix = matrix;
        obj.PreviousWorldMatrix = matrix;
        _clientObjects[place] = obj;
        ClientObjectCount++;
        obj.Class.OnCreateClientObject(obj, this, data);
        if (!obj.IsDestroyed)
        {
            obj.SyncModelInstances(this);
        }

        return obj;
    }

    /// <summary>A client-only object goes: its class hears <see cref="ClientClass.OnDestroy"/>, its model instances are disposed of.</summary>
    public void DestroyClientObject(ClientObject obj)
    {
        var place = obj.Index - WorldLimits.Objects;
        if (!obj.IsClientOnly || (uint)place >= ClientObjectSlots || _clientObjects[place] != obj)
        {
            return;
        }

        _clientObjects[place] = null;
        ClientObjectCount--;
        obj.Destroy(this);
    }

    /// <summary>
    /// Завершает серверную копию локально (GW100CD8B0), сохраняя только данные для сетевых дельт.
    /// Повторный NEW той же генерации после PVS её не создаёт; новый мир/поколение начинает заново.
    /// Декали принадлежат миру и переживают копию.
    /// </summary>
    /// <summary>
    /// Takes the one-shot client effect of this object instance (its index and generation) for this
    /// world: true the first time, false for every later copy of the same instance (ReviewV9 C9-1).
    /// </summary>
    public bool TakeOnce(ClientObject obj) => _doneOnce.Add((obj.Index, obj.Generation));

    /// <summary>Lets the instance's one-shot effect happen again, when its trigger was seen to reset.</summary>
    public void ReleaseOnce(ClientObject obj) => _doneOnce.Remove((obj.Index, obj.Generation));

    public void DestroyReplica(ClientObject obj)
    {
        if (obj.IsClientOnly || this[obj.Index] != obj) { return; }
        _retiredReplicas[obj.Index] = new RetiredReplica(obj);
        _objects[obj.Index] = null;
        Physics.Remove(obj.Index);
        Count--;
        obj.Destroy(this);
    }

    /// <summary>Puts a client-only object at <paramref name="matrix"/>; the frame interpolates from where its last tick left it.</summary>
    public void PlaceClientObject(ClientObject obj, in Matrix4x4 matrix)
    {
        if (obj.IsClientOnly && this[obj.Index] == obj)
        {
            obj.CoreMatrix = matrix;
            obj.WorldMatrix = matrix;
        }
    }

    /// <summary>A client-only object's class changed its models: instances for the new ones, as an update gives a copy's.</summary>
    public void UpdateClientObjectModels(ClientObject obj)
    {
        if (obj.IsClientOnly && !obj.IsDestroyed)
        {
            CatchUpBeforeNewInstances(obj);
            obj.SyncModelInstances(this);
        }
    }

    private void Render(ClientObject?[] objects, IRenderSink sink, int pass)
    {
        foreach (var obj in objects)
        {
            if (obj is null || obj.WaitsForParent || (obj.Core.Flags & ObjectFlags.Invisible) != 0 || ((obj.Core.Flags & ObjectFlags.FirstPass) != 0) != (pass == 1))
            {
                continue;
            }

            if (pass == 0 && (obj.Core.Flags & ObjectFlags.LinkInfinite) == 0 && !sink.IsVisible(obj)
                && !(sink.HighlightsOccluded && obj.Class.SeenThroughWalls(obj, this))) continue;

            // #30: what comes into view plays the refreshes it waited for before it is drawn.
            CatchUp(obj);
            if (obj.IsDestroyed) continue;
            obj.Class.OnRender(obj, this, sink);
        }
    }

    /// <summary>
    /// The frame's camera (message 32 and 36 to the class of the object the client plays); false
    /// when it plays none or its class gives no camera.
    /// </summary>
    public bool TryGetCamera(out ClientCamera camera)
    {
        camera = default;
        if (this[PlayerObject] is not { WaitsForParent: false } obj || !obj.Class.OnCamera(obj, this, out camera)) { return false; }
        var target = Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraTarget);
        if (target != obj.Index && this[target] is { WaitsForParent: false } forced
            && forced.Generation == Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraGeneration))
        {
            if (forced.Class.TryCameraTarget(forced, this, out var matrix)) { camera = camera with { Matrix = matrix }; }
        }
        else
        {
            target = Registry.GetInt(ClientRegistry.Main, ClientRegistry.WindowCameraTarget);
            if (target != obj.Index && this[target] is { WaitsForParent: false } window
                && window.Generation == Registry.GetInt(ClientRegistry.Main, ClientRegistry.WindowCameraGeneration)
                && window.Class.TryCameraTarget(window, this, out var matrix)) { camera = camera with { Matrix = matrix }; }
            else if (Registry.TryGetWindowCamera(out var saved)) { camera = camera with { Matrix = saved }; }
        }
        return true;
    }

    /// <summary>
    /// A new world (message World): the old copies and resources go, and so does the old world's
    /// object the client played — its index means another object here until the server's registry
    /// names the new one.
    /// </summary>
    [WireFormat]
    internal void BeginWorld(WorldInfo info)
    {
        if (info.ObjectSlots != WorldLimits.Objects)
        {
            throw new ProtocolException($"The server has {info.ObjectSlots} object slots, the client {WorldLimits.Objects}.");
        }

        Sound?.BeginWorld();

        // Every object goes with the old world, the client's own too, and their instances with them.
        foreach (var obj in _objects)
        {
            obj?.Destroy(this);
        }

        foreach (var obj in _clientObjects)
        {
            obj?.Destroy(this);
        }

        Array.Clear(_objects);
        _retiredReplicas.Clear();
        _doneOnce.Clear();
        Array.Clear(_clientObjects);
        _wallmarks.Clear();
        _graph = null;
        _graphLoaded = false;
        _eyeKnown = false;
        ClientObjectCount = 0;
        _clientSlotsFullLogged = false;
        Physics.Clear();
        Controls.Clear();
        Prediction.Clear();
        Models.ClearWorld();
        _files?.ReleaseWorldResources(info.Name);
        TimeLeap = false;
        Registry.Set(ClientRegistry.Main, ClientRegistry.PlayerObject, 0);
        Registry.Set(ClientRegistry.Main, ClientRegistry.ForceCameraTarget, 0);
        Registry.Set(ClientRegistry.Main, ClientRegistry.ForceCameraGeneration, 0);
        Registry.Set(ClientRegistry.Main, ClientRegistry.WindowCameraTarget, 0);
        Registry.Set(ClientRegistry.Main, ClientRegistry.WindowCameraGeneration, 0);
        Registry.SetWindowCamera(null);
        Count = 0;
        UpdatesApplied = 0;
        WorldName = info.Name;
        WorldNumber = info.Number;
        Resources = new MapResources(info.Name);
    }

    [WireFormat]
    internal void SetResources(IEnumerable<ResourceEntry> entries)
    {
        foreach (var entry in entries)
        {
            if (entry.Number < 1 || entry.Number > MaxResources || entry.Class > (byte)ResourceClass.NavigationGraph)
            {
                throw new ProtocolException($"Invalid resource {entry.Number} '{entry.Name}'.");
            }

            Resources.Set(entry.Number, (ResourceClass)entry.Class, entry.Name);
        }
    }

    /// <summary>
    /// Applies an update in the original's order (UnpackClientUpdate, GameWorld.dll 100CC750): the
    /// prediction's data brought up to the confirmed record (mode 1) and the records dropped, classes
    /// refresh once per tick the update covers — each object's current matrix becomes its previous
    /// one after its refresh (100C60C0), so the refresh still sees the last update's move —, then the
    /// records — removed, new, changed — then the world matrices, the prediction checked against the
    /// server (mode 2), and the tick's events: sounds, net messages (Р9). A new object starts without
    /// interpolation.
    /// </summary>
    [WireFormat]
    internal void ApplyUpdate(ReadOnlySpan<byte> data)
    {
        var reader = new NetReader(data);
        var header = UpdateHeader.Read(ref reader);
        LastHeader = header;
        Prediction.BeforeUpdate(header.LastControl, header.ControlRemainder);
        Controls.Acknowledge(header.LastControl, header.ControlRemainder);
        var records = reader.ReadUInt16();
        var graph = RefreshGraph(out var eyeLeaf);
        var row = graph is null ? default : graph.Visibility.Row(eyeLeaf);
        RefreshesWaited = 0;
        for (var tick = 0; tick < header.Ticks; tick++)
        {
            RefreshTick = header.Tick - header.Ticks + tick + 1;
            foreach (var obj in _objects)
            {
                if (obj is not null)
                {
                    Refresh(obj, graph, row);
                }
            }

            // The client's own objects after the copies, as their places follow; one may go meanwhile.
            for (var place = 0; place < ClientObjectSlots; place++)
            {
                if (_clientObjects[place] is { } own)
                {
                    Refresh(own, graph, row);
                }
            }
        }

        ServerTick = header.Tick;
        Controls.ShownTick = header.Tick;
        RefreshTick = header.Tick;
        _createdUpdate.Clear(); _updatedUpdate.Clear();
        var created = _createdUpdate; var updated = _updatedUpdate;
        for (var i = 0; i < records; i++)
        {
            var recordHeader = reader.ReadUInt16();
            var index = recordHeader & ObjectRecord.IndexMask;
            if (index == 0)
            {
                throw new ProtocolException("A record for object 0.");
            }

            if ((recordHeader & ObjectRecord.Alive) == 0)
            {
                if (_retiredReplicas.TryGetValue(index, out var gone)) { gone.Present = false; }
                if (_objects[index] is { } removed)
                {
                    _objects[index] = null;
                    Physics.Remove(index);
                    Count--;
                    removed.Destroy(this);
                }

                continue;
            }

            ClientObject? obj = null;
            _retiredReplicas.TryGetValue(index, out var retired);
            if ((recordHeader & ObjectRecord.New) != 0)
            {
                var generation = reader.ReadUInt16();
                var classNumber = reader.ReadUInt16();
                if (retired is not null && retired.Generation == generation && retired.ClassNumber == classNumber)
                {
                    // NEW кодируется от пустого ядра, даже если эту генерацию уже проецировали.
                    retired.Core = default;
                    Array.Clear(retired.State);
                    retired.Present = true;
                }
                else
                {
                    _retiredReplicas.Remove(index);
                    retired = null;
                    var className = ResourceNames.Rest(Resources.NameOf(classNumber));
                    obj = new ClientObject(index, generation, classNumber, className, _classes.Find(className));
                    Count += _objects[index] is null ? 1 : 0;

                    // Another generation in the place: the old copy goes first.
                    _objects[index]?.Destroy(this);
                    _objects[index] = obj;
                    created.Add(obj);
                }
            }
            else if (retired is null)
            {
                obj = _objects[index] ?? throw new ProtocolException($"An update for object {index}, which the client does not have.");
                updated.Add(obj);
            }
            else if (!retired.Present)
            {
                throw new ProtocolException($"An update for object {index}, which the client does not have.");
            }

            if ((recordHeader & ObjectRecord.HasCore) != 0)
            {
                if (retired is not null) { ObjectCore.ReadDelta(ref reader, ref retired.Core); }
                else { ObjectCore.ReadDelta(ref reader, ref obj!.Core); }

                // A slot's new model gets its instance as the record is read (10035AF0).
                if (obj is not null)
                {
                    CatchUpBeforeNewInstances(obj);
                    obj.SyncModelInstances(this);
                }
            }

            if ((recordHeader & ObjectRecord.HasState) != 0)
            {
                var length = reader.ReadUInt16();
                var bytes = reader.ReadBytes(length);
                var objectClass = obj?.Class ?? _classes.Find(ResourceNames.Rest(Resources.NameOf(retired!.ClassNumber)));
                if (objectClass.StateSize > 0)
                {
                    var stateReader = new NetReader(bytes);
                    objectClass.ReadStateDelta(ref stateReader, obj?.State ?? retired!.State);
                    if (!stateReader.End)
                    {
                        throw new ProtocolException($"The state of {obj} is {stateReader.Remaining} bytes longer than its codec.");
                    }
                }
            }
        }

        var sounds = reader.ReadUInt16();
        if (_soundRecordsUpdate.Length < sounds) { _soundRecordsUpdate = new SoundRecord[sounds]; }
        if (_playedUpdate.Length < sounds) { _playedUpdate = new SoundEvent[sounds]; }
        var soundRecords = _soundRecordsUpdate; var played = _playedUpdate;
        for (var i = 0; i < sounds; i++)
        {
            soundRecords[i] = SoundRecord.Read(ref reader);
            played[i] = SoundEvent.FromRecord(soundRecords[i]);
        }

        var messageCount = reader.ReadUInt16();
        if (_messagesUpdate.Length < messageCount) { _messagesUpdate = new (int Index, byte[] Data)[messageCount]; }
        var messages = _messagesUpdate;
        for (var i = 0; i < messageCount; i++)
        {
            var index = reader.ReadUInt16();
            if (index >= _objects.Length)
            {
                throw new ProtocolException($"Net message for object {index} is outside 1…{_objects.Length - 1}.");
            }
            var length = reader.ReadByte();
            messages[i] = (index, reader.ReadBytes(length).ToArray());
        }

        var classMessageCount = reader.ReadUInt16();
        if (_classMessagesUpdate.Length < classMessageCount) { _classMessagesUpdate = new (int ClassNumber, Vector3 Point, byte[] Data)[classMessageCount]; }
        var classMessages = _classMessagesUpdate;
        for (var i = 0; i < classMessageCount; i++)
        {
            var classNumber = reader.ReadUInt16();
            var point = reader.ReadVector3();
            var length = reader.ReadByte();
            classMessages[i] = (classNumber, point, reader.ReadBytes(length).ToArray());
        }

        if (!reader.End)
        {
            throw new ProtocolException($"{reader.Remaining} bytes after the last record.");
        }

        UpdateWorldMatrices();
        foreach (var obj in updated)
        {
            obj.Class.OnUpdated(obj, this);
        }

        // Some classes keep a placed matrix of their own. They first need the new CoreMatrix, then
        // OnUpdated resets that placement from it; compute once more before physics and prediction
        // observe the update (projectile extrapolation and attach-family caches rely on this order).
        if (updated.Count > 0)
        {
            UpdateWorldMatrices();
        }

        RelinkPhysics();
        foreach (var obj in created)
        {
            obj.PreviousWorldMatrix = obj.WorldMatrix;
            obj.Class.OnCreate(obj, this);
        }

        Prediction.AfterUpdate(header.LastControl, header.ControlRemainder);

        foreach (var obj in _objects)
        {
            // NOREFRESH objects are not interpolated (GameWorld.dll 100A2D70).
            if (obj is not null && (obj.Core.Flags & ObjectFlags.NoRefresh) != 0)
            {
                obj.PreviousWorldMatrix = obj.WorldMatrix;
            }
        }

        if (Sound is { } output)
        {
            for (var i = 0; i < sounds; i++)
            {
                output.Play(played[i]);
            }

            // The objects' loops (GW:100D33D0): every object's two slots at its place; gone objects stop.
            for (var index = 1; index < _objects.Length; index++)
            {
                var obj = _objects[index];
                var position = obj?.WorldMatrix.Translation ?? Vector3.Zero;
                var velocity = obj is null ? Vector3.Zero : (position - obj.PreviousWorldMatrix.Translation) * TickTime.PerSecond;
                output.Loop(index, 0, obj?.Core.Sound0 ?? 0, position, velocity);
                output.Loop(index, 1, obj?.Core.Sound1 ?? 0, position, velocity);
            }
        }

        // The tick's net messages to objects (static 8), after the records they may speak of.
        for (var i = 0; i < messageCount; i++)
        {
            var (index, bytes) = messages[i];
            if (_objects[index] is { } target)
            {
                target.Class.OnNetMessage(target, this, bytes);
            }
        }

        // Then those to client classes (GW:100B39B0 on the server's side), by the class's name.
        for (var i = 0; i < classMessageCount; i++)
        {
            var (classNumber, point, bytes) = classMessages[i];
            _classes.Find(ResourceNames.Rest(Resources.NameOf(classNumber))).OnClassMessage(this, point, bytes);
        }

        UpdatesApplied++;
        if (UpdateApplied is { } applied)
        {
            applied(new UpdateDigestRecord(-1, WorldNumber, UpdatesApplied, header.Tick, Digest(soundRecords, sounds, messages, messageCount, classMessages, classMessageCount)));
        }

        // ReviewV4 N4-6: the reused buffers must not keep the applied packets alive.
        Array.Clear(messages, 0, messageCount);
        Array.Clear(classMessages, 0, classMessageCount);
    }

    // What the client holds after an update: its copies, the update's sounds and messages.
    private ulong Digest(SoundRecord[] soundRecords, int soundCount, (int Index, byte[] Data)[] messages, int messageCount, (int ClassNumber, Vector3 Point, byte[] Data)[] classMessages, int classMessageCount)
    {
        var digest = new UpdateDigest();
        for (var index = 1; index < _objects.Length; index++)
        {
            if (_objects[index] is { } obj)
            {
                digest.AddObject(obj.Index, obj.Generation, obj.ClassNumber, obj.Core, obj.State);
            }
            else if (_retiredReplicas.TryGetValue(index, out var retired) && retired.Present)
            {
                digest.AddObject(index, retired.Generation, retired.ClassNumber, retired.Core, retired.State);
            }
        }

        for (var i = 0; i < soundCount; i++)
        {
            digest.AddSound(soundRecords[i]);
        }

        for (var i = 0; i < messageCount; i++)
        {
            digest.AddMessage(messages[i].Index, messages[i].Data);
        }

        for (var i = 0; i < classMessageCount; i++)
        {
            digest.AddClassMessage(classMessages[i].ClassNumber, classMessages[i].Point, classMessages[i].Data);
        }

        return digest.Value;
    }

    // Максимум один сетевой остаток на серверное место, без ссылки на ClientObject/модели/класс.
    private sealed class RetiredReplica(ClientObject obj)
    {
        public ushort Generation { get; } = obj.Generation;
        public int ClassNumber { get; } = obj.ClassNumber;
        public ObjectCore Core = obj.Core;
        public byte[] State { get; } = obj.State;
        public bool Present { get; set; } = true;
    }

    // Local matrix · parent's world, parents first (GameWorld.dll 100A2D70).
    private void UpdateWorldMatrices()
    {
        _stamp++;
        for (var i = 1; i < _objects.Length; i++)
        {
            ComputeWorld(i, 0);
        }
    }

    // Every copy into the physics where its core puts it under its parent, parents first; the
    // children lists come from the copies' parents.
    private void RelinkPhysics()
    {
        Array.Clear(_firstChild);
        Array.Clear(_nextSibling);
        for (var i = _objects.Length - 1; i >= 1; i--)
        {
            if (_objects[i] is { } obj && obj.Core.Parent != 0 && obj.Core.Parent != i && obj.Core.Parent < _objects.Length && _objects[obj.Core.Parent] is not null)
            {
                _nextSibling[i] = _firstChild[obj.Core.Parent];
                _firstChild[obj.Core.Parent] = i;
            }
        }

        for (var i = 1; i < _objects.Length; i++)
        {
            Link(i, 0);
        }
    }

    private void Link(int index, int depth)
    {
        if (_objects[index] is not { } obj || _linked[index] == _stamp)
        {
            return;
        }

        _linked[index] = _stamp;
        var parent = obj.Core.Parent;
        if (parent != 0 && parent != index && depth < MaxDepth)
        {
            if (parent >= _objects.Length)
            {
                throw new ProtocolException($"Object {index} names parent {parent} outside 1…{_objects.Length - 1}.");
            }
            Link(parent, depth + 1);
        }

        if (Physics.IsPresent(index))
        {
            Physics.Relink(index);
        }
        else
        {
            Physics.Add(index);
        }
    }

    private Matrix4x4 ComputeWorld(int index, int depth)
    {
        if (_objects[index] is not { } obj)
        {
            return Matrix4x4.Identity;
        }

        if (_computed[index] == _stamp)
        {
            return obj.WorldMatrix;
        }

        var world = obj.Core.LocalMatrix;
        obj.WaitsForParent = false;
        if (obj.Core.Parent != 0 && obj.Core.Parent != index && depth < MaxDepth)
        {
            if (obj.Core.Parent >= _objects.Length)
            {
                throw new ProtocolException($"Object {index} names parent {obj.Core.Parent} outside 1…{_objects.Length - 1}.");
            }
            var parent = ComputeWorld(obj.Core.Parent, depth + 1);
            obj.WaitsForParent = _objects[obj.Core.Parent] is not { } holder || holder.WaitsForParent;
            if ((obj.Core.Flags & ObjectFlags.ParentTranslationOnly) != 0)
            {
                world.Translation += parent.Translation;
            }
            else
            {
                world *= parent;
            }
        }

        obj.CoreMatrix = world;
        _computed[index] = _stamp;
        if (obj.Class.TryPlace(obj, this, out var placed))
        {
            world = placed;
        }

        obj.WorldMatrix = world;
        return world;
    }

    // The copies as the physics sees them (the client's slots 23–27 and the class statics 14 and 15):
    // no notifications and no deferred queue — the client's slot 24 loses its messages. While the
    // prediction steps, its copy stands under the object's index (slots 27 and 148, +440).
    private sealed class PhysicsObjects(ClientWorld world) : IPhysicsObjects
    {
        public bool Exists(int index) => world[index] is { WaitsForParent: false };

        public ref ObjectCore Core(int index) => ref world.Prediction.Predicts(index) ? ref world.Prediction.Core : ref world._objects[index]!.Core;

        public int FirstChild(int index) => world._firstChild[index];

        public bool WantsImpactData(int index) => false;

        public int NextSibling(int index) => world._nextSibling[index];

        public CollisionFlags IntersectNotify(int index) => CollisionFlags.None;

        public BspModel? GetBspModel(int resource) =>
            resource > 0 && resource < world.Resources.Count && world.Resources.ClassOf(resource) == ResourceClass.Bsp
                ? world.Files?.GetBsp(world.Resources.NameOf(resource))
                : null;

        public Vector3 OnPhysicsAcceleration(int index, float step) =>
            world[index] is { } obj ? obj.Class.OnPhysicsAcceleration(obj, world, step) : Vector3.Zero;

        public int OnPhysicsEvent(int index, PhysicsEvent code, int other, float time, float step, Vector3 value, in CollisionInfo info) =>
            world[index] is { } obj ? obj.Class.OnPhysicsEvent(obj, world, code, other, time, step, value, info) : 0;

        public bool OnIntersectLine(int index, Vector3 from, Vector3 to, MediumFlags mask, bool wantInfo, ref CollisionInfo info) =>
            world[index] is { } obj && obj.Class.OnIntersectLine(obj, world, from, to, mask, wantInfo, ref info);

        public int Send(int target, in ObjectMessage message) => world[target] is { } obj ? obj.Class.OnMessage(obj, world, message) : 0;

        public void Post(int target, in ObjectMessage message)
        {
        }

        public void DeliverPosted()
        {
        }
    }
}

/// <summary>Matrix interpolation of the client (GameWorld.dll 100D1BF0, analysis/engine/client.md §Интерполяция).</summary>
public static class Interpolation
{
    /// <summary>A translation jump longer than this (256 units) is not interpolated.</summary>
    public const float MaxStep = 256;

    /// <summary>
    /// Between <paramref name="previous"/> and <paramref name="current"/> at <paramref name="t"/>:
    /// the translation linearly with t clamped to [0, 2.5]; the axes with t clamped to [0, 1.5] as
    /// X = norm(lerp X), Z = norm(X × lerp Y), Y = Z × X. After a jump of more than 256 units, or when
    /// the matrices are equal, the previous matrix itself — as the original does.
    /// </summary>
    public static Matrix4x4 Interpolate(in Matrix4x4 previous, in Matrix4x4 current, float t)
    {
        var from = previous.Translation;
        var to = current.Translation;
        if (Vector3.DistanceSquared(from, to) > MaxStep * MaxStep || previous == current)
        {
            return previous;
        }

        var tr = Math.Clamp(t, 0, 1.5f);
        var x = Vector3.Normalize(Vector3.Lerp(new Vector3(previous.M11, previous.M12, previous.M13), new Vector3(current.M11, current.M12, current.M13), tr));
        var y = Vector3.Lerp(new Vector3(previous.M21, previous.M22, previous.M23), new Vector3(current.M21, current.M22, current.M23), tr);
        var z = Vector3.Normalize(Vector3.Cross(x, y));
        y = Vector3.Cross(z, x);
        var position = Vector3.Lerp(from, to, Math.Clamp(t, 0, 2.5f));
        return new Matrix4x4(
            x.X, x.Y, x.Z, 0,
            y.X, y.Y, y.Z, 0,
            z.X, z.Y, z.Z, 0,
            position.X, position.Y, position.Z, 1);
    }
}
