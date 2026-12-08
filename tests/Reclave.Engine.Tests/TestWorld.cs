using System.Net;
using System.Numerics;
using System.Runtime.InteropServices;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Transport;
using Reclave.Transport.LiteNetLib;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>Moves, turns and swaps its model every tick until its STOPTICK (0 — never stops).</summary>
internal sealed class MoverObject : ServerObject
{
    private int _stopTick;

    public List<int> Refreshes { get; } = [];

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (key == "STOPTICK")
        {
            _stopTick = KeyFlags.Number(node.Value);
            return true;
        }

        return base.OnEvalKey(key, node);
    }

    protected override void OnRefresh()
    {
        Refreshes.Add(World.Tick);
        if (_stopTick > 0 && World.Tick >= _stopTick)
        {
            return;
        }

        var matrix = Matrix4x4.CreateRotationZ(World.Tick * 0.1f);
        matrix.Translation = Core.Position + new Vector3(2, 0, (Index % 3) - 1);
        World.Physics.Place(Index, matrix);
        if (World.Tick % 7 == 0)
        {
            Core.Model0 = (ushort)World.Resources.Model(World.Tick % 14 == 0 ? @"test\a" : @"test\b");
        }
    }
}

/// <summary>A class with a state of its own that changes every tick.</summary>
internal sealed class CounterObject : ServerObject<CounterState>
{
    protected override void OnRefresh()
    {
        State.Counter++;
        State.Phase = World.Tick * 0.25f;
        State.Mode = (TestMode)(World.Tick / 10 % 3);
        State.Flag = (World.Tick & 4) != 0;
        State.Offset = new Vector3(Index, World.Tick % 5, 0);
    }
}

/// <summary>Creates a Debris every third tick while it runs.</summary>
internal sealed class SpawnerObject : ServerObject
{
    private int _stopTick;

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (key == "STOPTICK")
        {
            _stopTick = KeyFlags.Number(node.Value);
            return true;
        }

        return base.OnEvalKey(key, node);
    }

    protected override void OnRefresh()
    {
        if (World.Tick % 3 == 0 && (_stopTick == 0 || World.Tick < _stopTick))
        {
            World.Create("Debris", Matrix4x4.CreateTranslation(Core.Position + new Vector3(World.Tick % 50, 0, 0)), Index);
        }
    }
}

/// <summary>Rises for a dozen ticks and destroys itself during the tick.</summary>
internal sealed class DebrisObject : ServerObject<CounterState>
{
    protected override void OnRefresh()
    {
        World.Physics.PlaceAt(Index, Core.Position + (Vector3.UnitZ * 3));
        State.Counter++;
        if (World.Tick - Core.AnimationTick > 11)
        {
            World.Destroy(Index);
        }
    }
}

internal sealed class CounterClient : ClientClass<CounterState>
{
    /// <summary>The net messages its copies got, with the counter each copy had by then.</summary>
    public List<(int Index, byte[] Data, int Counter)> NetMessages { get; } = [];

    public override void OnNetMessage(ClientObject obj, ClientWorld world, ReadOnlySpan<byte> data) =>
        NetMessages.Add((obj.Index, data.ToArray(), StateOf(obj).Counter));
}

/// <summary>A client class with no objects: keeps the class messages its world got, with the update they came with.</summary>
internal sealed class ClassProbeClient : ClientClass
{
    public const string Name = "ClassProbe";

    /// <summary>The messages a client world's class got so far.</summary>
    public static List<(Vector3 Point, byte[] Data, int Tick)> Of(ClientWorld world) =>
        world.Service(static _ => new List<(Vector3 Point, byte[] Data, int Tick)>());

    public override void OnClassMessage(ClientWorld world, Vector3 point, ReadOnlySpan<byte> data) =>
        Of(world).Add((point, data.ToArray(), world.ServerTick));
}

/// <summary>Keeps the move each refresh of a mover's copy sees: its world matrix against the previous one.</summary>
internal sealed class MoverClient : ClientClass
{
    public List<Vector3> Moves { get; } = [];

    public override void OnRefresh(ClientObject obj, ClientWorld world) =>
        Moves.Add(obj.WorldMatrix.Translation - obj.PreviousWorldMatrix.Translation);
}

