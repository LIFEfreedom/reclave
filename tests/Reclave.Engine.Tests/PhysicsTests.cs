using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The world's physics on the synthetic room (x, y in [−100, 100], z in [0, 200]; worldspawn is the
/// room): steps, contacts and reactions, notifications, placement, traces and media.
/// </summary>
public class PhysicsTests
{
    // ReviewV10 F-4: an hour of turning grew the matrix past unit length, and the speed became NaN.
    [Fact]
    public void ATurnOfDriftedMatricesHasASpeed()
    {
        var motion = PhysicsWorld.MotionTo(Matrix4x4.CreateRotationZ(0.1f), Matrix4x4.CreateRotationZ(0.2f) * 1.00001f);
        Assert.InRange(motion.RotationSpeed, 0, 1);
        for (var step = 0; step < 64; step++)
        {
            var drifted = Matrix4x4.CreateRotationZ(step * 0.1f) * (1 + (step * 0.0001f));
            drifted.M44 = 1;
            var turn = PhysicsWorld.MotionTo(drifted, Matrix4x4.CreateRotationX(0.003f) * drifted);
            Assert.False(float.IsNaN(turn.RotationSpeed), $"step {step}");
        }
    }

    private const string Box = "BOX,8,8,8,0,0,0";

    [Fact]
    public void WorldspawnMakesTheRoomSolid()
    {
        var world = Room();
        var spawn = Spawn(world);
        Assert.Equal(PrimitiveType.Model, spawn.Core.Primitive);
        Assert.Equal(CollisionFlags.World | CollisionFlags.PhysModel | CollisionFlags.PhysObject, spawn.Core.Collision);
        Assert.Equal("BSP:Physics.XW:0", world.Resources.NameOf(spawn.Core.PrimitiveModel));
        Assert.True(world.Physics.IsInHash(spawn.Index));
        Assert.Equal(0.4f, spawn.Core.Friction);
    }

    [Fact]
    public void PhysprimKeysGiveThePrimitiveAndItsFlags()
    {
        var world = Room(Probe("a", "0,0,50", Box + ",slideable+pusher,physobject,world+physobject"));
        var probe = Find(world, "a");
        var state = probe.Core.Physics;
        Assert.Equal(PrimitiveType.Box, state.Primitive);
        Assert.Equal(new Vector3(8), state.Size);
        Assert.Equal(PhysicsFlags.Slideable | PhysicsFlags.Pusher, state.Flags);
        Assert.Equal(CollisionFlags.PhysObject, state.Collision);
        Assert.Equal(CollisionFlags.World | CollisionFlags.PhysObject, state.Intersection);
        Assert.Equal(8, state.MaxSafeDistance);

        // Without the flag fields the keys' state keeps PHYSOBJECT and no intersection.
        var plain = Room(Probe("b", "0,0,50", "sphere,5,0,0,0,0,0"));
        var sphere = Find(plain, "b").Core.Physics;
        Assert.Equal(PrimitiveType.Sphere, sphere.Primitive);
        Assert.Equal(CollisionFlags.PhysObject, sphere.Collision);
        Assert.Equal(CollisionFlags.None, sphere.Intersection);
        Assert.Equal(5, sphere.MaxSafeDistance);
    }

    [Fact]
    public void AFallingBoxLandsOnTheFloorAndStops()
    {
        var world = Room(Probe("box", "0,0,50", Box + ",0,physobject,world"));
        var box = Find(world, "box");
        box.Gravity = new Vector3(0, 0, -2);
        for (var tick = 0; tick < 12; tick++)
        {
            var parameters = default(MoveParameters);
            Assert.True(world.Physics.Move(box.Index, 1, ref parameters));
        }

        // The box stops 0.01 short of the floor at most, and without SLIDEABLE it stands still.
        var z = world.WorldMatrix(box.Index).Translation.Z;
        Assert.InRange(z, 8f, 8.2f);
        Assert.Equal(Vector3.Zero, box.Core.Velocity);
        var spawn = Spawn(world).Index;
        Assert.Contains((PhysicsEvent.Collided, 0), box.Events);
        Assert.Contains(box.Messages, message => message.Code == PhysicsMessages.Impact && message.Param0 == Spawn(world).Index && message.Data is null);
    }

    [Fact]
    public void FlippedContactPlaneContainsTheContactPoint()
    {
        // ReviewV2 №161: плоскость перевёрнутого контакта содержит точку контакта.
        // Падающий бокс и бокс-пилон — один тип: роли не меняются, срабатывает только
        // внешний переворот (кандидат с меньшим индексом).
        var world = Room(
            Probe("pillar", "0,0,8", Box + ",0,world"),
            Probe("box", "0,0,50", Box + ",0,physobject,world"));
        var box = Find(world, "box");
        var from = Matrix4x4.CreateTranslation(0, 0, 50);
        var to = Matrix4x4.CreateTranslation(0, 0, 0);
        var info = CollisionInfo.Create();
        // The fall ends touching the pillar top (box half-height 8, top z = 16): the contact
        // plane is the pillar top itself, not the mover end pose.
        var touching = Matrix4x4.CreateTranslation(0, 0, 24);
        Assert.True(world.Physics.IntersectState(-1, box.Core.Physics, from, touching, box.Index, ref info));
        Assert.True(info.IsHit);
        var residual = MathF.Abs(Vector3.Dot(info.Plane.Normal, info.Point) + info.Plane.D);
        Assert.True(residual < 0.05f, $"residual {residual}, plane {info.Plane}, point {info.Point}");
        Assert.Equal(Find(world, "pillar").Index, info.Object);
        // ReviewV4 №246 (#213): the outer flip alone (one primitive type, no role swap) turns
        // the normal at the falling box; D != 0 (pillar top z = 16) makes the sign visible.
        Assert.True(info.Plane.Normal.Z > 0.99f, $"normal {info.Plane.Normal}, plane {info.Plane}");
        Assert.True(info.Plane.D < 0, $"D {info.Plane.D}, plane {info.Plane}");

        // Контроль: пол (роли меняются дважды — перевороты сокращаются) содержал точку и раньше.
        var floor = Room(Probe("box", "0,0,50", Box + ",0,physobject,world"));
        var falling = Find(floor, "box");
        var floorInfo = CollisionInfo.Create();
        Assert.True(floor.Physics.IntersectState(-1, falling.Core.Physics, from, to, falling.Index, ref floorInfo));
        Assert.True(floorInfo.IsHit);
        var floorResidual = MathF.Abs(Vector3.Dot(floorInfo.Plane.Normal, floorInfo.Point) + floorInfo.Plane.D);
        Assert.True(floorResidual < 0.05f, $"residual {floorResidual}, plane {floorInfo.Plane}, point {floorInfo.Point}");
        // ReviewV4 №246 (#213): the double swap composes to the identity — the floor normal
        // still points at the falling box. Either missing flip turns it down and kills this.
        // (D is 0 on the z = 0 floor, so only the normal direction is asserted here.)
        Assert.True(floorInfo.Plane.Normal.Z > 0.99f, $"normal {floorInfo.Plane.Normal}, plane {floorInfo.Plane}");
    }

