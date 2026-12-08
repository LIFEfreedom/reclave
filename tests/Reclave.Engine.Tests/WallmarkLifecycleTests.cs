using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class WallmarkLifecycleTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void SpawnOnceRemovesOnlyTheCopyAfterProjection(bool wait, bool once)
    {
        using var harness = new Harness(1, level: TestWorld.Level(1));
        var client = harness.Clients[0].World;
        var checkedUpdates = CheckDigests(harness);
        harness.Load(); harness.Frame();
        var index = harness.World.Create(Mark(wait, once));
        harness.Frame();
        var copy = client[index]!;
        Assert.NotNull(copy);
        var count = client.Count;
        if (wait)
        {
            harness.Frame(3);
            Assert.Empty(client.Wallmarks);
            Assert.False(copy.IsDestroyed);
            harness.World.Send(index, new ObjectMessage(ObjectMessages.Impulse));
            harness.Frame();
        }

        harness.Frame(4);
        var request = Assert.Single(client.Wallmarks);
        Assert.Equal(("test", 8f, 8f), (request.Surface, request.Size, request.Tolerance));
        Assert.Equal(once, copy.IsDestroyed);
        Assert.Equal(count - (once ? 1 : 0), client.Count);
        Assert.Equal(!once, client.Physics.IsPresent(index));
        if (once)
        {
            Assert.Null(client[index]);
            Assert.DoesNotContain(client.Objects, item => item.Index == index);
        }
        else
        {
            Assert.Same(copy, client[index]);
            Assert.Equal(harness.World[index]!.Core, copy.Core);
        }

        Assert.NotEqual(0, harness.World[index]!.Core.Anim1 & WallmarkWords.Project);
        harness.World[index]!.Core.Anim1 &= unchecked((short)~WallmarkWords.Project);
        harness.Frame();
        harness.World[index]!.Core.Anim1 |= WallmarkWords.Project;
        harness.World[index]!.Core.Anim0 = (short)harness.World.Resources.GetOrAdd("SUR:changed");
        harness.Frame(4);
        Assert.Equal(once ? 1 : 2, client.Wallmarks.Count);
        Assert.Equal(request, client.Wallmarks[0]);
        Assert.True(checkedUpdates() > 5);
    }

    [Fact]
    public void RetiredCopyAcceptsCoreAndStateDeltasWithoutRunningItsClass()
    {
        using var harness = new Harness(1, level: TestWorld.Level(1));
        var checkedUpdates = CheckDigests(harness);
        harness.Load(); harness.Frame();
        var index = harness.World.Create(TestWorld.Node("counter", ("CLASSNAME", "Counter")));
        harness.Frame();
        var client = harness.Clients[0].World;
        var copy = client[index]!;
        client.DestroyReplica(copy);
        client.DestroyReplica(copy);
        Assert.True(copy.IsDestroyed);
        Assert.Null(client[index]);
        var count = client.Count;
        for (var tick = 0; tick < 25; tick++)
        {
            harness.World[index]!.Core.Anim0++;
            harness.Frame();
        }
        Assert.Equal(count, client.Count);
        Assert.True(checkedUpdates() >= 25);
    }

    [Fact]
    public void NewGenerationCanProjectAtTheRetiredSlotAndAnOldReferenceCannotRemoveIt()
    {
        using var harness = new Harness(1, level: TestWorld.Level(1));
        CheckDigests(harness);
        harness.Load(); harness.Frame();
        var index = harness.World.Create(Mark(false, true));
        harness.Frame();
        var client = harness.Clients[0].World;
        var old = client[index]!;
        harness.Frame(3);
        harness.World.Destroy(index);
        harness.Frame();
        var next = harness.World.Create(Mark(true, true));
        Assert.Equal(index, next);
        harness.Frame();
        var copy = client[next]!;
        Assert.NotNull(copy);
        Assert.NotEqual(old.Generation, copy.Generation);
        client.DestroyReplica(old);
        Assert.Same(copy, client[next]);
        harness.World.Send(next, new ObjectMessage(ObjectMessages.Impulse));
        harness.Frame(4);
        Assert.Null(client[next]);
        Assert.Equal(2, client.Wallmarks.Count);
    }

    [Fact]
    public void SpawnOnceDoesNotProjectAgainAfterLeavingAndReenteringPvs()
    {
        var files = TestWorld.Files();
        files.AddWorld("Corridor.xw", TestBsp.Corridor());
        List<RegistryNode> level =
        [
            TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0")),
            TestWorld.Node("start", ("CLASSNAME", "info_player_start"), ("ORIGIN", "-200,0,50")),
        ];
        using var harness = new Harness(0, level: level, files: files, world: "Corridor");
        harness.Connect("eye", new ClientSessionOptions { Variables = [new("NAME", "eye"), new("MODEL", "Player_Test")], Build = "tests" });
        CheckDigests(harness);
        harness.Load(); harness.Frame();
        var index = harness.World.Create(Mark(false, true, "-200,0,50"));
        harness.Frame(4);
        var client = harness.Clients[0].World;
        var request = Assert.Single(client.Wallmarks);
        Assert.Null(client[index]);
        var player = harness.World.PlayerOf(harness.Clients[0].ClientId)!.Object;
        harness.World.Physics.PlaceAt(player, new Vector3(200, 0, 50));
        for (var tick = 0; tick <= SessionInterest.Delay; tick++) harness.Frame();
        Assert.False(harness.Network.Sessions[0].Wants(index));
        Assert.Single(client.Wallmarks);
        harness.World[index]!.Core.Anim0 = (short)harness.World.Resources.GetOrAdd("SUR:changed");
        harness.World.Physics.PlaceAt(player, new Vector3(-200, 0, 50));
        harness.Frame(4);
        Assert.True(harness.Network.Sessions[0].Wants(index));
        Assert.Null(client[index]);
        Assert.Equal(request, Assert.Single(client.Wallmarks));
    }

    // ReviewV9 C9-1: a mark without SPAWNONCE keeps its copy, which leaving the area of interest
    // deletes; the copy that comes back (same generation, Project still set) projected again, so the
    // marks stacked 1 → 2 → 3 → 4 over three rounds, darker each time and crowding the ring.
    [Fact]
    public void AMarkThatComesBackIntoViewDoesNotProjectAgain()
    {
        var files = TestWorld.Files();
        files.AddWorld("Corridor.xw", TestBsp.Corridor());
        List<RegistryNode> level =
        [
            TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0")),
            TestWorld.Node("start", ("CLASSNAME", "info_player_start"), ("ORIGIN", "-200,0,50")),
        ];
        using var harness = new Harness(0, level: level, files: files, world: "Corridor");
        harness.Connect("eye", new ClientSessionOptions { Variables = [new("NAME", "eye"), new("MODEL", "Player_Test")], Build = "tests" });
        harness.Load(); harness.Frame();
        var index = harness.World.Create(Mark(false, false, "-200,0,50"));
        harness.Frame(4);
        var client = harness.Clients[0].World;
        var request = Assert.Single(client.Wallmarks);
        Assert.NotNull(client[index]);
        var player = harness.World.PlayerOf(harness.Clients[0].ClientId)!.Object;
        for (var round = 0; round < 3; round++)
        {
            harness.World.Physics.PlaceAt(player, new Vector3(200, 0, 50));
            for (var tick = 0; tick <= SessionInterest.Delay; tick++) harness.Frame();
            Assert.Null(client[index]);
            harness.World.Physics.PlaceAt(player, new Vector3(-200, 0, 50));
            harness.Frame(4);
            Assert.NotNull(client[index]);
            Assert.Equal(request, Assert.Single(client.Wallmarks));
        }
    }

    [Fact]
    public void LateClientProjectsItsOwnMarkAndSameNamedWorldStartsWithoutMarks()
    {
        using var harness = new Harness(1, level: TestWorld.Level(1));
        CheckDigests(harness);
        harness.Load(); harness.Frame();
        var index = harness.World.Create(Mark(false, true));
        harness.Frame(4);
        var first = harness.Clients[0].World;
        Assert.Single(first.Wallmarks);
        Assert.Null(first[index]);
        var late = harness.Connect("late");
        harness.Load(); harness.Frame(4);
        Assert.Single(late.World.Wallmarks);
        Assert.Null(late.World[index]);
        var number = first.WorldNumber;
        harness.World.ChangeWorld(first.WorldName, TestWorld.Level(1));
        harness.Frame(0);
        harness.Load();
        Assert.NotEqual(number, first.WorldNumber);
        Assert.Empty(first.Wallmarks);
        Assert.Empty(late.World.Wallmarks);
        var next = harness.World.Create(Mark(false, true));
        harness.Frame(4);
        Assert.Single(first.Wallmarks);
        Assert.Single(late.World.Wallmarks);
        Assert.Null(first[next]);
        Assert.Null(late.World[next]);
    }

    private static RegistryNode Mark(bool wait, bool once, string origin = "0,0,10") =>
        TestWorld.Node("mark", [("CLASSNAME", "Wallmark"), ("WMSURFACE", "test"), ("WMSIZE", "8"),
            ("SPAWNONCE", once ? "1" : "0"), ("ORIGIN", origin),
            // Само присутствие WAITSPAWN=0 снимает Project в оригинале, поэтому ключ здесь опускается.
            .. (wait ? new[] { ("WAITSPAWN", "1") } : Array.Empty<(string, string)>())]);

    private static Func<int> CheckDigests(Harness harness)
    {
        var written = new Dictionary<(int Client, int World, int Update), ulong>();
        var count = 0;
        harness.Network.UpdateWritten = record => written[(record.Client, record.World, record.Update)] = record.Digest;
        foreach (var session in harness.Clients)
        {
            session.World.UpdateApplied = record =>
            {
                Assert.Equal(written[(session.ClientId, record.World, record.Update)], record.Digest);
                count++;
            };
        }
        return () => count;
    }
}
