using System.Numerics;
using System.Text.Json;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Tests;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Diagnostics;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AiFullFrameTests
{
    [Fact]
    public void AiCompletionIsObservedBeforeTheCharacterRpgTick()
    {
        var scene = Scene(); scene.World.Simulate(); scene.First.Rpg.Attribute("wait").Current = 2;
        var before = scene.First.Brain.Tick; var seen = new List<int>();
        scene.World.DiagnosticAiCompleted = index =>
        {
            if (index != scene.First.Index) { return; }
            Assert.Equal(2, scene.First.Rpg.Attribute("wait").Current); seen.Add(scene.First.Brain.Tick);
        };
        scene.World.Simulate();
        Assert.Equal(before + 1, Assert.Single(seen)); Assert.Equal(1, scene.First.Rpg.Attribute("wait").Current);
    }

    [Fact]
    public void NestedMessageObserverKeepsTheEmitterSeparateFromTheActivator()
    {
        var scene = Scene(); scene.World.Simulate();
        var path = scene.World.Create(TestWorld.Node("path", ("CLASSNAME", "engine_path"), ("TARGETNAME", "PATH")));
        scene.First.Ai.Evaluate("AI_EVENT_ON_INJURED", "0x110;PATH;1;");
        var emitters = new List<int>();
        scene.World.DiagnosticMessage = (target, message) =>
        {
            if (target != path || message.Code != ObjectMessages.Impulse) { return; }
            Assert.Equal(scene.Second.Index, message.Sender); emitters.Add(scene.World.DiagnosticMessageObject);
        };
        // The pair shares TEAM 0 in Scene(): an allied hit is cut before the AI
        // (10151000), so make the injurer hostile or no INJURED event ever fires.
        scene.World.Send(scene.Second.Index, new ObjectMessage(GameMessages.SetTeam, 1));
        scene.World.Send(scene.First.Index, new ObjectMessage(GameMessages.Damage, Sender: scene.Second.Index, Data: new DamageInfo(1, DamageType.None)));
        Assert.Equal(scene.First.Index, Assert.Single(emitters)); Assert.Equal(-1, scene.World.DiagnosticMessageObject);
    }

    [Fact]
    public void PendingAiVoiceIsDeliveredAsACharacterMessage()
    {
        using var stream = typeof(AiFullFrameTests).Assembly.GetManifestResourceStream("AiPerceptionSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var line = fixture.RootElement.GetProperty("seen")[0].GetProperty("messages")[0].GetInt32();
        var scene = Scene(); scene.World.Simulate(); scene.First.Brain.Devices.Reset();
        Assert.True(scene.First.Brain.Devices.PlaySound(line, 20));
        var messages = new List<ObjectMessage>();
        scene.World.DiagnosticMessage = (target, message) =>
        { if (target == scene.First.Index && message.Code == GameMessages.CharacterSound) { messages.Add(message); } };
        scene.World.Simulate();
        var sent = Assert.Single(messages); Assert.Equal(line, sent.Param0); Assert.Equal(0, sent.Param1);
    }

    [Fact]
    public void GameReceivesNpcControlRecordsWithTheNativeObjectParameter()
    {
        using var stream = typeof(AiFullFrameTests).Assembly.GetManifestResourceStream("AiControlSequence.json")!;
        using var fixture = JsonDocument.Parse(stream);
        var scene = Scene(); var messages = new List<ObjectMessage>();
        scene.World.DiagnosticMessage = (index, message) =>
        { if (index == ServerWorld.GameObjectIndex && message.Code == GameMessages.PlayerControl) { messages.Add(message); } };
        var side = new ServerCharacterSide(scene.World);
        foreach (var original in Fixture.Rows(fixture.RootElement, "messages"))
        {
            var record = original.GetProperty("type").GetInt32() switch
            { 1 => ControlRecord.Buttons(ControlButtons.None), 2 => ControlRecord.Look(0, 1, 1), 3 => ControlRecord.Move(1, 2, 3), _ => throw new InvalidDataException() };
            Assert.False(side.GameTakes(scene.First.Index, record));
            var message = messages[^1];
            Assert.Equal(original.GetProperty("param0").GetInt32(), message.Param0);
            Assert.Equal(fixture.RootElement.GetProperty("npc").GetInt32(), original.GetProperty("param1").GetInt32());
            Assert.Equal(scene.First.Index, message.Param1);
        }
        Assert.Equal(fixture.RootElement.GetProperty("messages").GetArrayLength(), messages.Count);
    }

    [Fact]
    public void ObserverSeesQueuedPlayerRefreshBeforeNpcRefreshWithoutChangingTheWorld()
    {
        static (ServerWorld World, int Avatar) PlayerScene()
        {
            var scene = Scene(); var player = scene.World.AddPlayer(0);
            var avatar = scene.World.Create(TestWorld.Node("avatar", ("CLASSNAME", "Character"),
                ("ORIGIN", "400,0,80"), ("PHYS_NOGRAVITY", "1")), parameters: [player.Slot]);
            scene.World.SetPlayerObject(player.Slot, avatar);
            var record = ControlRecord.Buttons(ControlButtons.None); record.Time = 100; player.Receive(record);
            return (scene.World, avatar);
        }
        var normal = PlayerScene(); var observed = PlayerScene(); var calls = new List<int>();
        observed.World.DiagnosticBeforeRefresh = obj =>
        {
            Assert.Equal(obj.Index, observed.World.DiagnosticRefreshingObject);
            if (obj is CharacterObject) { calls.Add(obj.Index); }
        };
        normal.World.Simulate(); observed.World.Simulate();
        Assert.NotEmpty(calls); Assert.Equal(observed.Avatar, calls[0]);
        Assert.Single(calls, i => i == observed.Avatar);
        Assert.Equal(-1, observed.World.DiagnosticRefreshingObject);
        Assert.Equal(ServerSnapshot.Capture(normal.World), ServerSnapshot.Capture(observed.World));
    }

    private static (ServerWorld World, CharacterObject First, CharacterObject Second) Scene()
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        CharacterObject Spawn(string name, string origin) => Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node(name,
            ("CLASSNAME", "Character"), ("TARGETNAME", name), ("ORIGIN", origin), ("PHYS_NOGRAVITY", "1"),
            ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "0")))]);
        return (world, Spawn("first", "0,0,80"), Spawn("second", "200,0,80"));
    }

    [Fact]
    public void ObservingFramesAndWritingDiagnosticsPreservesEveryWorldSnapshot()
    {
        var normal = Scene(); var observed = Scene(); var calls = 0;
        var messages = new List<int>();
        observed.World.DiagnosticMessage = (target, message) => { if (message.Code == 0x6013) { messages.Add(target); } };
        var refreshes = 0;
        observed.World.DiagnosticBeforeRefresh = obj =>
        {
            Assert.Equal(obj.Index, observed.World.DiagnosticRefreshingObject);
            if (obj is CharacterObject) { refreshes++; }
        };
        observed.First.AiControlFrame = frame => { calls++; return frame; };
        observed.Second.AiControlFrame = frame => { calls++; return frame; };
        for (var tick = 0; tick < 20; tick++)
        {
            normal.World.Simulate(); observed.World.Simulate();
            var before = ServerSnapshot.Capture(observed.World);
            using var data = new MemoryStream();
            using (var json = new Utf8JsonWriter(data)) { observed.First.Brain.WriteDiagnostics(json); }
            using var state = JsonDocument.Parse(data.ToArray());
            Assert.Equal(observed.First.Brain.Tick, state.RootElement.GetProperty("aiTick").GetInt32());
            Assert.Equal(observed.First.Brain.ScriptBusy, state.RootElement.GetProperty("scripted").GetBoolean());
            Assert.Equal(6, state.RootElement.GetProperty("orders").GetArrayLength());
            Assert.Equal(before, ServerSnapshot.Capture(observed.World));
            Assert.Equal(ServerSnapshot.Capture(normal.World), before);
        }
        Assert.True(calls >= 40);
        Assert.True(refreshes >= 40); Assert.Equal(-1, observed.World.DiagnosticRefreshingObject);
        Assert.Contains(observed.First.Index, messages);
        // GC:100B4740: второе ядро уведомляет первое, уже зарегистрированное в списке.
        Assert.DoesNotContain(observed.Second.Index, messages);
    }

    [Fact]
    public void MessageObserverSeesNamedAndDeferredDeliveryOnceWithoutChangingResults()
    {
        var scene = Scene(); var seen = new List<(int Target, int Code)>();
        scene.World.DiagnosticMessage = (target, message) => seen.Add((target, message.Code));
        scene.World.Send("first", new ObjectMessage(GameMessages.SetTeam, 7));
        scene.World.Post(scene.Second.Index, new ObjectMessage(GameMessages.SetTeam, 8));
        scene.World.DeliverPosted();
        Assert.Equal(7, scene.First.Team); Assert.Equal(8, scene.Second.Team);
        Assert.Single(seen, m => m == (scene.First.Index, GameMessages.SetTeam));
        Assert.Single(seen, m => m == (scene.Second.Index, GameMessages.SetTeam));
    }

    [Fact]
    public void ReplacementDrivesSelectedCharacterThroughPhysicsWhileOtherNpcKeepsTicking()
    {
        var normal = Scene(); var driven = Scene();
        var frame = new ControlFrame(); Assert.True(frame.TryAdd(ControlRecord.Move(256, 0, 0)));
        driven.First.AiControlFrame = _ => frame;
        var start = driven.World.WorldMatrix(driven.First.Index).Translation;
        for (var tick = 0; tick < 12; tick++) { normal.World.Simulate(); driven.World.Simulate(); }
        Assert.True(Vector3.Distance(start, driven.World.WorldMatrix(driven.First.Index).Translation) > 16);
        Assert.NotEqual(normal.World.WorldMatrix(normal.First.Index), driven.World.WorldMatrix(driven.First.Index));
        Assert.Equal(normal.World.WorldMatrix(normal.Second.Index), driven.World.WorldMatrix(driven.Second.Index));
        Assert.Equal(normal.Second.Brain.Tick, driven.Second.Brain.Tick);
        Assert.Equal(normal.Second.State.Clock, driven.Second.State.Clock);
        Assert.Null(driven.Second.AiControlFrame);
    }
}