    [Fact]
    public void FlippedContactPlaneOnAWallContainsTheContactPoint()
    {
        // ReviewV4 №246 (#213): the same double role swap as the floor control above, but
        // against the room wall x = 100, whose plane has D != 0 - a flip that keeps D
        // (PhysicsWorld.Intersection.cs:487) leaves a plane missing the contact point.
        var world = Room(Probe("box", "0,0,50", Box + ",0,physobject,world"));
        var box = Find(world, "box");
        var from = Matrix4x4.CreateTranslation(0, 0, 50);
        // The move ends touching the wall (box half-width 8, wall x = 100).
        var touching = Matrix4x4.CreateTranslation(92, 0, 50);
        var info = CollisionInfo.Create();
        Assert.True(world.Physics.IntersectState(-1, box.Core.Physics, from, touching, box.Index, ref info));
        Assert.True(info.IsHit);
        var residual = MathF.Abs(Vector3.Dot(info.Plane.Normal, info.Point) + info.Plane.D);
        Assert.True(residual < 0.05f, $"residual {residual}, plane {info.Plane}, point {info.Point}");
        Assert.True(info.Plane.Normal.X < -0.99f, $"normal {info.Plane.Normal}, plane {info.Plane}");
        Assert.True(MathF.Abs(info.Plane.D - 100f) < 0.05f, $"D {info.Plane.D}, plane {info.Plane}");
    }

    [Fact]
    public void BoxEndingInSolidHitsWithoutSolidInMask()
    {
        // ReviewV2 №162: запасной случай бокса — центр в узле 0 попадает и без Solid в маске.
        // Бокс целиком под полом: граней не касается, info остаётся пустой.
        var model = new BspCollision(TestBsp.RoomWorld().Models[0]);
        var below = OrientedBox.FromRows(Matrix4x4.CreateTranslation(0, 0, -20), new Vector3(8, 8, 8));
        Assert.True(model.IntersectBox(ModelTransform.Identity, below, below, MediumFlags.Glass));
        var info = CollisionInfo.Create();
        Assert.True(model.IntersectBox(ModelTransform.Identity, below, below, MediumFlags.Glass, ref info));
        Assert.False(info.IsHit);
        var above = OrientedBox.FromRows(Matrix4x4.CreateTranslation(0, 0, 50), new Vector3(8, 8, 8));
        Assert.False(model.IntersectBox(ModelTransform.Identity, above, above, MediumFlags.Glass));
    }

    [Fact]
    public void SphereHitsAnOversizedFacePolygon()
    {
        // ReviewV4 №246 (E4-1): a face with more than 255 non-collinear vertices overflowed
        // the fixed 256 scratch in SphereNode; the scratch is sized to the data now.
        var model = new BspCollision(TestBsp.FanWorld(300).Models[0]);
        Assert.True(model.IntersectSphere(ModelTransform.Identity, new Vector3(0, 0, 5), 10, MediumFlags.Solid));
    }

    [Fact]
    public void StepUsesThePrimitiveShrunkInEventZero()
    {
        // ReviewV2 №163: ROTATION и MSD читаются после события 0. Бокс 8→2 в событии:
        // путь 5 при новом MSD 2 идёт медленным путём (подшаги 0.4+0.4+0.2 — три MovePosition),
        // при старом MSD 8 прошёл бы быстрым (один MovePosition). Слушатель считаетпостинги.
        var world = Room(
            Probe("box", "0,0,50", Box + ",0,physobject,world"),
            TestWorld.Node("probe", ("CLASSNAME", "Probe"), ("TARGETNAME", "ear"),
                ("ORIGIN", "2,0,50"), ("PHYSPRIM0", Box + ",0"),
                ("INTERSECTNOTIFY", "PHYSOBJECT")));
        var box = Find(world, "box");
        var ear = Find(world, "ear");
        box.Core.Velocity = new Vector3(5, 0, 0);
        box.AccelerationHook = () =>
        {
            var shrunk = box.Core.Physics;
            shrunk.SetPrimitive(PrimitiveType.Box, new Vector3(2, 2, 2));
            Assert.True(world.Physics.SetPhysics(box.Index, shrunk));
        };
        var parameters = default(MoveParameters);
        Assert.True(world.Physics.Move(box.Index, 1, ref parameters));
        Assert.Equal(5, world.WorldMatrix(box.Index).Translation.X, 3);
        Assert.Equal(3, ear.Messages.Count(message => message.Code == PhysicsMessages.Intersection));
    }

