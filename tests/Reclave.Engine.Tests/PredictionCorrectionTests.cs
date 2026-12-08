using System.Numerics;
using System.Runtime.InteropServices;
using Reclave.Engine.Client;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class PredictionCorrectionTests
{
    [Fact]
    public void TwoPushChecksInOneFrameDoNotDrawTheModelBehindItsStart()
    {
        using var game = GamePlay.With([("MODEL", @"players\correction")],
            files => files.AddXmd(@"XMD:players\correction", CombatTests.Model([], [Vector3.Zero])), lag: 2);
        game.Settle();
        var own = game.Client[game.Client.PlayerObject]!;
        var before = new DrawOrigins(); own.Class.OnRender(own, game.Client, before);
        var origin = Assert.Single(before.Origins);
        var checks = new List<PredictionCheck>();
        game.Client.Prediction.Checked = checks.Add;
        game.Server.Send(own.Index, new ObjectMessage(GameMessages.Damage, Sender: own.Index,
            Data: new DamageInfo(0, DamageType.None) { Force = Vector3.UnitX * 7 }));
        game.Frame(); game.Frame(); checks.Clear(); game.Frame(2);
        Assert.Equal(2, checks.Count);
        Assert.All(checks, check => Assert.True(check.Distance > ClientPrediction.MissTolerance));
        var drawn = new DrawOrigins(); own.Class.OnRender(own, game.Client, drawn);
        Assert.True(Assert.Single(drawn.Origins).X >= origin.X,
            $"head {game.Head}, offset {game.Client.Prediction.VisualOffset}, start {origin}");
        Assert.InRange(Math.Abs(game.Client.Prediction.VisualOffset.X + checks[^1].Distance), 0, 0.001f);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ASecondCheckAfterSmallTeleportInTheSameFrameCannotStartSmoothing(bool teleportTo)
    {
        using var game = GamePlay.In([], lag: 2);
        game.Settle();
        var player = Assert.IsType<CharacterObject>(game.Server[game.Client.PlayerObject]);
        var revision = player.State.PlacementRevision;
        var place = game.Server.WorldMatrix(player.Index); place.Translation += Vector3.UnitX * 10;
        if (teleportTo)
        {
            var destination = game.Server.Create(TestWorld.Node("destination", ("CLASSNAME", "Info_Player_Start"),
                ("TARGETNAME", "corr_dest")));
            Assert.True(game.Server.Physics.Place(destination, place));
            Assert.Equal(1, game.Server.Send(player.Index, new ObjectMessage(GameMessages.TeleportTo, Data: "corr_dest")));
        }
        else
        {
            Assert.True(game.Server.Physics.Place(player.Index, place));
            game.Server.Send(player.Index, new ObjectMessage(GameMessages.Teleported));
        }
        Assert.Equal((ushort)(revision + 1), player.State.PlacementRevision);
        var checks = new List<PredictionCheck>();
        game.Client.Prediction.Checked = checks.Add;
        game.Frame(); game.Frame(); checks.Clear(); game.Frame(2);
        Assert.Equal(2, checks.Count);
        Assert.All(checks, check => Assert.InRange(check.Distance, 9.99f, 10.01f));
        Assert.Equal(Vector3.Zero, game.Client.Prediction.VisualOffset);
    }

    [Fact]
    public void PositiveDamageWithoutPushOrStunMarksImpactAndReplicatesIt()
    {
        using var game = GamePlay.In([], lag: 2);
        game.Settle();
        var player = Assert.IsType<CharacterObject>(game.Server[game.Client.PlayerObject]);
        player.Rpg.Attribute("health").Current = player.Rpg.Attribute("maxhealth").Current = 100;
        var tick = game.Server.Tick;
        game.Server.Send(player.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(1, DamageType.None)));
        Assert.Equal(99, player.Rpg.Attribute("health").Current);
        Assert.Equal(tick, player.State.ServerImpactTick);
        for (var frame = 0; frame < 4; frame++) { game.Frame(); }
        Assert.Equal(tick, MemoryMarshal.Read<CharacterState>(game.Client[player.Index]!.State).ServerImpactTick);
    }

    [Fact]
    public void AppearingAdvancesPlacementRevisionAndClearsThePreviousImpact()
    {
        using var game = GamePlay.In([]);
        var npc = Assert.IsType<CharacterObject>(game.Server[game.Server.Create(TestWorld.Node("waiting", ("CLASSNAME", "Character"),
            ("FLAGS", "+WaitSpawn"), ("ORIGIN", "50,0,1")))]);
        Assert.True(npc.IsWaitingToSpawn);
        npc.State.PlacementRevision = 17;
        npc.State.ServerImpactTick = game.Server.Tick;
        game.Server.Send(npc.Index, new ObjectMessage(GameMessages.WaitSpawn));
        Assert.False(npc.IsWaitingToSpawn);
        Assert.Equal(18, npc.State.PlacementRevision);
        Assert.Equal(-1, npc.State.ServerImpactTick);
    }

    [Fact]
    public void ModelAndThirdPersonCameraUseTheSameVisualCorrection()
    {
        using var game = GamePlay.With([("MODEL", @"players\correction")],
            files => files.AddXmd(@"XMD:players\correction", CombatTests.Model([], [Vector3.Zero])), lag: 2);
        game.Settle();
        game.Server.Send(game.Client.PlayerObject, new ObjectMessage(GameMessages.Damage, Sender: game.Client.PlayerObject,
            Data: new DamageInfo(0, DamageType.None) { Force = Vector3.UnitX * 7 }));
        for (var frame = 0; frame < 6 && game.Client.Prediction.VisualOffset == Vector3.Zero; frame++) { game.Frame(); }
        var prediction = game.Client.Prediction;
        var offset = prediction.VisualOffset;
        Assert.NotEqual(Vector3.Zero, offset);
        var own = game.Client[game.Client.PlayerObject]!;
        var smooth = new DrawOrigins(); own.Class.OnRender(own, game.Client, smooth);
        Assert.True(game.Client.TryGetCamera(out var smoothCamera));
        var head = game.Head;
        prediction.Predict(game.Input.PendingMilliseconds(game.Time.Now), game.Time.Now + ClientPrediction.SmoothingSeconds + 0.00001);
        var raw = new DrawOrigins(); own.Class.OnRender(own, game.Client, raw);
        Assert.True(game.Client.TryGetCamera(out var rawCamera));
        Assert.True(Vector3.Distance(offset, Assert.Single(smooth.Origins) - Assert.Single(raw.Origins)) < 0.001f);
        Assert.True(Vector3.Distance(offset, smoothCamera.Matrix.Translation - rawCamera.Matrix.Translation) < 0.001f);
        Assert.Equal(head, game.Head);
    }

    [Fact]
    public void CorrectedThirdPersonEyeStillTracesTheWallBehindIt()
    {
        using var game = GamePlay.In([TestBrush.Box(new(-60, -100, 0), new(-40, 100, 200))], lag: 2);
        game.Settle();
        game.Server.Send(game.Client.PlayerObject, new ObjectMessage(GameMessages.Damage, Sender: game.Client.PlayerObject,
            Data: new DamageInfo(0, DamageType.None) { Force = Vector3.UnitX * 20 }));
        var sawCorrection = false;
        for (var frame = 0; frame < 8; frame++)
        {
            game.Frame();
            sawCorrection |= game.Client.Prediction.VisualOffset != Vector3.Zero;
            Assert.True(game.Client.TryGetCamera(out var camera));
            Assert.True(camera.Matrix.Translation.X > -40, $"camera {camera.Matrix.Translation}, head {game.Head}, correction {game.Client.Prediction.VisualOffset}");
        }
        Assert.True(sawCorrection);
    }

    private sealed class DrawOrigins : IRenderSink
    {
        public List<Vector3> Origins { get; } = [];
        public void AddWorld(int model) { }
        public void AddSky(int model, int flags) { }
        public void SetFog(in ViewFog fog) { }
        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) => Origins.Add(matrix.Translation);
        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) => Origins.Add(origin);
    }

    [Theory]
    [InlineData(-1, false)] [InlineData(0, true)] [InlineData(3, true)] [InlineData(4, false)]
    public void ImpactWindowHasAnExplicitUpperBoundary(int age, bool expected) =>
        Assert.Equal(expected, CharacterClient.IsServerImpactMiss(new(20, 1, Vector3.Zero, age)));

    [Fact]
    public void VisualCorrectionDecaysLinearlyAndDoesNotMovePredictionOrFirstPersonLook()
    {
        using var game = Pushed(firstPerson: true);
        var prediction = game.Client.Prediction;
        var offset = prediction.VisualOffset;
        Assert.True(offset.Length() > 0.001f);
        var now = game.Time.Now;
        var tail = game.Input.PendingMilliseconds(now);
        var head = game.Head;
        var checks = prediction.Checks; var misses = prediction.Misses;
        Assert.True(game.Client.TryGetCamera(out var smoothCamera));
        prediction.Predict(tail, now + ClientPrediction.SmoothingSeconds / 2);
        Assert.True(Vector3.Distance(offset / 2, prediction.VisualOffset) < 0.0001f);
        Assert.Equal(head, game.Head);
        prediction.Predict(tail, now + ClientPrediction.SmoothingSeconds + 0.00001);
        Assert.Equal(Vector3.Zero, prediction.VisualOffset);
        Assert.Equal(head, game.Head);
        Assert.Equal(checks, prediction.Checks); Assert.Equal(misses, prediction.Misses);
        Assert.True(game.Client.TryGetCamera(out var correctedCamera));
        Assert.True(Vector3.Distance(offset, smoothCamera.Matrix.Translation - correctedCamera.Matrix.Translation) < 0.001f);
        var orientation = smoothCamera.Matrix; orientation.Translation = correctedCamera.Matrix.Translation;
        Assert.Equal(correctedCamera.Matrix, orientation);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void SmallTeleportAndNoclipTransitionClearAnExistingCorrection(bool noclip)
    {
        using var game = Pushed();
        var player = Assert.IsType<CharacterObject>(game.Server[game.Client.PlayerObject]);
        if (noclip)
        { game.Server.Send(player.Index, new ObjectMessage(GameMessages.SetCharacterFlags, (int)CharacterFlags.Noclip)); }
        else
        {
            var revision = player.State.PlacementRevision;
            var place = game.Server.WorldMatrix(player.Index); place.Translation += Vector3.UnitY * 3;
            Assert.True(game.Server.Physics.Place(player.Index, place));
            game.Server.Send(player.Index, new ObjectMessage(GameMessages.Teleported));
            Assert.NotEqual(revision, player.State.PlacementRevision);
        }
        // Первая принятая граница, до следующего предсказания.
        var cleared = false;
        game.Client.UpdateApplied = _ =>
        {
            var own = game.Client[game.Client.PlayerObject];
            if (own is null) { return; }
            var state = MemoryMarshal.Read<CharacterState>(own.State);
            if (noclip ? (own.Core.Flags & CharacterFlags.Noclip) != 0 : state.PlacementRevision == player.State.PlacementRevision)
            { Assert.Equal(Vector3.Zero, game.Client.Prediction.VisualOffset); cleared = true; }
        };
        for (var frame = 0; frame < 4 && !cleared; frame++) { game.Frame(); }
        Assert.True(cleared);
    }

    [Fact]
    public void LargeCorrectionSnapsAndTheTogglePreservesEverySimulationCheck()
    {
        using var smooth = GamePlay.In([], lag: 2);
        using var raw = GamePlay.In([], lag: 2);
        raw.Client.Prediction.SmoothingEnabled = false;
        smooth.Settle(); raw.Settle();
        var smoothChecks = new List<PredictionCheck>(); var rawChecks = new List<PredictionCheck>();
        smooth.Client.Prediction.Checked = smoothChecks.Add; raw.Client.Prediction.Checked = rawChecks.Add;
        for (var frame = 0; frame < 15; frame++)
        {
            if (frame == 1)
            {
                foreach (var game in new[] { smooth, raw })
                {
                    var place = game.Server.WorldMatrix(game.Client.PlayerObject);
                    place.Translation += Vector3.UnitX * 200;
                    Assert.True(game.Server.Physics.Place(game.Client.PlayerObject, place));
                }
            }
            smooth.Frame(); raw.Frame();
            Assert.Equal(smooth.Head, raw.Head);
            Assert.Equal(smooth.Client.Prediction.Checks, raw.Client.Prediction.Checks);
            Assert.Equal(smooth.Client.Prediction.Misses, raw.Client.Prediction.Misses);
            Assert.Equal(Vector3.Zero, smooth.Client.Prediction.VisualOffset);
        }
        Assert.Contains(smoothChecks, check => check.Distance > ClientPrediction.SmoothingThreshold);
        Assert.Equal(rawChecks, smoothChecks);
    }

    private static GamePlay Pushed(bool firstPerson = false)
    {
        var game = GamePlay.In([], lag: 2);
        if (firstPerson)
        { CharacterClient.CameraSettings(game.Client).Mode = 0; CharacterClient.CameraSettings(game.Client).ThirdPerson = false; }
        game.Settle();
        game.Server.Send(game.Client.PlayerObject, new ObjectMessage(GameMessages.Damage, Sender: game.Client.PlayerObject,
            Data: new DamageInfo(0, DamageType.None) { Force = Vector3.UnitX * 7 }));
        for (var frame = 0; frame < 6 && game.Client.Prediction.VisualOffset == Vector3.Zero; frame++) { game.Frame(); }
        Assert.NotEqual(Vector3.Zero, game.Client.Prediction.VisualOffset);
        return game;
    }

    [Fact]
    public void PackedPlayerEventsKeepEachOtherAndHideImpactFromOtherPlayers()
    {
        var state = CharacterState.Default;
        Assert.Equal(-1, state.PlayerNumber);
        Assert.Equal(-1, state.ServerImpactTick);
        state.PlacementRevision = ushort.MaxValue;
        state.ServerImpactTick = int.MaxValue;
        state.PlayerNumber = 15;
        Assert.Equal(ushort.MaxValue, state.PlacementRevision);
        Assert.Equal(int.MaxValue, state.ServerImpactTick);
        Assert.Equal(15, state.PlayerNumber);
        state.ServerImpactTick = -1;
        state.PlayerNumber = -1;
        Assert.Equal(ushort.MaxValue, state.PlacementRevision);
        Assert.Equal(-1, state.ServerImpactTick);
        Assert.Equal(-1, state.PlayerNumber);
        state.ServerImpactTick = 37;
        var others = state.ForOthers();
        Assert.Equal(-1, others.ServerImpactTick);
        Assert.Equal(state.PlayerNumber, others.PlayerNumber);
        Assert.Equal(state.PlacementRevision, others.PlacementRevision);
    }

    [Theory]
    [InlineData(0)] [InlineData(1)]
    public void ServerPushIsReplicatedAndEveryConfirmedMissReportsItsImpactAge(int amount)
    {
        using var game = GamePlay.In([], lag: 2);
        game.Settle();
        var player = Assert.IsType<CharacterObject>(game.Server[game.Client.PlayerObject]);
        var checks = new List<PredictionCheck>();
        game.Client.Prediction.Checked = checks.Add;
        player.Rpg.Attribute("health").Current = player.Rpg.Attribute("maxhealth").Current = 100;
        var impactTick = game.Server.Tick;
        game.Server.Send(player.Index, new ObjectMessage(GameMessages.Damage, Sender: player.Index,
            Data: new DamageInfo((ushort)amount, DamageType.None) { Force = new Vector3(7, 0, 0) }));
        Assert.Equal(impactTick, player.State.ServerImpactTick);
        for (var frame = 0; frame < 12; frame++) { game.Frame(); }
        Assert.Equal(impactTick, MemoryMarshal.Read<CharacterState>(game.Client[game.Client.PlayerObject]!.State).ServerImpactTick);
        var misses = checks.Where(check => check.Distance > ClientPrediction.MissTolerance).ToArray();
        Assert.NotEmpty(misses);
        Assert.All(misses, check =>
        {
            Assert.Equal(check.Tick - impactTick, check.ImpactAge);
            Assert.InRange(check.ImpactAge, 0, CharacterClient.ServerImpactWindowTicks);
            Assert.True(CharacterClient.IsServerImpactMiss(check));
        });
        Assert.Equal(misses.Length, game.Client.Prediction.Misses);
        Assert.True(game.Head.X > 0);
    }

    [Fact]
    public void RejectedDamageDoesNotMarkImpactAndPositiveStunDoes()
    {
        using var game = GamePlay.In([]);
        var player = Assert.IsType<CharacterObject>(game.Server[game.Client.PlayerObject]);
        game.Server.Send(player.Index, new ObjectMessage(GameMessages.Immortal, 1));
        game.Server.Send(player.Index, new ObjectMessage(GameMessages.Damage,
            Data: new DamageInfo(10, DamageType.None) { Force = Vector3.UnitX }));
        Assert.Equal(-1, player.State.ServerImpactTick);
        game.Server.Send(player.Index, new ObjectMessage(GameMessages.Stun, 0));
        Assert.Equal(-1, player.State.ServerImpactTick);
        game.Server.Send(player.Index, new ObjectMessage(GameMessages.Stun, 3));
        Assert.Equal(game.Server.Tick, player.State.ServerImpactTick);
        Assert.True(player.Rpg.Attribute("wait").Current >= 3);
    }
}
