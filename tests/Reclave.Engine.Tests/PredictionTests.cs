using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Worlds;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Transport;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The prediction of the character a client plays and its camera, through the in-memory queue
/// (docs/architecture.md §Клиент, <c>Prediction</c>; analysis/gameplay/physics.md §Три режима
/// предсказания; character.md §Камера): the head runs ahead of the server over the records it has
/// not confirmed and agrees with it once it does; the server's copy stays as it came; the camera
/// stands behind the head and comes in before walls.
/// </summary>
public class PredictionTests
{
    [Fact]
    public void BlockStanceIsPredictedFromTheReplicatedShieldFlags()
    {
        var side = new PredictionSide();
        var state = CharacterState.Default with { ShieldFlags = CharacterItemFlags.CanBlock };
        var motion = CharacterMotion.Default;
        Assert.True(CharacterStep.ApplyRecord(side, 1, ref state, ref motion, ControlRecord.Buttons(ControlButtons.Attack2)));
        Assert.NotEqual(ObjectFlags.None, side.Value.Flags & CharacterFlags.Blocking);
        Assert.True(CharacterStep.ApplyRecord(side, 1, ref state, ref motion, ControlRecord.Buttons(ControlButtons.None)));
        Assert.Equal(ObjectFlags.None, side.Value.Flags & CharacterFlags.Blocking);
    }

    [Fact]
    public void ThePredictionStartsFromTheMoveTheServerHas()
    {
        // The client walks before it has a head to predict: the server has taken the move record by
        // the time the first copy starts. The move vector (cd+468) goes to the owner, so the copy
        // steps with it from the start; the original took it from the records it predicted and the
        // first frames missed.
        using var game = GamePlay.Walking(lag: 2);
        for (var frame = 0; frame < 10; frame++)
        {
            game.Frame();
        }

        var prediction = game.Client.Prediction;
        Assert.True(prediction.Checks > 10, $"{prediction.Checks} checks");
        Assert.True(prediction.Misses == 0, $"{prediction.Misses} misses, the last by {prediction.LastMiss}");
    }

    [Fact]
    public void ThePredictionAgreesWithTheServer()
    {
        // Updates two ticks late, as over a network: whole frames are predicted before the server takes them.
        using var game = GamePlay.In([], lag: 2);
        for (var frame = 0; frame < 90; frame++)
        {
            game.Input.SetMove(frame is >= 10 and < 50 ? Vector3.UnitX : frame is >= 70 and < 80 ? new Vector3(0, 0.5f, 0) : Vector3.Zero);
            Hold(game.Input, ControlButtons.Jump, frame is 20 or 21 or 40);
            Hold(game.Input, ControlButtons.Crouch, frame is >= 44 and < 58);
            if (frame % 7 == 3)
            {
                game.Input.Look(40, frame % 2 == 0 ? 10 : -10);
            }

            game.Frame();
        }

        var prediction = game.Client.Prediction;
        Assert.True(prediction.Checks > 60, $"{prediction.Checks} checks");
        Assert.True(prediction.Misses == 0, $"{prediction.Misses} misses of {prediction.Checks}, the last by {prediction.LastMiss}");
        Assert.True(new Vector2(game.Head.X, game.Head.Y).Length() > 50, $"{game.Head}");
    }

    [Fact]
    public void TheHeadRunsAheadOfTheServer()
    {
        using var game = GamePlay.In([]);
        var index = game.Client.PlayerObject;
        var mirror = game.Client[index]!.Core.LocalMatrix;

        // Records the server has not taken yet move the head, not the server's copy.
        game.Input.SetMove(Vector3.UnitX);
        for (var frame = 0; frame < 4; frame++)
        {
            game.Frame(ticks: 0);
        }

        Assert.Equal(mirror, game.Client[index]!.Core.LocalMatrix);
        Assert.True(game.Head.X - mirror.Translation.X > 10, $"{game.Head} against {mirror.Translation}");
        Assert.Equal(game.Head, game.Client.Physics.WorldMatrix(index).Translation);

        // The server catches up and agrees.
        for (var frame = 0; frame < 8; frame++)
        {
            game.Frame();
        }

        Assert.True(game.Client.Prediction.Misses == 0, $"missed by {game.Client.Prediction.LastMiss}");
        Assert.True(game.Client[index]!.Core.LocalMatrix.Translation.X > mirror.Translation.X + 10);
    }

