using System.Runtime.CompilerServices;
using Reclave.Engine;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class RpgMessageTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void CharacterQueryReturnsLiveServerRpgAcrossClientUpdates(int lag)
    {
        Assert.Equal(0x2006, GameMessages.RpgQuery);
        using var game = GamePlay.In([], lag);
        game.Frame(4);
        var character = Assert.IsType<CharacterObject>(game.Server[game.Client.PlayerObject]);
        var answer = new StrongBox<RpgObject?>();
        Assert.Equal(1, game.Server.Send(character.Index, new(GameMessages.RpgQuery, Data: answer)));
        Assert.Same(character.Rpg, answer.Value);
        var health = character.State.Health;
        Assert.Equal(5, game.Server.Send(character.Index, new(GameMessages.Damage, Data: new DamageInfo(5, DamageType.None))));
        Assert.Equal(health - 5, Assert.IsType<RpgChar>(answer.Value).Attribute("health").Current);
        game.Frame(4);
        var next = new StrongBox<RpgObject?>();
        Assert.Equal(1, game.Server.Send(character.Index, new(GameMessages.RpgQuery, Data: next)));
        Assert.Same(answer.Value, next.Value);
        Assert.Equal(0, game.Server.Send(character.Index, new(GameMessages.RpgQuery)));
        var invalid = new StrongBox<int>(123);
        Assert.Equal(0, game.Server.Send(character.Index, new(GameMessages.RpgQuery, Data: invalid)));
        Assert.Equal(123, invalid.Value);
    }

    [Fact]
    public void SpeakerWithoutRpgClearsAnswerAndKeepsSubtitleState()
    {
        using var game = GamePlay.In([]);
        game.Frame(4);
        var character = Assert.IsType<CharacterObject>(game.Server[game.Client.PlayerObject]);
        var index = game.Server.Create(TestWorld.Node("speaker", ("CLASSNAME", "RPG")));
        var speaker = Assert.IsType<DialogueObject>(game.Server[index]);
        var before = speaker.State;
        var answer = new StrongBox<RpgObject?>(character.Rpg);
        Assert.Equal(0, game.Server.Send(index, new(GameMessages.RpgQuery, Data: answer)));
        Assert.Null(answer.Value); Assert.Null(speaker.Rpg); Assert.Equal(before, speaker.State);
        Assert.Equal(0, game.Server.Send(index, new(GameMessages.RpgQuery)));
    }

    [Fact]
    public void SpeakerCreatesRpgWithOverridesAndRecordsLiveTreeInSimulationState()
    {
        using var game = GamePlay.In([]);
        var keys = TestWorld.Node("speaker", ("CLASSNAME", "RPG"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_HEALTH", "73"), ("ATTRIB_MAXHEALTH", "110"));
        rpg.Value = "char"; keys.Add(rpg);
        var index = game.Server.Create(keys);
        var speaker = Assert.IsType<DialogueObject>(game.Server[index]);
        var answer = new StrongBox<RpgObject?>();
        Assert.Equal(1, game.Server.Send(index, new(GameMessages.RpgQuery, Data: answer)));
        var tree = Assert.IsType<RpgChar>(answer.Value);
        Assert.Same(speaker.Rpg, tree); Assert.Equal(73, tree.Attribute("health").Current);
        Assert.Equal(110, tree.Attribute("maxhealth").Current);
        var before = Simulation(speaker);
        tree.Attribute("health").Current = 17;
        Assert.NotEqual(before, Simulation(speaker));
        Assert.Equal(1, game.Server.Send(index, new(GameMessages.RpgQuery, Data: answer)));
        Assert.Same(tree, answer.Value); Assert.Equal(17, tree.Attribute("health").Current);
    }

    [Fact]
    public void SpeakerRpgQueryAcceptsItemTreeAndRejectsWrongOutputType()
    {
        using var game = GamePlay.In([]);
        var keys = TestWorld.Node("speaker", ("CLASSNAME", "RPG"), ("RPGOBJECT", "melee"));
        var index = game.Server.Create(keys);
        var answer = new StrongBox<RpgObject?>();
        Assert.Equal(1, game.Server.Send(index, new(GameMessages.RpgQuery, Data: answer)));
        Assert.IsType<RpgMelee>(answer.Value);
        var invalid = new StrongBox<int>(123);
        Assert.Equal(0, game.Server.Send(index, new(GameMessages.RpgQuery, Data: invalid)));
        Assert.Equal(123, invalid.Value);
    }

    [Fact]
    public void InvalidRpgTemplateDoesNotReturnPreviousAnswer()
    {
        using var game = GamePlay.In([]);
        game.Frame(4);
        var character = Assert.IsType<CharacterObject>(game.Server[game.Client.PlayerObject]);
        var index = game.Server.Create(TestWorld.Node("speaker", ("CLASSNAME", "RPG"), ("RPGOBJECT", "missing_rpg_template")));
        var answer = new StrongBox<RpgObject?>(character.Rpg);
        Assert.Equal(0, game.Server.Send(index, new(GameMessages.RpgQuery, Data: answer)));
        Assert.Null(answer.Value);
    }

    private static byte[] Simulation(DialogueObject speaker)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        speaker.WriteSimulationState(writer); writer.Flush();
        return stream.ToArray();
    }
}
