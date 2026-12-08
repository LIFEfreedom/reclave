using System.Diagnostics;
using System.Net;
using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Transport;
using Reclave.Transport.LiteNetLib;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// Two clients of a server in a large room (archive #21): one walks its character forward, the
/// other stands and watches it. The host and each client run frames of their own — their own rate,
/// a phase from the seed and a frame time a little off now and then, as separate processes' are —;
/// the server ticks in the host's frames when 0.05 s is due, as the desktop host does. Each client
/// talks to the server over a <see cref="LinkConditioner"/> of its own on the run's own time, so the
/// numbers repeat, or over real UDP through a <see cref="LossyUdpRelay"/> in real time
/// (<see cref="OverUdp"/>); either way by a <see cref="NetworkClock"/>, as the processes of
/// <c>xdfdump net-measure</c> do.
/// </summary>
internal sealed class RemoteWalk : IDisposable
{
    private readonly Harness _harness;
    private readonly Party[] _parties;
    private readonly Pace _host;
    private readonly Stopwatch? _real;
    private readonly LossyUdpRelay? _relay;
    private readonly List<LiteNetLibConnector> _connectors = [];
    private readonly Func<IPEndPoint, LiteNetLibConnector>? _connect;
    private double _now = 1;
    private double _tickDue = double.NaN;

