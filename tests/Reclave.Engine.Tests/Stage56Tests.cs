using System.Buffers.Binary;
using System.Numerics;
using Reclave.Audio;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Sounds;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

public class Stage56Tests
{
    [Fact]
    public void ScriptDialogueAndTextOnlyContinuationReachTheClient()
    {
        var block = new RegistryNode("dialogue", "");
        var speech = new RegistryNode("47", "voice56"); speech.SetValue("TEXT", "first"); block.Add(speech);
        var text = new RegistryNode("48", ""); text.SetValue("TEXT", "next"); block.Add(text);
        block.Add(new RegistryNode("49", "only_voice"));
        using var game = GamePlay.With([], files => files.AddDialogue("Stage56", Dialogue.Merge("Stage56", ["Stage56"], [block])));
        var output = new SoundRecorder(); game.Client.Sound = output;
        var index = game.Server.Create(TestWorld.Node("speaker", ("CLASSNAME", "Character"), ("ORIGIN", "100,0,1"), ("DIALOGUE", "Stage56")));
        game.Frame();
        game.Server.Send(index, new ObjectMessage(GameMessages.CharacterSound, 47));
        game.Frame();
        var voice = Assert.Single(output.Spoken);
        Assert.Equal("SND:voice56", game.Client.Resources.NameOf(voice.Sound));
        Assert.Equal(47, System.Runtime.InteropServices.MemoryMarshal.Read<CharacterState>(game.Client[index]!.State).SubtitleLine);
        var oldTick = System.Runtime.InteropServices.MemoryMarshal.Read<CharacterState>(game.Client[index]!.State).SubtitleTick;
        game.Server.Send(index, new ObjectMessage(GameMessages.CharacterSound, 48));
        game.Frame();
        Assert.Single(output.Spoken);
        Assert.Equal(48, System.Runtime.InteropServices.MemoryMarshal.Read<CharacterState>(game.Client[index]!.State).SubtitleLine);
        Assert.True(System.Runtime.InteropServices.MemoryMarshal.Read<CharacterState>(game.Client[index]!.State).SubtitleTick > oldTick);
        game.Server.Send(index, new ObjectMessage(GameMessages.CharacterSound, 49));
        game.Frame();
        Assert.Equal(2, output.Spoken.Count);
        Assert.Equal(48, System.Runtime.InteropServices.MemoryMarshal.Read<CharacterState>(game.Client[index]!.State).SubtitleLine);
        game.Server.Send(index, new ObjectMessage(GameMessages.CharacterSound, 500));
        game.Frame();
        Assert.Equal(48, System.Runtime.InteropServices.MemoryMarshal.Read<CharacterState>(game.Client[index]!.State).SubtitleLine);
        Assert.Equal(2, output.Spoken.Count);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(10)]
    [InlineData(1)]
    [InlineData(17)]
    public void PcmPeakIsIndependentOfBufferSplitting(int chunk)
    {
        var pcm = new byte[200];
        for (var i = 0; i < 10; i++) { BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2), short.MaxValue); }
        var amplitude = new PcmAmplitude(1000);
        for (var at = 0; at < 100; at += chunk) { amplitude.Feed(pcm.AsSpan(at * 2, Math.Min(chunk, 100 - at) * 2)); }
        Assert.Equal(0.1f, amplitude.Value, 5);
    }

    [Fact]
    public void PcmStartsWithZeroWindowsAndCommitsTheExactBoundary()
    {
        var amplitude = new PcmAmplitude(1000);
        var full = new byte[20]; for (var i = 0; i < 10; i++) { BinaryPrimitives.WriteInt16LittleEndian(full.AsSpan(i * 2), short.MaxValue); }
        amplitude.Feed(full.AsSpan(0, 18)); Assert.Equal(0, amplitude.Value);
        amplitude.Feed(full.AsSpan(18, 2)); Assert.Equal(0.1f, amplitude.Value, 5);
        amplitude.Feed(new byte[200]); Assert.Equal(0, amplitude.Value, 5);
        var negative = new byte[200]; for (var i = 0; i < 100; i++) { BinaryPrimitives.WriteInt16LittleEndian(negative.AsSpan(i * 2), short.MinValue); }
        amplitude.Feed(negative); Assert.Equal(0, amplitude.Value);
        Assert.Throws<ArgumentException>(() => amplitude.Feed(new byte[1]));
    }

    [Theory]
    [InlineData(1, 0.5f)]
    [InlineData(1, 1f)]
    [InlineData(1, 2f)]
    [InlineData(2, 1f)]
    public void PlaybackAmplitudeReadsTheCurrentBufferAtItsPitch(int channels, float pitch)
    {
        var loud = new byte[100 * channels * 2];
        for (var at = 0; at < loud.Length; at += 2) { BinaryPrimitives.WriteInt16LittleEndian(loud.AsSpan(at), short.MaxValue); }
        var amplitude = new PcmPlaybackAmplitude(1000 * pitch, channels);
        amplitude.Enqueue(loud); amplitude.Enqueue(new byte[loud.Length * 2]);
        Assert.Equal(0, amplitude.Value);
        amplitude.Advance(2, true, 0.05);
        Assert.Equal(Math.Min(1, 0.5f * channels), amplitude.Value, 5);
        amplitude.Advance(2, true, 10);
        Assert.True(amplitude.Value > 0); // Следующий буфер ещё не играет, даже если часы ушли вперёд.
        amplitude.Advance(1, true, 10);
        Assert.True(amplitude.Value > 0);
        amplitude.Advance(1, true, 0.2);
        Assert.Equal(0, amplitude.Value, 5);
        amplitude.Advance(0, true, 0.1);
        Assert.Equal(0, amplitude.Value);
    }

    [Fact]
    public void PlaybackAmplitudeFreezesOnPauseAndReanchorsAfterStarvation()
    {
        var loud = new byte[200];
        for (var at = 0; at < loud.Length; at += 2) { BinaryPrimitives.WriteInt16LittleEndian(loud.AsSpan(at), short.MaxValue); }
        var amplitude = new PcmPlaybackAmplitude(1000, 1);
        amplitude.Enqueue(loud); amplitude.Enqueue(new byte[loud.Length]);
        amplitude.Advance(2, false, 10); Assert.Equal(0, amplitude.Value);
        amplitude.Advance(2, true, 0.03); Assert.Equal(0.3f, amplitude.Value, 5);
        amplitude.Advance(2, false, 10); Assert.Equal(0.3f, amplitude.Value, 5);
        amplitude.Advance(2, true, 0.02); Assert.Equal(0.5f, amplitude.Value, 5);
        amplitude.Advance(0, true, 10); Assert.Equal(0, amplitude.Value);
        amplitude.Enqueue(loud);
        amplitude.Advance(1, true, 0.05); Assert.Equal(0.5f, amplitude.Value, 5);
    }

    [Fact]
    public void JawConvertsBothSignedParametersToDegrees()
    {
        Assert.Equal(20 / 360f, CharacterPose.JawTurns(-5, 25, 1), 6);
        Assert.Equal(-5 / 360f, CharacterPose.JawTurns(-5, 25, 0), 6);
        var world = PhysicsTests.Level([]);
        var npc = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("speaker", ("CLASSNAME", "Character"), ("LIPSYNC_LIMITS", "-10,30")))]);
        Assert.Equal(-10, npc.State.JawBase); Assert.Equal(30, npc.State.JawScale);
    }

    // ReviewV9 C9-2: the Russian edition's table is CP1251 read as Latin-1; a German, French or
    // Spanish one is real Latin-1, and decoding it as CP1251 turned "Zurück" into "Zurьck".
    [Theory]
    [InlineData("StringTable_Rus.txt", new byte[] { 0xCF, 0xF0, 0xE8, 0xE2, 0xE5, 0xF2 }, "Привет")]
    [InlineData("StringTable_Ger.txt", new byte[] { 0x5A, 0x75, 0x72, 0xFC, 0x63, 0x6B }, "Zurück")]
    [InlineData("StringTable_Fra.txt", new byte[] { 0x50, 0x61, 0x72, 0x61, 0x6D, 0xE8, 0x74, 0x72, 0x65, 0x73 }, "Paramètres")]
    public void TheStringTableNamesItsEditionsEncoding(string table, byte[] text, string expected)
    {
        var root = Path.Combine(Path.GetTempPath(), "reclave-text-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Registry"));
        try
        {
            File.WriteAllText(Path.Combine(root, "P3.xrg"), $"*STRINGTABLES \"Registry\\\\{table}\"\n");
            File.WriteAllBytes(Path.Combine(root, "Registry", table), [.. "*BACK \""u8, .. text, .. "\"\n"u8]);
            var localization = TextLocalization.Load(new ResourceManager(root));
            Assert.Equal(expected, localization.Format("§LBACK"));
            Assert.Equal(expected, localization.Format(System.Text.Encoding.Latin1.GetString(text)));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void LocalizedParametersKeepRussianAndRenderingCodes()
    {
        var localization = new TextLocalization([new("KEY", "§Cfff\u00cf\u00f0\u00e8\u00e2\u00e5\u00f2 §p0/§p12")]);
        Assert.Equal("§CfffПривет world/two2", localization.Format("§LKEY", "world", "two"));
        Assert.Equal("Привет", TextLocalization.DecodeLegacy("Привет"));
        Assert.Equal("English ASCII", TextLocalization.DecodeLegacy("English ASCII"));
        Assert.Equal("left, right", localization.Format("left§pq, right"));
        Assert.Equal("ABC", localization.Format("A§p9BC"));
        var numbers = new TextLocalization([new("COUNT", "§p0/§p1")]);
        Assert.Equal("42/24 suffix", numbers.Format("§LCOUNT§p42§p24§pq suffix"));
    }

    [Fact]
    public void SubtitleSelectionKeepsInfiniteTextFlagsAndCameraDistance()
    {
        var block = new RegistryNode("dialogue", "");
        var text = new RegistryNode("47", ""); text.SetValue("TEXT", "forever"); text.SetValue("SUBTITLEDURATION", "-1"); block.Add(text);
        var forced = new RegistryNode("48", ""); forced.SetValue("TEXT", "forced"); forced.SetValue("FLAGS", "2"); forced.SetValue("SUBTITLEDURATION", "0.1"); block.Add(forced);
        using var game = GamePlay.With([], files => files.AddDialogue("Stage56", Dialogue.Merge("Stage56", ["Stage56"], [block])));
        var index = game.Server.Create(TestWorld.Node("speaker", ("CLASSNAME", "Character"), ("ORIGIN", "100,0,1"), ("DIALOGUE", "Stage56")));
        game.Frame(); game.Server.Send(index, new ObjectMessage(GameMessages.CharacterSound, 47)); game.Frame();
        var at = game.Client[index]!.WorldMatrix.Translation;
        Assert.Equal(1, SubtitlePresentation.Select(game.Client, at + Vector3.UnitX * 384)!.Value.Alpha);
        Assert.Equal(0.5f, SubtitlePresentation.Select(game.Client, at + Vector3.UnitX * 448)!.Value.Alpha);
        Assert.Null(SubtitlePresentation.Select(game.Client, at + Vector3.UnitX * 512));
        Assert.Null(SubtitlePresentation.Select(game.Client, at, subtitlesOff: true));
        game.Frame(10);
        Assert.Equal("forever", SubtitlePresentation.Select(game.Client, at)!.Value.Item.Text);
        game.Server.Send(index, new ObjectMessage(GameMessages.CharacterSound, 48)); game.Frame();
        Assert.Equal("forced", SubtitlePresentation.Select(game.Client, at, subtitlesOff: true)!.Value.Item.Text);
        game.Frame(3); Assert.Null(SubtitlePresentation.Select(game.Client, at));
    }

    [Fact]
    public void SubtitleSelectionUsesTheFreshestAndFirstOnEqualTicks()
    {
        var block = new RegistryNode("dialogue", "");
        var text = new RegistryNode("47", ""); text.SetValue("TEXT", "forever"); text.SetValue("SUBTITLEDURATION", "-1"); block.Add(text);
        using var game = GamePlay.With([], files => files.AddDialogue("Stage56", Dialogue.Merge("Stage56", ["Stage56"], [block])));
        var first = game.Server.Create(TestWorld.Node("first", ("CLASSNAME", "Character"), ("ORIGIN", "100,0,1"), ("DIALOGUE", "Stage56")));
        var second = game.Server.Create(TestWorld.Node("second", ("CLASSNAME", "Character"), ("ORIGIN", "120,0,1"), ("DIALOGUE", "Stage56")));
        game.Frame();
        game.Server.Send(first, new ObjectMessage(GameMessages.CharacterSound, 47));
        game.Server.Send(second, new ObjectMessage(GameMessages.CharacterSound, 47)); game.Frame();
        Assert.Equal(first, SubtitlePresentation.Select(game.Client, Vector3.Zero)!.Value.Speaker);
        game.Server.Send(second, new ObjectMessage(GameMessages.CharacterSound, 47)); game.Frame();
        Assert.Equal(second, SubtitlePresentation.Select(game.Client, Vector3.Zero)!.Value.Speaker);
    }

    private sealed class SoundRecorder : ISoundOutput
    {
        public List<(int Index, int Sound)> Spoken { get; } = [];
        public void Play(in SoundEvent sound) { }
        public void Loop(int index, int slot, int sound, Vector3 position) { }
        public void PlayOwn(string sound, Vector3 position) { }
        public void Speak(int index, int sound, Vector3 position) => Spoken.Add((index, sound));
    }
}