    [Fact]
    public void PointInSolidHitsWithoutSolidInMask()
    {
        // ReviewV2 №162: точка в узле 0 попадает и без Solid в маске; воздух — нет.
        var model = new BspCollision(TestBsp.RoomWorld().Models[0]);
        Assert.True(model.IntersectPoint(ModelTransform.Identity, new Vector3(0, 0, -20), MediumFlags.Glass));
        Assert.False(model.IntersectPoint(ModelTransform.Identity, new Vector3(0, 0, 50), MediumFlags.Glass));
        Assert.True(model.IntersectPoint(ModelTransform.Identity, new Vector3(0, 0, -20), MediumFlags.Solid));
    }

    [Fact]
    public void SettledContactsCarryNoImpactData()
    {
        // #158: a standing contact sends IMPACT every tick; without a reader the message
        // carries no CollisionInfo, so nothing is boxed per tick.
        var world = Room(Probe("box", "0,0,50", Box + ",0,physobject,world"));
        var box = Find(world, "box");
        box.Gravity = new Vector3(0, 0, -2);
        for (var tick = 0; tick < 12; tick++)
        {
            var parameters = default(MoveParameters);
            Assert.True(world.Physics.Move(box.Index, 1, ref parameters));
        }

        box.Messages.Clear();
        for (var tick = 0; tick < 5; tick++)
        {
            var parameters = default(MoveParameters);
            Assert.True(world.Physics.Move(box.Index, 1, ref parameters));
        }

        var impacts = box.Messages.Where(message => message.Code == PhysicsMessages.Impact).ToList();
        Assert.NotEmpty(impacts);
        Assert.All(impacts, impact => Assert.Null(impact.Data));
    }

    [Fact]
    public void ASlideableBoxRunsAlongAWall()
    {
        var world = Room(Probe("box", "80,0,50", Box + ",slideable,physobject,world"));
        var box = Find(world, "box");
        box.Core.Velocity = new Vector3(10, 10, 0);
        for (var tick = 0; tick < 5; tick++)
        {
            var parameters = default(MoveParameters);
            world.Physics.Move(box.Index, 1, ref parameters);
        }

        var at = world.WorldMatrix(box.Index).Translation;
        Assert.InRange(at.X, 91.5f, 92f);
        Assert.InRange(at.Y, 49.5f, 50.5f);
        Assert.Equal(new Vector3(0, 10, 0), box.Core.Velocity);
    }

    [Fact]
    public void APusherPushesAPushable()
    {
        var world = Room(
            Probe("pusher", "0,0,50", Box + ",pusher,physobject,world+physobject"),
            Probe("pushed", "20,0,50", Box + ",pushable,physobject,world+physobject"));
        var pusher = Find(world, "pusher");
        var pushed = Find(world, "pushed");
        for (var tick = 0; tick < 5; tick++)
        {
            pusher.Core.Velocity = new Vector3(4, 0, 0);
            var parameters = default(MoveParameters);
            world.Physics.Move(pusher.Index, 1, ref parameters);
        }

        Assert.Equal(20, world.WorldMatrix(pusher.Index).Translation.X, 2);
        Assert.InRange(world.WorldMatrix(pushed.Index).Translation.X, 36f, 36.2f);
        Assert.Contains((PhysicsEvent.Pushing, pushed.Index), pusher.Events);
        Assert.Contains((PhysicsEvent.Hit, pusher.Index), pushed.Events);

        // The pushed box got its push only for the step: its own velocity is back.
        Assert.Equal(Vector3.Zero, pushed.Core.Velocity);
    }

    [Fact]
    public void ABoxStepsUpOntoALowBox()
    {
        var world = Room(
            Probe("walker", "0,0,8.02", "BOX,8,8,8,0,0,0,slideable,physobject,world+physobject"),
            Probe("step", "30,0,6", "BOX,10,10,6,0,0,0,0,physobject,0"));
        var walker = Find(world, "walker");
        walker.Core.StepSize = 16;
        var climbed = 0f;
        for (var tick = 0; tick < 6; tick++)
        {
            walker.Core.Velocity = new Vector3(4, 0, 0);
            var parameters = default(MoveParameters);
            world.Physics.Move(walker.Index, 1, ref parameters);
            climbed += parameters.StepUp;
        }

        // On top of the 12-high step, and on over it. Coming down stops 0.01 of the 16-unit step
        // short, so the walker's bottom stays 0.16 above the top.
        var at = world.WorldMatrix(walker.Index).Translation;
        Assert.InRange(at.Z, 20.1f, 20.25f);
        Assert.True(at.X > 20, $"x = {at.X}");
        Assert.InRange(climbed, 12.05f, 12.25f);
    }

    [Fact]
    public void ABounceReflectsTheVelocityOfApproachAndAddsNothingOfWhatWasHit()
    {
        // B comes at A at 2, A goes at B at 4: they close at 6, so A leaves at 4 − 2·6 = −8. The
        // engine added B's −2 on top (Р15).
        var world = Room(
            Probe("a", "0,0,50", Box + ",0,physobject,physobject"),
            Probe("b", "30,0,50", Box + ",0,physobject,physobject"));
        var a = Find(world, "a");
        var b = Find(world, "b");
        a.Core.Elasticity = 1;
        a.Core.Velocity = new Vector3(4, 0, 0);
        b.Core.Velocity = new Vector3(-2, 0, 0);
        for (var tick = 0; tick < 6 && a.Core.Velocity.X > 0; tick++)
        {
            var parameters = default(MoveParameters);
            world.Physics.Move(a.Index, 1, ref parameters);
        }

        Assert.Equal(new Vector3(-8, 0, 0), a.Core.Velocity);
        Assert.Contains((PhysicsEvent.Bounced, 0), a.Events);
    }

