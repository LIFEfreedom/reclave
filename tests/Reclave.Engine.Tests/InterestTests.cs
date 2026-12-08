using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The interest by the PVS (docs/plans/stage-4-network.md, step 7) in the corridor of
/// <see cref="TestBsp.Corridor"/> — leaves A | B | C along x, A sees B, C sees B: an object in a room
/// the eye does not see is not sent; one that comes into view arrives whole; one that leaves stays 20
/// ticks, updated, and then goes; a box across a portal is in both leaves, a box in a wall everywhere;
/// a child in view pulls its parent; the own object, the game object, LINKINFINITE and INVISIBLE
/// objects always go; an eye in a wall keeps its last leaf; a short row still sees its own leaf; a
/// narrow budget loses nothing when many leave at once; without the PVS everything goes. A message
/// to a client class goes with its tick's update to a client whose set sees its point — in a wall,
/// always —, and the digests of both sides cover it (stage 5.7, step 2).
/// </summary>
public class InterestTests
{
    private static readonly Vector3 InA = new(-200, 0, 50);
    private static readonly Vector3 InB = new(0, 0, 50);
    private static readonly Vector3 InC = new(200, 0, 50);

    [Fact]
    public void TheLeavesOfPointsAndBoxes()
    {
        var visibility = WorldVisibility.Of(TestBsp.Corridor().Models[0])!;
        Assert.Equal(4, visibility.LeafCount);
        Assert.Equal(1, visibility.LeafOf(InA));
        Assert.Equal(2, visibility.LeafOf(InB));
        Assert.Equal(3, visibility.LeafOf(InC));
        Assert.Equal(-1, visibility.LeafOf(new Vector3(0, 0, -50)));
        var leaves = new List<int>();
        visibility.LeavesOf(new Box3(new Vector3(-110, -8, 40), new Vector3(-90, 8, 60)), leaves);
        Assert.Equal([1, 2], leaves.Order());
        visibility.LeavesOf(new Box3(new Vector3(190, -8, -60), new Vector3(210, 8, -40)), leaves);
        Assert.Empty(leaves);

        // A box a fraction of a unit over a plane is not on its far side: distances are cut to whole units.
        visibility.LeavesOf(new Box3(new Vector3(-150, -8, 40), new Vector3(-99.5f, 8, 60)), leaves);
        Assert.Equal([1], leaves);
    }

    [Fact]
    public void AShortRowStillSeesItsOwnLeaf()
    {
        var visibility = WorldVisibility.Of(TestBsp.Corridor().Models[0])!;
        Assert.True(WorldVisibility.Sees(visibility.Row(1), 2));
        Assert.False(WorldVisibility.Sees(visibility.Row(1), 3));
        Assert.True(WorldVisibility.Sees(visibility.Row(2), 3));
        var c = visibility.Row(3);
        Assert.True(WorldVisibility.Sees(c, 2));
        Assert.True(WorldVisibility.Sees(c, 3));
        Assert.False(WorldVisibility.Sees(c, 1));
    }

    [Fact]
    public void WhatTheEyeDoesNotSeeIsNotSentWhatComesArrivesWhatLeavesGoesLater()
    {
        using var corridor = new Corridor(("a", InA), ("b", InB), ("c", InC));
        var (server, client) = (corridor.Server, corridor.Client);
        corridor.Ticks(SessionInterest.Delay + 1);

        // From A: A and B, not C; the snapshot's C went after the delay.
        Assert.NotNull(client[corridor["a"]]);
        Assert.NotNull(client[corridor["b"]]);
        Assert.Null(client[corridor["c"]]);
        corridor.AssertSame();

        // C comes into view: the next update brings it whole.
        server.Physics.PlaceAt(corridor["c"], InB + new Vector3(0, 30, 0));
        corridor.Ticks(1);
        Assert.NotNull(client[corridor["c"]]);
        corridor.AssertSame();

        // B goes out of view: it stays, updated, for the delay, then goes.
        server.Physics.PlaceAt(corridor["b"], InC);
        for (var tick = 1; tick < SessionInterest.Delay; tick++)
        {
            corridor.Ticks(1);
            Assert.NotNull(client[corridor["b"]]);
            Assert.True(corridor.Network.Sessions[0].Wants(corridor["b"]));
            Assert.False(corridor.Network.Sessions[0].InCurrentSet(corridor["b"]));
            Assert.Equal(server.WorldMatrix(corridor["b"]).Translation, client[corridor["b"]]!.WorldMatrix.Translation);
        }

        corridor.Ticks(1);
        Assert.Null(client[corridor["b"]]);
        corridor.AssertSame();
    }

