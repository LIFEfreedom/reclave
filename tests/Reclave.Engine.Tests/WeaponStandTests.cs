using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game.Server;
using Reclave.Diagnostics;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>Стенд оружейной части chain-check --fight (src/Reclave.Diagnostics/WeaponStand.cs).</summary>
public sealed class WeaponStandTests
{
    [Theory]
    [InlineData("box,6,9,12", 12)]
    [InlineData("sphere,6,0,0", 6)]
    [InlineData("", 0)]
    public void BombPreflightSizeComesFromItsEvaluatedTemplate(string primitive, float radius)
    {
        var templates = TemplateLibrary.FromNodes([
            TestWorld.Node("basebomb", ("CLASSNAME", "Bouncer"), ("PHYSPRIM0", primitive)),
            TestWorld.Node("bomb", ("CLASSNAME", "basebomb"))]);
        Assert.Equal(radius, WeaponStand.BombRadius(templates, "bomb"));
    }

    [Fact]
    public void MuzzleProbeRejectsSolidSpaceEvenForAGhostActor()
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(400, 200, []), "GameCampaign");
        var actor = world.Create(TestWorld.Node("ghost", ("CLASSNAME", "Character"),
            ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1"), ("ORIGIN", "0,0,1")));
        Assert.True(world.Physics.PlaceAt(actor, new Vector3(0, 0, 1)));
        Assert.False(WeaponStand.MuzzleIsFree(world.Physics, actor, new Vector3(20, 0, 1), 8));
        var placed = WeaponStand.Place(world.Physics, actor, -1, new Vector3(0, 0, 1), 0,
            muzzleOffset: new Vector3(20, 0, 0), muzzleRadius: 8);
        Assert.NotNull(placed);
        Assert.True(placed.Value.Z > 1);
        Assert.True(WeaponStand.MuzzleIsFree(world.Physics, actor, placed.Value + new Vector3(20, 0, 0), 8));
    }

    [Fact]
    public void ContactStandReportsASurfaceHitInsteadOfDeepOverlap()
    {
        var target = new PhysicsState();
        target.SetPrimitive(PrimitiveType.Box, new Vector3(13, 13, 14));
        var center = new Vector3(WeaponStand.ContactDistance(target, 8), 0, 14);
        var hit = CollisionInfo.Create();
        Assert.True(BuiltInShapes.AxisAlignedBoxes(Vector3.Zero, Vector3.Zero, center, center,
            new Vector3(8), target.Size, true, ref hit));
        Assert.True(hit.IsHit);
    }

    // Mansion_of_Dreams_II: игрок хоста приходит к точке стенда, и цель weapon_wraith (hitradius 8,
    // дистанция 2) оставалась в 128 от стрелка — «neither effect nor damage».
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheTargetStandsAtTheDistanceEvenWhenTheHostPlayerOccupiesTheStand(bool occupied)
    {
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "reclave-no-install"),
            TemplateLibrary.FromNodes([]), TemplateLibrary.FromNodes([]));
        files.AddWorld("Stand.xw", TestBsp.Level(400, 200, []));
        var world = new ServerWorld(TestWorld.ServerClasses(), files,
            new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign", Seed = 1 });
        world.ChangeWorld("Stand", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        var origin = new Vector3(0, 0, 1);
        if (occupied)
        {
            var slot = world.AddPlayer(0);
            var host = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("host", ("CLASSNAME", "Character"),
                ("ORIGIN", "20,20,1"), ("PHYS_WIDTH", "13")), parameters: [slot.Slot])]);
            world.SetPlayerObject(slot.Slot, host.Index);
        }

        var actor = Ghost("actor", origin);
        var target = Ghost("target", origin + new Vector3(128, 0, 0));
        var physics = target.Core.Physics;
        physics.Collision |= CollisionFlags.PhysObject;
        Assert.True(world.Physics.SetPhysics(target.Index, physics));

        var stand = WeaponStand.Place(world.Physics, actor.Index, target.Index, origin, 2);

        Assert.Equal(world.WorldMatrix(actor.Index).Translation + new Vector3(2, 0, 0), world.WorldMatrix(target.Index).Translation);
        Assert.Equal(world.WorldMatrix(actor.Index).Translation, stand);
        Assert.Equal(occupied, stand != origin);

        CharacterObject Ghost(string name, Vector3 at) => Assert.IsType<CharacterObject>(world[world.Create(
            TestWorld.Node(name, ("CLASSNAME", "Character"), ("PHYS_WIDTH", "13"), ("PHYS_HEIGHT", "28"),
                ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1")),
            Matrix4x4.CreateTranslation(at))]);
    }
}