    [Fact]
    public void AnObjectWithoutRotationTurnsByItsStepOnTheFastPath()
    {
        // 0.1 turns a tick for half a tick: 0.05 turns, where the engine's fast path turned a whole
        // tick's 0.1 (Р15). The slow path turned by the step already.
        var world = Room(Probe("spinner", "0,0,50", Box + ",0,physobject,0"));
        var spinner = Find(world, "spinner");
        world.Physics.SetRotationVelocity(spinner.Index, Vector3.UnitZ, 0.1f);
        var parameters = default(MoveParameters);
        Assert.True(world.Physics.Move(spinner.Index, 0.5f, ref parameters));
        var x = world.WorldMatrix(spinner.Index);
        Assert.Equal(0.05f * 2 * MathF.PI, MathF.Abs(MathF.Atan2(x.M12, x.M11)), 4);
    }

    [Fact]
    public void APointIsNotPutInsideAWall()
    {
        // A pillar of solid space in the room, x in [40, 60]. The engine checked a point without info
        // by the leaves only, which miss solid space, and let it in (Р15).
        var world = Level([TestBrush.Box(new Vector3(40, -20, 0), new Vector3(60, 20, 200))], Probe("dart", "0,0,50", "POINT,0,0,0,0,0,0,0,projectile,world"));
        var dart = Find(world, "dart");
        Assert.Equal(PrimitiveType.Point, dart.Core.Primitive);
        Assert.False(world.Physics.PlaceAt(dart.Index, new Vector3(50, 0, 50)));
        Assert.True(world.Physics.PlaceAt(dart.Index, new Vector3(20, 0, 50)));

        // A move without info through the pillar is refused too, by its face.
        var none = CollisionInfo.Create();
        Assert.False(world.Physics.MovePosition(-1, dart.Index, dart.Core.LocalMatrix, Matrix4x4.CreateTranslation(80, 0, 50), false, ref none));
        Assert.True(world.Physics.MovePosition(-1, dart.Index, dart.Core.LocalMatrix, Matrix4x4.CreateTranslation(30, 10, 50), false, ref none));
        Assert.Equal(new Vector3(30, 10, 50), world.WorldMatrix(dart.Index).Translation);

        // With info the pillar's face gives the contact.
        var info = CollisionInfo.Create();
        Assert.False(world.Physics.MovePosition(-1, dart.Index, dart.Core.LocalMatrix, Matrix4x4.CreateTranslation(80, 10, 50), true, ref info));
        Assert.True(info.IsHit);
        Assert.Equal(40, info.Point.X, 3);
        Assert.Equal(-1, info.Plane.Normal.X, 3);
    }

    [Fact]
    public void AStateChangesWithItsPositionWhereItFits()
    {
        // Slot 36: a character standing up is a taller box at the same feet; under a low ceiling it
        // stays as it was.
        var world = Level([TestBrush.Box(new Vector3(40, -20, 40), new Vector3(60, 20, 200))], Probe("man", "0,0,0.1", "BOX,13,13,16,0,0,16,offset,physobject,world"));
        var man = Find(world, "man");
        var standing = man.Core.Physics;
        standing.SetPrimitive(PrimitiveType.Box, new Vector3(13, 13, 28), new Vector3(0, 0, 28));
        Assert.True(world.Physics.SetPhysicsAt(man.Index, standing, new Vector3(0, 0, 0.1f)));
        Assert.Equal(28, man.Core.PrimitiveSizeZ);
        var bounds = world.Physics.Bounds(man.Index);
        Assert.Equal(-7.9f, bounds.Min.Z, 3);
        Assert.Equal(56.1f, bounds.Max.Z, 3);
        Assert.Equal(13, bounds.Max.X, 3);

        var crouching = standing;
        crouching.SetPrimitive(PrimitiveType.Box, new Vector3(13, 13, 16), new Vector3(0, 0, 16));
        Assert.True(world.Physics.SetPhysicsAt(man.Index, crouching, new Vector3(50, 0, 0.1f)));
        Assert.Equal(new Vector3(50, 0, 0.1f), world.WorldMatrix(man.Index).Translation);
        Assert.False(world.Physics.SetPhysicsAt(man.Index, standing, new Vector3(50, 0, 0.1f)));
        Assert.Equal(16, man.Core.PrimitiveSizeZ);
        Assert.True(world.Physics.SetPhysicsAt(man.Index, standing, new Vector3(0, 0, 0.1f)));
    }

    [Fact]
    public void AccelerateToGoesTheStepAlongTheDifference()
    {
        // Slot 49: z has no step, so its difference does not count; x and y go 0.2·√2 of the way.
        var world = Room(Probe("drag", "0,0,50", ""));
        var drag = Find(world, "drag");
        world.Physics.SetVelocity(drag.Index, new Vector3(10, 5, 3));
        world.Physics.AccelerateTo(drag.Index, Vector3.Zero, new Vector3(0.2f, 0.2f, 0));
        var k = 0.2f * MathF.Sqrt(2) / new Vector2(10, 5).Length();
        Assert.Equal(10 - (10 * k), drag.Core.Velocity.X, 5);
        Assert.Equal(5 - (5 * k), drag.Core.Velocity.Y, 5);
        Assert.Equal(3, drag.Core.Velocity.Z);

        // A step longer than the difference lands on the target.
        world.Physics.AccelerateTo(drag.Index, new Vector3(1, 2, 3), new Vector3(100, 100, 100));
        Assert.Equal(new Vector3(1, 2, 3), drag.Core.Velocity);
    }

