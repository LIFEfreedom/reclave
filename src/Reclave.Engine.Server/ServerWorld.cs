using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Engine.Server.Navigation;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;

namespace Reclave.Engine.Server;

/// <summary>Settings of a server's world.</summary>
public sealed record ServerOptions
{
    /// <summary>The class of the game object <c>__GAMECONTROL__</c> (the server registry's GameClass).</summary>
    public string GameClass { get; init; } = "GameCampaign";

    /// <summary>
    /// The keys a new game object reads after CLASSNAME, in order: the server registry of its mode
    /// (Sv.xrg, Sv&lt;game&gt;.xrg; GW:100BD185); none by default.
    /// </summary>
    public RegistryNode? GameKeys { get; init; }

    /// <summary>Seed of the world's random choices, such as a PARENT among namesakes.</summary>
    public int Seed { get; init; }

    /// <summary>A world change pauses the world until a client has loaded it (the original's pause 1 and 0x1B).</summary>
    public bool PauseUntilLoaded { get; init; } = true;
}

/// <summary>
/// The only owner of the world (CWorld_ServerCore, analysis/engine/server.md): a table of 2 048
/// places, names, GUIDs and the hierarchy; creation from level keys and templates, destruction,
/// messages and their deferred queue, the physics of the objects, the 20 Hz tick and world
/// changes. It knows no clients: sessions read its objects after the tick (docs/architecture.md
/// §Сервер). Player objects and prefab creation belong to the world; client sessions belong to ServerNetwork.
/// </summary>
public sealed class ServerWorld
{
    /// <summary>The game object is created first in every world and so always gets index 1.</summary>
    public const int GameObjectIndex = 1;

    public const string GameObjectName = "__GAMECONTROL__";

    /// <summary>Places in the deferred message queue (+792); what does not fit is dropped.</summary>
    public const int PostedLimit = 128;

    private const int MaxNameLength = 15;

    private readonly ServerObject?[] _objects = new ServerObject?[WorldLimits.Objects];
    private readonly ushort[] _generations = new ushort[WorldLimits.Objects];
    private readonly Dictionary<string, List<ServerObject>> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, ServerObject> _guids = [];
    private readonly List<int> _destroyed = [];
    private readonly Queue<(int Target, ObjectMessage Message)> _posted = new();
    private readonly List<Player?> _players = [];
    private readonly ControlFrame _frame = new();
    private readonly Dictionary<Type, object> _services = [];
    private readonly List<SoundEvent> _sounds = [];
    private readonly List<SoundEvent> _unsentSounds = [];
    private readonly List<NetMessage> _netMessages = [];
    private readonly List<NetMessage> _unsentNetMessages = [];
    private readonly List<ClassMessage> _classMessages = [];
    private readonly List<ClassMessage> _unsentClassMessages = [];
    private readonly List<(int Client, string Text)> _console = [];
    private readonly ServerClassRegistry _classes;
    private readonly ResourceManager _files;
    private ServerOptions _options;
    private Random _random;
    private int _nextGuid = 1;
    private int _freeHint = 1;
    private bool _freeing;

    public ServerWorld(ServerClassRegistry classes, ResourceManager files, ServerOptions? options = null)
    {
        _classes = classes;
        _files = files;
        _options = options ?? new ServerOptions();
        _random = new Random(_options.Seed);
        Physics = new PhysicsWorld(new PhysicsObjects(this), server: true) { Log = message => Log?.Invoke(message) };
        Physics.NavigationChanged = (oldBox, newBox) => { Navigation?.Invalidate(oldBox); Navigation?.Invalidate(newBox); };
    }

    /// <summary>The classes objects are made of; which of them a player may play (<see cref="ServerClassRegistry.IsPlayable"/>).</summary>
    public ServerClassRegistry Classes => _classes;

    /// <summary>The class of the game object the next <see cref="ChangeWorld"/> makes.</summary>
    public string GameClass => _options.GameClass;

