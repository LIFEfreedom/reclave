using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Diagnostics;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class StandEffectsTests
{
    [Theory]
    [InlineData(ControlButtons.None, false, false)]
    [InlineData(ControlButtons.Attack, false, true)]
    [InlineData(ControlButtons.Attack2, false, true)]
    [InlineData(ControlButtons.None, true, true)]
    public void FightingIncludesReplicatedWaitAfterReleasingAttack(ControlButtons buttons, bool waiting, bool expected)
    {
        using var play = GamePlay.In([]);
        var own = play.Client[play.Client.PlayerObject]!;
        own.Core.Flags = waiting ? own.Core.Flags | CharacterFlags.Waiting : own.Core.Flags & ~CharacterFlags.Waiting;
        Assert.Equal(expected, PredictionMissClassification.Fighting(play.Client, buttons));
        var check = new Reclave.Engine.Client.PredictionCheck(play.Server.Tick, 10, Vector3.Zero, int.MaxValue);
        Assert.Equal(expected ? PredictionMissKind.Combat : PredictionMissKind.Unclassified,
            PredictionMissClassification.Classify(play.Client, check, PredictionMissClassification.Fighting(play.Client, buttons), 128).Kind);
    }
    [Fact]
    public void OwnExplosionWithoutPassportRemainsTrackedAfterOwnerRemovalAndIndexReuse()
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(), new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld("Synthetic", TestWorld.Level());
        var actor = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("actor", ("CLASSNAME", "Character")))]);
        var effects = new StandEffects(); effects.Add(actor);
        var explosion = Assert.IsType<ExplosionObject>(world[world.Create(TestWorld.Node("own", ("CLASSNAME", "Explosion")), owner: actor.Index)]);
        Assert.Null(explosion.Passport);
        Assert.True(effects.Owns(explosion));
        world.Destroy(actor.Index);
        Assert.True(effects.Owns(explosion));
        var replacement = world.Create(TestWorld.Node("replacement", ("CLASSNAME", "Character")));
        Assert.Equal(actor.Index, replacement);
        Assert.NotEqual(actor.Generation, world[replacement]!.Generation);
        var foreign = Assert.IsType<ExplosionObject>(world[world.Create(TestWorld.Node("foreign", ("CLASSNAME", "Explosion")), owner: replacement)]);
        Assert.False(effects.Owns(foreign));
        Assert.True(effects.Owns(explosion));
        var passport = Assert.IsType<ExplosionObject>(world[world.Create(TestWorld.Node("passport", ("CLASSNAME", "Explosion")),
            data: new EffectPassport { Character = actor.Rpg })]);
        Assert.True(effects.Owns(passport));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void ServerImpactRetainsItsKindAndLegacyExplanation(bool fighting, bool otherPlayer)
    {
        using var harness = new Harness(1);
        harness.Load(); harness.Frame();
        var nearby = Assert.IsType<CharacterObject>(harness.World[harness.World.Create(TestWorld.Node("nearby",
            ("CLASSNAME", "Character"), ("PHYS_GHOST", "1"), ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1")))]);
        nearby.State.PlayerNumber = (short)(otherPlayer ? 7 : -1);
        harness.Frame();
        var client = harness.Clients[0].World;
        var check = new Reclave.Engine.Client.PredictionCheck(harness.World.Tick, 10,
            client[nearby.Index]!.WorldMatrix.Translation, 0);
        var classification = PredictionMissClassification.Classify(client, check, fighting, 128);
        Assert.Equal(PredictionMissKind.Impact, classification.Kind);
        Assert.Equal(fighting || otherPlayer, classification.LegacyExplained);
    }
}
