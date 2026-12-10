using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Reclave.Engine;
using Reclave.Engine.Client;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Sounds;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Reclave.Protocol;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(UdpCollection.Name)]
public class Stage56PresentationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CameraTimelineRetainsPlayerActivatorForItsRealSceneStartMessage(bool scripted)
    {
        using var play = GamePlay.In([], objects: [TestWorld.Node("cam", ("CLASSNAME", "engine_path"),
            ("TARGETNAME", "cam"), ("TIMEDMESSAGE0", "0;0x1008;$activator;999"))]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var cam = Assert.Single(play.Server.FindAll("cam"));
        var requestTick = play.Server.Tick;
        Assert.Equal(1, play.Server.Send(ServerWorld.GameObjectIndex, new ObjectMessage(GameMessages.DiagnosticCutscene,
            Data: new CutsceneRequest("cam", Scripted: scripted))));
        play.Frame();
        Assert.True(Reclave.Game.Server.AI.AiWorld.Of(play.Server).ScriptOnly);
        if (scripted) { Assert.Equal(requestTick + 8, actor.CutsceneStartTick); play.Frame(7); }
        Assert.Equal(cam.Index, actor.State.CutsceneTarget);
    }

    [Fact]
    public void SceneStartUsesSenderAndReplacementKeepsEightTickDeadlineWithoutInput()
    {
        using var play = GamePlay.In([], objects: [Camera("first", "80,0,50"), Camera("second", "-80,0,50")]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var first = Assert.Single(play.Server.FindAll("first")); var second = Assert.Single(play.Server.FindAll("second"));
        var message = SimpleMessage.Parse("0x1008;$player;999;").Build(first.Index, actor.Index);
        Assert.Equal(1, play.Server.Send(actor.Index, message));
        var deadline = actor.CutsceneStartTick; Assert.Equal(play.Server.Tick + 8, deadline);
        Assert.Equal(0, actor.State.CutsceneTarget); Assert.True(Reclave.Game.Server.AI.AiWorld.Of(play.Server).ScriptOnly);
        Assert.Equal(CharacterFlags.Immobile | CharacterFlags.Hidden, actor.Core.Flags & (CharacterFlags.Immobile | CharacterFlags.Hidden));
        play.Frame(3); Assert.Equal(1, play.Server.Send(actor.Index, message with { Sender = second.Index }));
        Assert.Equal(deadline, actor.CutsceneStartTick); play.Frame(4);
        Assert.Equal(0, actor.State.CutsceneTarget); Assert.Equal(0xFF000000u, game.State.Color(play.Server.Tick));
        play.Frame(); Assert.Equal(second.Index, actor.State.CutsceneTarget); Assert.Equal(-1, actor.CutsceneStartTick);
        Assert.Equal("ingame_cutscene", play.Server.PlayerOf(0)!.Registry.Get(0, "WINDOW"));
        Assert.Equal(0u, game.State.FadeTo); Assert.Equal(500, game.State.FadeMilliseconds);
        play.Frame(10); Assert.Equal(0u, game.State.Color(play.Server.Tick));
        Assert.Equal(1, play.Server.Send(actor.Index, new ObjectMessage(GameMessages.EndInGameCutscene)));
        Assert.False(Reclave.Game.Server.AI.AiWorld.Of(play.Server).ScriptOnly);
        Assert.Equal("", play.Server.PlayerOf(0)!.Registry.Get(0, "WINDOW"));
    }

    [Theory]
    [InlineData(199, false)]
    [InlineData(200, true)]
    public void SceneStartSkipsFadeDelayOnlyAtOriginalAlphaThreshold(int alpha, bool immediate)
    {
        using var play = GamePlay.In([], objects: [Camera("cam", "80,0,50")]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]);
        game.State.FadeFrom = game.State.FadeTo = (uint)alpha << 24;
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var cam = Assert.Single(play.Server.FindAll("cam"));
        Assert.Equal(1, play.Server.Send(actor.Index, new ObjectMessage(GameMessages.StartInGameCutscene, Sender: cam.Index)));
        Assert.Equal(immediate ? cam.Index : 0, actor.State.CutsceneTarget);
        Assert.Equal(immediate ? -1 : play.Server.Tick + 8, actor.CutsceneStartTick);
        Assert.Equal(immediate ? 500 : 300, game.State.FadeMilliseconds);
    }

    [Fact]
    public void ActiveSceneChangesCameraImmediatelyWithoutRestartingFade()
    {
        using var play = GamePlay.In([], objects: [Camera("a", "80,0,50"), Camera("b", "-80,0,50")]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]);
        var a = Assert.Single(play.Server.FindAll("a")); var b = Assert.Single(play.Server.FindAll("b"));
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.CutsceneCamera, a.Index));
        play.Server.Send(game.Index, new ObjectMessage(GameMessages.Fade, 1234));
        var fadeStart = game.State.FadeStart;
        play.Frame(2); play.Server.Send(actor.Index, new ObjectMessage(GameMessages.StartInGameCutscene, Sender: b.Index));
        Assert.Equal(b.Index, actor.State.CutsceneTarget); Assert.Equal(-1, actor.CutsceneStartTick);
        Assert.Equal(1234, game.State.FadeMilliseconds); Assert.Equal(fadeStart, game.State.FadeStart);
    }

    [Fact]
    public void DeletedPendingCameraDoesNotBindReusedSlotOrLeavePlayerFrozen()
    {
        using var play = GamePlay.In([], objects: [Camera("cam", "80,0,50")]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var cam = Assert.Single(play.Server.FindAll("cam"));
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.StartInGameCutscene, Sender: cam.Index));
        play.Server.Destroy(cam.Index);
        var replacement = play.Server.Create(Camera("replacement", "-80,0,50")); Assert.Equal(cam.Index, replacement);
        play.Frame(8);
        Assert.Equal(0, actor.State.CutsceneTarget); Assert.Equal(-1, actor.CutsceneStartTick);
        Assert.Equal(ObjectFlags.None, actor.Core.Flags & (CharacterFlags.Immobile | CharacterFlags.Hidden | CharacterFlags.CutsceneCamera));
        Assert.False(Reclave.Game.Server.AI.AiWorld.Of(play.Server).ScriptOnly);
    }

    [Fact]
    public void EndMessageCancelsPendingSceneBeforeCameraAssignment()
    {
        using var play = GamePlay.In([], objects: [Camera("cam", "80,0,50")]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.StartInGameCutscene, Sender: Assert.Single(play.Server.FindAll("cam")).Index));
        Assert.Equal(1, play.Server.Send(actor.Index, new ObjectMessage(GameMessages.EndInGameCutscene)));
        play.Frame(10); Assert.Equal(-1, actor.CutsceneStartTick); Assert.Equal(0, actor.State.CutsceneTarget);
        Assert.Equal(ObjectFlags.None, actor.Core.Flags & (CharacterFlags.Immobile | CharacterFlags.Hidden));
    }

    [Fact]
    public void SceneStartUsesSignedSenderForImmediateOrbitAndIgnoresParameters()
    {
        using var play = GamePlay.In([]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        Assert.Equal(1, play.Server.Send(actor.Index, new ObjectMessage(GameMessages.StartInGameCutscene, 123, 1, ushort.MaxValue - 1)));
        Assert.Equal(2, actor.State.CutsceneMode); Assert.Equal(-1, actor.CutsceneStartTick);
        Assert.True((actor.Core.Flags & CharacterFlags.CutsceneCamera) != 0);
    }

    [Fact]
    public void SceneStartDoesNotHideOrImmobilizeSpectatorBeforeCameraAssignment()
    {
        using var play = GamePlay.In([], objects: [Camera("cam", "80,0,50")]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.SetCharacterFlags, (int)CharacterFlags.Spectator));
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.StartInGameCutscene, Sender: Assert.Single(play.Server.FindAll("cam")).Index));
        Assert.True(actor.CutsceneStartTick >= 0);
        Assert.Equal(ObjectFlags.None, actor.Core.Flags & (CharacterFlags.Immobile | CharacterFlags.Hidden));
    }

    [Theory]
    [InlineData(1, 201)]
    [InlineData(2, 401)]
    [InlineData(3, 600)]
    public void OrbitAutomaticallyFadesAtStrictFloatDurationThenEndsWithoutTimeLeap(int turns, int ticks)
    {
        using var play = GamePlay.In([]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        Assert.Equal(2, game.State.GameMode);
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.CutsceneCamera, -turns));
        play.Frame(ticks - 1);
        Assert.Equal(-1, actor.CutsceneSkipTick); Assert.True(actor.State.CutsceneAngle <= turns);
        play.Frame();
        Assert.Equal(play.Server.Tick + 8, actor.CutsceneSkipTick); Assert.Equal(0, actor.State.CutsceneAngle);
        Assert.Equal(300, game.State.FadeMilliseconds);
        play.Frame(7);
        Assert.True(CutscenePresentation.Cinematic(play.Client)); Assert.False(game.State.TimeLeap);
        play.Frame(); play.Frame(0);
        Assert.False(CutscenePresentation.Cinematic(play.Client)); Assert.False(play.Client.TimeLeap);
        Assert.Equal(ObjectFlags.None, actor.Core.Flags & (CharacterFlags.CutsceneCamera | CharacterFlags.Immobile | CharacterFlags.Hidden));
        play.Frame(10); Assert.Equal(0u, game.State.Color(play.Server.Tick));
    }

    [Fact]
    public void ManualOrbitSkipEndsAfterEightTicksWithoutAcceleratingDelayedScript()
    {
        using var play = GamePlay.In([], objects: [TestWorld.Node("script", ("CLASSNAME", "Trigger_Ext"),
            ("TARGETNAME", "script"), ("DELAY", "1"), ("MESSAGE_DELAYED", "0x1014;$activator;7"))]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.CutsceneCamera, -3));
        play.Server.Send(Assert.Single(play.Server.FindAll("script")).Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        actor.ProcessControl(ControlRecord.Command(ControlCommands.SkipInGameCutscene));
        Assert.Equal(play.Server.Tick + 8, actor.CutsceneSkipTick);
        play.Frame(7); Assert.True(CutscenePresentation.Cinematic(play.Client)); Assert.False(game.State.TimeLeap);
        play.Frame(); play.Frame(0);
        Assert.False(CutscenePresentation.Cinematic(play.Client)); Assert.False(game.State.TimeLeap); Assert.Equal(0, actor.Coins);
        play.Frame(12); Assert.Equal(7, actor.Coins); Assert.False(play.Client.TimeLeap);
    }

    [Fact]
    public void ZeroOrbitCountStaysActiveAndPreservesAccumulatedAngleWhenCameraIsReassigned()
    {
        using var play = GamePlay.In([]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.CutsceneCamera, -256));
        play.Frame(220); Assert.True(actor.State.CutsceneAngle > 1); Assert.Equal(-1, actor.CutsceneSkipTick);
        var angle = actor.State.CutsceneAngle;
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.CutsceneCamera));
        play.Frame(5); Assert.Equal(angle, actor.State.CutsceneAngle);
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.CutsceneCamera, -3));
        play.Frame(); Assert.Equal(angle + 0.005f, actor.State.CutsceneAngle);
    }

    [Theory]
    [InlineData(0f, 0.245f)]
    [InlineData(1f, 0.25f)]
    public void OrbitTurnsViewAroundItsDownAxisAfterOffsetTracing(float fraction, float turns)
    {
        var world = PhysicsTests.Level([]);
        var camera = new CharacterCamera();
        var core = new ObjectCore { Flags = CharacterFlags.CutsceneCamera };
        var state = new CharacterState { CutsceneAngle = 0.25f };
        var placement = EngineAngles.Matrix(new Vector3(0, 0.1f, 0.2f)); placement.Translation = new Vector3(1, 2, 3);
        var result = camera.View(world.Physics, 0, core, placement, fraction, new CharacterCameraSettings(), state);
        var forward = new Vector3(placement.M11, placement.M12, placement.M13);
        var right = -new Vector3(placement.M21, placement.M22, placement.M23);
        var seen = new Vector3(result.M11, result.M12, result.M13);
        Assert.Equal(MathF.Cos(turns * MathF.Tau), Vector3.Dot(seen, forward), 5);
        Assert.Equal(MathF.Sin(turns * MathF.Tau), Vector3.Dot(seen, right), 5);
        Assert.Equal(placement.M31, result.M31); Assert.Equal(placement.M32, result.M32); Assert.Equal(placement.M33, result.M33);
        Assert.Equal(placement.Translation, result.Translation);
    }

    [Fact]
    public void SkipWaitsEightServerTicksWithoutInputRunsDelayedScriptAndFadesBackAtTheNaturalEnd()
    {
        using var play = GamePlay.In([], objects: [Camera("cam", "80,0,50"), TestWorld.Node("script",
            ("CLASSNAME", "Trigger_Ext"), ("TARGETNAME", "script"), ("DELAY", "1"),
            ("MESSAGE_DELAYED", "0x1014;$activator;7"))]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]); game.State.GameMode = 2;
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        Assert.True(game.StartCutscene("cam", 2));
        var script = Assert.Single(play.Server.FindAll("script"));
        play.Server.Send(script.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: actor.Index));
        Assert.Equal(0, actor.Coins);
        Assert.True(actor.ProcessControl(ControlRecord.Command(ControlCommands.SkipInGameCutscene)));
        var scheduled = actor.CutsceneSkipTick;
        Assert.Equal(play.Server.Tick + 8, scheduled);
        Assert.True(actor.ProcessControl(ControlRecord.Command(ControlCommands.SkipInGameCutscene)));
        Assert.Equal(scheduled, actor.CutsceneSkipTick);
        play.Frame(7); Assert.False(game.State.TimeLeap); Assert.Equal(0xFF000000u, game.State.Color(play.Server.Tick));
        play.Frame(); Assert.True(game.State.TimeLeap); Assert.True(play.Client.TimeLeap, $"server={game.State.TimeLeap};state={CutscenePresentation.State(play.Client).TimeLeap};tick={play.Client.ServerTick};queued={play.Session.QueuedUpdates};gameclass={play.Client[game.Index]?.Class.GetType().Name}"); Assert.Equal(-1, actor.CutsceneSkipTick);
        for (var tick = 0; tick < 32; tick++) { play.Frame(); }
        Assert.False(game.State.TimeLeap);
        play.Frame(0);
        Assert.False(play.Client.TimeLeap);
        Assert.Equal(7, actor.Coins);
        Assert.Equal(0, actor.State.CutsceneTarget);
        play.Frame(10); Assert.False(CutscenePresentation.Cinematic(play.Client)); Assert.Equal(0u, game.State.Color(play.Server.Tick));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResultResetCancelsPendingOrActiveSkipWithoutChangingTheResult(bool active)
    {
        using var play = GamePlay.In([], objects: [Camera("cam", "80,0,50")]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]); game.State.GameMode = 2;
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        Assert.True(game.StartCutscene("cam", 20)); actor.ProcessControl(ControlRecord.Command(ControlCommands.SkipInGameCutscene));
        if (active) { play.Frame(8); Assert.True(game.State.TimeLeap); }
        Assert.Equal(1, play.Server.Send(actor.Index, new ObjectMessage(GameMessages.ResetCutsceneSkip)));
        Assert.Equal(-1, actor.CutsceneSkipTick); Assert.False(game.State.TimeLeap); Assert.Null(game.LevelResult);
        play.Frame(10); Assert.False(game.State.TimeLeap);
        actor.ProcessControl(ControlRecord.Command(ControlCommands.SkipInGameCutscene)); play.Frame(8);
        Assert.True(game.State.TimeLeap);
        play.Server.Send(game.Index, new ObjectMessage(0x128, 1));
        Assert.False(game.State.TimeLeap); Assert.Equal(-1, actor.CutsceneSkipTick); Assert.Equal(1, game.LevelResult);
        play.Server.Send(game.Index, new ObjectMessage(0x128, 0)); Assert.Equal(1, game.LevelResult);
    }

    [Fact]
    public void ScriptEndClearsSharedCameraFreezeAndSkipAndRejectsOtherPhases()
    {
        using var play = GamePlay.In([], objects: [Camera("cam", "80,0,50")]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]); game.State.GameMode = 2;
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        Assert.True(game.StartCutscene("cam", 20)); actor.ProcessControl(ControlRecord.Command(ControlCommands.SkipInGameCutscene));
        play.Frame(8); Assert.True(game.State.TimeLeap, $"world={play.Server.Tick};actor={actor.State.Clock};skip={actor.CutsceneSkipTick};mode={game.State.GameMode};camera={actor.State.CutsceneTarget};flags={actor.Core.Flags};next={actor.NextRefreshTick}");
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.SetCharacterFlags, (int)(CharacterFlags.Immobile | CharacterFlags.Hidden)));
        Assert.Equal(1, play.Server.Send(actor.Index, new ObjectMessage(GameMessages.EndInGameCutscene)));
        Assert.Equal(ObjectFlags.None, actor.Core.Flags & (CharacterFlags.CutsceneCamera | CharacterFlags.Immobile | CharacterFlags.Hidden));
        Assert.False(game.State.TimeLeap); Assert.Equal(0, play.Server.PlayerOf(0)!.Registry.GetInt(0, ClientRegistry.ForceCameraTarget));
        game.State.GameMode = 10;
        Assert.Equal(0, play.Server.Send(actor.Index, new ObjectMessage(GameMessages.EndInGameCutscene)));
        play.Frame(10); Assert.Equal(0u, game.State.Color(play.Server.Tick));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(10)]
    public void SkipRequiresAnActiveCameraAndAllowedGameMode(int mode)
    {
        using var play = GamePlay.In([], objects: [Camera("cam", "80,0,50")]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        game.State.GameMode = 2; Assert.False(game.RequestCutsceneSkip(actor));
        Assert.True(game.StartCutscene("cam", 20)); game.State.GameMode = (byte)mode;
        Assert.False(game.RequestCutsceneSkip(actor)); Assert.Equal(-1, actor.CutsceneSkipTick);
        Assert.False(game.State.TimeLeap); Assert.Equal(0, game.State.FadeMilliseconds);
    }

    [Fact]
    public void CameraRemovalAndWorldChangeCancelTimeLeap()
    {
        using var play = GamePlay.In([], objects: [Camera("cam", "80,0,50")]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]); game.State.GameMode = 2;
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        Assert.True(game.StartCutscene("cam", 20)); actor.ProcessControl(ControlRecord.Command(ControlCommands.SkipInGameCutscene));
        play.Frame(8); Assert.True(game.State.TimeLeap);
        play.Server.Destroy(actor.State.CutsceneTarget); play.Frame(); Assert.False(game.State.TimeLeap);
        var camera = play.Server.Create(Camera("new", "80,0,50"));
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.CutsceneCamera, camera));
        actor.ProcessControl(ControlRecord.Command(ControlCommands.SkipInGameCutscene)); play.Frame(8); Assert.True(game.State.TimeLeap);
        play.Server.ChangeWorld("Room"); Assert.False(game.State.TimeLeap); play.Frame(); Assert.False(play.Client.TimeLeap);
    }

    [Theory]
    [InlineData(0, 0x00000000u)]
    [InlineData(10, 0x7F000000u)]
    [InlineData(20, 0xFF000000u)]
    [InlineData(40, 0xFF000000u)]
    public void FadeUsesServerTimeAndClampsItsEnds(int elapsed, uint expected)
    {
        var state = new GameState { FadeStart = 100, FadeMilliseconds = 1000, FadeTo = 0xFF000000 };
        Assert.Equal(expected, state.Color(100 + elapsed));
        Assert.Equal(0u, state.Color(90));
    }

    [Fact]
    public void FadeMessageQueryPauseAndNewWorldAgree()
    {
        using var play = GamePlay.In([]);
        play.Server.Send(ServerWorld.GameObjectIndex, new ObjectMessage(GameMessages.Fade, 1000));
        play.Frame(10);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]);
        Assert.Equal(game.State.Color(play.Server.Tick), CutscenePresentation.State(play.Client).Color(play.Client.ServerTick));
        Assert.Equal(unchecked((int)game.State.Color(play.Server.Tick)), play.Server.Send(game.Index, new ObjectMessage(GameMessages.FadeColor)));
        var tick = play.Server.Tick; play.Server.PausedByHost = true; play.Frame(5);
        Assert.Equal(tick, play.Server.Tick);
        play.Server.PausedByHost = false;
        play.Server.Send(game.Index, new ObjectMessage(GameMessages.Fade, -1000));
        play.Frame(20); Assert.Equal(0u, game.State.Color(play.Server.Tick));
        play.Server.Send(game.Index, new ObjectMessage(GameMessages.Fade, 0));
        Assert.Equal(0xFF000000u, game.State.Color(play.Server.Tick));
        play.Server.ChangeWorld("Room"); Assert.Equal(0u, game.State.Color(play.Server.Tick));
    }

    [Fact]
    public void CharacterCameraUsesAttachAndReturnsAfterDeletionOrIndexReuse()
    {
        using var play = GamePlay.In([], objects: [Camera("cam", "80,0,50")]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var cam = Assert.Single(play.Server.FindAll("cam"));
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.CutsceneCamera, cam.Index)); play.Frame();
        Assert.True(play.Client.TryGetCamera(out var view));
        var answer = new StrongBox<Matrix4x4>();
        Assert.Equal(1, play.Server.Send(actor.Index, new ObjectMessage(ObjectMessages.GetWorldMatrix, Data: answer)));
        Assert.Equal(answer.Value.Translation, view.Matrix.Translation);
        Assert.False(play.Client[actor.Index]!.Class.Predicts(play.Client[actor.Index]!, play.Client));
        var position = play.Server.WorldMatrix(actor.Index).Translation;
        play.Input.SetMove(new Vector3(1, 0, 0)); play.Frame(3);
        Assert.Equal(position.X, play.Server.WorldMatrix(actor.Index).Translation.X);
        var old = cam.Generation; play.Server.Destroy(cam.Index); play.Frame();
        var replacement = play.Server.Create(Camera("new", "-80,0,50")); play.Frame();
        if (replacement == cam.Index) { Assert.NotEqual(old, play.Server[replacement]!.Generation); }
        Assert.Equal(0, actor.State.CutsceneTarget);
        Assert.Equal(ObjectFlags.None, actor.Core.Flags & CharacterFlags.CutsceneCamera);
        Assert.True(play.Client.TryGetCamera(out view)); Assert.NotEqual(new Vector3(-80, 0, 50), view.Matrix.Translation);
    }

    [Fact]
    public void CameraCyclesSelfAndNegativeSpecialModeAreSafe()
    {
        using var play = GamePlay.In([], objects: [Camera("a", "30,0,50"), Camera("b", "60,0,50")]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.CutsceneCamera, actor.Index));
        Assert.Equal(0, actor.State.CutsceneTarget);
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.CutsceneCamera, -3)); play.Frame();
        Assert.Equal(3, actor.State.CutsceneMode); Assert.True(CutscenePresentation.Cinematic(play.Client));
        var a = Assert.IsAssignableFrom<AttachObject>(Assert.Single(play.Server.FindAll("a")));
        var b = Assert.IsAssignableFrom<AttachObject>(Assert.Single(play.Server.FindAll("b")));
        a.State.JumpTarget = (ushort)b.Index; a.State.JumpGeneration = b.Generation; a.State.JumpTick = 1;
        b.State.JumpTarget = (ushort)a.Index; b.State.JumpGeneration = a.Generation; b.State.JumpTick = 1;
        play.Server.Send(a.Index, new ObjectMessage(ObjectMessages.Impulse, 1)); play.Server.Send(b.Index, new ObjectMessage(ObjectMessages.Impulse, 1));
        play.Frame(4);
        var answer = new StrongBox<Matrix4x4>(Matrix4x4.Identity);
        Assert.Equal(0, play.Server.Send(a.Index, new ObjectMessage(ObjectMessages.GetWorldMatrix, Data: answer)));
        Assert.False(CutscenePresentation.TryCamera(play.Client[a.Index]!, play.Client, out _));
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.CutsceneCamera)); play.Frame();
        Assert.False(CutscenePresentation.Cinematic(play.Client));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CharacterCameraTargetUsesTheRemoteHeadForNpcAndOtherPlayer(bool otherPlayer)
    {
        var files = Files(); files.AddWorld("Room.xw", TestBsp.Level(100, 200, []));
        using var harness = new Harness(0, files: files, world: "Room", level:
        [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0")),
            TestWorld.Node("start", ("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "0,0,3")),
            TestWorld.Node("npc", ("CLASSNAME", "Character"), ("TARGETNAME", "npc"), ("ORIGIN", "80,0,3"))]);
        var first = harness.Connect("first", PlayerOptions());
        var second = otherPlayer ? harness.Connect("second", PlayerOptions()) : null;
        harness.Load(); harness.Frame(4);
        var target = otherPlayer ? harness.World[second!.World.PlayerObject]! : Assert.Single(harness.World.FindAll("npc"));
        harness.World.Send(first.World.PlayerObject, new ObjectMessage(GameMessages.CutsceneCamera, target.Index)); harness.Frame(4);
        first.World.Fraction = 1;
        var expected = new StrongBox<Matrix4x4>();
        Assert.Equal(1, harness.World.Send(first.World.PlayerObject, new ObjectMessage(ObjectMessages.GetWorldMatrix, Data: expected)));
        Assert.True(first.World.TryGetCamera(out var camera));
        Assert.True(Vector3.Distance(expected.Value.Translation, camera.Matrix.Translation) < 0.01f);
        var settings = CharacterClient.CameraSettings(first.World); settings.Mode = 3; settings.ThirdPerson = false;
        var player = harness.World.PlayerOfObject(first.World.PlayerObject)!;
        player.Registry.Set(ClientRegistry.Main, ClientRegistry.ForceCameraTarget, target.Index);
        player.Registry.Set(ClientRegistry.Main, ClientRegistry.ForceCameraGeneration, target.Generation);
        for (var tick = 0; tick < 4; tick++) { harness.Frame(); }
        first.World.Fraction = 1;
        Assert.Equal(1, harness.World.Send(first.World.PlayerObject, new ObjectMessage(ObjectMessages.GetWorldMatrix, Data: expected)));
        Assert.Equal(target.Index, first.World.Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraTarget));
        Assert.Equal(target.Generation, first.World.Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraGeneration));
        Assert.True(first.World.TryGetCamera(out camera));
        Assert.True(Vector3.Distance(expected.Value.Translation, camera.Matrix.Translation) < 0.01f);
    }

    [Fact]
    public void RemoteCharacterCameraUsesTheCrouchingHead()
    {
        using var play = GamePlay.In([], objects: [TestWorld.Node("npc", ("CLASSNAME", "Character"), ("TARGETNAME", "npc"), ("ORIGIN", "80,0,3"))]);
        var npc = Assert.Single(play.Server.FindAll("npc")); var copy = play.Client[npc.Index]!;
        npc.Core.Flags |= CharacterFlags.Crouching; copy.Core.Flags |= CharacterFlags.Crouching;
        play.Client.Fraction = 1;
        var expected = new StrongBox<Matrix4x4>();
        Assert.Equal(1, play.Server.Send(npc.Index, new ObjectMessage(ObjectMessages.GetWorldMatrix, Data: expected)));
        Assert.True(CutscenePresentation.TryCamera(copy, play.Client, out var camera));
        Assert.True(Vector3.Distance(expected.Value.Translation, camera.Translation) < 0.01f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NegativeCameraOrbitsTheHeadRespectsWallsAndReturnsToTheSelectedMode(bool wall)
    {
        TestBrush[] brushes = wall ? [TestBrush.Box(new Vector3(-30, -100, 0), new Vector3(-20, 100, 200))] : [];
        using var play = GamePlay.In(brushes);
        CharacterClient.CameraSettings(play.Client).Mode = 0; play.Settle();
        Assert.True(play.Client.TryGetCamera(out var before));
        play.Server.Send(play.Client.PlayerObject, new ObjectMessage(GameMessages.CutsceneCamera, -3));
        ClientCamera halfway = default;
        for (var tick = 0; tick < 120; tick++)
        {
            play.Frame(); Assert.True(play.Client.TryGetCamera(out var camera));
            if (wall) { Assert.True(camera.Matrix.Translation.X > -20); }
            if (tick == 59) { halfway = camera; }
        }
        Assert.True(play.Client.TryGetCamera(out var after));
        Assert.True(Vector3.Distance(halfway.Matrix.Translation, after.Matrix.Translation) > 10);
        Assert.Equal(before.Matrix.Translation.Z, after.Matrix.Translation.Z, 2);
        Assert.True(CutscenePresentation.Cinematic(play.Client));
        Assert.False(play.Client.Prediction.HasHead);
        play.Server.Send(play.Client.PlayerObject, new ObjectMessage(GameMessages.CutsceneCamera)); play.Settle();
        Assert.False(CutscenePresentation.Cinematic(play.Client)); Assert.True(play.Client.Prediction.HasHead);
        Assert.True(play.Client.TryGetCamera(out var restored));
        Assert.True(Vector3.Distance(before.Matrix.Translation, restored.Matrix.Translation) < 0.1f);
    }

    [Theory]
    [InlineData(0, 0f, -40f)]
    [InlineData(50, -40f, 0f)]
    [InlineData(100, 0f, 40f)]
    public void SpecialCameraPhaseUsesReplicatedAngleEvenForAFreshCamera(int elapsed, float right, float forward)
    {
        var world = PhysicsTests.Level([]);
        var camera = new CharacterCamera();
        var core = new ObjectCore { Flags = CharacterFlags.CutsceneCamera | CharacterFlags.Noclip };
        var state = new CharacterState { Clock = 1000, CutsceneTick = 1000, CutsceneAngle = elapsed * 0.005f,
            Zoom = 1, CameraBehindHead = new Vector3(0, -20, -80) };
        for (var tick = 0; tick < 120; tick++) { camera.Tick(world.Physics, 0, core, state, Matrix4x4.Identity, new CharacterCameraSettings { Mode = 0 }); }
        Assert.True(Vector3.Distance(new Vector3(right, 0, forward), camera.Offset) < 0.01f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RemoteCameraMovesPvsAndLateClientJoinsWithoutRestart(bool forced)
    {
        var files = Files(); files.AddWorld("Corridor.xw", TestBsp.Corridor());
        List<RegistryNode> level = [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0")),
            TestWorld.Node("start", ("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "-200,0,50")), Camera("cam", "200,0,50"),
            TestWorld.Node("visible", ("CLASSNAME", "Counter"), ("TARGETNAME", "visible"), ("ORIGIN", "200,30,50"))];
        using var harness = new Harness(0, level: level, files: files, world: "Corridor"); harness.Connect("first", PlayerOptions()); harness.Load();
        for (var tick = 0; tick < 25; tick++) { harness.Frame(); }
        var session = harness.Clients[0]; var camera = Assert.Single(harness.World.FindAll("cam")); var visible = Assert.Single(harness.World.FindAll("visible"));
        Assert.Null(session.World[visible.Index]);
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        if (forced) { Assert.True(game.StartCutscene("cam", 10, 1)); }
        else { harness.World.Send(session.World.PlayerObject, new ObjectMessage(GameMessages.CutsceneCamera, camera.Index)); }
        for (var tick = 0; tick < 8; tick++) { harness.Frame(); }
        Assert.NotNull(session.World[visible.Index]); Assert.NotNull(session.World[camera.Index]);
        if (forced)
        {
            var began = camera.Core.AnimationTick;
            var late = harness.Connect("late", PlayerOptions()); harness.Load(); harness.Frame(4);
            Assert.Equal(camera.Index, late.World.Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraTarget));
            Assert.Equal(began, camera.Core.AnimationTick);
            Assert.True(late.World.TryGetCamera(out var view)); Assert.Equal(200, view.Matrix.Translation.X);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OwnedHudAndAddressedEventsStayWithTheirOwner(bool udp)
    {
        var files = Files(); files.AddWorld("Room.xw", TestBsp.Level(100, 200, []));
        using var harness = new Harness(0, udp: udp, files: files, world: "Room", level: [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0")), TestWorld.Node("start", ("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "0,0,3"))]);
        harness.Connect("first", PlayerOptions()); harness.Connect("second", PlayerOptions()); harness.Load(); harness.Frame(4);
        var first = harness.Clients[0]; var second = harness.Clients[1];
        var actor = Assert.IsType<CharacterObject>(harness.World[first.World.PlayerObject]);
        harness.World.Send(actor.Index, new ObjectMessage(GameMessages.AddCoins, 7));
        harness.Frame(4); if (udp) { Assert.True(harness.WaitFor(() => first.World[actor.Index] is not null && second.World[actor.Index] is not null && State(first.World, actor.Index).HudCoins == 7)); }
        Assert.Equal(7, State(first.World, actor.Index).HudCoins); Assert.Equal(0, State(second.World, actor.Index).HudCoins);
        var writer = new NetWriter(21); writer.WriteByte(0x56); writer.WriteInt32(harness.World.Tick); writer.WriteInt32(17); writer.WriteVector3(new Vector3(100, 0, 50));
        var bytes = writer.Written.ToArray();
        var counter = harness.World.Create(TestWorld.Node("counter", ("CLASSNAME", "Counter")));
        harness.Frame(4); if (udp) { Assert.True(harness.WaitFor(() => first.World[counter] is not null && second.World[counter] is not null)); }
        var receiver0 = Assert.IsType<CounterClient>(first.World[counter]!.Class);
        var receiver1 = Assert.IsType<CounterClient>(second.World[counter]!.Class);
        harness.World.SendNetMessage(counter, bytes, first.ClientId); harness.Frame();
        if (udp) { Assert.True(harness.WaitFor(() => receiver0.NetMessages.Any(m => m.Index == counter && m.Data.SequenceEqual(bytes)))); }
        Assert.Single(receiver0.NetMessages, m => m.Index == counter && m.Data.SequenceEqual(bytes));
        Assert.DoesNotContain(receiver1.NetMessages, m => m.Index == counter && m.Data.SequenceEqual(bytes));
    }

    [Fact]
    public void RpgHudQuestItemsFromFourInventoriesAndPickupParametersAreRendered()
    {
        var nodes = Enumerable.Range(0, 4).Select(i => TestWorld.Node("item" + i, ("RPGCLASS", "item"), ("ITEMTYPE", (i * 256).ToString()),
            ("NUMITEMS", "9"), ("FLAGS", "renderquantity+questitem"), ("ICONSURFACE", "icon" + i), ("PICKUPMSG", "Stage56:7"))).ToArray();
        var factory = new RpgFactory(TemplateLibrary.FromNodes(nodes));
        var dialogue = new RegistryNode("dialogue", ""); var line = new RegistryNode("7", ""); line.SetValue("TEXT", "picked §p0"); line.SetValue("SUBTITLEDURATION", "4"); dialogue.Add(line);
        using var play = GamePlay.With([], files => files.AddDialogue("Stage56", Dialogue.Merge("Stage56", ["Stage56"], [dialogue])));
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        for (var slot = 0; slot < 4; slot++)
        {
            var item = Assert.IsType<RpgItem>(factory.Create("item" + slot)); Assert.True(actor.Rpg.GiveItem(item).Accepted);
            actor.Rpg.Select(slot, item.ItemType);
        }
        actor.Rpg.Attribute("wait").Current = 0; play.Frame(20);
        play.Server.Send(actor.Index, new ObjectMessage(310, 42, Data: "Stage56:7")); play.Frame();
        var state = State(play.Client, actor.Index);
        Assert.Equal(9, HudData.Quantity(state.HudSlot0));
        Assert.All(new[] { state.HudSlot1, state.HudSlot2, state.HudSlot3 }, item => Assert.Equal(-1, HudData.Quantity(item)));
        var sink = new Overlay(); HudPresentation.Render(play.Client, sink);
        SubtitlePresentation.Render(play.Client, sink, actor.Core.Position);
        Assert.Contains(sink.Texts, text => text == "picked 42");
        Assert.All(Enumerable.Range(0, 4), slot => Assert.Contains("icon" + slot, sink.Surfaces));
        var others = state.ForOthers(); Assert.Equal(0u, others.HudSlot0); Assert.Equal(0, others.PickupDialogue); Assert.Equal(state.Health, others.Health);
        for (var tick = 0; tick < 81; tick++) { play.Frame(); }
        sink = new Overlay(); SubtitlePresentation.Render(play.Client, sink, actor.Core.Position); Assert.DoesNotContain("picked 42", sink.Texts);
    }

    [Fact]
    public void PotionCountSurvivesPickupTimeoutAndAmmoUntilTheLastPotionIsUsed()
    {
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("shield_hud", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x100"), ("ICONSURFACE", "shield")),
            TestWorld.Node("potion_hud", ("RPGCLASS", "potion"), ("ITEMTYPE", "0x106"), ("NUMITEMS", "2"),
                ("FLAGS", "renderquantity+questitem+forceselected"), ("ICONSURFACE", "potions"), ("POTION_HEALTH", "10")),
            TestWorld.Node("key_hud", ("RPGCLASS", "item"), ("ITEMTYPE", "0x121"), ("FLAGS", "questitem"), ("ICONSURFACE", "key")),
            TestWorld.Node("bow_hud", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x20"), ("LINKEDITEMTYPES", "0x120")),
            TestWorld.Node("ammo_hud", ("RPGCLASS", "burstammo"), ("ITEMTYPE", "0x120"), ("NUMITEMS", "30"),
                ("FLAGS", "renderquantity"), ("ICONSURFACE", "ammo"))
        ]));
        using var play = GamePlay.In([]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        Assert.True(actor.Rpg.GiveItem(Assert.IsType<RpgShield>(factory.Create("shield_hud"))).Accepted);
        Assert.True(actor.Rpg.Select(1, 0x100));
        actor.Rpg.Attribute("wait").Current = 0;
        play.Frame(20);
        actor.Rpg.GiveItem(Assert.IsType<RpgItem>(factory.Create("key_hud")));
        // Обработка подбора сервером, включая уведомление на четыре секунды.
        Assert.NotEqual(0, play.Server.Send(actor.Index, new ObjectMessage(GameMessages.GroundPickup,
            Data: Assert.IsType<RpgPotion>(factory.Create("potion_hud")))));
        for (var tick = 0; tick < 100; tick++) { play.Frame(); }
        Assert.Equal(0x100, actor.Rpg.Inventories[1].Equipped!.ItemType);
        var state = State(play.Client, actor.Index);
        Assert.True(play.Client.ServerTick - state.PickupTick > 80);
        Assert.Equal("potions", HudData.SurfaceName(play.Client.Resources, HudData.Surface(state.HudSlot0)));
        Assert.Equal(2, HudData.Quantity(state.HudSlot0));
        Assert.Equal("key", HudData.SurfaceName(play.Client.Resources, HudData.Surface(state.HudSlot1)));
        Assert.Equal(0u, state.HudSlot2); Assert.Equal(0u, state.HudSlot3);
        // Состояние боеприпасов не замещает questitem на клиенте.
        var ammo = Assert.IsType<RpgAmmo>(factory.Create("ammo_hud")); Assert.True(ammo.Load(3));
        Assert.True(actor.Rpg.GiveItem(ammo).Accepted);
        Assert.True(actor.Rpg.GiveItem(Assert.IsType<RpgWeapon>(factory.Create("bow_hud"))).Accepted);
        Assert.True(actor.Rpg.Select(0, 0x20, forced: true)); Assert.True(actor.Rpg.Select(1, 0x120, forced: true));
        actor.Rpg.Attribute("wait").Current = 0; play.Frame(20);
        var sink = new Overlay(); HudPresentation.Render(play.Client, sink);
        Assert.Contains("potions", sink.Surfaces); Assert.Contains("key", sink.Surfaces);
        Assert.Contains("2", sink.Texts); Assert.DoesNotContain("3", sink.Texts);
        Assert.Single(sink.Drawn, text => text.Text == "30" && text.Font == "Numbers");
        Assert.Equal(1, play.Server.Send(actor.Index, new ObjectMessage(GameMessages.UseHint, Sender: actor.Index, Data: "key_hud")));
        play.Frame(); sink = new Overlay(); HudPresentation.Render(play.Client, sink);
        Assert.Contains("key", sink.Surfaces);
        Assert.Single(sink.Drawn, text => text.Text == "30" && text.Font == "Numbers");
        actor.Rpg.Attribute("health").Current = 50; actor.Rpg.Attribute("maxhealth").Current = 100;
        var use = new ControlRecord(ControlType.ActivateItem, "0x106"u8);
        Assert.True(actor.ProcessControl(use)); play.Frame();
        Assert.Equal(1, HudData.Quantity(State(play.Client, actor.Index).HudSlot0));
        // The second potion waits for the first to be drunk (ReviewV12 H12-1).
        Assert.True(actor.ProcessControl(use));
        for (var tick = 0; tick < 100 && actor.Rpg.FindItem(0x106) is not null; tick++) { play.Frame(); }
        play.Frame();
        Assert.Null(actor.Rpg.FindItem(0x106));
        state = State(play.Client, actor.Index);
        Assert.Equal("key", HudData.SurfaceName(play.Client.Resources, HudData.Surface(state.HudSlot0)));
        Assert.Equal(-1, HudData.Quantity(state.HudSlot0)); Assert.Equal(0u, state.HudSlot1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    public void QuestItemQuantityShiftsOnlyOccupiedSlotsAndSkipsEmptyPotion(int keys)
    {
        var nodes = Enumerable.Range(0, keys).Select(i => TestWorld.Node("key" + i, ("RPGCLASS", "item"),
            ("ITEMTYPE", (0x100 + i).ToString()), ("FLAGS", "questitem"), ("ICONSURFACE", "key" + i))).ToList();
        nodes.Add(TestWorld.Node("review_potion", ("RPGCLASS", "potion"), ("ITEMTYPE", "0x306"),
            ("NUMITEMS", "0"), ("FLAGS", "renderquantity+questitem"), ("ICONSURFACE", "potion")));
        var factory = new RpgFactory(TemplateLibrary.FromNodes(nodes));
        using var play = GamePlay.In([]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        foreach (var node in nodes) { Assert.True(actor.Rpg.GiveItem(Assert.IsAssignableFrom<RpgItem>(factory.Create(node.Key))).Accepted); }
        var potion = Assert.IsType<RpgPotion>(actor.Rpg.FindItem(0x306));
        Assert.Equal(0, potion.NumItems); play.Frame();
        var state = State(play.Client, actor.Index);
        var slots = new[] { state.HudSlot0, state.HudSlot1, state.HudSlot2, state.HudSlot3 };
        Assert.Equal(keys, slots.Count(slot => slot != 0));
        Assert.DoesNotContain(slots, slot => HudData.SurfaceName(play.Client.Resources, HudData.Surface(slot)) == "potion");
        potion.Read([new RegistryNode("NUMITEMS", "2")]); play.Frame();
        state = State(play.Client, actor.Index);
        Assert.Equal("potion", HudData.SurfaceName(play.Client.Resources, HudData.Surface(state.HudSlot0)));
        slots = [state.HudSlot0, state.HudSlot1, state.HudSlot2, state.HudSlot3];
        Assert.All(slots.Skip(Math.Min(keys + 1, 4)), slot => Assert.Equal(0u, slot));
        if (keys == 4)
        { Assert.Equal("key1", HudData.SurfaceName(play.Client.Resources, HudData.Surface(state.HudSlot1))); }
    }

    [Theory]
    [InlineData(0, 0, 1f)]
    [InlineData(7, 0, 1f)]
    [InlineData(0, 600, 0.5f)]
    [InlineData(7, 600, 0.8f)]
    [InlineData(-1, 0, 1f)]
    public void CoinModelAndCounterFollowOwnedMoneyAndLevelLimit(int coins, int limit, float scale)
    {
        using var play = GamePlay.In([]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.AddCoins, coins));
        Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]).State.CoinLimit = limit;
        play.Frame();
        var sink = new Overlay { HudScale = scale }; HudPresentation.Render(play.Client, sink);
        if (coins == 0 && limit == 0) { Assert.Empty(sink.Models); Assert.DoesNotContain("0", sink.Texts); return; }
        var model = Assert.Single(sink.Models);
        Assert.Equal(@"world\stuff\coin", model.Name);
        Assert.Equal(new Vector4(640 - 150 * scale, 15 * scale, 45 * scale, 45 * scale), model.Rectangle);
        Assert.Equal((float)play.Client.Time, model.Time);
        var counter = coins.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (limit > 0) { counter += "/" + limit.ToString(System.Globalization.CultureInfo.InvariantCulture); }
        var text = Assert.Single(sink.Drawn, item => item.Text == counter);
        Assert.Equal("Clairvaux", text.Font);
        Assert.InRange(Vector2.Distance(new Vector2(640 - 105 * scale, 23.5f * scale), text.Position), 0, 0.0001f);
        Assert.Equal(18 * scale, text.Size);

        actor.State.Options |= CharacterOptions.NoHud; play.Frame();
        sink = new Overlay(); HudPresentation.Render(play.Client, sink); Assert.Empty(sink.Models);
    }

    [Fact]
    public void HandGlowOnlyMarksAFreshUseHintAndRestoresTheEquippedItem()
    {
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("weapon_hud", ("RPGCLASS", "item"), ("ITEMTYPE", "0"), ("ICONSURFACE", "weapon")),
            TestWorld.Node("shield_hud", ("RPGCLASS", "item"), ("ITEMTYPE", "0x101"), ("ICONSURFACE", "shield")),
            TestWorld.Node("use_generic", ("RPGCLASS", "item"), ("ITEMTYPE", "0x10e"), ("ICONSURFACE", "use")),
        ]));
        using var play = GamePlay.In([]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        foreach (var name in new[] { "weapon_hud", "shield_hud", "use_generic" })
        { Assert.True(actor.Rpg.GiveItem(Assert.IsType<RpgItem>(factory.Create(name))).Accepted); }
        Assert.True(actor.Rpg.Select(0, 0)); Assert.True(actor.Rpg.Select(1, 0x101));
        actor.Rpg.Attribute("wait").Current = 0; play.Frame(20);
        Assert.Equal("shield_hud", actor.Rpg.Inventories[1].Equipped!.Name);
        CheckHud("shield", glow: false);

        // Подсказка заменяет только вторую руку; обновление продлевает её срок.
        Assert.Equal(1, SendHint()); play.Frame(); CheckHud("use", glow: true);
        play.Frame(); CheckHud("use", glow: true);
        Assert.Equal(1, SendHint()); play.Frame(2); CheckHud("use", glow: true);
        play.Frame(); CheckHud("shield", glow: false);

        Assert.Equal(1, SendHint()); play.Frame(); CheckHud("use", glow: true);
        Assert.Equal(0, SendHint("missing")); play.Frame(); CheckHud("shield", glow: false);
        Assert.Equal(1, SendHint()); play.Frame(); CheckHud("use", glow: true);
        Assert.True(actor.Rpg.RemoveItem(actor.Rpg.Inventories[1].Items.Single(item => item.Name == "use_generic")));
        play.Frame(); CheckHud("shield", glow: false);

        int SendHint(string? name = null) => play.Server.Send(actor.Index,
            new ObjectMessage(GameMessages.UseHint, Sender: actor.Index, Data: name));

        void CheckHud(string secondary, bool glow)
        {
            var state = State(play.Client, actor.Index);
            Assert.Equal(actor.State.HudHand0, state.HudHand0); Assert.Equal(actor.State.HudHand1, state.HudHand1);
            Assert.Equal("weapon", HudData.SurfaceName(play.Client.Resources, HudData.Surface(state.HudHand0)));
            Assert.Equal(secondary, HudData.SurfaceName(play.Client.Resources, HudData.Surface(state.HudHand1)));
            Assert.Equal(0u, state.HudHand0 & HudData.Backdrop);
            Assert.Equal(glow, (state.HudHand1 & HudData.Backdrop) != 0);
            Assert.Equal(0u, state.ForOthers().HudHand1);
            var sink = new Overlay(); HudPresentation.Render(play.Client, sink);
            Assert.Equal(glow ? 1 : 0, sink.Surfaces.Count(name => name == "GUI_ICON_BACKDROP2"));
            Assert.Contains("weapon", sink.Surfaces); Assert.Contains(secondary, sink.Surfaces);
        }
    }

    [Fact]
    public void StandaloneWorldUsesGameModeTwoAndFleeTimerRequiresItAndRecentContact()
    {
        using var play = GamePlay.In([]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]);
        Assert.Equal(2, game.State.GameMode); game.State.GameMode = 0;
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.FleeZone)); Assert.Equal(0, actor.State.FleeTick);
        game.State.GameMode = 2;
        actor.State.Clock -= 3;
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.FleeZone)); Assert.True(actor.State.FleeTick > 0);
        var start = actor.State.FleeTick;
        for (var tick = 0; tick < 3; tick++) { play.Frame(); }
        Assert.Equal(start, actor.State.FleeTick);
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.FleeZone));
        Assert.Equal(actor.State.Clock, actor.State.FleeLast);
        for (var tick = 0; tick < 5; tick++) { play.Frame(); }
        Assert.Equal(start, actor.State.FleeTick);
        play.Frame();
        Assert.Equal(0, actor.State.FleeTick);
        Assert.Equal(0, actor.State.FleeLast);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ContinuousFleeZoneContactFailsAtSixSecondsAndLeavingRestartsTheTimer(bool dead)
    {
        using var play = GamePlay.In([]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]);
        game.State.GameMode = 2;
        if (dead) { actor.Core.Flags |= CharacterFlags.Dead; }
        void Contact() { play.Server.Send(actor.Index, new ObjectMessage(GameMessages.FleeZone)); play.Frame(); }
        for (var i = 0; i < 60; i++) { Contact(); }
        Assert.Null(game.LevelResult);
        for (var i = 0; i < 6; i++) { play.Frame(); }
        Assert.Equal(0, actor.State.FleeTick);
        for (var i = 0; i < 120; i++) { Contact(); }
        Assert.Null(game.LevelResult);
        Contact(); Assert.Equal(3, game.LevelResult);
        Assert.Equal(0, actor.State.FleeTick); Assert.Equal(0, actor.State.FleeLast);
        var resultTick = game.LevelResultTick; Contact(); Assert.Equal(resultTick, game.LevelResultTick);
        Assert.Equal(actor.State.Clock - 1, actor.State.FleeTick);
        Assert.Equal(actor.State.FleeTick, actor.State.FleeLast);
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(5)] [InlineData(9)] [InlineData(10)]
    public void BowHudShowsLoadedArrowsSeparatelyFromTotalAmmoAndReloadState(int loaded)
    {
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("stage56_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x20"), ("LINKEDITEMTYPES", "0x120")),
            TestWorld.Node("stage56_ammo", ("RPGCLASS", "burstammo"), ("ITEMTYPE", "0x120"), ("NUMITEMS", "20"),
                ("FLAGS", "renderquantity"), ("ICONSURFACE", "arrows"), ("AMMOSURFACE1", "loaded"), ("AMMOSURFACE2", "reloading"))]));
        using var play = GamePlay.In([]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var weapon = Assert.IsType<RpgWeapon>(factory.Create("stage56_bow"));
        var ammo = Assert.IsType<RpgAmmo>(factory.Create("stage56_ammo")); Assert.True(ammo.Load(loaded));
        Assert.True(actor.Rpg.GiveItem(weapon).Accepted); Assert.True(actor.Rpg.GiveItem(ammo).Accepted);
        actor.Rpg.Select(0, weapon.ItemType); actor.Rpg.Select(1, ammo.ItemType); actor.Rpg.Attribute("wait").Current = 0;
        for (var tick = 0; tick < 4; tick++) { play.Frame(); }
        var state = State(play.Client, actor.Index);
        Assert.Equal("arrows", HudData.SurfaceName(play.Client.Resources, HudData.Surface(state.HudHand1)));
        var sink = new Overlay(); HudPresentation.Render(play.Client, sink);
        Assert.DoesNotContain(sink.Drawn, text => text.Font == "Numbers" && text.Text == loaded.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(0, Assert.Single(sink.SurfaceDraws, draw => draw.Name == "loaded").Time);
        Assert.Equal(Math.Clamp(1 - loaded / 9f, 0, 0.9999f), Assert.Single(sink.SurfaceDraws, draw => draw.Name == "reloading").Time, 5);
        Assert.Equal("loaded", HudData.SurfaceName(play.Client.Resources, HudData.Surface(state.HudSurface)));
        Assert.Equal(20, HudData.Quantity(state.HudHand1));
        actor.State.HudReloadUntil = play.Server.Tick + 20; play.Frame();
        state = State(play.Client, actor.Index);
        Assert.Equal("loaded", HudData.SurfaceName(play.Client.Resources, HudData.Surface(state.HudSurface)));
        Assert.Equal("reloading", HudData.SurfaceName(play.Client.Resources, state.HudAmmoOverlay));
        Assert.Equal(loaded, HudData.Quantity(state.HudSurface));
        if (loaded < 5) { Assert.True(ammo.Load(loaded + 1)); loaded++; }
        Assert.True(ammo.Fire()); loaded--;
        play.Frame(); state = State(play.Client, actor.Index);
        Assert.Equal(loaded, HudData.Quantity(state.HudSurface));
        Assert.Equal(19, HudData.Quantity(state.HudHand1));
        sink = new Overlay(); HudPresentation.Render(play.Client, sink);
        Assert.DoesNotContain(sink.Drawn, text => text.Font == "Numbers" && text.Text == loaded.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(Math.Clamp(1 - loaded / 9f, 0, 0.9999f), Assert.Single(sink.SurfaceDraws, draw => draw.Name == "reloading").Time, 5);
    }

    [Fact]
    public void CrossbowHudCountsItsLinkedBoltsWithoutManuallySelectingThem()
    {
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("crossbow_counter", ("RPGCLASS", "summon"), ("ITEMTYPE", "0x21"),
                ("FLAGS", "needammo+autoreload"), ("LINKEDITEMTYPES", "0x110"), ("MAGAZINESIZE", "1")),
            TestWorld.Node("bolts_counter", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x110"), ("NUMITEMS", "20"),
                ("FLAGS", "renderquantity"), ("ICONSURFACE", "bolts")),
            TestWorld.Node("utility_counter", ("RPGCLASS", "item"), ("ITEMTYPE", "0x105"), ("ICONSURFACE", "utility"))]));
        using var play = GamePlay.In([]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        foreach (var name in new[] { "crossbow_counter", "utility_counter", "bolts_counter" })
        { Assert.True(actor.Rpg.GiveItem(Assert.IsAssignableFrom<RpgItem>(factory.Create(name))).Accepted); }
        Assert.True(actor.Rpg.Select(0, 0x21)); Assert.True(actor.Rpg.Select(1, 0x105));
        actor.Rpg.Attribute("wait").Current = 0;
        for (var tick = 0; tick < 4; tick++) play.Frame();
        var state = State(play.Client, actor.Index);
        Assert.Equal("bolts", HudData.SurfaceName(play.Client.Resources, HudData.Surface(state.HudHand1)));
        Assert.Equal(20, HudData.Quantity(state.HudHand1));
        var sink = new Overlay(); HudPresentation.Render(play.Client, sink);
        Assert.Single(sink.Drawn, text => text.Text == "20" && text.Font == "Numbers");
    }

    [Fact]
    public void ActiveFleeZonePollsThePlayerAndRestartsAfterOneFailure()
    {
        using var play = GamePlay.In([]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]); game.State.GameMode = 2;
        var zone = Assert.IsType<ZoneObject>(play.Server[play.Server.Create(TestWorld.Node("exit", ("CLASSNAME", "fleezone"),
            ("ACTIVE", "1"), ("ORIGIN", "0,0,30"), ("PHYSPRIM0", "BOX,60,60,60,0,0,0,0,trigger,0")))]);
        var lines = new List<string>(); play.Server.Log = lines.Add;
        play.Frame(); Assert.True(actor.State.FleeTick > 0);
        var firstStart = actor.State.FleeTick;
        for (var i = 0; i < 125 && game.LevelResult is null; i++) { play.Frame(); }
        Assert.Equal(3, game.LevelResult);
        Assert.Single(lines, line => line.Contains("0x128;3", StringComparison.Ordinal));
        play.Frame(); Assert.True(actor.State.FleeTick > 0);
        Assert.True(actor.State.FleeTick > firstStart);
        play.Server.Destroy(zone.Index);
        for (var i = 0; i < 8; i++) { play.Frame(); }
        Assert.Equal(0, actor.State.FleeTick); Assert.Equal(0, actor.State.FleeLast);
    }

    [Fact]
    public void ReplacingDiagnosticCutsceneReleasesPreviousClientAndRejectsOverflow()
    {
        using var play = GamePlay.In([], objects: [Camera("a", "30,0,50"), Camera("b", "60,0,50")]);
        var game = Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]);
        Assert.True(game.StartCutscene("a", 5, float.MaxValue)); play.Frame();
        Assert.True(game.StartCutscene("b", 5, 0, client: int.MaxValue)); play.Frame();
        Assert.Equal(0, play.Client.Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraTarget));
        Assert.Equal(0, Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]).State.CutsceneTarget);
        Assert.False(game.StartCutscene("a", float.MaxValue));
    }

    [Theory]
    [InlineData(true, DamageType.Crush, true)]
    [InlineData(false, DamageType.Crush, false)]
    [InlineData(true, DamageType.Suffocate, false)]
    public void DamageNumbersRequireHitPointAndExcludeSuffocation(bool hitPoint, DamageType type, bool expected)
    {
        using var play = GamePlay.In([], objects: [TestWorld.Node("victim", ("CLASSNAME", "Character"), ("TARGETNAME", "internal_name"), ("ORIGIN", "80,0,3"), ("PROTECTION_FACTOR_SKIN", "0, All=0"))]);
        var victim = Assert.IsType<CharacterObject>(Assert.Single(play.Server.FindAll("internal_name")));
        var owner = play.Client.PlayerObject;
        Assert.False(victim.IsDead);
        Assert.False(victim.IsWaitingForPlace);
        Assert.NotNull(play.Server.PlayerOfObject(owner));
        Assert.True(Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]).DamageIndication);
        var health = victim.State.Health;
        var before = play.Server.NetMessages.Count;
        play.Server.Send(victim.Index, new ObjectMessage(GameMessages.Damage, Sender: owner,
            Data: new DamageInfo(7, type) { Point = hitPoint ? new Vector3(80, 0, 50) : null }));
        Assert.True(victim.State.Health < health);
        Assert.Equal(expected, play.Server.NetMessages.Skip(before).Any(m => m.Index == victim.Index && m.Client == -1 && m.Data[0] == 0x56));
        var name = new StrongBox<string>();
        play.Server.Send(victim.Index, new ObjectMessage(309, Data: name));
        Assert.Equal("§LCHAR_Character", name.Value);
    }

    [Fact]
    public void OriginalLocalDamagePreferenceDoesNotSuppressSharedEventsButWorldKeyDoes()
    {
        var directory = Path.Combine(Path.GetTempPath(), "stage6-damage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "User.cfg"), "GAME_DAMAGEINDICATION=0\n");
            var files = new ResourceManager(directory, Files().Templates);
            Assert.False(files.Presentation.DamageIndication);
            files.AddWorld("Room.xw", TestBsp.Level(100, 200, []));
            using var harness = new Harness(0, files: files, world: "Room", level:
            [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0")),
                TestWorld.Node("start", ("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "0,0,3")),
                TestWorld.Node("victim", ("CLASSNAME", "Character"), ("TARGETNAME", "victim"), ("ORIGIN", "80,0,3"), ("PROTECTION_FACTOR_SKIN", "0, All=0"))]);
            harness.Connect("hero", PlayerOptions()); harness.Load(); harness.Frame(4);
            var victim = Assert.IsType<CharacterObject>(Assert.Single(harness.World.FindAll("victim")));
            var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
            Assert.True(game.DamageIndication);
            var owner = harness.Clients[0].World.PlayerObject;
            var before = harness.World.NetMessages.Count;
            harness.World.Send(victim.Index, new ObjectMessage(GameMessages.Damage, Sender: owner,
                Data: new DamageInfo(7, DamageType.Crush) { Point = new Vector3(80, 0, 50) }));
            Assert.Single(harness.World.NetMessages.Skip(before), message => message.Data[0] == 0x56);
            Assert.True(ServerWorld.EvalKey(game, new RegistryNode("GAME_DAMAGEINDICATION", "0")));
            var health = victim.State.Health;
            before = harness.World.NetMessages.Count;
            harness.World.Send(victim.Index, new ObjectMessage(GameMessages.Damage, Sender: owner,
                Data: new DamageInfo(7, DamageType.Crush) { Point = new Vector3(80, 0, 50) }));
            Assert.True(victim.State.Health < health);
            Assert.DoesNotContain(harness.World.NetMessages.Skip(before), message => message.Data[0] == 0x56);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NpcDamageIsVisibleToBothObserversDuringCutscene(bool udp)
    {
        var files = Files(); files.AddWorld("Room.xw", TestBsp.Level(100, 200, []));
        using var harness = new Harness(0, udp: udp, files: files, world: "Room", level:
        [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0")),
            TestWorld.Node("start", ("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "0,0,3")), Camera("cam", "0,0,50"),
            TestWorld.Node("victim", ("CLASSNAME", "Character"), ("TARGETNAME", "victim"), ("ORIGIN", "80,0,3"), ("PROTECTION_FACTOR_SKIN", "0, All=0")),
            TestWorld.Node("attacker", ("CLASSNAME", "Character"), ("TARGETNAME", "attacker"), ("ORIGIN", "-80,0,3"))]);
        harness.Connect("first", PlayerOptions()); harness.Connect("second", PlayerOptions()); harness.Load(); harness.Frame(4);
        var victim = Assert.Single(harness.World.FindAll("victim"));
        var attacker = Assert.Single(harness.World.FindAll("attacker"));
        Assert.Null(harness.World.PlayerOfObject(attacker.Index));
        Assert.True(Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]).StartCutscene("cam", 10, 0));
        harness.Frame(4);
        if (udp) { Assert.True(harness.WaitFor(() => harness.Clients.All(c => CutscenePresentation.Cinematic(c.World)))); }
        var damageTick = harness.World.Tick;
        harness.World.Send(victim.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index,
            Data: new DamageInfo(17, DamageType.Crush) { Point = new Vector3(80, 0, 50) }));
        var message = Assert.Single(harness.World.NetMessages, m => m.Index == victim.Index && m.Data[0] == 0x56);
        Assert.Equal(-1, message.Client); Assert.Equal(0, message.Data[^1]);
        bool Visible(ClientWorld world, bool enabled = true)
        { var sink = new Overlay(); HudPresentation.Render(world, sink, damageIndication: enabled); return sink.Texts.Contains("17"); }
        harness.Frame();
        if (udp) { Assert.True(harness.WaitFor(() => harness.Clients.All(c => Visible(c.World)))); }
        Assert.All(harness.Clients, client => Assert.True(Visible(client.World)));
        var preferences = new PlayerPreferences();
        preferences.SetOption(9, 0);
        Assert.False(Visible(harness.Clients[0].World, preferences.DamageIndication));
        Assert.True(Visible(harness.Clients[1].World));
        preferences.SetOption(9, 1);
        Assert.True(Visible(harness.Clients[0].World, preferences.DamageIndication));
        preferences.SetOption(9, 0);
        for (var tick = 0; tick < 60; tick++) { harness.Frame(); }
        Assert.True(harness.WaitFor(() => harness.Clients.All(c => c.World.ServerTick >= damageTick + 60)));
        Assert.False(Visible(harness.Clients[0].World, preferences.DamageIndication));
        preferences.SetOption(9, 1);
        Assert.All(harness.Clients, client => Assert.False(Visible(client.World, preferences.DamageIndication)));
    }

    [Fact]
    public void CampaignCutscenePhaseHidesAllHudSurfaces()
    {
        using var play = GamePlay.In([]);
        var before = new Overlay(); HudPresentation.Render(play.Client, before);
        Assert.Contains("GUI_HUDBAR03_01", before.Surfaces);
        play.Client.Registry.Set(0, "CAMPAIGNPHASE", 6);
        var during = new Overlay(); HudPresentation.Render(play.Client, during);
        Assert.Empty(during.Surfaces); Assert.Empty(during.Texts);
    }

    [Theory]
    [InlineData(false, 0x808080u)]
    [InlineData(true, 0xC06060u)]
    public void DamageNumberUsesOriginalFontColorLifetimeAndWorldScale(bool player, uint color)
    {
        using var play = GamePlay.In([], objects: [Camera("cam", "0,0,50")]);
        Assert.True(Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]).StartCutscene("cam", 10, 0)); play.Frame();
        HudPresentation.DamageEvent(play.Client, HudData.DamageEvent(play.Client.ServerTick, 17, new Vector3(100, 0, 50), player).AsSpan(1));
        var sink = new Overlay(); HudPresentation.Render(play.Client, sink);
        var drawn = Assert.Single(sink.Drawn, item => item.Text == "17");
        Assert.Equal("Clairvaux", drawn.Font); Assert.Equal(0xFF000000 | color, drawn.Color);
        Assert.True(play.Client.TryGetCamera(out var camera));
        Assert.Equal(12 * 320 / MathF.Tan(camera.FieldOfView * MathF.PI / 360) / 100, drawn.Size, 3);
        for (var tick = 0; tick < 20; tick++) { play.Frame(); }
        sink = new Overlay(); HudPresentation.Render(play.Client, sink);
        drawn = Assert.Single(sink.Drawn, item => item.Text == "17");
        Assert.InRange(drawn.Color >> 24, 169u, 170u); Assert.True(drawn.Position.Y < 240);
        for (var tick = 0; tick < 40; tick++) { play.Frame(); }
        sink = new Overlay(); HudPresentation.Render(play.Client, sink); Assert.DoesNotContain("17", sink.Texts);
    }

    [Fact]
    public void DamageNumberMatchesTheSceneProjectionAtTheScreenEdge()
    {
        using var play = GamePlay.In([], objects: [Camera("cam", "0,0,50")]);
        Assert.True(Assert.IsType<GameObject>(play.Server[ServerWorld.GameObjectIndex]).StartCutscene("cam", 10, 0)); play.Frame();
        Assert.True(play.Client.TryGetCamera(out var camera));
        var eye = new Vector3(camera.Matrix.M41, camera.Matrix.M42, camera.Matrix.M43);
        var forward = new Vector3(camera.Matrix.M11, camera.Matrix.M12, camera.Matrix.M13);
        var left = new Vector3(camera.Matrix.M21, camera.Matrix.M22, camera.Matrix.M23);
        var up = new Vector3(camera.Matrix.M31, camera.Matrix.M32, camera.Matrix.M33);
        var world = eye + forward * 100 + left * 40;
        HudPresentation.DamageEvent(play.Client, HudData.DamageEvent(play.Client.ServerTick, 17, world, false).AsSpan(1));
        var sink = new Overlay(); HudPresentation.Render(play.Client, sink);
        var drawn = Assert.Single(sink.Drawn, item => item.Text == "17");
        // ReviewV4 #249 #193: the shared projection, not a copy of its formula.
        var vertical = SceneProjection.VerticalFieldOfView(camera.FieldOfView, SceneProjection.HeightOverWidth);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(vertical, 4f / 3, 4, camera.FarPlane);
        var view = Matrix4x4.CreateLookAt(eye, eye + forward, up);
        var clip = Vector4.Transform(new Vector4(world, 1), view * projection);
        Assert.Equal((clip.X / clip.W + 1) * 320, drawn.Position.X, 3);
        Assert.Equal((1 - clip.Y / clip.W) * 240, drawn.Position.Y, 3);
    }

    [Fact]
    public void WorldSwitchDropsDamageNumbersAndKeepsCameraSettings()
    {
        List<RegistryNode> level = [TestWorld.Node("world", ("CLASSNAME", "WorldSpawn"), ("BSPMODELINDEX", "0")),
            TestWorld.Node("start", ("CLASSNAME", "Info_Player_Start"), ("ORIGIN", "0,0,3")), Camera("cam", "0,0,50")];
        var files = Files(); files.AddWorld("Room.xw", TestBsp.Level(100, 200, []));
        using var harness = new Harness(0, files: files, world: "Room", level: level);
        var client = harness.Connect("hero", PlayerOptions()); harness.Load(); harness.Frame(10);
        var settings = CharacterClient.CameraSettings(client.World); settings.Mode = 3;
        var game = Assert.IsType<GameObject>(harness.World[ServerWorld.GameObjectIndex]);
        Assert.True(game.StartCutscene("cam", 10, 0)); harness.Frame(3);
        HudPresentation.DamageEvent(client.World, HudData.DamageEvent(client.World.ServerTick, 737, new Vector3(80, 0, 50), false).AsSpan(1));
        var before = new Overlay(); HudPresentation.Render(client.World, before); Assert.Contains("737", before.Texts);
        var previousWorld = client.World.WorldNumber;
        harness.World.ChangeWorld("Room", level); harness.Frame(0); harness.Load(); harness.Frame(3);
        Assert.NotEqual(previousWorld, client.World.WorldNumber);
        Assert.True(game.StartCutscene("cam", 10, 0)); harness.Frame(3);
        var after = new Overlay(); HudPresentation.Render(client.World, after); Assert.DoesNotContain("737", after.Texts);
        Assert.Same(settings, CharacterClient.CameraSettings(client.World)); Assert.Equal(3, settings.Mode);
        HudPresentation.DamageEvent(client.World, HudData.DamageEvent(client.World.ServerTick, 738, new Vector3(80, 0, 50), false).AsSpan(1));
        after = new Overlay(); HudPresentation.Render(client.World, after); Assert.Contains("738", after.Texts);
    }

    [Fact]
    public void PresentationConfigurationReadsOnlySupportedFiniteValues()
    {
        var directory = Path.Combine(Path.GetTempPath(), "stage56-config-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "User.cfg"), "SUBTITLES_OFF=1\nGAME_DAMAGEINDICATION=0\nVID_BORDERX=0.2\nVID_BORDERY=NaN\nBINK_SOUNDTRACK=5\nBINK_SOUNDTRACK=-1\nBINK_SOUNDTRACK=1.5\nBINK_SOUNDTRACK=NaN\nOTHER=42");
            var settings = PresentationSettings.Load(directory);
            Assert.True(settings.SubtitlesOff); Assert.False(settings.DamageIndication);
            Assert.Equal(0.2f, settings.BorderX); Assert.Equal(0, settings.BorderY);
            Assert.Equal(5u, settings.BinkSoundtrack);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(100, false)]
    [InlineData(30, false)]
    [InlineData(29, false)]
    [InlineData(100, true)]
    [InlineData(30, true)]
    [InlineData(29, true)]
    public void HealthBarUsesOriginalHealthyFrameAndFlashesOnlyBelowThirtyPercent(int health, bool giveAll)
    {
        using var play = GamePlay.In([]);
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        actor.Rpg.Attribute("health").Current = health;
        actor.Rpg.Attribute("maxhealth").Current = 100;
        if (giveAll) { actor.State.Options |= CharacterOptions.GiveAll; }
        play.Frame(4);
        var sink = new Overlay();
        HudPresentation.Render(play.Client, sink);
        var bar = Assert.Single(sink.SurfaceDraws, draw => draw.Name == "GUI_HUDHEALTH3_01");
        Assert.Equal(health / 100f, bar.Fill);
        Assert.Equal(health < 30 ? (float)play.Client.Time : 0, bar.Time);
        Assert.Equal(giveAll ? 0xFF40FFFFu : 0xFFFFFFFFu, bar.Color);
    }

    [Theory]
    [InlineData(1f, 2f)]
    [InlineData(0.5f, 2f)]
    [InlineData(1.5f, 1f)]
    public void TheTargetsHealthFillsTheFramesSlotAtFullHealth(float health, float scale)
    {
        // The slot of GUI_HUDENEMYBAR01_01 is 116×6 at (35, 30); the bar is the 116×6 corner of the 128×32 texture.
        var (bar, fill) = HudPresentation.EnemyHealthBar(new Vector2(100, 200), scale, health);
        Assert.Equal(new Vector4(100 + 35 * scale, 200 + 30 * scale, 128 * scale, 32 * scale), bar);
        Assert.Equal(Math.Min(health, 1) * 116 * scale, bar.Z * fill, 3);
    }

    [Theory]
    [InlineData(1f, 0.5f)]
    [InlineData(0.9f, 0.5f)]
    [InlineData(0.5f, 1f)]
    [InlineData(0f, 1f)]
    public void TheManaBarCutsItsOpaque115PixelsNotTheWholeTexture(float mana, float scale)
    {
        // GUI_HUDMANA01 is 128×16 with the bar in its 115×9 corner; the original cuts 115 × mana (1015E040).
        var width = 128 * scale;
        Assert.Equal(mana * 115 * scale, width * HudPresentation.ManaFill(width, scale, mana), 3);
    }

    private static CharacterState State(ClientWorld world, int index) => MemoryMarshal.Read<CharacterState>(world[index]!.State);
    private static RegistryNode Camera(string name, string at) => TestWorld.Node(name, ("CLASSNAME", "engine_path"), ("TARGETNAME", name), ("ORIGIN", at));
    private static ResourceManager Files() => new(Path.Combine(Path.GetTempPath(), "stage56-no-install"), TemplateLibrary.FromNodes([TestWorld.Node("Player_Hero", ("CLASSNAME", "Character"), ("PHYS_WIDTH", "13"))]));
    private static ClientSessionOptions PlayerOptions() => new() { Variables = [new("MODEL", "Player_Hero"), new("NAME", "hero")], Build = "tests" };
    [Theory]
    [InlineData(1, "spent 50", false)]
    [InlineData(2, "activated", false)]
    [InlineData(3, "need 50", false)]
    [InlineData(1, "spent 50", true)]
    [InlineData(2, "activated", true)]
    [InlineData(3, "need 50", true)]
    public void HudMessageUsesIndependentCaptionWithDialogueRgbPlacementAndParameter(int number, string expected, bool cinematic)
    {
        var dialogue = RegistryText.Parse("""
            *dialogue {
                *1 { *TEXT "spent §p0" *PLACEMENT 1 *COLOR 0xa0d0ff }
                *2 { *TEXT "activated" *PLACEMENT 1 *COLOR 0xa0d0ff }
                *3 { *TEXT "need §p0" *PLACEMENT 1 *COLOR 0xa0d0ff }
            }
            """).Find("dialogue")!;
        using var play = GamePlay.With([], files => files.AddDialogue("checkpoint", Dialogue.Merge("checkpoint", ["checkpoint"], [dialogue])));
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var resource = play.Server.Resources.GetOrAdd("DLG:checkpoint");
        var npc = Assert.IsType<CharacterObject>(play.Server[play.Server.Create(actor.TemplateName, Matrix4x4.CreateTranslation(100, 0, 0))]);
        Assert.Null(play.Server.PlayerOfObject(npc.Index));
        Assert.Equal(0, play.Server.Send(npc.Index, new ObjectMessage(GameMessages.HudText, resource, number, Data: 50)));
        Assert.Equal(0, npc.State.PickupDialogue);
        Assert.Equal(1, play.Server.Send(actor.Index, new ObjectMessage(GameMessages.HudText, resource, number, Data: 50)));
        if (cinematic) { actor.Core.Flags |= CharacterFlags.CutsceneCamera; }
        play.Frame();
        var hud = new Overlay(); HudPresentation.Render(play.Client, hud);
        Assert.DoesNotContain(expected, hud.Texts);
        var sink = new Overlay(); SubtitlePresentation.Render(play.Client, sink, actor.Core.Position, cinematic);
        var drawn = Assert.Single(sink.Drawn, text => text.Text == expected);
        Assert.Equal(0xFFA0D0FFu, drawn.Color); Assert.Equal(new Vector2(320, 221), drawn.Position);
        for (var tick = 0; tick < 71; tick++) { play.Frame(); }
        sink = new Overlay(); SubtitlePresentation.Render(play.Client, sink, actor.Core.Position, cinematic);
        Assert.DoesNotContain(expected, sink.Texts);
    }

    [Fact]
    public void ExpiredPickupCaptionFallsBackToOwnSpeechWithoutItsNumericParameter()
    {
        var dialogue = RegistryText.Parse("*dialogue { *1 { *TEXT \"spent §p0\" *SUBTITLEDURATION 0.1 } *2 { *TEXT speech *SUBTITLEDURATION 10 } }").Find("dialogue")!;
        using var play = GamePlay.With([], files => files.AddDialogue("caption", Dialogue.Merge("caption", ["caption"], [dialogue])));
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        var resource = play.Server.Resources.GetOrAdd("DLG:caption");
        actor.State.Dialogue = (ushort)resource; actor.State.SubtitleLine = 2; actor.State.SubtitleTick = play.Server.Tick;
        play.Server.Send(actor.Index, new ObjectMessage(GameMessages.HudText, resource, 1, Data: 50)); play.Frame();
        var current = Assert.IsType<SelectedSubtitle>(SubtitlePresentation.Select(play.Client, actor.Core.Position));
        Assert.Equal("spent §p0", current.Item.Text); Assert.Equal(50, current.Parameter);
        for (var tick = 0; tick < 4; tick++) { play.Frame(); }
        current = Assert.IsType<SelectedSubtitle>(SubtitlePresentation.Select(play.Client, actor.Core.Position));
        Assert.Equal("speech", current.Item.Text); Assert.Null(current.Parameter);
    }

    private sealed class Overlay : IOverlaySink
    {
        public float HudScale { get; init; } = 1;
        public List<string> Surfaces { get; } = [];
        public List<(string Name, uint Color, float Time, float Fill)> SurfaceDraws { get; } = [];
        public List<string> Texts { get; } = [];
        public List<(string Name, Vector4 Rectangle, float Time)> Models { get; } = [];
        public List<(string Font, string Text, Vector2 Position, float Size, uint Color)> Drawn { get; } = [];
        public void Rectangle(Vector4 rectangle, uint color) { }
        public void Surface(string name, Vector4 rectangle, uint color, float time, float fill = 1)
        { Surfaces.Add(name); SurfaceDraws.Add((name, color, time, fill)); }
        public void Model(string name, Vector4 rectangle, float time) => Models.Add((name, rectangle, time));
        public void Text(string font, string text, Vector2 position, float size, uint color, float width = 600, bool centered = true, bool outline = true)
        { Texts.Add(text); Drawn.Add((font, text, position, size, color)); }
    }
}
