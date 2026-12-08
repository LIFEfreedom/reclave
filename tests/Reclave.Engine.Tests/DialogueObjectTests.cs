using System.Numerics;
using System.Runtime.InteropServices;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Sounds;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class DialogueObjectTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void ScriptSpeakerReplicatesTextAndPlaysPointSoundWithoutCharacterVoice(int lag)
    {
        var block = new RegistryNode("dialogue", "");
        var speech = new RegistryNode("47", "narrator"); speech.SetValue("TEXT", "first"); block.Add(speech);
        var text = new RegistryNode("48", ""); text.SetValue("TEXT", "next"); block.Add(text);
        block.Add(new("49", "only_sound"));
        using var game = GamePlay.With([], files => files.AddDialogue("Narrator", Dialogue.Merge("Narrator", ["Narrator"], [block])), lag);
        var output = new Sounds(); game.Client.Sound = output;
        var index = game.Server.Create(TestWorld.Node("narr", ("CLASSNAME", "RPG"), ("TARGETNAME", "narr"),
            ("ORIGIN", "100,0,1"), ("DIALOGUE", "Narrator")));
        var speaker = Assert.IsType<DialogueObject>(game.Server[index]);
        game.Frame(4);
        Assert.Null(SubtitlePresentation.Select(game.Client, new(100, 0, 1)));
        SimpleMessage.Parse("0x100C;narr;47").Send(game.Server, game.Client.PlayerObject, game.Client.PlayerObject);
        for (var i = 0; i < 4; i++) { game.Frame(); }
        Assert.IsType<DialogueClient>(game.Client[index]!.Class);
        var sound = Assert.Single(output.Played);
        Assert.Equal("SND:narrator", game.Client.Resources.NameOf(sound.Sound));
        Assert.Equal(0, sound.Mode); Assert.Equal(new Vector3(100, 0, 1), sound.Position);
        Assert.Equal(0, output.Voices);
        Assert.Equal("first", SubtitlePresentation.Select(game.Client, new(100, 0, 1))!.Value.Item.Text);
        var firstTick = speaker.State.SubtitleTick;
        Assert.Equal(1, game.Server.Send(index, new(GameMessages.CharacterSound, 48)));
        for (var i = 0; i < 4; i++) { game.Frame(); }
        Assert.Equal("next", SubtitlePresentation.Select(game.Client, new(100, 0, 1))!.Value.Item.Text);
        Assert.True(speaker.State.SubtitleTick > firstTick); Assert.Single(output.Played);
        Assert.Equal(1, game.Server.Send(index, new(GameMessages.CharacterSound, 49)));
        Assert.Equal(0, game.Server.Send(index, new(GameMessages.CharacterSound, 500)));
        for (var i = 0; i < 4; i++) { game.Frame(); }
        Assert.Equal(2, output.Played.Count); Assert.Equal(0, output.Voices);
        var received = MemoryMarshal.Read<DialogueState>(game.Client[index]!.State);
        Assert.Equal(speaker.State, received); Assert.Equal(48, received.SubtitleLine);
        Assert.Null(SubtitlePresentation.Select(game.Client, new(612, 0, 1)));
        Assert.Null(SubtitlePresentation.Select(game.Client, new(100, 0, 1), subtitlesOff: true));
    }

    [Fact]
    public void SpeakerWithoutDialogueRejectsLineAndDoesNotShowDefaultText()
    {
        using var game = GamePlay.In([]);
        var index = game.Server.Create(TestWorld.Node("empty", ("CLASSNAME", "RPG")));
        var speaker = Assert.IsType<DialogueObject>(game.Server[index]);
        Assert.Equal(0, game.Server.Send(index, new(GameMessages.CharacterSound, 1)));
        Assert.Equal(-1, speaker.State.SubtitleLine); Assert.Equal(0, speaker.State.Dialogue);
    }

    private sealed class Sounds : ISoundOutput
    {
        public List<SoundEvent> Played { get; } = [];
        public int Voices { get; private set; }
        public void Play(in SoundEvent sound) => Played.Add(sound);
        public void Speak(int index, int sound, Vector3 position) => Voices++;
        public void Loop(int index, int slot, int sound, Vector3 position) { }
        public void PlayOwn(string sound, Vector3 position) { }
    }
}
