using System.IO;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Worlds;
using Reclave.Formats.Tests;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Xunit;

namespace Reclave.Engine.Tests;

[Collection(UdpCollection.Name)]
public sealed class AiScriptTests
{
    [Fact]
    public void CrouchTogglePersistsWithoutBlockingRoutineAndResetsOnSpawn()
    {
        var world = Room(); var npc = Npc(world); world.Simulate();
        Send(npc, 22);
        Assert.False(npc.Brain.ScriptBusy);
        for (var tick = 0; tick < 120; tick++)
        { world.Simulate(); Assert.NotEqual(ControlButtons.None, npc.State.Buttons & ControlButtons.Crouch); }
        Send(npc, 22); world.Simulate();
        Assert.Equal(ControlButtons.None, npc.State.Buttons & ControlButtons.Crouch);
        Send(npc, 22); world.Simulate(); npc.Brain.Spawn(); world.Simulate();
        Assert.Equal(ControlButtons.None, npc.State.Buttons & ControlButtons.Crouch);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ScriptReleaseKeepsCrouchLatchUntilTheSecondToggle(bool toggleBack)
    {
        var world = Room(); var npc = Npc(world); world.Simulate();
        Send(npc, 2); Send(npc, 22); world.Simulate();
        Assert.True(npc.Brain.ScriptBusy);
        Assert.NotEqual(ControlButtons.None, npc.State.Buttons & ControlButtons.Crouch);
        Send(npc, 0);
        if (toggleBack) { Send(npc, 22); }
        for (var tick = 0; tick < 3; tick++)
        {
            world.Simulate(); Assert.False(npc.Brain.ScriptBusy);
            Assert.Equal(toggleBack ? ControlButtons.None : ControlButtons.Crouch, npc.State.Buttons & ControlButtons.Crouch);
        }
    }

    [Theory]
    [InlineData(26)] [InlineData(27)]
    public void EmptyTimedItemOrderStillPressesForOneTick(int code)
    {
        var world = Room(); var npc = Npc(world); world.Simulate();
        AiWorld.Of(world).ScriptOnly = true; Send(npc, code);
        var button = code == 26 ? ControlButtons.Attack : ControlButtons.Attack2;
        world.Simulate(); Assert.NotEqual(ControlButtons.None, npc.State.Buttons & button);
        world.Simulate(); Assert.Equal(ControlButtons.None, npc.State.Buttons & button);
    }

    private static readonly int[] StartupMessages = [1, 2], InjuredMessages = [1, 2, 3], DeathMessages = [1];
    private static readonly string[] PrefabEventData = ["spawn", "injured", "die"];
    private sealed class Receiver : ServerObject
    {
        public List<ObjectMessage> Messages { get; } = [];
        protected override int OnMessage(in ObjectMessage message)
        { if (message.Code == ObjectMessages.Impulse) { Messages.Add(message); return 1; } return base.OnMessage(message); }
    }
    [Theory]
    [InlineData("FIRST_")]
    [InlineData("OUTER_INNER_")]
    public void PrefabAiEventsKeepTheirReadScopeAfterOtherPrefabsSpawn(string prefix)
    {
        var files = TestWorld.Files();
        files.AddWorld("Physics.xw", TestBsp.Level(1000, 300, []));
        files.AddWorld(@"Prefab\Events.xw", TestBsp.RoomWorld(
            [("CLASSNAME", "WORLDSPAWN")],
            [("CLASSNAME", "AiReceiver"), ("TARGETNAME", "rec")],
            [("CLASSNAME", "Character"), ("TARGETNAME", "npc"), ("ORIGIN", "0,0,80"),
             ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Hold"),
             ("AI_EVENT_ON_SPAWN0", "0x110;rec;1;spawn"),
             ("AI_EVENT_ON_INJURED0", "0x110;rec;2;injured"),
             ("AI_EVENT_ON_DIE0", "0x110;rec;3;die")]));
        var classes = TestWorld.ServerClasses(); classes.Register("AiReceiver", static () => new Receiver());
        var world = new ServerWorld(classes, files, new ServerOptions { PauseUntilLoaded = false });
        world.ChangeWorld("Physics", []);
        var global = Assert.IsType<Receiver>(world[world.Create(TestWorld.Node("global", ("CLASSNAME", "AiReceiver"), ("TARGETNAME", "rec")))]);
        world.SpawnWorld(@"Prefab\Events", Matrix4x4.Identity, prefix);
        world.SpawnWorld(@"Prefab\Events", Matrix4x4.CreateTranslation(300, 0, 0), "SECOND_");
        Assert.Empty(world.NamePrefix);
        var first = Assert.IsType<Receiver>(world.FindAll(prefix + "rec").Single());
        var second = Assert.IsType<Receiver>(world.FindAll("SECOND_rec").Single());
        var npc = Assert.IsType<CharacterObject>(world.FindAll(prefix + "npc").Single());
        var attacker = Player(world, -200, "PLAYER");
        world.Simulate();
        Assert.Equal(1, Assert.Single(first.Messages).Param0);
        Assert.Equal(1, Assert.Single(second.Messages).Param0);
        world.Send(npc.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: new DamageInfo(1, DamageType.None)));
        world.Send(npc.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: new DamageInfo(10000, DamageType.None)));
        Assert.True(npc.IsDead);
        Assert.Equal(InjuredMessages, first.Messages.Select(m => m.Param0));
        Assert.Single(second.Messages); Assert.Empty(global.Messages);
        Assert.All(first.Messages.Skip(1), m => { Assert.Equal(attacker.Index, m.Sender); Assert.Equal(npc.Index, m.Param1); });
        Assert.Equal(PrefabEventData, first.Messages.Select(m => m.Data));
    }
    [Fact]
    public void SpawnPushFollowsEventOrderRunsOnceAndRepeatsOnRespawn()
    {
        var world = Room(); var npc = Npc(world); AiWorld.Of(world).ScriptOnly = true;
        npc.Ai.Evaluate("AI_EVENT_ON_SPAWN0", "0x111;$this;14;0");
        npc.Ai.Evaluate("AI_ONSPAWN_PUSH", "8");
        var before = world.WorldMatrix(npc.Index).Translation;
        Assert.True(npc.Brain.Refresh(passive: false));
        Assert.InRange(Vector3.Distance(new Vector3(8, 0, 0), npc.Core.Velocity), 0, 1e-4f);
        world.Simulate();
        Assert.True(world.WorldMatrix(npc.Index).Translation.X > before.X);
        world.Physics.SetVelocity(npc.Index, Vector3.Zero); world.Simulate();
        Assert.Equal(Vector3.Zero, npc.Core.Velocity);
        npc.Brain.Spawn(); Assert.True(npc.Brain.Refresh(passive: false));
        Assert.InRange(Vector3.Distance(new Vector3(8, 0, 0), npc.Core.Velocity), 0, 1e-4f);
    }
    [Fact]
    public void SpawnPushFollowsThePitchedXAxisOfThePlacement()
    {
        // Outland_Wastes Lavaboy1/2: ANGLES pitch ~45 degrees up - the push is a jump out of the lava (GC:100AD750).
        var world = Room(); var npc = Npc(world, keys: [("ANGLES", "0,42.5,30"), ("AI_ONSPAWN_PUSH", "8")]);
        AiWorld.Of(world).ScriptOnly = true;
        var matrix = world.WorldMatrix(npc.Index); var axis = Vector3.Normalize(new Vector3(matrix.M11, matrix.M12, matrix.M13));
        Assert.True(axis.Z > 0.6f);
        Assert.True(npc.Brain.Refresh(passive: false));
        Assert.InRange(Vector3.Distance(axis * 8, npc.Core.Velocity), 0, 1e-3f);
    }
    [Fact]
    public void ASpawnPushBeforeAnExplicitEventKeepsRegistryOrder()
    {
        var world = Room(); var npc = Npc(world); AiWorld.Of(world).ScriptOnly = true;
        npc.Ai.Evaluate("AI_ONSPAWN_PUSH", "8");
        npc.Ai.Evaluate("AI_EVENT_ON_SPAWN0", "0x111;$this;14;0");
        Assert.True(npc.Brain.Refresh(passive: false));
        Assert.Equal(Vector3.Zero, npc.Core.Velocity);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void SharedNamePausedPairReleasesOnInjuryOrTrigger(bool injured)
    {
        var world = Room();
        var first = Npc(world, 0, 0, "START_NC", ("AI_ONSTART_PAUSE", "1"),
            ("AI_EVENT_ON_INJURED", "0x111;start_nc;0;"));
        var second = Npc(world, 100, 0, "START_NC", ("AI_ONSTART_PAUSE", "1"),
            ("AI_EVENT_ON_INJURED0", "0x111;start_nc;0;"));
        var player = Player(world, 50, "PLAYER"); world.Simulate();
        foreach (var npc in new[] { first, second }) { npc.Brain.Knowledge.Entry(player).Set(AiFact.Spotted, true); }
        world.Simulate(); Assert.True(first.Brain.ScriptBusy); Assert.True(second.Brain.ScriptBusy);
        if (injured)
        { world.Send(first.Index, new ObjectMessage(GameMessages.Damage, Sender: player.Index, Data: new DamageInfo(1, DamageType.None))); }
        else
        { world.Send("START_NC", new ObjectMessage(GameMessages.AiImpulse, 0, Sender: player.Index)); }
        Assert.False(first.Brain.ScriptBusy); Assert.False(second.Brain.ScriptBusy);
    }

    [Fact]
    public void LethalDamageDispatchesAllDeathRecordsExactlyOnceEvenAfterRemoval()
    {
        var world = Room(); var npc = Npc(world);
        var receiver = Assert.IsType<Receiver>(world[world.Create(TestWorld.Node("REC", ("CLASSNAME", "AiReceiver"), ("TARGETNAME", "REC")))]);
        npc.Ai.Evaluate("AI_EVENT_ON_DIE0", "0x110;REC;1"); npc.Ai.Evaluate("AI_EVENT_ON_DIE1", "0x110;REC;2");
        var attacker = Player(world, 100, "PLAYER"); world.Simulate();
        world.Send(npc.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: new DamageInfo(10000, DamageType.None)));
        Assert.True(npc.IsDead);
        Assert.Equal(StartupMessages, receiver.Messages.Select(m => m.Param0));
        world.Destroy(npc.Index); world.Simulate();
        Assert.Equal(StartupMessages, receiver.Messages.Select(m => m.Param0));
    }

    [Fact]
    public void DestroyingALivingCharacterDoesNotDispatchDeathRecords()
    {
        var world = Room(); var npc = Npc(world);
        var receiver = Assert.IsType<Receiver>(world[world.Create(TestWorld.Node("REC", ("CLASSNAME", "AiReceiver"), ("TARGETNAME", "REC")))]);
        npc.Ai.Evaluate("AI_EVENT_ON_DIE0", "0x110;REC;1");
        world.Simulate(); world.Destroy(npc.Index);
        Assert.Empty(receiver.Messages);
    }

    [Fact]
    public void DestroyingAnOriginalCharacterBeforeItsReplacementWaitSpawnsDoesNotKillTheReplacement()
    {
        var world = Room();
        var original = Npc(world, name: "ORIGINAL");
        var replacement = Npc(world, 0, 0, "REPLACEMENT", ("FLAGS", "WaitSpawn"));
        original.Ai.Evaluate("AI_EVENT_ON_DIE1", "0x30;REPLACEMENT;0");
        world.Create(TestWorld.Node("path", ("CLASSNAME", "engine_path"), ("TARGETNAME", "PATH"), ("FLAGS", "Autostart"),
            ("TIMEDMESSAGE0", "0;0x30;ORIGINAL;0"), ("TIMEDMESSAGE1", "0.1;0x100B;REPLACEMENT;0")));
        world.Simulate(); world.Simulate(); world.Simulate();
        Assert.Null(world.FindRandom("ORIGINAL"));
        Assert.Same(replacement, world.FindRandom("REPLACEMENT"));
        Assert.False(replacement.IsWaitingToSpawn);

        var positiveControl = Room();
        var doomed = Npc(positiveControl, name: "DOOMED");
        var doomedReplacement = Npc(positiveControl, 0, 0, "DOOMED_REPL", ("FLAGS", "WaitSpawn"));
        doomed.Ai.Evaluate("AI_EVENT_ON_DIE1", "0x30;DOOMED_REPL;0");
        var player = Player(positiveControl, 100, "PLAYER"); positiveControl.Simulate();
        positiveControl.Send(doomed.Index, new ObjectMessage(GameMessages.Damage, Sender: player.Index,
            Data: new DamageInfo(10000, DamageType.None)));
        Assert.True(doomed.IsDead); Assert.True(doomedReplacement.IsDestroyed);
    }
    [Fact]
    public void EscapeSelectsItsNamedPointBeforeAccessingTheInitialMinusOneIndex()
    {
        var world = Room(); var npc = Npc(world);
        world.Create(TestWorld.Node("EXIT", ("CLASSNAME", "AiReceiver"), ("TARGETNAME", "EXIT"), ("ORIGIN", "200,0,80")));
        world.Simulate(); Send(npc, 70, "EXIT"); world.Simulate();
        Assert.Equal(AiBehaviourKind.Escape, npc.Brain.Behaviour); Assert.True(npc.State.Move.LengthSquared() > 0);
    }
    [Fact]
    public void PassiveAmbushRemainsStationaryWhenItsEnemyAttacks()
    {
        var world = Room(); var npc = Npc(world); var enemy = Npc(world, 100, 1, "ENEMY"); world.Simulate();
        Send(npc, 71, "$activator", enemy.Index, enemy.Index);
        Assert.Equal(AiBehaviourKind.Ambush, npc.Brain.Behaviour);
        for (var t = 0; t < 12; t++)
        {
            npc.Brain.Knowledge.Entry(enemy).Set(AiFact.Spotted | AiFact.Detected | AiFact.Attacking, true);
            world.Simulate(); Assert.Equal(Vector3.Zero, npc.State.Move); Assert.Equal(ControlButtons.None, npc.State.Buttons & ControlButtons.Attack);
        }
    }
    [Fact]
    public void CaptureAndBattleIntensityReachTheClientAndPredictionResumesOnRelease()
    {
        using var game = GamePlay.With([], static _ => { }); game.Frame();
        var world = game.Server; var player = Assert.IsType<CharacterObject>(world[game.Client.PlayerObject]);
        var enemy = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("enemy", ("CLASSNAME", "Character"),
            ("ORIGIN", "50,0,80"), ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1"), ("AI_PERSONALITY", "Passive"), ("TEAM", "1")))]);
        enemy.Brain.Knowledge.Entry(player).Set(AiFact.Spotted, true);
        player.Brain.Knowledge.Entry(enemy).Set(AiFact.Detected, true);
        world.Send(player.Index, new ObjectMessage(GameMessages.AiControl, 1)); Send(player, 2);
        game.Input.Press(ControlButtons.Attack | ControlButtons.Jump); game.Frame();
        var copy = game.Client[player.Index]!;
        Assert.True((copy.Core.Flags & CharacterFlags.AiControlled) != 0); Assert.False(game.Client.Prediction.HasHead);
        Assert.Equal(255, System.Runtime.InteropServices.MemoryMarshal.Read<CharacterState>(copy.State).BattleIntensity);
        Assert.Equal(ControlButtons.None, player.State.Buttons & (ControlButtons.Attack | ControlButtons.Jump));
        enemy.Die(player.Index, DamageType.None); game.Frame();
        Assert.Equal(0, System.Runtime.InteropServices.MemoryMarshal.Read<CharacterState>(copy.State).BattleIntensity);
        world.Send(player.Index, new ObjectMessage(GameMessages.AiControl, 0)); game.Frame();
        Assert.False((copy.Core.Flags & CharacterFlags.AiControlled) != 0); Assert.True(game.Client.Prediction.HasHead);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void TwoClientsReceiveCapturedPlayerFollowingAndRelease(bool udp)
    {
        using var game = new Harness(2, level: [], udp: udp); game.Load();
        var world = game.World; var slots = world.Players.Where(p => p is { Client: >= 0 }).Cast<Reclave.Engine.Server.Player>().ToArray();
        var players = slots.Select((p, i) =>
        {
            var body = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("player" + i, ("CLASSNAME", "Character"),
                ("ORIGIN", $"{200 * i},0,80"), ("PHYS_NOGRAVITY", "1"), ("PHYS_GHOST", "1"), ("AI_ACTIVATED", "1")), parameters: [p.Slot])]);
            world.SetPlayerObject(p.Slot, body.Index); p.SetFlagsOf(body.Index, GameObject.OwnFlags); return body;
        }).ToArray();
        game.Frame(); var player = players[0]; var before = world.WorldMatrix(player.Index).Translation;
        var carrier = world.Create(TestWorld.Node("carrier", ("CLASSNAME", "Static")), Matrix4x4.CreateTranslation(before));
        world.Physics.SetVelocity(carrier, new Vector3(2, 0, 0));
        world.Send(player.Index, new ObjectMessage(GameMessages.AiControl, 1)); Send(player, 8, sender: carrier);
        var tick = player.Brain.Tick;
        for (var i = 0; i < 5; i++)
        {
            var input = ControlRecord.Move(-256, 0, 0); input.Time = ControlQueue.FrameMs;
            slots[0].Receive(input); slots[0].Receive(input); game.Frame();
            Assert.Equal(tick + i + 1, player.Brain.Tick);
        }
        Assert.Equal(before + new Vector3(10, 0, 0), world.WorldMatrix(player.Index).Translation);
        Assert.True(game.WaitFor(() => game.Clients.All(c => c.World[player.Index] is { } copy
            && (copy.Core.Flags & CharacterFlags.AiControlled) != 0 && copy.Core.Position == player.Core.Position)));
        world.Send(player.Index, new ObjectMessage(GameMessages.AiControl, 0));
        var release = ControlRecord.Move(-256, 0, 0); release.Time = ControlQueue.FrameMs; slots[0].Receive(release); slots[0].Receive(release); game.Frame();
        Assert.Equal(ObjectReference.None, player.Brain.ScriptFollow); Assert.True(player.State.Move.X < 0);
        Assert.True(game.WaitFor(() => game.Clients.All(c => c.World[player.Index] is { } copy && (copy.Core.Flags & CharacterFlags.AiControlled) == 0)));
    }
    private static ServerWorld Room()
    {
        var files = TestWorld.Files(); files.AddWorld("Physics.xw", TestBsp.Level(1000, 300, []));
        var classes = TestWorld.ServerClasses(); classes.Register("AiReceiver", static () => new Receiver());
        var world = new ServerWorld(classes, files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]); return world;
    }
    private static CharacterObject Npc(ServerWorld world, int x = 0, int team = 0, string name = "NPC", params (string Key, string Value)[] keys)
    {
        var values = new (string Key, string Value)[] { ("CLASSNAME", "Character"), ("TARGETNAME", name), ("ORIGIN", $"{x},0,80"), ("PHYS_NOGRAVITY", "1"),
            ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Hold"), ("AI_PERSONALITY", "Passive"), ("TEAM", team.ToString(System.Globalization.CultureInfo.InvariantCulture)) };
        return Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node(name, values.Concat(keys).ToArray()))]);
    }
    private static CharacterObject Player(ServerWorld world, int x, string name)
    {
        var slot = world.AddPlayer(world.Players.Count).Slot;
        var character = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node(name, ("CLASSNAME", "Character"), ("TARGETNAME", name),
            ("ORIGIN", $"{x},0,80"), ("PHYS_NOGRAVITY", "1"), ("TEAM", "1")), parameters: [slot])]);
        world.SetPlayerObject(slot, character.Index); return character;
    }
    private static void Send(CharacterObject npc, int code, string? text = null, int sender = -1, int activator = -1)
        => Assert.Equal(1, npc.World.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, code, activator, sender, Data: text)));
    [Fact]
    public void StartupPauseOverridesRoutineAndClearDoesNotReleaseCapturedPlayer()
    {
        var world = Room(); var player = Player(world, 0, "PLAYER"); player.Ai.Evaluate("AI_IMPULSE0", "2");
        Assert.Equal(1, world.Send(player.Index, new ObjectMessage(GameMessages.AiControl, 1))); world.Simulate();
        Assert.True(player.Brain.ScriptBusy); Assert.Equal(Vector3.Zero, player.State.Move);
        Send(player, 0); Assert.False(player.Brain.ScriptBusy); Assert.True((player.Core.Flags & CharacterFlags.AiControlled) != 0);
        world.Send(player.Index, new ObjectMessage(GameMessages.AiControl, 0)); Assert.False((player.Core.Flags & CharacterFlags.AiControlled) != 0);
    }
    [Fact]
    public void ScriptOnlyStillRunsOrdersAndDoesNotRunRoutineAfterClear()
    {
        var world = Room(); var npc = Npc(world); AiWorld.Of(world).ScriptOnly = true;
        Send(npc, 20, "1,0,0"); world.Simulate(); Assert.True(npc.State.Move.X > 0); Assert.True(npc.Brain.ScriptBusy);
        Send(npc, 0); world.Simulate(); Assert.Equal(Vector3.Zero, npc.State.Move); Assert.False(npc.Brain.ScriptBusy);
        world.ChangeWorld("next", objects: []);
        Assert.False(AiWorld.Of(world).ScriptOnly);
    }
    [Fact]
    public void APartialClientFrameCannotStarveTheCapturedPlayersAi()
    {
        var world = Room(); var player = Player(world, 0, "PLAYER"); world.Simulate();
        world.Send(player.Index, new ObjectMessage(GameMessages.AiControl, 1)); Send(player, 20, "1,0,0");
        var input = ControlRecord.Buttons(ControlButtons.None); input.Time = 1; world.PlayerOfObject(player.Index)!.Receive(input);
        var tick = player.Brain.Tick; var before = world.WorldMatrix(player.Index).Translation;
        for (var i = 0; i < 5; i++) { world.Simulate(); Assert.Equal(tick + i + 1, player.Brain.Tick); }
        Assert.True(world.WorldMatrix(player.Index).Translation.X > before.X);
    }
    [Fact]
    public void CapturedPlayerIgnoresSeveralClientFramesAndMovesOnlyOncePerTick()
    {
        var world = Room(); var player = Player(world, 0, "PLAYER"); world.Simulate();
        world.Send(player.Index, new ObjectMessage(GameMessages.AiControl, 1)); Send(player, 20, "1,0,0");
        var before = world.WorldMatrix(player.Index).Translation; var tick = player.Brain.Tick;
        var slot = world.PlayerOfObject(player.Index)!;
        for (var i = 0; i < 6; i++) { var input = ControlRecord.Move(-256, 0, 0); input.Time = ControlQueue.FrameMs; slot.Receive(input); }
        world.Simulate(); var step = world.WorldMatrix(player.Index).Translation - before;
        Assert.Equal(tick + 1, player.Brain.Tick); Assert.InRange(step.X, .01f, player.State.SpeedForward * 1.01f);
        Assert.True(player.State.Move.X > 0);
        Send(player, 0); Assert.True((player.Core.Flags & CharacterFlags.AiControlled) != 0);
        world.Send(player.Index, new ObjectMessage(GameMessages.AiControl, 0));
        var input2 = ControlRecord.Move(-256, 0, 0); input2.Time = ControlQueue.FrameMs; slot.Receive(input2); slot.Receive(input2);
        world.Simulate(); Assert.True(player.State.Move.X < 0);
    }
    [Fact]
    public void ScalarAllPlayersChoosesNearestAtAssignmentAndDoesNotRetarget()
    {
        var world = Room(); var npc = Npc(world); var near = Player(world, 200, "NEAR"); var far = Player(world, 500, "FAR"); world.Simulate();
        Send(npc, 17, "$allplayers"); var selected = world.Reference(near.Index); Assert.Equal(selected, npc.Brain.ScriptFollow);
        world.Physics.PlaceAt(far.Index, new Vector3(100, 0, 80)); world.Simulate(); Assert.Equal(selected, npc.Brain.ScriptFollow);
        world.Destroy(near.Index); var replacement = Npc(world, 200, 1, "NEW"); world.Simulate();
        Assert.Equal(selected.Index, replacement.Index); Assert.NotEqual(selected.Generation, replacement.Generation);
        Assert.Equal(ObjectReference.None, npc.Brain.ScriptFollow);
    }
    [Fact]
    public void BulkAllPlayersRelationsIncludeEveryLiveBoundPlayerAndPersistAcrossCacheInvalidation()
    {
        var world = Room(); var npc = Npc(world); var one = Player(world, 200, "ONE"); var two = Player(world, 400, "TWO");
        var unbound = Npc(world, 600, 1, "UNBOUND"); world.Simulate(); Send(npc, 12, "$allplayers");
        npc.Brain.Knowledge.RelationsChanged(); for (var i = 0; i < 101; i++) { world.Simulate(); }
        Assert.True(npc.Brain.Knowledge.Friend(one)); Assert.True(npc.Brain.Knowledge.Friend(two)); Assert.False(npc.Brain.Knowledge.Friend(unbound));
        Send(npc, 11, "$allplayers"); Assert.True(npc.Brain.Knowledge.Enemy(one)); Assert.True(npc.Brain.Knowledge.Enemy(two));
    }
    [Theory]
    [InlineData("$this")] [InlineData("$activator")] [InlineData("$player")] [InlineData("$allplayers")]
    public void BehaviourImpulsesDoNotExpandSpecialNames(string name)
    {
        var world = Room(); var npc = Npc(world); var target = Player(world, 200, "TARGET"); world.Simulate();
        Send(npc, 72, name, target.Index, target.Index); world.Simulate(); Assert.Equal(ObjectReference.None, npc.Brain.Target);
    }

    [Fact]
    public void BehaviourImpulseResolvesLiteralName()
    {
        var world = Room(); var npc = Npc(world); var target = Player(world, 200, "TARGET"); world.Simulate();
        Send(npc, 72, "TARGET", target.Index, target.Index); world.Simulate(); Assert.Equal(world.Reference(target.Index), npc.Brain.Target);
    }

    [Fact]
    public void BehaviourImpulseWithoutTargetDoesNotSelectTheActivator()
    {
        var world = Room(); var npc = Npc(world);
        var slot = world.AddPlayer(world.Players.Count).Slot;
        var ally = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("ALLY", ("CLASSNAME", "Character"), ("TARGETNAME", "ALLY"),
            ("ORIGIN", "200,0,80"), ("PHYS_NOGRAVITY", "1"), ("TEAM", "0")), parameters: [slot])]);
        world.SetPlayerObject(slot, ally.Index); world.Simulate();
        Send(npc, 72, null, ally.Index, ally.Index); world.Simulate(); Assert.Equal(ObjectReference.None, npc.Brain.Target);
    }

    [Fact]
    public void BehaviourImpulseUsesAiTargetKeyWhenNoArgument()
    {
        var world = Room(); var npc = Npc(world, 0, 0, "NPC", ("AI_TARGET", "ENEMY")); var enemy = Npc(world, 200, 1, "ENEMY"); world.Simulate();
        Send(npc, 72, null, enemy.Index, enemy.Index); world.Simulate(); Assert.Equal(world.Reference(enemy.Index), npc.Brain.Target);
    }
    [Fact]
    public void EventsDispatchOrderedRecordsWithActivatorAndOneDispatchPerTick()
    {
        var world = Room(); var npc = Npc(world); var attacker = Npc(world, 200, 1, "ATTACKER");
        Send(npc, 55, "300");
        var receiver = Assert.IsType<Receiver>(world[world.Create(TestWorld.Node("RECEIVER", ("CLASSNAME", "AiReceiver"), ("TARGETNAME", "REC")))]);
        npc.Ai.Evaluate("AI_EVENT_ON_SPAWN", "0x110;REC;1"); npc.Ai.Evaluate("AI_EVENT_ON_SPAWN", "0x110;REC;2");
        npc.Ai.Evaluate("AI_EVENT_ON_INJURED0", "0x110;REC;3"); npc.Ai.Evaluate("AI_EVENT_ON_INJURED1", "0x111;$activator;41;73");
        world.Simulate(); Assert.Equal(StartupMessages, receiver.Messages.Select(m => m.Param0));
        Hit(); Hit(); Assert.Equal(InjuredMessages, receiver.Messages.Select(m => m.Param0)); Assert.Equal(73, attacker.Ai.Rank);
        Assert.Equal(attacker.Index, receiver.Messages.Last().Sender); Assert.Equal(npc.Index, receiver.Messages.Last().Param1);
        world.Simulate(); Hit(); Assert.Equal(4, receiver.Messages.Count);
        npc.Brain.Spawn(); world.Simulate(); Assert.Equal(StartupMessages, receiver.Messages.TakeLast(2).Select(m => m.Param0));
        void Hit() => world.Send(npc.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: new DamageInfo(1, DamageType.None)));
    }
    [Theory]
    [InlineData(0, false)] [InlineData(1, false)]
    [InlineData(0, true)] [InlineData(1, true)]
    public void AlliedPlayerHitsLeaveNpcScriptHealthAndMotionUntouched(int playerIndex, bool radial)
    {
        var world = Room(); var first = Player(world, 200, "FIRST"); var second = Player(world, 300, "SECOND");
        var attacker = playerIndex == 0 ? first : second;
        var npc = Npc(world, team: 1, keys: [("AI_ONSTART_PAUSE", "1"),
            ("AI_EVENT_ON_UNDER_ATTACK", "0x110;REC;1"),
            ("AI_EVENT_ON_SPOTTED_BY_ENEMY", "0x110;REC;2"),
            ("AI_EVENT_ON_INJURED", "0x111;$this;0;")]);
        var receiver = Assert.IsType<Receiver>(world[world.Create(TestWorld.Node("REC", ("CLASSNAME", "AiReceiver"), ("TARGETNAME", "REC")))]);
        world.Simulate(); Assert.True(npc.Brain.ScriptBusy);
        var health = npc.State.Health; var velocity = npc.Core.Velocity;
        var impactTick = npc.State.ServerImpactTick; var animation = npc.Core.Anim2;
        using var before = new MemoryStream(); using (var writer = new BinaryWriter(before, System.Text.Encoding.UTF8, true)) { npc.Brain.WriteDiagnostics(writer); }
        var center = world.WorldMatrix(npc.Index).Translation;
        var hit = radial
            ? new ObjectMessage(GameMessages.RadiusDamage, Sender: attacker.Index, Data: new RadiusDamageInfo(center, 20, DamageType.Crush, 100, 40))
            : new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: new DamageInfo(20, DamageType.Crush, 80, 10) { Force = new Vector3(10, 0, 0), Point = center });
        Assert.Equal(0, world.Send(npc.Index, hit));
        Assert.Empty(receiver.Messages); Assert.True(npc.Brain.ScriptBusy);
        Assert.Equal(health, npc.State.Health); Assert.Equal(velocity, npc.Core.Velocity);
        Assert.Equal(impactTick, npc.State.ServerImpactTick); Assert.Equal(animation, npc.Core.Anim2);
        using var after = new MemoryStream(); using (var writer = new BinaryWriter(after, System.Text.Encoding.UTF8, true)) { npc.Brain.WriteDiagnostics(writer); }
        Assert.Equal(before.ToArray(), after.ToArray());
    }
    [Theory]
    [InlineData(0, false)] [InlineData(-2, false)] [InlineData(1, true)]
    public void EnemyNeutralAndEnvironmentalHitsStillReleaseInjuredNpc(int team, bool environmental)
    {
        var world = Room(); var attacker = Player(world, 200, "PLAYER");
        var npc = Npc(world, team: team, keys: [("AI_ONSTART_PAUSE", "1"),
            ("AI_EVENT_ON_INJURED", "0x111;$this;0;")]);
        world.Simulate(); Assert.True(npc.Brain.ScriptBusy);
        var health = npc.State.Health;
        Assert.True(world.Send(npc.Index, new ObjectMessage(GameMessages.Damage, Sender: environmental ? -1 : attacker.Index,
            Data: new DamageInfo(10, DamageType.None))) > 0);
        Assert.True(npc.State.Health < health); Assert.False(npc.Brain.ScriptBusy);
        if (!environmental)
        {
            Assert.True(npc.Brain.Knowledge.Enemy(attacker));
            Assert.True(npc.Brain.Knowledge.Entry(attacker).Has(AiCore.DamageFacts));
            Assert.Equal(team == -2 ? -3 : team, npc.Team);
        }
    }
    [Fact]
    public void SpawnEventDeathStopsLaterMessagesAndDeathIsNotRepeated()
    {
        var world = Room(); var npc = Npc(world); var receiver = Assert.IsType<Receiver>(world[world.Create(TestWorld.Node("RECEIVER", ("CLASSNAME", "AiReceiver"), ("TARGETNAME", "REC")))]);
        npc.Ai.Evaluate("AI_EVENT_ON_SPAWN", "0x111;$this;55;0"); npc.Ai.Evaluate("AI_EVENT_ON_SPAWN1", "0x110;REC;9");
        npc.Ai.Evaluate("AI_EVENT_ON_DIE", "0x110;REC;1"); world.Simulate(); npc.Brain.Died(); world.Simulate();
        Assert.True(npc.IsDead); Assert.Equal(DeathMessages, receiver.Messages.Select(m => m.Param0)); Assert.False(npc.Brain.ScriptBusy);
    }
    [Theory]
    [InlineData("ON_SPAWN")]
    [InlineData("ON_INJURED")]
    [InlineData("ON_DIE")]
    public void MissingExactEventTargetDoesNotAliasOrStopLaterRecordsAndCanAppearNextLife(string eventName)
    {
        var world = Room(); var npc = Npc(world);
        var near = ReceiverAt("CP1COUNT"); var after = ReceiverAt("AFTER");
        npc.Ai.Evaluate("AI_EVENT_" + eventName, "0x110;CP1count2;1");
        npc.Ai.Evaluate("AI_EVENT_" + eventName + "1", "0x110;AFTER;2");
        Fire();
        Assert.Empty(near.Messages);
        Assert.Equal(2, Assert.Single(after.Messages).Param0);
        var exact = ReceiverAt("CP1COUNT2");
        npc.Brain.Spawn(); Fire();
        Assert.Empty(near.Messages);
        Assert.Equal(1, Assert.Single(exact.Messages).Param0);
        Assert.Equal(2, after.Messages.Count);

        Receiver ReceiverAt(string name) => Assert.IsType<Receiver>(world[world.Create(TestWorld.Node(name,
            ("CLASSNAME", "AiReceiver"), ("TARGETNAME", name)))]);
        void Fire()
        {
            world.Simulate();
            if (eventName == "ON_INJURED") { npc.Brain.Damage(-1); }
            else if (eventName == "ON_DIE") { npc.Brain.Died(); }
        }
    }
    [Theory]
    [InlineData(1)] [InlineData(3)] [InlineData(8)] [InlineData(9)] [InlineData(16)]
    public void FollowModesRemainBoundAndRestoreThePreviousGravityFlag(int code)
    {
        var world = Room(); var npc = Npc(world); world.Send(npc.Index, new ObjectMessage(GameMessages.Flight, 0));
        var leader = world.Create(TestWorld.Node("path", ("CLASSNAME", "AiReceiver"), ("ORIGIN", "0,0,80")));
        world.Simulate(); Send(npc, code, sender: leader); world.Simulate();
        Assert.Equal(world.Reference(leader), npc.Brain.ScriptFollow);
        if (code is 8 or 16) { Assert.True((npc.Core.Flags & CharacterFlags.NoGravity) != 0); }
        Send(npc, 0); Assert.False((npc.Core.Flags & CharacterFlags.NoGravity) != 0); Assert.False(npc.Brain.ScriptBusy);
    }
    [Fact]
    public void RuntimeNumbersAreReadFromTextRatherThanActivatorIndex()
    {
        var world = Room(); var npc = Npc(world); Send(npc, 48, "91", activator: 13); Send(npc, 50, "512", activator: 99);
        Send(npc, 40, "-3", activator: 45); Assert.Equal(91, npc.Ai.Skill); Assert.Equal(512, npc.Ai.ActivationRange); Assert.Equal(-3, npc.Team);
    }
    [Fact]
    public void SurvivalAwarenessImpulseWakesDistantWave()
    {
        var world = Room();
        var player = Player(world, 0, "PLAYER");
        var npc = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("wave", ("CLASSNAME", "Character"),
            ("TARGETNAME", "wave"), ("ORIGIN", "2000,0,80"), ("PHYS_NOGRAVITY", "1"),
            ("AI_BEHAVIOUR", "Hold"), ("TEAM", "0")))]);
        Assert.Equal(0, npc.Brain.Activation);
        Send(npc, 98); Send(npc, 42, "16000");
        for (var tick = 0; tick < 30 && npc.Brain.Activation < 2; tick++) { world.Simulate(); }
        Assert.True(npc.Brain.Activation >= 2);
        for (var tick = 0; tick < 200 && npc.Brain.Target.Index != player.Index; tick++) { world.Simulate(); }
        Assert.Equal(player.Index, npc.Brain.Target.Index);
    }
    [Fact]
    public void AiDiagnosticsDumpListsCharacters()
    {
        var world = Room(); var player = Player(world, 0, "PLAYER"); var npc = Npc(world);
        world.Simulate();
        using var writer = new StringWriter();
        foreach (var character in AiWorld.Of(world).Characters.OrderBy(c => c.Index))
        { character.Brain.WriteDiagnostics(writer); }
        var dump = writer.ToString();
        Assert.Contains("activation=", dump);
        Assert.Contains("reason=", dump);
    }
    [Fact]
    public void DeactivationKeepsNpcWithLiveTarget()
    {
        var files = TestWorld.Files();
        files.AddWorld("Physics.xw", TestBsp.Level(1000, 300, [TestBrush.Box(new(-50, -1000, 0), new(50, 1000, 300), TestBsp.Solid)]));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        var player = Player(world, 200, "PLAYER");
        var npc = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("wave", ("CLASSNAME", "Character"),
            ("TARGETNAME", "wave"), ("ORIGIN", "-200,0,80"), ("PHYS_NOGRAVITY", "1"), ("TEAM", "0")))]);
        Send(npc, 98); Send(npc, 42, "16000");
        for (var tick = 0; tick < 30 && npc.Brain.Activation < 2; tick++) { world.Simulate(); }
        Assert.True(npc.Brain.Activation >= 2);
        for (var tick = 0; tick < 200 && npc.Brain.Target.Index != player.Index; tick++) { world.Simulate(); }
        Assert.Equal(player.Index, npc.Brain.Target.Index);
        npc.Brain.Wake(3); npc.Brain.SetLod(2, true);
        for (var tick = 0; tick < 30; tick++) { world.Simulate(); npc.Brain.SetLod(2, true); }
        Assert.Equal(3, npc.Brain.Activation);
        for (var tick = 0; tick < 600; tick++) { world.Simulate(); }
        Assert.Equal(3, npc.Brain.Activation);
        Assert.Equal(player.Index, npc.Brain.Target.Index);
        world.Destroy(player.Index);
        for (var tick = 0; tick < 600; tick++) { world.Simulate(); }
        Assert.Equal(1, npc.Brain.Activation);
    }
    [Theory]
    [InlineData(8)] [InlineData(16)]
    public void CopiedVelocityAndAttachedMatrixProduceOneDisplacementPerTick(int code)
    {
        var world = Room(); var npc = Npc(world); world.Simulate();
        var before = world.WorldMatrix(npc.Index).Translation;
        var receiver = world.Create(TestWorld.Node("carrier", ("CLASSNAME", "AiReceiver")), Matrix4x4.CreateTranslation(before));
        world.Physics.SetVelocity(receiver, new Vector3(2, 0, 0)); Send(npc, code, sender: receiver); world.Simulate();
        Assert.Equal(code == 8 ? before + new Vector3(2, 0, 0) : before, world.WorldMatrix(npc.Index).Translation);
        world.Simulate(); Assert.Equal(code == 8 ? before + new Vector3(4, 0, 0) : before, world.WorldMatrix(npc.Index).Translation);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void PathVelocityCopiesOneTickIndependentOfRefreshOrder(bool pathFirst)
    {
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(
            [[[new PathKey(0, new Vector3(0, 0, 80), Quaternion.Identity),
               new PathKey(1, new Vector3(0, 60, 80), Quaternion.Identity)]]]), "GameCampaign");
        var path = pathFirst ? CreatePath() : null;
        var npc = Npc(world, 0, 0, "NPC", ("PHYS_GHOST", "1"));
        path ??= CreatePath();
        for (var tick = 0; tick < 7; tick++) { world.Simulate(); }
        world.Send(path.Index, new ObjectMessage(ObjectMessages.Impulse, 1));
        Send(npc, 8, sender: path.Index);
        for (var tick = 0; tick < 5; tick++)
        {
            var before = world.WorldMatrix(npc.Index).Translation;
            world.Simulate();
            Assert.InRange(Vector3.Distance(new Vector3(0, 3, 0), world.WorldMatrix(npc.Index).Translation - before), 0, .001f);
        }
        EnginePathObject CreatePath() => Assert.IsType<EnginePathObject>(world[world.Create(TestWorld.Node("path",
            ("CLASSNAME", "engine_path"), ("ORIGIN", "0,0,80"), ("RESOURCEDATA", "0"), ("FLAGS", "GamePhysics")))]);
    }

    [Fact]
    public void ParallelFollowingAStoppedPathDoesNotInventMotion()
    {
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(
            [[[new PathKey(0, new Vector3(0, 0, 80), Quaternion.Identity),
               new PathKey(1, new Vector3(0, 60, 80), Quaternion.Identity)]]]), "GameCampaign");
        var npc = Npc(world);
        var path = world.Create(TestWorld.Node("path", ("CLASSNAME", "engine_path"),
            ("ORIGIN", "0,0,80"), ("RESOURCEDATA", "0")));
        Send(npc, 9, sender: path);
        for (var tick = 0; tick < 12; tick++)
        {
            world.Simulate(); Assert.Equal(Vector3.Zero, npc.State.Move);
        }
    }

    [Theory]
    [InlineData(26, ControlButtons.Attack)] [InlineData(27, ControlButtons.Attack2)]
    public void TimedItemOrderCompletesWhileTheDeviceKeepsItsPress(int impulse, ControlButtons button)
    {
        var world = Room(); var npc = Npc(world); world.Simulate(); AiWorld.Of(world).ScriptOnly = true;
        Send(npc, impulse, "0.2");
        world.Simulate(); Assert.False(npc.Brain.ScriptBusy); Assert.True((npc.State.Buttons & button) != 0);
        world.Simulate(); Assert.True((npc.State.Buttons & button) != 0);
        world.Simulate(); Assert.True((npc.State.Buttons & button) != 0);
        world.Simulate(); Assert.False((npc.State.Buttons & button) != 0);
    }
    [Fact]
    public void CopiedScriptVelocityCannotTeleportThroughTheRoomWall()
    {
        var world = Room(); var npc = Npc(world); world.Simulate();
        var before = world.WorldMatrix(npc.Index).Translation;
        var receiver = world.Create(TestWorld.Node("carrier", ("CLASSNAME", "AiReceiver")), Matrix4x4.CreateTranslation(before));
        world.Physics.SetVelocity(receiver, new Vector3(2000, 0, 0)); Send(npc, 8, sender: receiver); world.Simulate();
        var after = world.WorldMatrix(npc.Index).Translation;
        Assert.True(after.X > before.X); Assert.True(after.X < before.X + 1000);
        Assert.NotEqual(before + new Vector3(2000, 0, 0), after);
    }
    [Fact]
    public void IntensityIsSeparatePerPlayerAndClearsOnEnemyDeathWithContinuousInput()
    {
        var world = Room(); var enemy = Npc(world, 100); var first = Player(world, 0, "FIRST"); var second = Player(world, -200, "SECOND");
        world.Simulate();
        first.Brain.Knowledge.Entry(enemy).Set(AiFact.Detected, true); second.Brain.Knowledge.Entry(enemy).Set(AiFact.Detected, true);
        enemy.Brain.Knowledge.Entry(first).Set(AiFact.Spotted, true); enemy.Brain.Knowledge.Entry(second).Set(AiFact.Spotted, false);
        first.Brain.Knowledge.Entry(enemy).Invalidate(AiFact.SpotsUs); second.Brain.Knowledge.Entry(enemy).Invalidate(AiFact.SpotsUs);
        var input = ControlRecord.Buttons(ControlButtons.None); input.Time = ControlQueue.FrameMs;
        InputTick(); Assert.Equal(255, first.State.BattleIntensity); Assert.Equal(0, second.State.BattleIntensity);
        enemy.Die(first.Index, DamageType.None); InputTick(); Assert.Equal(0, first.State.BattleIntensity); Assert.Equal(0, second.State.BattleIntensity);
        void InputTick()
        {
            foreach (var player in new[] { first, second })
            { world.PlayerOfObject(player.Index)!.Receive(input); world.PlayerOfObject(player.Index)!.Receive(input); }
            world.Simulate();
        }
    }
}