    private RemoteWalk(LinkProfile? walkerLink, LinkProfile? watcherLink, RelayProfile? relay, Func<IPEndPoint, LiteNetLibConnector>? connect, double walkerFps, double watcherFps, double hostFps, int seed)
    {
        _connect = connect;
        var template = TestWorld.Node("PLAYER_HERO", ("classname", "Character"), ("PHYS_WIDTH", "13"));
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "reclave-no-install"), TemplateLibrary.FromNodes([template]));
        files.AddWorld("Room.xw", TestBsp.Level(6000, 200, []));
        List<RegistryNode> level =
        [
            TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0")),
            TestWorld.Node("start", ("CLASSNAME", "INFO_PLAYER_START"), ("ORIGIN", "-5000,0,0")),
        ];
        _harness = new Harness(0, null, level: level, files: files, world: "Room");
        if (relay is not null)
        {
            var listener = new LiteNetLibListener(0, IPAddress.Loopback, new LiteNetLibOptions { MaxIncomingMessage = ClientRules.MaxMessage });
            _harness.Network.AddListener(listener);
            _relay = new LossyUdpRelay(new IPEndPoint(IPAddress.Loopback, listener.Port), relay, seed);
            _real = Stopwatch.StartNew();
        }

        var random = new Random(seed);
        _host = new Pace(hostFps, _now, random);
        _parties =
        [
            new Party(this, "walker", walkerLink, new Pace(walkerFps, _now, random), random.Next()),
            new Party(this, "watcher", watcherLink, new Pace(watcherFps, _now, random), random.Next()),
        ];
        var patience = relay is null ? 400 : 600;
        for (var i = 0; i < patience && !_parties.All(party => party.Session.State == Protocol.SessionState.InGame && party.World.Prediction.HasHead); i++)
        {
            Run(0.05);
        }

        Assert.All(_parties, party => Assert.Equal(Protocol.SessionState.InGame, party.Session.State));
    }

    public ServerWorld Server => _harness.World;

    public Party Walker => _parties[0];

    public Party Watcher => _parties[1];

    /// <summary>The walker's slot on the server.</summary>
    public Player WalkerPlayer => Server.PlayerOf(Walker.Session.ClientId)!;

    /// <summary>What the relay did, over real UDP.</summary>
    public string RelayStats => _relay?.Stats ?? "";

    /// <summary>Called after each of the watcher's frames, with the frame's length.</summary>
    public Action<double>? WatcherFrame { get; set; }

    /// <summary>Called after each server tick.</summary>
    public Action? Ticked { get; set; }

    /// <summary>Both clients over links of the run's own time.</summary>
    public static RemoteWalk Over(LinkProfile walkerLink, LinkProfile? watcherLink = null, double walkerFps = 60, double watcherFps = 60, double hostFps = 60, int seed = 1) =>
        new(walkerLink, watcherLink ?? walkerLink, null, null, walkerFps, watcherFps, hostFps, seed);

    /// <summary>
    /// Both clients over real UDP through a lossy relay, in real time, each by the connector
    /// <paramref name="connect"/> makes to the relay's address.
    /// </summary>
    public static RemoteWalk OverUdp(RelayProfile relay, Func<IPEndPoint, LiteNetLibConnector> connect, double walkerFps = 60, double watcherFps = 60, double hostFps = 60, int seed = 1) =>
        new(null, null, relay, connect, walkerFps, watcherFps, hostFps, seed);

    /// <summary>Runs the host and both clients for <paramref name="seconds"/>, frame by frame in the order they come.</summary>
    public void Run(double seconds)
    {
        var end = _now + seconds;
        while (true)
        {
            var next = Math.Min(_host.Due, _parties.Min(party => party.Pace.Due));
            if (_real is not null)
            {
                Assert.Null(_relay!.Failure);
                _now = 1 + _real.Elapsed.TotalSeconds;
                if (_now >= end)
                {
                    return;
                }

                if (next > _now)
                {
                    Thread.Sleep(1);
                    continue;
                }
            }
            else if (next > end)
            {
                _now = end;
                return;
            }
            else
            {
                _now = next;
            }

            if (_host.Due <= _now)
            {
                _host.Next(_now);
                HostFrame();
            }

            foreach (var party in _parties)
            {
                if (party.Pace.Due <= _now)
                {
                    party.Frame(_now);
                }
            }
        }
    }

    public void Dispose()
    {
        _harness.Dispose();
        foreach (var connector in _connectors)
        {
            connector.Dispose();
        }

        _relay?.Dispose();
    }

    // The host's frame: reads, ticks when 0.05 s is due (a second's gap is one tick), sends.
    private void HostFrame()
    {
        _harness.Network.ReceiveAll();
        if (double.IsNaN(_tickDue))
        {
            _tickDue = _now;
        }

        var ticks = 0;
        while (_tickDue <= _now && ticks < 20)
        {
            _tickDue += TickTime.Seconds;
            ticks++;
            Server.Simulate();
            _harness.Network.SendUpdates();
            Ticked?.Invoke();
        }

        _harness.Network.SendUpdates();
    }

    /// <summary>When a process's frames come: its rate from a phase, each frame up to a tenth longer or shorter.</summary>
    internal sealed class Pace(double fps, double start, Random random)
    {
        private readonly double _frame = 1 / fps;

        public double Due { get; private set; } = start + (random.NextDouble() / fps);

        // A frame that came late (real time) does not make the next ones come sooner.
        public void Next(double now) => Due = Math.Max(Due, now - _frame) + (_frame * (0.9 + (random.NextDouble() * 0.2)));
    }

    /// <summary>A client: its connection, its clock, its input and its frames.</summary>
    internal sealed class Party
    {
        private readonly RemoteWalk _walk;
        private readonly LiteNetLibConnector? _connector;

        public Party(RemoteWalk walk, string name, LinkProfile? link, Pace pace, int seed)
        {
            _walk = walk;
            Pace = pace;
            var options = new ClientSessionOptions
            {
                Variables = [new KeyValuePair<string, string>("NAME", name), new KeyValuePair<string, string>("MODEL", "PLAYER_HERO")],
                Build = "tests",
            };
            if (walk._relay is { } relay)
            {
                _connector = walk._connect!(relay.Open());
                walk._connectors.Add(_connector);
                Session = new ServerSession(_connector.Connection, new ClientWorld(TestWorld.ClientClasses(), walk._harness.World.Files), options);
                Session.Start();
            }
            else
            {
                Session = walk._harness.Connect(name, options, connection => new LinkConditioner(connection, link!, () => walk._now, seed));
            }

            Input = new ControlInput(Session.World.Controls);
        }

        public Pace Pace { get; }

        public ServerSession Session { get; }

        public ClientWorld World => Session.World;

        public NetworkClock Clock { get; } = new();

        public ControlInput Input { get; }

        public double LastFrame { get; private set; } = double.NaN;

        /// <summary>Whether the mouse turns the view a little each frame, back and forth, as a player's does.</summary>
        public bool Looks { get; set; }

        public void Frame(double now)
        {
            Pace.Next(now);
            _connector?.Poll();
            if (Looks)
            {
                Input.Look((int)(now * 4) % 2 == 0 ? 1 : -1, 0);
            }

            Input.Update(now);
            Session.SendControls();
            Clock.Now = now;
            Session.ReceiveAll(Clock);
            World.Fraction = Clock.Fraction;
            if (Session.State == Protocol.SessionState.InGame)
            {
                World.Prediction.Predict(Input.PendingMilliseconds(now), now);
            }

            var length = double.IsNaN(LastFrame) ? 0 : now - LastFrame;
            LastFrame = now;
            if (this == _walk.Watcher)
            {
                _walk.WatcherFrame?.Invoke(length);
            }
        }
    }
}
