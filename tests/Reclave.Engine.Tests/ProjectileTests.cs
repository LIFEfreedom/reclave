using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Formats.Worlds;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class ProjectileTests
{
    [Theory]
    [InlineData(0.1f, 0, 0)]
    [InlineData(0, -0.1f, 0)]
    [InlineData(0, 0, 0.75f)]
    [InlineData(0.1f, 0.2f, 0.3f)]
    [InlineData(-0.15f, 0.25f, -0.35f)]
    [InlineData(0.5f, 0, 0)]
    [InlineData(0, 0.5f, 0)]
    [InlineData(0, 0, 0.5f)]
    public void RotationVelocityComposesEulerTurnsInZYXOrder(float x, float y, float z)
    {
        var world = World();
        var index = world.Create(Node("Bouncer", ("VELOCITY", "0"),
            ("ROTVELOCITY", FormattableString.Invariant($"{x},{y},{z}")),
            ("PHYSPRIM0", "BOX,1,1,1,0,0,0,,PROJECTILE,0")));
        var core = world[index]!.Core;
        var expected = Matrix4x4.CreateRotationZ(-z * MathF.Tau)
            * Matrix4x4.CreateRotationY(-y * MathF.Tau) * Matrix4x4.CreateRotationX(-x * MathF.Tau);

        Assert.InRange(MathF.Abs(core.RotationAxis.Length() - 1), 0, 1e-5f);
        AssertFrame(PhysicsWorld.VelocityMatrix(core, 1), Vector3.Zero,
            new(expected.M11, expected.M12, expected.M13), new(expected.M21, expected.M22, expected.M23),
            new(expected.M31, expected.M32, expected.M33));
        if (z == 0.75f) Assert.Equal(0.25f, core.RotationSpeed, 5);

        var initial = Matrix4x4.CreateRotationY(0.4f);
        Assert.True(world.Physics.Place(index, initial));
        var parameters = default(MoveParameters);
        Assert.True(world.Physics.Move(index, 0.5f, ref parameters));
        var half = initial * PhysicsWorld.AxisTurns(core.RotationAxis, core.RotationSpeed * 0.5f);
        AssertFrame(world.WorldMatrix(index), Vector3.Zero,
            new(half.M11, half.M12, half.M13), new(half.M21, half.M22, half.M23), new(half.M31, half.M32, half.M33));
    }

    [Theory]
    [InlineData("0.00001,0,0", true)]
    [InlineData("0.0002,0,0", true)]
    [InlineData("1,0,0", true)]
    [InlineData("0,0,0", false)]
    public void RotationVelocityUsesTheOriginalQuaternionZeroThreshold(string angles, bool converted)
    {
        var world = World();
        var index = world.Create(Node("Tracer", ("ROTVELOCITY", angles)));

        Assert.Equal(0, world[index]!.Core.RotationSpeed);
        Assert.Equal(converted ? Vector3.UnitX : Vector3.Zero, world[index]!.Core.RotationAxis);
    }

    [Fact]
    public void SurfaceBombWithRejectedPrimitiveStillExplodesOnTimeout()
    {
        var world = World();
        Obstacle(world);
        var messages = new List<string>();
        world.Log = messages.Add;
        var index = world.Create(Node("Bomb", ("VELOCITY", "0"), ("DURATION", "0.05"),
            ("FLAGS", "NODESTROY+NOATTACH+NODAMAGEONIMPACT+EXPLODEONTIMEOUT"), ("EXPLOSION", "Explosion"),
            ("PHYSPRIM0", "SPHERE,3,0,0,0,0,0,PHYSMOVEMENT,PROJECTILE,WORLD+PHYSMODEL+PHYSOBJECT")),
            Matrix4x4.CreateTranslation(9, 0, 0));
        var bomb = Assert.IsType<BouncerObject>(world[index]);
        Assert.Equal(PrimitiveType.None, bomb.Core.Physics.Primitive);
        Assert.Null(bomb.Passport);
        Assert.Single(messages, message => message.Contains("unable to set the physics state", StringComparison.Ordinal));

        world.Simulate();
        world.Simulate();

        Assert.Null(world[index]);
        Assert.Single(world.Objects.OfType<ExplosionObject>());
    }

    [Fact]
    public void PhysicalBombCanStartInsideItsExplicitlyExcludedOwner()
    {
        var world = World();
        var owner = Obstacle(world, "0,0,0");
        var index = world.Create(Node("Bomb",
            ("PHYSPRIM0", "BOX,8,8,8,0,0,0,PHYSMOVEMENT,PROJECTILE,WORLD+PHYSMODEL+PHYSOBJECT,EXCLUDEOWNER")),
            owner: owner);

        var bomb = Assert.IsType<BouncerObject>(world[index]);
        Assert.Equal(PrimitiveType.Box, bomb.Core.Physics.Primitive);
        Assert.Equal(owner, bomb.Core.Physics.ExcludeObject);
    }

    [Fact]
    public void PhysicalProjectileKeepsItsPrimitiveMasksInsteadOfTheTraceMask()
    {
        var world = World();
        var owner = Obstacle(world, "-20,0,0");
        var index = world.Create(Node("Bomb", ("COLLISIONOBJECTS", "CHARACTER"),
            ("PHYSPRIM0", "BOX,8,8,8,0,0,0,PHYSMOVEMENT,PROJECTILE,WORLD+PHYSMODEL+PHYSOBJECT")),
            owner: owner);

        var state = world[index]!.Core.Physics;
        Assert.Equal(CollisionFlags.World | CollisionFlags.PhysModel | CollisionFlags.PhysObject, state.Intersection);
        Assert.Equal(-1, state.ExcludeObject);
        Assert.Equal(CollisionFlags.Projectile, state.Collision);
        Assert.Equal(PhysicsFlags.PhysMovement, state.Flags);
    }

    [Theory]
    [InlineData("characters", "CHARACTER", true)]
    [InlineData("characters+world", "CHARACTER", true)]
    [InlineData("world", "PHYSMODEL", true)]
    [InlineData("world", "PHYSOBJECT", true)]
    [InlineData("world", "CHARACTER", false)]
    [InlineData("all", "TRIGGER", true)]
    [InlineData("all+notcharacters", "CHARACTER", false)]
    [InlineData("0x20", "CHARACTER", true)]
    [InlineData("0", "CHARACTER", true)]
    public void TracerUnderstandsTheObjectMasksUsedByOriginalTemplates(string mask, string collision, bool hits)
    {
        var world = World();
        world.Create(TestWorld.Node("target", ("CLASSNAME", "Probe"), ("ORIGIN", "10,0,0"),
            ("PHYSPRIM0", $"BOX,1,10,10,0,0,0,,{collision},0")));
        var tracer = Assert.IsType<TracerObject>(world[world.Create(Node("Tracer", ("VELOCITY", "20"),
            ("COLLISIONOBJECTS", mask), ("EXPLOSION", "Explosion")))]);

        world.Simulate();

        Assert.Equal(hits, tracer.IsDestroyed);
        Assert.Equal(hits ? 1 : 0, world.Objects.OfType<ExplosionObject>().Count());
    }

    [Theory]
    [InlineData("characters", "CHARACTER", true)]
    [InlineData("characters", "PHYSMODEL", false)]
    [InlineData("all+notcharacters", "CHARACTER", false)]
    [InlineData("all", "PHYSMODEL", true)]
    public void AttachmentMaskUsesOriginalKeywordsAndFiltersTheImpact(string mask, string collision, bool attaches)
    {
        var world = World();
        world.Create(TestWorld.Node("target", ("CLASSNAME", "Probe"), ("ORIGIN", "10,0,0"),
            ("PHYSPRIM0", $"BOX,1,10,10,0,0,0,,{collision},0")));
        world.Create(Node("Tracer", ("VELOCITY", "20"), ("ATTACHCLASS", "Ext_Model"), ("ATTACHONOBJECTS", mask)));

        world.Simulate();

        Assert.Equal(attaches ? 1 : 0, world.Objects.OfType<ExtModelObject>().Count());
    }

    [Theory]
    [InlineData(false, "CHARACTER")]
    [InlineData(true, "CHARACTER")]
    [InlineData(false, "TRIGGER")]
    [InlineData(true, "TRIGGER")]
    public void BouncerAbsorbsTheCharactersAndTriggersNamedInOriginalMasks(bool physical, string collision)
    {
        var world = World();
        world.Create(TestWorld.Node("target", ("CLASSNAME", "Probe"), ("ORIGIN", "10,0,0"),
            ("PHYSPRIM0", $"BOX,1,10,10,0,0,0,,{collision},0")));
        var keys = Node("Bouncer", ("VELOCITY", "20"), ("COLLISIONOBJECTS", "0x420"),
            ("ABSORBINGOBJECTS", "characters+triggers"), ("BOUNCE_ALIGNMENTLIMIT", "2"), ("EXPLOSION", "Explosion"));
        if (physical) keys.SetValue("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,CHARACTER+TRIGGER");
        var bouncer = Assert.IsType<BouncerObject>(world[world.Create(keys)]);

        world.Simulate();

        Assert.True(bouncer.IsDestroyed);
        Assert.Single(world.Objects.OfType<ExplosionObject>());
    }

    [Fact]
    public void HomingWithoutAPrimitiveTracesMovesAndHitsTheObstacle()
    {
        var world = World();
        Obstacle(world);
        var index = world.Create(Node("Homing", ("VELOCITY", "5"), ("EXPLOSION", "Explosion")));

        world.Simulate();
        Assert.Equal(new Vector3(5, 0, 0), world.WorldMatrix(index).Translation);
        world.Simulate();

        Assert.Null(world[index]);
        Assert.Single(world.Objects.OfType<ExplosionObject>());
    }

    [Fact]
    public void HomingWithInvertedVelocityRangePinsToMaxInsteadOfThrowing()
    {
        // ReviewV2 #139: MINVELOCITY over MAXVELOCITY must not throw; the floor pins first, so the ceiling wins.
        var world = World();
        var target = Character(world, "100,40,1");
        var index = world.Create(Node("Homing", ("VELOCITY", "5"), ("MINVELOCITY", "30"), ("MAXVELOCITY", "10")),
            Matrix4x4.Identity, data: new EffectPassport { Target = world.Reference(target.Index) });

        world.Simulate();

        var homing = Assert.IsType<HomingObject>(world[index]);
        Assert.Equal(target.Index, homing.HomingTarget);
        var moved = world.WorldMatrix(index).Translation.Length();
        Assert.True(moved > 9.9 && moved < 10.1, $"Pinned speed should move 10, moved {moved}.");
    }

    [Fact]
    public void ProjectileExplosionDoesNotInheritTheWeaponPassport()
    {
        var world = World();
        Obstacle(world);
        world.Create(Node("Tracer", ("VELOCITY", "20"), ("EXPLOSION", "Explosion")),
            data: new EffectPassport { WeaponDamage = 100 });

        world.Simulate();

        var explosion = Assert.Single(world.Objects.OfType<ExplosionObject>());
        Assert.Null(explosion.Passport);
        Assert.Equal(0, explosion.Damage.Amount);
    }

    public static TheoryData<int, Vector3, Vector3, Vector3, Vector3> AlignedExplosionFrames => new()
    {
        { 0, -Vector3.UnitX, -Vector3.UnitX, new(0, 0.70710678f, 0.70710678f), new(0, 0.70710678f, -0.70710678f) },
        { 0, Vector3.UnitY, Vector3.UnitY, Vector3.UnitX, -Vector3.UnitZ },
        { 0, new(0.28f, 0.96f, 0), new(0.28f, 0.96f, 0), new(0.96f, -0.28f, 0), -Vector3.UnitZ },
        { 0, new(0.6f, 0.8f, 0), new(0.6f, 0.8f, 0), new(-0.4115966f, 0.30869746f, 0.85749293f), new(0.68599434f, -0.51449576f, 0.51449576f) },
        { 1, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitX, -Vector3.UnitY },
        { 1, Vector3.UnitY, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ },
        { 1, new(0.96f, 0.28f, 0), Vector3.UnitZ, new(0.96f, 0.28f, 0), new(-0.28f, 0.96f, 0) },
        { 1, new(0.6f, 0.8f, 0), new(0.8f, -0.6f, 0), new(0.6f, 0.8f, 0), Vector3.UnitZ },
        { 2, Vector3.UnitY, Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY },
        { 2, Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitX, Vector3.UnitZ },
        { 2, new(0.28f, 0, 0.96f), Vector3.UnitY, new(-0.96f, 0, 0.28f), new(0.28f, 0, 0.96f) },
        { 2, new(0, 0.6f, 0.8f), Vector3.UnitX, new(0, 0.8f, -0.6f), new(0, 0.6f, 0.8f) },
    };

    [Theory]
    [MemberData(nameof(AlignedExplosionFrames))]
    public void AlignedExplosionUsesTheOriginalFrameAndFiveUnitNormalOffset(
        int axis, Vector3 normal, Vector3 x, Vector3 y, Vector3 z)
    {
        var world = World();
        var owner = Obstacle(world, "-100,0,0");
        var shot = world.Create(Node(("EXPLOSION", "Explosion"), ("EXPLOSIONTYPE", "aligned"),
            ("EXPLOSIONALIGNAXIS", axis.ToString()), ("DESTROYDELAY", "0.2")), owner: owner);
        var point = new Vector3(40, 50, 60);
        var hit = CollisionInfo.Create() with { IsHit = true, Point = point, Plane = new Plane(normal, 0) };

        world.Send(shot, new ObjectMessage(PhysicsMessages.Impact, Data: hit));

        var explosion = Assert.Single(world.Objects.OfType<ExplosionObject>());
        Assert.Equal(owner, explosion.Owner);
        Assert.Null(explosion.Passport);
        AssertFrame(world.WorldMatrix(explosion.Index), point + normal * 5, x, y, z);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReflectedExplosionReflectsTheModelAxisInsteadOfTheVelocity(bool numericType)
    {
        var world = World();
        var matrix = Matrix4x4.CreateRotationZ(MathF.Atan2(4, 3));
        var shot = world.Create(ObjectPlacement.WithMatrix(Node(("EXPLOSION", "Explosion"),
            ("EXPLOSIONTYPE", numericType ? "0" : "reflected"), ("DESTROYDELAY", "0.2")), matrix));
        world.Physics.SetVelocity(shot, new Vector3(10, 0, -3));
        var point = new Vector3(40, 50, 60);
        var hit = CollisionInfo.Create() with { IsHit = true, Point = point, Plane = new Plane(-Vector3.UnitX, 0) };

        world.Send(shot, new ObjectMessage(PhysicsMessages.Impact, Data: hit));

        var explosion = Assert.Single(world.Objects.OfType<ExplosionObject>());
        AssertFrame(world.WorldMatrix(explosion.Index), point - Vector3.UnitX,
            new(-0.6f, 0.8f, 0), new(-0.8f, -0.6f, 0), Vector3.UnitZ);
    }

    [Theory]
    [InlineData("aligned")]
    [InlineData("reflected")]
    public void ExplosionWithAnEmptyCollisionUsesIdentityOrientation(string type)
    {
        var world = World();
        var shot = world.Create(ObjectPlacement.WithMatrix(Node(("EXPLOSION", "Explosion"), ("EXPLOSIONTYPE", type),
            ("EXPLOSIONALIGNAXIS", "2"), ("DESTROYDELAY", "0.2")), Matrix4x4.CreateRotationZ(1)));
        world.Physics.SetVelocity(shot, new Vector3(2, 3, 4));
        var point = new Vector3(40, 50, 60);
        var hit = CollisionInfo.Create() with { Point = point, Plane = new Plane(Vector3.UnitY, 0) };

        world.Send(shot, new ObjectMessage(PhysicsMessages.Impact, Data: hit));

        var explosion = Assert.Single(world.Objects.OfType<ExplosionObject>());
        AssertFrame(world.WorldMatrix(explosion.Index), point, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
    }

    [Theory]
    [InlineData("aligned")]
    [InlineData("reflected")]
    public void TimeoutExplosionUsesIdentityOrientationAndNotTheTimeoutEffectOffset(string type)
    {
        var world = World();
        var point = new Vector3(40, 50, 60);
        var matrix = Matrix4x4.CreateRotationZ(1);
        matrix.Translation = point;
        var shot = world.Create(ObjectPlacement.WithMatrix(Node(("DURATION", "0.05"), ("FLAGS", "EXPLODEONTIMEOUT"),
            ("EXPLOSION", "Explosion"), ("EXPLOSIONTYPE", type), ("EXPLOSIONALIGNAXIS", "2"),
            ("TIMEOUT_EFFECT", "Ext_Model,3,2")), matrix));
        world.Physics.SetVelocity(shot, new Vector3(2, 3, 4));

        world.Simulate();
        world.Simulate();

        var explosion = Assert.Single(world.Objects.OfType<ExplosionObject>());
        AssertFrame(world.WorldMatrix(explosion.Index), point, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        var effect = Assert.Single(world.Objects, obj => obj.GetType() == typeof(ExtModelObject));
        Assert.Equal(point + new Vector3(6, 9, 12), world.WorldMatrix(effect.Index).Translation);
        Assert.Equal(new Vector3(4, 6, 8), effect.Core.Velocity);
    }

    [Theory]
    [InlineData("aligned")]
    [InlineData("reflected")]
    public void PhysicalBouncerExplosionHasIdentityOrientationAtTheProjectilePosition(string type)
    {
        var world = World();
        Obstacle(world);
        var shot = world.Create(ObjectPlacement.WithMatrix(Node("Bouncer", ("ABSORBINGOBJECTS", "world"),
            ("EXPLOSION", "Explosion"), ("EXPLOSIONTYPE", type), ("DESTROYDELAY", "0.2"),
            ("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,PHYSMODEL")), Matrix4x4.CreateRotationZ(1)));
        world.Physics.SetVelocity(shot, new Vector3(20, 4, 0));

        world.Simulate();

        var explosion = Assert.Single(world.Objects.OfType<ExplosionObject>());
        AssertFrame(world.WorldMatrix(explosion.Index), world.WorldMatrix(shot).Translation,
            Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
    }

    [Theory]
    [InlineData("Tracer", "aligned")]
    [InlineData("Tracer", "reflected")]
    [InlineData("Instant", "aligned")]
    [InlineData("Instant", "reflected")]
    public void TracedExplosionUsesTheHitPointAndNotInstantMoveOut(string className, string type)
    {
        var world = World();
        Obstacle(world);
        world.Create(Node(className, ("VELOCITY", "20"), ("EXPLOSION", "Explosion"),
            ("EXPLOSIONTYPE", type), ("MOVEOUT", "3")));
        if (className != "Instant") world.Simulate();

        var explosion = Assert.Single(world.Objects.OfType<ExplosionObject>());
        if (type == "aligned")
        {
            AssertFrame(world.WorldMatrix(explosion.Index), new(4, 0, 0), -Vector3.UnitX,
                new(0, 0.70710678f, 0.70710678f), new(0, 0.70710678f, -0.70710678f));
        }
        else
        {
            AssertFrame(world.WorldMatrix(explosion.Index), new(8, 0, 0), -Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ);
        }
    }

    [Theory]
    [InlineData("Tracer", false)]
    [InlineData("Tracer", true)]
    [InlineData("BurstArrow", false)]
    [InlineData("BurstArrow", true)]
    [InlineData("Bouncer", false)]
    [InlineData("Bouncer", true)]
    [InlineData("Homing", false)]
    [InlineData("Homing", true)]
    [InlineData("Projectile", false)]
    public void DirectImpactDamageUsesTheModelAxisAndCollisionNormal(string className, bool noDestroy)
    {
        var world = World();
        var obstacle = Assert.IsType<ProbeObject>(world[Obstacle(world)]);
        var owner = Obstacle(world, "-100,0,0");
        var keys = Node(className, ("FLAGS", noDestroy ? "NODESTROY" : ""), ("ABSORBINGOBJECTS", "all"),
            ("DAMAGE", "9, pierce"), ("DAMAGE_EFFECT", "victim"), ("IMPACTFORCE", "7"), ("DESTROYDELAY", "0.2"));
        if (className == "Projectile") keys.SetValue("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,PHYSMODEL");
        var shot = world.Create(ObjectPlacement.WithMatrix(keys, Matrix4x4.CreateRotationZ(MathF.PI / 2)), owner: owner);
        world.Physics.SetVelocity(shot, new Vector3(20, 4, 0));

        world.Simulate();

        var message = Assert.Single(obstacle.Messages, message => message.Code == GameMessages.Damage);
        var damage = Assert.IsType<DamageInfo>(message.Data);
        var matrix = world.WorldMatrix(shot);
        Assert.Equal(owner, message.Sender);
        Assert.Equal(9, damage.Amount);
        Assert.Equal(DamageType.Pierce, damage.Type);
        Assert.Equal("victim", damage.Effect);
        Assert.InRange(Vector3.Distance(new Vector3(matrix.M11, matrix.M12, matrix.M13) * 7,
            Assert.IsType<Vector3>(damage.Force)), 0, 1e-5f);
        Assert.Equal(-Vector3.UnitX, damage.Direction);
        Assert.Equal(damage.Collision!.Value.Plane.Normal, damage.Direction);
        Assert.Equal(damage.Collision.Value.Point, damage.Point);
        Assert.Equal(damage.Collision.Value.HitCode, damage.Location);
    }

    [Fact]
    public void InstantImpactDamageUsesItsModelAxisEvenWithZeroVelocity()
    {
        var world = World();
        var obstacle = Assert.IsType<ProbeObject>(world[world.Create(TestWorld.Node("wall", ("CLASSNAME", "Probe"),
            ("ORIGIN", "0,10,0"), ("PHYSPRIM0", "BOX,10,1,10,0,0,0,,PHYSMODEL,0")))]);
        world.Create(ObjectPlacement.WithMatrix(Node("Instant", ("VELOCITY", "0"), ("DAMAGE", "9"), ("IMPACTFORCE", "7")),
            Matrix4x4.CreateRotationZ(MathF.PI / 2)));

        var damage = Assert.IsType<DamageInfo>(Assert.Single(obstacle.Messages, message => message.Code == GameMessages.Damage).Data);
        Assert.InRange(Vector3.Distance(Vector3.UnitY * 7, Assert.IsType<Vector3>(damage.Force)), 0, 1e-5f);
        Assert.Equal(-Vector3.UnitY, damage.Direction);
    }

    [Fact]
    public void PassportAbsoluteSpeedDoesNotMultiplyTheTemplateVelocity()
    {
        var world = World();
        var index = world.Create(Node(("VELOCITY", "10-20")), Matrix4x4.Identity,
            data: new EffectPassport { Fraction = 0.5f, SpeedMode = 1 });

        Assert.Equal(new Vector3(0.5f, 0, 0), world[index]!.Core.Velocity);
    }

    [Fact]
    public void PassportFractionChoosesVelocityInsideTheConfiguredRange()
    {
        var world = World();
        var index = world.Create(Node(("VELOCITY", "10-20")), Matrix4x4.Identity,
            data: new EffectPassport { Fraction = 0.5f, SpeedMode = 2 });

        Assert.Equal(new Vector3(15, 0, 0), world[index]!.Core.Velocity);
    }

    [Fact]
    public void APhysicalProjectileExplodesOnAnObstacle()
    {
        var world = World();
        Obstacle(world);
        var index = world.Create(Node(("VELOCITY", "20"), ("EXPLOSION", "Explosion"),
            ("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,PHYSMODEL")), Matrix4x4.Identity);

        world.Simulate();

        Assert.Null(world[index]);
        Assert.Single(world.Objects.OfType<ExplosionObject>());
    }

    [Fact]
    public void NoDestroyProjectileSticksAsANonPhysicalChild()
    {
        var world = World();
        var obstacle = Obstacle(world);
        var index = world.Create(Node(("VELOCITY", "20"), ("FLAGS", "NODESTROY"), ("DURATION", "0.1"),
            ("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,PHYSMODEL")), Matrix4x4.Identity);

        world.Simulate();

        var projectile = Assert.IsType<ProjectileObject>(world[index]);
        Assert.True(projectile.IsAttached);
        Assert.Equal(obstacle, projectile.Core.Parent);
        Assert.Equal(PrimitiveType.None, projectile.Core.Physics.Primitive);
        world.Simulate();
        Assert.Same(projectile, world[index]);
        world.Simulate();
        Assert.Null(world[index]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PhysicalImpactIsLatchedAndDoesNotRunTheTraceAttachmentPath(bool noDestroy, bool noAttach)
    {
        var world = World();
        var obstacle = Assert.IsType<ProbeObject>(world[Obstacle(world)]);
        var shot = Assert.IsType<ProjectileObject>(world[world.Create(Node(("VELOCITY", "20"),
            ("FLAGS", (noDestroy ? "NODESTROY+" : "") + (noAttach ? "NOATTACH+" : "") + "NODAMAGEONIMPACT"),
            ("DAMAGE", "9"), ("EXPLOSION", "Explosion"), ("ATTACHCLASS", "Ext_Model"),
            ("ATTACHONOBJECTS", "all"), ("REMOVEATTACHEDMODEL", "MODEL0+MODEL2"),
            ("SOUND_HIT", "impact"), ("SOUND_LOOP0", "flight"), ("DESTROYDELAY", "0.2"),
            ("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,PHYSMODEL")))]);
        shot.Core.Model0 = 1;
        shot.Core.Model1 = 2;
        shot.Core.Model2 = 3;

        world.Simulate();

        Assert.False(shot.IsDestroyed);
        Assert.Equal(!noDestroy || !noAttach, shot.IsStopped);
        Assert.Equal(noDestroy && !noAttach, shot.IsAttached);
        Assert.Equal(noDestroy && !noAttach ? obstacle.Index : 0, shot.Core.Parent);
        Assert.Equal(noDestroy && noAttach ? PrimitiveType.Point : PrimitiveType.None, shot.Core.Primitive);
        Assert.Equal(noDestroy && !noAttach ? 0 : 1, shot.Core.Model0);
        Assert.Equal(2, shot.Core.Model1);
        Assert.Equal(noDestroy && !noAttach ? 0 : 3, shot.Core.Model2);
        Assert.Equal(noDestroy && noAttach ? world.SoundNumber("flight") : 0, shot.Core.Sound0);
        Assert.Equal(noDestroy ? 0 : 1, obstacle.Messages.Count(message => message.Code == GameMessages.Damage));
        Assert.Equal(noDestroy ? 0 : 1, world.Objects.OfType<ExplosionObject>().Count());
        Assert.DoesNotContain(world.Objects, obj => obj.GetType() == typeof(ExtModelObject));
        Assert.DoesNotContain(world.Sounds, sound => sound.Sound == world.SoundNumber("impact"));
        if (shot.IsAttached) Assert.Equal(new Vector3(8, 0, 0), world.WorldMatrix(shot.Index).Translation);

        var repeated = CollisionInfo.Create() with { IsHit = true, Object = obstacle.Index, Point = new Vector3(9, 0, 0) };
        Assert.Equal(0, world.Send(shot.Index, new ObjectMessage(PhysicsMessages.Impact, Data: repeated)));
        Assert.Equal(noDestroy ? 0 : 1, obstacle.Messages.Count(message => message.Code == GameMessages.Damage));
        Assert.Equal(noDestroy ? 0 : 1, world.Objects.OfType<ExplosionObject>().Count());
    }

    [Theory]
    [InlineData("Tracer", false, false)]
    [InlineData("Tracer", false, true)]
    [InlineData("Tracer", true, false)]
    [InlineData("Tracer", true, true)]
    [InlineData("BurstArrow", false, false)]
    [InlineData("BurstArrow", false, true)]
    [InlineData("BurstArrow", true, false)]
    [InlineData("BurstArrow", true, true)]
    [InlineData("Bouncer", false, false)]
    [InlineData("Bouncer", false, true)]
    [InlineData("Bouncer", true, false)]
    [InlineData("Bouncer", true, true)]
    [InlineData("Homing", false, false)]
    [InlineData("Homing", false, true)]
    [InlineData("Homing", true, false)]
    [InlineData("Homing", true, true)]
    public void TraceImpactStopsAndDamagesWithoutParentingTheProjectile(string className, bool noDestroy, bool noAttach)
    {
        var world = World();
        var obstacle = Assert.IsType<ProbeObject>(world[Obstacle(world)]);
        var shot = Assert.IsAssignableFrom<ProjectileObject>(world[world.Create(Node(className, ("VELOCITY", "20"),
            ("FLAGS", (noDestroy ? "NODESTROY+" : "") + (noAttach ? "NOATTACH+" : "") + "NODAMAGEONIMPACT"),
            ("ABSORBINGOBJECTS", "all"), ("DAMAGE", "9"), ("EXPLOSION", "Explosion"),
            ("ATTACHCLASS", "Ext_Model"), ("ATTACHONOBJECTS", "all"),
            ("REMOVEATTACHEDMODEL", "MODEL0+MODEL2"), ("SOUND_HIT", "impact"), ("DESTROYDELAY", "0.2")))]);
        shot.Core.Model0 = 1;
        shot.Core.Model1 = 2;
        shot.Core.Model2 = 3;

        world.Simulate();

        Assert.False(shot.IsDestroyed);
        Assert.True(shot.IsStopped);
        Assert.Equal(!noAttach, shot.IsAttached);
        Assert.Equal(0, shot.Core.Parent);
        Assert.Equal(Vector3.Zero, shot.Core.Velocity);
        Assert.Equal(noAttach ? 1 : 0, shot.Core.Model0);
        Assert.Equal(2, shot.Core.Model1);
        Assert.Equal(noAttach ? 3 : 0, shot.Core.Model2);
        var damage = Assert.IsType<DamageInfo>(Assert.Single(obstacle.Messages, message => message.Code == GameMessages.Damage).Data);
        Assert.Equal(9, damage.Amount);
        Assert.Equal(noDestroy ? 0 : 1, world.Objects.OfType<ExplosionObject>().Count());
        // NOATTACH запрещает флаг застревания, но не вызов отдельного ATTACHCLASS (100DBCA0).
        Assert.Single(world.Objects, obj => obj.GetType() == typeof(ExtModelObject));
        Assert.Contains(world.Sounds, sound => sound.Sound == world.SoundNumber("impact"));
        world.Simulate();
        Assert.Single(obstacle.Messages, message => message.Code == GameMessages.Damage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PhysicalBouncerAbsorptionHasNoDirectDamageOrAttachment(bool noDestroy)
    {
        var world = World();
        var obstacle = Assert.IsType<ProbeObject>(world[Obstacle(world)]);
        var shot = Assert.IsType<BouncerObject>(world[world.Create(Node("Bouncer", ("VELOCITY", "20"),
            ("FLAGS", noDestroy ? "NODESTROY+NOATTACH+EXPLODEONTIMEOUT" : "NOATTACH"),
            ("ABSORBINGOBJECTS", "world"), ("DAMAGE", "9"), ("EXPLOSION", "Explosion"),
            ("ATTACHCLASS", "Ext_Model"), ("ATTACHONOBJECTS", "all"), ("SOUND_HIT", "impact"),
            ("DURATION", "0.1"), ("DESTROYDELAY", "0.2"),
            ("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,PHYSMODEL")))]);

        world.Simulate();

        Assert.False(shot.IsDestroyed);
        Assert.Equal(!noDestroy, shot.IsStopped);
        Assert.False(shot.IsAttached);
        Assert.Equal(0, shot.Core.Parent);
        Assert.Equal(noDestroy ? PrimitiveType.Point : PrimitiveType.None, shot.Core.Primitive);
        Assert.DoesNotContain(obstacle.Messages, message => message.Code == GameMessages.Damage);
        Assert.Equal(noDestroy ? 0 : 1, world.Objects.OfType<ExplosionObject>().Count());
        Assert.DoesNotContain(world.Objects, obj => obj.GetType() == typeof(ExtModelObject));
        Assert.DoesNotContain(world.Sounds, sound => sound.Sound == world.SoundNumber("impact"));
        if (noDestroy)
        {
            world.Simulate();
            world.Simulate();
            Assert.True(shot.IsStopped);
            Assert.Single(world.Objects.OfType<ExplosionObject>());
            Assert.DoesNotContain(obstacle.Messages, message => message.Code == GameMessages.Damage);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoDestroyPlayerHitDeletesOnlyThePhysicalProjectile(bool physical)
    {
        var world = World();
        var player = Assert.IsType<ProbeObject>(world[world.Create(TestWorld.Node("player", ("CLASSNAME", "Probe"),
            ("ORIGIN", "10,0,0"), ("PHYSPRIM0", "BOX,1,10,10,0,0,0,,PLAYER+CHARACTER,0")))]);
        var keys = Node(physical ? "Projectile" : "Tracer", ("VELOCITY", "20"), ("FLAGS", "NODESTROY"),
            ("DAMAGE", "9"), ("DESTROYDELAY", "1"));
        if (physical) keys.SetValue("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,CHARACTER");
        var shot = Assert.IsAssignableFrom<ProjectileObject>(world[world.Create(keys)]);

        world.Simulate();

        Assert.Equal(physical, shot.IsDestroyed);
        Assert.Equal(physical ? 0 : 1, player.Messages.Count(message => message.Code == GameMessages.Damage));
        Assert.Equal(0, shot.Core.Parent);
        if (!physical)
        {
            Assert.True(shot.IsStopped);
            Assert.True(shot.IsAttached);
        }
    }

    [Fact]
    public void InstantHitAlwaysExplodesEvenWithNoDestroy()
    {
        var world = World();
        var obstacle = Assert.IsType<ProbeObject>(world[Obstacle(world)]);
        var shot = Assert.IsType<InstantObject>(world[world.Create(Node("Instant", ("FLAGS", "NODESTROY+NOATTACH"),
            ("DAMAGE", "9"), ("EXPLOSION", "Explosion"), ("DESTROYDELAY", "0.1")))]);

        Assert.True(shot.IsStopped);
        Assert.False(shot.IsAttached);
        Assert.Equal(0, shot.Core.Parent);
        Assert.Single(world.Objects.OfType<ExplosionObject>());
        Assert.Equal(9, Assert.IsType<DamageInfo>(Assert.Single(obstacle.Messages, message => message.Code == GameMessages.Damage).Data).Amount);
        for (var tick = 0; tick < 3; tick++) world.Simulate();
        Assert.True(shot.IsDestroyed);
    }

    [Theory]
    [InlineData("Tracer", false, 0.1f, 0f)]
    [InlineData("Tracer", false, 0.55f, 0.5f)]
    [InlineData("Tracer", false, 1f, 1f)]
    [InlineData("Tracer", false, 20f, 1f)]
    [InlineData("Bouncer", false, 0.1f, 0f)]
    [InlineData("Bouncer", false, 0.55f, 0.5f)]
    [InlineData("Bouncer", false, 1f, 1f)]
    [InlineData("Bouncer", false, 20f, 1f)]
    [InlineData("Bouncer", true, 0.1f, 0f)]
    [InlineData("Bouncer", true, 0.55f, 0.5f)]
    [InlineData("Bouncer", true, 1f, 1f)]
    [InlineData("Bouncer", true, 20f, 1f)]
    public void HitAndBounceSoundsAddTheWorldSoundAndUseRawNormalVelocity(string className, bool physical, float velocity, float volume)
    {
        var world = World();
        Obstacle(world);
        var keys = Node(className, ("ORIGIN", "8.99,0,0"),
            ("VELOCITY", velocity.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("BOUNCE_ALIGNMENTLIMIT", "2"), ("SOUND_HIT", "impact"), ("SOUND_HITWORLD", "world"),
            ("SOUND_HITCHAR", "character"), ("DESTROYDELAY", "0.2"));
        if (physical) keys.SetValue("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,PHYSMODEL");
        var shot = Assert.IsAssignableFrom<ProjectileObject>(world[world.Create(keys)]);

        world.Simulate();

        if (className == "Bouncer") Assert.True(shot.Core.Velocity.X < 0);
        if (volume == 0)
        {
            Assert.Empty(world.Sounds);
            return;
        }

        Assert.Equal(2, world.Sounds.Count);
        foreach (var name in new[] { "impact", "world" })
        {
            var sound = Assert.Single(world.Sounds, sound => sound.Sound == world.SoundNumber(name));
            Assert.InRange(MathF.Abs(sound.Volume - volume), 0, 1e-6f);
            Assert.InRange(Vector3.Distance(sound.Position, new Vector3(9, 0, 0)), 0, 1e-4f);
        }
    }

    [Fact]
    public void InstantPlaysBothCharacterHitSoundsAtFullVolumeEvenWithZeroVelocity()
    {
        var world = World();
        world.Create(TestWorld.Node("target", ("CLASSNAME", "Probe"), ("ORIGIN", "10,0,0"),
            ("PHYSPRIM0", "BOX,1,10,10,0,0,0,,CHARACTER,0")));
        world.Create(Node("Instant", ("VELOCITY", "0"), ("SOUND_HIT", "impact"),
            ("SOUND_HITCHAR", "character"), ("SOUND_HITWORLD", "world")));

        Assert.Equal(2, world.Sounds.Count);
        foreach (var name in new[] { "impact", "character" })
            Assert.Equal(1, Assert.Single(world.Sounds, sound => sound.Sound == world.SoundNumber(name)).Volume);
    }

    [Fact]
    public void LifetimeTimeoutCreatesItsEffectBeforeDestroying()
    {
        var world = World();
        var index = world.Create(Node(("DURATION", "0.05"), ("TIMEOUT_EFFECT", "Ext_Model,0,0")),
            Matrix4x4.Identity);

        world.Simulate();
        Assert.NotNull(world[index]);
        world.Simulate();

        Assert.Null(world[index]);
        Assert.Single(world.Objects.OfType<ExtModelObject>());
    }

    [Fact]
    public void TimeoutCreatesBothItsEffectAndItsConfiguredExplosion()
    {
        var world = World();
        world.Create(Node(("DURATION", "0.05"), ("TIMEOUT_EFFECT", "Ext_Model,0,0"),
            ("FLAGS", "EXPLODEONTIMEOUT"), ("EXPLOSION", "Explosion")));

        world.Simulate();
        world.Simulate();

        Assert.Single(world.Objects, obj => obj.GetType() == typeof(ExtModelObject));
        Assert.Single(world.Objects.OfType<ExplosionObject>());
    }

    [Fact]
    public void TracerIgnoresATriggerAndExplodesOnTheWallBehindIt()
    {
        var world = World();
        world.Create(TestWorld.Node("trigger", ("CLASSNAME", "Probe"), ("ORIGIN", "5,0,0"),
            ("PHYSPRIM0", "BOX,1,10,10,0,0,0,,TRIGGER,PROJECTILE")));
        Obstacle(world);
        var index = world.Create(Node("Tracer", ("VELOCITY", "20"), ("EXPLOSION", "Explosion")));

        world.Simulate();

        Assert.Null(world[index]);
        Assert.Single(world.Objects.OfType<ExplosionObject>());
    }

    [Fact]
    public void TracerDestroysADestroyableExtendedTrigger()
    {
        var world = World();
        var trigger = world.Create(TestWorld.Node("target", ("CLASSNAME", "Trigger_Ext"),
            ("ORIGIN", "10,0,0"), ("TRIGGERFLAGS", "Destroyable"), ("HITPOINTS", "5"),
            ("PHYSPRIM0", "BOX,1,10,10,0,0,0,,TRIGGER,PROJECTILE")));
        var projectile = world.Create(Node("Tracer", ("VELOCITY", "20"), ("DAMAGE", "10, pierce")));

        world.Simulate();

        Assert.Null(world[trigger]);
        Assert.Null(world[projectile]);
    }

    [Fact]
    public void BurstArrowAppliesGravityBeforeMoving()
    {
        var world = World();
        var index = world.Create(Node("BurstArrow", ("VELOCITY", "10"), ("GRAVITY", "2")));

        world.Simulate();

        Assert.Equal(new Vector3(10, 0, -2), world.WorldMatrix(index).Translation);
        Assert.Equal(new Vector3(10, 0, -2), world[index]!.Core.Velocity);
    }

    [Fact]
    public void BouncerUsesItsBounceAndThenExplodesOnTheNextWall()
    {
        var world = World();
        Obstacle(world);
        Obstacle(world, "-10,0,0");
        var index = world.Create(Node("Bouncer", ("VELOCITY", "20"), ("NUMBOUNCES", "1"),
            ("BOUNCE_ALIGNMENTLIMIT", "2"), ("EXPLOSION", "Explosion")));

        world.Simulate();
        var bouncer = Assert.IsType<BouncerObject>(world[index]);
        Assert.Equal(0, bouncer.BouncesLeft);
        Assert.True(bouncer.Core.Velocity.X < 0);

        world.Simulate();
        Assert.Null(world[index]);
        Assert.Single(world.Objects.OfType<ExplosionObject>());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void BounceImpactForcePushesTheHitObjectAlongTheIncomingVelocity(bool physical, bool oblique)
    {
        var world = World();
        var obstacle = Assert.IsType<ProbeObject>(world[Obstacle(world)]);
        var keys = Node("Bouncer", ("ORIGIN", "8.9,0,0"), ("VELOCITY", "20"), ("BOUNCE_ALIGNMENTLIMIT", "2"),
            ("BOUNCE_DAMAGE", "7, pierce"), ("BOUNCE_IMPACTFORCE", "3"));
        if (physical) keys.SetValue("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,PHYSMODEL");
        var shot = Assert.IsType<BouncerObject>(world[world.Create(keys)]);
        if (oblique) world.Physics.SetVelocity(shot.Index, new Vector3(3, 4, 0));

        world.Simulate();

        var message = Assert.Single(obstacle.Messages, message => message.Code == GameMessages.Damage);
        var damage = Assert.IsType<DamageInfo>(message.Data);
        Assert.Equal(7, damage.Amount);
        Assert.Equal(DamageType.Pierce, damage.Type);
        var expectedForce = oblique ? new Vector3(1.08f, 1.44f, 0) : new Vector3(3, 0, 0);
        Assert.InRange(Vector3.Distance(expectedForce, Assert.IsType<Vector3>(damage.Force)), 0, 1e-5f);
        Assert.Equal(damage.Force, damage.Direction);
        Assert.True(shot.Core.Velocity.X < 0);
    }

    [Theory]
    [InlineData(false, "-0.5", false)]
    [InlineData(true, "-0.5", false)]
    [InlineData(false, "-0.7", true)]
    [InlineData(true, "-0.7", true)]
    public void BouncerAbsorptionComparesTheSignedVelocityNormalProduct(bool physical, string limit, bool absorbs)
    {
        var world = World();
        Obstacle(world);
        var keys = Node("Bouncer", ("ORIGIN", "8.9,0,0"), ("NUMBOUNCES", "2"),
            ("BOUNCE_ALIGNMENTLIMIT", limit), ("EXPLOSION", "Explosion"), ("DESTROYDELAY", "0.2"));
        if (physical) keys.SetValue("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,PHYSMODEL");
        var shot = Assert.IsType<BouncerObject>(world[world.Create(keys)]);
        world.Physics.SetVelocity(shot.Index, new Vector3(3, 4, 0));

        world.Simulate();

        Assert.Equal(absorbs, shot.IsStopped);
        Assert.Equal(absorbs ? 2 : 1, shot.BouncesLeft);
        Assert.Equal(absorbs ? 1 : 0, world.Objects.OfType<ExplosionObject>().Count());
        if (!absorbs) Assert.True(shot.Core.Velocity.X < 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BouncerOwnerExclusionSkipsTheEntireImpactWithoutUsingABounce(bool excludes)
    {
        var world = World();
        var owner = Obstacle(world, "-100,0,0");
        var shot = Assert.IsType<BouncerObject>(world[world.Create(Node("Bouncer",
            ("EXCLUDEOWNER", excludes ? "1" : "0"), ("ABSORBINGOBJECTS", "all"), ("NUMBOUNCES", "2"),
            ("EXPLOSION", "Explosion"), ("BOUNCE_DAMAGE", "7"), ("DESTROYDELAY", "0.2")), owner: owner)]);
        world.Physics.SetVelocity(shot.Index, new Vector3(3, 4, 0));
        var hit = CollisionInfo.Create() with
        {
            IsHit = true, Object = owner, Point = new(9, 0, 0), Plane = new Plane(-Vector3.UnitX, 0),
        };

        Assert.Equal(excludes ? 0 : 2, world.Send(shot.Index, new ObjectMessage(PhysicsMessages.Impact, Data: hit)));

        Assert.Equal(!excludes, shot.IsStopped);
        Assert.Equal(2, shot.BouncesLeft);
        Assert.Equal(excludes ? 0 : 1, world.Objects.OfType<ExplosionObject>().Count());
        Assert.Empty(Assert.IsType<ProbeObject>(world[owner]).Messages);
        if (excludes) Assert.Equal(new Vector3(3, 4, 0), shot.Core.Velocity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BouncerFrictionChangesOnlyTheTangentBeforeThePhysicalEngineResponse(bool physical)
    {
        var world = World();
        var obstacle = Obstacle(world);
        var keys = Node("Bouncer", ("BOUNCE_FRICTION", "0.25"), ("BOUNCE_ELASTICITY", "0.5"),
            ("BOUNCE_ELASTICITY_VF", "0.5"));
        if (physical) keys.SetValue("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,PHYSMODEL");
        var shot = Assert.IsType<BouncerObject>(world[world.Create(keys)]);
        world.Physics.SetVelocity(shot.Index, new Vector3(10, 4, 3));
        var hit = CollisionInfo.Create() with
        {
            IsHit = true, Object = obstacle, Point = new(9, 0, 0), Plane = new Plane(-Vector3.UnitX, 0),
        };

        world.Send(shot.Index, new ObjectMessage(PhysicsMessages.Impact, Data: hit));

        var expected = physical ? new Vector3(5, 1.5f, 1.125f) : new Vector3(-5, 3, 2.25f);
        Assert.Equal(expected, shot.Core.Velocity);
        Assert.Equal(0.4f, shot.Core.Friction);
        if (!physical)
        {
            var matrix = world.WorldMatrix(shot.Index);
            Assert.InRange(Vector3.Distance(Vector3.Normalize(expected), new(matrix.M11, matrix.M12, matrix.M13)), 0, 1e-5f);
        }
    }

    [Theory]
    [InlineData(false, 0.05f, false)]
    [InlineData(true, 0.05f, false)]
    [InlineData(false, 1f, true)]
    [InlineData(true, 1f, true)]
    public void BounceDamageIsIndependentOfTheEffectThresholdAndKeepsTheHitLocation(bool physical, float speed, bool effect)
    {
        var world = World();
        var obstacle = Assert.IsType<ProbeObject>(world[Obstacle(world)]);
        var owner = Obstacle(world, "-100,0,0");
        var keys = Node("Bouncer", ("BOUNCE_DAMAGE", "7, pierce"), ("BOUNCE_IMPACTFORCE", "3"),
            ("BOUNCE_EFFECT", "Ext_Model"), ("BOUNCE_EFFECTOFFSET", "2"));
        if (physical) keys.SetValue("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,PHYSMODEL");
        var shot = world.Create(keys, owner: owner, data: new EffectPassport { WeaponDamage = 20 });
        world.Physics.SetVelocity(shot, Vector3.UnitX * speed);
        var hit = CollisionInfo.Create() with
        {
            IsHit = true, Object = obstacle.Index, HitCode = 3, Point = new(9, 0, 0), Plane = new Plane(-Vector3.UnitX, 0),
        };

        world.Send(shot, new ObjectMessage(PhysicsMessages.Impact, Data: hit));

        var message = Assert.Single(obstacle.Messages, message => message.Code == GameMessages.Damage);
        var damage = Assert.IsType<DamageInfo>(message.Data);
        Assert.Equal(owner, message.Sender);
        Assert.Equal(7, damage.Amount);
        Assert.Equal(DamageType.Pierce, damage.Type);
        Assert.Equal(3, damage.Location);
        Assert.Equal(new Vector3(3, 0, 0), damage.Force);
        Assert.Equal(damage.Force, damage.Direction);
        Assert.Equal(hit, damage.Collision);
        if (effect)
        {
            var spawned = Assert.Single(world.Objects, obj => obj.GetType() == typeof(ExtModelObject));
            Assert.Equal(-1, spawned.Owner);
            Assert.Null(Assert.IsType<ExtModelObject>(spawned).Passport);
            AssertFrame(world.WorldMatrix(spawned.Index), new(7, 0, 0), -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ);
        }
        else
        {
            Assert.DoesNotContain(world.Objects, obj => obj.GetType() == typeof(ExtModelObject));
        }
    }

    [Fact]
    public void InstantStoresItsVisibleLengthAndMovesOutOfTheWall()
    {
        var world = World();
        Obstacle(world);
        var index = world.Create(Node("Instant", ("MOVEOUT", "1"), ("DESTROYDELAY", "0.1")));

        var instant = Assert.IsType<InstantObject>(world[index]);
        Assert.Equal(80, instant.Core.Anim1);
        Assert.Equal(new Vector3(8, 0, 0), world.WorldMatrix(index).Translation);
        Assert.True(instant.IsStopped);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", true)]
    public void HomingDoesNotAcquireTheShootersAllyOnItsLine(string team, bool acquired)
    {
        // decisions.md 56: a staff's homing shot never chases an ally standing in front of the shooter.
        var world = World();
        world.Files.AddXmd(@"XMD:players\homing_target", CombatTests.Model([
            CombatTests.Box(new Vector3(0, 0, 8), new Vector3(4, 4, 8), 2)], []));
        var shooter = Character(world, "-50,0,1", ("TEAM", "0"));
        var other = Character(world, "50,0,1", ("TEAM", team), ("MODEL", @"players\homing_target"));
        var index = world.Create(Node("Homing", ("VELOCITY", "1"), ("COLLISIONOBJECTS", "CHARACTER"),
            ("ORIGIN", "0,0,9")), owner: shooter.Index);

        var homing = Assert.IsType<HomingObject>(world[index]);
        Assert.Equal(acquired ? other.Index : -1, homing.HomingTarget);
    }

    [Fact]
    public void HomingReferenceDoesNotRetargetAReusedSlot()
    {
        var world = World();
        var target = Character(world, "100,40,1");
        var index = world.Create(Node("Homing", ("VELOCITY", "10"), ("HOMING_ACCELERATION", "5"),
            ("HOMING_STARTTURNDISTANCE", "1")), Matrix4x4.Identity,
            data: new EffectPassport { Target = world.Reference(target.Index) });

        world.Simulate();
        var homing = Assert.IsType<HomingObject>(world[index]);
        Assert.Equal(target.Index, homing.HomingTarget);
        Assert.True(homing.Core.Velocity.Y > 0);

        var oldSlot = target.Index;
        world.Destroy(oldSlot);
        Assert.Equal(oldSlot, world.Create(TestWorld.Node("replacement", ("CLASSNAME", "Probe"))));
        Assert.Equal(-1, homing.HomingTarget);
    }

    [Fact]
    public void HomingKeepsTurningBetweenTheStartAndEndDistances()
    {
        var world = World();
        var target = Obstacle(world, "0,0,0");
        var homing = Assert.IsType<HomingObject>(world[world.Create(Node("Homing", ("VELOCITY", "10"),
            ("COLLISIONOBJECTS", "CHARACTER"), ("HOMING_ACCELERATION", "2"),
            ("HOMING_STARTTURNDISTANCE", "30"), ("HOMING_ENDTURNDISTANCE", "10")),
            data: new EffectPassport { Target = world.Reference(target) })]);

        // Центр цели + 5,25; проверяем переходы, не смешивая их с движением цели и столкновениями.
        foreach (var (distance, turns) in new[] { (20f, false), (30f, false), (40f, true),
                     (20f, true), (10f, true), (5f, false), (20f, false), (40f, true) })
        {
            world.Physics.PlaceAt(homing.Index, new Vector3(0, -distance, 5.25f));
            world.Physics.SetVelocity(homing.Index, Vector3.UnitX * 10);
            world.Simulate();
            Assert.Equal(new Vector3(10, turns ? 2 : 0, 0), homing.Core.Velocity);
        }
    }

    [Fact]
    public void HomingContinuesStraightAfterItsTargetIsDestroyed()
    {
        var world = World();
        var target = Obstacle(world, "0,40,0");
        var homing = Assert.IsType<HomingObject>(world[world.Create(Node("Homing", ("VELOCITY", "10"),
            ("HOMING_ACCELERATION", "2"), ("HOMING_STARTTURNDISTANCE", "1")),
            data: new EffectPassport { Target = world.Reference(target) })]);
        world.Simulate();
        Assert.True(homing.Core.Velocity.Y > 0);
        var velocity = homing.Core.Velocity;
        var position = world.WorldMatrix(homing.Index).Translation;
        world.Destroy(target);

        for (var tick = 0; tick < 3; tick++)
        {
            position += velocity;
            world.Simulate();
            Assert.Equal(-1, homing.HomingTarget);
            Assert.Equal(velocity, homing.Core.Velocity);
            Assert.Equal(position, world.WorldMatrix(homing.Index).Translation);
        }
    }

    [Fact]
    public void TracerFliesThroughSkyStopsSilentlyInSolidAndStillTimesOut()
    {
        var world = PhysicsTests.Level([
            TestBrush.Box(new Vector3(40, -20, 20), new Vector3(80, 20, 80), TestBsp.Sky, TestBsp.SkySurface),
            TestBrush.Box(new Vector3(80, -20, 20), new Vector3(95, 20, 80)),
        ]);
        var tracer = Assert.IsType<TracerObject>(world[world.Create(Node("Tracer", ("ORIGIN", "30,0,50"),
            ("VELOCITY", "12"), ("DURATION", "0.35"), ("EXPLOSION", "Explosion"),
            ("TIMEOUT_EFFECT", "Ext_Model,0,0")))]);

        world.Simulate();
        Assert.Equal(42, world.WorldMatrix(tracer.Index).Translation.X);
        Assert.True(tracer.Core.Flags.HasFlag(ProjectileObjectFlags.InSky));
        Assert.True(tracer.Core.Flags.HasFlag(ObjectFlags.LinkInfinite));
        foreach (var x in new[] { 54f, 66f, 78f })
        {
            world.Simulate();
            Assert.Equal(x, world.WorldMatrix(tracer.Index).Translation.X);
            Assert.False(tracer.IsStopped);
        }

        world.Simulate();
        Assert.True(tracer.IsStopped);
        Assert.False(tracer.Core.Flags.HasFlag(ProjectileObjectFlags.InSky));
        Assert.Equal(78, world.WorldMatrix(tracer.Index).Translation.X);
        Assert.Equal(Vector3.Zero, tracer.Core.Velocity);
        Assert.Empty(world.Objects.OfType<ExplosionObject>());
        Assert.DoesNotContain(world.Objects, obj => obj is ExtModelObject and not ProjectileObject);

        for (var tick = 0; tick < 3; tick++) world.Simulate();
        Assert.True(tracer.IsDestroyed);
        Assert.Single(world.Objects.OfType<ExtModelObject>());
        Assert.Empty(world.Objects.OfType<ExplosionObject>());
    }

    [Theory]
    [InlineData(0f, 1f)]
    [InlineData(2f, 0.5f)]
    [InlineData(2f, 4f)]
    public void TimeoutEffectOffsetsAndTransfersVelocityWithoutTurningTheEffect(float speed, float factor)
    {
        var world = World();
        var projectile = world.Create(Node(("DURATION", "0.05"),
            ("TIMEOUT_EFFECT", FormattableString.Invariant($"Ext_Model,3,{factor}"))));
        world.Physics.SetVelocity(projectile, Vector3.UnitY * speed);

        world.Simulate();
        Assert.NotNull(world[projectile]);
        Assert.DoesNotContain(world.Objects, obj => obj is ExtModelObject and not ProjectileObject);
        world.Simulate();

        var effect = Assert.Single(world.Objects.OfType<ExtModelObject>());
        var matrix = world.WorldMatrix(effect.Index);
        Assert.Equal(Vector3.UnitY * speed * 3, matrix.Translation);
        Assert.Equal(Vector3.UnitX, new Vector3(matrix.M11, matrix.M12, matrix.M13));
        Assert.Equal(Vector3.UnitY * speed * factor, effect.Core.Velocity);
    }

    [Fact]
    public void TracerLeavingSkyInAirResumesOrdinaryImpacts()
    {
        var world = PhysicsTests.Level([
            TestBrush.Box(new Vector3(40, -20, 20), new Vector3(70, 20, 80), TestBsp.Sky, TestBsp.SkySurface),
        ]);
        Obstacle(world, "90,0,50");
        var tracer = Assert.IsType<TracerObject>(world[world.Create(Node("Tracer", ("ORIGIN", "30,0,50"),
            ("VELOCITY", "12"), ("EXPLOSION", "Explosion")))]);

        for (var tick = 0; tick < 4; tick++) world.Simulate();
        Assert.Equal(78, world.WorldMatrix(tracer.Index).Translation.X);
        Assert.False(tracer.Core.Flags.HasFlag(ProjectileObjectFlags.InSky));
        Assert.False(tracer.IsStopped);
        Assert.Empty(world.Objects.OfType<ExplosionObject>());

        world.Simulate();
        Assert.True(tracer.IsDestroyed);
        Assert.Single(world.Objects.OfType<ExplosionObject>());
    }

    [Theory]
    [InlineData(2f, 3f)]
    [InlineData(10f, 5f)]
    public void HomingUsesThePrefixedVelocityLimitsFromOriginalTemplates(float velocity, float expected)
    {
        var world = World();
        var target = Obstacle(world, "0,100,0");
        var homing = Assert.IsType<HomingObject>(world[world.Create(Node("Homing",
            ("VELOCITY", velocity.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("HOMING_MINVELOCITY", "3"), ("HOMING_MAXVELOCITY", "5")),
            data: new EffectPassport { Target = world.Reference(target) })]);

        world.Simulate();

        Assert.Equal(Vector3.UnitX * expected, homing.Core.Velocity);
    }

    [Theory]
    [InlineData(0.9f, 0.8f)]
    [InlineData(0.4f, 0.2f)]
    public void HomingClampsHighPitchAndReducesLowPitchWithoutChangingSpeed(float initialPitch, float expected)
    {
        var world = World();
        var target = Obstacle(world, "0,100,0");
        var homing = Assert.IsType<HomingObject>(world[world.Create(Node("Homing", ("HOMING_MAXPITCH", "0.8"),
            ("HOMING_PITCHREDUCTION", "0.5")), data: new EffectPassport { Target = world.Reference(target) })]);
        world.Physics.SetVelocity(homing.Index, new Vector3(MathF.Sqrt(1 - (initialPitch * initialPitch)), 0, initialPitch) * 10);

        world.Simulate();

        Assert.InRange(MathF.Abs(homing.Core.Velocity.Length() - 10), 0, 1e-5f);
        Assert.InRange(MathF.Abs((homing.Core.Velocity.Z / 10) - expected), 0, 1e-6f);
    }

    [Fact]
    public void HomingBanksWithAccelerationAndReducesItsRollOnTheNextTick()
    {
        var world = World();
        var target = Obstacle(world, "0,100,0");
        var homing = Assert.IsType<HomingObject>(world[world.Create(Node("Homing", ("VELOCITY", "10"),
            ("HOMING_ACCELERATION", "2"), ("HOMING_STARTTURNDISTANCE", "30"), ("HOMING_ENDTURNDISTANCE", "10"),
            ("HOMING_BANKING", "0.3"), ("HOMING_MAXBANKING", "0.8"), ("HOMING_BANKREDUCTION", "0.8")),
            data: new EffectPassport { Target = world.Reference(target) })]);
        world.Physics.PlaceAt(homing.Index, new Vector3(0, 0, 5.25f));

        world.Simulate();
        var banked = world.WorldMatrix(homing.Index);
        Assert.True(banked.M32 > 0.1f);
        Assert.True(banked.M23 < -0.1f);
        Assert.InRange(MathF.Abs(new Vector3(banked.M11, banked.M12, banked.M13).Length() - 1), 0, 1e-6f);
        var aim = world.WorldMatrix(homing.Index).Translation + new Vector3(0, 5, 0);
        world.Physics.PlaceAt(target, aim - new Vector3(0, 0, 5.25f));

        world.Simulate();

        var reduced = world.WorldMatrix(homing.Index);
        Assert.True(reduced.M32 > 0);
        Assert.True(reduced.M32 < banked.M32);
        Assert.Equal(Vector3.Zero, homing.Core.Velocity - new Vector3(10, 2, 0));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void HomingPrefersTheVisibleTraceTargetAndUsesItsPassportWhenOccluded(bool wall, bool passport)
    {
        var world = World();
        var visible = world.Create(TestWorld.Node("visible", ("CLASSNAME", "Probe"), ("ORIGIN", "100,0,30"),
            ("PHYSPRIM0", "BOX,1,10,10,0,0,0,,CHARACTER,0")));
        var fallback = world.Create(TestWorld.Node("fallback", ("CLASSNAME", "Probe"), ("ORIGIN", "100,100,30"),
            ("PHYSPRIM0", "BOX,1,10,10,0,0,0,,CHARACTER,0")));
        if (wall) Obstacle(world, "50,0,30");
        var homing = Assert.IsType<HomingObject>(world[world.Create(Node("Homing", ("ORIGIN", "0,0,30"),
            ("HOMING_TARGETOBJECTS", "characters")),
            data: new EffectPassport { Target = passport || !wall ? world.Reference(fallback) : ObjectReference.None })]);

        Assert.Equal(wall ? passport ? fallback : -1 : visible, homing.HomingTarget);
    }

    [Fact]
    public void HomingDelayAndFadeUseItsTotalAgeInTicks()
    {
        var world = World();
        var target = Obstacle(world, "0,100,0");
        var homing = Assert.IsType<HomingObject>(world[world.Create(Node("Homing", ("VELOCITY", "10"),
            ("HOMING_ACCELERATION", "4"), ("HOMING_STARTDELAY", "0.15"), ("HOMING_STARTFADE", "0.25")),
            data: new EffectPassport { Target = world.Reference(target) })]);

        for (var age = 1; age <= 6; age++)
        {
            world.Physics.PlaceAt(homing.Index, new Vector3(0, 0, 5.25f));
            world.Physics.SetVelocity(homing.Index, Vector3.UnitX * 10);
            world.Simulate();
            var expected = age < 3 ? 0 : 4 * Math.Min(1, age / 5f);
            Assert.Equal(new Vector3(10, expected, 0), homing.Core.Velocity);
        }
    }

    [Fact]
    public void ClientProjectileMirrorReturnsToTheServerPositionOnEveryUpdate()
    {
        using var harness = new Harness(1, level:
        [
            TestWorld.Node("arrow", ("CLASSNAME", "BurstArrow"), ("VELOCITY", "10"), ("GRAVITY", "2")),
        ]);
        harness.Load();
        var server = Assert.IsType<BurstArrowObject>(harness.World.Objects.Single(obj => obj is BurstArrowObject));
        var client = harness.Clients[0].World;

        for (var tick = 0; tick < 4; tick++)
        {
            var mirror = client[server.Index]!;
            mirror.Class.OnRefresh(mirror, client);
            Assert.True(mirror.Class.TryPlace(mirror, client, out var predicted));
            harness.World.Simulate();
            var actual = harness.World.WorldMatrix(server.Index);
            Assert.Equal(actual.Translation, predicted.Translation);
            Assert.InRange(Vector3.Distance(new Vector3(actual.M11, actual.M12, actual.M13),
                new Vector3(predicted.M11, predicted.M12, predicted.M13)), 0, 1e-6f);
            harness.Network.SendUpdates();
            harness.Clients[0].ReceiveAll(new Reclave.Engine.Client.LocalClock());
            Assert.Equal(harness.World.WorldMatrix(server.Index).Translation,
                client[server.Index]!.WorldMatrix.Translation);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NonDestroyableProjectileTriggerSeesABoxButNotATracedArrow(bool physical)
    {
        var block = TestBsp.Block(TestBrush.Box(new Vector3(-2), new Vector3(2)));
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld([], block), "GameCampaign",
            TestWorld.Node("receiver", ("CLASSNAME", "Probe"), ("TARGETNAME", "receiver")),
            TestWorld.Node("trigger", ("CLASSNAME", "Trigger_Ext"), ("BSPMODELINDEX", "1"),
                ("ORIGIN", "10,0,50"), ("INTERSECTIONFLAGS", "Projectile"), ("MESSAGE", "0x4000;receiver")));
        var shot = Node(physical ? "Projectile" : "Tracer", ("VELOCITY", "10"), ("ORIGIN", "0,0,50"));
        if (physical) shot.SetValue("PHYSPRIM0", "BOX,1,1,1,0,0,0,,PROJECTILE,0");
        world.Create(shot);

        for (var tick = 0; tick < 3; tick++) world.Simulate();

        var receiver = PhysicsTests.Find(world, "receiver");
        Assert.Equal(physical, receiver.Messages.Any(message => message.Code == 0x4000));
    }

    [Fact]
    public void AStationaryPointInsideATriggerModelIsSelectedSymmetrically()
    {
        var block = TestBsp.Block(TestBrush.Box(new Vector3(-2), new Vector3(2)));
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld([], block), "GameCampaign",
            TestWorld.Node("receiver", ("CLASSNAME", "Probe"), ("TARGETNAME", "receiver")),
            TestWorld.Node("trigger", ("CLASSNAME", "Trigger_Ext"), ("TARGETNAME", "volume"),
                ("BSPMODELINDEX", "1"), ("ORIGIN", "10,0,50"), ("INTERSECTIONFLAGS", "Projectile"),
                ("MESSAGE", "0x4000;receiver")),
            Node(("TARGETNAME", "point"), ("ORIGIN", "10,0,50"), ("VELOCITY", "0"),
                ("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,0")));
        var trigger = world.FindAll("volume").Single();
        var point = Assert.IsType<ProjectileObject>(world.FindRandom("point"));

        Assert.True(world.Physics.Touches(trigger.Index, point.Index));
        Assert.True(world.Physics.Touches(point.Index, trigger.Index));
        var selection = world.Physics.PushEmptySelection();
        try
        {
            var query = trigger.Core.Physics;
            query.Intersection = CollisionFlags.Projectile;
            world.Physics.SelectIntersecting(selection, world.WorldMatrix(trigger.Index), query);
            Assert.Contains(point.Index, world.Physics.GetSelection(selection));
        }
        finally
        {
            world.Physics.PopSelection();
        }

        for (var tick = 0; tick < 3; tick++) world.Simulate();
        Assert.DoesNotContain(PhysicsTests.Find(world, "receiver").Messages, message => message.Code == 0x4000);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DestroyableTriggerTakesArrowDamageButABombOnlyBounces(bool bomb, bool use)
    {
        var block = TestBsp.Block(TestBrush.Box(new Vector3(-2), new Vector3(2)));
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld([], block), "GameCampaign",
            TestWorld.Node("receiver", ("CLASSNAME", "Probe"), ("TARGETNAME", "receiver")),
            TestWorld.Node("trigger", ("CLASSNAME", "Trigger_Ext"), ("TARGETNAME", "volume"),
                ("BSPMODELINDEX", "1"), ("ORIGIN", "10,0,50"), ("TRIGGERFLAGS", "Destroyable"),
                ("HITPOINTS", "5"), ("INTERSECTIONFLAGS", use ? "Projectile+Use" : "Projectile"),
                ("MESSAGE", "0x4000;receiver")));
        var target = Assert.IsType<TriggerExtObject>(world.FindRandom("volume"));
        Assert.Equal(use ? CollisionFlags.Use | CollisionFlags.Player : CollisionFlags.Projectile, target.IntersectNotify);
        var keys = Node(bomb ? "Bomb" : "Tracer", ("ORIGIN", "0,0,50"), ("VELOCITY", "20"),
            ("DAMAGE", bomb ? "0" : "10"));
        if (bomb) keys.SetValue("PHYSPRIM0", "BOX,1,1,1,0,0,0,,PROJECTILE,WORLD+PHYSMODEL+PHYSOBJECT");
        var shot = Assert.IsAssignableFrom<ProjectileObject>(world[world.Create(keys)]);

        for (var tick = 0; tick < 3; tick++) world.Simulate();

        var receiver = PhysicsTests.Find(world, "receiver");
        Assert.Equal(!bomb, target.IsDestroyed);
        if (bomb)
        {
            Assert.DoesNotContain(receiver.Messages, message => message.Code == 0x4000);
            Assert.True(shot.Core.Velocity.X < 0);
            Assert.Equal(PrimitiveType.Box, shot.Core.Primitive);
        }
        else
        {
            Assert.Single(receiver.Messages, message => message.Code == 0x4000);
            Assert.True(shot.IsStopped);
        }
    }

    [Fact]
    public void AStuckArrowDoesNotBlockItsMovingDoorOrEnterTheCrushSelection()
    {
        PathKey[][][] paths = [[[new(0, new Vector3(10, 0, 50), Quaternion.Identity),
            new(1, new Vector3(10, 50, 50), Quaternion.Identity)]]];
        var block = TestBsp.Block(TestBrush.Box(new Vector3(-1, -10, -10), new Vector3(1, 10, 10)));
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(paths, block), "GameCampaign",
            TestWorld.Node("door", ("CLASSNAME", "engine_path"), ("TARGETNAME", "door"),
                ("BSPMODELINDEX", "1"), ("ORIGIN", "10,0,50"), ("RESOURCEDATA", "0"), ("FLAGS", "gamephysics")));
        var door = Assert.IsAssignableFrom<AttachObject>(world.FindAll("door").Single());
        var arrow = Assert.IsType<TracerObject>(world[world.Create(Node("Tracer", ("ORIGIN", "0,0,50"),
            ("VELOCITY", "20"), ("FLAGS", "NODESTROY"),
            ("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,PHYSMODEL")))]);
        world.Simulate();
        Assert.True(arrow.IsAttached);
        Assert.Equal(door.Index, arrow.Core.Parent);

        world.Send(door.Index, new ObjectMessage(ObjectMessages.Impulse, 1));
        for (var tick = 0; tick < 10; tick++) world.Simulate();

        Assert.True(world.WorldMatrix(door.Index).Translation.Y > 0);
        Assert.True(world.WorldMatrix(arrow.Index).Translation.Y > 0);
        Assert.Equal(PrimitiveType.None, arrow.Core.Primitive);
        var selection = world.Physics.PushEmptySelection();
        try
        {
            world.Physics.SelectIntersecting(selection, world.WorldMatrix(door.Index), door.Core.Physics);
            Assert.DoesNotContain(arrow.Index, world.Physics.GetSelection(selection));
        }
        finally
        {
            world.Physics.PopSelection();
        }
    }

    private static void AssertFrame(Matrix4x4 matrix, Vector3 point, Vector3 x, Vector3 y, Vector3 z)
    {
        Assert.InRange(Vector3.Distance(point, matrix.Translation), 0, 1e-5f);
        Assert.InRange(Vector3.Distance(x, new(matrix.M11, matrix.M12, matrix.M13)), 0, 1e-5f);
        Assert.InRange(Vector3.Distance(y, new(matrix.M21, matrix.M22, matrix.M23)), 0, 1e-5f);
        Assert.InRange(Vector3.Distance(z, new(matrix.M31, matrix.M32, matrix.M33)), 0, 1e-5f);
        Assert.InRange(MathF.Abs(matrix.GetDeterminant() - 1), 0, 1e-5f);
    }

    private static ServerWorld World()
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(),
            new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld("Projectiles", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        return world;
    }

    private static int Obstacle(ServerWorld world, string origin = "10,0,0") =>
        world.Create(TestWorld.Node("wall", ("CLASSNAME", "Probe"),
            ("ORIGIN", origin), ("PHYSPRIM0", "BOX,1,10,10,0,0,0,,PHYSMODEL,0")));

    private static CharacterObject Character(ServerWorld world, string origin, params (string Key, string Value)[] extra)
    {
        var keys = TestWorld.Node("character", [("CLASSNAME", "Character"), ("ORIGIN", origin),
            ("PHYS_WIDTH", "13"), ("AI_ACTIVATED", "1"), .. extra]);
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_HEALTH", "100"), ("ATTRIB_MAXHEALTH", "100"));
        rpg.Value = "char";
        keys.Add(rpg);
        return Assert.IsType<CharacterObject>(world[world.Create(keys)]);
    }

    private static Formats.Registry.RegistryNode Node(params (string Key, string Value)[] keys) =>
        Node("Projectile", keys);

    private static Formats.Registry.RegistryNode Node(string className, params (string Key, string Value)[] keys) =>
        TestWorld.Node("projectile", [("CLASSNAME", className), .. keys]);
}