    [Fact]
    public void MediaAtSeveralPointsMoveWithTheirCarrier()
    {
        // A pool x, y in [−50, 50], z in [0, 40]; the level's model moving at (1, 2, 0) carries it.
        var world = Level([TestBrush.Box(new Vector3(-50, -50, 0), new Vector3(50, 50, 40), TestBsp.Water)]);
        var spawn = Spawn(world).Index;
        Vector3[] points = [new(0, 0, 20), new(0, 0, 60), new(80, 0, 20)];
        var mediums = new MediumDescription[3];
        world.Physics.GetMediums(-1, points, mediums);
        Assert.Equal(MediumFlags.Liquid | MediumFlags.Visible, mediums[0].MediumFlags);
        Assert.Equal(MediumDescription.DefaultAir, mediums[1]);
        Assert.Equal(MediumDescription.DefaultAir, mediums[2]);

        world.Physics.SetVelocity(spawn, new Vector3(1, 2, 0));
        var selection = world.Physics.PushEmptySelection();
        try
        {
            world.Physics.Select(selection, spawn);
            world.Physics.GetMediums(selection, points, mediums);
        }
        finally
        {
            world.Physics.PopSelection();
        }

        Assert.Equal(new Vector3(1, 2, 0), mediums[0].Velocity);
        Assert.Equal(MediumDescription.DefaultAir, mediums[1]);

        // One point alone (slot 59) gives the medium without the carrier's velocity.
        Assert.Equal(Vector3.Zero, world.Physics.GetMedium(points[0], out var carrier).Velocity);
        Assert.Equal(spawn, carrier);
    }

    [Fact]
    public void TheClientCollidesWithTheCopiesWhereTheServerHoldsThem()
    {
        var files = TestWorld.Files();
        files.AddWorld("Synthetic.xw", TestBsp.Level(100, 200, [TestBrush.Box(new Vector3(40, -20, 0), new Vector3(60, 20, 200))]));
        using var harness = new Harness(1, level:
            [
                TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0")),
                Probe("crate", "0,0,10", Box + ",0,physobject,world"),
            ],
            files: files);
        harness.Load();
        var client = harness.Clients[0].World;
        var crate = Find(harness.World, "crate");
        var spawn = Spawn(harness.World).Index;

        // The level's walls and the crate's box, as the copies bring them.
        var info = CollisionInfo.Create();
        Assert.True(client.Physics.IntersectLine(new Vector3(0, 0, 100), new Vector3(0, 0, -10), CollisionFlags.None, CollisionFlags.World | CollisionFlags.PhysObject, MediumFlags.Solid, -1, true, ref info));
        Assert.Equal(crate.Index, info.Object);
        Assert.Equal(18, info.Point.Z, 3);
        var wall = CollisionInfo.Create();
        Assert.True(client.Physics.IntersectLine(new Vector3(0, 0, 50), new Vector3(90, 0, 50), CollisionFlags.None, CollisionFlags.World, MediumFlags.Solid, -1, true, ref wall));
        Assert.Equal(spawn, wall.Object);
        Assert.Equal(40, wall.Point.X, 3);

        // The server moves the crate; after the next update the client's physics has it there.
        Assert.True(harness.World.Physics.PlaceAt(crate.Index, new Vector3(-30, 0, 10)));
        harness.Frame();
        var moved = CollisionInfo.Create();
        Assert.True(client.Physics.IntersectLine(new Vector3(-30, 0, 100), new Vector3(-30, 0, -10), CollisionFlags.None, CollisionFlags.PhysObject, MediumFlags.Solid, -1, true, ref moved));
        Assert.Equal(crate.Index, moved.Object);
        var none = CollisionInfo.Create();
        Assert.False(client.Physics.IntersectLine(new Vector3(0, 0, 100), new Vector3(0, 0, 1), CollisionFlags.None, CollisionFlags.PhysObject, MediumFlags.Solid, -1, true, ref none));
    }

    [Fact]
    public void TouchingTellsBothSidesAtTheEndOfTheStep()
    {
        var world = Room(
            Probe("mover", "22,0,50", Box + ",0,physobject,world"),
            Probe("zone", "50,0,50", "BOX,16,16,16,0,0,0,0,trigger,0"));
        var mover = Find(world, "mover");
        var zone = Find(world, "zone");
        mover.IntersectNotify = CollisionFlags.Trigger;
        zone.IntersectNotify = CollisionFlags.PhysObject;
        mover.Core.Velocity = new Vector3(6, 0, 0);
        var parameters = default(MoveParameters);
        Assert.True(world.Physics.Move(mover.Index, 1, ref parameters));

        // Not blocking: the mover went all the way, and each side heard of the other once.
        Assert.Equal(28, world.WorldMatrix(mover.Index).Translation.X, 3);
        Assert.Single(mover.Messages, message => message.Code == PhysicsMessages.Intersection && message.Param0 == zone.Index && message.Sender == -1);
        Assert.Single(zone.Messages, message => message.Code == PhysicsMessages.Intersection && message.Param0 == mover.Index);
    }

    [Fact]
    public void PlacementIsRefusedWhereSomethingBlocks()
    {
        var world = Room(
            Probe("a", "0,0,50", Box + ",0,physobject,physobject"),
            Probe("b", "4,0,50", ""));
        var b = Find(world, "b");
        var box = PhysicsState.Default;
        box.SetPrimitive(PrimitiveType.Box, new Vector3(8));
        box.Collision = CollisionFlags.PhysObject;
        box.Intersection = CollisionFlags.PhysObject;
        Assert.False(world.Physics.SetPhysics(b.Index, box));
        Assert.Equal(PrimitiveType.None, b.Core.Primitive);

        Assert.True(world.Physics.PlaceAt(b.Index, new Vector3(40, 0, 50)));
        Assert.True(world.Physics.SetPhysics(b.Index, box));
        Assert.False(world.Physics.PlaceAt(b.Index, new Vector3(10, 0, 50)));
        Assert.Equal(new Vector3(40, 0, 50), world.WorldMatrix(b.Index).Translation);
    }