/// <summary>Keeps what the physics and the scripts tell it; falls by <see cref="Gravity"/>.</summary>
internal sealed class ProbeObject : ServerObject
{
    /// <summary>The messages it got, precache requests aside.</summary>
    public List<ObjectMessage> Messages { get; } = [];

    /// <summary>The precache requests (0x32) it got.</summary>
    public List<ObjectMessage> Precaches { get; } = [];

    public List<(PhysicsEvent Code, int Other)> Events { get; } = [];

    /// <summary>The trace mode each segment against it came with.</summary>
    public List<byte> TraceModes { get; } = [];

    public Vector3 Gravity { get; set; }

    /// <summary>Hook for tests: runs in event 0 before answering with <see cref="Gravity"/>.</summary>
    public Action? AccelerationHook { get; set; }

    public int ImpactAnswer { get; set; }

    protected override int OnMessage(in ObjectMessage message)
    {
        (message.Code == ObjectMessages.Precache ? Precaches : Messages).Add(message);
        return message.Code switch
        {
            PhysicsMessages.Impact => ImpactAnswer,
            GameMessages.DamageFilter => message.Param0,
            _ => base.OnMessage(message),
        };
    }

    protected override Vector3 OnPhysicsAcceleration(float step)
    {
        AccelerationHook?.Invoke();
        return Gravity;
    }

    protected override int OnPhysicsEvent(PhysicsEvent code, int other, float time, float step, Vector3 value, in CollisionInfo info)
    {
        Events.Add((code, other));
        return 0;
    }

    protected override bool OnIntersectLine(Vector3 from, Vector3 to, MediumFlags mask, bool wantInfo, ref CollisionInfo info)
    {
        TraceModes.Add(info.TraceMode);
        return base.OnIntersectLine(from, to, mask, wantInfo, ref info);
    }
}

/// <summary>A player's object whose eye (0x20) looks from elsewhere — EYE — as a cutscene's camera would.</summary>
internal sealed class WatcherObject : ServerObject
{
    private Vector3 _eye;

    protected override bool OnEvalKey(string key, RegistryNode node)
    {
        if (key == "EYE")
        {
            _eye = ObjectPlacement.ParseVector(node.Value);
            return true;
        }

        return base.OnEvalKey(key, node);
    }

    protected override int OnMessage(in ObjectMessage message)
    {
        if (message.Code == ObjectMessages.GetWorldMatrix && message.Data is System.Runtime.CompilerServices.StrongBox<Matrix4x4> box)
        {
            box.Value = Matrix4x4.CreateTranslation(_eye);
            return 1;
        }

        return base.OnMessage(message);
    }
}

/// <summary>A player's object that keeps the frames of control records it is refreshed with.</summary>
internal sealed class ControlProbeObject : ServerObject
{
    /// <summary>Each refresh: the tick, whether the player moves, the records of its frame.</summary>
    public List<(int Tick, bool Moves, ControlRecord[] Records)> Frames { get; } = [];

    protected override void OnRefresh()
    {
        var player = World.PlayerOfObject(Index);
        Frames.Add((World.Tick, player?.Moves ?? false, player?.Frame?.Records.ToArray() ?? []));
    }
}

internal static class TestWorld
{
    public static ServerClassRegistry ServerClasses()
    {
        var registry = new ServerClassRegistry();
        GameServerClasses.Register(registry);
        registry.Register("Mover", static () => new MoverObject());
        registry.Register("Counter", static () => new CounterObject());
        registry.Register("Spawner", static () => new SpawnerObject());
        registry.Register("Debris", static () => new DebrisObject());
        registry.Register("Probe", static () => new ProbeObject());
        registry.Register("ControlProbe", static () => new ControlProbeObject());
        registry.MarkPlayable("ControlProbe");
        registry.Register("Watcher", static () => new WatcherObject());
        registry.MarkPlayable("Watcher");
        registry.Register(DebugProbe.ClassId, static () => new DebugProbe());
        return registry;
    }

    public static ClientClassRegistry ClientClasses()
    {
        var registry = new ClientClassRegistry();
        GameClientClasses.Register(registry);
        registry.Register("Counter", new CounterClient());
        registry.Register("Debris", new CounterClient());
        registry.Register("Mover", new MoverClient());
        registry.Register(ClassProbeClient.Name, new ClassProbeClient());
        registry.Register(SparkSpawnerClient.Name, new SparkSpawnerClient());
        registry.Register(SparkClient.Name, new SparkClient());
        return registry;
    }

