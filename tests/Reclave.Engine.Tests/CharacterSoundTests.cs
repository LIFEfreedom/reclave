using System.Numerics;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Animations;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Registry;
using Reclave.Formats.Sounds;
using Reclave.Formats.Tests;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// A character's sounds (analysis/gameplay/sounds.md §Персонаж, docs/architecture.md §Звук и музыка):
/// the net messages of objects that carry its voice lines, the lines of its dialogue, and the
/// sounds of its animations' events a client plays itself — the walk's with its phase (Р15), an
/// item's or the dialogue's, a full-body animation's last event and its end, once a tick and, for
/// the character the client plays, once a predicted frame.
/// </summary>
public class CharacterSoundTests
{
    [Fact]
    public void AiIdleDialogueReachesTheClientOnceAsVoice()
    {
        using var game = GamePlay.With([], files => files.AddDialogue("Dlg_AI", Lines(("60", "ai_idle"))));
        var output = new Recorder(); game.Client.Sound = output;
        var index = game.Server.Create(TestWorld.Node("npc", ("CLASSNAME", "Character"), ("ORIGIN", "100,0,1"),
            ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Hold"), ("AI_PERSONALITY", "Passive"), ("DIALOGUE", "Dlg_AI"),
            ("AI_MIN_IDLE_SOUND_INTERVAL", "0"), ("AI_MAX_IDLE_SOUND_INTERVAL", "0")));
        for (var t = 0; t < 6; t++) { game.Frame(); }
        var spoken = Assert.Single(output.Spoken, s => s.Index == index);
        Assert.Equal("SND:ai_idle", game.Client.Resources.NameOf(spoken.Sound), ignoreCase: true);
    }
    [Fact]
    public void AiDamageDialogueSurvivesTheBoundaryBetweenTicks()
    {
        var world = PhysicsTests.Level([]); world.Files.AddDialogue("Dlg_AI", Lines(("66", "ai_surprised")));
        var npc = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("npc", ("CLASSNAME", "Character"), ("ORIGIN", "0,0,1"), ("AI_ACTIVATED", "1"), ("DIALOGUE", "Dlg_AI")))]);
        world.Simulate(); npc.Brain.Devices.Reset();
        // Враг появляется после первого обновления: проверяем первую реакцию на урон,
        // а не повторную реплику после уже запланированного обнаружения.
        var enemy = world.Create(TestWorld.Node("enemy", ("CLASSNAME", "Character"), ("ORIGIN", "200,0,1"), ("TEAM", "1")));
        world.Send(npc.Index, new ObjectMessage(GameMessages.Damage, Sender: enemy, Data: new DamageInfo(1, DamageType.None)));
        world.Simulate(); var sound = world.SoundNumber("ai_surprised");
        Assert.Single(world.NetMessages, m => m.Index == npc.Index && m.Data.SequenceEqual(new byte[] { CharacterObject.VoiceMessage, (byte)sound, (byte)(sound >> 8) }));
        world.Simulate(); Assert.DoesNotContain(world.NetMessages, m => m.Index == npc.Index);
    }
    private static readonly Vector3 Head = new(0, 0, 2 * 28 * 0.85000002f);

    [Fact]
    public void ANetMessageReachesTheCopyAfterItsUpdatesRecords()
    {
        using var harness = new Harness(1);
        harness.Load();
        harness.Frame();
        var counter = (CounterObject)harness.World.Objects.First(obj => obj is CounterObject);
        harness.World.SendNetMessage(counter.Index, [7, 1, 2]);
        harness.Frame();
        var copy = harness.Clients[0].World[counter.Index]!;
        var (index, data, seen) = Assert.Single(((CounterClient)copy.Class).NetMessages);
        Assert.Equal(counter.Index, index);
        Assert.Equal([7, 1, 2], data);
        Assert.Equal(counter.State.Counter, seen);

        // An object the client does not have gets none.
        var hidden = harness.World.Create(TestWorld.Node("counter", ("CLASSNAME", "Counter")));
        harness.World[hidden]!.Core.Flags |= ObjectFlags.NoUpdate;
        harness.World.SendNetMessage(hidden, [9]);
        harness.Frame();
        Assert.Single(((CounterClient)copy.Class).NetMessages);
        Assert.Null(harness.Clients[0].World[hidden]);
    }

    [Fact]
    public void ALineWithASoundGoesToTheClientsAsTheCharactersVoice()
    {
        var world = PhysicsTests.Level([]);
        world.Files.AddDialogue("Dlg_Test", Lines(("25", ""), ("27", "m1_death")));
        var npc = (CharacterObject)world[world.Create(TestWorld.Node("character", ("CLASSNAME", "Character"), ("ORIGIN", "0,0,1"), ("PHYS_WIDTH", "13"), ("AI_ACTIVATED", "1"), ("DIALOGUE", "Dlg_Test")))]!;
        Assert.Equal("DLG:Dlg_Test", world.Resources.NameOf(npc.State.Dialogue));
        world.Simulate();

        // Pain (25) has no sound here: nothing is said.
        world.Send(npc.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(1, DamageType.None)));
        Assert.Equal(CharacterLines.Pain, npc.LastLine.Line);
        Assert.Empty(world.NetMessages);

        world.Send(npc.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(1000, DamageType.None)));
        var message = Assert.Single(world.NetMessages);
        var sound = world.SoundNumber("m1_death");
        Assert.Equal(npc.Index, message.Index);
        Assert.Equal([CharacterObject.VoiceMessage, (byte)sound, (byte)(sound >> 8)], message.Data);
    }

    [Fact]
    public void AJumpIsHeardAsTheCharactersVoiceFromItsHead()
    {
        using var game = GamePlay.With([("DIALOGUE", "Dlg_Test")], files => files.AddDialogue("Dlg_Test", Lines(("20", "Sats_ground"))));
        var output = new Recorder();
        game.Client.Sound = output;
        game.Input.Press(ControlButtons.Jump);
        for (var frame = 0; frame < 4; frame++)
        {
            game.Frame();
        }

        var (index, sound, position) = Assert.Single(output.Spoken);
        Assert.Equal(game.Client.PlayerObject, index);
        Assert.Equal("SND:Sats_ground", game.Client.Resources.NameOf(sound), ignoreCase: true);
        Assert.True(position.Z > 40, $"{position}");
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(3, 1)]
    public void AStepSoundsWhenTheWalksPoseStepsWithItsPhase(int phase, int clock)
    {
        // Р15: the original took the walk's time without its phase, so its steps and its feet parted.
        var source = new Source { [5] = Keys(0.21f, (1, 31)) };
        var output = new Recorder();
        var sounds = new CharacterSounds();
        var state = CharacterState.Default with { WalkPhase = (byte)phase };
        for (var tick = 0; tick < 8; tick++)
        {
            output.Tick = tick;
            sounds.Tick(output, new MapResources("test"), source, Steps, default, state, 5, tick, Vector3.Zero);
        }

        Assert.Equal([("fw_ground", Head, clock)], output.Own);

        // A replacing animation plays instead of the walk: no step.
        output.Own.Clear();
        state = state with { ReplacementAnimation = 60, ReplacementTick = 0 };
        source[60] = Keys(0.21f);
        for (var tick = 0; tick < 8; tick++)
        {
            new CharacterSounds().Tick(output, new MapResources("test"), source, Steps, default, state, 5, tick, Vector3.Zero);
        }

        Assert.Empty(output.Own);
    }

    [Fact]
    public void AnEventOnATicksBorderSoundsOnce()
    {
        // Р15, #9: a key starting on the border of two ticks' windows was taken by both — the end of
        // one and the start of the next came out of float sums — and its step played twice: of the
        // steps of a walk with a step every half a second, a third doubled after a few minutes.
        var source = new Source { [5] = Sequence([0.25f, 0.25f, 0.25f], [(1, 31)], loop: true) };
        var doubled = new List<int>();
        foreach (var phase in (int[])[0, 37, 101, 200, 255])
        {
            var output = new Recorder();
            var sounds = new CharacterSounds();
            var state = CharacterState.Default with { WalkPhase = (byte)phase };
            for (var tick = 0; tick < 3000; tick++)
            {
                output.Tick = tick;
                sounds.Tick(output, new MapResources("test"), source, Steps, default, state, 5, tick, Vector3.Zero);
            }

            var ticks = output.Own.Select(played => played.Tick).ToList();
            if (ticks.Count < 299 || ticks.Zip(ticks.Skip(1)).Any(pair => pair.Second - pair.First != 10))
            {
                doubled.Add(phase);
            }
        }

        Assert.Empty(doubled);
    }

    [Theory]
    [InlineData(1400, 1000, 1)]
    [InlineData(1400, 1240, 1)]
    [InlineData(1400, 1320, 0.9375f)]
    [InlineData(1400, 1360, 0.6836f)]
    [InlineData(1400, 1400, 0)]
    [InlineData(1400, 1401, 1)]
    [InlineData(0, 1000, 1)]
    public void ABodyAboutToGoFadesOverItsLast160Ticks(int corpseTick, int clock, float alpha) =>
        Assert.Equal(alpha, CharacterClient.CorpseAlpha(corpseTick, clock), 2);

    [Fact]
    public void AnEventPlaysTheItemsSoundOrTheDialoguesLine()
    {
        // 1014CC90: event 1 is the weapon's SOUND_ANIM1; 11 would be the shield's, which has none,
        // so the dialogue's line 11 plays; 33 is a line.
        var resources = new MapResources("test");
        var state = CharacterState.Default with { WeaponSound1 = (ushort)resources.GetOrAdd("SND:swing01") };
        var source = new Source { [5] = Keys(0.21f, (1, 1), (2, 11), (3, 33)) };
        var output = new Recorder();
        var sounds = new CharacterSounds();
        for (var tick = 0; tick < 16; tick++)
        {
            sounds.Tick(output, resources, source, Steps, default, state, 5, tick, Vector3.Zero);
        }

        Assert.Equal(["swing01", "shield_bash", "fs_ground"], output.Own.Select(played => played.Sound));
    }

    [Fact]
    public void AFullBodyAnimationSoundsItsLastEventAndItsEndOnlyWithAModelInHand()
    {
        // 10139AD0: a tick's window up to half a tick ahead; of 42 and 40 in one window the last
        // sounds; 80 comes after the end, once, and a body that holds the animation stays quiet.
        var attack = Sequence([0.1f, 0.02f, 0.28f, 0.1f], [(1, 42), (2, 40), (3, 80)]);
        var source = new Source { [50] = attack, [5] = Keys(0.2f) };
        var core = default(ObjectCore);
        core.Anim2 = 50;
        foreach (var armed in (bool[])[true, false])
        {
            var state = CharacterState.Default with { WeaponModel = (ushort)(armed ? 1 : 0) };
            var output = new Recorder();
            var sounds = new CharacterSounds();
            for (var tick = 0; tick < 30; tick++)
            {
                output.Tick = tick;
                sounds.Tick(output, new MapResources("test"), source, Steps, core, state, 5, tick, Vector3.Zero);
            }

            Assert.Equal(armed ? [("m1_atksml01", Head, 2), ("imp_body08", Head, 8)] : [], output.Own);
        }
    }

    [Fact]
    public void TheEndOfAFullBodyAnimationSoundsThoughTheAnimatorClearedItThisTick()
    {
        // A predicted copy's animator ends the animation on the server's side and clears Anim2
        // before the sounds look: the end's events went unheard. They go as 10139C80 gives them,
        // before it clears the animation.
        var attack = Sequence([0.1f, 0.02f, 0.28f, 0.1f], [(1, 42), (2, 40), (3, 80)]);
        var source = new Source { [50] = attack, [5] = Keys(0.2f) };
        var state = CharacterState.Default with { WeaponModel = 1 };
        var output = new Recorder();
        var sounds = new CharacterSounds();
        var running = 50;
        for (var tick = 0; tick < 30; tick++)
        {
            output.Tick = tick;
            var before = running;
            if (running != 0 && !CharacterAnimator.IsRunning(source, running, tick * 0.05f, 1))
            {
                running = 0;
            }

            var core = default(ObjectCore);
            core.Anim2 = (short)running;
            sounds.Tick(output, new MapResources("test"), source, Steps, core, state, 5, tick, Vector3.Zero, before, 0);
        }

        Assert.Equal([("m1_atksml01", Head, 2), ("imp_body08", Head, 8)], output.Own);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 3)]
    [InlineData(false, 3)]
    public void ThePlayedCharactersStepsSoundOnceThoughItsFramesArePredictedAgain(bool predicted, int frames)
    {
        // Updates two ticks late: every frame is predicted three times, and each step sounds once,
        // a step every half a second of running. Not predicted, the copy's own tick comes from the
        // server's lag byte, which stands still on ticks the player is not refreshed: a tick sounds once.
        using var game = GamePlay.With([("ANIMLIST", "Anim_Test"), ("DIALOGUE", "Dlg_Test")], files =>
        {
            files.AddWorld("Room.xw", TestBsp.Level(1000, 200, []));
            files.AddDialogue("Dlg_Test", Lines(("32", "ft_ground")));
            var set = Set(Bytes([0.25f, 0.25f, 0.25f, 0.25f], [], loop: false), Bytes([0.23f, 0.27f, 0.25f], [(1, 32)], loop: true));
            files.AddAnimationSet("Test", set);
            var list = new RegistryNode("ANIMLIST", "");
            for (var cell = 0; cell < 30; cell++)
            {
                list.Add(new RegistryNode($"Cell{cell}", cell is 3 or 4 or 5 or 6 ? "Test:1" : "Test:0"));
            }

            files.AddAnimationList("Anim_Test", AnimationList.Merge("Anim_Test", ["Anim_Test"], [list]));
        }, lag: 2, frames: frames);
        game.Client.Prediction.Enabled = predicted;
        var output = new Recorder { Prediction = predicted ? game.Client.Prediction : null, Client = game.Client };
        game.Client.Sound = output;
        game.Input.SetMove(Vector3.UnitX);
        for (var frame = 0; frame < 50; frame++)
        {
            game.Frame();
        }

        var ticks = output.Own.Select(played => played.Tick).ToList();
        Assert.True(ticks.Count >= 4, $"{ticks.Count} steps at {string.Join(", ", ticks)}; server tick {game.Client.ServerTick}, head {game.Head}");
        // A step every ten ticks; at 60 frames a second the player's frames come two ticks at a time,
        // and a window the copy's tick skips stays unheard, but none sounds twice.
        Assert.All(ticks.Zip(ticks.Skip(1)), pair => Assert.True(frames == 1 ? pair.Second - pair.First == 10 : pair.Second - pair.First >= 8, $"{string.Join(", ", ticks)}"));
    }

    private static Dialogue Steps { get; } = Lines(("11", "shield_bash"), ("31", "fw_ground"), ("33", "fs_ground"), ("40", "m1_atksml01"), ("42", "MEL_SWING02"), ("80", "imp_body08"));

    private static Dialogue Lines(params (string Number, string Sound)[] lines)
    {
        var node = new RegistryNode("DIALOGUE", "");
        foreach (var (number, sound) in lines)
        {
            node.Add(new RegistryNode(number, sound));
        }

        return Dialogue.Merge("test", ["test"], [node]);
    }

    // Four keys of a length, events on some of them.
    private static AnimationSequence Keys(float length, params (int Key, int Sound)[] events) => Sequence([length, length, length, length], events);

    private static AnimationSequence Sequence(float[] durations, (int Key, int Sound)[] events, bool loop = false) =>
        Set(Bytes(durations, events, loop)).Sequences[0];

    private static byte[] Bytes(float[] durations, (int Key, int Sound)[] events, bool loop) =>
        AnimationBuilder.Sequence(
            loop ? (int)SequenceFlags.Loop : 0,
            0,
            loop ? durations.Length - 1 : 0,
            [.. durations.Select((duration, key) => new TestKey(duration, [Quaternion.Identity], [Vector3.Zero], Sound: events.FirstOrDefault(e => e.Key == key).Sound))]);

    private static AnimationSet Set(params byte[][] sequences)
    {
        using var file = DataFile.Read(new MemoryStream(AnimationBuilder.Set(sequences)));
        return AnimationSet.Read(file);
    }

    private sealed class Source : Dictionary<int, AnimationSequence>, IAnimationSource
    {
        public AnimationSequence? Find(int animation) => TryGetValue(animation, out var sequence) ? sequence : null;
    }

    // What the client's sound would get, with the tick each own sound came at.
    private sealed class Recorder : ISoundOutput
    {
        public int Tick { get; set; }

        public ClientPrediction? Prediction { get; init; }

        public ClientWorld? Client { get; init; }

        public List<(string Sound, Vector3 Position, int Tick)> Own { get; } = [];

        public List<(int Index, int Sound, Vector3 Position)> Spoken { get; } = [];

        public void Play(in SoundEvent sound)
        {
        }

        public void Loop(int index, int slot, int sound, Vector3 position)
        {
        }

        public void PlayOwn(string sound, Vector3 position) => Own.Add((sound , position, Prediction?.FrameTick ?? Client?.RefreshTick ?? Tick));

        public void Speak(int index, int sound, Vector3 position) => Spoken.Add((index, sound, position));
    }
}