    [Fact]
    public void IntersectStateWithNoMoverSkipsTheDefaultExclusion()
    {
        // Slot 20 (GW:100B7DB0) drops a candidate excluding the mover with no "exclude >= 0"
        // guard, like the original: exclude -1 skips everyone excluded by default (-1),
        // characters included. The same character blocks a query of a real mover.
        var world = Room(
            Probe("mover", "0,0,50", Box + ",0,character,character"),
            Probe("blocker", "40,0,50", Box + ",0,character,character"));
        var mover = Find(world, "mover");
        var blocker = Find(world, "blocker");
        Assert.Equal(PrimitiveType.Box, blocker.Core.Physics.Primitive);
        Assert.Equal(CollisionFlags.Character, blocker.Core.Physics.Collision);
        Assert.Equal(CollisionFlags.Character, blocker.Core.Physics.Intersection);
        Assert.Equal(-1, blocker.Core.Physics.ExcludeObject);

        // The probes overlap only after the moves: the key state would not fit at creation,
        // and DisableHash hides the blocker only once it relinks (slot 50).
        world.Physics.DisableHash(blocker.Index);
        Assert.True(world.Physics.PlaceAt(blocker.Index, new Vector3(40, 0, 50)));
        Assert.True(world.Physics.PlaceAt(mover.Index, new Vector3(24.5f, 0, 50)));
        world.Physics.EnableHash(blocker.Index);

        var at = world.WorldMatrix(mover.Index);
        var probe = PhysicsState.Default;
        probe.SetPrimitive(PrimitiveType.Box, new Vector3(8));
        probe.Collision = CollisionFlags.Character;
        probe.Intersection = CollisionFlags.Character;

        var info = CollisionInfo.Create();
        Assert.False(world.Physics.IntersectState(-1, probe, at, at, -1, ref info));
        Assert.False(info.IsHit);

        Assert.True(world.Physics.IntersectState(-1, probe, at, at, mover.Index, ref info));
        Assert.True(info.IsHit);
        Assert.Equal(blocker.Index, info.Object);
    }

    [Fact]
    public void TheHashFindsObjectsByBoxAndMask()
    {
        var world = Room(Probe("a", "0,0,50", Box + ",0,physobject,world"));
        var a = Find(world, "a");
        var near = new Box3(new Vector3(-20, -20, 30), new Vector3(20, 20, 70));
        Assert.Contains(a.Index, Select(world, near, CollisionFlags.PhysObject));
        Assert.Contains(a.Index, Select(world, near, CollisionFlags.World));
        Assert.DoesNotContain(a.Index, Select(world, near, CollisionFlags.Trigger));

        world.Physics.PlaceAt(a.Index, new Vector3(60, 60, 50));
        Assert.DoesNotContain(a.Index, Select(world, near, CollisionFlags.PhysObject));

        world.Physics.DisableHash(a.Index);
        world.Physics.PlaceAt(a.Index, new Vector3(0, 0, 50));
        Assert.False(world.Physics.IsInHash(a.Index));
        Assert.DoesNotContain(a.Index, Select(world, near, CollisionFlags.PhysObject));
        world.Physics.EnableHash(a.Index);
        Assert.Contains(a.Index, Select(world, near, CollisionFlags.PhysObject));

        world.Destroy(a.Index);
        Assert.DoesNotContain(a.Index, Select(world, near, CollisionFlags.PhysObject));
    }

    [Fact]
    public void ChildrenFollowTheirParent()
    {
        var world = Room(Probe("parent", "0,0,50", ""), Probe("child", "10,0,50", ""));
        var parent = Find(world, "parent");
        var child = Find(world, "child");
        world.SetParent(child.Index, parent.Index);
        var turned = Matrix4x4.CreateRotationZ(MathF.PI / 2);
        turned.Translation = new Vector3(0, 0, 60);
        Assert.True(world.Physics.Place(parent.Index, turned));

        var at = world.WorldMatrix(child.Index).Translation;
        Assert.Equal(0, at.X, 3);
        Assert.Equal(10, at.Y, 3);
        Assert.Equal(60, at.Z, 3);
    }

    [Fact]
    public void MoveToEndsAtTheTargetMatrix()
    {
        var world = Room(Probe("platform", "0,0,50", ""));
        var platform = Find(world, "platform");
        var random = new Random(5);
        for (var i = 0; i < 20; i++)
        {
            var from = RandomMatrix(random);
            var to = RandomMatrix(random);
            Assert.True(world.Physics.Place(platform.Index, from));
            var parameters = default(MoveParameters);
            Assert.True(world.Physics.MoveTo(platform.Index, to, ref parameters));

            var reached = platform.Core.LocalMatrix;
            for (var e = 0; e < 16; e++)
            {
                Assert.Equal(to[e / 4, e % 4], reached[e / 4, e % 4], 3);
            }

            Assert.Equal(to.Translation - from.Translation, platform.Core.Velocity);
        }
    }

    [Fact]
    public void EngineRotationsAreTheTransposeOfTheLibrarys()
    {
        var axis = Vector3.Normalize(new Vector3(1, 2, 3));
        var engine = PhysicsWorld.AxisTurns(axis, 0.1f);
        var library = Matrix4x4.CreateFromAxisAngle(axis, -0.2f * MathF.PI);
        for (var e = 0; e < 16; e++)
        {
            Assert.Equal(library[e / 4, e % 4], engine[e / 4, e % 4], 5);
        }

        // Its quaternion gives the axis and the angle back.
        var q = PhysicsWorld.EngineQuaternion(engine);
        Assert.Equal(0.1f, 2 * MathF.Acos(q.W) / (2 * MathF.PI), 5);
        Assert.Equal(axis.X, q.X / MathF.Sin(0.1f * MathF.PI), 4);
    }