    public static ResourceManager Files(TemplateLibrary? rpgTemplates = null) =>
        new(Path.Combine(Path.GetTempPath(), "reclave-no-install"), Templates(), rpgTemplates);

    public static TemplateLibrary Templates()
    {
        var sky = Node("SKY_INDOOR", ("classname", "worldsky"), ("fog_disable", ""), ("sky_indoor", ""));
        var lamp = Node("TEMPLATE_LAMP", ("classname", "model"), ("model", @"lamps\lamp01"));
        lamp.Add(Node("$LIGHT", ("CLASSNAME", "LIGHT"), ("ORIGIN", "0,0,32")));
        lamp.Add(Node("$MOVER", ("CLASSNAME", "Mover"), ("ORIGIN", "0,0,64"), ("STOPTICK", "30")));
        var player = Node("PLAYER_TEST", ("classname", "ControlProbe"));
        var watcher = Node("PLAYER_WATCHER", ("classname", "Watcher"), ("EYE", "-200,0,50"));

        // Named as a player's character, made of a lamp.
        var fake = Node("PLAYER_LAMP", ("classname", "TEMPLATE_LAMP"));
        return TemplateLibrary.FromNodes([sky, lamp, player, fake, watcher]);
    }

    /// <summary>A level of every kind of object stage 1 knows, and the test classes.</summary>
    public static List<RegistryNode> Level(int stopTick = 0) =>
    [
        Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0")),
        Node("SKY_INDOOR", ("CLASSNAME", "SKY_INDOOR"), ("ORIGIN", "0,-416,1120"), ("FOG_DEPTHNEAR", "0"), ("FOG_DEPTHFAR", "3000"),
            ("FOG_DEPTHCOLOR", "0xff7293bd"), ("FOG_DEPTHDENSITY", "1.5"), ("SKY_NAME", "Sky_SunnyDay")),
        Node("LIGHT", ("CLASSNAME", "LIGHT"), ("ORIGIN", "1,1,1")),
        Node("model", ("CLASSNAME", "model"), ("MODEL", @"flora\bush01_01"), ("ORIGIN", "10,20,30"), ("ANGLES", "0,0,90")),
        Node("LIGHT", ("CLASSNAME", "LIGHT"), ("ORIGIN", "2,2,2")),
        Node("LIGHT", ("CLASSNAME", "LIGHT"), ("ORIGIN", "3,3,3"), ("LIGHT_FLARE", "100")),
        Node("TEMPLATE_LAMP", ("CLASSNAME", "TEMPLATE_LAMP"), ("ORIGIN", "100,0,0"), ("ANGLES", "0,0,45")),
        Node("Mover", ("CLASSNAME", "Mover"), ("TARGETNAME", "carrier"), ("ORIGIN", "0,0,0"), ("STOPTICK", stopTick.ToString())),
        Node("Mover", ("CLASSNAME", "Mover"), ("PARENT", "CARRIER"), ("ORIGIN", "5,0,0"), ("STOPTICK", stopTick.ToString())),
        Node("Mover", ("CLASSNAME", "Mover"), ("ORIGIN", "-50,0,0"), ("CLIENTFLAGS", "noupdate"), ("STOPTICK", stopTick.ToString())),
        Node("Counter", ("CLASSNAME", "Counter")),
        Node("Counter", ("CLASSNAME", "Counter"), ("ORIGIN", "7,7,7")),
        Node("Spawner", ("CLASSNAME", "Spawner"), ("ORIGIN", "0,100,0"), ("STOPTICK", stopTick.ToString())),
        Node("func_door", ("CLASSNAME", "func_door"), ("BSPMODELINDEX", "4")),
        Node("static", ("CLASSNAME", "static"), ("BSPMODELINDEX", "2"), ("ORIGIN", "0,0,-8"), ("SERVERFLAGS", "S1")),
        Node("engine_path", ("CLASSNAME", "engine_path"), ("BSPMODELINDEX", "3"), ("ORIGIN", "0,0,8"), ("SERVERFLAGS", "")),
    ];

    public static RegistryNode Node(string key, params (string Key, string Value)[] children)
    {
        var node = new RegistryNode(key, "");
        foreach (var (childKey, value) in children)
        {
            node.Add(new RegistryNode(childKey, value));
        }

        return node;
    }