    [Fact]
    public void TheCameraStandsBehindTheHeadAndComesInBeforeAWall()
    {
        // Mode 1: 64 up to the eye, then (0, −20, −80) in the camera's axes, 0.95 of it.
        using var open = GamePlay.In([]);
        open.Settle();
        Assert.True(open.Client.TryGetCamera(out var camera));
        var behind = camera.Matrix.Translation - open.Head;
        Assert.Equal(-80 * 0.95f, behind.X, 0);
        Assert.Equal(0, behind.Y, 1);
        Assert.Equal(64 + (20 * 0.95f), behind.Z, 0);
        Assert.Equal(1, camera.Matrix.M11, 3);
        Assert.Equal(90, camera.FieldOfView, 3);
        Assert.Equal(5000, camera.FarPlane);

        // First person: the eye itself.
        CharacterClient.CameraSettings(open.Client).Mode = 0;
        open.Settle();
        Assert.True(open.Client.TryGetCamera(out camera));
        Assert.True(Vector3.Distance(camera.Matrix.Translation, open.Head + new Vector3(0, 0, 64)) < 0.5f, $"{camera.Matrix.Translation - open.Head}");

        // A wall 40 behind: the camera stays in front of it.
        using var walled = GamePlay.In([TestBrush.Box(new Vector3(-60, -100, 0), new Vector3(-40, 100, 200))]);
        walled.Settle();
        Assert.True(walled.Client.TryGetCamera(out camera));
        Assert.True(camera.Matrix.Translation.X > -40 + walled.Head.X, $"{camera.Matrix.Translation} for a head at {walled.Head}");
    }

    [Theory]
    [InlineData("gamephysics+pushing", true)]
    [InlineData("gamephysics", false)]
    public void APlatformCarriesThePredictedPlayerAsTheServerDoes(string flags, bool rides)
    {
        // Open question 10: a gamephysics platform going 100 along +Y in a second with the player on
        // it. The prediction puts it where its path will have it (docs/architecture.md §Физика): one
        // that pushes carries the player there as on the server, one that is only put there does not.
        var paths = new[] { new[] { new[] { new PathKey(0, new Vector3(0, 0, 50), Quaternion.Identity), new PathKey(1, new Vector3(0, 100, 50), Quaternion.Identity) } } };
        using var game = GamePlay.In(
            [],
            lag: 2,
            world: TestBsp.RoomWorld(paths, TestBsp.Block(TestBrush.Box(new Vector3(-48, -48, -4), new Vector3(48, 48, 4)))),
            start: "0,0,60",
            TestWorld.Node("lift", ("CLASSNAME", "engine_path"), ("TARGETNAME", "lift"), ("ORIGIN", "0,0,50"), ("BSPMODELINDEX", "1"), ("RESOURCEDATA", "0"), ("FLAGS", flags)));
        var lift = game.Server.FindAll("LIFT")[0];
        var checks = game.Client.Prediction.Checks;
        game.Server.Send(lift.Index, new ObjectMessage(ObjectMessages.Impulse, 1));
        for (var frame = 0; frame < 16; frame++)
        {
            game.Frame();
        }

        var player = game.Server.WorldMatrix(game.Server.Players[0]!.Object).Translation;
        Assert.True(rides ? player.Y > 40 : player.Y < 1, $"{player}");
        var prediction = game.Client.Prediction;
        Assert.True(prediction.Checks - checks >= 12, $"{prediction.Checks - checks} checks");
        Assert.True(prediction.Misses == 0, $"{prediction.Misses} misses, the last by {prediction.LastMiss}");
    }

    [Theory]
    [InlineData("0,0,60", 1)]
    [InlineData("3000,0,60", 0)]
    public void OnlyPlatformsNearTheObjectStandWhereTheirPathsWillHaveThem(string start, int arranged)
    {
        // Decision of 2026-10-01: every frame re-placed every gamephysics platform of the world for
        // every predicted frame; now only those within reach of the played object.
        var paths = new[] { new[] { new[] { new PathKey(0, new Vector3(0, 0, 50), Quaternion.Identity), new PathKey(1, new Vector3(0, 100, 50), Quaternion.Identity) } } };
        using var game = GamePlay.In(
            [],
            0,
            TestBsp.RoomWorld(paths, TestBsp.Block(TestBrush.Box(new Vector3(-48, -48, -4), new Vector3(48, 48, 4)))),
            start,
            TestWorld.Node("lift", ("CLASSNAME", "engine_path"), ("TARGETNAME", "lift"), ("ORIGIN", "0,0,50"), ("BSPMODELINDEX", "1"), ("RESOURCEDATA", "0"), ("FLAGS", "gamephysics+pushing")));
        game.Frame();
        Assert.Equal(arranged, game.Client.Prediction.Arranged);
    }