    [Fact]
    public void ABoxAcrossAPortalIsInBothLeavesAndABoxInAWallEverywhere()
    {
        using var corridor = new Corridor(("door", new Vector3(-100, 0, 50)), ("buried", new Vector3(200, 0, -50)), ("c", InC));
        corridor.PlacePlayer(InC);
        corridor.Ticks(SessionInterest.Delay + 1);
        Assert.NotNull(corridor.Client[corridor["door"]]);
        Assert.NotNull(corridor.Client[corridor["c"]]);
        corridor.PlacePlayer(InA);
        corridor.Ticks(SessionInterest.Delay + 1);
        Assert.NotNull(corridor.Client[corridor["door"]]);
        Assert.NotNull(corridor.Client[corridor["buried"]]);
        Assert.Null(corridor.Client[corridor["c"]]);
        corridor.AssertSame();
    }

    [Fact]
    public void AChildInViewPullsItsParent()
    {
        using var corridor = new Corridor(
            [("parent", InC, []), ("child", InA + new Vector3(0, 40, 0), [("PARENT", "PARENT")]), ("c", InC + new Vector3(0, 40, 0), [])]);
        corridor.Ticks(SessionInterest.Delay + 1);
        Assert.NotNull(corridor.Client[corridor["child"]]);
        Assert.NotNull(corridor.Client[corridor["parent"]]);
        Assert.Null(corridor.Client[corridor["c"]]);
        corridor.AssertSame();
    }

    [Fact]
    public void TheOwnObjectTheGameObjectLinkInfiniteAndInvisibleAlwaysGo()
    {
        using var corridor = new Corridor(
            [("everywhere", InC, [("CLIENTFLAGS", "linkinfinite")]), ("unseen", InC + new Vector3(0, 40, 0), [("CLIENTFLAGS", "invisible")]), ("c", InC + new Vector3(0, -40, 0), [])]);
        corridor.Ticks(SessionInterest.Delay + 1);
        Assert.NotNull(corridor.Client[corridor["everywhere"]]);
        Assert.NotNull(corridor.Client[corridor["unseen"]]);
        Assert.NotNull(corridor.Client[ServerWorld.GameObjectIndex]);
        Assert.NotNull(corridor.Client[corridor.Player]);
        Assert.Null(corridor.Client[corridor["c"]]);

        // The own object far out of its own sight still goes.
        corridor.Server.Physics.PlaceAt(corridor.Player, new Vector3(0, 0, -50));
        corridor.Ticks(SessionInterest.Delay + 1);
        Assert.NotNull(corridor.Client[corridor.Player]);
        corridor.AssertSame();
    }

    [Fact]
    public void TheOwnObjectGoesWhereverTheEyeLooksFrom()
    {
        // A watcher's eye looks from A while it stands in C, as a cutscene's camera would: its own
        // object goes all the same, the rest of C does not.
        using var corridor = new Corridor(null, [("c", InC + new Vector3(0, 40, 0), [])], "Player_Watcher");
        corridor.PlacePlayer(InC);
        corridor.Ticks(SessionInterest.Delay + 1);
        Assert.NotNull(corridor.Client[corridor.Player]);
        Assert.Null(corridor.Client[corridor["c"]]);
        corridor.AssertSame();
    }