    /// <summary>
    /// Another game for the next world (the host's multiplayer window starts DM or TeamDM on the server
    /// it already runs): the class and keys of the game object, as <c>--mode</c> gives them at start.
    /// The current world keeps its game object until <see cref="ChangeWorld"/>.
    /// </summary>
    public void UseGame(string gameClass, RegistryNode? keys)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameClass);
        _options = _options with { GameClass = gameClass, GameKeys = keys };
    }

    /// <summary>Ticks since the server started; a world change does not reset it.</summary>
    public int Tick { get; private set; }

    /// <summary>Game time in seconds, <see cref="Tick"/> × 0.05.</summary>
    public double Time => Tick * (double)TickTime.Seconds;

    /// <summary>The world's file under Sbz1\Worlds without extension, e.g. <c>Csd01</c>.</summary>
    public string WorldName { get; private set; } = "";

    /// <summary>Counts world changes: a session whose number is behind loads the world again.</summary>
    public int WorldNumber { get; private set; }

    /// <summary>This world's resources under the numbers clients get.</summary>
    public MapResources Resources { get; private set; } = new("");

    public ResourceManager Files => _files;

    /// <summary>The physics of the world's objects: world matrices, the hash, checked moves, the physics step.</summary>
    public PhysicsWorld Physics { get; }

    /// <summary>Навигация этого мира; отсутствует без рабочей сетки 0x200.</summary>
    public NavigationWorld? Navigation { get; private set; }

    public TemplateLibrary Templates => _files.Templates;

    /// <summary>SERVERFLAGS bits of the mode: level objects without any of them are not created (1 = S0).</summary>
    public int SpawnMask { get; set; } = 1;

    public bool IsSimulating { get; private set; }

    /// <summary>The host's pause (console `pause`); a client's Loaded does not lift it.</summary>
    public bool PausedByHost { get; set; }

    /// <summary>True while the pause is the one a world change set, lifted by the first client that loads.</summary>
    public bool PausedForLoading { get; private set; }

    /// <summary>No ticks while paused — by the host or for loading, two reasons as the original counts pauses (exe:4353B5).</summary>
    public bool Paused => PausedByHost || PausedForLoading;

    /// <summary>A world change asked for during the tick; it happens after the tick.</summary>
    public string? RequestedWorld { get; private set; }

    private IReadOnlyList<RegistryNode>? RequestedObjects { get; set; }

    /// <summary>Objects in the table.</summary>
    public int Count { get; private set; }

    /// <summary>Console output of the server.</summary>
    public Action<string>? Log { get; set; }

    /// <summary>The player slots (s+692): a client's or a bot's; a world change keeps them and forgets their objects.</summary>
    public IReadOnlyList<Player?> Players => _players;

    /// <summary>Число выборок генератора текущего мира; диагностический повтор без доступа к внутренностям CLR Random.</summary>
    public long RandomCalls { get; private set; }

    /// <summary>Очередь отложенных сообщений в порядке доставки; диагностическое чтение.</summary>
    public IReadOnlyCollection<(int Target, ObjectMessage Message)> PostedMessages => _posted;

    /// <summary>The object of each player slot (s+856), 0 for none; $player and $allplayers reach them.</summary>
    public IReadOnlyList<int> PlayerObjects => [.. _players.Select(player => player?.Object ?? 0)];

    /// <summary>Sounds started during the current tick; the next tick forgets them.</summary>
    public IReadOnlyList<SoundEvent> Sounds => _sounds;

    /// <summary>Net messages sent during the current tick; the next tick forgets them.</summary>
    public IReadOnlyList<NetMessage> NetMessages => _netMessages;

    /// <summary>Net messages to client classes sent during the current tick; the next tick forgets them.</summary>
    public IReadOnlyList<ClassMessage> ClassMessages => _classMessages;

    public ServerObject? this[int index] => (uint)index < WorldLimits.Objects ? _objects[index] : null;

    public IEnumerable<ServerObject> Objects
    {
        get
        {
            for (var i = 1; i < _objects.Length; i++)
            {
                if (_objects[i] is { } obj)
                {
                    yield return obj;
                }
            }
        }
    }

    /// <summary>SERVERFLAGS as the engine reads them: names S0…S7 or numbers; empty means all modes.</summary>
    public static int SpawnFlags(string? value) =>
        string.IsNullOrWhiteSpace(value) ? 0xFF : KeyFlags.Parse(value, KeyFlags.ServerFlags);

    /// <summary>An object name as the name tree keeps it: upper case (GameWorld.dll 100BC305).</summary>
    public static string NameKey(string value) => value.Trim().ToUpperInvariant();

    /// <summary>The prefix names get while a prefab's objects are made (s+480, "&lt;index&gt;_"); empty otherwise.</summary>
    public string NamePrefix { get; private set; } = "";

    /// <summary>A name read from a key (s+492): the prefab's prefix, then the name in upper case.</summary>
    public string Name(string value) => NamePrefix + NameKey(value);

    /// <summary>Evaluates a key on an object as its own keys are (slot 16): a prefab hands its main object keys so.</summary>
    public static bool EvalKey(ServerObject obj, RegistryNode key) => obj.OnEvalKey(key.Key.ToUpperInvariant(), key);

    /// <summary>
    /// Makes the objects of another world file at a matrix (s+504, prefabs): every object but the
    /// first (the file's worldspawn), placed by its keys times the matrix, its names prefixed with
    /// <paramref name="namePrefix"/> and <c>$WORLD</c> meaning that file while they are made.
    /// </summary>
    public void SpawnWorld(string file, in Matrix4x4 matrix, string namePrefix)
    {
        if (_files.GetWorld(file) is not { } source)
        {
            Log?.Invoke($"(SpawnWorld) No world '{file}'.");
            return;
        }

        var prefix = NamePrefix;
        var expand = Resources.ExpandFile;
        NamePrefix = namePrefix;
        Resources.ExpandFile = Path.HasExtension(file) ? file : file + ".XW";
        try
        {
            foreach (var keys in source.Objects.Skip(1))
            {
                if ((SpawnFlags(keys.GetValue("SERVERFLAGS")) & SpawnMask) != 0)
                {
                    Create(keys, matrix);
                }
            }
        }
        finally
        {
            NamePrefix = prefix;
            Resources.ExpandFile = expand;
        }
    }

    /// <summary>
    /// Replaces the world (World_Change with flag 2, GameWorld.dll 100BF9C5): the old world closes
    /// without OnDestroy, a new table starts with GUID 1, the game object takes index 1 — the old one
    /// with its state when it is of the mode's class, the campaign lives in it; a new one hears 0x10
    /// and 0x14 for every client once the world is spawned — the level's objects are created in the
    /// order of OBJECTATTRIBS if their SERVERFLAGS meet <see cref="SpawnMask"/>, then every object gets
    /// OnSpawnWorld and a second pass. The tick counter and the player slots go on. A game object of
    /// another class finds the players' registries empty and the spawn mask at its default: what the
    /// old one wrote there belonged to another game (ReviewV10 C-1).
    /// <paramref name="objects"/> replaces the world file's objects (synthetic worlds).
    /// </summary>
    public void ChangeWorld(string name, IReadOnlyList<RegistryNode>? objects = null)
    {
        if (objects is null && !_files.HasWorld(name)) { throw new InvalidOperationException($"No world '{name}' under {_files.Sbz1Directory}."); }
        var oldGame = this[GameObjectIndex];
        oldGame?.OnMessage(new ObjectMessage(ObjectMessages.WorldClosing));

        Close();
        WorldUnloading?.Invoke();
        _files.ReleaseWorldResources(name);
        objects ??= _files.GetWorld(name)?.Objects ?? throw new InvalidOperationException($"No world '{name}' under {_files.Sbz1Directory}.");
        WorldName = Path.ChangeExtension(name, null);
        Navigation = NavigationWorld.Create(this);
        WorldNumber++;
        Resources = new MapResources(WorldName);
        _random = new Random(_options.Seed);
        RandomCalls = 0;
        if (_options.PauseUntilLoaded)
        {
            PausedForLoading = true;
        }

        _classes.RegisterKnown(_options.GameClass);
        var carried = oldGame is not null && !oldGame.IsDestroyed && string.Equals(oldGame.ClassName, _options.GameClass, StringComparison.OrdinalIgnoreCase);
        if (carried)
        {
            Reinsert(oldGame!);
        }
        else
        {
            if (oldGame is not null)
            {
                SpawnMask = 1;
                foreach (var player in _players) { player?.Registry.Clear(); }
            }

            var gameKeys = new RegistryNode(GameObjectName, "");
            gameKeys.SetValue("CLASSNAME", _options.GameClass);
            gameKeys.SetValue("TARGETNAME", GameObjectName);
            foreach (var key in _options.GameKeys?.Children ?? []) { gameKeys.Add(key.Clone()); }
            Create(gameKeys);
        }

        foreach (var keys in objects)
        {
            if ((SpawnFlags(keys.GetValue("SERVERFLAGS")) & SpawnMask) != 0)
            {
                Create(keys);
            }
        }

        foreach (var obj in Objects.ToList())
        {
            if (!obj.IsDestroyed)
            {
                obj.OnSpawnWorld();
            }
        }

        foreach (var obj in Objects.ToList())
        {
            if (!obj.IsDestroyed)
            {
                obj.OnSpawnWorldLate();
            }
        }

        if (!carried)
        {
            // A new game object learns of the clients already here.
            foreach (var player in _players.Where(player => player is { Client: >= 0 }).ToList())
            {
                Send(GameObjectIndex, new ObjectMessage(ObjectMessages.ClientConnected, player!.Client));
                Send(GameObjectIndex, new ObjectMessage(ObjectMessages.ClientVariables, player.Client));
            }
        }

        this[GameObjectIndex]?.OnMessage(new ObjectMessage(ObjectMessages.WorldLoaded));
    }

    /// <summary>Хост освобождает графику закрытой карты до чтения следующей.</summary>
    public event Action? WorldUnloading;

    /// <summary>Asks for a world change; it happens after the current tick (or now, outside one).</summary>
    public void RequestWorldChange(string name, IReadOnlyList<RegistryNode>? objects = null)
    {
        if (IsSimulating)
        {
            RequestedWorld = name;
            RequestedObjects = objects;
        }
        else
        {
            ChangeWorld(name, objects);
        }
    }

    /// <summary>
    /// The clients loaded the world: the pause the world change set ends (GameWorld.dll 100B4BE0 — the
    /// original's first client; the network decides when, the stage 4 network plan, fork 1); the
    /// host's own pause stays.
    /// </summary>
    public void ClientLoaded() => PausedForLoading = false;

    /// <summary>
    /// One tick (Simulate, GameWorld.dll 100BAE50): the counter; the players' objects refreshed once
    /// per frame of their control records (<see cref="RefreshPlayers"/>); then OnRefresh for every
    /// object in index order whose refresh tick is due and that has no NOREFRESH — a destroyed one
    /// too, as in the original — then what is left in the deferred queue is delivered (the engine
    /// flushes it only at the end of a physics step; a placement outside one would otherwise wait for
    /// the next) and the destroyed are freed. A world change asked for during the tick stops the
    /// pass and happens after it. True when the world changed.
    /// </summary>
    public bool Simulate()
    {
        if (Paused)
        {
            return false;
        }

        Tick++;
        if (Navigation is { } navigation) { navigation.Tick = Tick; }
        _sounds.Clear();
        _netMessages.Clear();
        _classMessages.Clear();
        IsSimulating = true;
        try
        {
            RefreshPlayers();
            for (var i = 1; i < _objects.Length && RequestedWorld is null; i++)
            {
                var obj = _objects[i];
                if (obj is null || obj.IsDestroyed || (obj.Core.Flags & ObjectFlags.NoRefresh) != 0 || obj.NextRefreshTick > Tick)
                {
                    continue;
                }

                DiagnosticRefreshingObject = i;
                try { DiagnosticBeforeRefresh?.Invoke(obj); obj.OnRefresh(); }
                finally { DiagnosticRefreshingObject = -1; }
                obj.NextRefreshTick++;
            }

            DeliverPosted();
        }
        finally
        {
            IsSimulating = false;
        }

        FreeDestroyed();
        if (RequestedWorld is { } next)
        {
            var objects = RequestedObjects;
            RequestedWorld = null;
            RequestedObjects = null;
            ChangeWorld(next, objects);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Object_Create (GameWorld.dll 100B68E0) for level keys: a CLASSNAME that names a class creates
    /// one object from the keys as they are; one that names a template creates the template's
    /// objects (TemplateLibrary.Spawn), each placed by its own keys. With <paramref name="transform"/>
    /// a class object is placed by its keys' matrix times it and then gets OnTransform; template
    /// objects ignore it, as the engine does. Returns the index of the template's main object, or −1.
    /// </summary>
    public int Create(RegistryNode keys, Matrix4x4? transform = null, int owner = -1, ReadOnlySpan<int> parameters = default, ObjectSpawnData? data = null)
    {
        var className = keys.GetValue("CLASSNAME")?.Trim() ?? "";
        if (_classes.Contains(className))
        {
            var placement = ObjectPlacement.FromKeys(keys);
            if (transform is { } outer)
            {
                placement *= outer;
                keys = ObjectPlacement.WithMatrix(keys, placement);
            }

            return Instantiate(className, keys, placement, transform, owner, parameters, data);
        }

        if (Templates.Find(className) is null)
        {
            Log?.Invoke($"(Object_Create) No class or template '{className}'.");
            return -1;
        }

        Resources.GetOrAdd("TPL:" + className);
        var main = -1;
        foreach (var spawned in Templates.Spawn(keys))
        {
            if (!_classes.Contains(spawned.ClassName))
            {
                Log?.Invoke($"(Object_Create) Template '{className}' gives no class '{spawned.ClassName}'.");
                continue;
            }

            var index = Instantiate(spawned.ClassName, spawned.Keys, spawned.Transform, null, owner, parameters, data, className);
            main = main < 0 && index >= 0 ? index : main;
        }

        return main;
    }

    /// <summary>
    /// Creates an object by the name of a class or a template at a matrix (the server's +724,
    /// GameWorld.dll 100B6DF0): a class gets the matrix and no keys; each object of a template is
    /// placed by its own matrix times <paramref name="transform"/> and gets OnTransform.
    /// </summary>
    public int Create(string classOrTemplate, in Matrix4x4 transform, int owner = -1, ReadOnlySpan<int> parameters = default, ObjectSpawnData? data = null)
    {
        var keys = new RegistryNode(classOrTemplate, "");
        keys.SetValue("CLASSNAME", classOrTemplate);
        if (_classes.Contains(classOrTemplate))
        {
            return Instantiate(classOrTemplate, keys, transform, null, owner, parameters, data);
        }

        if (Templates.Find(classOrTemplate) is null)
        {
            Log?.Invoke($"(Object_Create) No class or template '{classOrTemplate}'.");
            return -1;
        }

        Resources.GetOrAdd("TPL:" + classOrTemplate);
        var main = -1;
        foreach (var spawned in Templates.Spawn(keys))
        {
            if (_classes.Contains(spawned.ClassName))
            {
                var placement = spawned.Transform * transform;
                var index = Instantiate(spawned.ClassName, ObjectPlacement.WithMatrix(spawned.Keys, placement), placement, transform, owner, parameters, data, classOrTemplate);
                main = main < 0 && index >= 0 ? index : main;
            }
        }

        return main;
    }

    /// <summary>A generation-safe reference to the live object in <paramref name="index"/>.</summary>
    public ObjectReference Reference(int index) =>
        this[index] is { IsDestroyed: false } obj ? new ObjectReference(index, obj.Generation) : ObjectReference.None;

    /// <summary>
    /// Gives the objects of one owner, gone by now or not, to another: a player's new body goes on with
    /// what the old one had in the air.
    /// </summary>
    public void PassOwned(ObjectReference from, int to)
    {
        if (from.Index <= 0) { return; }
        var owner = Reference(to);
        foreach (var obj in Objects) { if (obj.OwnerReference == from) { obj.OwnerReference = owner; } }
    }

    /// <summary>The referenced object's current index, or −1 after destruction or slot reuse.</summary>
    public int Resolve(ObjectReference reference) =>
        this[reference.Index] is { IsDestroyed: false } obj && obj.Generation == reference.Generation ? reference.Index : -1;

    /// <summary>
    /// Destroys an object and its children (GameWorld.dll 100B7230): marked destroyed, unhooked from
    /// its parent, OnDestroy, name and GUID dropped. Outside the tick the slot is free at once; during
    /// it the object stays in its slot until the tick ends.
    /// </summary>
    public void Destroy(int index)
    {
        if (this[index] is not { } obj || obj.IsDestroyed)
        {
            return;
        }

        obj.Core.Flags |= ObjectFlags.Destroyed;
        while (obj.FirstChild != 0)
        {
            var child = obj.FirstChild;
            Destroy(child);
            if (obj.FirstChild == child)
            {
                // Already destroyed earlier in the tick: just let go of it.
                if (_objects[child] is { } stale)
                {
                    Unlink(stale);
                }
                else
                {
                    obj.FirstChild = 0;
                }
            }
        }

        Unlink(obj);
        obj.OnDestroy();
        Physics.Remove(index);
        RemoveName(obj);
        _guids.Remove(obj.Guid);
        if (IsSimulating && !_freeing)
        {
            _destroyed.Add(index);
        }
        else
        {
            Free(index);
        }
    }

    public ServerObject? FindGuid(int guid) => _guids.GetValueOrDefault(guid);

    /// <summary>
    /// All objects with the name, ignoring case, oldest name first (s+756); like the engine's name tree
    /// it finds nothing for an empty name or one longer than 15 characters.
    /// </summary>
    public IReadOnlyList<ServerObject> FindAll(string name)
    {
        var key = NameKey(name);
        return key.Length is > 0 and <= MaxNameLength && _names.TryGetValue(key, out var list) ? list : [];
    }

    /// <summary>A helper game code keeps per world, made by <paramref name="create"/> on first use.</summary>
    public T Service<T>(Func<ServerWorld, T> create)
        where T : class
    {
        if (!_services.TryGetValue(typeof(T), out var service))
        {
            service = create(this);
            _services[typeof(T)] = service;
        }

        return (T)service;
    }

    /// <summary>A slot for a client, the lowest free one (−1 — a bot).</summary>
    public Player AddPlayer(int client)
    {
        var slot = _players.IndexOf(null);
        if (slot < 0)
        {
            slot = _players.Count;
            _players.Add(null);
        }

        var player = new Player(slot, client);
        _players[slot] = player;
        return player;
    }

    /// <summary>Frees a slot; its object stays in the world for the game object to decide about.</summary>
    public void RemovePlayer(Player player)
    {
        if (player.Slot < _players.Count && _players[player.Slot] == player)
        {
            _players[player.Slot] = null;
        }
    }

    /// <summary>The slot of a client, or null.</summary>
    public Player? PlayerOf(int client) => _players.FirstOrDefault(player => player is not null && player.Client == client);

    /// <summary>The slot whose object this is, or null.</summary>
    public Player? PlayerOfObject(int index) => index <= 0 ? null : _players.FirstOrDefault(player => player is not null && player.Object == index);

    /// <summary>
    /// Puts an object in a player slot (Player_SetObject, the server's slot 215, GameWorld.dll
    /// 100B9460; 0 empties it): the old object gets PLAYERNR −1 and the new one the slot's number as
    /// keys, and the client's registry gets PLAYEROBJ and GAMEOBJ. A slot without a player becomes a
    /// bot's.
    /// </summary>
    public void SetPlayerObject(int slot, int index)
    {
        while (_players.Count <= slot)
        {
            _players.Add(null);
        }

        if (_players[slot] is not { } player)
        {
            player = new Player(slot, -1);
            _players[slot] = player;
        }

        if (player.Object != index && this[player.Object] is { IsDestroyed: false } old)
        {
            EvalKey(old, new RegistryNode("PLAYERNR", "-1"));
        }

        player.Object = index;
        if (this[index] is { } obj)
        {
            EvalKey(obj, new RegistryNode("PLAYERNR", slot.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        player.Registry.Set(ClientRegistry.Main, ClientRegistry.PlayerObject, index);
        player.Registry.Set(ClientRegistry.Main, ClientRegistry.GameObject, GameObjectIndex);
    }

    /// <summary>
    /// The player object nearest to an object by squared distance, the lowest slot on a tie; 0 when
    /// there is no such object or no player (CWO_SimpleMessage's $player, 10026850).
    /// </summary>
    public int NearestPlayer(int index)
    {
        if (this[index] is null)
        {
            return 0;
        }

        var from = WorldMatrix(index).Translation;
        var best = float.MaxValue;
        var nearest = 0;
        foreach (var player in _players)
        {
            if (player is null || this[player.Object] is null)
            {
                continue;
            }

            var distance = Vector3.DistanceSquared(WorldMatrix(player.Object).Translation, from);
            if (distance < best)
            {
                best = distance;
                nearest = player.Object;
            }
        }

        return nearest;
    }

    /// <summary>The world resource number of a sound by its name (<c>SND:name</c>), 0 for none.</summary>
    public int SoundNumber(string? name) => string.IsNullOrEmpty(name) ? 0 : Resources.GetOrAdd("SND:" + name);

    /// <summary>Starts a sound at a place (Sound_At, GW:100AF4E0); 0 plays nothing. It goes to every client.</summary>
    public void PlaySound(Vector3 position, int sound, int mode = 0, float volume = 1, Vector3 direction = default)
    {
        if (sound > 0)
        {
            var played = new SoundEvent(position, sound, mode, volume, direction);
            _sounds.Add(played);
            _unsentSounds.Add(played);
        }
    }

    /// <summary>A sound for every client with no place (Sound_Global): mode 1.</summary>
    public void PlaySound(int sound, float volume = 1) => PlaySound(Vector3.Zero, sound, 1, volume);

    // The sounds since the network last took them; each session in the game gets them.
    // ReviewV3 №186: наполняет переиспользуемый буфер вызывающего вместо новой копии.
    internal void TakeSounds(List<SoundEvent> destination)
    {
        destination.AddRange(_unsentSounds);
        _unsentSounds.Clear();
    }

    /// <summary>
    /// A message to an object's copies on the clients (the server's slot 200, a net message to the
    /// client object; docs/architecture.md, Р9): every client in the game gets it with the tick's
    /// update and its class reads it after the update's records and sounds; a client that has not
    /// got the object after that update does not get it. At most <see cref="NetMessage.MaxBytes"/>.
    /// </summary>
    public void SendNetMessage(int index, ReadOnlySpan<byte> data, int client = -1)
    {
        if (this[index] is { IsDestroyed: false } obj && data.Length <= NetMessage.MaxBytes)
        {
            var message = new NetMessage(index, obj.Generation, data.ToArray(), client);
            _netMessages.Add(message);
            _unsentNetMessages.Add(message);
        }
    }

    // The net messages since the network last took them.
    // ReviewV3 №186: см. TakeSounds.
    internal void TakeNetMessages(List<NetMessage> destination)
    {
        destination.AddRange(_unsentNetMessages);
        _unsentNetMessages.Clear();
    }

    /// <summary>
    /// A message to a client class about a point (the server's +804, GameWorld.dll 100B39B0;
    /// docs/architecture.md, Р9): it goes with the tick's update, and the client hands it to the class
    /// registered under <paramref name="className"/> after the update's object messages. The original
    /// sent it to every client in the game; here only a client whose interest sees the point gets it —
    /// a cube of ±8 round it, as the scene graph links an object there (the remake's choice, for
    /// bandwidth: the stage 5.7 preparation plan). At most <see cref="ClassMessage.MaxBytes"/>.
    /// </summary>
    public void SendClassMessage(string className, Vector3 point, ReadOnlySpan<byte> data)
    {
        if (data.Length <= ClassMessage.MaxBytes && className.Length > 0)
        {
            var message = new ClassMessage(Resources.Class(className), point, data.ToArray());
            _classMessages.Add(message);
            _unsentClassMessages.Add(message);
        }
    }

    // The class messages since the network last took them.
    // ReviewV3 №186: см. TakeSounds.
    internal void TakeClassMessages(List<ClassMessage> destination)
    {
        destination.AddRange(_unsentClassMessages);
        _unsentClassMessages.Clear();
    }

    /// <summary>
    /// A line for a client's console (−1 — every client): chat, the game's answers; it goes with the
    /// next message built for the client, in any step of its session, and to the server's log.
    /// </summary>
    public void SendConsole(int client, string text)
    {
        _console.Add((client, text));
        Log?.Invoke(client < 0 ? text : $"(to client {client}) {text}");
    }

    // The console lines since the network last took them.
    // ReviewV3 №186: см. TakeSounds.
    internal void TakeConsole(List<(int Client, string Text)> destination)
    {
        destination.AddRange(_console);
        _console.Clear();
    }

    /// <summary>A random number in [0, <paramref name="count"/>) from the world's generator (the engine's rand()).</summary>
    public int Random(int count)
    {
        if (count <= 1) { return 0; }
        RandomCalls++; return _random.Next(count);
    }

    /// <summary>A random fraction in [0, 1) from the world's generator (rand() / 32 767).</summary>
    public double RandomFraction() => RandomFraction("ServerWorld.RandomFraction", -1);

    /// <summary>Локальная диагностика ИИ: правило и владелец не влияют на обычный генератор.</summary>
    public Func<int, string, double, double>? DiagnosticRandomFraction { get; set; }

    public double RandomFraction(string rule, int owner)
    {
        RandomCalls++;
        var value = _random.NextDouble();
        if (DiagnosticRandomFraction is not { } source) { return value; }
        value = source(owner, rule, value);
        if (!double.IsFinite(value) || value is < 0 or > 1) { throw new InvalidDataException("Диагностическая случайность вне [0,1]"); }
        return value;
    }

    /// <summary>A random object with the name, or null (+772).</summary>
    public ServerObject? FindRandom(string name)
    {
        var all = FindAll(name);
        return all.Count switch
        {
            0 => null,
            1 => all[0],
            _ => all[Random(all.Count)],
        };
    }

    /// <summary>Случайный объект класса (GW100AAB70, серверный слот +384).</summary>
    public ServerObject? FindRandomByClass(string className)
    {
        var all = Objects.Where(obj => !obj.IsDestroyed && obj.ClassName.Equals(className, StringComparison.OrdinalIgnoreCase)).ToArray();
        return all.Length == 0 ? null : all[Random(all.Length)];
    }

    /// <summary>
    /// Hangs <paramref name="child"/> on <paramref name="parent"/> keeping its place in the world
    /// (Object_AddChild, GameWorld.dll 100AA210): its local matrix becomes world · parent⁻¹, or only
    /// the parent's translation is taken off for ParentTranslationOnly, and both lose NOUPDATE. 0
    /// unhooks it (keeping its place, where the engine keeps the old local matrix). A parent inside
    /// the child's own subtree is refused.
    /// </summary>
    public void SetParent(int child, int parent)
    {
        if (this[child] is not { } obj || child == parent)
        {
            return;
        }

        var world = WorldMatrix(child);
        if (parent != 0)
        {
            for (var up = parent; up != 0; up = this[up]?.Core.Parent ?? 0)
            {
                if (up == child)
                {
                    Log?.Invoke($"(SetParent) {obj} would become its own ancestor.");
                    return;
                }
            }
        }

        Unlink(obj);
        if (parent == 0 || this[parent] is not { } owner)
        {
            obj.Core.SetLocalMatrix(world);
            Physics.Relink(child);
            return;
        }

        obj.Core.Parent = (ushort)parent;
        obj.NextSibling = owner.FirstChild;
        obj.PreviousSibling = 0;
        if (this[owner.FirstChild] is { } next)
        {
            next.PreviousSibling = child;
        }

        owner.FirstChild = child;
        var parentWorld = WorldMatrix(parent);
        if ((obj.Core.Flags & ObjectFlags.ParentTranslationOnly) != 0)
        {
            world.Translation -= parentWorld.Translation;
            obj.Core.SetLocalMatrix(world);
        }
        else
        {
            obj.Core.SetLocalMatrix(Matrix4x4.Invert(parentWorld, out var inverse) ? world * inverse : world);
        }

        Physics.Relink(child);

        // A family goes to clients whole: both lose NOUPDATE (a trigger_destroy carrying a dynamic).
        obj.Core.Flags &= ~ObjectFlags.NoUpdate;
        owner.Core.Flags &= ~ObjectFlags.NoUpdate;
    }

    /// <summary>
    /// The object's matrix in the world as the last relink left it: local · parent's world, or local
    /// plus the parent's translation.
    /// </summary>
    public Matrix4x4 WorldMatrix(int index) => Physics.WorldMatrix(index);

    /// <summary>
    /// Queues a message for the end of the physics step (+792): the intersection notifications
    /// travel so. A full queue drops the message.
    /// </summary>
    public void Post(int target, in ObjectMessage message)
    {
        if (_posted.Count < PostedLimit)
        {
            _posted.Enqueue((target, message));
        }
    }

    /// <summary>Delivers the deferred queue until it is empty, messages queued meanwhile included (+796).</summary>
    public void DeliverPosted()
    {
        while (_posted.TryDequeue(out var posted))
        {
            Send(posted.Target, posted.Message);
        }
    }

    /// <summary>Delivers a message now and returns the answer (+776); 0 when there is no such object.</summary>
    private readonly HashSet<int> _cameraQueries = [];

    /// <summary>Наблюдение доставки для диагностического журнала полного такта.</summary>
    public Action<int, ObjectMessage>? DiagnosticMessage { get; set; }
    public int DiagnosticRefreshingObject { get; private set; } = -1;
    public int DiagnosticMessageObject { get; private set; } = -1;
    public Action<ServerObject>? DiagnosticBeforeRefresh { get; set; }
    /// <summary>Граница завершённого решения ИИ перед общей RPG/физикой персонажа.</summary>
    public Action<int>? DiagnosticAiCompleted { get; set; }
    /// <summary>Диагностика ближнего боя (xdfdump melee-check --trace, F9 в Desktop): отрезки
    /// заметания и солиды жертвы; null в обычной игре.</summary>
    public Action<string>? DiagnosticMeleeTrace { get; set; }

    public int Send(int target, in ObjectMessage message)
    {
        DiagnosticMessage?.Invoke(target, message);
        if (message.Code != ObjectMessages.GetWorldMatrix) { return Receive(this[target], message); }
        // Цикл JUMP или перенаправления камеры не должен переполнить стек.
        if (!_cameraQueries.Add(target)) { return 0; }
        try { return Receive(this[target], message); }
        finally { _cameraQueries.Remove(target); }
    }

    private int Receive(ServerObject? obj, in ObjectMessage message)
    {
        var previous = DiagnosticMessageObject;
        DiagnosticMessageObject = obj?.Index ?? -1;
        try { return obj?.OnMessage(message) ?? 0; }
        finally { DiagnosticMessageObject = previous; }
    }

    /// <summary>Delivers a message to every object with the name (+784).</summary>
    public void Send(string name, in ObjectMessage message)
    {
        foreach (var obj in FindAll(name).ToList())
        {
            DiagnosticMessage?.Invoke(obj.Index, message);
            Receive(obj, message);
        }
    }

    internal void SetName(ServerObject obj, string value)
    {
        var name = Name(value);
        if (name.Length > MaxNameLength)
        {
            Log?.Invoke($"(Object_SetName) Too long object name '{name}'.");
        }

        RemoveName(obj);
        if (name.Length == 0)
        {
            return;
        }

        obj.Name = name;
        if (!_names.TryGetValue(name, out var list))
        {
            list = [];
            _names[name] = list;
        }

        list.Add(obj);
    }

    // Index, place and every step of creation (Object_Init, GameWorld.dll 100B5FF0); a class may
    // destroy the object in any step, then creation stops.
    private int Instantiate(string className, RegistryNode keys, Matrix4x4 placement, Matrix4x4? transform, int owner, ReadOnlySpan<int> parameters, ObjectSpawnData? data, string? templateName = null)
    {
        var index = AllocateIndex();
        if (index < 0)
        {
            Log?.Invoke($"(Object_Init) No free object slot for '{className}'.");
            return -1;
        }

        var obj = _classes.Create(className);
        _generations[index] = (ushort)(_generations[index] == ushort.MaxValue ? 1 : _generations[index] + 1);
        obj.World = this;
        obj.Index = index;
        obj.Generation = _generations[index];
        obj.ClassName = className;
        obj.TemplateName = templateName ?? className;
        obj.ClassNumber = Resources.Class(className);
        obj.Guid = _nextGuid++;
        obj.OwnerReference = Reference(owner);
        obj.Core.SetLocalMatrix(placement);
        _objects[index] = obj;
        _guids[obj.Guid] = obj;
        Count++;
        Physics.Add(index);

        obj.OnCreate();
        foreach (var key in keys.Children)
        {
            if (!Alive(obj))
            {
                return -1;
            }

            var name = key.Key.ToUpperInvariant();
            if (name != "CLASSNAME")
            {
                obj.OnEvalKey(name, key);
            }
        }

        if (Alive(obj))
        {
            obj.OnInitInstance(parameters, data);
        }

        if (Alive(obj))
        {
            obj.OnFinishEvalKeys();
        }

        if (Alive(obj) && transform is { } outer)
        {
            obj.OnTransform(outer);
        }

        return Alive(obj) ? index : -1;
    }

    private bool Alive(ServerObject obj) => _objects[obj.Index] == obj && !obj.IsDestroyed;

    // The players' commands, asynchronous (GameWorld.dll 100BAE50): while a player's queue holds
    // records past the end of the next frame, the frame is cut and the object refreshed with it;
    // then the object skips the objects' pass. Records for less than a frame refresh nothing — the
    // character waits for them, as in the original. A tick that finds two frames or more keeps one
    // back for the next (Player.FramesToTake, archive #21), so a bad line's bunches of records move
    // the object a frame a tick. With no records at all the object is refreshed
    // with the others, without physics (CPlayer+288 = 0). A refresh may change the slots (a game
    // object that gives a player its character at once), so they are walked by number, and a slot
    // whose object changed stops taking frames for the old one.
    private void RefreshPlayers()
    {
        for (var slot = 0; slot < _players.Count; slot++)
        {
            if (_players[slot] is not { } player)
            {
                continue;
            }

            player.Tick();
            player.Moves = false;
            if (this[player.Object] is not { } obj || obj.IsDestroyed || player.Queue.Count == 0)
            {
                continue;
            }

            player.Moves = true;
            var frames = 0;
            var take = player.FramesToTake(player.Queue.FramesReady(_frame, Player.MaxFramesPerTick));
            for (var n = 0; n < take && player.Queue.Milliseconds + player.Queue.Remainder > ControlQueue.FrameMs && Alive(obj) && player.Object == obj.Index; n++)
            {
                frames++;
                player.Queue.TakeFrame(_frame);
                if (_frame.Count > 0)
                {
                    player.LastControl = _frame.LastNumber;
                }

                player.Frame = _frame;
                DiagnosticRefreshingObject = obj.Index;
                try
                {
                    DiagnosticBeforeRefresh?.Invoke(obj);
                    obj.OnRefresh();
                }
                finally
                {
                    DiagnosticRefreshingObject = -1;
                    player.Frame = null;
                }
            }

            player.Moves = false;
            player.CountFrames(frames);
            if (frames > 0 || obj.UsesClientControlFrames) { obj.NextRefreshTick = Tick + 1; }
        }
    }

    // The lowest free index (CIDHeap, MCCDyn.dll 10033E20); 0 is never given.
    private int AllocateIndex()
    {
        for (var i = _freeHint; i < _objects.Length; i++)
        {
            if (_objects[i] is null)
            {
                _freeHint = i + 1;
                return i;
            }
        }

        return -1;
    }

    private void Free(int index)
    {
        if (_objects[index] is null)
        {
            return;
        }

        _objects[index] = null;
        _freeHint = Math.Min(_freeHint, index);
        Count--;
        foreach (var player in _players)
        {
            if (player is null)
            {
                continue;
            }

            player.Forget(index);
            if (player.Object == index)
            {
                // A slot never keeps an index another object may take: no frames, no PLAYEROBJ for it.
                player.Object = 0;
                player.Registry.Set(ClientRegistry.Main, ClientRegistry.PlayerObject, 0);
            }
        }
    }

    // The game object of the closed world into the new table at index 1 (World_Change flag 2): its
    // state stays, its place in the world starts over.
    private void Reinsert(ServerObject game)
    {
        var index = AllocateIndex();
        if (index != GameObjectIndex)
        {
            throw new InvalidOperationException($"The game object would get index {index}.");
        }

        _generations[index] = (ushort)(_generations[index] == ushort.MaxValue ? 1 : _generations[index] + 1);
        game.Index = index;
        game.Generation = _generations[index];
        game.ClassNumber = Resources.Class(game.ClassName);
        game.Guid = _nextGuid++;
        game.FirstChild = 0;
        game.PreviousSibling = 0;
        game.NextSibling = 0;
        game.Core.Parent = 0;
        _objects[index] = game;
        _guids[game.Guid] = game;
        Count++;
        Physics.Add(index);
        SetName(game, GameObjectName);
    }

    private void FreeDestroyed()
    {
        _freeing = true;
        foreach (var index in _destroyed)
        {
            Free(index);
        }

        _destroyed.Clear();
        _freeing = false;
    }

    private void Unlink(ServerObject obj)
    {
        if (this[obj.Core.Parent] is { } parent)
        {
            if (parent.FirstChild == obj.Index)
            {
                parent.FirstChild = obj.NextSibling;
            }

            if (this[obj.PreviousSibling] is { } previous)
            {
                previous.NextSibling = obj.NextSibling;
            }

            if (this[obj.NextSibling] is { } next)
            {
                next.PreviousSibling = obj.PreviousSibling;
            }

            // Keep the place in the world the parent gave it.
            obj.Core.SetLocalMatrix(WorldMatrix(obj.Index));
        }

        obj.Core.Parent = 0;
        obj.PreviousSibling = 0;
        obj.NextSibling = 0;
    }

    // The objects as the physics sees them (CWorld_PhysState's view of the server: slots 23–27 and
    // the class statics 14 and 15).
    private sealed class PhysicsObjects(ServerWorld world) : IPhysicsObjects
    {
        public bool Exists(int index) => world[index] is { IsDestroyed: false };

        public ref ObjectCore Core(int index) => ref world[index]!.Core;

        public int FirstChild(int index) => world[index]?.FirstChild ?? 0;

        public bool WantsImpactData(int index) => world[index]?.WantsImpactData ?? false;

        public int NextSibling(int index) => world[index]?.NextSibling ?? 0;

        public CollisionFlags IntersectNotify(int index) => world[index]?.IntersectNotify ?? CollisionFlags.None;

        public BspModel? GetBspModel(int resource) =>
            resource > 0 && resource < world.Resources.Count && world.Resources.ClassOf(resource) == ResourceClass.Bsp
                ? world.Files.GetBsp(world.Resources.NameOf(resource))
                : null;

        public Vector3 OnPhysicsAcceleration(int index, float step) => world[index]?.OnPhysicsAcceleration(step) ?? Vector3.Zero;

        public int OnPhysicsEvent(int index, PhysicsEvent code, int other, float time, float step, Vector3 value, in CollisionInfo info) =>
            world[index]?.OnPhysicsEvent(code, other, time, step, value, info) ?? 0;

        public bool OnIntersectLine(int index, Vector3 from, Vector3 to, MediumFlags mask, bool wantInfo, ref CollisionInfo info) =>
            world[index] is { } obj && obj.OnIntersectLine(from, to, mask, wantInfo, ref info);

        public int Send(int target, in ObjectMessage message) => world.Send(target, message);

        public void Post(int target, in ObjectMessage message) => world.Post(target, message);

        public void DeliverPosted() => world.DeliverPosted();
    }

    private void RemoveName(ServerObject obj)
    {
        if (obj.Name is { } name && _names.TryGetValue(name, out var list))
        {
            list.Remove(obj);
            if (list.Count == 0)
            {
                _names.Remove(name);
            }
        }

        obj.Name = null;
    }

    // Closing a world empties the table without OnDestroy (GameWorld.dll 100BDBC5).
    private void Close()
    {
        Navigation = null;
        Array.Clear(_objects);
        Physics.Clear();
        _posted.Clear();
        _sounds.Clear();
        _unsentSounds.Clear();
        _netMessages.Clear(); // the objects they are for are gone; the console lines are for players, who stay
        _unsentNetMessages.Clear();
        _classMessages.Clear();
        _unsentClassMessages.Clear();
        _names.Clear();
        _guids.Clear();
        _destroyed.Clear();
        foreach (var player in _players)
        {
            player?.Reset();
        }

        _nextGuid = 1;
        _freeHint = 1;
        Count = 0;
        RequestedWorld = null;
        RequestedObjects = null;
    }
}
