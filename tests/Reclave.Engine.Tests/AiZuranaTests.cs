using System.Numerics;
using System.Text.Json;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Game.Server.Rpg;
using Reclave.Formats.Tests;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AiZuranaTests
{
    [Fact]
    public void GrabAndLiquidBoundariesMatchOriginalDll()
    {
        using var golden = JsonDocument.Parse(typeof(AiZuranaTests).Assembly.GetManifestResourceStream("ZuranaBehaviour.json")!);
        foreach (var sample in Fixture.Rows(golden.RootElement, "grabs"))
        {
            var delta = Point(sample.GetProperty("delta"));
            Assert.Equal(sample.GetProperty("grab").GetInt32() != 0, AiZuranaRules.InGrab(delta));
            Assert.Equal(sample.GetProperty("start").GetInt32() != 0,
                sample.GetProperty("state").GetInt32() == 0 && AiZuranaRules.CanStartGrab(delta));
        }
        foreach (var sample in Fixture.Rows(golden.RootElement, "liquid"))
        { Assert.Equal(sample.GetProperty("velocity").GetArrayLength() != 0, AiZuranaRules.LiquidLift(Point(sample.GetProperty("delta")))); }
    }

    [Fact]
    public void BodyHeadingMatchesDllIncludingSignedHalfTurnsAndVatarFactor()
    {
        using var golden = JsonDocument.Parse(typeof(AiZuranaTests).Assembly.GetManifestResourceStream("ZuranaBehaviour.json")!);
        foreach (var sample in Fixture.Rows(golden.RootElement, "bodyHeading"))
        {
            Assert.Equal(sample.GetProperty("result").GetSingle(), AiCore.BodyHeading(
                sample.GetProperty("body").GetSingle(), sample.GetProperty("look").GetSingle(), sample.GetProperty("factor").GetSingle()));
        }
    }

    [Fact]
    public void CommandsBeforeFirstRefreshSurviveAndBehaviourImpulseResetsMode()
    {
        var (world, boss, _, _) = Room();
        world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 76));
        Assert.Equal(1, world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 120, Data: "DUCK_N_GRAB;missing;missing;missing")));
        world.Simulate(); Assert.Equal(1, boss.Brain.ZuranaMode);
        Assert.Equal(1, world.Send(boss.Index, new ObjectMessage(0x6400, Data: "PLAYER_SAFE")));
        world.Simulate(); Assert.Equal(2, boss.Brain.ZuranaMode);
        Assert.Equal(1, world.Send(boss.Index, new ObjectMessage(0x6400, Data: "FADE_IN")));
        Assert.Equal(2, boss.Brain.ZuranaMode);
        Assert.Equal(0, world.Send(boss.Index, new ObjectMessage(0x6400, Data: "UNKNOWN")));
        world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 76)); Assert.Equal(0, boss.Brain.ZuranaMode);
    }

    [Fact]
    public void SteamUsesSnapshotAndMissingSourceDoesNotResetTimerOrInventHead()
    {
        var (world, boss, _, _) = Room();
        world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 76));
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "DUCK_N_GRAB"));
        world.Create(TestWorld.Node("steam", ("CLASSNAME", "Model"), ("TARGETNAME", "muzzle")));
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "STEAM;muzzle"));
        Run(world, 3); Assert.Equal(3, boss.Brain.ZuranaSteamTime);
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "STEAM;missing"));
        world.Simulate(); Assert.Equal(4, boss.Brain.ZuranaSteamTime);
        Assert.Equal(new Vector3(float.MaxValue), boss.Brain.ZuranaHead);
        Assert.Equal(new Vector3(float.MaxValue), boss.Brain.ZuranaHand);
        Assert.Equal(0, boss.Brain.ZuranaStage);
    }

    [Fact]
    public void FightCopyUsesExplicitTargetAndIgnoresReusedSlot()
    {
        var (world, boss, player, _) = Room();
        var copy = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("copy", ("CLASSNAME", "Character"),
            ("TARGETNAME", "copy"), ("TEAM", "0"), ("PHYS_NOGRAVITY", "1"), ("ORIGIN", "500,0,10")))]);
        world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 76));
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "FIGHTCOPY;copy"));
        world.Simulate(); Assert.Equal(copy.Index, boss.Brain.EngageTarget.Index);
        Assert.NotEqual(player.Index, boss.Brain.EngageTarget.Index);
        world.Destroy(copy.Index); world.Simulate();
        var replacement = world.Create(TestWorld.Node("stranger", ("CLASSNAME", "Character"), ("TEAM", "0"), ("ORIGIN", "500,0,10")));
        Assert.Equal(copy.Index, replacement); world.Simulate(); Assert.Equal(ObjectReference.None, boss.Brain.EngageTarget);
    }

    [Fact]
    public void FightCopyReacquiresPossessedPlayerBodyByName()
    {
        var (world, boss, player, _) = Room();
        world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 76));
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "FIGHTCOPY;possessed_copy"));
        world.Simulate(); Assert.Equal(ObjectReference.None, boss.Brain.EngageTarget);
        var body = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("body", ("CLASSNAME", "Character"),
            ("TARGETNAME", "possessed_copy"), ("TEAM", "0"), ("PHYS_NOGRAVITY", "1"), ("ORIGIN", "500,0,10")), parameters: [player.PlayerNumber])]);
        world.SetPlayerObject(player.PlayerNumber, body.Index); world.Simulate();
        Assert.Equal(world.Reference(body.Index), boss.Brain.ZuranaCopyTarget);
        Assert.Equal(world.Reference(body.Index), boss.Brain.EngageTarget);
    }

    [Fact]
    public void SteamAndSwatHaveStrictThreeDimensionalBoundariesAndGrabForceKeepsVerticalLift()
    {
        Assert.True(AiZuranaRules.SteamHit(new(104.999f, 0, 0))); Assert.False(AiZuranaRules.SteamHit(new(105, 0, 0)));
        Assert.False(AiZuranaRules.SteamHit(new(0, 0, 105))); Assert.False(AiZuranaRules.SteamHit(new(float.MaxValue)));
        Assert.True(AiZuranaRules.InSwat(new(0, 0, 47.999f))); Assert.False(AiZuranaRules.InSwat(new(0, 0, 48)));
        Assert.Equal(new Vector3(0, 0, .8f), AiZuranaRules.GrabForce(Vector3.Zero, 4, .8f));
        var force = AiZuranaRules.GrabForce(new(3, 4, 12), 4, .8f);
        Assert.Equal(12f / 13, force.X, 6); Assert.Equal(16f / 13, force.Y, 6); Assert.Equal(.8f, force.Z);
    }

    [Fact]
    public void LiquidDefersCommandUntilBothBodyProbesLeaveWater()
    {
        var geometry = TestBsp.Level(1000, 600, [TestBrush.Box(new(-100, -100, 0), new(100, 100, 120), TestBsp.Water)]);
        var world = PhysicsTests.RoomOf(geometry, "GameCampaign", TestWorld.Node("boss", ("CLASSNAME", "Character"),
            ("TARGETNAME", "boss"), ("AI_TYPE", "Zurana"), ("AI_BEHAVIOUR", "Zurana"), ("AI_ACTIVATED", "1"), ("PHYS_NOGRAVITY", "1"), ("ORIGIN", "0,0,10")));
        var boss = Assert.IsType<CharacterObject>(world.FindRandom("boss"));
        world.Send(boss.Index, new ObjectMessage(GameMessages.Ghost, 1));
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "DUCK_N_GRAB"));
        for (var i = 0; i < 11 && boss.Brain.ZuranaMode != 4; i++) { world.Simulate(); }
        Assert.Equal(4, boss.Brain.ZuranaMode);
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "PLAYER_SAFE"));
        Assert.Equal(4, boss.Brain.ZuranaMode);
        world.Create(TestWorld.Node("steam", ("CLASSNAME", "Model"), ("TARGETNAME", "steam")));
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "STEAM;steam"));
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "FADE_IN"));
        var dry = world.WorldMatrix(boss.Index); dry.Translation = new(200, 0, 160);
        Assert.True(world.Physics.PlaceInWorld(boss.Index, dry));
        for (var i = 0; i < 11 && boss.Brain.ZuranaMode == 4; i++) { world.Simulate(); }
        Assert.Equal(2, boss.Brain.ZuranaMode);
    }

    [Fact]
    public void PlayerSafeLooksAtSlotOneWhenSlotZeroIsDeadAndStopsWithoutPlayers()
    {
        var (world, boss, first, _) = Room(); world.Send(first.Index, new ObjectMessage(GameMessages.Telefrag));
        var player = world.AddPlayer(1);
        var second = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("second", ("CLASSNAME", "Character"),
            ("PHYS_NOGRAVITY", "1"), ("TEAM", "0"), ("ORIGIN", "0,100,10")), parameters: [player.Slot])]);
        world.SetPlayerObject(player.Slot, second.Index);
        world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 76));
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "PLAYER_SAFE"));
        world.Simulate(); Assert.True(boss.Brain.Devices.Yaw < 0);
        world.Send(second.Index, new ObjectMessage(GameMessages.Telefrag)); world.Simulate();
        Assert.Equal(2, boss.Brain.ZuranaMode); Assert.False(boss.IsDead);
        Assert.True(float.IsFinite(boss.Brain.Devices.Yaw));
    }

    [Fact]
    public void PlayerSafeHoldsGestureWithBusySoundAndClearsItBeforeRepeating()
    {
        var (world, boss, _, _) = Room();
        world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 76));
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "PLAYER_SAFE"));
        Assert.True(boss.Brain.Devices.PlaySound(99, 100));
        world.Simulate();
        var gesture = boss.Brain.Devices.Animation;
        Assert.InRange(gesture!.Value, 246, 248); Assert.Equal(99, boss.Brain.Devices.Sound);
        Assert.True(boss.Brain.Devices.AnimationStarted);
        for (var i = 0; i < 19; i++)
        {
            world.Simulate(); Assert.Equal(gesture, boss.Brain.Devices.Animation);
            Assert.False(boss.Brain.Devices.AnimationStarted); Assert.Equal(Vector3.Zero, boss.State.Move);
        }
        world.Simulate(); Assert.True(boss.Brain.Devices.AnimationFree);
        world.Simulate(); Assert.True(boss.Brain.Devices.AnimationStarted);
        Assert.InRange(boss.Brain.Devices.Animation!.Value, 246, 248);
    }

    [Fact]
    public void PlayerSafeDoesNotReplaceBusyAnimationAndInjuryInterruptsItsOwnGesture()
    {
        var (world, boss, player, _) = Room();
        world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 76));
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "PLAYER_SAFE"));
        Assert.True(boss.Brain.Devices.PlayAnimation(999, 3));
        world.Simulate(); Assert.Equal(999, boss.Brain.Devices.Animation);
        Assert.Null(boss.Brain.Devices.Sound); Assert.False(boss.Brain.Devices.AnimationStarted);
        Run(world, 2); Assert.True(boss.Brain.Devices.AnimationStarted);
        Assert.InRange(boss.Brain.Devices.Animation!.Value, 246, 248);
        Assert.Equal(64, boss.Brain.Devices.Sound);
        boss.Brain.Damage(player.Index); world.Simulate();
        Assert.True(boss.Brain.Devices.AnimationFree); Assert.Null(boss.Brain.Devices.Animation);
        world.Simulate(); Assert.False(boss.Brain.Devices.AnimationStarted);
        Assert.Equal(2, boss.Brain.ZuranaMode); Assert.Equal(Vector3.Zero, boss.State.Move);
    }

    [Fact]
    public void PlayerSafeChoosesBothNearAndFarGestureGroupsForItsEquippedWeaponClass()
    {
        Check(false); Check(true);
        void Check(bool genericMelee)
        {
            var (world, boss, player, _) = Room();
            if (genericMelee)
            {
                var factory = new RpgFactory(TemplateLibrary.FromNodes([
                    TestWorld.Node("test_taunt_weapon", ("RPGCLASS", "melee"), ("ITEMTYPE", "1"), ("AI_TYPE", "MELEE")),
                ]));
                boss.Rpg.GiveItem(Assert.IsAssignableFrom<RpgItem>(factory.Create("test_taunt_weapon")));
                Assert.True(boss.Rpg.Inventories[0].Select(1, boss.Rpg)); boss.Rpg.Inventories[0].Switch();
            }
            var at = world.WorldMatrix(player.Index); at.Translation = new(200, 0, 10);
            Assert.True(world.Physics.PlaceInWorld(player.Index, at));
            world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 76));
            world.Send(boss.Index, new ObjectMessage(0x6400, Data: "PLAYER_SAFE"));
            var near = false; var far = false;
            for (var i = 0; i < 500; i++)
            {
                world.Simulate();
                if (!boss.Brain.Devices.AnimationStarted) { continue; }
                var animation = boss.Brain.Devices.Animation!.Value;
                if (animation >= 252) { far = true; Assert.InRange(animation, genericMelee ? 254 : 252, genericMelee ? 255 : 253); }
                else { near = true; Assert.InRange(animation, genericMelee ? 249 : 246, genericMelee ? 251 : 248); }
            }
            Assert.True(near && far);
        }
    }

    [Fact]
    public void ZuranaEnablesShieldOnlyThroughItsMessageOrFightCopyAndResetsOnSpawn()
    {
        var (world, boss, player, _) = Room();
        var factory = new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("test_shield", ("RPGCLASS", "shield"), ("ITEMTYPE", "0x100")),
            TestWorld.Node("test_weapon", ("RPGCLASS", "melee"), ("ITEMTYPE", "1"), ("DAMAGE", "1, Slash+Blockable")),
        ]));
        boss.Rpg.GiveItem(Assert.IsType<RpgShield>(factory.Create("test_shield")));
        player.Rpg.GiveItem(Assert.IsAssignableFrom<RpgItem>(factory.Create("test_weapon")));
        Assert.True(boss.Rpg.Inventories[1].Select(0x100, boss.Rpg)); boss.Rpg.Inventories[1].Switch();
        Assert.True(player.Rpg.Inventories[0].Select(1, player.Rpg)); player.Rpg.Inventories[0].Switch();
        boss.Ai.Evaluate("AI_USEFLAGS", "alwaysblock");
        world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 76));
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "PLAYER_SAFE"));
        Check(false);
        Assert.Equal(1, world.Send(boss.Index, new ObjectMessage(0x6300, 1))); Check(true);
        Assert.Equal(1, world.Send(boss.Index, new ObjectMessage(0x6300, 2))); Check(false);
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "FIGHTCOPY;missing"));
        world.Simulate();
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "PLAYER_SAFE")); Check(true);
        boss.Brain.Spawn();
        world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 76));
        world.Send(boss.Index, new ObjectMessage(0x6400, Data: "PLAYER_SAFE")); Check(false);
        Assert.Equal(0, world.Send(player.Index, new ObjectMessage(0x6300, 1)));

        void Check(bool blocked)
        {
            boss.Rpg.Attribute("wait").Current = 0;
            boss.Brain.Devices.PlayAnimation(999, 2); // Занятый жест выбирает ветку защиты GC:100A56D0.
            world.Simulate(); Assert.Equal(!blocked, boss.Brain.Devices.ItemFree(1));
            boss.Brain.Devices.Reset();
        }
    }

    [Fact]
    public void ZuranaPathRejectsCeilingWhereStandardCharacterCanWalk()
    {
        var world = PhysicsTests.RoomOf(TestBsp.NavigableLevel(1000, 400,
            NavigationBuilder.Grid(c => c.Z == 0 || c.Z >= 20 ? (byte)0 : (byte)1)), "GameCampaign",
            TestWorld.Node("boss", ("CLASSNAME", "Character"), ("TARGETNAME", "boss"), ("AI_TYPE", "Zurana"), ("AI_BEHAVIOUR", "Hold"),
                ("PHYS_NOGRAVITY", "1"), ("ORIGIN", "84,84,12")),
            TestWorld.Node("normal", ("CLASSNAME", "Character"), ("TARGETNAME", "normal"), ("AI_BEHAVIOUR", "Hold"),
                ("PHYS_NOGRAVITY", "1"), ("ORIGIN", "84,164,12")));
        var boss = Assert.IsType<CharacterObject>(world.FindRandom("boss"));
        var normal = Assert.IsType<CharacterObject>(world.FindRandom("normal"));
        boss.Brain.MoveTo(new(164, 84, 12), -1); normal.Brain.MoveTo(new(164, 164, 12), -1);
        Assert.NotEqual(3, boss.Brain.PathState); Assert.Equal(3, normal.Brain.PathState);
    }
    [Fact]
    public void StageCooldownAndEffectOffsetsMatchOriginalDll()
    {
        using var golden = JsonDocument.Parse(typeof(AiZuranaTests).Assembly.GetManifestResourceStream("Zurana.json")!);
        foreach (var sample in Fixture.Rows(golden.RootElement, "stages"))
        {
            var stage = sample.GetProperty("stage").GetInt32();
            if (stage < 6)
            { Assert.Equal(sample.GetProperty("result").GetInt32() > stage, AiZuranaRules.AdvanceStage(stage, 100 + sample.GetProperty("gap").GetInt32(), 100)); }
            else { Assert.False(AiZuranaRules.AdvanceStage(stage, 200, 100)); }
            var player = sample.GetProperty("player");
            Vector3? delta = player.ValueKind == JsonValueKind.Null ? null : Point(player);
            foreach (var placed in Fixture.RowsOrEmpty(sample, "placed"))
            { Assert.True(Vector3.Distance(Point(placed[1]), AiZuranaRules.StageOffset(delta)) < .0001f); }
        }
    }

    [Fact]
    public void NativeStageEffectLifecycleMatchesForMissingObjectsAndCooldownBoundaries()
    {
        using var golden = JsonDocument.Parse(typeof(AiZuranaTests).Assembly.GetManifestResourceStream("Zurana.json")!);
        foreach (var sample in Fixture.Rows(golden.RootElement, "stages"))
        {
            var stage = sample.GetProperty("stage").GetInt32(); var delta = sample.GetProperty("player");
            if (stage >= 6 || delta.ValueKind == JsonValueKind.Null || delta[0].GetSingle() != 3) { continue; }
            var (world, boss, attacker, copying) = Room();
            for (var previous = 0; previous < stage; previous++) { Run(world, 11); Hit(world, boss, attacker, DamageType.Special); }
            var mask = sample.GetProperty("present").GetInt32();
            for (var i = 0; i < 5; i++)
            { if ((mask & 1 << i) == 0 && world.FindRandom($"stage{i + 1}") is { } effect) { world.Destroy(effect.Index); } }
            Run(world, sample.GetProperty("gap").GetInt32());
            world.Send(attacker.Index, new ObjectMessage(GameMessages.Ghost, 1));
            var at = world.WorldMatrix(attacker.Index); var origin = world.WorldMatrix(boss.Index).Translation;
            at.Translation = origin + Point(delta); Assert.True(world.Physics.PlaceInWorld(attacker.Index, at));
            var previousEffect = stage > 0 ? world.FindRandom($"stage{stage}") : null;
            Hit(world, boss, attacker, DamageType.Special);
            Assert.Equal(sample.GetProperty("result").GetInt32(), boss.Brain.ZuranaStage);
            if (previousEffect is not null) { Assert.Equal(sample.GetProperty("destroyed").GetArrayLength() > 0, previousEffect.IsDestroyed); }
            foreach (var place in Fixture.RowsOrEmpty(sample, "placed"))
            {
                var effect = world.FindRandom($"stage{stage + 1}")!; Assert.Equal(-2, effect.Core.Data3);
                Assert.True(Vector3.Distance(origin + Point(place[1]), world.WorldMatrix(effect.Index).Translation) < .0001f,
                    $"stage={stage}, gap={sample.GetProperty("gap")}, mask={mask}, expected={origin + Point(place[1])}, actual={world.WorldMatrix(effect.Index).Translation}, player={world.WorldMatrix(attacker.Index).Translation}, valid={AiWorld.Valid(attacker)}");
            }
            var started = Fixture.Rows(sample, "messages").Any(m => m[0].GetInt32() == ObjectMessages.Impulse);
            Assert.Equal(started, copying.Messages.Any(m => m.Code == ObjectMessages.Impulse));
            Assert.Equal(!started, boss.IsImmune);
        }
    }

    [Fact]
    public void SpecialReplacesFiveEffectsThenStartsCopyingOnceWithAttacker()
    {
        var (world, boss, attacker, copying) = Room(); Run(world, 11);
        for (var stage = 1; stage <= 6; stage++)
        {
            Hit(world, boss, attacker, DamageType.Special);
            Assert.Equal(stage, boss.Brain.ZuranaStage);
            if (stage < 6)
            {
                Assert.True(boss.IsImmune); var effect = world.FindRandom($"stage{stage}")!;
                Assert.Equal(-2, effect.Core.Data3);
                var origin = world.WorldMatrix(boss.Index).Translation;
                var expected = origin + AiZuranaRules.StageOffset(world.WorldMatrix(attacker.Index).Translation - origin);
                Assert.True(Vector3.Distance(world.WorldMatrix(effect.Index).Translation, expected) < .001f);
                if (stage > 1) { Assert.Null(world.FindRandom($"stage{stage - 1}")); }
            }
            else { Assert.False(boss.IsImmune); Assert.Null(world.FindRandom("stage5")); }
            Run(world, 11);
        }
        var message = Assert.Single(copying.Messages, m => m.Code == ObjectMessages.Impulse);
        Assert.Equal(1, message.Param0); Assert.Equal(attacker.Index, message.Sender);
        Hit(world, boss, attacker, DamageType.Special);
        Assert.Equal(6, boss.Brain.ZuranaStage); Assert.False(boss.IsImmune);
        Assert.Single(copying.Messages, m => m.Code == ObjectMessages.Impulse);
    }

    [Fact]
    public void ZeroDamageCountsButFireAndHitsInsideElevenTicksDoNot()
    {
        var (world, boss, attacker, _) = Room(); Run(world, 10);
        Hit(world, boss, attacker, DamageType.Special); Assert.Equal(0, boss.Brain.ZuranaStage);
        world.Simulate(); Hit(world, boss, attacker, DamageType.Fire); Assert.Equal(0, boss.Brain.ZuranaStage);
        Hit(world, boss, attacker, DamageType.Special); Assert.Equal(1, boss.Brain.ZuranaStage);
        for (var i = 0; i < 20; i++) { Hit(world, boss, attacker, DamageType.Special); }
        Run(world, 10); Hit(world, boss, attacker, DamageType.Special); Assert.Equal(1, boss.Brain.ZuranaStage);
        world.Simulate(); Hit(world, boss, attacker, DamageType.Special); Assert.Equal(2, boss.Brain.ZuranaStage);
    }

    [Fact]
    public void MissingNextEffectDoesNotDeletePreviousAndBehaviourChangeKeepsStage()
    {
        var (world, boss, attacker, _) = Room(); world.Destroy(world.FindRandom("stage2")!.Index); Run(world, 11);
        Hit(world, boss, attacker, DamageType.Special); Run(world, 11); Hit(world, boss, attacker, DamageType.Special);
        Assert.Equal(2, boss.Brain.ZuranaStage); Assert.NotNull(world.FindRandom("stage1"));
        boss.Brain.SetBehaviour(AiBehaviourKind.Hold); Assert.Equal(2, boss.Brain.ZuranaStage);
        boss.Brain.Spawn(); Assert.Equal(0, boss.Brain.ZuranaStage);
    }

    [Fact]
    public void ReusedStageSlotIsNotActivatedOrDestroyed()
    {
        var (world, boss, attacker, _) = Room(); Run(world, 11); Hit(world, boss, attacker, DamageType.Special);
        var previous = world.FindRandom("stage2")!; world.Destroy(previous.Index); world.Simulate();
        var replacement = world.Create(TestWorld.Node("unrelated", ("CLASSNAME", "Model")));
        Assert.Equal(previous.Index, replacement); Run(world, 10); Hit(world, boss, attacker, DamageType.Special);
        Assert.NotNull(world[replacement]); Assert.Equal(0, world[replacement]!.Core.Data3);
        Assert.NotNull(world.FindRandom("stage1"));
    }

    [Fact]
    public void CopyCoreDoesNotAdvanceAfterPlayerHasTakenControl()
    {
        var (world, boss, attacker, _) = Room(); Run(world, 11);
        world.SetPlayerObject(attacker.PlayerNumber, boss.Index);
        Hit(world, boss, attacker, DamageType.Special);
        Assert.Equal(0, boss.Brain.ZuranaStage);
    }

    private static (ServerWorld World, CharacterObject Boss, CharacterObject Attacker, ProbeObject Copying) Room()
    {
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "reclave-no-install"));
        files.AddWorld("Zurana.xw", TestBsp.RoomWorld(1000, 600));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Zurana.xw");
        var boss = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("boss", ("CLASSNAME", "Character"),
            ("AI_TYPE", "Zurana"), ("AI_BEHAVIOUR", "Hold"), ("PHYS_NOGRAVITY", "1"), ("AI_SIGHT", "0"), ("TEAM", "1"), ("ORIGIN", "0,0,10")))]);
        var player = world.AddPlayer(0);
        var attacker = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("player", ("CLASSNAME", "Character"),
            ("PHYS_NOGRAVITY", "1"), ("TEAM", "0"), ("ORIGIN", "100,0,10")), parameters: [player.Slot])]);
        world.SetPlayerObject(player.Slot, attacker.Index);
        for (var i = 1; i <= 5; i++) { world.Create(TestWorld.Node("effect", ("CLASSNAME", "Model"), ("TARGETNAME", $"stage{i}"))); }
        var copying = Assert.IsType<ProbeObject>(world[world.Create(TestWorld.Node("copying", ("CLASSNAME", "Probe"), ("TARGETNAME", "Copying_ep")))]);
        return (world, boss, attacker, copying);
    }
    private static Vector3 Point(JsonElement p) => new(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle());
    private static void Hit(ServerWorld world, CharacterObject boss, CharacterObject attacker, DamageType type)
        => world.Send(boss.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: new DamageInfo(0, type)));
    private static void Run(ServerWorld world, int ticks) { for (var i = 0; i < ticks; i++) { world.Simulate(); } }
}
