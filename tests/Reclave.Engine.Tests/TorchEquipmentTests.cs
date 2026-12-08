using System.Numerics;
using System.Runtime.InteropServices;
using Reclave.Engine.Physics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class TorchEquipmentTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void SecondaryItemReachesClientAndLightsTheWorld(int route)
    {
        var shield = TestWorld.Node("item_shield", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x101"), ("MODEL", "shield"));
        var torch = TestWorld.Node("item_torch", ("RPGCLASS", "item"), ("ITEMTYPE", "0x102"),
            ("MODEL", "torch"), ("ATTACHROTTRACK", "19"), ("ATTACHPOINT", "1"), ("ATTACHANGLES", "0,0.25,0"),
            ("ATTACHMODEL0", "FireTorch:100,2,1"), ("ATTACHMODEL1", "Particles_TorchFire"),
            ("ATTACHMODEL2", "Particles:MP=10"), ("SOUND_ANIM1", "torch_sound"), ("EQUIPANIM_MIDTIME", "0.1"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([shield, torch]));
        files.AddXmd("XMD:body", CombatTests.Model([], [Vector3.Zero, new(0, 10, 50)], skeletonNodes: 20));
        files.AddXmd("XMD:torch", CombatTests.Model([], [Vector3.Zero, Vector3.Zero, new(0, 0, 40)]));
        using var harness = new Harness(1, files: files);
        harness.Load();
        var keys = TestWorld.Node("actor", ("CLASSNAME", "Character"), ("MODEL", "body"), ("ORIGIN", "0,0,1"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0"));
        rpg.Value = "char";
        if (route != 0) { rpg.Add(new RegistryNode("item_shield", "")); }
        rpg.Add(new RegistryNode("item_torch", ""));
        keys.Add(rpg);
        var player = harness.World.Players[0]!;
        var actor = Assert.IsType<CharacterObject>(harness.World[harness.World.Create(keys, parameters: [player.Slot])]);
        harness.World.SetPlayerObject(player.Slot, actor.Index);
        actor.State.CameraFade = 0;
        if (route != 0)
        {
            Assert.True(actor.ProcessControl(route == 1
                ? ControlRecord.Command(ControlCommands.NextItem)
                : new ControlRecord(ControlType.ActivateItem, "0x102"u8)));
            Assert.Equal("item_shield", actor.Rpg.Inventories[1].Equipped!.Name, ignoreCase: true);
        }
        for (var i = 0; i < 8; i++) { harness.Frame(); }
        Assert.Equal("item_torch", actor.Rpg.Inventories[1].Equipped!.Name, ignoreCase: true);
        Assert.Equal(harness.World.Resources.Model("torch"), actor.State.ShieldModel);
        Assert.Equal((19, 1, 0.25f, 255), (actor.State.ShieldNode, actor.State.ShieldPoint, actor.State.ShieldTurnsY, actor.State.ShieldLight));
        Assert.Equal(harness.World.SoundNumber("torch_sound"), actor.State.ShieldSound1);

        var world = harness.Clients[0].World;
        var copy = world[actor.Index]!;
        var sink = new Sink();
        copy.Class.OnRender(copy, world, sink);
        Assert.Contains(sink.Models, entry => entry.Model == actor.State.ShieldModel);
        Assert.Contains(sink.Models, entry => entry.Model == actor.State.ShieldAttachModel1);
        Assert.Contains(sink.Models, entry => entry.Model == actor.State.ShieldAttachModel2);
        var flame = Assert.Single(sink.Models, entry => entry.Model == actor.State.ShieldAttachModel0);
        Assert.NotNull(flame.Animation.Skeleton);
        Assert.NotNull(flame.Animation.LightOrigin);
        var model = Assert.IsType<FireTorchModel>(ProceduralModelClasses.CreateDefault().Create("FireTorch", "100,2,1"));
        var frame = new ProceduralFrame(new DynamicGeometry(), new Materials());
        model.RenderLights(frame, flame.Animation, flame.Matrix);
        var light = Assert.Single(frame.Lights.Sources.ToArray());
        Assert.Equal(new Vector3(0.9f, 0.7f, 0.4f), light.Color);
        Assert.True(light.Radius > 0);
        Assert.NotEqual(Vector3.Zero, DynamicLights.Diffuse(light, light.Position - Vector3.UnitX * 10, Vector3.UnitX, world: true));
        var standingOrigin = flame.Animation.LightOrigin!.Value;
        copy.Core.Flags |= CharacterFlags.Crouching;
        world.Prediction.Core.Flags |= CharacterFlags.Crouching;
        sink.Models.Clear();
        copy.Class.OnRender(copy, world, sink);
        var crouchingFlame = Assert.Single(sink.Models, entry => entry.Model == actor.State.ShieldAttachModel0);
        Assert.Equal(standingOrigin - Vector3.UnitZ * (actor.State.Height - actor.State.CrouchHeight), crouchingFlame.Animation.LightOrigin);
        MemoryMarshal.AsRef<CharacterState>(copy.State.AsSpan()).CameraFade = 10000;
        if (world.Prediction.HasHead) { MemoryMarshal.AsRef<CharacterState>(world.Prediction.State).CameraFade = 10000; }
        sink.Models.Clear(); sink.Bodies = 0;
        copy.Class.OnRender(copy, world, sink);
        Assert.Equal(0, sink.Bodies);
        Assert.Empty(sink.Models);
        var hiddenFlame = Assert.Single(sink.LightModels, entry => entry.Model == actor.State.ShieldAttachModel0);
        frame.Lights.Clear();
        model.RenderLights(frame, hiddenFlame.Animation, hiddenFlame.Matrix);
        Assert.Single(frame.Lights.Sources.ToArray());
    }

    [Theory]
    [InlineData(0, 0, -10, 0, 16)]
    [InlineData(0, 98, -10, 75, 16)]
    [InlineData(90, 80, 20, 75, 28)]
    [InlineData(180, 0, 10, 0, 16)]
    [InlineData(0, 0, 180, 0, 170)]
    [InlineData(90, 0, 40, 0, 28)]
    public void WholeTorchAndItsFlameStayOutsideSolidGeometry(float degrees, float x, float z, float bodyX, float height)
    {
        var world = PhysicsTests.Level([]);
        var torch = CombatTests.Model([], [Vector3.Zero, Vector3.Zero, new(0, 0, 40)]);
        var matrix = Matrix4x4.CreateRotationY(degrees * MathF.PI / 180);
        matrix.Translation = new Vector3(x, 0, z);
        var origin = new Vector3(bodyX, 0, height);
        var constrained = TorchPlacement.Constrain(world.Physics, torch, matrix, origin);
        foreach (var local in torch.Levels[0].Clusters.SelectMany(cluster => cluster.Positions).Concat(torch.Skeleton!.AttachPoints))
        {
            var point = Vector3.Transform(local, constrained);
            Assert.InRange(point.X, -99.9f, 99.9f);
            Assert.InRange(point.Z, 0.1f, 199.9f);
            var hit = CollisionInfo.Create();
            Assert.False(world.Physics.IntersectLine(origin, point, CollisionFlags.None, CollisionFlags.World,
                MediumFlags.Solid | MediumFlags.PhysSolid, -1, true, ref hit));
        }
        Assert.Equal(matrix.M11, constrained.M11); Assert.Equal(matrix.M33, constrained.M33);
        if (x == 0 && z == 40) { Assert.Equal(matrix, constrained); }
    }

    [Theory]
    [InlineData(28, 110, 40, true)]
    [InlineData(28, -110, 40, true)]
    [InlineData(16, 20, -10, true)]
    [InlineData(16, 110, 12, true)]
    [InlineData(28, 20, 220, true)]
    [InlineData(28, 20, 40, false)]
    [InlineData(16, 20, 12, false)]
    [InlineData(28, 0, 28, false)]
    public void HeldTorchLightStaysOnTheCarriersSideOfWallsAndFloor(float height, float x, float z, bool blocked)
    {
        var world = PhysicsTests.Level([]);
        var anchor = new Vector3(0, 0, height);
        var tip = new Vector3(x, 0, z);
        var skeleton = CombatTests.Model([], [Vector3.Zero, Vector3.Zero, new(0, 0, 40)]).Skeleton;
        var animation = new ModelAnimation { Time0 = 1, Skeleton = skeleton, LightOrigin = anchor };
        var frame = new ProceduralFrame(new DynamicGeometry(), new Materials()) { Physics = world.Physics };
        var model = Assert.IsType<FireTorchModel>(ProceduralModelClasses.CreateDefault().Create("FireTorch", "100,2,1"));
        model.RenderLights(frame, animation, Matrix4x4.CreateTranslation(tip - Vector3.UnitZ * 40));
        var light = Assert.Single(frame.Lights.Sources.ToArray());
        if (blocked) { Assert.NotEqual(tip, light.Position); }
        else { Assert.Equal(tip, light.Position); }
        var info = CollisionInfo.Create();
        Assert.False(world.Physics.IntersectLine(anchor, light.Position, CollisionFlags.None,
            CollisionFlags.World, MediumFlags.Solid | MediumFlags.PhysSolid, -1, true, ref info));
        Assert.InRange(light.Position.X, -100, 100);
        Assert.InRange(light.Position.Z, 0, 200);
        Assert.Equal(new Vector3(0.9f, 0.7f, 0.4f), light.Color);
        Assert.True(light.Radius > 0);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(50)]
    public void HeldTorchStopsAtAPhysicalDoorEvenWhenItsTipIsInAirBeyondIt(float x)
    {
        var world = PhysicsTests.Room(PhysicsTests.Probe("door", "20,0,40", "BOX,5,20,20,0,0,0,0,physmodel,0"));
        var frame = new ProceduralFrame(new DynamicGeometry(), new Materials()) { Physics = world.Physics };
        var animation = new ModelAnimation { Time0 = 1, LightOrigin = new Vector3(0, 0, 40) };
        var model = Assert.IsType<FireTorchModel>(ProceduralModelClasses.CreateDefault().Create("FireTorch", "100,2,1"));
        model.RenderLights(frame, animation, Matrix4x4.CreateTranslation(x, 0, 8));
        var light = Assert.Single(frame.Lights.Sources.ToArray());
        Assert.InRange(light.Position.X, 12.99f, 13.01f);
        Assert.Equal(40, light.Position.Z);
    }

    private sealed class Sink : IRenderSink
    {
        public List<(int Model, Matrix4x4 Matrix, ModelAnimation Animation)> Models { get; } = [];
        public List<(int Model, Matrix4x4 Matrix, ModelAnimation Animation)> LightModels { get; } = [];
        public int Bodies { get; set; }
        public void AddWorld(int model) { }
        public void AddSky(int model, int flags) { }
        public void SetFog(in ViewFog fog) { }
        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) => Models.Add((model, matrix, animation));
        public void AddModelLights(int model, in Matrix4x4 matrix, in ModelAnimation animation) => LightModels.Add((model, matrix, animation));
        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) => Bodies++;
    }

    private sealed class Materials : IProceduralMaterials
    {
        public SurfaceMaterial? Surface(string name) => null;
        public SurfaceMaterial? Texture(string name, RasterMode mode, bool depthWrite = false) => null;
        public void PrecacheTexture(string name) { }
    }
}