    [Fact]
    public void AnEyeInAWallKeepsItsLastLeaf()
    {
        using var corridor = new Corridor(("a", InA), ("c", InC));
        corridor.Ticks(SessionInterest.Delay + 1);
        Assert.Null(corridor.Client[corridor["c"]]);

        // In the floor under C: no leaf; the last one, A, stays the view.
        corridor.PlacePlayer(new Vector3(200, 0, -50));
        corridor.Ticks(SessionInterest.Delay + 1);
        Assert.Null(corridor.Client[corridor["c"]]);
        Assert.NotNull(corridor.Client[corridor["a"]]);
    }

    [Fact]
    public void ANarrowBudgetLosesNothingWhenManyLeaveAtOnce()
    {
        var many = Enumerable.Range(0, 30).Select(i => ($"c{i}", InC + new Vector3(0, i * 2, 0))).ToArray();
        using var corridor = new Corridor(new ServerNetworkOptions { UpdateBudget = 120 }, [.. many.Select(item => (item.Item1, item.Item2, Array.Empty<(string, string)>()))]);
        corridor.PlacePlayer(InC);
        corridor.Ticks(60);
        Assert.All(many, item => Assert.NotNull(corridor.Client[corridor[item.Item1]]));
        corridor.AssertSame();

        // All thirty leave the view together: their deletions take several updates, and in the end
        // the client has exactly what it is to have.
        corridor.PlacePlayer(InA);
        corridor.Ticks(SessionInterest.Delay + 30);
        Assert.All(many, item => Assert.Null(corridor.Client[corridor[item.Item1]]));
        corridor.AssertSame();
    }

    [Fact]
    public void AClassMessageGoesToAClientThatSeesItsPointWithItsTicksUpdate()
    {
        using var corridor = new Corridor(("b", InB));
        var digests = new List<(ulong Server, ulong Client)>();
        ulong written = 0;
        corridor.Network.UpdateWritten = record => written = record.Digest;
        corridor.Client.UpdateApplied = record => digests.Add((written, record.Digest));
        var received = ClassProbeClient.Of(corridor.Client);

        // From A: B is seen, C is not; a point in a wall is everywhere, as an object's box there.
        corridor.Server.SendClassMessage(ClassProbeClient.Name, InB, [0x40, 1, 2]);
        corridor.Server.SendClassMessage(ClassProbeClient.Name, InC, [0x40, 3]);
        corridor.Server.SendClassMessage(ClassProbeClient.Name, new Vector3(200, 0, -50), [0x41]);
        corridor.Ticks(1);
        Assert.Equal([(InB, "400102", corridor.Server.Tick), (new Vector3(200, 0, -50), "41", corridor.Server.Tick)], Seen(received));

        // Once, and only to the client whose set sees it: from C, the point in C goes.
        received.Clear();
        corridor.Ticks(1);
        Assert.Empty(received);
        corridor.PlacePlayer(InC);
        corridor.Ticks(1);
        corridor.Server.SendClassMessage(ClassProbeClient.Name, InC, [0x40, 4]);
        corridor.Server.SendClassMessage(ClassProbeClient.Name, InA, [0x40, 5]);
        corridor.Ticks(1);
        Assert.Equal([(InC, "4004", corridor.Server.Tick)], Seen(received));

        // A class the client does not know takes it as the empty class does; the digests agree throughout.
        corridor.Server.SendClassMessage("NoSuchClass", InC, [1]);
        corridor.Ticks(1);
        Assert.NotEmpty(digests);
        Assert.All(digests, pair => Assert.Equal(pair.Server, pair.Client));

        static List<(Vector3, string, int)> Seen(List<(Vector3 Point, byte[] Data, int Tick)> messages) =>
            [.. messages.Select(message => (message.Point, Convert.ToHexString(message.Data), message.Tick))];
    }

