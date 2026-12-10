using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Engine.Server.Navigation;
using Reclave.Formats.Navigation;
using Reclave.Formats.Tests;
using Reclave.Game.Server.Navigation;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class NavigationTests
{
    private static readonly NavBody Small = new(8, 8, 8, 8, 48);
    private static GridQueries Flat(int width = 64) => new(new(width, 64, 64), Vector3.Zero, c => c.Z == 0 ? (byte)0 : (byte)1);
    private static NavigationWorld Nav(Func<NavCell, byte>? cells = null, NavigationGraph? graph = null, int blocks = 1) =>
        new(NavigationBuilder.World(NavigationBuilder.Grid(cells ?? (c => c.Z == 0 ? (byte)0 : (byte)1), blocks)).NavigationGrid!, graph);

    [Fact]
    public void CoordinatesUseOriginalBoundaryRoundingAndBodyDimensions()
    {
        var q = Flat();
        Assert.Equal(new(0, 2, 2), q.RawCell(new(8, 16, 24)));
        Assert.Equal(new(1, 2, 3), q.RawCell(new(12, 20, 28)));
        Assert.Equal(1, GridQueries.Radius(24));
        Assert.Equal(4, GridQueries.Height(32));
        Assert.Equal(0, GridQueries.Radius(8));
        Assert.Equal(1, GridQueries.Height(8));
        Assert.Equal((true, 0), q.GroundCliff(new(10, 10, 1), 1));
        Assert.True(q.BoxFree(new(10, 10, 1), 1, 4));
        Assert.False(q.BoxFree(new(10, 10, 0), 1, 4));
    }

    [Fact]
    public void StraightStopsAtAnUnclimbableWallAndReportsReachedCell()
    {
        var q = new GridQueries(new(64, 64, 64), Vector3.Zero,
            c => c.Z == 0 || (c.X == 20 && c.Z < 20) ? (byte)0 : (byte)1);
        Assert.False(q.Straight(new(10, 10, 1), new(30, 10, 1), 0, 1, 1, 6, out var reached));
        Assert.InRange(reached.X, 18, 19);
        Assert.Equal(1, reached.Z);
        Assert.True(q.Straight(new(10, 10, 1), new(18, 10, 1), 0, 1, 1, 6, out _));
    }

    [Theory]
    [InlineData(-10, 40, 4)]
    [InlineData(10, 70, 5)]
    public void FailedStartCannotReturnThePreviousPool(int from, int to, int expected)
    {
        var q = Flat(); var search = new GridSearch(q);
        search.Start(q.Center(new(10, 10, 1)), q.Center(new(40, 10, 1)), Small);
        var budget = 8; Assert.Equal(1, search.Step(ref budget));
        Assert.NotEmpty(search.Result(true).Points);
        Assert.Equal(expected, search.Start(new(from * 8 + 4, 84, 12), new(to * 8 + 4, 84, 12), Small));
        Assert.Empty(search.Nodes);
        Assert.Empty(search.Result(true).Points);
    }

    [Fact]
    public void PartialResultKeepsTheOpenHeapAndUsesFullWidthDistances()
    {
        var q = new GridQueries(new(512, 64, 64), Vector3.Zero,
            c => c.Y == 10 && c.Z == 1 ? (byte)1 : (byte)0);
        var search = new GridSearch(q);
        Assert.Equal(0, search.Start(q.Center(new(10, 10, 1)), q.Center(new(400, 10, 1)), Small));
        var budget = 200; Assert.Equal(1, search.Step(ref budget));
        var count = search.OpenCount; var path = search.Result(true);
        Assert.Equal(count, search.OpenCount);
        Assert.Equal(new(210, 10, 1), path.Points[^1].Cell);
        Assert.Equal(path.Points, search.Result(true).Points);
    }

    [Fact]
    public void GridStepKeepsOriginalMinimumOfTwoExpansions()
    {
        var q = Flat(); var search = new GridSearch(q);
        search.Start(q.Center(new(10, 10, 1)), q.Center(new(50, 10, 1)), Small);
        var budget = 1;
        Assert.Equal(1, search.Step(ref budget));
        Assert.Equal(2, search.Expanded); Assert.Equal(0, budget);
    }

    [Fact]
    public void NearPartialResultAlsoKeepsTheOpenHeap()
    {
        var q = Flat(); var search = new GridSearch(q);
        search.Start(q.Center(new(10, 10, 1)), q.Center(new(50, 10, 1)), Small);
        var budget = 2; search.Step(ref budget);
        var count = search.OpenCount;
        search.Result(true); search.Result(true);
        Assert.Equal(count, search.OpenCount);
    }

    [Fact]
    public void BuildingAnAirSpliceDoesNotChangeSearchParents()
    {
        var q = new GridQueries(new(64, 64, 64), Vector3.Zero,
            c => c.Y == 10 && c.X >= 10 && c.X <= 25 && c.Z >= (c.X == 10 ? 3 : 2) ? (byte)1 : (byte)0);
        var search = new GridSearch(q);
        search.Start(q.Center(new(10, 10, 3)), q.Center(new(20, 10, 2)), Small);
        var budget = 128; Assert.Equal(0, search.Step(ref budget));
        var before = search.Nodes.ToArray();
        Assert.Contains(before, n => (n.Flags & 1) == 0 && n.Parent >= 0
            && (before[n.Parent].Flags & 3) == 1 && before[n.Parent].Parent >= 0
            && (before[before[n.Parent].Parent].Flags & 1) == 0);
        var first = search.Result(); var second = search.Result();
        Assert.Equal(before, search.Nodes);
        Assert.Equal(first.Points, second.Points);
        Assert.DoesNotContain(first.Points, p => p.Cell == new NavCell(11, 10, 3));
    }

    [Fact]
    public void LowCeilingRequiresCrouchingAndHighStepMarksJump()
    {
        var q = new GridQueries(new(64, 64, 64), Vector3.Zero,
            c => c.Z == 0 || c.Z >= 3 ? (byte)0 : (byte)1);
        var search = new GridSearch(q);
        search.Start(q.Center(new(10, 10, 1)), q.Center(new(20, 10, 1)), new(8, 8, 32, 8, 48));
        var budget = 128; Assert.Equal(0, search.Step(ref budget));
        Assert.All(search.Result().Points, p => Assert.NotEqual(0, p.Flags & 4));
        q = new(new(64, 64, 64), Vector3.Zero, c => c.Z < (c.X < 16 ? 1 : 3) ? (byte)0 : (byte)1);
        search = new(q); search.Start(q.Center(new(10, 10, 1)), q.Center(new(23, 10, 3)), Small);
        budget = 128; Assert.Equal(0, search.Step(ref budget));
        Assert.Contains(search.Result().Points, p => (p.Flags & 2) != 0);
    }

    [Fact]
    public void GraphNearDoesNotTreatADistantNodeAsNearAfterInt16Overflow()
    {
        var graph = new NavigationGraph(32, [new(0, 0, new(16, 16, 319))], []);
        var search = new GraphSearch(graph, new(512, 512, 512));
        Assert.Empty(search.Near(new(16, 16, 129)));
        Assert.Equal([0], search.Near(new(16, 16, 318)));
    }

    private static NavigationGraph SimpleGraph() => new(32,
        [new(0, 1, new(10, 10, 1)), new(1, 1, new(100, 10, 1)), new(2, 0, new(400, 10, 1))],
        [new(0, 1, 1), new(1, 0, 1)]);

    [Fact]
    public void TallBossUsesGridWithoutTakingGraphSearchSlots()
    {
        var nav = Nav(c => c.Z == 0 || (c.X == 20 && c.Y >= 8 && c.Y <= 16 && c.Z < 20) ? (byte)0 : (byte)1,
            SimpleGraph(), 2);
        var world = new PathfindingWorld(nav);
        using var request = new PathRequest(world, 17, new(24, 256, 200, 48, 128)) { Capture = true };
        request.New(nav.Queries.Center(new(12, 12, 1)), nav.Queries.Center(new(90, 12, 1)));
        for (var i = 0; i < 100 && request.State == 1; i++) { nav.Tick++; request.Update(); }
        Assert.Contains(12, request.Phases); Assert.Empty(request.Runs); Assert.Empty(request.GraphPath);
        Assert.False(nav.Graph!.IsBusy(0)); Assert.False(nav.Graph.IsBusy(1));
    }

    [Fact]
    public void GraphPartialUsesFullWidthDistanceAndSlotZeroIsUsable()
    {
        var search = new GraphSearch(SimpleGraph(), new(512, 64, 64));
        Assert.Equal(0, search.Start(0, 2, user: 11));
        Assert.Equal(1, search.Start(0, 2, user: 12));
        Assert.Equal(-1, search.Start(0, 2));
        var budget = 128; Assert.Equal(0, search.Step(0, ref budget, out _));
        Assert.Equal([0, 1], search.Result(0, true)!);
        search.Release(0, 9);
        Assert.Equal(-1, search.Start(0, 2, id: 9));
        Assert.Equal(0, search.Start(0, 2, id: 10));
        Assert.Equal(12, search.User(1));
        var branching = new NavigationGraph(32,
            [new(0, 2, new(10, 10, 1)), new(2, 0, new(250, 10, 1)), new(2, 0, new(300, 10, 1)), new(2, 0, new(400, 10, 1))],
            [new(0, 1, 1), new(0, 2, 2)]);
        search = new(branching, new(512, 64, 64)); search.Start(0, 3);
        budget = 128; search.Step(0, ref budget, out _);
        Assert.Equal([0, 1], search.Result(0, true)!);
    }

    [Fact]
    public void EdgeChangesAreDirectedAndBelongToOneWorld()
    {
        var first = new GraphSearch(SimpleGraph(), new(512, 64, 64));
        var second = new GraphSearch(SimpleGraph(), new(512, 64, 64));
        first.Disable(0, 1); first.SetCost(1, 0, 640);
        Assert.Equal(6, first.EdgeStates[0]);
        Assert.Equal(43, first.EdgeStates[1]);
        Assert.Equal([7, 7], second.EdgeStates);
    }

    [Fact]
    public void PlacesAreInitializedAndEvictionWaitsUntilTheNextTick()
    {
        var evicted = new List<int>(); var places = new SearchPlaces(evicted.Add);
        Assert.True(places.Request(1, 1, 1)); Assert.True(places.Contains(1));
        Assert.True(places.Request(2, 2, 1));
        Assert.False(places.Request(3, 1, 1)); Assert.Empty(evicted);
        Assert.False(places.Request(3, 3, 1)); Assert.Equal([1], evicted);
        Assert.False(places.Contains(3)); Assert.True(places.Contains(2));
        Assert.False(places.Request(3, 3, 1));
        Assert.True(places.Request(3, 3, 2)); Assert.True(places.Contains(3));
    }

    [Fact]
    public void CollectorPreservesLiveOwnersAndReleasesAbandonedSearches()
    {
        var nav = Nav(graph: SimpleGraph()); var world = new PathfindingWorld(nav);
        world.GridPlaces.Request(42, 1, 1); world.GraphPlaces.Request(42, 1, 1);
        var start = nav.Queries.Center(new(10, 10, 1)); var goal = nav.Queries.Center(new(40, 10, 1));
        Assert.Equal(1, nav.StartGrid(start, goal, Small, 42));
        Assert.Equal(2, nav.StartGrid(start, goal, Small, 43));
        Assert.Equal(0, nav.Graph!.Start(0, 1, user: 42));
        Assert.Equal(1, nav.Graph.Start(0, 1, user: 43));
        world.CollectGrid(); world.CollectGraph();
        Assert.Equal(42, nav.GridUser(1)); Assert.Equal(0, nav.GridUser(2));
        Assert.Equal(42, nav.Graph.User(0)); Assert.False(nav.Graph.IsBusy(1));
        Assert.Equal(2, nav.StartGrid(start, goal, Small, 44, 1));
        Assert.Equal(1, nav.Graph.Start(0, 1, user: 44, id: 1));
    }

    [Fact]
    public void PhaseTwoSearchesFromTheRequestStart()
    {
        var graph = new NavigationGraph(32,
            [new(0, 1, new(22, 12, 1)), new(1, 0, new(90, 12, 1))], [new(0, 1, 1)]);
        var nav = Nav(c => c.Z == 0 || (c.X == 20 && c.Y >= 8 && c.Y <= 16 && c.Z < 20) ? (byte)0 : (byte)1, graph, 2);
        var world = new PathfindingWorld(nav);
        using var request = new PathRequest(world, 17, Small) { Capture = true };
        var start = nav.Queries.Center(new(12, 12, 1)); var goal = nav.Queries.Center(new(90, 12, 1));
        request.New(start, goal);
        for (var i = 0; i < 100 && request.State == 1; i++) { nav.Tick++; request.Update(); }
        Assert.Equal(3, request.State); Assert.Contains(2, request.Phases);
        var leg = Assert.Single(request.Legs);
        Assert.Equal(start, leg.From); Assert.Equal(nav.Queries.Center(new(22, 12, 1)), leg.To);
        Assert.Equal([0, 1], request.GraphPath);
        Assert.Equal(0, Assert.Single(request.Runs).Instance);
        Assert.False(nav.Graph!.IsBusy(0)); Assert.False(nav.Graph.IsBusy(1));
    }

    [Fact]
    public void DisposingTheOwnerAlsoReleasesLazySearches()
    {
        var nav = Nav(graph: SimpleGraph()); var world = new PathfindingWorld(nav);
        var request = new PathRequest(world, 17, Small);
        nav.StartGrid(nav.Queries.Center(new(10, 10, 1)), nav.Queries.Center(new(40, 10, 1)), Small, 17);
        nav.Graph!.Start(0, 1, user: 17);
        world.GridPlaces.Request(17, 0, 1); world.GraphPlaces.Request(17, 0, 1);
        request.Dispose();
        Assert.Equal(0, nav.GridUser(1)); Assert.False(nav.Graph.IsBusy(0));
        Assert.False(world.GridPlaces.Contains(17)); Assert.False(world.GraphPlaces.Contains(17));
    }

    internal static PathfindingWorld LazyWorld()
    {
        var graph = new NavigationGraph(32,
            [new(0, 1, new(10, 10, 1)), new(1, 0, new(110, 10, 1))], [new(0, 1, 1)]);
        return new(Nav(c => c.Z == 0 || (c.X == 50 && c.Y >= 8 && c.Y <= 16 && c.Z < 20) ? (byte)0 : (byte)1, graph, 2));
    }
    internal static PathRequest ReadyRequest(PathfindingWorld world, int owner, byte priority = 0)
    {
        var request = new PathRequest(world, owner, Small, budget: 2, priority: priority);
        Ready(request);
        return request;
    }
    internal static Vector3 LazyStart(PathfindingWorld world) => world.Navigation.Queries.Center(new(10, 10, 1));
    private static void Ready(PathRequest request)
    {
        var nav = request.World.Navigation;
        var code = request.New(LazyStart(request.World), nav.Queries.Center(new(110, 10, 1)));
        for (var i = 0; i < 100 && code is 1 or 2; i++) { nav.Tick++; code = request.Update(); }
        Assert.Equal(3, code); Assert.Equal([0, 1], request.GraphPath);
    }

    [Fact]
    public void EvictedLazyFollowCannotStepOrReleaseTheNewOwnersSearch()
    {
        var world = LazyWorld(); var nav = world.Navigation; var start = LazyStart(world);
        using var first = ReadyRequest(world, 1, 1); using var a = first.Follow(); a.Next(start);
        using var second = ReadyRequest(world, 2, 2); using var b = second.Follow(); b.Next(start);
        Assert.Equal(1, nav.GridUser(1)); Assert.Equal(2, nav.GridUser(2));
        using var third = ReadyRequest(world, 3, 3); using var c = third.Follow(); c.Next(start);
        Assert.False(a.HasLazySearch); Assert.False(c.HasLazySearch);
        nav.Tick++; c.Next(start);
        Assert.Equal(3, nav.GridUser(1)); Assert.True(c.HasLazySearch);
        var expanded = nav.GridExpansions; var edges = nav.Graph!.EdgeStates.ToArray();
        a.Next(start); a.Clear();
        Assert.Equal(expanded, nav.GridExpansions); Assert.Equal(edges, nav.Graph.EdgeStates);
        Assert.Equal(3, nav.GridUser(1)); Assert.True(world.GridPlaces.Contains(3));
        c.Next(start); Assert.True(nav.GridExpansions > expanded);
    }

    [Fact]
    public void EvictedLazyFollowCanResumeWhenAPlaceBecomesFree()
    {
        var world = LazyWorld(); var nav = world.Navigation; var start = LazyStart(world);
        using var first = ReadyRequest(world, 1, 1); using var a = first.Follow(); a.Next(start);
        using var second = ReadyRequest(world, 2, 2); using var b = second.Follow(); b.Next(start);
        using var third = ReadyRequest(world, 3, 3); using var c = third.Follow(); c.Next(start);
        nav.Tick++; c.Next(start); c.Clear(); nav.Tick++;
        a.Next(start);
        Assert.True(a.HasLazySearch); Assert.Equal(1, nav.GridUser(1)); Assert.Equal(2, nav.GridUser(2));
    }

    [Theory]
    [InlineData("dispose")]
    [InlineData("replace")]
    [InlineData("new")]
    [InlineData("follow")]
    public void OldFollowIsInvalidatedBeforeItsOwnerOrSearchIsReused(string change)
    {
        var world = LazyWorld(); var nav = world.Navigation; var start = LazyStart(world);
        using var original = ReadyRequest(world, 17); using var old = original.Follow(); old.Next(start);
        Assert.True(old.HasLazySearch); Assert.Equal(17, nav.GridUser(1));
        if (change == "dispose") { original.Dispose(); }
        using var replacement = change is "dispose" or "replace" ? ReadyRequest(world, 17) : null;
        var current = replacement ?? original;
        if (change == "new") { Ready(current); }
        using var next = current.Follow(); nav.Tick++; next.Next(start);
        Assert.False(old.HasLazySearch); Assert.True(next.HasLazySearch); Assert.Equal(17, nav.GridUser(1));
        var expanded = nav.GridExpansions;
        Assert.Equal(new Vector3(float.MaxValue), old.Next(start).Position); old.Clear();
        Assert.Equal(expanded, nav.GridExpansions); Assert.Equal(17, nav.GridUser(1));
        Assert.True(world.GridPlaces.Contains(17));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LazyFollowChecksOwnershipAfterUnannouncedSlotReuse(bool clearImmediately)
    {
        var world = LazyWorld(); var nav = world.Navigation; var start = LazyStart(world);
        using var request = ReadyRequest(world, 17); using var follow = request.Follow(); follow.Next(start);
        nav.ReleaseGrid(1, -1); world.GridPlaces.Release(17, nav.Tick);
        world.GridPlaces.Request(18, 1, nav.Tick);
        Assert.Equal(1, nav.StartGrid(start, nav.Queries.Center(new(100, 10, 1)), Small, 18));
        var foreignNodes = nav.GridNodes(1).ToArray();
        if (!clearImmediately) { follow.Next(start); }
        follow.Clear();
        Assert.Equal(foreignNodes, nav.GridNodes(1)); Assert.Equal(18, nav.GridUser(1));
        Assert.True(world.GridPlaces.Contains(18));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, -1)]
    [InlineData(1, 1)]
    [InlineData(1, -1)]
    [InlineData(2, 1)]
    public void DynamicModelInvalidatesNeighborAccelerationOnMoveAndRemoval(int axis, int direction)
    {
        var floor = axis == 2 ? 15 : 1;
        var file = NavigationBuilder.World(NavigationBuilder.Grid(c => c.Z < floor ? (byte)0 : (byte)3),
            TestNode.Dir("BSPMODELS", 1, TestBsp.Block(TestBrush.Box(new(-16, -16, 0), new(16, 16, 32)))));
        var world = PhysicsTests.RoomOf(file, "GameCampaign", PhysicsTests.Probe("door", "380,380,380", ""));
        var door = PhysicsTests.Find(world, "door");
        world.Physics.SetPhysics(door.Index, door.Core.Physics with
        {
            Primitive = PrimitiveType.Model, Model = checked((ushort)world.Resources.WorldModel(0)),
            Collision = CollisionFlags.Navigation, Intersection = CollisionFlags.None, Flags = PhysicsFlags.Rotation,
        });
        var nav = world.Navigation!;
        var probe = axis switch
        { 0 => new NavCell(direction > 0 ? 15 : 16, 10, 2), 1 => new(10, direction > 0 ? 15 : 16, 2), _ => new(10, 10, 15) };
        var position = axis switch
        { 0 => new Vector3(direction > 0 ? 145 : 111, 84, 8), 1 => new(84, direction > 0 ? 145 : 111, 8), _ => new(84, 84, 137) };
        Assert.Equal(3, nav.Queries.Value(probe)); Assert.True(nav.Queries.BoxFree(probe, 1, 4));
        world.Physics.Arrange(door.Index, Matrix4x4.CreateTranslation(position), default);
        // The block reaches one unit into the neighbour cell, and a cell with any solid is a wall
        // (GW:10081DE0), so the box around the probe is taken on every axis.
        Assert.Equal(1, nav.Queries.Value(probe));
        Assert.False(nav.Queries.BoxFree(probe, 1, 4));
        var fresh = NavigationWorld.Create(world)!;
        Assert.Equal(1, fresh.Queries.Value(probe)); Assert.False(fresh.Queries.BoxFree(probe, 1, 4));
        if (axis == 2)
        { Assert.True(nav.Queries.Ground(probe, 1)); Assert.Equal(0, nav.Queries.Value(new(10, 10, 18))); }
        world.Physics.Arrange(door.Index, Matrix4x4.CreateTranslation(380, 380, 380), default);
        Assert.Equal(3, nav.Queries.Value(probe)); Assert.True(nav.Queries.BoxFree(probe, 1, 4));
        world.Physics.Arrange(door.Index, Matrix4x4.CreateTranslation(position), default);
        Assert.Equal(1, nav.Queries.Value(probe));
        world.Physics.Remove(door.Index);
        Assert.Equal(3, nav.Queries.Value(probe)); Assert.True(nav.Queries.BoxFree(probe, 1, 4));
    }

    [Fact]
    public void TileCacheIsBoundedAndIndependentBetweenWorlds()
    {
        var grid = NavigationBuilder.World(NavigationBuilder.Grid(_ => 3, 2)).NavigationGrid!;
        var first = new NavigationWorld(grid, bake: (_, values) => values[0] = 0);
        var second = new NavigationWorld(grid);
        for (var x = 0; x < 8; x++)
        for (var y = 0; y < 4; y++)
        for (var z = 0; z < 4; z++) { Assert.Equal(0, first.Queries.Value(new(x * 16, y * 16, z * 16))); }
        Assert.Equal(64, first.CachedTiles);
        Assert.Equal(3, second.Queries.Value(new(0, 0, 0)));
    }

    // GW:10081DE0 makes a single cell solid on any solid in it, air or not: the railing of the
    // Mines_Of_Ungard lift cage is thinner than a cell, and paths ran through it - the knights
    // walked into it and stood.
    [Fact]
    public void DynamicModelThinnerThanACellIsAWall()
    {
        var file = NavigationBuilder.World(NavigationBuilder.Grid(c => c.Z == 0 ? (byte)0 : (byte)3),
            TestNode.Dir("BSPMODELS", 1, TestBsp.Block(TestBrush.Box(new(-16, -2, 0), new(16, 2, 32)))));
        var world = PhysicsTests.RoomOf(file, "GameCampaign", PhysicsTests.Probe("railing", "84,84,8", ""));
        var railing = PhysicsTests.Find(world, "railing");
        railing.Core.Physics = railing.Core.Physics with
        {
            Primitive = PrimitiveType.Model, Model = checked((ushort)world.Resources.WorldModel(0)),
            Collision = CollisionFlags.Navigation, Intersection = CollisionFlags.None, Flags = PhysicsFlags.Rotation,
        };
        world.Physics.Relink(railing.Index);
        var nav = world.Navigation!;
        Assert.Equal(0, nav.Queries.Value(new(10, 10, 2)));
        Assert.Equal(1, nav.Queries.Value(new(10, 12, 2)));
        Assert.False(nav.Queries.Straight(new NavCell(10, 6, 1), new NavCell(10, 14, 1), 1, 4, 1, 6, out _));
    }

    [Fact]
    public void DynamicModelInvalidatesOldAndNewTilesOnMoveAndRemoval()
    {
        var file = NavigationBuilder.World(NavigationBuilder.Grid(c => c.Z == 0 ? (byte)0 : (byte)3),
            TestNode.Dir("BSPMODELS", 1, TestBsp.Block(TestBrush.Box(new(-16, -16, 0), new(16, 16, 32)))));
        var world = PhysicsTests.RoomOf(file, "GameCampaign", PhysicsTests.Probe("door", "124,124,8", ""),
            PhysicsTests.Probe("pivot", "188,252,0", ""));
        var door = PhysicsTests.Find(world, "door");
        door.Core.Physics = door.Core.Physics with
        {
            Primitive = PrimitiveType.Model, Model = checked((ushort)world.Resources.WorldModel(0)),
            Collision = CollisionFlags.Navigation, Intersection = CollisionFlags.None,
            Flags = PhysicsFlags.Rotation,
        };
        world.Physics.Relink(door.Index);
        Assert.Equal(new Vector3(124, 124, 8), world.WorldMatrix(door.Index).Translation);
        Assert.Equal(Formats.Surfaces.MediumFlags.Solid,
            world.Physics.NavigationMediumFlags(door.Index, new Box3(new(120, 120, 16), new(128, 128, 24))));
        var nav = world.Navigation!;
        Assert.Equal(world.Tick, nav.Tick);
        Assert.Equal(0, nav.Queries.Value(new(15, 15, 2)));
        Assert.Equal(1, nav.Queries.Value(new(2, 2, 2)));
        door.Core.Collision |= CollisionFlags.Trigger; world.Physics.Relink(door.Index);
        Assert.Equal(3, nav.Queries.Value(new(15, 15, 2)));
        door.Core.Collision &= ~CollisionFlags.Trigger; world.Physics.Relink(door.Index);
        Assert.Equal(0, nav.Queries.Value(new(15, 15, 2)));
        world.Physics.DisableHash(door.Index); world.Physics.Relink(door.Index);
        Assert.Equal(3, nav.Queries.Value(new(15, 15, 2)));
        world.Physics.EnableHash(door.Index);
        Assert.Equal(0, nav.Queries.Value(new(15, 15, 2)));
        world.Physics.Arrange(door.Index, Matrix4x4.CreateTranslation(252, 252, 8), default);
        Assert.Equal(3, nav.Queries.Value(new(15, 15, 2)));
        Assert.Equal(0, nav.Queries.Value(new(31, 31, 2)));
        var pivot = PhysicsTests.Find(world, "pivot");
        world.SetParent(door.Index, pivot.Index);
        world.Physics.Arrange(pivot.Index, Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(188, 252, 0), default);
        Assert.Equal(3, nav.Queries.Value(new(31, 31, 2)));
        Assert.Equal(0, nav.Queries.Value(new(23, 39, 2)));
        world.Physics.Remove(door.Index);
        Assert.Equal(3, nav.Queries.Value(new(23, 39, 2)));
        world.Files.AddWorld("Empty.xw", NavigationBuilder.World(TestNode.Leaf("EMPTY", [])));
        world.ChangeWorld("Empty", []); Assert.Null(world.Navigation);
    }
}