    /// <summary>
    /// The client's copies equal the server's objects: the same slots, generations, classes, cores,
    /// states, world matrices and resources, and the server's tick.
    /// </summary>
    public static void AssertSame(ServerWorld server, ClientWorld client, Player? player = null)
    {
        Assert.Equal(server.Tick, client.ServerTick);
        Assert.Equal(server.Resources.Count, client.Resources.Count);
        for (var number = 1; number < server.Resources.Count; number++)
        {
            Assert.Equal(server.Resources.NameOf(number), client.Resources.NameOf(number));
        }

        for (var index = 1; index < WorldLimits.Objects; index++)
        {
            var obj = server[index];
            var copy = client[index];
            if (obj is null || obj.IsDestroyed || (obj.Core.Flags & ObjectFlags.NoUpdate) != 0)
            {
                Assert.Null(copy);
                continue;
            }

            Assert.NotNull(copy);
            Assert.Equal(obj.Generation, copy.Generation);
            Assert.Equal(obj.ClassNumber, copy.ClassNumber);
            Assert.Equal(obj.Core.ForClient(player?.FlagsOf(index) ?? ObjectFlags.None), copy.Core);
            if (obj is ServerObject<CounterState> counter)
            {
                Assert.Equal(counter.State, MemoryMarshal.Read<CounterState>(copy.State));
            }

            // The attach family is where its matrix function puts it: the functions must agree.
            if (obj is AttachObject attach && copy.Class is AttachClient attachClient)
            {
                var serverWorld = AttachMotion.WithoutCaches(server.AttachWorld());
                var clientWorld = AttachMotion.WithoutCaches(client.AttachWorld());
                var view = attachClient.View(copy);
                var expectedPath = AttachMotion.MatrixAt(serverWorld, attach.View, AttachMotion.Time(serverWorld, attach.View, server.Tick), server.Tick, 0);
                var actualPath = AttachMotion.MatrixAt(clientWorld, view, AttachMotion.Time(clientWorld, view, client.ServerTick), client.ServerTick, 0);
                for (var i = 0; i < 16; i++)
                {
                    Assert.Equal(expectedPath[i / 4, i % 4], actualPath[i / 4, i % 4], 3);
                }

                continue;
            }

            if (UnderFamily(server, index))
            {
                continue;
            }

            var expected = server.WorldMatrix(index);
            for (var i = 0; i < 16; i++)
            {
                Assert.Equal(expected[i / 4, i % 4], copy.WorldMatrix[i / 4, i % 4], 3);
            }
        }
    }