    [Fact]
    public void TracesStopAtTheWorldOnlyWhenTheyAskForIt()
    {
        var world = Room();
        var spawn = Spawn(world).Index;
        var info = CollisionInfo.Create();
        Assert.True(world.Physics.IntersectLine(new Vector3(0, 0, 50), new Vector3(0, 0, -50), CollisionFlags.None, CollisionFlags.World, MediumFlags.Solid, -1, true, ref info));
        Assert.Equal(spawn, info.Object);
        Assert.Equal(0, info.Point.Z, 3);
        Assert.Equal(0.5f, info.Time, 3);

        var none = CollisionInfo.Create();
        Assert.False(world.Physics.IntersectLine(new Vector3(0, 0, 50), new Vector3(0, 0, -50), CollisionFlags.None, CollisionFlags.Character, MediumFlags.Solid, -1, true, ref none));
        Assert.False(world.Physics.IntersectLine(new Vector3(0, 0, 50), new Vector3(0, 0, -50), CollisionFlags.None, CollisionFlags.World, MediumFlags.Solid, spawn, false, ref none));
    }

    [Fact]
    public void TracesRefuseSegmentsWhoseCoordinatesAddUpToMoreThanAMillion()
    {
        var world = Room();
        var spawn = Spawn(world).Index;
        var from = new Vector3(0, 0, 50);
        var atLimit = new Vector3(0, 0, -999_950);
        var beyond = new Vector3(0, 0, -999_951);

        // 50 + 999 950 is the limit itself: the floor is hit. One more and slot 62 meets nothing.
        var info = CollisionInfo.Create();
        Assert.True(world.Physics.IntersectLine(from, atLimit, CollisionFlags.None, CollisionFlags.World, MediumFlags.Solid, -1, true, ref info));
        Assert.Equal(spawn, info.Object);
        Assert.False(world.Physics.IntersectLine(from, beyond, CollisionFlags.None, CollisionFlags.World, MediumFlags.Solid, -1, true, ref info));
        Assert.False(info.IsHit);
        Assert.False(world.Physics.IntersectLine(from, beyond, CollisionFlags.None, CollisionFlags.World, MediumFlags.Solid, -1, false, ref info));

        // Slot 63 alike.
        var selection = world.Physics.PushEmptySelection();
        try
        {
            world.Physics.Select(selection, spawn);
            var selected = CollisionInfo.Create();
            Assert.True(world.Physics.IntersectSelectionLine(selection, from, atLimit, CollisionFlags.None, CollisionFlags.World, MediumFlags.Solid, true, ref selected));
            Assert.Equal(spawn, selected.Object);
            Assert.False(world.Physics.IntersectSelectionLine(selection, from, beyond, CollisionFlags.None, CollisionFlags.World, MediumFlags.Solid, true, ref selected));
            Assert.False(selected.IsHit);
            Assert.False(world.Physics.IntersectSelectionLine(selection, from, beyond, CollisionFlags.None, CollisionFlags.World, MediumFlags.Solid, false, ref selected));
        }
        finally
        {
            world.Physics.PopSelection();
        }
    }

    [Fact]
    public void TracesHandTheirModeToTheClassesOfTheObjects()
    {
        var world = Room(Probe("target", "0,0,50", Box + ",0,physobject,0"));
        var target = Find(world, "target");
        var from = new Vector3(0, 0, 100);
        var to = new Vector3(0, 0, 20);

        // With info the class gets the trace's mode (bits 2–7 of the caller's CCollisionInfo), and the
        // contact taken over keeps it, though the base answered with an info of its own.
        var info = CollisionInfo.Create() with { TraceMode = 2 };
        Assert.True(world.Physics.IntersectLine(from, to, CollisionFlags.None, CollisionFlags.PhysObject, MediumFlags.Solid, -1, true, ref info));
        Assert.Equal(target.Index, info.Object);
        Assert.Equal(58, info.Point.Z, 3);
        Assert.Equal(2, info.TraceMode);

        var selection = world.Physics.PushEmptySelection();
        try
        {
            world.Physics.Select(selection, target.Index);
            var selected = CollisionInfo.Create() with { TraceMode = 1 };
            Assert.True(world.Physics.IntersectSelectionLine(selection, from, to, CollisionFlags.None, CollisionFlags.PhysObject, MediumFlags.Solid, true, ref selected));
            Assert.Equal(1, selected.TraceMode);
        }
        finally
        {
            world.Physics.PopSelection();
        }

        // Without info the class gets none, so no mode either; plain traces are mode 0.
        var none = CollisionInfo.Create() with { TraceMode = 2 };
        Assert.True(world.Physics.IntersectLine(from, to, CollisionFlags.None, CollisionFlags.PhysObject, MediumFlags.Solid, -1, false, ref none));
        var plain = CollisionInfo.Create();
        Assert.True(world.Physics.IntersectObjectLine(target.Index, from, to, CollisionFlags.None, CollisionFlags.PhysObject, MediumFlags.Solid, true, ref plain));
        Assert.Equal(target.Index, plain.Object);
        Assert.Equal([2, 1, 0, 0], target.TraceModes);
    }

    [Fact]
    public void ThePrimitiveOffsetTurnsWithTheObjectOnlyWithRotation()
    {
        // Boxes of half extents 16, 4, 8 placed 32 along X from their objects, the objects turned a
        // quarter about Z: each box turns with its object (its long side along Y), its offset only
        // with ROTATION (GameClasses.dll 10038D50).
        var world = Room(
            Probe("still", "0,-60,50", "BOX,16,4,8,32,0,0,offset,physobject,0"),
            Probe("turning", "-50,20,50", "BOX,16,4,8,32,0,0,rotation+offset,physobject,0"));
        var still = Find(world, "still");
        var turning = Find(world, "turning");
        foreach (var probe in new[] { still, turning })
        {
            var turned = Matrix4x4.CreateRotationZ(MathF.PI / 2);
            turned.Translation = world.WorldMatrix(probe.Index).Translation;
            Assert.True(world.Physics.Place(probe.Index, turned));
        }

        bool Hits(ProbeObject probe, float x, float y)
        {
            var info = CollisionInfo.Create();
            return world.Physics.IntersectObjectLine(probe.Index, new Vector3(x, y, 100), new Vector3(x, y, 20), CollisionFlags.None, CollisionFlags.PhysObject, MediumFlags.Solid, true, ref info);
        }

        Assert.True(Hits(still, 32, -60));
        Assert.True(Hits(still, 32, -74));
        Assert.False(Hits(still, 44, -60));
        Assert.False(Hits(still, 0, -28));

        Assert.True(Hits(turning, -50, 52));
        Assert.True(Hits(turning, -50, 66));
        Assert.False(Hits(turning, -18, 20));

        // A trace of the world finds it too, where the hash box — the offset box, unturned — lets the
        // segment through.
        var found = CollisionInfo.Create();
        Assert.True(world.Physics.IntersectLine(new Vector3(32, -58, 100), new Vector3(32, -58, 20), CollisionFlags.None, CollisionFlags.PhysObject, MediumFlags.Solid, -1, true, ref found));
        Assert.Equal(still.Index, found.Object);
        Assert.Equal(58, found.Point.Z, 3);
        Assert.Equal(0.525f, found.Time, 3);
    }

