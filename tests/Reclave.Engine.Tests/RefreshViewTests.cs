using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Transport;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The client's refresh by the PVS of the last frame's camera (#30; analysis/engine/visibility.md
/// §Клиент) in the corridor of <see cref="TestBsp.Corridor"/> — leaves A | B | C along x, C does not
/// see A. Two clients of one server: «eye» draws its frames from where the test puts its camera,
/// «twin» never draws and so refreshes everything. A mover in A waits while the eye's camera is in C,
/// and plays what it waited for before it is drawn — its refreshes then are the twin's, tick for tick
/// and matrix for matrix; LINKINFINITE never waits; an eye in a wall, in A itself, or in a world without
/// a PVS lets nothing wait.
/// </summary>
public sealed class RefreshViewTests
{
    private static readonly Vector3 InA = new(-200, 0, 50);
    private static readonly Vector3 InC = new(200, 0, 50);

    [Fact]
    public void ACopyOutsideTheCamerasPvsWaitsAndIsUpToDateWhenItComesIntoView()
    {
        using var corridor = new Corridor();
        corridor.AfterModelChange();
        var hidden = new Sink(visible: false);
        corridor.Eye.Render(hidden, InC);
        var (eye, twin) = (corridor.Moves(corridor.Eye).Count, corridor.Moves(corridor.Twin).Count);
        for (var tick = 1; tick <= Window; tick++)
        {
            corridor.Ticks(1);
            corridor.Eye.Render(hidden, InC);
            Assert.Equal(1, corridor.Eye.RefreshesWaited);
            Assert.Equal(eye, corridor.Moves(corridor.Eye).Count);
            Assert.Equal(twin + tick, corridor.Moves(corridor.Twin).Count);
        }

        // It comes into view: before it is drawn it plays every tick it waited, with that tick's matrices.
        corridor.Eye.Render(new Sink(visible: true), InC);
        Assert.Equal(corridor.Moves(corridor.Twin), corridor.Moves(corridor.Eye));
        Assert.Contains(corridor.Moves(corridor.Eye), refresh => refresh.World != refresh.Previous);
    }

    [Fact]
    public void ACopyBackInThePvsPlaysWhatItWaitedBeforeItsTick()
    {
        using var corridor = new Corridor();
        corridor.AfterModelChange();
        var hidden = new Sink(visible: false);
        corridor.Eye.Render(hidden, InC);
        corridor.Ticks(Window - 1);
        Assert.NotEqual(corridor.Moves(corridor.Twin).Count, corridor.Moves(corridor.Eye).Count);
        corridor.Eye.Render(hidden, InA);
        corridor.Ticks(1);
        Assert.Equal(0, corridor.Eye.RefreshesWaited);
        Assert.Equal(corridor.Moves(corridor.Twin), corridor.Moves(corridor.Eye));
    }

    [Fact]
    public void ANewModelInstanceComesAfterTheOldOneGotTheTicksItWaited()
    {
        using var corridor = new Corridor();
        corridor.AfterModelChange();
        corridor.Eye.Render(new Sink(visible: false), InC);
        var model = corridor.Eye[corridor.Mover]!.Core.Model0;
        corridor.Ticks(1);
        Assert.NotEqual(corridor.Moves(corridor.Twin), corridor.Moves(corridor.Eye));
        while (corridor.Eye[corridor.Mover]!.Core.Model0 == model)
        {
            corridor.Ticks(1);
        }

        // The update that brought the new model played the waited ticks as it was read, drawn or not.
        Assert.Equal(corridor.Moves(corridor.Twin), corridor.Moves(corridor.Eye));
    }

    // Ticks between two model changes of the mover (every 7) with room to spare.
    private const int Window = 5;

    [Fact]
    public void LinkInfiniteNeverWaits()
    {
        using var corridor = new Corridor();
        corridor.Server[corridor.Mover]!.Core.Flags |= ObjectFlags.LinkInfinite;
        corridor.Ticks(1);
        var hidden = new Sink(visible: false);
        corridor.Eye.Render(hidden, InC);
        for (var tick = 0; tick < 10; tick++)
        {
            // Every update: nothing waits, and the mover is refreshed as the twin refreshes it.
            corridor.Ticks(1);
            Assert.Equal(0, corridor.Eye.RefreshesWaited);
            Assert.Equal(corridor.Moves(corridor.Twin), corridor.Moves(corridor.Eye));
        }
    }

    [Fact]
    public void AnEyeInAWallLetsNothingWait()
    {
        using var corridor = new Corridor();
        corridor.Eye.Render(new Sink(visible: false), new Vector3(0, 0, -50));
        corridor.Ticks(5);
        Assert.Equal(0, corridor.Eye.RefreshesWaited);
        Assert.Equal(corridor.Moves(corridor.Twin), corridor.Moves(corridor.Eye));
    }

    [Fact]
    public void AWorldWithoutAPvsLetsNothingWait()
    {
        // The synthetic world's movers and models, and no world file: no PVS.
        using var harness = new Harness(1);
        harness.Load();
        var client = harness.Clients[0].World;
        client.Render(new Sink(visible: false), new Vector3(5000, 5000, 5000));
        harness.Frame();
        Assert.Equal(0, client.RefreshesWaited);
    }

    private sealed class Corridor : IDisposable
    {
        private readonly Harness _harness;
        private readonly ResourceManager _files;
        private readonly LoopbackListener _listener = new();

        public Corridor()
        {
            _files = TestWorld.Files();
            _files.AddWorld("Corridor.xw", TestBsp.Corridor());
            List<RegistryNode> level =
            [
                TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0")),
                TestWorld.Node("start", ("CLASSNAME", "info_player_start"), ("ORIGIN", Origin(InA))),
                TestWorld.Node("Mover", ("CLASSNAME", "Mover"), ("ORIGIN", Origin(InA + new Vector3(0, 30, 0))), ("TARGETNAME", "mover")),
            ];
            _harness = new Harness(0, level: level, files: _files, world: "Corridor");
            _harness.Network.AddListener(_listener, trusted: true);
            Eye = Connect("eye");
            Twin = Connect("twin");
            _harness.Load();
            _harness.Frame();
            Mover = _harness.World.FindAll("mover").Single().Index;
            Assert.NotNull(Eye[Mover]);
            Assert.NotNull(Twin[Mover]);
        }

        public ClientWorld Eye { get; }

        public ClientWorld Twin { get; }

        public int Mover { get; }

        public Reclave.Engine.Server.ServerWorld Server => _harness.World;

        /// <summary>Each refresh of the mover's copy: its tick and the matrices it saw.</summary>
        public List<(int Tick, Matrix4x4 World, Matrix4x4 Previous)> Moves(ClientWorld client) =>
            Assert.IsType<RecordingMover>(client[Mover]!.Class).Refreshes;

        /// <summary>
        /// Ticks, the eye drawing from A, until an update has just brought the mover another model: the
        /// next change, which plays what waited, is 7 ticks away.
        /// </summary>
        public void AfterModelChange()
        {
            var model = Eye[Mover]!.Core.Model0;
            for (var tick = 0; tick < 8 && Eye[Mover]!.Core.Model0 == model; tick++)
            {
                Eye.Render(new Sink(visible: true), InA);
                Ticks(1);
            }

            Assert.NotEqual(model, Eye[Mover]!.Core.Model0);
            Assert.Equal(Twin[Mover]!.Core.Model0, Eye[Mover]!.Core.Model0);
            Assert.Equal(Moves(Twin), Moves(Eye));
        }

        public void Ticks(int count)
        {
            for (var tick = 0; tick < count; tick++)
            {
                _harness.Frame();
            }
        }

        public void Dispose() => _harness.Dispose();

        // A client of its own registry, whose mover keeps what each refresh saw; the harness pumps it.
        private ClientWorld Connect(string name)
        {
            var classes = TestWorld.ClientClasses();
            classes.Register("Mover", new RecordingMover());
            var session = new ServerSession(_listener.Connect(), new ClientWorld(classes, _files),
                new ClientSessionOptions { Variables = [new("NAME", name), new("MODEL", "Player_Test")], Build = "tests" });
            session.Start();
            _harness.Clients.Add(session);
            return session.World;
        }

        private static string Origin(Vector3 at) => FormattableString.Invariant($"{at.X},{at.Y},{at.Z}");
    }

    // A client class whose refresh waits outside the camera's PVS, as the model carriers' do.
    private sealed class RecordingMover : ClientClass
    {
        public List<(int Tick, Matrix4x4 World, Matrix4x4 Previous)> Refreshes { get; } = [];

        public override void OnRefresh(ClientObject obj, ClientWorld world) =>
            Refreshes.Add((world.RefreshTick, obj.WorldMatrix, obj.PreviousWorldMatrix));
    }

    private sealed class Sink(bool visible) : IRenderSink
    {
        public bool IsVisible(ClientObject obj) => visible;

        public void AddWorld(int model)
        {
        }

        public void AddSky(int model, int flags)
        {
        }

        public void SetFog(in ViewFog fog)
        {
        }

        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1)
        {
        }

        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1)
        {
        }
    }
}
