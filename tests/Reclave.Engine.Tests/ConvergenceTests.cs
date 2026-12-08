using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Game.Client;
using Reclave.Protocol;
using Reclave.Transport;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The server and 1–4 clients without drawing, through the in-memory queue, on a synthetic world
/// (docs/architecture.md §Как проверяем архитектуру, 2): after every applied update the clients'
/// copies equal the server's state at the same tick.
/// </summary>
public class ConvergenceTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void ClientsMatchTheServerAfterEveryUpdate(int clients)
    {
        using var harness = new Harness(clients);
        harness.Load();
        Assert.False(harness.World.Paused);
        foreach (var client in harness.Clients)
        {
            TestWorld.AssertSame(harness.World, client.World);
        }

        var random = new Random(clients);
        for (var frame = 0; frame < 150; frame++)
        {
            harness.Frame(random.Next(4));
            foreach (var client in harness.Clients)
            {
                TestWorld.AssertSame(harness.World, client.World);
            }
        }

        Assert.True(harness.World.Tick > 150);
        Assert.Contains(harness.World.Objects, obj => obj is DebrisObject);
    }

    [Fact]
    public void AClientJoiningLaterCatchesUp()
    {
        using var harness = new Harness(1);
        harness.Load();
        for (var frame = 0; frame < 40; frame++)
        {
            harness.Frame();
        }

        var late = harness.Connect("late");
        for (var frame = 0; frame < 10 && late.State != SessionState.InGame; frame++)
        {
            harness.Frame();
        }

        Assert.Equal(SessionState.InGame, late.State);
        harness.Frame();
        TestWorld.AssertSame(harness.World, late.World);
        TestWorld.AssertSame(harness.World, harness.Clients[0].World);
    }

    [Fact]
    public void ResourcesNumberedWhileAClientPrecachesReachIt()
    {
        using var harness = new Harness(1);
        harness.Load();
        harness.Frame();

        // The server sends the late client its world up to Precache, then numbers a new model
        // before the client has answered Loaded (a slow client or a network in between).
        var late = harness.Connect("late");
        harness.Network.ReceiveAll();
        harness.Network.SendUpdates();
        Assert.Equal(SessionState.Precaching, harness.Network.Sessions.Single(session => session.Name == "late").State);
        harness.World.Resources.Model(@"test\late");
        harness.World.Simulate();
        harness.Network.SendUpdates();

        for (var frame = 0; frame < 5; frame++)
        {
            harness.Frame();
        }

        Assert.Equal(SessionState.InGame, late.State);
        TestWorld.AssertSame(harness.World, late.World);
    }

    [Fact]
    public void ASmallBudgetDelaysObjectsButLosesNothing()
    {
        using var harness = new Harness(2, new ServerNetworkOptions { UpdateBudget = 120, LoadingBudget = 300 }, TestWorld.Level(stopTick: 40));
        harness.Load();
        for (var frame = 0; frame < 40; frame++)
        {
            harness.Frame();
            foreach (var session in harness.Network.Sessions)
            {
                Assert.True(session.LastRecords >= 1 || harness.World.Tick < 2);
            }
        }

        // The movers and the spawner stop at tick 40 and the last debris goes by tick 52; then the
        // backlog drains a few records a tick, until only the two counters change.
        for (var frame = 0; frame < 60; frame++)
        {
            harness.Frame();
        }

        foreach (var client in harness.Clients)
        {
            TestWorld.AssertSame(harness.World, client.World);
        }

        Assert.All(harness.Network.Sessions, session => Assert.Equal(2, session.LastRecords));
    }

    [Fact]
    public void AFullTransportHoldsUpdatesWithoutLosingThem()
    {
        // One message at a time: the second tick's update waits in the server until the client took
        // the first, and goes in the next frame.
        using var harness = new Harness(1, limits: new LoopbackLimits(1, 64));
        harness.Load(60);
        for (var frame = 0; frame < 30; frame++)
        {
            harness.Frame(2);
            Assert.Equal(harness.World.Tick - 1, harness.Clients[0].World.ServerTick);
            harness.Frame(0);
            TestWorld.AssertSame(harness.World, harness.Clients[0].World);
        }
    }

    [Fact]
    public void AWorldChangeLoadsEveryClientAgain()
    {
        using var harness = new Harness(2);
        harness.Load();
        harness.Frame();
        harness.World.RequestWorldChange("Second", TestWorld.Level());
        Assert.True(harness.World.Paused);
        harness.Frame(0);
        Assert.All(harness.Clients, client => Assert.NotEqual(SessionState.InGame, client.State));
        harness.Load();
        Assert.False(harness.World.Paused);
        foreach (var client in harness.Clients)
        {
            Assert.Equal("Second", client.World.WorldName);
            TestWorld.AssertSame(harness.World, client.World);
        }

        for (var frame = 0; frame < 20; frame++)
        {
            harness.Frame();
        }

        foreach (var client in harness.Clients)
        {
            TestWorld.AssertSame(harness.World, client.World);
        }
    }

    [Fact]
    public void InterpolationRunsBetweenTheLastTwoTicks()
    {
        using var harness = new Harness(1);
        harness.Load();
        harness.Frame();
        harness.Frame();
        var world = harness.Clients[0].World;
        var carrier = world.Objects.First(obj => obj.ClassName == "Mover");
        Assert.NotEqual(carrier.PreviousWorldMatrix, carrier.WorldMatrix);
        world.Fraction = 0;
        Assert.Equal(carrier.PreviousWorldMatrix.Translation, world.InterpolatedMatrix(carrier).Translation);
        world.Fraction = 0.5f;
        var half = Vector3.Lerp(carrier.PreviousWorldMatrix.Translation, carrier.WorldMatrix.Translation, 0.5f);
        Assert.Equal(half, world.InterpolatedMatrix(carrier).Translation);
    }

    [Fact]
    public void AnUpdateOfTwoTicksIsInterpolatedOverTwoTicks()
    {
        // The network clock's fraction runs −1 → 1 over an update of two ticks (UPDATEDIVIDE 2); the
        // copies stood still for a tick and then crossed both in one.
        using var harness = new Harness(0);
        harness.Connect("two", new ClientSessionOptions { Variables = [new("NAME", "two"), new("UPDATEDIVIDE", "2")], Build = "tests" });
        harness.Load();
        for (var frame = 0; frame < 6; frame++)
        {
            harness.Frame();
        }

        var world = harness.Clients[0].World;
        Assert.Equal(2, world.LastHeader.Ticks);
        var mover = world.Objects.First(obj => obj.ClassName == "Mover");
        var from = mover.PreviousWorldMatrix.Translation;
        var to = mover.WorldMatrix.Translation;
        Assert.NotEqual(from, to);
        world.Fraction = -1;
        Assert.Equal(from, world.InterpolatedMatrix(mover).Translation);
        world.Fraction = 0;
        Assert.Equal(Vector3.Lerp(from, to, 0.5f), world.InterpolatedMatrix(mover).Translation);
        world.Fraction = 1;
        Assert.Equal(to, world.InterpolatedMatrix(mover).Translation);
    }

    [Fact]
    public void ACameraTargetFollowsTheDrawnMatrixOverAnUpdateOfTwoTicks()
    {
        // ReviewV9 C9-3: the camera on a target lerped by Fraction, which runs −1 → 1 here: at −1 it
        // stood a whole step behind the previous matrix and jumped forward as the update came in.
        using var harness = new Harness(0);
        harness.Connect("two", new ClientSessionOptions { Variables = [new("NAME", "two"), new("UPDATEDIVIDE", "2")], Build = "tests" });
        harness.Load();
        for (var frame = 0; frame < 6; frame++)
        {
            harness.Frame();
        }

        var world = harness.Clients[0].World;
        Assert.Equal(2, world.LastHeader.Ticks);
        var mover = world.Objects.First(obj => obj.ClassName == "Mover");
        Assert.NotEqual(mover.PreviousWorldMatrix.Translation, mover.WorldMatrix.Translation);
        foreach (var fraction in new[] { -1f, -0.5f, 0f, 1f })
        {
            world.Fraction = fraction;
            var drawn = world.InterpolatedMatrix(mover);
            Assert.True(mover.Class!.TryCameraTarget(mover, world, out var target));
            Assert.Equal(drawn, target);
            Assert.True(CutscenePresentation.TryCamera(mover, world, out var cutscene));
            Assert.Equal(drawn, cutscene);
        }
    }

    [Fact]
    public void ARefreshSeesTheMoveOfTheLastUpdate()
    {
        // GameWorld.dll 100C60C0: the current matrix becomes the previous one after the class's
        // refresh, so the refresh sees the last update's move — other clients' characters walk by it.
        // With the matrices shifted first every refresh saw 0.
        using var harness = new Harness(1);
        harness.Load();
        for (var frame = 0; frame < 6; frame++)
        {
            harness.Frame();
        }

        // Every mover's copy moves at least 2 a tick until its STOPTICK.
        var mover = harness.Clients[0].World.Objects.First(obj => obj.ClassName == "Mover");
        var moves = ((MoverClient)mover.Class).Moves;
        Assert.True(moves.Count >= 8, $"{moves.Count} refreshes");
        Assert.True(moves.Count(move => move.Length() >= 1.9f) >= moves.Count / 2, string.Join("; ", moves));
    }
}

