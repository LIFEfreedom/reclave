using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// A trigger_teleport whose exit is taken (decisions.md 61; ReviewV10 W-2): the single-player original
/// crushes whoever stands there (GC:100296D0), and in coop the second hero through killed the first.
/// </summary>
public sealed class CoopTeleportTests
{
    private static (Harness Harness, CharacterObject Traveller, CharacterObject Standing) Start(int team)
    {
        var (harness, players) = GuardianTrapTests.Start("Portals",
            [("CLASSNAME", "trigger_teleport"), ("TARGETNAME", "tele"), ("ORIGIN", "30,60,40"), ("PHYSPRIM0", "BOX,16,16,40,0,0,0,0,trigger,0"), ("TARGET", "exit"), ("TELEPORT_SILENT", "")],
            [("CLASSNAME", "info_teleport_destination"), ("TARGETNAME", "exit"), ("ORIGIN", "-30,-30,40")]);
        foreach (var player in players) { harness.World.Send(player.Index, new ObjectMessage(GameMessages.SetTeam, team)); }
        return (harness, players[0], players[1]);
    }

    private static void Enter(Harness harness, CharacterObject traveller)
    {
        var trigger = Assert.Single(harness.World.FindAll("tele")).Index;
        Assert.True(harness.World.Physics.Touches(traveller.Index, trigger));
        harness.World.Send(trigger, new ObjectMessage(PhysicsMessages.Intersection, traveller.Index));
    }

    private static Vector3 At(Harness harness, CharacterObject character) => harness.World.WorldMatrix(character.Index).Translation;

    [Fact]
    public void APartnerAtTheExitLivesAndTheTravellerStandsBesideHim()
    {
        var (harness, traveller, partner) = Start(0);
        using var _ = harness;
        var standing = At(harness, partner);
        var revision = traveller.State.PlacementRevision;
        Enter(harness, traveller);

        Assert.False(partner.IsDead);
        Assert.Equal(standing, At(harness, partner));
        Assert.False(traveller.IsDead);
        Assert.False(traveller.IsWaitingForPlace);
        Assert.InRange(Vector3.Distance(standing, At(harness, traveller)), 10, 100);
        Assert.NotEqual(revision, traveller.State.PlacementRevision);
    }

    [Fact]
    public void AnEnemyPlayerAtTheExitIsStillCrushed()
    {
        // The modes' team −4: the arena keeps its telefrag.
        var (harness, traveller, enemy) = Start(-4);
        using var _ = harness;
        var standing = At(harness, enemy);
        Enter(harness, traveller);
        Assert.True(enemy.IsDead);
        Assert.InRange(Vector3.Distance(standing, At(harness, traveller)), 0, 5);
    }

    [Fact]
    public void ACharacterOfTheLevelAtTheExitIsStillCrushed()
    {
        // A partner only means a player: an NPC of the same side gets no place in the original either.
        var (harness, traveller, partner) = Start(0);
        using var _ = harness;
        var place = At(harness, partner);
        Assert.True(harness.World.Physics.PlaceAt(partner.Index, new Vector3(60, -60, place.Z)));
        var npc = Assert.IsType<CharacterObject>(harness.World[harness.World.Create("Player_Paladin", Matrix4x4.CreateTranslation(place))]);
        harness.World.Send(npc.Index, new ObjectMessage(GameMessages.SetTeam, 0));
        Enter(harness, traveller);
        Assert.True(npc.IsDead);
        Assert.False(partner.IsDead);
    }
}
