using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Worlds;
using Reclave.Transport;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// A client playing a character (the template PLAYER_HERO) in a room of <see cref="TestBsp"/>
/// through the in-memory queue, run as a host at 20 frames a second — or 60, the server ticking in
/// every third —: it applies updates some ticks after they come, or over a
/// <see cref="LinkConditioner"/> by a <see cref="NetworkClock"/>.
/// </summary>
internal sealed class GamePlay(Harness harness, ServerSession session, IClientClock clock, HostTime time, int frames = 1) : IDisposable
{
    public ServerSession Session { get; } = session;

    public ClientWorld Client => Session.World;

    public ServerWorld Server => harness.World;

    /// <summary>The server's side, for a test that runs a frame's steps one by one.</summary>
    public Harness Harness => harness;

    /// <summary>The clock the client applies updates by.</summary>
    public IClientClock Clock => clock;

    /// <summary>The host's time the frames run by.</summary>
    public HostTime Time => time;

    public ControlInput Input { get; } = new(session.World.Controls);

    /// <summary>Where the prediction's head stands.</summary>
    public Vector3 Head => Client.Prediction.WorldMatrix.Translation;

    /// <summary>The network clock, when the client plays over a spoiled link.</summary>
    public NetworkClock? Network => clock as NetworkClock;

    public static GamePlay In(TestBrush[] brushes, int lag = 0, World? world = null, string start = "0,0,0", params RegistryNode[] objects) =>
        Create(brushes, lag, null, world, start, [], null, objects);

    /// <summary>
    /// A client that walks forward from its first frame in the game, before it predicts, as a host at
    /// 60 frames a second: its records fall inside the server's frames.
    /// </summary>
    public static GamePlay Walking(int lag) => Create([], lag, null, null, "0,0,0", [], null, [], Vector3.UnitX, 3);

    /// <summary>A hero with keys of its own, over files the test adds to (dialogues, animations).</summary>
    public static GamePlay With((string Key, string Value)[] hero, Action<ResourceManager> files, int lag = 0, int frames = 1) =>
        Create([], lag, null, null, "0,0,0", hero, files, [], frames: frames);

    /// <summary>A hero with keys of its own, files the test adds and objects of the level besides the start.</summary>
    public static GamePlay With((string Key, string Value)[] hero, Action<ResourceManager> files, RegistryNode[] objects) =>
        Create([], 0, null, null, "0,0,0", hero, files, objects);

    /// <summary>The client over a spoiled link, by the network clock.</summary>
    public static GamePlay Over(LinkProfile link) => Create([], 0, link, null, "0,0,0", [], null, []);

    /// <summary>The client of a server with network options of its own (how often it asks for digests, say).</summary>
    public static GamePlay With(ServerNetworkOptions options) => Create([], 0, null, null, "0,0,0", [], null, [], options: options);

    /// <summary>
    /// One host frame of 0.05 s: the input's records go, the server reads, ticks and sends, the
    /// client applies — then the frame's prediction up to now.
    /// </summary>
    public void Frame(int ticks = 1)
    {
        for (var frame = 0; frame < frames; frame++)
        {
            Input.Update(time.Now);
            Session.SendControls();
            if (Network is { } network)
            {
                network.Now = time.Now;
            }

            harness.Frame(frame == 0 ? ticks : 0, clock);
            if (Network is { } applied)
            {
                Client.Fraction = applied.Fraction;
            }

            time.Now += 0.05 / frames;
            Client.Prediction.Predict(Input.PendingMilliseconds(time.Now), time.Now);
        }
    }

    /// <summary>Frames standing, long enough for the camera's springs.</summary>
    public void Settle()
    {
        for (var frame = 0; frame < 60; frame++)
        {
            Frame();
        }
    }

    public void Dispose() => harness.Dispose();

    private static GamePlay Create(TestBrush[] brushes, int lag, LinkProfile? link, World? world, string start, (string Key, string Value)[] hero, Action<ResourceManager>? setup, RegistryNode[] objects, Vector3 move = default, int frames = 1, ServerNetworkOptions? options = null)
    {
        var template = TestWorld.Node("PLAYER_HERO", [("classname", "Character"), ("PHYS_WIDTH", "13"), .. hero]);
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "reclave-no-install"), TemplateLibrary.FromNodes([template]));
        files.AddWorld("Room.xw", world ?? TestBsp.Level(100, 200, brushes));
        setup?.Invoke(files);
        List<RegistryNode> level =
        [
            TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0")),
            TestWorld.Node("start", ("CLASSNAME", "INFO_PLAYER_START"), ("ORIGIN", start)),
            .. objects,
        ];
        var time = new HostTime();
        var harness = new Harness(0, options, level: level, files: files, world: "Room");
        var session = harness.Connect(
            "hero",
            new ClientSessionOptions
            {
                Variables = [new KeyValuePair<string, string>("NAME", "hero"), new KeyValuePair<string, string>("MODEL", "PLAYER_HERO")],
                Build = "tests",
            },
            link is null ? null : connection => new LinkConditioner(connection, link, () => time.Now));
        IClientClock clock = link is null ? new LaggingClock(lag) : new NetworkClock();
        for (var frame = 0; frame < 60 && session.State != Protocol.SessionState.InGame; frame++)
        {
            if (clock is NetworkClock network)
            {
                network.Now = time.Now;
            }

            harness.Frame(0, clock);
            time.Now += 0.05;
        }

        Assert.Equal(Protocol.SessionState.InGame, session.State);
        var play = new GamePlay(harness, session, clock, time, frames);
        play.Input.SetMove(move);
        for (var frame = 0; frame < 10 + (link is null ? 0 : 20); frame++)
        {
            play.Frame();
        }

        Assert.True(play.Client.Prediction.HasHead, $"no prediction (object {play.Client.PlayerObject}, tick {play.Client.ServerTick})");
        return play;
    }
}

/// <summary>The host's time, seconds; the control clock takes 0 for "no record yet", so it starts at 1.</summary>
internal sealed class HostTime
{
    public double Now { get; set; } = 1;
}

/// <summary>Keeps the last updates back, as the network clock does.</summary>
internal sealed class LaggingClock(int updates) : IClientClock
{
    public int UpdatesToApply(IReadOnlyList<int> queued) => Math.Max(0, queued.Count - updates);
}
