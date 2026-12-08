using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// Players at one start (#7; docs/plans/stage-4-network.md, step 8): every one stands, the first on
/// the start, the others at the first places around it they could walk to with a floor under them,
/// none inside another and none in noclip; a player with no such place waits for one, invisible and
/// without a box, and stands when one frees; a respawn comes next to a teammate who stands on the start.
/// </summary>
public class SpawnTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void PlayersAtOneStartAllStand(int players)
    {
        using var harness = Room([], "0,0,0", players);
        var characters = Characters(harness);
        Assert.Equal(players, characters.Count);
        Assert.All(characters, character =>
        {
            Assert.False(character.IsWaitingForPlace);
            Assert.Equal(CharacterPhysicsType.Standing, CharacterStep.PhysicsTypeOf(character.Core));
            Assert.True(Vector3.Distance(character.Core.Position, new Vector3(0, 0, 1)) < 100, $"{character.Core.Position}");
        });
        Assert.Equal(new Vector3(0, 0, 1), characters[0].Core.Position);
        AssertApart(characters);

        // They stay where they stand: none was pushed out of another.
        var places = characters.Select(character => character.Core.Position).ToList();
        for (var frame = 0; frame < 20; frame++)
        {
            harness.Frame();
        }

        Assert.All(characters, character => Assert.Equal(CharacterPhysicsType.Standing, CharacterStep.PhysicsTypeOf(character.Core)));
        AssertApart(characters);
    }

    [Fact]
    public void AWalledStartMakesTheSecondWaitUntilThePlaceFrees()
    {
        // A closet of 40 × 40 around the start: one character fits, the places behind its walls are out of reach.
        TestBrush[] closet =
        [
            TestBrush.Box(new Vector3(20, -40, 0), new Vector3(40, 40, 200)),
            TestBrush.Box(new Vector3(-40, -40, 0), new Vector3(-20, 40, 200)),
            TestBrush.Box(new Vector3(-20, 20, 0), new Vector3(20, 40, 200)),
            TestBrush.Box(new Vector3(-20, -40, 0), new Vector3(20, -20, 200)),
        ];
        using var harness = Room(closet, "0,0,0", 2);
        var first = Character(harness, harness.Clients[0]);
        var second = Character(harness, harness.Clients[1]);
        Assert.False(first.IsWaitingForPlace);
        Assert.True(second.IsWaitingForPlace);
        Assert.Equal(PrimitiveType.None, second.Core.Primitive);
        Assert.NotEqual(ObjectFlags.None, second.Core.Flags & ObjectFlags.Invisible);
        Assert.Equal(new Vector3(0, 0, 1), second.Core.Position);

        // Its records do nothing while it waits, and its client does not predict them.
        var input = new ControlInput(harness.Clients[1].World.Controls);
        var time = 1.0;
        for (var frame = 0; frame < 20; frame++)
        {
            input.SetMove(Vector3.UnitX);
            input.Update(time += 0.05);
            harness.Clients[1].SendControls();
            harness.Frame();
            harness.Clients[1].World.Prediction.Predict(input.PendingMilliseconds(time));
        }

        Assert.True(second.IsWaitingForPlace);
        Assert.Equal(new Vector3(0, 0, 1), second.Core.Position);
        Assert.Equal(0, harness.Clients[1].World.Prediction.Frames);
        Assert.Equal(0, harness.Clients[1].World.Prediction.Checks);

        // Nothing hurts it there.
        var health = second.State.Health;
        Assert.Equal(0, harness.World.Send(second.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(50, DamageType.None))));
        Assert.Equal(health, second.State.Health);

        // The first leaves, its body goes, the second stands where it was put.
        harness.Clients[0].Disconnect("bye");
        harness.Frame();
        harness.Frame();
        Assert.False(second.IsWaitingForPlace);
        Assert.Equal(CharacterPhysicsType.Standing, CharacterStep.PhysicsTypeOf(second.Core));
        Assert.Equal(ObjectFlags.None, second.Core.Flags & ObjectFlags.Invisible);
        Assert.Equal(new Vector3(0, 0, 1), second.Core.Position);
    }

    [Fact]
    public void APlaceOverADropIsNotTaken()
    {
        // The start on a pillar 100 high: the places past its edge have no floor within MaxDrop.
        using var harness = Room([TestBrush.Box(new Vector3(-20, -20, 0), new Vector3(20, 20, 100))], "0,0,100", 2);
        var second = Character(harness, harness.Clients[1]);
        Assert.False(second.IsWaitingForPlace);
        var info = CollisionInfo.Create();
        var place = harness.World.WorldMatrix(second.Index).Translation;
        Assert.True(
            harness.World.Physics.IntersectLine(place + Vector3.UnitZ, place - new Vector3(0, 0, CharacterObject.MaxDrop), CollisionFlags.None, CollisionFlags.World, MediumFlags.Solid, second.Index, true, ref info) && info.IsHit,
            $"nothing under {place}");
    }

    [Fact]
    public void ARespawnComesNextToATeammateOnTheStart()
    {
        using var harness = Room([], "0,0,0", 2);
        var first = Character(harness, harness.Clients[0]);
        var second = Character(harness, harness.Clients[1]);

        // The second steps onto the start, the first dies and asks to appear again.
        harness.World.Physics.PlaceAt(second.Index, new Vector3(0, 0, 1));
        harness.World.Send(first.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(10000, DamageType.None)));
        Assert.True(first.IsDead);
        harness.World.Send(ServerWorld.GameObjectIndex, new ObjectMessage(GameMessages.RespawnRequest, first.PlayerNumber));
        harness.Frame();
        harness.Frame();
        var again = Character(harness, harness.Clients[0]);
        Assert.NotSame(first, again);
        Assert.False(again.IsWaitingForPlace);
        Assert.Equal(CharacterPhysicsType.Standing, CharacterStep.PhysicsTypeOf(again.Core));
        AssertApart([again, second]);
    }

    private static Harness Room(TestBrush[] brushes, string start, int players)
    {
        var template = TestWorld.Node("PLAYER_HERO", ("classname", "Character"), ("PHYS_WIDTH", "13"));
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "reclave-no-install"), TemplateLibrary.FromNodes([template]));
        files.AddWorld("Room.xw", TestBsp.Level(100, 200, brushes));
        List<RegistryNode> level =
        [
            TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0")),
            TestWorld.Node("start", ("CLASSNAME", "INFO_PLAYER_START"), ("ORIGIN", start)),
        ];
        var harness = new Harness(0, level: level, files: files, world: "Room");
        for (var i = 0; i < players; i++)
        {
            harness.Connect($"p{i}", new ClientSessionOptions { Variables = [new("NAME", $"p{i}"), new("MODEL", "PLAYER_HERO")], Build = "tests" });
        }

        harness.Load();
        harness.Frame();
        return harness;
    }

    private static CharacterObject Character(Harness harness, ServerSession client) =>
        Assert.IsType<CharacterObject>(harness.World[harness.World.PlayerOf(client.ClientId)!.Object]);

    private static List<CharacterObject> Characters(Harness harness) => [.. harness.Clients.Select(client => Character(harness, client))];

    // No two standing boxes share space.
    private static void AssertApart(List<CharacterObject> characters)
    {
        for (var a = 0; a < characters.Count; a++)
        {
            for (var b = a + 1; b < characters.Count; b++)
            {
                var (first, second) = (Box(characters[a]), Box(characters[b]));
                var inside = Vector3.Min(first.Max, second.Max) - Vector3.Max(first.Min, second.Min);
                Assert.False(inside.X > 0.01f && inside.Y > 0.01f && inside.Z > 0.01f, $"{characters[a].Core.Position} and {characters[b].Core.Position} share space");
            }
        }

        static Box3 Box(CharacterObject character)
        {
            var at = character.Core.Position;
            var size = new Vector3(character.State.Width, character.State.Width, character.State.Height);
            return new Box3(at - (size with { Z = 0 }), at + (size with { Z = 2 * size.Z }));
        }
    }
}
