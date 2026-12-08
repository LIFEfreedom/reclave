using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

public class ServerWorldTests
{
    [Fact]
    public void ObjectsTakeTheLowestFreeIndexAndLightsGiveTheirsBack()
    {
        var world = Load();
        Assert.Equal("GameCampaign", world[1]!.ClassName);
        Assert.Equal(ServerWorld.GameObjectName, world[1]!.Name);
        Assert.IsType<WorldSpawnObject>(world[2]);
        Assert.IsType<WorldSkyObject>(world[3]);

        // The first light destroyed itself and freed 4 at once, so the model took it.
        Assert.Equal("model", world[4]!.ClassName);

        // The next light went too; the flare stays, with the FLARE model.
        var flare = world[5]!;
        Assert.IsType<LightObject>(flare);
        Assert.Equal("CTM:FLARE", world.Resources.NameOf(flare.Core.Model0));
        Assert.Equal(1, world.Objects.Count(obj => obj is LightObject));
    }

    [Fact]
    public void TemplatesCreateTheInstanceFirstThenItsBlocks()
    {
        var world = Load();
        var lamp = world.Objects.Single(obj => obj.ClassName == "model" && world.Resources.NameOf(obj.Core.Model0) == @"XMD:lamps\lamp01");
        var mover = world[lamp.Index + 1]!;
        Assert.IsType<MoverObject>(mover);

        // The block stands at its ORIGIN turned with the instance: (0,0,64) · Rz(45°) + (100,0,0).
        Assert.Equal(new Vector3(100, 0, 64), world.WorldMatrix(mover.Index).Translation);
        Assert.Contains("TPL:TEMPLATE_LAMP", Enumerable.Range(1, world.Resources.Count - 1).Select(world.Resources.NameOf));

        var created = world.Create(TestWorld.Node("lamp", ("CLASSNAME", "TEMPLATE_LAMP")));
        Assert.Equal("model", world[created]!.ClassName);
        Assert.IsType<MoverObject>(world[created + 1]);
    }

    [Fact]
    public void AnOwnerReferenceDoesNotFollowAReusedSlot()
    {
        var world = Load();
        var owner = world.Create("Mover", Matrix4x4.Identity);
        var child = world.Create("Mover", Matrix4x4.Identity, owner);
        Assert.Equal(owner, world[child]!.Owner);

        world.Destroy(owner);
        Assert.Equal(owner, world.Create("Mover", Matrix4x4.Identity));
        Assert.Equal(-1, world[child]!.Owner);
    }

