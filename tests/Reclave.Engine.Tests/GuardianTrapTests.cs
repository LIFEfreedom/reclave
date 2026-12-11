using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The_Guardian's point of no return in coop (decisions.md 53): trapped_s, fired by the player who
/// crosses #726, puts the living partners on the near side of the barrier trapped_gfx beside him.
/// </summary>
public sealed class GuardianTrapTests
{
    private static TemplateLibrary Templates() => TemplateLibrary.FromNodes(RegistryText.Parse("""
        *Player_Paladin { *CLASSNAME Character *RPGOBJECT char *PHYS_WIDTH 13 }
        *EnclaveDM { *classname P3DM }
        """).Children);

    private static readonly (string Key, string Value)[][] Objects =
    [
        [("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0")],
        [("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "-60,-60,0")],
        [("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "-60,60,0")],
        [("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "60,-60,0")],
        [("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "60,60,0")],
        // The barrier across y = 0 and the relay that #726 fires.
        [("CLASSNAME", "Engine_Path"), ("TARGETNAME", "trapped_gfx"), ("FLAGS", "WaitSpawn"), ("ORIGIN", "0,0,40")],
        [("CLASSNAME", "Engine_Path"), ("TARGETNAME", "trapped_s"), ("ORIGIN", "0,80,40")],
    ];

    internal static (Harness Harness, CharacterObject[] Players) Start(string world, params (string Key, string Value)[][] extra) =>
        Start(world, match: true, extra);

    private static (Harness Harness, CharacterObject[] Players) Start(string world, bool match, params (string Key, string Value)[][] extra)
    {
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "guardian-trap-no-install"), Templates());
        files.AddWorld(world, TestBsp.Level(100, 200, [], [.. Objects, .. extra]));
        var mode = GameModes.Make(Templates(), "DM", RegistryText.Parse("*roundcountdown 0"),
            RegistryText.Parse("*gameclass EnclaveDM\n*defaultrespawntime 10"));
        var harness = new Harness(0, files: files, level: [], world: "Initial",
            serverOptions: match ? mode.Options() : new ServerOptions { GameClass = "GameCampaign" });
        harness.World.ChangeWorld(world);
        foreach (var name in (string[])["Ann", "Bob", "Cid"])
        { harness.Connect(name, new ClientSessionOptions { Variables = [new("NAME", name)], Build = "tests" }); }
        harness.Load();
        harness.Frame(2);
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        var players = Enumerable.Range(0, 3).Select(c => Assert.IsType<CharacterObject>(harness.World[game.Records[c].Object])).ToArray();
        // Ann has crossed into the trap, Bob is still before the door, Cid is past the barrier too.
        foreach (var (player, x, y) in new[] { (players[0], 30f, 60f), (players[1], -30f, -30f), (players[2], -30f, 60f) })
        {
            // Off the starts, so none stands in the way of another.
            Assert.True(harness.World.Physics.PlaceAt(player.Index, new Vector3(x, y, harness.World.WorldMatrix(player.Index).Translation.Z)));
        }

        return (harness, players);
    }

    private static Vector3 At(Harness harness, CharacterObject player) => harness.World.WorldMatrix(player.Index).Translation;

    private static void Fire(Harness harness, CharacterObject activator) => harness.World.Send(
        harness.World.FindAll("trapped_s").Single().Index, new ObjectMessage(ObjectMessages.Impulse, 1, 0, activator.Index));

    [Fact]
    public void ThePartnerBeforeTheBarrierIsPutBesideTheOneWhoSprangTheTrap()
    {
        var (harness, players) = Start("The_Guardian");
        using var _ = harness;
        var cid = At(harness, players[2]);
        Fire(harness, players[0]);
        var ann = At(harness, players[0]);
        var bob = At(harness, players[1]);
        Assert.True(bob.Y > 0, $"Bob {bob} stayed before the barrier");
        Assert.InRange(Vector2.Distance(new Vector2(ann.X, ann.Y), new Vector2(bob.X, bob.Y)), 1, 100);
        Assert.False(players[1].IsWaitingForPlace);
        // Past the barrier already: stays where he is.
        Assert.Equal(cid, At(harness, players[2]));
    }

    // ReviewV10 W-6: who came in after the trap stood at the starts, before the barrier, for good.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterTheTrapAPlayerEntersPastTheBarrier(bool alone)
    {
        var (harness, players) = Start("The_Guardian", match: false);
        using var _ = harness;
        Fire(harness, players[0]);
        if (alone)
        {
            // Nobody alive past the barrier: where the trap was sprung.
            foreach (var player in players) { player.Die(-1, DamageType.None); }
        }

        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        // Often enough not to come out past the barrier by the luck of a random start.
        for (var entry = 0; entry < 8; entry++)
        {
            game.Records[1].RespawnRequested = true;
            harness.Frame(3);
            var bob = Assert.IsType<CharacterObject>(harness.World[game.Records[1].Object]);
            Assert.NotSame(players[1], bob);
            Assert.False(bob.IsDead);
            Assert.True(At(harness, bob).Y > 0, $"Bob entered at {At(harness, bob)}");
        }
    }

    [Fact]
    public void ThePathOfTheSameNameElsewhereMovesNobody()
    {
        var (harness, players) = Start("Arena");
        using var _ = harness;
        var bob = At(harness, players[1]);
        Fire(harness, players[0]);
        Assert.Equal(bob, At(harness, players[1]));
    }
}
