using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Reclave.Protocol;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// The time a character's MODEL0 surfaces run by (cd+1820): the Durzu's AI writes it (GC:10081510),
/// the core's word 0 carries it to clients, the client gives it to MODEL0 only (1015BB40).
/// </summary>
public sealed class CharacterSurfaceTimeTests
{
    [Fact]
    public void TheBodyTimeRoundTripsInTheCoreAndCostsItsFloatAndOneMaskByte()
    {
        var baseline = default(ObjectCore);
        var current = baseline;
        CharacterStep.SetSurfaceTime(ref current, 0.019999904f);
        var writer = new NetWriter(16);
        Assert.True(ObjectCore.WriteDelta(ref writer, in current, in baseline));
        // Word 0 is the core's field 13: a two-byte mask, then the float. Every other character
        // keeps it 0 and pays nothing; a third mask in CharacterState would cost every delta a byte.
        Assert.Equal(2 + 4, writer.Length);
        var copy = baseline;
        var reader = new NetReader(writer.Written);
        ObjectCore.ReadDelta(ref reader, ref copy);
        Assert.True(reader.End);
        Assert.Equal(BitConverter.SingleToUInt32Bits(0.019999904f), BitConverter.SingleToUInt32Bits(CharacterStep.SurfaceTimeOf(copy)));

        // The original's value at full health is −9.5e−8, not 0: it goes as written.
        CharacterStep.SetSurfaceTime(ref current, -9.536743E-08f);
        writer = new NetWriter(16);
        Assert.True(ObjectCore.WriteDelta(ref writer, in current, in copy));
        reader = new NetReader(writer.Written);
        ObjectCore.ReadDelta(ref reader, ref copy);
        Assert.Equal(-9.536743E-08f, CharacterStep.SurfaceTimeOf(copy));
    }

    [Fact]
    public void OnlyTheFirstModelRunsByTheBodyTime()
    {
        var core = default(ObjectCore);
        Assert.Equal(0, CharacterClient.SurfaceState(0, 400, core).Time0);
        CharacterStep.SetSurfaceTime(ref core, 3.5f);
        Assert.Equal(3.5f, CharacterClient.SurfaceState(0, 400, core).Time0);
        Assert.Equal(20, CharacterClient.SurfaceState(1, 400, core).Time0);
        Assert.Equal(20, CharacterClient.SurfaceState(2, 400, core).Time0);
    }

    [Fact]
    public void ClientsGetTheDurzusBodyTimeAndZeroForEveryoneElse()
    {
        var boss = TestWorld.Node("boss", ("CLASSNAME", "Character"), ("TARGETNAME", "boss"), ("AI_TYPE", "Durzu"), ("AI_ACTIVATED", "1"),
            ("AI_BEHAVIOUR", "Durzu"), ("ORIGIN", "0,0,40"), ("TEAM", "1"), ("AI_SIGHT", "0"), ("AI_HEARING", "0"), ("AI_IMMORTAL", "1"), ("PHYS_NOGRAVITY", "1"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_HEALTH", "2000"), ("ATTRIB_MAXHEALTH", "2000"));
        rpg.Value = "char";
        boss.Add(rpg);
        boss.Add(new("PROTECTION_FACTOR_SKIN", "0, All=0"));
        var level = TestWorld.Level();
        level.Add(boss);
        level.Add(TestWorld.Node("other", ("CLASSNAME", "Character"), ("TARGETNAME", "other"), ("AI_TYPE", "Character"), ("AI_ACTIVATED", "1"),
            ("ORIGIN", "64,0,40"), ("AI_SIGHT", "0"), ("AI_HEARING", "0"), ("PHYS_NOGRAVITY", "1")));
        using var game = new Harness(1, level: level);
        game.Load();
        game.Frame();
        var server = Assert.IsType<CharacterObject>(game.World.FindAll("boss").Single());
        game.World.Send(server.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(100, DamageType.Special)));
        Assert.Equal(1900, server.Rpg.Attribute("health").Current);

        // 1 900 of 2 000: the scale comes down to 0.985 in 15 ticks and holds there.
        game.Frame(30);
        var time = CharacterStep.SurfaceTimeOf(server.Core);
        Assert.InRange(time, .29f, .31f);
        var client = game.Clients[0].World;
        var copy = client[server.Index];
        Assert.NotNull(copy);
        Assert.Equal(BitConverter.SingleToUInt32Bits(time), BitConverter.SingleToUInt32Bits(CharacterClient.SurfaceState(0, 0, copy.Core).Time0));
        var other = Assert.IsType<CharacterObject>(game.World.FindAll("other").Single());
        Assert.Equal(0, other.Core.Data0);
        var otherCopy = client[other.Index];
        Assert.NotNull(otherCopy);
        Assert.Equal(0, CharacterClient.SurfaceState(0, 0, otherCopy.Core).Time0);
    }
}