    [Fact]
    public void MediaComeFromTheWorldModelAndAirStaysTheDefault()
    {
        var world = Room(glassAt: 50);
        var spawn = Spawn(world).Index;
        var air = world.Physics.GetMedium(new Vector3(0, 0, 50), out var carrier);
        Assert.Equal(MediumDescription.DefaultAir, air);
        Assert.Equal(-1, carrier);

        var glass = world.Physics.GetMedium(new Vector3(0, 80, 50), out carrier);
        Assert.Equal(MediumFlags.Glass | MediumFlags.Visible, glass.MediumFlags);
        Assert.Equal(spawn, carrier);
    }

    [Fact]
    public void TheDefaultAirIsTheMediumTheWorldBuilds()
    {
        // Slot 59 starts from a constructed medium (10110430: fog plane 0, fog resolution 128) that
        // 101107C0 turns into air with the fog plane (1, 0, 0, 0).
        var expected = new MediumDescription(
            Flags: (uint)(MediumFlags.Air | MediumFlags.Visible | MediumFlags.Navigation),
            CsgPriority: 0,
            Density: 0.001f,
            Thickness: 0.02f,
            Color: 0xFFFFFFFF,
            Velocity: Vector3.Zero,
            RotationPivot: Vector3.Zero,
            RotationAxis: Vector3.Zero,
            Rotation: 0,
            FogPlane: new Vector4(1, 0, 0, 0),
            FogDensity: 1,
            FogAttenuation: 0,
            FogColor: 0xFFFFFFFF,
            FogResolution: 128,
            User1: 0,
            User2: 0);
        Assert.Equal(expected, MediumDescription.DefaultAir);
        Assert.Equal(0x8300u, MediumDescription.DefaultAir.Flags);
        Assert.Equal(0x3A83126Fu, BitConverter.SingleToUInt32Bits(MediumDescription.DefaultAir.Density));
        Assert.Equal(0x3CA3D70Au, BitConverter.SingleToUInt32Bits(MediumDescription.DefaultAir.Thickness));
    }

    /// <summary>The room world with worldspawn and the objects; the game object is a probe when asked.</summary>
    internal static ServerWorld Room(params RegistryNode[] objects) => Room(null, objects);

    internal static ServerWorld Room(float? glassAt, params RegistryNode[] objects) => Room(glassAt, "GameCampaign", objects);

    internal static ServerWorld Room(float? glassAt, string gameClass, params RegistryNode[] objects) =>
        RoomOf(TestBsp.RoomWorld(glassAt: glassAt), gameClass, objects);

    /// <summary>The room of <see cref="TestBsp.Level"/> with its brushes, worldspawn and the objects.</summary>
    internal static ServerWorld Level(TestBrush[] brushes, params RegistryNode[] objects) =>
        RoomOf(TestBsp.Level(100, 200, brushes), "GameCampaign", objects);

    /// <summary>A world file of its own as "Physics", worldspawn and the objects.</summary>
    internal static ServerWorld RoomOf(Formats.Worlds.World file, string gameClass, params RegistryNode[] objects)
    {
        var files = TestWorld.Files();
        files.AddWorld("Physics.xw", file);
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false, GameClass = gameClass });
        world.ChangeWorld("Physics", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0")), .. objects]);
        return world;
    }

    /// <summary>A probe with a name, a place and, unless empty, a PHYSPRIM0.</summary>
    internal static RegistryNode Probe(string name, string origin, string primitive) => primitive.Length == 0
        ? TestWorld.Node("probe", ("CLASSNAME", "Probe"), ("TARGETNAME", name), ("ORIGIN", origin))
        : TestWorld.Node("probe", ("CLASSNAME", "Probe"), ("TARGETNAME", name), ("ORIGIN", origin), ("PHYSPRIM0", primitive));

    internal static ProbeObject Find(ServerWorld world, string name) => (ProbeObject)world.FindAll(name).Single();

    private static ServerObject Spawn(ServerWorld world) => world.Objects.Single(obj => obj.ClassName.Equals("WORLDSPAWN", StringComparison.OrdinalIgnoreCase));

    private static List<int> Select(ServerWorld world, Box3 box, CollisionFlags mask)
    {
        var selection = world.Physics.PushEmptySelection();
        try
        {
            world.Physics.SelectBox(selection, box, mask);
            return [.. world.Physics.GetSelection(selection)];
        }
        finally
        {
            world.Physics.PopSelection();
        }
    }

    private static Matrix4x4 RandomMatrix(Random random)
    {
        var axis = Vector3.Normalize(new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f));
        var matrix = Matrix4x4.CreateFromAxisAngle(axis, (random.NextSingle() * 2 * MathF.PI) - MathF.PI);
        matrix.Translation = new Vector3(random.Next(-20, 20), random.Next(-20, 20), random.Next(30, 70));
        return matrix;
    }
}