    [Fact]
    public void AClassMessageChangesTheUpdatesDigest()
    {
        var with = Digest(world => world.SendClassMessage(ClassProbeClient.Name, InB, [0x40]));
        var without = Digest(_ => { });
        Assert.NotEqual(without, with);

        static ulong Digest(Action<ServerWorld> send)
        {
            using var corridor = new Corridor(("b", InB));
            ulong digest = 0;
            corridor.Client.UpdateApplied = record => digest = record.Digest;
            send(corridor.Server);
            corridor.Ticks(1);
            return digest;
        }
    }

    [Fact]
    public void WithoutThePvsEverythingGoes()
    {
        using var corridor = new Corridor(new ServerNetworkOptions { Interest = InterestMode.All }, [("c", InC, [])]);
        corridor.Ticks(SessionInterest.Delay + 1);
        Assert.NotNull(corridor.Client[corridor["c"]]);
    }

    // The corridor's world with counters at their places, a player at a start in A, one client.
    private sealed class Corridor : IDisposable
    {
        private readonly Harness _harness;
        private readonly ServerSession _session;
        private readonly Dictionary<string, int> _named = [];

        public Corridor(params (string Name, Vector3 At)[] objects)
            : this(null, [.. objects.Select(item => (item.Name, item.At, Array.Empty<(string, string)>()))])
        {
        }

        public Corridor((string Name, Vector3 At, (string Key, string Value)[] Keys)[] objects)
            : this(null, objects)
        {
        }

        public Corridor(ServerNetworkOptions? options, (string Name, Vector3 At, (string Key, string Value)[] Keys)[] objects, string model = "Player_Test")
        {
            var files = TestWorld.Files();
            files.AddWorld("Corridor.xw", TestBsp.Corridor());
            List<RegistryNode> level =
            [
                TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0")),
                TestWorld.Node("start", ("CLASSNAME", "info_player_start"), ("ORIGIN", Origin(InA))),
            ];
            foreach (var (name, at, keys) in objects)
            {
                level.Add(TestWorld.Node("Counter", [("CLASSNAME", "Counter"), ("ORIGIN", Origin(at)), ("TARGETNAME", name), .. keys]));
            }

            _harness = new Harness(0, options, level, files: files, world: "Corridor");
            _session = _harness.Connect("eye", new ClientSessionOptions { Variables = [new("NAME", "eye"), new("MODEL", model)], Build = "tests" });
            _harness.Load();
            _harness.Frame();
            foreach (var (name, _, _) in objects)
            {
                _named[name] = _harness.World.FindAll(name).Single().Index;
            }
        }

        public ServerWorld Server => _harness.World;

        public ServerNetwork Network => _harness.Network;

        public ClientWorld Client => _session.World;

        public int Player => _harness.World.PlayerOf(_session.ClientId)!.Object;

        public int this[string name] => _named[name];

        public void PlacePlayer(Vector3 at) => Server.Physics.PlaceAt(Player, at);

        public void Ticks(int count)
        {
            for (var tick = 0; tick < count; tick++)
            {
                _harness.Frame();
            }
        }

        // The client has what it is to have, as the server has it, and nothing else.
        public void AssertSame()
        {
            var session = _harness.Network.Sessions.Single();
            for (var index = 1; index < WorldLimits.Objects; index++)
            {
                var obj = Server[index];
                var copy = Client[index];
                if (obj is null || obj.IsDestroyed || (obj.Core.Flags & ObjectFlags.NoUpdate) != 0 || !session.Wants(index))
                {
                    Assert.Null(copy);
                    continue;
                }

                Assert.NotNull(copy);
                Assert.Equal(obj.Generation, copy.Generation);
                Assert.Equal(obj.Core.ForClient(session.Player!.FlagsOf(index)), copy.Core);
            }
        }

        public void Dispose() => _harness.Dispose();

        private static string Origin(Vector3 at) => FormattableString.Invariant($"{at.X},{at.Y},{at.Z}");
    }
}
