using System.Buffers.Binary;
using System.Numerics;
using Reclave.Audio;
using Reclave.Desktop;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Fonts;
using Reclave.Formats.Images;
using Reclave.Formats.Registry;
using Reclave.Formats.Tests;
using Reclave.Formats.Skies;
using Reclave.Formats.Sounds;
using Reclave.Game;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Protocol;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// ReviewV4 #242 (#151): a frame of the client outside the server's tick allocates nothing - the
/// HUD, the subtitles and the fade, the update the client applies and the records it sends, the
/// sky's keys, the overlay's text layouts and the host's own frame meter. Every probe runs
/// <see cref="Windows"/> windows of <see cref="WindowSteps"/> steps after a warm-up and calls the
/// code silent when its cheapest window is 0 B and so is the majority (the rule of
/// AiCombatTests.MeasureAiWindows): in the whole parallel suite hot methods tier up late and
/// first-touch work can land in a window, while what a frame allocates every time shows in each.
/// </summary>
public sealed class FrameAllocationTests
{
    // ReviewV11 F11-4: after three days a float of the game's time moves in steps of 31 ms.
    [Fact]
    public void TheClockOfTheSurfacesMovesSmoothlyAfterDays()
    {
        const double Days = 3 * 86_400;
        for (var frame = 0; frame < 100; frame++)
        {
            var step = ClientWorld.SurfaceClock(Days + ((frame + 1) * 0.004)) - ClientWorld.SurfaceClock(Days + (frame * 0.004));
            Assert.InRange(step, 0.003f, 0.005f);
        }

        Assert.Equal(12.5f, ClientWorld.SurfaceClock(12.5));
    }

    private const int Windows = 8, WindowSteps = 25;

    [Fact]
    public void TheFrameMeterRecordsFramesWithoutAllocating()
    {
        // The recorded frames' list and the last second's queue are sized when the recording starts.
        var meter = new FrameMeter();
        meter.Start(seconds: 1);
        var scene = default(SceneStatistics);
        void Frame()
        {
            meter.BeginDraw();
            Thread.SpinWait(50);
            meter.EndDraw(1, 2, scene);
        }
        var (silent, report) = Measure(Frame, warmup: 10, windows: 40, noisy: 1);
        Assert.True(silent, report);
    }

    [Fact]
    public void TheSkyFindsItsKeysWithoutAllocating()
    {
        // Two walks over a layer's keys a frame: by index, not through a boxed enumerator.
        List<SkyLayerKey> keys = [Key(0.5f, "first"), Key(1.5f, "second"), Key(1, "third")];
        var layer = new SkyLayer(SkyLayerType.Box, keys);
        Assert.Equal("second", SkyRenderer.KeyAt(layer, 1)!.Surface);
        Assert.Equal("first", SkyRenderer.KeyAt(layer, 3.25f)!.Surface);
        var time = 0f;
        var (silent, report) = Measure(() => { time += 0.1f; _ = SkyRenderer.KeyAt(layer, time); });
        Assert.True(silent, report);
    }

    [Fact]
    public void AnInstanceFindsItsLightmapsWithoutAllocating()
    {
        // ReviewV9 R9-2: asked for a translucent instance on every batch it draws; a foreach over
        // the list's interface boxed the enumerator each time.
        List<MeshBatch> unlit = [default(MeshBatch) with { Page = -1 }, default(MeshBatch) with { Page = -1 }];
        List<MeshBatch> lit = [default(MeshBatch) with { Page = -1 }, default(MeshBatch) with { Page = 2 }];
        Assert.False(SceneRenderer.HasLightmaps(unlit));
        Assert.True(SceneRenderer.HasLightmaps(lit));
        var (silent, report) = Measure(() => { _ = SceneRenderer.HasLightmaps(unlit); _ = SceneRenderer.HasLightmaps(lit); });
        Assert.True(silent, report);
    }

