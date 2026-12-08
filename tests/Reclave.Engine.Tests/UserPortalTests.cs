using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Worlds;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class UserPortalTests
{
    private static RegistryNode Portal(params (string Key, string Value)[] keys) =>
        TestWorld.Node("portal", [("CLASSNAME", "Func_UserPortal"), ("TARGETNAME", "portal"), .. keys]);

    [Fact]
    public void DefaultsAndResourceKeysUseTheReplicatedAnimationWords()
    {
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(), "GameCampaign", Portal());
        var portal = Assert.IsType<UserPortalObject>(world.FindAll("portal").Single());
        Assert.Equal(-1, portal.Core.Anim0);
        Assert.Equal(short.MaxValue, portal.Core.Anim1);
        Assert.Equal(1, portal.Core.Anim2);
        Assert.Equal(ObjectFlags.FirstPass, portal.Core.Flags & (ObjectFlags.FirstPass | ObjectFlags.LinkInfinite));
        world = PhysicsTests.RoomOf(TestBsp.RoomWorld(), "GameCampaign", Portal(("USERPORTAL", "9"), ("PORTALSTATE", "0"), ("PORTALCLOSEDISTANCE", "1024.75")));
        portal = Assert.IsType<UserPortalObject>(world.FindAll("portal").Single());
        Assert.Equal(9, portal.Core.Anim0);
        Assert.Equal(1024, portal.Core.Anim1);
        Assert.Equal(0, portal.Core.Anim2);
    }

    [Theory]
    [InlineData(0x110)]
    [InlineData(0x200)]
    public void DirectMessagesUseTheLowBitUntilControllersAreRegistered(int code)
    {
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(), "GameCampaign", Portal());
        var portal = world.FindAll("portal").Single();
        foreach (var value in new[] { 0, 1, 2, 3, -1, -2 })
        {
            Assert.Equal(1, world.Send(portal.Index, new ObjectMessage(code, value, 0, 99)));
            Assert.Equal(value & 1, portal.Core.Anim2);
        }
    }

    [Fact]
    public void FourControllersUseOrUnknownSenderAndFifthCannotOverrideThem()
    {
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(), "GameCampaign", Portal());
        var portal = world.FindAll("portal").Single();
        for (var sender = 10; sender < 14; sender++) world.Send(portal.Index, new ObjectMessage(GameMessages.PortalController, 0, 0, sender));
        Assert.Equal(0, portal.Core.Anim2);
        world.Send(portal.Index, new ObjectMessage(GameMessages.PortalController, 1, 0, 14));
        Assert.Equal(0, portal.Core.Anim2);
        world.Send(portal.Index, new ObjectMessage(GameMessages.PortalState, 1, 0, 10));
        world.Send(portal.Index, new ObjectMessage(GameMessages.PortalState, 3, 0, 11));
        world.Send(portal.Index, new ObjectMessage(GameMessages.PortalState, 0, 0, 10));
        Assert.Equal(1, portal.Core.Anim2);
        world.Send(portal.Index, new ObjectMessage(ObjectMessages.Impulse, 0, 0, 99));
        Assert.Equal(1, portal.Core.Anim2);
        world.Send(portal.Index, new ObjectMessage(ObjectMessages.Impulse, 2, 0, 11));
        Assert.Equal(0, portal.Core.Anim2);
    }

    [Fact]
    public void RegistrationNormalizesTheNewControllersLowBit()
    {
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(), "GameCampaign", Portal());
        var portal = world.FindAll("portal").Single();
        world.Send(portal.Index, new ObjectMessage(GameMessages.PortalController, 2, 0, 10));
        Assert.Equal(0, portal.Core.Anim2);
        world.Send(portal.Index, new ObjectMessage(GameMessages.PortalController, 3, 0, 11));
        Assert.Equal(1, portal.Core.Anim2);
    }

    [Theory]
    [InlineData(0x110)]
    [InlineData(0x200)]
    [InlineData(0x201)]
    public void StateDeltaReachesTwoIndependentClientCopies(int code)
    {
        using var harness = new Harness(2, level: [Portal(("USERPORTAL", "1"), ("PORTALSTATE", "0"), ("PORTALCLOSEDISTANCE", "10"))]);
        harness.Load();
        var portal = harness.World.FindAll("portal").Single();
        harness.World.Send(portal.Index, new ObjectMessage(code, 1, 0, 15));
        harness.Frame();
        foreach (var client in harness.Clients)
        {
            var copy = client.World[portal.Index]!;
            Assert.IsType<UserPortalClient>(copy.Class);
            Assert.Equal(1, copy.Core.Anim0);
            Assert.Equal(10, copy.Core.Anim1);
            Assert.Equal(1, copy.Core.Anim2);
        }
    }

    [Theory]
    [InlineData(0, 10, 0, false)]
    [InlineData(1, 10, 10, true)]
    [InlineData(1, 10, 10.01f, false)]
    [InlineData(1, -10, 10, true)]
    [InlineData(1, -10, 11, false)]
    [InlineData(1, 32767, 40000, true)]
    public void EachViewUsesItsCameraAndDoesNotChangeServerState(int state, int distance, float eye, bool open)
    {
        using var harness = new Harness(1, level: [Portal(("USERPORTAL", "1"), ("PORTALSTATE", state.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("PORTALCLOSEDISTANCE", distance.ToString(System.Globalization.CultureInfo.InvariantCulture)))]);
        harness.Load();
        var sink = new Sink();
        var client = harness.Clients[0].World;
        client.Render(sink, new Vector3(eye, 0, 0));
        Assert.Equal(open, sink.Open);
        Assert.True(sink.Prepared);
        client.Render(sink, Vector3.Zero);
        Assert.Equal(state != 0, sink.Open);
        Assert.Equal(state, harness.World.FindAll("portal").Single().Core.Anim2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NonPositivePortalNumbersAreNotApplied(int number)
    {
        using var harness = new Harness(1, level: [Portal(("USERPORTAL", number.ToString(System.Globalization.CultureInfo.InvariantCulture)))]);
        harness.Load();
        var sink = new Sink(); harness.Clients[0].World.Render(sink);
        Assert.Null(sink.Open);
    }

    [Fact]
    public void EnginePathsRegisterOpenOnPlayAndCloseOnlyAtAutoResetEnd()
    {
        PathKey[][][] paths = [[[new(0, new Vector3(0, 0, 50), Quaternion.Identity), new(1, new Vector3(0, 100, 50), Quaternion.Identity)]]];
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(paths), "GameCampaign", Portal(("USERPORTAL", "1")),
            TestWorld.Node("door", ("CLASSNAME", "Engine_Path"), ("TARGETNAME", "door"), ("USERPORTAL", "portal"), ("RESOURCEDATA", "0"), ("FLAGS", "autoreset")));
        var portal = world.FindAll("portal").Single();
        var door = world.FindAll("door").Single();
        Assert.Equal(0, portal.Core.Anim2);
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 1));
        Assert.Equal(1, portal.Core.Anim2);
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 0));
        Assert.Equal(1, portal.Core.Anim2);
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, -1));
        Assert.Equal(1, portal.Core.Anim2);
        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 1));
        for (var i = 0; i < 23; i++) world.Simulate();
        Assert.Equal(0, portal.Core.Anim2);
    }

    [Fact]
    public void ViewResetOpensEveryBitAndOutOfRangePortalsStayOpen()
    {
        var view = new PortalView(TestBsp.Corridor().Models[0]);
        for (var i = 0; i < 256; i++) { Assert.True(view.IsOpen(i)); view.SetState(i, false); }
        view.Reset();
        for (var i = 0; i < 256; i++) Assert.True(view.IsOpen(i));
        view.SetState(256, false); Assert.True(view.IsOpen(256)); Assert.True(view.IsOpen(-1));
    }

    [Fact]
    public void PortalClosureChangesViewButNeverTheServerPvsAndOpeningRestoresIt()
    {
        var model = TestBsp.Corridor(1).Models[0];
        var view = new PortalView(model);
        var pvs = WorldVisibility.Of(model)!;
        var row = pvs.Row(2).ToArray();
        var eye = new Vector3(0, 0, 50);
        var camera = Matrix4x4.CreateLookAt(eye, eye - Vector3.UnitX, Vector3.UnitZ) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1, 1, 1000);
        view.Update(eye, camera);
        Assert.True(view.VisibleLeaves[1]); Assert.True(view.VisibleLeaves[2]); Assert.False(view.VisibleLeaves[3]);
        view.SetState(1, false); view.Update(eye, camera);
        Assert.False(view.VisibleLeaves[1]); Assert.True(view.VisibleLeaves[2]);
        Assert.False(view.Sees(new Box3(new(-210, -10, 40), new(-190, 10, 60))));
        Assert.True(view.Sees(new Box3(new(-110, -10, 40), new(-90, 10, 60))));
        view.SetState(1, true); view.Update(eye, camera);
        Assert.True(view.VisibleLeaves[1]);
        Assert.Equal(row, pvs.Row(2).ToArray());
    }

    [Fact]
    public void UpdateAndSeesAllocateNothingAfterWarmup()
    {
        // ReviewV2 №159: критерий приёмки — отсечение порталами не выделяет память на кадр.
        var view = new PortalView(TestBsp.Corridor(1).Models[0]);
        var eye = new Vector3(0, 0, 50);
        var camera = Matrix4x4.CreateLookAt(eye, eye - Vector3.UnitX, Vector3.UnitZ) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1, 1, 1000);
        var box = new Box3(new Vector3(-110, -10, 40), new Vector3(-90, 10, 60));
        // Windows judged by majority, as in FrameAllocationTests: a single 50-step sum failed once
        // under the full parallel suite (late tiering lands inside the measured steps).
        var (silent, report) = FrameAllocationTests.Measure(() => { view.Update(eye, camera); view.Sees(box); });
        Assert.True(silent, report);
    }

    [Fact]
    public void PvsStillRejectsConnectedRoomsAndCameraInWallFallsBackToVisible()
    {
        var view = new PortalView(TestBsp.Corridor().Models[0]);
        var eye = new Vector3(-200, 0, 50);
        var camera = Matrix4x4.CreateLookAt(eye, eye + Vector3.UnitX, Vector3.UnitZ) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1, 1, 1000);
        view.Update(eye, camera);
        Assert.True(view.VisibleLeaves[2]); Assert.False(view.VisibleLeaves[3]);
        view.Update(new Vector3(0, 0, -50), camera);
        Assert.Equal(-1, view.CameraLeaf); Assert.True(view.VisibleLeaves[3]);
        Assert.True(view.VisibleFaces.All(value => value));
    }

    [Theory]
    [InlineData(-99.99f)]
    [InlineData(-99.5f)]
    [InlineData(-100)]
    public void PortalCloserThanNearPlaneStillOpensTheRoom(float x)
    {
        var view = new PortalView(TestBsp.Corridor(1).Models[0]);
        var eye = new Vector3(x, 0, 50);
        var matrix = Matrix4x4.CreateLookAt(eye, eye - Vector3.UnitX, Vector3.UnitZ) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1, 1, 1000);
        view.Update(eye, matrix);
        Assert.True(view.VisibleLeaves[1]);
        view.SetState(1, false); view.Update(eye, matrix);
        Assert.False(view.VisibleLeaves[1]);
    }

    [Fact]
    public void TwoPathsKeepThePortalOpenUntilBothFinish()
    {
        PathKey[][][] paths = [[[new(0, new Vector3(0, 0, 50), Quaternion.Identity), new(1, new Vector3(0, 100, 50), Quaternion.Identity)]]];
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(paths), "GameCampaign", Portal(),
            TestWorld.Node("a", ("CLASSNAME", "Engine_Path"), ("TARGETNAME", "a"), ("USERPORTAL", "portal"), ("RESOURCEDATA", "0"), ("FLAGS", "autoreset")),
            TestWorld.Node("b", ("CLASSNAME", "Dynamic"), ("TARGETNAME", "b"), ("USERPORTAL", "portal"), ("RESOURCEDATA", "0"), ("FLAGS", "autoreset")));
        var portal = world.FindAll("portal").Single();
        world.Send("a", new ObjectMessage(ObjectMessages.Impulse, 1));
        for (var i = 0; i < 10; i++) world.Simulate();
        world.Send("b", new ObjectMessage(ObjectMessages.Impulse, 1));
        for (var i = 0; i < 13; i++) world.Simulate();
        Assert.False(Assert.IsType<EnginePathObject>(world.FindAll("a").Single()).IsRunning);
        Assert.Equal(1, portal.Core.Anim2);
        for (var i = 0; i < 10; i++) world.Simulate();
        Assert.Equal(0, portal.Core.Anim2);
    }

    [Fact]
    public void VisibilityRunsAfterPortalPassAndLinkInfiniteBypassesIt()
    {
        using var harness = new Harness(1, level: [Portal(("USERPORTAL", "1"))]); harness.Load();
        var client = harness.Clients[0].World;
        var finite = client.CreateClientObject("Model", Matrix4x4.Identity)!;
        var infinite = client.CreateClientObject("Model", Matrix4x4.Identity)!;
        infinite.Core.Flags |= ObjectFlags.LinkInfinite;
        var sink = new Sink { Hide = true }; client.Render(sink);
        Assert.Contains(finite.Index, sink.Checked);
        Assert.DoesNotContain(infinite.Index, sink.Checked);
    }

    private sealed class Sink : IRenderSink
    {
        public bool? Open;
        public bool Prepared;
        public bool Hide;
        public List<int> Checked = [];
        public bool IsVisible(ClientObject obj) { Assert.True(Prepared); Checked.Add(obj.Index); return !Hide; }
        public void SetUserPortal(int portal, bool open) { Assert.Equal(1, portal); Open = open; }
        public void PrepareView() => Prepared = true;
        public void AddWorld(int model) { }
        public void AddSky(int model, int flags) { }
        public void SetFog(in ViewFog fog) { }
        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) { }
        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) { }
    }
}