public class SessionTests
{
    [Fact]
    public void AnotherSchemaIsRefused()
    {
        // A build of another schema says another hash; the server refuses it, and the right one plays.
        using var harness = new Harness(0, new ServerNetworkOptions { Schema = 0x5EED });
        var other = harness.Connect("other", new ClientSessionOptions { Schema = 0xBAD });
        var same = harness.Connect("same", new ClientSessionOptions { Schema = 0x5EED });
        for (var frame = 0; frame < 10; frame++)
        {
            harness.Frame(0);
        }

        Assert.Equal(SessionState.Closed, other.State);
        Assert.Contains("Refused (Schema)", other.CloseReason, StringComparison.Ordinal);
        Assert.Equal(SessionState.InGame, same.State);
        Assert.Single(harness.Network.Sessions);
        Assert.Single(harness.World.Players.OfType<Player>());
    }

    [Fact]
    public void AClientOfAnotherLayoutStillReadsItsRefusal()
    {
        // Protocol 6: the server reads the schema hash alone; a client whose Hello goes on in a layout
        // this build cannot read — longer than this build's limit, and with more messages after it in
        // the same transport message — gets Reject, not a protocol error.
        using var harness = new Harness(0, new ServerNetworkOptions { Schema = 0x5EED });
        var listener = new LoopbackListener();
        harness.Network.AddListener(listener);
        var connection = listener.Connect();
        var writer = new NetWriter(64);
        var at = MessageFrame.Begin(ref writer, MessageType.Hello);
        writer.WriteUInt64(0xF07E);
        writer.WriteBytes([0xFF, 0xFF, 0xFF, 0xFF, 0x0F, 1, 2, 3]);
        writer.WriteBytes(new byte[ClientRules.MaxHello]);
        MessageFrame.End(ref writer, at);
        new ClientVars([new("NAME", "future")]).Write(ref writer);
        Assert.True(connection.TrySend(writer.Written));
        var client = new ServerSession(connection, new ClientWorld(TestWorld.ClientClasses()));
        for (var frame = 0; frame < 3; frame++)
        {
            harness.Network.ReceiveAll();
            harness.Network.SendUpdates();
            client.ReceiveAll(new LocalClock());
        }

        Assert.Equal(SessionState.Closed, client.State);
        Assert.Contains("Refused (Schema)", client.CloseReason, StringComparison.Ordinal);
        Assert.Contains("000000000000F07E", client.CloseReason, StringComparison.Ordinal);
    }

