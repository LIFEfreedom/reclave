using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class EmitterTests
{
    [Fact]
    public void ImpulseEmitsAnEvenRowWithConfiguredVelocityAndOwner()
    {
        var world = World();
        var index = world.Create(TestWorld.Node("emitter", ("CLASSNAME", "Emitter"),
            ("SPAWN", "Probe"), ("QUANTITY", "3"), ("WIDTH", "10"), ("VELOCITY", "4")));

        Assert.Equal(1, world.Send(index, new ObjectMessage(ObjectMessages.Impulse)));

        var emitter = Assert.IsType<EmitterObject>(world[index]);
        Assert.Equal(3, emitter.Emitted.Count);
        var objects = emitter.Emitted.Select(reference => world[world.Resolve(reference)]!).ToArray();
        Assert.Equal([-5f, 0f, 5f], objects.Select(obj => world.WorldMatrix(obj.Index).Translation.Y));
        Assert.All(objects, obj =>
        {
            Assert.Equal(index, obj.Owner);
            Assert.Equal(new Vector3(4, 0, 0), obj.Core.Velocity);
        });
    }

    [Fact]
    public void ScriptedImpulseKeepsTheEmitterAsOwner()
    {
        // ReviewV6 #285 (W6-2): sender 0 is the scripted path (ReviewV5 #252), not an
        // owner - before the fix the emitted objects got OwnerReference.None.
        var world = World();
        var index = world.Create(TestWorld.Node("emitter", ("CLASSNAME", "Emitter"),
            ("SPAWN", "Probe"), ("QUANTITY", "1"), ("VELOCITY", "4")));

        Assert.Equal(1, world.Send(index, new ObjectMessage(ObjectMessages.Impulse, Sender: 0)));

        var emitter = Assert.IsType<EmitterObject>(world[index]);
        var emitted = Assert.Single(emitter.Emitted);
        Assert.Equal(index, world[world.Resolve(emitted)]!.Owner);
    }

    [Fact]
    public void ImpulseKeepsTheEmitterAsOwnerWithPositiveSender()
    {
        // ReviewV8 #285 (W8-7): the impulse twin of the velocity case below - a
        // positive sender (a trap touched by the player) does not own the shot.
        var world = World();
        var rider = world.Create("Probe", Matrix4x4.Identity);
        var index = world.Create(TestWorld.Node("emitter", ("CLASSNAME", "Emitter"),
            ("SPAWN", "Projectile"), ("VELOCITY", "2")));

        Assert.Equal(1, world.Send(index, new ObjectMessage(ObjectMessages.Impulse, Sender: rider)));

        var emitted = Assert.Single(Assert.IsType<EmitterObject>(world[index]).Emitted);
        var projectile = Assert.IsType<ProjectileObject>(world[world.Resolve(emitted)]);
        Assert.Equal(index, projectile.Owner);
        Assert.Equal(new Vector3(2, 0, 0), projectile.Core.Velocity);
    }

    [Fact]
    public void VelocityMessageKeepsTheEmitterAsOwnerWithPositiveSender()
    {
        // ReviewV7 W7-2: a positive sender (a trap touched by the player) does not
        // own the shot - the original never reads the sender; the emitter does.
        var world = World();
        var rider = world.Create("Probe", Matrix4x4.Identity);
        var index = world.Create(TestWorld.Node("emitter", ("CLASSNAME", "Emitter"),
            ("SPAWN", "Projectile"), ("VELOCITY", "2")));

        world.Send(index, new ObjectMessage(GameMessages.EmitVelocity, Sender: rider, Data: new Vector3(7, 0, 0)));

        var emitted = Assert.Single(Assert.IsType<EmitterObject>(world[index]).Emitted);
        var projectile = Assert.IsType<ProjectileObject>(world[world.Resolve(emitted)]);
        Assert.Equal(index, projectile.Owner);
        Assert.Equal(new Vector3(7, 0, 0), projectile.Core.Velocity);
    }

    [Fact]
    public void ScriptedVelocityKeepsTheEmitterAsOwner()
    {
        // ReviewV7 W7-5: sender 0 (the scripted path) - the emitter owns, the
        // velocity is the message's.
        var world = World();
        var index = world.Create(TestWorld.Node("emitter", ("CLASSNAME", "Emitter"),
            ("SPAWN", "Projectile"), ("VELOCITY", "2")));

        world.Send(index, new ObjectMessage(GameMessages.EmitVelocity, Sender: 0, Data: new Vector3(7, 0, 0)));

        var emitter = Assert.IsType<EmitterObject>(world[index]);
        var emitted = Assert.Single(emitter.Emitted);
        var projectile = Assert.IsType<ProjectileObject>(world[world.Resolve(emitted)]);
        Assert.Equal(index, projectile.Owner);
        Assert.Equal(new Vector3(7, 0, 0), projectile.Core.Velocity);
        Assert.Equal(1, emitter.TotalEmitted);
    }

    [Fact]
    public void RepeatedEmissionPrunesDestroyedGenerationsWithoutLosingTheTotalCount()
    {
        var world = World();
        var index = world.Create(TestWorld.Node("emitter", ("CLASSNAME", "Emitter"), ("SPAWN", "Probe")));
        var emitter = Assert.IsType<EmitterObject>(world[index]);
        var first = ObjectReference.None;
        for (var shot = 0; shot < 1000; shot++)
        {
            world.Send(index, new ObjectMessage(ObjectMessages.Impulse));
            var reference = Assert.Single(emitter.Emitted);
            if (shot == 0) first = reference;
            else Assert.Equal(first.Index, reference.Index);
            Assert.Equal(shot + 1, emitter.TotalEmitted);
            world.Destroy(world.Resolve(reference));
        }

        world.Send(index, new ObjectMessage(ObjectMessages.Impulse));
        var last = Assert.Single(emitter.Emitted);
        Assert.NotEqual(first, last);
        Assert.Equal(-1, world.Resolve(first));
        Assert.True(world.Resolve(last) >= 0);
        Assert.Equal(1001, emitter.TotalEmitted);
    }

    [Fact]
    public void PruningRetainsLiveObjectsFromEarlierPulses()
    {
        var world = World();
        var index = world.Create(TestWorld.Node("emitter", ("CLASSNAME", "Emitter"), ("SPAWN", "Probe")));
        var emitter = Assert.IsType<EmitterObject>(world[index]);
        world.Send(index, new ObjectMessage(ObjectMessages.Impulse));
        var first = Assert.Single(emitter.Emitted);
        world.Send(index, new ObjectMessage(ObjectMessages.Impulse));
        Assert.Equal(2, emitter.TotalEmitted);
        Assert.Equal(2, emitter.Emitted.Count);
        Assert.Contains(first, emitter.Emitted);
        Assert.All(emitter.Emitted, reference => Assert.True(world.Resolve(reference) >= 0));
    }

    [Fact]
    public void ExcludedTimerKeysDoNotEmitOrConsumeRandomnessButExplicitMessagesStillWork()
    {
        var world = World();
        var baseline = World();
        var index = world.Create(TestWorld.Node("emitter", ("CLASSNAME", "Emitter"), ("SPAWN", "Probe"),
            ("MINDURATION", "0.1"), ("FREQUENCY", "20")));
        baseline.Create(TestWorld.Node("emitter", ("CLASSNAME", "Emitter"), ("SPAWN", "Probe")));
        var emitter = Assert.IsType<EmitterObject>(world[index]);
        for (var tick = 0; tick < 20; tick++)
        {
            world.Simulate();
            baseline.Simulate();
        }

        Assert.Equal(0, emitter.TotalEmitted);
        Assert.Empty(emitter.Emitted);
        Assert.Equal(baseline.RandomFraction(), world.RandomFraction());
        world.Send(index, new ObjectMessage(ObjectMessages.Impulse));
        world.Send(index, new ObjectMessage(GameMessages.EmitVelocity, Data: new Vector3(7, 0, 0)));
        Assert.Equal(2, emitter.TotalEmitted);
        Assert.Equal(2, emitter.Emitted.Count);
        Assert.Equal(new Vector3(7, 0, 0), world[world.Resolve(emitter.Emitted[1])]!.Core.Velocity);
    }

    private static ServerWorld World()
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(),
            new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld("Emitters", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        return world;
    }
}