    [Fact]
    public void NeitherClassNorTemplateCreatesNothingAndServerFlagsFilter()
    {
        var world = Load();
        Assert.DoesNotContain(world.Objects, obj => obj.ClassName.Equals("func_door", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(world.Objects, obj => obj.ClassName.Equals("static", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(world.Objects, obj => obj.ClassName.Equals("engine_path", StringComparison.OrdinalIgnoreCase));

        var hard = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(), new ServerOptions { PauseUntilLoaded = false }) { SpawnMask = 2 };
        hard.ChangeWorld("Synthetic", TestWorld.Level());
        Assert.Contains(hard.Objects, obj => obj.ClassName.Equals("static", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void WorldObjectsFillTheirCores()
    {
        var world = Load();
        var spawn = world[2]!;
        Assert.Equal(ObjectFlags.FirstPass | ObjectFlags.LinkInfinite, spawn.Core.Flags);
        Assert.Equal("BSP:Synthetic.XW:0", world.Resources.NameOf(spawn.Core.Model0));

        var sky = world[3]!;
        Assert.Equal(@"CMF:Sky:Skies\Sky_SunnyDay.xrg", world.Resources.NameOf(sky.Core.Model0));
        Assert.Equal(WorldSkyData.DepthFog | WorldSkyData.Indoor, sky.Core.Anim0);
        var (near, far, color, density) = WorldSkyData.Fog(sky.Core, 0);
        Assert.Equal((0f, 3000f, 0xFF7293BDu, 1f), (near, far, color, density));
        Assert.Equal((0f, 500f, 0xFF2C3236u), (WorldSkyData.Fog(sky.Core, 4).Near, WorldSkyData.Fog(sky.Core, 4).Far, WorldSkyData.Fog(sky.Core, 4).Color));

        var model = world[4]!;
        Assert.Equal(@"XMD:flora\bush01_01", world.Resources.NameOf(model.Core.Model0));
        var placed = ObjectPlacement.FromKeys(TestWorld.Node("m", ("ORIGIN", "10,20,30"), ("ANGLES", "0,0,90")));
        AssertClose(placed, world.WorldMatrix(4));
    }

    [Fact]
    public void ParentKeepsTheChildWhereItStood()
    {
        var world = Load();
        var carrier = world.FindAll("carrier").Single();
        var child = world.Objects.Single(obj => obj.ParentName == "CARRIER");
        Assert.Equal(carrier.Index, child.Core.Parent);
        Assert.Equal(new Vector3(5, 0, 0), world.WorldMatrix(child.Index).Translation);
        Assert.Same(carrier, world.FindRandom("CaRrIeR"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("MISSING")]
    public void AnEmptyOrMissingParentKeepsWorldPlacementWithoutDeferredBinding(string parent)
    {
        var warnings = new List<string>();
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(), new ServerOptions { PauseUntilLoaded = false }) { Log = warnings.Add };
        world.ChangeWorld("Synthetic", [TestWorld.Node("child", ("CLASSNAME", "model"), ("TARGETNAME", "CHILD"), ("PARENT", parent), ("ORIGIN", "5,7,11"))]);
        var child = world.FindAll("CHILD").Single();
        Assert.Equal(0, child.Core.Parent);
        Assert.Equal(new Vector3(5,7,11), world.WorldMatrix(child.Index).Translation);
        var parentWarnings = warnings.Where(w => w.Contains("Parent object", StringComparison.Ordinal)).ToArray();
        if (parent.Length == 0) { Assert.Empty(parentWarnings); }
        else
        {
            Assert.Single(parentWarnings);
            Assert.Contains("'MISSING' not found", parentWarnings[0], StringComparison.Ordinal);
            world.Create(TestWorld.Node("late", ("CLASSNAME", "model"), ("TARGETNAME", parent), ("ORIGIN", "100,0,0")));
            world.Simulate();
            Assert.Equal(0, child.Core.Parent);
            Assert.Equal(new Vector3(5,7,11), world.WorldMatrix(child.Index).Translation);
        }
    }

    [Fact]
    public void AnObjectCreatedInATickRefreshesFromTheNext()
    {
        var world = Load();
        world.ClientLoaded();
        world.Simulate();
        var spawnedAt = world.Tick;
        var mover = (MoverObject)world[world.Create("Mover", Matrix4x4.Identity)]!;
        Assert.Equal(spawnedAt + 1, mover.NextRefreshTick);
        world.Simulate();
        world.Simulate();
        Assert.Equal([spawnedAt + 1, spawnedAt + 2], mover.Refreshes);
    }

    [Fact]
    public void DestructionDuringATickWaitsForItsEnd()
    {
        var world = Load();
        world.ClientLoaded();
        var before = world.Count;
        for (var i = 0; i < 3; i++)
        {
            world.Simulate();
        }

        // Tick 3 made a Debris; it destroys itself 12 ticks later, during that tick.
        var debris = world.Objects.OfType<DebrisObject>().Single();
        while (world[debris.Index] == debris)
        {
            world.Simulate();
        }

        Assert.True(debris.IsDestroyed);
        Assert.Equal(15, world.Tick);
        Assert.True(world.Count >= before);
    }

    [Fact]
    public void DestroyingAParentDestroysItsChildren()
    {
        var world = Load();
        var carrier = world.FindAll("carrier").Single();
        var child = world.Objects.Single(obj => obj.ParentName == "CARRIER");
        world.Destroy(carrier.Index);
        Assert.Null(world[carrier.Index]);
        Assert.Null(world[child.Index]);
        Assert.Empty(world.FindAll("carrier"));
    }

    [Fact]
    public void AWorldChangeKeepsTheTickAndStartsGuidsAgain()
    {
        var world = Load();
        world.ClientLoaded();
        world.Simulate();
        world.Simulate();
        var guid = world[2]!.Guid;
        var number = world.WorldNumber;
        world.ChangeWorld("Other", TestWorld.Level());
        Assert.Equal(2, world.Tick);
        Assert.Equal(guid, world[2]!.Guid);
        Assert.Equal(number + 1, world.WorldNumber);
        Assert.True(world.Paused);
        Assert.Equal("BSP:Other.XW:0", world.Resources.NameOf(world[2]!.Core.Model0));
    }

    [Fact]
    public void ALoadedClientLiftsOnlyTheLoadingPause()
    {
        var world = Load();
        world.PausedByHost = true;
        world.ClientLoaded();
        Assert.True(world.Paused);
        world.Simulate();
        Assert.Equal(0, world.Tick);

        world.PausedByHost = false;
        world.Simulate();
        Assert.Equal(1, world.Tick);
    }

    [Fact]
    public void DestroyedObjectIsNotRefreshedLaterInTheSameTick()
    {
        var world = Load(); world.ClientLoaded();
        var path = world.Create(TestWorld.Node("retire", ("CLASSNAME", "Engine_Path"),
            ("TIMEDMESSAGE", "0.05;0x30;victim;0;")));
        var victim = Assert.IsType<MoverObject>(world[world.Create(TestWorld.Node("victim", ("CLASSNAME", "Mover"), ("TARGETNAME", "victim")))]);
        world.Send(path, new ObjectMessage(ObjectMessages.Impulse, 1));
        world.Simulate();
        Assert.True(victim.IsDestroyed); Assert.Empty(victim.Refreshes); Assert.Null(world[victim.Index]);
    }

    private static ServerWorld Load()
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(), new ServerOptions { Seed = 1 });
        world.ChangeWorld("Synthetic", TestWorld.Level());
        return world;
    }

    private static void AssertClose(Matrix4x4 expected, Matrix4x4 actual)
    {
        for (var i = 0; i < 16; i++)
        {
            Assert.Equal(expected[i / 4, i % 4], actual[i / 4, i % 4], 4);
        }
    }
}