    [Fact]
    public void AClientWithAnotherWorldFileLeavesNamingIt()
    {
        // The client checks the world's hash against its own .xw as World comes, and leaves; its
        // place is free, and the other client plays.
        using var harness = new Harness(0);
        var files = TestWorld.Files();
        files.AddFileHash(@"Worlds\Synthetic.xw", 7);
        var other = harness.Connect("other", files: files);
        var same = harness.Connect("same");
        for (var frame = 0; frame < 10; frame++)
        {
            harness.Frame(0);
        }

        Assert.Equal(SessionState.Closed, other.State);
        Assert.Equal(@"Worlds\Synthetic.xw differs from the server's.", other.CloseReason);
        Assert.Equal(SessionState.InGame, same.State);
        Assert.Single(harness.Network.Sessions);
        Assert.Single(harness.World.Players, player => player is not null);
    }

    [Fact]
    public void AClientWithAnotherModelFileLeavesBeforeItLoads()
    {
        // Precache carries the hashes of the files the resources name; the client checks them before
        // it loads anything and never answers Loaded.
        using var harness = new Harness(0);
        var files = TestWorld.Files();
        files.AddFileHash(@"Models\flora\bush01_01.xmd", 9);
        var precache = new CountingPrecache();
        var other = harness.Connect("other", files: files);
        other.Precache = precache;
        for (var frame = 0; frame < 10; frame++)
        {
            harness.Frame(0);
        }

        Assert.Equal(SessionState.Closed, other.State);
        Assert.Equal(@"Models\flora\bush01_01.xmd differs from the server's.", other.CloseReason);
        Assert.Equal(0, precache.Count);
        Assert.Empty(harness.Network.Sessions);
        Assert.True(harness.World.PausedForLoading);
    }