    private static bool UnderFamily(ServerWorld server, int index)
    {
        for (var parent = server[index]?.Core.Parent ?? 0; parent != 0; parent = server[parent]?.Core.Parent ?? 0)
        {
            if (server[parent] is AttachObject)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// A server and its clients over the in-memory queue, run frame by frame as the host does (Р11);
/// with <c>udp</c> the clients connect over UDP on the loopback address instead, LiteNetLib's thread
/// delivering in its own time.
/// </summary>
internal sealed class Harness : IDisposable
{
    private readonly LoopbackListener _listener;
    private readonly LiteNetLibListener? _udp;
    private readonly List<LiteNetLibConnector> _connectors = [];
    private readonly LocalClock _clock = new();

    private readonly ResourceManager _files;

    public Harness(int clients, ServerNetworkOptions? options = null, List<RegistryNode>? level = null, LoopbackLimits? limits = null, ResourceManager? files = null, string world = "Synthetic", bool udp = false, bool trusted = true, ServerOptions? serverOptions = null)
    {
        _files = files ?? TestWorld.Files();
        // serverOptions: a game object of another class with its keys (the network modes); seed 1 as always.
        World = new ServerWorld(TestWorld.ServerClasses(), _files, (serverOptions ?? new ServerOptions()) with { Seed = 1 });
        World.ChangeWorld(world, level ?? TestWorld.Level());
        Network = new ServerNetwork(World, options);
        _listener = new LoopbackListener(limits ?? LoopbackLimits.Default);

        // The host's own queue is trusted, as the host makes it; UDP never is.
        Network.AddListener(_listener, trusted);
        if (udp)
        {
            _udp = new LiteNetLibListener(0, IPAddress.Loopback) { Answer = Network.Answer };
            Network.AddListener(_udp);
        }

        for (var i = 0; i < clients; i++)
        {
            Connect($"player{i}");
        }
    }

    public ServerWorld World { get; }

    public ServerNetwork Network { get; }

    public List<ServerSession> Clients { get; } = [];

    /// <summary>Whether the clients connect over UDP.</summary>
    public bool Udp => _udp is not null;

    /// <summary>The UDP port the server listens on.</summary>
    public int UdpPort => _udp?.Port ?? 0;

    public ServerSession Connect(string name, ClientSessionOptions? options = null, Func<IConnection, IConnection>? link = null, ResourceManager? files = null, bool local = false)
    {
        IConnection connection;
        var udp = local ? null : _udp;
        if (udp is not null)
        {
            // A socket of its own, as a client process has.
            var connector = new LiteNetLibConnector(new IPEndPoint(IPAddress.Loopback, udp.Port));
            _connectors.Add(connector);
            connection = connector.Connection;
        }
        else
        {
            connection = _listener.Connect();
        }

        var session = new ServerSession(link?.Invoke(connection) ?? connection, new ClientWorld(TestWorld.ClientClasses(), files ?? _files), options ?? new ClientSessionOptions
        {
            Variables = [new KeyValuePair<string, string>("NAME", name)],
            Build = "tests",
        });
        session.Start();
        Clients.Add(session);
        if (udp is not null)
        {
            // Every connector has a socket and a LiteNetLib thread of its own, so a later client's
            // request could reach the server first and take the smaller client number; the tests
            // address clients by the order they connected (the host is the smallest number), so the
            // next one waits until the server has answered this one.
            AwaitAnswer(connection);
        }

        return session;
    }

    // Frames without ticks, a millisecond apart, until the server takes or refuses the connection;
    // thirty seconds at most. Frames, not the server's reads alone: the server's events come in its
    // frame, and the clients taken before keep saying Hello in time.
    private void AwaitAnswer(IConnection connection)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (connection.State == LinkState.Connecting)
        {
            Assert.True(watch.Elapsed.TotalSeconds < 30, "The server did not answer the UDP connection.");
            Thread.Sleep(1);
            Frame(0);
        }
    }

    /// <summary>
    /// One host frame: the server reads, ticks — an update after each — sends; the clients apply at
    /// once, or as <paramref name="clock"/> lets them.
    /// </summary>
    public void Frame(int ticks = 1, IClientClock? clock = null)
    {
        Network.ReceiveAll();
        for (var i = 0; i < ticks; i++)
        {
            World.Simulate();
            Network.SendUpdates();
        }

        Network.SendUpdates();
        foreach (var client in Clients)
        {
            client.ReceiveAll(clock ?? _clock);
        }
    }

    /// <summary>
    /// Frames without ticks until every client still connected is in the game of the server's
    /// current world; over UDP a millisecond apart, for thirty seconds at most.
    /// </summary>
    public void Load(int frames = 20)
    {
        // A client still in the game of the world before has not heard of the change yet: over UDP
        // that takes LiteNetLib's thread a while, and a command it sent meanwhile would cross it.
        var open = Clients.Where(client => client.State != Protocol.SessionState.Closed).ToList();
        bool Entered(ServerSession client) => client.State == Protocol.SessionState.InGame && client.World.WorldNumber == World.WorldNumber;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; (Udp ? watch.Elapsed.TotalSeconds < 30 : i < frames) && !open.All(Entered); i++)
        {
            Frame(0);
            if (Udp)
            {
                Thread.Sleep(1);
            }
        }

        Assert.All(open, client => Assert.Equal(Protocol.SessionState.InGame, client.State));
        Assert.All(open, client => Assert.Equal(World.WorldNumber, client.World.WorldNumber));
    }

    /// <summary>Frames without ticks, a millisecond apart, until <paramref name="done"/> or thirty seconds pass.</summary>
    public bool WaitFor(Func<bool> done)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            if (watch.Elapsed.TotalSeconds > 30)
            {
                return false;
            }

            Frame(0);
            Thread.Sleep(1);
        }

        return true;
    }

    public void Dispose()
    {
        foreach (var client in Clients)
        {
            client.Dispose();
        }

        foreach (var connector in _connectors)
        {
            connector.Dispose();
        }

        Network.Dispose();
    }
}