    [Fact]
    public void FramesWithoutRecordsAfterARecordAreCheckedAsTheServerCutThem()
    {
        // A host hitch makes one record longer than a frame: the server takes the record's frame and
        // the empty frames after it in one tick and says so by the remainder. The prediction kept a
        // place only for the record's frame and counted a miss of the walk in the empty ones.
        using var game = GamePlay.Over(new LinkProfile { Latency = 0.06 });
        game.Input.SetMove(-Vector3.UnitX * 0.5f);
        for (var frame = 0; frame < 3; frame++)
        {
            game.Frame();
        }

        var checks = game.Client.Prediction.Checks;
        game.Time.Now += 0.135;
        game.Frame(0);
        game.Frame(3);

        // Six frames: the server keeps one frame of the hitch's bunch back a tick (archive #21).
        for (var frame = 0; frame < 6; frame++)
        {
            game.Frame();
        }

        var prediction = game.Client.Prediction;
        Assert.True(prediction.Checks - checks >= 4, $"{prediction.Checks - checks} checks");
        Assert.True(prediction.Misses == 0, $"{prediction.Misses} misses, the last by {prediction.LastMiss}");
        Assert.True(game.Server.WorldMatrix(game.Server.Players[0]!.Object).Translation.X < -20);
    }

    [Fact]
    public void AClimbedStairRaisesTheEyeOnItsSpring()
    {
        // 10157520 lowers the dip and the body's step spring by a stair the predicted copy climbs, and
        // 1013BF40 springs them back: the eye rose the whole 10 in one frame without it.
        using var game = GamePlay.In([TestBrush.Box(new Vector3(40, -100, -10), new Vector3(100, 100, 10))]);
        game.Settle();
        game.Input.SetMove(Vector3.UnitX * 0.5f);
        var heads = new List<float>();
        var eyes = new List<float>();
        for (var frame = 0; frame < 30; frame++)
        {
            game.Frame();
            Assert.True(game.Client.TryGetCamera(out var camera));
            heads.Add(game.Head.Z);
            eyes.Add(camera.Matrix.Translation.Z);
        }

        var climb = heads.Zip(heads.Skip(1)).Select(pair => pair.Second - pair.First).Max();
        var rise = eyes.Zip(eyes.Skip(1)).Select(pair => pair.Second - pair.First).Max();
        Assert.True(climb > 8, $"the head climbed {climb} at most: {string.Join(", ", heads)}");
        Assert.True(rise < climb * 0.6f, $"the eye rose {rise} in a frame: {string.Join(", ", eyes)}");
        Assert.InRange(eyes[^1] - heads[^1], eyes[0] - heads[0] - 0.5f, eyes[0] - heads[0] + 0.5f);
    }

    private static void Hold(ControlInput input, ControlButtons button, bool held)
    {
        if (held)
        {
            input.Press(button);
        }
        else
        {
            input.Release(button);
        }
    }

    private sealed class PredictionSide : ICharacterSide
    {
        private ObjectCore _core;

        public ObjectCore Value => _core;
        public PhysicsWorld Physics => throw new NotSupportedException();
        public bool IsServer => false;
        public bool IsPredicting => true;
        public bool CheatsAllowed(int index) => false;
        public bool Exists(int index) => true;
        public ref ObjectCore Core(int index) => ref _core;
        public CollisionFlags IntersectNotify(int index) => CollisionFlags.None;
        public bool GameTakes(int character, in ControlRecord record) => false;
        public bool CharacterTakes(int character, in ControlRecord record) => false;
        public void Dialogue(int character, int line) { }
        public void Damage(int character, int damage, DamageType type, Vector3? point) { }
        public int Random(int count) => 0;
        public int Send(int target, in ObjectMessage message) => 0;
    }
}