    [Fact]
    public void APathThatLeavesSbz1IsNoFile()
    {
        // Names come from the server and from rcon: none reaches out of Sbz1.
        var root = Directory.CreateTempSubdirectory("reclave-paths");
        try
        {
            var sbz1 = Directory.CreateDirectory(Path.Combine(root.FullName, "Sbz1"));
            Directory.CreateDirectory(Path.Combine(sbz1.FullName, "Worlds"));
            File.WriteAllText(Path.Combine(sbz1.FullName, "Worlds", "Here.xw"), "here");
            File.WriteAllText(Path.Combine(root.FullName, "Secret.xw"), "secret");
            var files = new ResourceManager(sbz1.FullName);
            Assert.NotEqual(0UL, files.FileHash(@"Worlds\Here.xw"));
            Assert.Equal(files.FileHash(@"Worlds\Here.xw"), files.FileHash("worlds/here.XW"));
            Assert.Equal(0UL, files.FileHash(@"..\Secret.xw"));
            Assert.Equal(0UL, files.FileHash(@"Worlds\..\..\Secret.xw"));
            Assert.Equal(0UL, files.FileHash(@".\Worlds\Here.xw"));
            Assert.Equal(0UL, files.FileHash(Path.Combine(root.FullName, "Secret.xw")));
            Assert.Null(files.GetWorld(@"..\..\Secret"));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void TheWorldsFilesAreTheResourcesOwn()
    {
        // The files Precache hashes: the BSP and XWD resources' worlds, the models, animations and
        // animation lists, each once; not the sounds, templates, classes or procedural models.
        var resources = new MapResources("Level");
        foreach (var name in new[] { "CLS:model", "BSP:Level.XW:0", "XMD:flora\\bush01:1", "SND:door", "BSP:Level.XW:3", "XWD:Prefab/Tower.XW:0", "CTM:Sprite:x", "ANM:Hum_Walk", "TPL:lamp", "XMD:flora\\bush01" })
        {
            resources.GetOrAdd(name);
        }

        Assert.Equal([@"Worlds\Level.XW", @"Models\flora\bush01.xmd", @"Worlds\Prefab\Tower.XW", @"Anim\Hum_Walk.xsa"], TestWorld.Files().ResourceFiles(resources, resources.Count));
        Assert.Equal([@"Worlds\Level.XW", @"Models\flora\bush01.xmd"], TestWorld.Files().ResourceFiles(resources, 4));
    }

    [Fact]
    public void AClientsUpdateDivideSpacesItsUpdates()
    {
        using var harness = new Harness(0);
        harness.Connect("every");
        var third = harness.Connect("third", new ClientSessionOptions
        {
            Variables = [new KeyValuePair<string, string>("NAME", "third"), new KeyValuePair<string, string>("UPDATEDIVIDE", "3")],
            Build = "tests",
        });
        harness.Load();
        var sessions = harness.Network.Sessions;
        var before = sessions.Select(session => session.UpdatesSent).ToArray();
        for (var frame = 0; frame < 9; frame++)
        {
            harness.Frame();
        }

        // Ticks 1…9: every tick for the first client, ticks 3, 6 and 9 for the second.
        Assert.Equal(9, sessions[0].UpdatesSent - before[0]);
        Assert.Equal(3, sessions[1].UpdatesSent - before[1]);
        Assert.Equal(9, third.World.ServerTick);
        TestWorld.AssertSame(harness.World, third.World);
    }

    [Fact]
    public void AFullServerRefusesTheNextClient()
    {
        using var harness = new Harness(0, new ServerNetworkOptions { MaxClients = 1 });
        var first = harness.Connect("first");
        var second = harness.Connect("second");
        for (var frame = 0; frame < 5; frame++)
        {
            harness.Frame(0);
        }

        Assert.Equal(SessionState.InGame, first.State);
        Assert.Equal(SessionState.Closed, second.State);
        Assert.Contains("ServerFull", second.CloseReason, StringComparison.Ordinal);
    }

    [Fact]
    public void ALeavingClientFreesItsSession()
    {
        using var harness = new Harness(2);
        harness.Load();
        Assert.Equal(2, harness.Network.Sessions.Count);
        Assert.Equal(["player0", "player1"], harness.Network.Sessions.Select(session => session.Name));
        harness.Clients[0].Disconnect("bye");
        harness.Frame();
        Assert.Single(harness.Network.Sessions);
        Assert.Equal(1, harness.Network.Sessions[0].Id);
        Assert.Equal(SessionState.InGame, harness.Clients[1].State);

        // The freed number goes to the next client.
        var next = harness.Connect("next");
        harness.Load();
        Assert.Equal(0, next.ClientId);
    }
}

public class InterpolationTests
{
    [Fact]
    public void FollowsTheOriginal()
    {
        var previous = Matrix4x4.CreateTranslation(0, 0, 0);
        var current = Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(10, 0, 0);
        Assert.Equal(previous, Interpolation.Interpolate(previous, current, 0));
        var one = Interpolation.Interpolate(previous, current, 1);
        Assert.Equal(current.Translation, one.Translation);
        Assert.Equal(0, Vector3.Distance(new Vector3(current.M11, current.M12, current.M13), new Vector3(one.M11, one.M12, one.M13)), 5);

        // The translation goes on to 2.5 ticks, the rotation stops at 1.5.
        Assert.Equal(new Vector3(25, 0, 0), Interpolation.Interpolate(previous, current, 9).Translation);

        // A jump of more than 256 units shows the previous matrix.
        var far = Matrix4x4.CreateTranslation(300, 0, 0);
        Assert.Equal(previous, Interpolation.Interpolate(previous, far, 0.5f));
    }
}

/// <summary>Counts the precaches a client asked for.</summary>
internal sealed class CountingPrecache : IClientPrecache
{
    public int Count { get; private set; }

    public void Precache(ClientWorld world) => Count++;
}