    [Fact]
    public void AGoneCopysWaitingListServesTheNextCopy()
    {
        // Effects and projectiles come and go out of view: the list of ticks a gone copy waited
        // is kept, emptied and grown, for the next copy that waits.
        using var play = GamePlay.In([]);
        var world = play.Client;
        var player = world[world.PlayerObject]!;
        var gone = new ClientObject(100, 1, player.ClassNumber, player.ClassName, player.Class);
        List<MissedRefresh> waited = new(64) { new MissedRefresh(1, 2, Matrix4x4.Identity, Matrix4x4.Identity) };
        gone.MissedRefreshes = waited;
        gone.Destroy(world);
        Assert.Null(gone.MissedRefreshes);
        var next = world.TakeMissed();
        Assert.Same(waited, next);
        Assert.Empty(next);
        Assert.Equal(64, next.Capacity);
        Assert.NotSame(waited, world.TakeMissed());
    }

    [Fact]
    public void TheOverlayKeepsTheLayoutOfATextThatFades()
    {
        var font = Font();
        var layouts = new TextLayoutCache();
        const string Text = "§Cf00А §cA§Z11A";
        var first = layouts.Get(font, Text, 22, 100);
        Assert.Same(first, layouts.Get(font, Text, 22, 100));
        // Every glyph gets the colour a layout in the text's own colour would give it, for any alpha.
        foreach (var color in (uint[])[0x80FFFFFF, 0x10203040, 0xFF000000, 0x00ABCDEF])
        {
            var direct = FontLayout.Create(font, Text, 22, color, 100);
            Assert.Equal(direct.Glyphs.Select(glyph => glyph.Color), first.Glyphs.Select(glyph => TextLayoutCache.Tint(glyph.Color, color)));
            Assert.Equal(direct.Lines, first.Lines);
        }
        var (silent, report) = Measure(() => _ = layouts.Get(font, Text, 22, 100));
        Assert.True(silent, report);
        Assert.Equal(1, layouts.Count);
    }

    [Fact]
    public void TheHudSubtitlesAndFadeDrawWithoutAllocating()
    {
        // The player's HUD with icons, a quantity, coins and a damage number in view, a subtitle
        // of its own speech and the fade: the strings are made once, the objects walked without
        // an iterator, the expired numbers dropped without a predicate.
        var dialogue = RegistryText.Parse("*dialogue { *2 { *TEXT \"speech §p0\" *SUBTITLEDURATION 100 } }").Find("dialogue")!;
        var factory = new Game.Server.Rpg.RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("shield_frame", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x100"), ("ICONSURFACE", "shield")),
            TestWorld.Node("potion_frame", ("RPGCLASS", "potion"), ("ITEMTYPE", "0x106"), ("NUMITEMS", "2"),
                ("FLAGS", "renderquantity+questitem+forceselected"), ("ICONSURFACE", "potions"), ("POTION_HEALTH", "10")),
        ]));
        using var play = GamePlay.With([], files => files.AddDialogue("caption", Dialogue.Merge("caption", ["caption"], [dialogue])));
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        Assert.True(actor.Rpg.GiveItem(Assert.IsType<Game.Server.Rpg.RpgShield>(factory.Create("shield_frame"))).Accepted);
        Assert.True(actor.Rpg.Select(1, 0x100));
        actor.Rpg.Attribute("wait").Current = 0;
        play.Frame(20);
        actor.Rpg.GiveItem(Assert.IsType<Game.Server.Rpg.RpgPotion>(factory.Create("potion_frame")));
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.AddCoins, 7));
        var resource = play.Server.Resources.GetOrAdd("DLG:caption");
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.HudText, resource, 2, Data: 50));
        play.Frame(20);
        Assert.True(play.Client.TryGetCamera(out var camera));
        var ahead = camera.Matrix.Translation + (new Vector3(camera.Matrix.M11, camera.Matrix.M12, camera.Matrix.M13) * 100);
        HudPresentation.DamageEvent(play.Client, HudData.DamageEvent(play.Client.ServerTick, 737, ahead, false).AsSpan(1));
        var eye = camera.Matrix.Translation;
        var seen = new Overlay();
        HudPresentation.Render(play.Client, seen);
        SubtitlePresentation.Render(play.Client, seen, eye);
        var drawn = string.Join("|", seen.Surfaces) + " ## " + string.Join("|", seen.Texts);
        Assert.True(seen.Surfaces.Contains("shield"), drawn);
        Assert.True(seen.Surfaces.Contains("potions"), drawn);
        Assert.True(seen.Texts.Contains("2"), drawn);
        Assert.True(seen.Texts.Contains("737"), drawn);
        Assert.True(seen.Texts.Contains("7"), drawn);
        Assert.True(seen.Texts.Contains("speech 50"), drawn);
        // A target's label (none in view here) is translated once.
        var labels = HudPresentation.Text(play.Client);
        var translation = new TextLocalization([new KeyValuePair<string, string>("NPC", "the npc")]);
        var label = labels.Label(translation, "§LNPC");
        Assert.Equal(translation.Format("§LNPC"), label);
        Assert.Same(label, labels.Label(translation, "§LNPC"));

        var sink = new Overlay { Recording = false };
        void Frame()
        {
            HudPresentation.Render(play.Client, sink);
            CutscenePresentation.RenderBorders(play.Client, sink);
            SubtitlePresentation.Render(play.Client, sink, eye);
            CutscenePresentation.RenderFade(play.Client, sink);
        }
        var (silent, report) = Measure(Frame);
        Assert.True(silent, report);
    }

    [Fact]
    public void TheOverlayNamesItsModelsOnce()
    {
        // ReviewV9 R9-3: "XMD:" + name was a new string each frame for each model of the GUI.
        var names = new PrefixedNames("XMD:");
        Assert.Equal("XMD:Sword", names.Get("Sword"));
        Assert.Same(names.Get("Sword"), names.Get("Sword"));
        var (silent, report) = Measure(() => _ = names.Get("Sword"));
        Assert.True(silent, report);
    }

    [Fact]
    public void TheClientWalksItsObjectsWithoutAllocating()
    {
        using var play = GamePlay.In([]);
        var count = 0;
        foreach (var obj in play.Client.Objects) { count++; }
        Assert.Equal(play.Client.Objects.Count(), count);
        Assert.Contains(play.Client.Objects, obj => obj.Index == play.Client.PlayerObject);
        void Walk()
        {
            foreach (var obj in play.Client.Objects) { count += obj.Index; }
            foreach (var obj in play.Client.ClientObjects) { count += obj.Index; }
            _ = CutscenePresentation.State(play.Client);
        }
        var (silent, report) = Measure(Walk);
        Assert.True(silent, report);
    }

    [Fact]
    public void TheClientAppliesUpdatesWithoutAllocating()
    {
        // A host frame's client half while the hero walks: the input makes its records, the
        // update of the server's tick is received, queued and applied - the hero's refresh with
        // its hands - and the frame is predicted. The server's half runs between, unmeasured;
        // no digests are asked here (the next tests count what they cost).
        using var play = GamePlay.With(new ServerNetworkOptions { DigestInterval = 0 });
        var (silent, report) = Judge(HostFrames(play).Applied);
        Assert.True(silent, report);
        Assert.True(play.Client.Prediction.HasHead);
    }

    [Fact]
    public void TheClientSendsItsRecordsOutOfAKeptArray()
    {
        // What a frame's sending allocates: nothing - no writer's array, no copy, and the control
        // queue's unsent records walked by value (ControlQueue.TakeUnsent was an iterator).
        using var play = GamePlay.With(new ServerNetworkOptions { DigestInterval = 0 });
        var frames = HostFrames(play);
        Assert.True(frames.Sends > Windows * WindowSteps / 2, $"{frames.Sends} frames sent records");
        var (silent, report) = Judge(frames.Sent);
        Assert.True(silent, report);
        var queue = new ControlQueue();
        Assert.True(queue.Add(ControlRecord.Buttons(ControlButtons.None), out var first));
        Assert.True(queue.Add(ControlRecord.Buttons(ControlButtons.None), out var second));
        Assert.Equal([first, second], queue.TakeUnsent().Select(record => record.Number));
        Assert.Equal(0, queue.Unsent);
        Assert.Empty(queue.TakeUnsent());
    }

    [Fact]
    public void TheClientAnswersADigestWithoutAllocating()
    {
        // A digest asked of every update: the request read and the answer made are values, the hook
        // and the answer's bytes are the session's own, kept.
        using var play = GamePlay.With(new ServerNetworkOptions { DigestInterval = 1 });
        var (silent, report) = Judge(HostFrames(play).Applied);
        Assert.True(silent, report);
    }

    [Fact]
    public void AKnownDialogueIsFoundWithoutAllocating()
    {
        // The client asks for a speaker's dialogue each frame; the read's closure is made on a miss only.
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "reclave-no-install"));
        var dialogue = Dialogue.Merge("hero", ["hero"], [RegistryText.Parse("*dialogue { *2 step }").Find("dialogue")!]);
        files.AddDialogue("hero", dialogue);
        Assert.Same(dialogue, files.GetDialogue("hero"));
        Assert.Null(files.GetDialogue("nobody"));
        var (silent, report) = Measure(() => { _ = files.GetDialogue("hero"); _ = files.GetDialogue("nobody"); });
        Assert.True(silent, report);
    }

    [Fact]
    public void AWorldsSoundsPlayFirstFromThePrecache()
    {
        // The world's precache decodes every static wave its sounds can play: a SND: resource's
        // (and its loop stand-in's), a dialogue line's (the steps), at each stretch of the
        // sound's pitch range. The first play reads nothing then - the file is gone before it -
        // and allocates nothing; a wave of the last world nobody names is let go.
        var path = Path.Combine(Path.GetTempPath(), "reclave-precache-" + Guid.NewGuid() + ".xwc");
        var ogg = Convert.FromBase64String(SoundSystemTests.MonoOgg);
        File.WriteAllBytes(path, [.. new byte[WaveInfo.StreamOffset], .. ogg]);
        try
        {
            WaveInfo Wave(string name) => new(name, 0, WaveInfo.StreamOffset + ogg.Length, 1102, (22050u << 14) | (1u << 6));
            static SoundDescription Sound(string name, string wave, float pitch, float random) =>
                new(name, [wave], 100, 10, 0, 0, 1, pitch, random, 1, 0, 0, 0);
            WaveInfo[] waves = [Wave("boom"), Wave("step"), Wave("fire"), Wave("fireloop"), Wave("old"), Wave("stream") with { Format = (22050u << 14) | (1u << 6) | 2u }];
            // "firebolt1" has no SFX: its stand-ins play (SoundSubstitutes), one for a shot, another for a loop.
            SoundDescription[] sounds = [Sound("boom", "boom", 1, 0), Sound("step", "step", 0.3f, 0.4f), Sound("Stave_Fire01", "fire", 1, 0), Sound("Stave_Fire02", "fireloop", 1, 0),
                Sound("old", "old", 1, 0), Sound("stream", "stream", 1, 0)];
            var container = (WaveContainer)typeof(WaveContainer)
                .GetConstructor(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                    [typeof(string), typeof(WaveInfo[]), typeof(SoundDescription[])])!
                .Invoke([path, waves, sounds]);
            var catalog = (SoundCatalog)typeof(SoundCatalog)
                .GetConstructor(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, [typeof(IReadOnlyList<WaveContainer>)])!
                .Invoke([new[] { container }]);
            var resources = new MapResources("test");
            resources.Set(1, ResourceClass.Sound, "SND:boom");
            resources.Set(2, ResourceClass.Dialogue, "DLG:hero");
            resources.Set(3, ResourceClass.Sound, "SND:firebolt1");
            resources.Set(4, ResourceClass.Sound, "SND:stream");
            var hero = Dialogue.Merge("hero", ["hero"], [RegistryText.Parse("*dialogue { *2 step }").Find("dialogue")!]);
            using var system = new SoundSystem(catalog, _ => "");
            var log = new List<string>();
            system.Log = log.Add;
            var old = system.StaticWave(container, "old", container.FindWave("old")!, 1);
            Assert.NotNull(old);
            system.Precache(resources, name => name == "hero" ? hero : null);
            File.Delete(path);
            Assert.True(system.Precached.Waves == 5, string.Join(" | ", log));
            Assert.Equal(1, SoundSystem.Stretch(0.7f));
            Assert.Equal(2, SoundSystem.Stretch(0.3f));
            (string Wave, int Stretch)[] plays = [("boom", 1), ("step", 1), ("step", 2), ("fire", 1), ("fireloop", 1)];
            foreach (var (wave, stretch) in plays)
            {
                Assert.NotNull(system.StaticWave(container, wave, container.FindWave(wave)!, stretch));
            }
            Assert.True(old.IsDisposed);
            Assert.Contains(log, line => line.Contains("5 static waves precached", StringComparison.Ordinal));
            var infos = waves.ToDictionary(info => info.Name);
            var next = 0;
            var (silent, report) = Measure(() =>
            {
                var (wave, stretch) = plays[next++ % plays.Length];
                _ = system.StaticWave(container, wave, infos[wave], stretch);
            });
            Assert.True(silent, report);
            Assert.DoesNotContain(log, line => line.Contains("пропущена", StringComparison.Ordinal));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void APrecacheWithoutASoundDeviceLeavesTheWavesForLater()
    {
        // ReviewV10 I-9: MonoGame throws on every SoundEffect while the machine has no output, and the
        // precache of the first world took the whole game down with it. The world loads, and the wave is
        // not remembered as refused: it plays once there is a device again.
        var path = Path.Combine(Path.GetTempPath(), "reclave-precache-" + Guid.NewGuid() + ".xwc");
        var ogg = Convert.FromBase64String(SoundSystemTests.MonoOgg);
        File.WriteAllBytes(path, [.. new byte[WaveInfo.StreamOffset], .. ogg]);
        try
        {
            WaveInfo[] waves = [new("boom", 0, WaveInfo.StreamOffset + ogg.Length, 1102, (22050u << 14) | (1u << 6))];
            SoundDescription[] sounds = [new("boom", ["boom"], 100, 10, 0, 0, 1, 1, 0, 1, 0, 0, 0)];
            var container = (WaveContainer)typeof(WaveContainer)
                .GetConstructor(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                    [typeof(string), typeof(WaveInfo[]), typeof(SoundDescription[])])!
                .Invoke([path, waves, sounds]);
            var catalog = (SoundCatalog)typeof(SoundCatalog)
                .GetConstructor(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, [typeof(IReadOnlyList<WaveContainer>)])!
                .Invoke([new[] { container }]);
            var resources = new MapResources("test");
            resources.Set(1, ResourceClass.Sound, "SND:boom");
            using var system = new SoundSystem(catalog, _ => "");
            var loads = 0;
            system.Precache(resources, _ => null, (_, _, _) =>
            {
                loads++;
                throw new Microsoft.Xna.Framework.Audio.NoAudioHardwareException("no device");
            });
            Assert.Equal((0, 0L), system.Precached);
            Assert.True(loads <= 1);
            if (system.Device.Available) { Assert.NotNull(system.StaticWave(container, "boom", container.FindWave("boom")!, 1)); }
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ASplineRebuildAllocatesNothing()
    {
        // A camera that changes a brush's levels rebuilds it: every face is tessellated again into
        // the kept grid, each point gets its normal (and the patch its points) by the face's edge
        // slots, and the triangles are walked - by value, without a strip per column.
        var brush = SplineCollisionTests.Arch();
        var grid = new Formats.Worlds.SplineGrid();
        float[][] levels = [[9, 3, 9, 3], [4.8f, 1, 4.8f, 1], [2, 2, 2, 2]];
        var step = 0;
        var sum = 0;
        void Rebuild()
        {
            if (step++ % 4 == 3) { brush.Tessellate(0, 0.5f, grid); }
            else { brush.TessellateLevels(0, levels[step % levels.Length], grid); }
            var normals = Vector3.Zero;
            for (var i = 0; i < grid.Count; i++)
            {
                var uv = grid.Parameters[i];
                normals += brush.Normal(0, uv.X, uv.Y) + brush.Evaluate(0, uv.X, uv.Y);
            }
            foreach (var (a, b, c) in grid.Triangles()) { sum += a + b + c; }
            _ = normals;
        }
        var (silent, report) = Measure(Rebuild);
        Assert.True(silent, report);
        Assert.True(sum > 0);
    }

    [Fact]
    public void ASkinnedModelsClustersShareOneBuffer()
    {
        // MonoGame 3.8.6.1 allocates 32 B on every SetData under NativeAOT (Marshal.SizeOf<T>): a
        // skinned instance poses all its drawn clusters into one array and writes it at once, each
        // cluster from its own base vertex, so a frame pays once per instance, not once per cluster.
        // Clusters not drawn take no room. (The write itself needs a device; the NativeAOT
        // measurement of #242 counts it.)
        static Formats.Models.XmdCluster Cluster(int vertices) =>
            new(0, new System.Numerics.Vector3[vertices], new System.Numerics.Vector3[vertices], new System.Numerics.Vector2[vertices], [0, 1, 2]);
        Formats.Models.XmdCluster[] clusters = [Cluster(3), Cluster(5), Cluster(4), Cluster(6)];
        var (offsets, total) = SkinnedInstance.Layout(clusters, i => i != 1);
        Assert.Equal([0, -1, 3, 7], offsets);
        Assert.Equal(13, total);
        var (none, empty) = SkinnedInstance.Layout(clusters[..2], _ => false);
        Assert.Equal([-1, -1], none);
        Assert.Equal(0, empty);
    }

    [Fact]
    public void ASplineRebuildRentsTheSmallestBufferThatHoldsIt()
    {
        // A rebuilt brush takes its vertex buffers from the ones released before (VertexBufferPool):
        // the smallest that holds the batch, so a large one stays for a large batch; a new one is a
        // power of two, so the next rebuild of a grown brush still finds it. (Renting itself needs
        // a device; the NativeAOT measurement of #242 counts the frames.)
        int[] spare = [1024, 300, 512, 300, 2048];
        Assert.Equal(1, VertexBufferPool.Pick(spare, 260, static holds => holds));
        Assert.Equal(1, VertexBufferPool.Pick(spare, 300, static holds => holds));
        Assert.Equal(2, VertexBufferPool.Pick(spare, 301, static holds => holds));
        Assert.Equal(4, VertexBufferPool.Pick(spare, 1025, static holds => holds));
        Assert.Equal(-1, VertexBufferPool.Pick(spare, 2049, static holds => holds));
        Assert.Equal(-1, VertexBufferPool.Pick(Array.Empty<int>(), 1, static holds => holds));
        Assert.Equal(256, VertexBufferPool.Capacity(3));
        Assert.Equal(512, VertexBufferPool.Capacity(257));
        Assert.Equal(1024, VertexBufferPool.Capacity(1024));
        var (silent, report) = Measure(() => _ = VertexBufferPool.Pick(spare, 400, static holds => holds));
        Assert.True(silent, report);
    }

    [Fact]
    public void TheSessionsPrecacheReachesTheSound()
    {
        // The client's precache prepares the sound too, with the world's resources in hand.
        using var harness = new Harness(0);
        var client = harness.Connect("hero");
        harness.Load();
        var sound = new PrecacheLog();
        client.World.Sound = sound;
        harness.World.ChangeWorld("Second", TestWorld.Level());
        harness.Load();
        Assert.Equal(SessionState.InGame, client.State);
        Assert.Equal("Second", client.World.WorldName);
        Assert.Same(client.World, Assert.Single(sound.Precached));
        Assert.True(sound.Resources > 1, $"{sound.Resources} resources");
    }

    private sealed class PrecacheLog : ISoundOutput
    {
        public List<ClientWorld> Precached { get; } = [];
        public int Resources { get; private set; }
        public void Precache(ClientWorld world) { Precached.Add(world); Resources = world.Resources.Count; }
        public void Play(in SoundEvent sound) { }
        public void Loop(int index, int slot, int sound, Vector3 position) { }
        public void PlayOwn(string sound, Vector3 position) { }
        public void Speak(int index, int sound, Vector3 position) { }
    }

    // Windows of host frames while the hero walks: per window the bytes of the client's applying
    // (input, receiving, prediction, a digest's request and answer) and of its sending.
    private static (long[] Applied, long[] Sent, int Sends) HostFrames(GamePlay play)
    {
        play.Input.SetMove(Vector3.UnitX);
        for (var frame = 0; frame < 40; frame++) { play.Frame(); }
        var (applied, sent, sends) = (new long[Windows], new long[Windows], 0);
        for (var frame = -40; frame < Windows * WindowSteps; frame++)
        {
            var window = frame < 0 ? -1 : frame / WindowSteps;
            var before = GC.GetAllocatedBytesForCurrentThread();
            play.Input.Update(play.Time.Now);
            var inputBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            var unsent = play.Client.Controls.Unsent;
            before = GC.GetAllocatedBytesForCurrentThread();
            play.Session.SendControls();
            var sendBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            play.Harness.Network.ReceiveAll();
            play.Server.Simulate();
            play.Harness.Network.SendUpdates();
            before = GC.GetAllocatedBytesForCurrentThread();
            play.Session.ReceiveAll(play.Clock);
            play.Time.Now += 0.05;
            play.Client.Prediction.Predict(play.Input.PendingMilliseconds(play.Time.Now), play.Time.Now);
            var applyBytes = inputBytes + GC.GetAllocatedBytesForCurrentThread() - before;
            if (window < 0) { continue; }
            applied[window] += applyBytes;
            sent[window] += sendBytes;
            if (unsent > 0) { sends++; }
        }
        return (applied, sent, sends);
    }

    // `prepare`, when given, runs before every step outside the measurement (a reflection rewind
    // that boxes its value, say): only the step's own bytes are counted.
    internal static (bool Silent, string Report) Measure(Action step, int warmup = 50, int windows = Windows, int noisy = Windows / 2, Action? prepare = null)
    {
        for (var i = 0; i < warmup; i++) { prepare?.Invoke(); step(); }
        var bytes = new long[windows];
        for (var window = 0; window < windows; window++)
        {
            if (prepare is null)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < WindowSteps; i++) { step(); }
                bytes[window] = GC.GetAllocatedBytesForCurrentThread() - before;
                continue;
            }
            for (var i = 0; i < WindowSteps; i++)
            {
                prepare();
                var before = GC.GetAllocatedBytesForCurrentThread();
                step();
                bytes[window] += GC.GetAllocatedBytesForCurrentThread() - before;
            }
        }
        return Judge(bytes, noisy);
    }

    // Silent: the cheapest window at 0 B and at most `noisy` windows not (fewer than half by
    // default). A list that doubles allocates in a few windows only: its probe allows one.
    private static (bool Silent, string Report) Judge(long[] windows, int noisy = Windows / 2)
    {
        var zero = windows.Count(bytes => bytes == 0);
        return (windows.Min() == 0 && windows.Length - zero <= Math.Min(noisy, (windows.Length - 1) / 2),
            $"{zero} of {windows.Length} windows of {WindowSteps} steps at 0 B: [{string.Join(", ", windows)}]");
    }

    private static SkyLayerKey Key(float duration, string surface) =>
        new(0, duration, surface, 0xFFFFFFFF, 0, 0, 0, Vector3.Zero, Vector4.Zero, 0, 0);

    // A font of two glyphs, 'А' and 'A', 7 units wide at size 22 (as XfcTests builds it).
    private static XfcFont Font()
    {
        const int Stride = 34;
        var chars = new byte[2 * Stride];
        for (var i = 0; i < 2; i++)
        {
            var at = chars.AsSpan(i * Stride);
            BinaryPrimitives.WriteSingleLittleEndian(at[12..], 1);
            BinaryPrimitives.WriteSingleLittleEndian(at[16..], 1);
            BinaryPrimitives.WriteSingleLittleEndian(at[20..], 8);
            BinaryPrimitives.WriteSingleLittleEndian(at[24..], 22);
            BinaryPrimitives.WriteInt16LittleEndian(at[30..], 7);
            BinaryPrimitives.WriteUInt16LittleEndian(at[32..], (ushort)(i == 0 ? 1040 : 65));
        }
        var original = new byte[4]; BinaryPrimitives.WriteSingleLittleEndian(original, 22);
        var mip = new byte[25];
        DataFileBuilder.WriteInt32(mip, 0, ImageMip.HeaderVersion);
        DataFileBuilder.WriteInt32(mip, 8, 1);
        DataFileBuilder.WriteInt32(mip, 12, 1);
        DataFileBuilder.WriteInt32(mip, 16, 1);
        DataFileBuilder.WriteInt32(mip, 20, (int)ImageFormat.Alpha8);
        using var file = DataFile.Read(new MemoryStream(DataFileBuilder.Build(true,
            TestNode.Leaf("CHARDESC", chars, 2, 0x200), TestNode.Leaf("ORIGINALSIZE", original), TestNode.Leaf("MIPMAP", mip))));
        return XfcFont.Read(file);
    }

    private sealed class Overlay : IOverlaySink
    {
        public bool Recording { get; init; } = true;
        public float HudScale => 1;
        public List<string> Surfaces { get; } = [];
        public List<string> Texts { get; } = [];
        public void Rectangle(Vector4 rectangle, uint color) { }
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1) { if (Recording) { Surfaces.Add(name); } }
        public void Model(string name, Vector4 rectangle, float time) { }
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true)
        { if (Recording) { Texts.Add(text); } }
    }
}
