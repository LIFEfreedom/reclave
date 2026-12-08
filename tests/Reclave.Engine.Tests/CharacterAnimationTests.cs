using System.Numerics;
using Reclave.Engine.Server;
using Reclave.Engine;
using Reclave.Formats.Animations;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Models;
using Reclave.Formats.Registry;
using Reclave.Formats.Tests;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// A character's animation (analysis/gameplay/character.md §Анимация, §Скелет персонажа): the
/// blending channels, the walk and the layout of the channels, the body's heading, the layers of a
/// frame, the look and the items of the pose; on the server FORCEANIM, SPAWN_ANIM, DEATHANIMS and
/// the items of RPGOBJECT. The sequences are synthetic, a second long unless a test says otherwise.
/// </summary>
public class CharacterAnimationTests
{
    /// <summary>The clock of the animator's tick in the tests of one tick.</summary>
    private const int Clock = 100;

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BowAutomaticallyNocksItsFirstAndNextArrowAndReadiesSniperWithoutFiring(bool sniper, bool crouch)
    {
        var (world, player, actor) = ReloadBow(sniper, crouch, 3);
        var ammo = Assert.IsType<RpgAmmo>(actor.Rpg.Inventories[1].Equipped);
        Assert.Equal(2, actor.Core.Anim2);
        for (var tick = 0; tick < 45; tick++) BowInput(world, player, crouch);
        Assert.Equal(1, ammo.Loaded);
        Assert.Equal(sniper ? 4 : 0, actor.Core.Anim2);
        Assert.Empty(world.Objects.OfType<ProjectileObject>());

        BowInput(world, player, crouch, ControlButtons.Attack);
        BowInput(world, player, crouch);
        BowInput(world, player, crouch);
        var shot = Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(50, shot.Passport!.WeaponDamage);
        Assert.Equal(5, actor.Core.Anim2);
        for (var tick = 0; tick < 65; tick++) BowInput(world, player, crouch);
        Assert.Equal(1, ammo.Loaded);
        Assert.Equal(1, ammo.NumItems);
        Assert.Equal(sniper ? 4 : 0, actor.Core.Anim2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BowWithoutArrowsDoesNotPlayAChargeOrAnEmptyRelease(bool sniper)
    {
        var (world, player, actor) = ReloadBow(sniper, false, 0);
        for (var tick = 0; tick < 45; tick++) BowInput(world, player, false);
        BowInput(world, player, false, ControlButtons.Attack);
        Assert.Equal(0, actor.Core.Anim2);
        BowInput(world, player, false);
        Assert.Equal(0, actor.Core.Anim2);
        Assert.Empty(world.Objects.OfType<ProjectileObject>());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ChangingArrowImmediatelyReloadsTheNewModeAndCancelsTheOldShot(bool sniper, bool crouch)
    {
        var (world, player, actor) = ReloadBow(sniper, crouch, 3);
        for (var tick = 0; tick < 45; tick++) BowInput(world, player, crouch);
        BowInput(world, player, crouch, ControlButtons.Attack);
        Assert.True(actor.ProcessControl(ControlRecord.Command(ControlCommands.NextItem)));
        Assert.Equal(2, actor.Core.Anim2);
        Assert.Equal(!sniper, actor.State.SniperMode);
        for (var tick = 0; tick < 45; tick++) BowInput(world, player, crouch);
        Assert.Empty(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(!sniper ? 4 : 0, actor.Core.Anim2);
        var previous = Assert.Single(actor.Rpg.Inventories[1].Items.OfType<RpgAmmo>(), ammo => ammo != actor.Rpg.Inventories[1].Equipped);
        Assert.Equal(3, previous.NumItems + previous.Loaded);
        BowInput(world, player, crouch, ControlButtons.Attack);
        BowInput(world, player, crouch);
        BowInput(world, player, crouch);
        Assert.Single(world.Objects.OfType<ProjectileObject>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LastBowArrowFiresOnceAndCannotPlayAnotherEmptyRelease(bool sniper)
    {
        var (world, player, actor) = ReloadBow(sniper, false, 1);
        for (var tick = 0; tick < 45; tick++) BowInput(world, player, false);
        BowInput(world, player, false, ControlButtons.Attack);
        BowInput(world, player, false); BowInput(world, player, false);
        Assert.Single(world.Objects.OfType<ProjectileObject>());
        for (var tick = 0; tick < 80; tick++) BowInput(world, player, false);
        foreach (var shot in world.Objects.OfType<ProjectileObject>().ToArray()) world.Destroy(shot.Index);
        BowInput(world, player, false, ControlButtons.Attack);
        BowInput(world, player, false); BowInput(world, player, false);
        Assert.Empty(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(0, actor.Core.Anim2);
        var ammo = Assert.IsType<RpgAmmo>(actor.Rpg.Inventories[1].Equipped);
        Assert.Equal(0, ammo.NumItems + ammo.Loaded);
    }

    [Fact]
    public void QuickSniperPressDuringAutomaticRaiseWaitsForItsEnd()
    {
        var (world, player, _) = ReloadBow(true, false, 3);
        for (var tick = 0; tick < 25; tick++) BowInput(world, player, false);
        BowInput(world, player, false, ControlButtons.Attack);
        BowInput(world, player, false);
        Assert.Empty(world.Objects.OfType<ProjectileObject>());
        for (var tick = 0; tick < 18; tick++) BowInput(world, player, false);
        Assert.Single(world.Objects.OfType<ProjectileObject>());
    }

    [Fact]
    public void DirectAmmoSelectionAlsoCancelsTheOldChargeAndRefillsItsArrows()
    {
        var (world, player, actor) = ReloadBow(false, false, 3);
        for (var tick = 0; tick < 25; tick++) BowInput(world, player, false);
        var previous = Assert.IsType<RpgAmmo>(actor.Rpg.Inventories[1].Equipped);
        BowInput(world, player, false, ControlButtons.Attack);
        Assert.True(actor.Rpg.Select(1, 0x123, forced: true));
        for (var tick = 0; tick < 65; tick++) BowInput(world, player, false);
        Assert.Empty(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(0, previous.Loaded);
        Assert.Equal(3, previous.NumItems);
        Assert.Equal(4, actor.Core.Anim2);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    public void BowHudKeepsNockedArrowsUntilFiredAndSwitchingReturnsTheWholeVolley(bool sniper, int loaded)
    {
        var (world, player, actor) = ReloadBow(sniper, false, 3);
        var original = Assert.IsType<RpgAmmo>(actor.Rpg.Inventories[1].Equipped);
        for (var tick = 0; tick < 45; tick++) Idle(3);
        for (var arrow = 1; arrow < loaded; arrow++)
        {
            BowInput(world, player, false, ControlButtons.Attack2);
            for (var tick = 0; tick < 25; tick++) Idle(3);
        }
        Assert.Equal(loaded, original.Loaded);
        if (!sniper)
        {
            BowInput(world, player, false, ControlButtons.Attack);
            Assert.Equal(3, HudData.Quantity(actor.State.HudHand1));
        }
        Assert.True(actor.ProcessControl(ControlRecord.Command(ControlCommands.NextItem)));
        Assert.Equal(0, original.Loaded);
        Assert.Equal(3, original.NumItems);
        for (var tick = 0; tick < 45; tick++) Idle(3);
        Assert.True(actor.ProcessControl(ControlRecord.Command(ControlCommands.PreviousItem)));
        for (var tick = 0; tick < 45; tick++) Idle(3);
        Assert.Same(original, actor.Rpg.Inventories[1].Equipped);
        Assert.Equal(3, original.NumItems + original.Loaded);
        Assert.Empty(world.Objects.OfType<ProjectileObject>());

        BowInput(world, player, false, ControlButtons.Attack);
        BowInput(world, player, false); BowInput(world, player, false);
        Assert.Single(world.Objects.OfType<ProjectileObject>());
        for (var tick = 0; tick < 45; tick++) Idle(2);
        Assert.Equal(2, original.NumItems + original.Loaded);

        void Idle(int total)
        {
            BowInput(world, player, false);
            Assert.Equal(total, HudData.Quantity(actor.State.HudHand1));
        }
    }

    [Theory]
    [InlineData("0.1", "1", 20)]
    [InlineData("anim", "1", 20)]
    [InlineData("2", "1", 40)]
    [InlineData("0.1", "2", 10)]
    public void CrossbowCannotFireBeforeBothReloadTimeAndAnimationHaveFinished(string reload, string scale, int ticks)
    {
        var (world, player, actor) = ReloadCrossbow(reload, scale, automatic: true);
        BowInput(world, player, false);
        var until = world.Tick + ticks;
        Assert.Equal(until, actor.State.HudReloadUntil);
        while (world.Tick < until - 1)
        {
            BowInput(world, player, false, world.Tick % 2 == 0 ? ControlButtons.Attack : ControlButtons.None);
            Assert.Empty(world.Objects.OfType<ProjectileObject>());
        }
        BowInput(world, player, false);
        BowInput(world, player, false, ControlButtons.Attack);
        BowInput(world, player, false);
        var fired = world.Reference(Assert.Single(world.Objects.OfType<ProjectileObject>()).Index);
        var next = actor.State.HudReloadUntil;
        Assert.True(next > world.Tick);
        while (world.Tick < next - 1)
        {
            BowInput(world, player, false, world.Tick % 2 == 0 ? ControlButtons.Attack : ControlButtons.None);
            Assert.DoesNotContain(world.Objects.OfType<ProjectileObject>(), shot => world.Reference(shot.Index) != fired);
        }
    }

    [Fact]
    public void TriggeringAnEmptyCrossbowKeepsTheReloadPoseUntilItsDeferredShot()
    {
        var (world, player, actor) = ReloadCrossbow("0.1", "1", automatic: false);
        for (var tick = 0; tick < 12; tick++) BowInput(world, player, false);
        BowInput(world, player, false, ControlButtons.Attack);
        Assert.Equal(2, actor.Core.Anim2);
        Assert.Empty(world.Objects.OfType<ProjectileObject>());
        for (var tick = 0; tick < 25; tick++) BowInput(world, player, false);
        Assert.Single(world.Objects.OfType<ProjectileObject>());
    }

    [Fact]
    public void DirectAiUseCannotBypassTheCrossbowReloadDeadline()
    {
        var (world, player, actor) = ReloadCrossbow("0.1", "1", automatic: true);
        BowInput(world, player, false);
        var until = actor.State.HudReloadUntil;
        while (world.Tick < until - 1)
        {
            actor.AiApplyItem(0, hold: false);
            BowInput(world, player, false);
            Assert.Empty(world.Objects.OfType<ProjectileObject>());
        }
    }

    private static (ServerWorld World, Player Player, CharacterObject Actor) ReloadCrossbow(string reload, string scale, bool automatic)
    {
        var world = World(
            TestWorld.Node("weapon_reload_crossbow", ("RPGCLASS", "summon"), ("ITEMTYPE", "0x21"),
                ("FLAGS", automatic ? "needammo+autoreload" : "needammo"), ("LINKEDITEMTYPES", "0x110"),
                ("MODEL", "weapons\\crossbow"), ("ANIMTIMESCALE", scale), ("MAGAZINESIZE", "1"),
                ("RELOADTIME", reload), ("ANIM_RELOAD", "animlist:2"), ("ANIM_ATTACK", "animlist:3")),
            TestWorld.Node("bolts", ("RPGCLASS", "ammo"), ("ITEMTYPE", "0x110"), ("NUMITEMS", "5"),
                ("FLAGS", "renderquantity"), ("SPAWN", "Projectile")));
        var player = world.AddPlayer(0);
        var keys = Keys("0,0,1");
        var rpg = TestWorld.Node("RPGOBJECT", ("WEAPON_RELOAD_CROSSBOW", ""), ("ITEM0", "bolts"));
        rpg.Value = "char"; keys.Add(rpg);
        var actor = Assert.IsType<CharacterObject>(world[world.Create(keys, parameters: [player.Slot])]);
        world.SetPlayerObject(player.Slot, actor.Index);
        var idle = ControlRecord.Buttons(ControlButtons.None); idle.Time = 1; player.Receive(idle);
        return (world, player, actor);
    }

    private static (ServerWorld World, Player Player, CharacterObject Actor) ReloadBow(bool sniper, bool crouch, int arrows)
    {
        var world = World(
            TestWorld.Node("weapon_reload_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x20"),
                ("LINKEDITEMTYPES", "0x120,0x123"), ("BURST_FLAGS", "needammo"), ("SNIPER_FLAGS", "needammo"),
                ("BURST_DAMAGE", "50,pierce"), ("SNIPER_DAMAGE", "50,sniper"),
                ("BURST_ANIM_RELOAD", "animlist:2"), ("SNIPER_ANIM_RELOAD_STAND", "animlist:2"),
                ("SNIPER_ANIM_RELOAD_CROUCH", "animlist:2"), ("BURST_ANIM_CHARGE", "animlist:3"),
                ("SNIPER_ANIM_RAISECHARGE_STAND", "animlist:3"), ("SNIPER_ANIM_RAISECHARGE_CROUCH", "animlist:3"),
                ("SNIPER_ANIM_CHARGELOOP_STAND", "animlist:4"), ("SNIPER_ANIM_CHARGELOOP_CROUCH", "animlist:4"),
                ("BURST_ANIM_RELEASE", "animlist:5"), ("SNIPER_ANIM_RELEASELOWERRELOAD_STAND", "animlist:5"),
                ("SNIPER_ANIM_RELEASELOWERRELOAD_CROUCH", "animlist:5"),
                ("SNIPER_ANIM_RELEASELOWER_STAND", "animlist:5"), ("SNIPER_ANIM_RELEASELOWER_CROUCH", "animlist:5")),
            TestWorld.Node("ordinary", ("RPGCLASS", "burstammo"), ("ITEMTYPE", "0x120"), ("FLAGS", "renderquantity"), ("NUMITEMS", arrows.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("SPAWN", "Projectile")),
            TestWorld.Node("sniper", ("RPGCLASS", "sniperammo"), ("ITEMTYPE", "0x123"), ("FLAGS", "renderquantity"), ("NUMITEMS", arrows.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("SPAWN", "Projectile")));
        world.Files.AddAnimationSet("Test", Set(Enumerable.Range(0, 30)
            .Select(number => Sequence(1, number == 4 ? SequenceFlags.HoldEnd : SequenceFlags.None)).ToArray()));
        var player = world.AddPlayer(0);
        var keys = Keys("0,0,1");
        var rpg = TestWorld.Node("RPGOBJECT", ("WEAPON_RELOAD_BOW", ""),
            ("ITEM0", sniper ? "sniper" : "ordinary"), ("ITEM1", sniper ? "ordinary" : "sniper"));
        rpg.Value = "char"; keys.Add(rpg);
        var actor = Assert.IsType<CharacterObject>(world[world.Create(keys, parameters: [player.Slot])]);
        world.SetPlayerObject(player.Slot, actor.Index);
        if (crouch) actor.Core.Flags |= CharacterFlags.Crouching;
        return (world, player, actor);
    }

    private static void BowInput(ServerWorld world, Player player, bool crouch, ControlButtons buttons = ControlButtons.None)
    {
        player.Receive(ControlRecord.Buttons(buttons | (crouch ? ControlButtons.Crouch : ControlButtons.None)));
        var move = ControlRecord.Move(Vector3.Zero); move.Time = ControlQueue.FrameMs;
        player.Receive(move); world.Simulate();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(250)]
    public void NamedFullBodyAnimationResolvesGlobalReferenceAndOffsetsItsStart(int milliseconds)
    {
        var world = World();
        var actor = Npc(world, "0,0,1"); world.Simulate();
        var clock = actor.State.Clock;
        Assert.Equal(1, world.Send(actor.Index, new ObjectMessage(GameMessages.NamedCharacterAnimation, milliseconds, Data: "Test:3")));
        var reference = AnimationReferences.Resolve(world.Resources, (ushort)actor.Core.Anim2);
        Assert.Equal(("Test", 3), reference!.Value);
        Assert.Equal(clock - milliseconds * 0.02f, actor.Core.AnimationTick);
        world.Simulate();
        Assert.NotEqual(0, actor.Core.Anim2);
        Assert.Equal("Test", AnimationReferences.Resolve(world.Resources, (ushort)actor.Core.Anim2)!.Value.File);
        for (var i = 0; i < 20; i++) { world.Simulate(); }
        Assert.Equal(0, actor.Core.Anim2);
    }

    [Fact]
    public void NamedFullBodyAnimationAndFractionalStartReachTheClient()
    {
        using var play = GamePlay.With([], files => files.AddAnimationSet("review_cinematic", Set([Sequence(3)])));
        var actor = Assert.IsType<CharacterObject>(play.Server[play.Client.PlayerObject]);
        Assert.Equal(1, play.Server.Send(actor.Index,
            new ObjectMessage(GameMessages.NamedCharacterAnimation, 275, Data: "review_cinematic:0")));
        var start = actor.Core.AnimationTick;
        for (var i = 0; i < 4; i++) { play.Frame(); }
        var client = play.Client[actor.Index]!;
        Assert.Equal(actor.Core.Anim2, client.Core.Anim2); Assert.Equal(start, client.Core.AnimationTick);
        Assert.Equal(("review_cinematic", 0), AnimationReferences.Resolve(play.Client.Resources, (ushort)client.Core.Anim2)!.Value);
        var source = new CharacterAnimationSource(play.Client.Files, play.Client.Resources, "");
        Assert.Equal(3, source.Find((ushort)client.Core.Anim2)!.Duration);
    }

    [Theory]
    [InlineData(false, 0f, 0, .125f)]
    [InlineData(false, 0f, 128, .125f)]
    [InlineData(false, 5f, 0, -.25f)]
    [InlineData(false, 5f, 128, .25f)]
    [InlineData(true, 5f, 0, .125f)]
    public void FlyingBodyFollowsItsLookOrFlightDirection(bool hover, float speed, byte movement, float expected)
    {
        var core = default(ObjectCore);
        core.Flags |= CharacterFlags.NoGravity;
        core.Velocity = new Vector3(0, speed, 0);
        var state = CharacterState.Default;
        state.Options |= CharacterOptions.Flyer | (hover ? CharacterOptions.Hover : 0);
        state.MoveDirection = movement;
        var animator = new CharacterAnimator { BodyYaw = .5f };
        for (var tick = 0; tick < 8; tick++)
        { animator.Tick(Sequences(), ref core, ref state, new AnimationInput(tick, core.Velocity, new(0, 0, .125f), true), server: true); }

        Assert.Equal(expected, animator.BodyYaw, 4);
        var pose = new CharacterPose(Spine());
        pose.Evaluate(Sequences(), animator, core, state, View(0, .125f), 1);
        var forward = Vector3.TransformNormal(Vector3.UnitX, pose.Body);
        Assert.Equal(MathF.Cos(expected * MathF.Tau), forward.X, 4);
        Assert.Equal(-MathF.Sin(expected * MathF.Tau), forward.Y, 4);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BowPlaysTheSourceChargeAndReleaseAnimationsBeforeItsShot(bool sniper, bool crouch)
    {
        var ammoType = sniper ? "0x123" : "0x120";
        var world = World(
            TestWorld.Node("weapon_test_bow", ("RPGCLASS", "bow"), ("ITEMTYPE", "0x20"), ("LINKEDITEMTYPES", ammoType),
                ("BURST_FLAGS", "needammo+aiming"), ("SNIPER_FLAGS", "needammo+aiming"),
                ("BURST_ANIM_RELOAD", "animlist:2"), ("BURST_ANIM_CHARGE", "animlist:3"),
                ("BURST_ANIM_CHARGE_CROUCH", "animlist:4"), ("BURST_ANIM_RELEASE", "animlist:5"),
                ("SNIPER_ANIM_RELOAD_STAND", "animlist:2"), ("SNIPER_ANIM_RELOAD_CROUCH", "animlist:2"),
                ("SNIPER_ANIM_RAISECHARGE_STAND", "animlist:3"), ("SNIPER_ANIM_RAISECHARGE_CROUCH", "animlist:4"),
                ("SNIPER_ANIM_RELEASELOWERRELOAD_STAND", "animlist:5"), ("SNIPER_ANIM_RELEASELOWERRELOAD_CROUCH", "animlist:5")),
            TestWorld.Node("test_arrows", ("RPGCLASS", sniper ? "sniperammo" : "burstammo"),
                ("ITEMTYPE", ammoType), ("NUMITEMS", "3"), ("SPAWN", "Projectile")));
        var player = world.AddPlayer(0);
        // Исходные позы натягивания и отпускания держат последний кадр; стадия лука конечна.
        world.Files.AddAnimationSet("Test", Set(Enumerable.Range(0, 30)
            .Select(number => Sequence(1, number is 3 or 4 or 5 ? SequenceFlags.HoldEnd : SequenceFlags.None)).ToArray()));
        var keys = Keys("0,0,1");
        var rpg = TestWorld.Node("RPGOBJECT", ("WEAPON_TEST_BOW", ""), ("ITEM0", "test_arrows"));
        rpg.Value = "char"; keys.Add(rpg);
        var actor = Assert.IsType<CharacterObject>(world[world.Create(keys, parameters: [player.Slot])]);
        Assert.NotNull(actor.Rpg.Inventories[0].Equipped);
        world.SetPlayerObject(player.Slot, actor.Index);
        var idle = ControlRecord.Buttons(ControlButtons.None); idle.Time = 1; player.Receive(idle);
        var stance = crouch ? ControlButtons.Crouch : ControlButtons.None;
        for (var tick = 0; tick < 25; tick++) { Input(stance); }
        Input(stance | ControlButtons.Attack);
        Assert.Equal(crouch ? 4 : 3, actor.Core.Anim2);
        Assert.Empty(world.Objects.OfType<ProjectileObject>());
        Input(stance);
        if (!sniper) { Assert.Equal(5, actor.Core.Anim2); }
        for (var tick = 0; tick < 25 && !world.Objects.OfType<ProjectileObject>().Any(); tick++) { Input(stance); }
        Assert.Single(world.Objects.OfType<ProjectileObject>());
        Assert.Equal(5, actor.Core.Anim2);
        for (var tick = 0; tick < 25; tick++) { Input(stance); }
        Assert.Equal(sniper ? crouch ? 4 : 3 : 2, actor.Core.Anim2);
        if (!sniper)
        {
            foreach (var shot in world.Objects.OfType<ProjectileObject>().ToArray()) { world.Destroy(shot.Index); }
            Input(stance | ControlButtons.Attack2); Input(stance);
            for (var tick = 0; tick < 25; tick++) { Input(stance); }
            for (var tick = 0; tick < 121; tick++) { Input(stance | ControlButtons.Attack); }
            Input(stance);
            Assert.Equal(0, actor.Core.Anim2);
            Assert.Empty(world.Objects.OfType<ProjectileObject>());
        }

        void Input(ControlButtons buttons)
        {
            player.Receive(ControlRecord.Buttons(buttons));
            var record = ControlRecord.Move(Vector3.Zero); record.Time = ControlQueue.FrameMs;
            player.Receive(record); world.Simulate();
        }
    }

    [Fact]
    public void ANewAnimationFadesInBeforeTheOldOneFadesOut()
    {
        // 1013F550: 0.35 a tick; the one before holds until the newest is full.
        var channel = new AnimationChannel();
        for (var tick = 0; tick < 4; tick++)
        {
            channel.Request(1, tick, 0, 0);
        }

        Assert.Equal(1, channel.Records[0].Weight);
        float[] newest = [0, 0.35f, 0.7f, 1, 1, 1];
        float[] before = [1, 1, 1, 0.65f, 0.3f, 0];
        for (var tick = 0; tick < newest.Length; tick++)
        {
            channel.Request(2, tick, 0, 0);
            Assert.Equal([2, 1], Animations(channel).Take(2));
            Assert.Equal(newest[tick], channel.Records[0].Weight, 5);
            Assert.Equal(before[tick], channel.Records[1].Weight, 5);
        }
    }

    [Fact]
    public void TheSameAnimationFromTheSameNodeGoesOnWithinFourTicksOfItsTime()
    {
        var channel = new AnimationChannel();
        channel.Request(1, 0, 0, 0);
        channel.Request(1, 3, 0, 0);
        Assert.Equal(new AnimationRecord(1, 1, 0.35f, 0, 0), channel.Records[0]);

        // Further from its time it starts again; from another node it is another record.
        channel.Request(1, 9, 0, 0);
        Assert.Equal(new AnimationRecord(9, 1, 0, 0, 0), channel.Records[0]);
        Assert.Equal(2, channel.Records[1].Time);
        channel.Request(1, 10, CharacterAnimator.UpperBodyNode, 0);
        Assert.Equal(new AnimationRecord(10, 1, 0, CharacterAnimator.UpperBodyNode, 0), channel.Records[0]);
    }

    [Fact]
    public void ARequestThatStartsAtOnceDropsTheWaitingOne()
    {
        // Р15: the original kept the waiting record and shifted it in over the newer one.
        var channel = new AnimationChannel();
        for (var tick = 0; tick < 4; tick++)
        {
            channel.Request(1, tick, 0, 0);
        }

        channel.Request(2, 0, 0, 0);
        channel.Request(3, 0, 0, 0);
        Assert.Equal([3, 2, 1], Animations(channel));

        // 4 waits while 1, the oldest, fades; then it goes in at once.
        channel.Request(4, 0, 0, 0);
        channel.Request(4, 1, 0, 0);
        Assert.Equal([3, 2, 1], Animations(channel));
        channel.Request(4, 2, 0, 0);
        Assert.Equal([4, 3, 2], Animations(channel));
        channel.Request(4, 3, 0, 0);
        Assert.Equal([4, 3, 2], Animations(channel));
        Assert.Equal(new AnimationRecord(3, 4, 0.35f, 0, 0), channel.Records[0]);
    }

    [Fact]
    public void FlagsRunTheNewestBackAtHalfSpeedOrHoldIt()
    {
        var channel = new AnimationChannel();
        channel.Request(1, 10, 0, 0);
        channel.Request(1, 10, 0, 0x20);
        channel.Request(1, 10, 0, 0x20);
        Assert.Equal(9, channel.Records[0].Time);
        channel.Request(1, 10, 0, 0x40);
        Assert.Equal(9, channel.Records[0].Time);
        Assert.Equal(0x40, channel.Records[0].Flags);
    }

    [Theory]
    [InlineData(0f, 0, 0, 0, 1, 0)]
    [InlineData(3f, 0, 0, 0, 5, 5)]
    [InlineData(7f, 0, 0, 0, 3, 3)]
    [InlineData(3f, 128, 0, 0, 6, 6)]
    [InlineData(7f, 128, 0, 0, 4, 4)]
    [InlineData(5.6f, 128, 0, 0, 4, 4)]
    [InlineData(4f, 128, 0, 0, 6, 6)]
    [InlineData(0f, 0, 2, 0, 10, 10)]
    [InlineData(5f, 0, 3, 0, 237, 237)]
    [InlineData(0f, 0, 3, 0, 238, 238)]
    [InlineData(0f, 0, 4, 0, 239, 239)]
    [InlineData(0f, 0, 0, 0x20000, 11, 2)]
    [InlineData(3f, 0, 0, 0x20000, 7, 7)]
    [InlineData(3f, 128, 0, 0x20000, 8, 8)]
    [InlineData(0f, 0, 0, 0x8000000, 1, 16)]
    [InlineData(3f, 0, 0, 0x8000000, 18, 18)]
    [InlineData(7f, 128, 0, 0x8000000, 19, 19)]
    [InlineData(3f, 0, 0, 0x8020000, 241, 241)]
    [InlineData(3f, 128, 0, 0x8020000, 242, 242)]
    public void TheWalkFollowsTheSpeedAndTheState(float speed, int direction, int animationState, int flags, int walk, int upperBody)
    {
        // 10139C80 with SPEED_FORWARD 8: a walk above 0.5, a run above 6.4, back when the move
        // points behind; falling, swimming and the ladder their own; crouching (0x20000) and
        // blocking (0x8000000) theirs; at rest the idle with the stance over it from the waist.
        var animator = Tick(Sequences(), speed, direction, animationState, (ObjectFlags)flags);
        Assert.Equal(walk, animator.Walk);
        Assert.Equal(upperBody, animator.Channels[1].Records[0].Animation);
    }

    [Fact]
    public void FullSpeedBackpedalOfAnNpcKeepsTheUnscaledRunThreshold()
    {
        // An NPC backs at full speed, but the smoothed velocity needs a few ticks to settle:
        // near 5, below the 6.4 run line, it stays a walk-back (group+6).
        var source = Sequences();
        var core = default(ObjectCore);
        var state = CharacterState.Default with { SpeedForward = 8, MoveDirection = 128 };
        var animator = new CharacterAnimator();
        for (var clock = 0; clock < 30; clock++)
        {
            animator.Tick(source, ref core, ref state, new AnimationInput(clock, new Vector3(5, 0, 0), Vector3.Zero, false), server: false);
        }

        Assert.Equal(6, animator.Walk);
    }

    [Fact]
    public void AWeaponsGroupMovesTheWalks()
    {
        // ANIM_STANCE in bits 4–15 of Anim0: group 20 runs with 23 and rests with 21 under 20.
        var source = Sequences();
        Assert.Equal(23, Tick(source, 7, group: 20).Walk);
        var resting = Tick(source, 0, group: 20);
        Assert.Equal(21, resting.Walk);
        Assert.Equal(20, resting.Channels[1].Records[0].Animation);
    }

    [Fact]
    public void AtRestTheStancePlaysFromTheWaistOverTheIdle()
    {
        var animator = Tick(Sequences(), 0);
        Assert.Equal(new AnimationRecord(Clock, 1, 0, 0, 0), animator.Channels[0].Records[0]);
        Assert.Equal(new AnimationRecord(Clock, 0, 0, CharacterAnimator.UpperBodyNode, 1), animator.Channels[1].Records[0]);
        Assert.Equal(AnimationRecord.None, animator.Channels[2].Records[0].Animation);

        // Without an idle the stance is the walk.
        var bare = Tick(Sequences().Without(1), 0);
        Assert.Equal(0, bare.Walk);
        Assert.Equal(new AnimationRecord(Clock, 0, 0, 0, 0), bare.Channels[0].Records[0]);
    }

    [Theory]
    [InlineData(SequenceFlags.None, 0f, 0)]
    [InlineData(SequenceFlags.AlwaysFullBody, 3f, 0)]
    [InlineData(SequenceFlags.None, 3f, 6)]
    public void AFullBodyAnimationAtRestPlaysOnTheWholeBody(SequenceFlags flags, float speed, int animationState)
    {
        // At rest, always with 0x4 and while dying channels A and B play it from the root and the waist.
        var animator = Tick(Sequences((50, 1, flags)), speed, animationState: animationState, fullBody: 50);
        Assert.Equal(new AnimationRecord(5, 50, 0, 0, 0), animator.Channels[0].Records[0]);
        Assert.Equal(new AnimationRecord(5, 50, 0, CharacterAnimator.UpperBodyNode, 0), animator.Channels[1].Records[0]);
        Assert.Equal(AnimationRecord.None, animator.Channels[2].Records[0].Animation);
    }

    [Theory]
    [InlineData(SequenceFlags.None, 3f, 5, 4)]
    [InlineData(SequenceFlags.LegsInModelSpace, 3f, 5, 1)]
    [InlineData(SequenceFlags.NotFullBodyAtRest, 0f, 1, 4)]
    public void UnderAFullBodyAnimationTheLegsWalk(SequenceFlags flags, float speed, int walk, int legs)
    {
        // Moving, or never at rest with 0x2: nodes 2 and 5 follow the walk by yaw (0x4) or in model space (0x1).
        var animator = Tick(Sequences((50, 1, flags)), speed, fullBody: 50);
        Assert.Equal(new AnimationRecord(5, 50, 0, 0, 0), animator.Channels[0].Records[0]);
        Assert.Equal(new AnimationRecord(Clock, walk, 0, 2, legs | 0x10), animator.Channels[1].Records[0]);
        Assert.Equal(new AnimationRecord(Clock, walk, 0, 5, legs), animator.Channels[2].Records[0]);
    }

    [Fact]
    public void AnUpperBodyAnimationPlaysOverTheWalk()
    {
        var animator = Tick(Sequences((50, 1, SequenceFlags.UpperBodyOnly)), 3, fullBody: 50);
        Assert.Equal(new AnimationRecord(Clock, 5, 0, 0, 0), animator.Channels[0].Records[0]);
        Assert.Equal(new AnimationRecord(5, 50, 0, CharacterAnimator.UpperBodyNode, 1), animator.Channels[1].Records[0]);
        Assert.Equal(AnimationRecord.None, animator.Channels[2].Records[0].Animation);
    }

    [Fact]
    public void TheServerEndsAFinishedFullBodyAnimationAndGivesTheCrouchBack()
    {
        // 10137AF0: a sequence counts as ended 1/7 s early — one of a second after 18 ticks, not 17.
        var source = Sequences();
        var (core, state) = FullBody();
        var animator = new CharacterAnimator();
        animator.Tick(source, ref core, ref state, Still(17), server: true);
        Assert.Equal(50, core.Anim2);
        animator.Tick(source, ref core, ref state, Still(18), server: true);
        Assert.Equal(0, core.Anim2);
        Assert.Equal(18, core.AnimationTick);
        Assert.Equal(ObjectFlags.None, core.Flags & CharacterFlags.NoCrouch);

        // Unless FLAGS says nocrouch.
        (core, state) = FullBody();
        state.Options |= CharacterOptions.NoCrouch;
        new CharacterAnimator().Tick(source, ref core, ref state, Still(18), server: true);
        Assert.Equal(CharacterFlags.NoCrouch, core.Flags & CharacterFlags.NoCrouch);

        // A client leaves that to the server and lays the channels out without it.
        (core, state) = FullBody();
        var client = new CharacterAnimator();
        client.Tick(source, ref core, ref state, Still(18), server: false);
        Assert.Equal(50, core.Anim2);
        Assert.Equal(1, client.Channels[0].Records[0].Animation);

        static (ObjectCore, CharacterState) FullBody()
        {
            var core = default(ObjectCore);
            core.Anim2 = 50;
            core.Flags = CharacterFlags.NoCrouch;
            return (core, CharacterState.Default);
        }
    }

    [Fact]
    public void AReplacingAnimationPlaysUntilItEnds()
    {
        var source = Sequences();
        var core = default(ObjectCore);
        var state = CharacterState.Default with { ReplacementAnimation = 60 };
        var animator = new CharacterAnimator();
        animator.Tick(source, ref core, ref state, Still(17), server: false);
        Assert.Equal(new AnimationRecord(17, 60, 0, 0, 0), animator.Channels[0].Records[0]);
        Assert.Equal(new AnimationRecord(17, 60, 0, CharacterAnimator.UpperBodyNode, 1), animator.Channels[1].Records[0]);
        animator.Tick(source, ref core, ref state, Still(18), server: false);
        Assert.Equal(0, state.ReplacementAnimation);
        Assert.Equal(1, animator.Channels[0].Records[0].Animation);
    }

    [Theory]
    [InlineData(0.3f, 12)]
    [InlineData(-0.3f, 13)]
    public void StandingTheBodyFollowsTheLookByQuarterTurns(float look, int turn)
    {
        // 10137F80: more than a quarter away the body turns a quarter at 0.025 a tick, with the turn
        // on the spot as the replacing animation; the rest of the look it leaves to the spine.
        var source = Sequences();
        var core = default(ObjectCore);
        var state = CharacterState.Default;
        var animator = new CharacterAnimator();
        var input = new AnimationInput(1, Vector3.Zero, new Vector3(0, 0, look), Player: true);
        animator.Tick(source, ref core, ref state, input, server: true);
        Assert.Equal(MathF.Sign(look) * 0.025f, animator.BodyYaw, 5);
        Assert.Equal(turn, state.ReplacementAnimation);
        Assert.Equal(1, state.ReplacementTick);
        for (var tick = 2; tick <= 16; tick++)
        {
            animator.Tick(source, ref core, ref state, input with { Clock = tick }, server: true);
            Assert.Equal(MathF.Sign(look) * MathF.Min(tick * 0.025f, 0.25f), animator.BodyYaw, 5);
        }

        Assert.Equal(turn, state.ReplacementAnimation);

        // Crouched it turns without it.
        core.Flags = CharacterFlags.Crouching;
        state = CharacterState.Default;
        animator = new CharacterAnimator();
        for (var tick = 1; tick <= 10; tick++)
        {
            animator.Tick(source, ref core, ref state, input with { Clock = tick }, server: true);
        }

        Assert.Equal(MathF.Sign(look) * 0.25f, animator.BodyYaw, 5);
        Assert.Equal(0, state.ReplacementAnimation);
    }

    [Theory]
    [InlineData(0, 1f)]
    [InlineData(128, -1f)]
    public void MovingTheBodyTurnsToItsWayByATenthATick(int direction, float facing)
    {
        // Moving along +Y the body comes round to face +Y; with the move behind (backwards) away from it.
        var source = Sequences();
        var velocity = new Vector3(0, 5, 0);
        var core = default(ObjectCore);
        core.Velocity = velocity;
        var state = CharacterState.Default with { MoveDirection = (byte)direction };
        var animator = new CharacterAnimator();
        var input = new AnimationInput(1, velocity, Vector3.Zero, Player: true);
        animator.Tick(source, ref core, ref state, input, server: true);
        Assert.Equal(0.1f, MathF.Abs(animator.BodyYaw), 5);
        for (var tick = 2; tick <= 4; tick++)
        {
            animator.Tick(source, ref core, ref state, input with { Clock = tick }, server: true);
        }

        var body = EngineAngles.Matrix(new Vector3(0, 0, animator.BodyYaw));
        Assert.Equal(0, body.M11, 4);
        Assert.Equal(facing, body.M12, 4);
    }

    [Fact]
    public void TheBodysHeadingGoesToClientsInAWordOfTurns()
    {
        Assert.Equal(16384, CharacterAnimator.WordOf(0.25f));
        Assert.Equal(-6553, CharacterAnimator.WordOf(-0.1f));
        Assert.Equal(-0.5f, CharacterAnimator.HeadingOf(CharacterAnimator.WordOf(0.5f)));
    }

    [Fact]
    public void TheLayersRunFromTheOldestToTheNewestOfEachChannel()
    {
        // 10137C60: at rest four ticks, then walking two: in A the idle 1 under the walk 5 coming
        // in, in B the stance 0 under 5 from the waist. The first layer weighs 1, the newest gains
        // within the tick, weights are eased; times are the records' plus the fraction, 20 a second.
        var source = Sequences();
        var animator = RestThenWalk(source);
        var layers = new AnimationLayer[CharacterAnimator.MaxLayers];
        var count = animator.Layers(source, 0.5f, 0, 1, layers);
        Assert.Equal(4, count);
        var coming = CharacterAnimator.Smooth(0.35f + (0.5f * 0.35f));
        const float Time = (105 + 0.5f) * 0.05f;
        Layer(layers[0], source.Find(1), Time, 0, 1, 0);
        Layer(layers[1], source.Find(5), Time, 0, coming, 0);
        Layer(layers[2], source.Find(0), Time, CharacterAnimator.UpperBodyNode, 1, 1);
        Layer(layers[3], source.Find(5), Time, CharacterAnimator.UpperBodyNode, coming, 1);
    }

    [Fact]
    public void ALayersTimeIsScaledHeldOrTheLaddersHeight()
    {
        // ANIMTIMESCALE for a sequence that asks (0x100), its end held with 0x200, and on the
        // ladder the height, 27 units a second.
        var source = Sequences((1, 1, SequenceFlags.HoldEnd), (5, 1, SequenceFlags.ScaledTime));
        var layers = new AnimationLayer[CharacterAnimator.MaxLayers];
        RestThenWalk(source).Layers(source, 0.5f, 0, 2, layers);
        Assert.Equal(1, layers[0].Time);
        Assert.Equal((105 + 0.5f) * 0.05f * 2, layers[1].Time, 4);

        var climbing = Tick(source, 0, animationState: 4);
        climbing.Layers(source, 0.5f, 100, 1, layers);
        Assert.Equal(5100 / 27f, layers[0].Time, 3);
    }

    [Fact]
    public void TheHeadLooksWhereTheViewDoesAndTheChestHalfWay()
    {
        // 1013B170, look mode 0: the waist and the chest turn a quarter of the look's heading from
        // the body each, the neck and the head half of the rest each.
        var pose = new CharacterPose(Spine());
        var look = View(0.1f, 0.2f);
        pose.Evaluate(Sequences(), Facing(0.05f), default, CharacterState.Default, look, 0.5f);
        SameTurn(EngineAngles.Matrix(new Vector3(0, 0, 0.05f)), pose.Body);
        SameTurn(EngineAngles.Matrix(new Vector3(0, 0, 0.0875f)), pose.Pose.Matrices[9]);
        SameTurn(EngineAngles.Matrix(new Vector3(0, 0, 0.125f)), pose.Pose.Matrices[8]);
        SameTurn(look, pose.Pose.Matrices[11]);
    }

    [Fact]
    public void AimingTheChestTakesTheWholeLook()
    {
        // Look mode 1, bits 13–15 of channel B's animation (here the stance of group 20; animation 0
        // gives none, as in the original): the waist and the chest half of it each.
        var source = Sequences((20, 1, SequenceFlags.LookModeLow));
        var animator = new CharacterAnimator();
        var core = default(ObjectCore);
        core.Anim0 = 20 << 4;
        var state = CharacterState.Default;
        for (var tick = 1; tick <= 4; tick++)
        {
            animator.Tick(source, ref core, ref state, Still(tick), server: false);
        }

        Assert.Equal(1, animator.LookMode);
        Assert.Equal(0, animator.LookBlend);
        var pose = new CharacterPose(Spine());
        var look = View(0.1f, 0.2f);
        pose.Evaluate(source, animator, core, state, look, 0.5f);
        SameTurn(look, pose.Pose.Matrices[8]);
        SameTurn(look, pose.Pose.Matrices[11]);
    }

    [Fact]
    public void AnAimingItemInHandAimsWithTheChest()
    {
        // 10139C80: an item whose FLAGS hold `aiming` (cd+1956 & 0x20 — crossbows, staves) gives look
        // mode 1 whatever the animation says; a ladder still gives 2.
        var source = Sequences((20, 1, 0));
        var animator = new CharacterAnimator();
        var core = default(ObjectCore);
        core.Anim0 = 20 << 4;
        var state = CharacterState.Default with { WeaponFlags = CharacterItemFlags.Aiming };
        for (var tick = 1; tick <= 4; tick++)
        {
            animator.Tick(source, ref core, ref state, Still(tick), server: false);
        }

        Assert.Equal(1, animator.LookMode);
        state = state with { WeaponFlags = 0 };
        for (var tick = 5; tick <= 8; tick++)
        {
            animator.Tick(source, ref core, ref state, Still(tick), server: false);
        }

        Assert.Equal(0, animator.LookMode);
        state = state with { WeaponFlags = CharacterItemFlags.Aiming };
        CharacterStep.SetAnimationState(ref core, 4);
        animator.Tick(source, ref core, ref state, Still(9), server: false);
        Assert.Equal(2, animator.LookMode);
    }

    [Fact]
    public void ADyingBodyFacesAsItsObjectAndDoesNotLook()
    {
        var pose = new CharacterPose(Spine());
        var core = default(ObjectCore);
        CharacterStep.SetAnimationState(ref core, 6);
        pose.Evaluate(Sequences(), Facing(0.4f), core, CharacterState.Default, View(0.1f, 0.2f), 0.5f);
        SameTurn(EngineAngles.Matrix(new Vector3(0, 0, 0.2f)), pose.Pose.Matrices[11]);
    }

    [Theory]
    [InlineData(-1f, 0f)]
    [InlineData(1f, 0f)]
    [InlineData(0f, -1f)]
    [InlineData(0f, 1f)]
    [InlineData(-0.6f, -0.8f)]
    [InlineData(0.6f, 0.8f)]
    public void OnALadderTheBodyFacesTheWall(float x, float y)
    {
        var pose = new CharacterPose(Spine());
        var core = default(ObjectCore);
        CharacterStep.SetControlMode(ref core, ControlMode.Ladder);
        var state = CharacterState.Default with { LadderPlane = new Vector4(x, y, 0, 0) };
        pose.Evaluate(Sequences(), Facing(0.3f), core, state, Matrix4x4.Identity, 0.5f);
        Assert.Equal(-x, pose.Body.M11, 4);
        Assert.Equal(-y, pose.Body.M12, 4);
    }

    [Fact]
    public void BetweenTicksTheBodyTurnsTheShortWay()
    {
        var animator = new CharacterAnimator();
        animator.Receive(0.45f);
        animator.Receive(-0.45f);
        var pose = new CharacterPose(Spine());
        pose.Evaluate(Sequences(), animator, default, CharacterState.Default, Matrix4x4.Identity, 0.5f);
        Assert.Equal(-1, pose.Body.M11, 4);
        Assert.Equal(0, pose.Body.M12, 4);
    }

    [Fact]
    public void AnItemsGripIsAtItsAttachPoint()
    {
        var pose = new CharacterPose(Spine());
        pose.Evaluate(Sequences(), Facing(0.05f), default, CharacterState.Default, View(0.1f, 0.2f), 0.5f);
        var grip = new Vector3(1, 2, 3);
        var item = pose.ItemMatrix(8, 0, grip, 0.25f, 0.5f);
        Assert.NotNull(item);
        var point = Vector3.Transform(pose.Skeleton.AttachPoints[0], pose.Pose.Matrices[8]);
        Assert.True(Vector3.Distance(point, Vector3.Transform(grip, item.Value)) < 1e-3f);
        Assert.Null(pose.ItemMatrix(12, 0, grip, 0, 0));
    }

    [Fact]
    public void ForceAnimPlaysOnAndOnFromItsStartTime()
    {
        // 10139C00: FORCEANIM starts again whenever it has ended, FORCEANIMSTARTTIME into it (0.25 s,
        // 5 ticks), in the state of the dying and the forced; ended 18 ticks from its start.
        var world = World();
        var npc = Npc(world, "0,0,1", ("FORCEANIM", "animlist:3"), ("FORCEANIMSTARTTIME", "0.25"));
        world.Simulate();
        var first = npc.Core.AnimationTick;
        Assert.Equal(3, npc.Core.Anim2);
        Assert.Equal(6, CharacterStep.AnimationStateOf(npc.Core));
        for (var tick = 1; tick < 13; tick++)
        {
            world.Simulate();
            Assert.Equal(3, npc.Core.Anim2);
        }

        world.Simulate();
        Assert.Equal(0, npc.Core.Anim2);
        world.Simulate();
        Assert.Equal(3, npc.Core.Anim2);
        Assert.Equal(first + 14, npc.Core.AnimationTick);
        Assert.Equal(6, CharacterStep.AnimationStateOf(npc.Core));
    }

    [Fact]
    public void ADeathAnimationIsTheFifthAtRestAndOneOfTheFirstFourMoving()
    {
        // 1014FC80: DEATHANIMS, moving at 1 or more one of the first four at random; it holds.
        const string Deaths = "animlist:10, animlist:11, animlist:12, animlist:13, animlist:14";
        var world = World();
        var still = Npc(world, "0,0,1", ("DEATHANIMS", Deaths));
        var moving = Npc(world, "50,0,1", ("DEATHANIMS", Deaths));
        for (var tick = 0; tick < 10; tick++)
        {
            world.Simulate();
        }

        world.Send(still.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(1000, DamageType.None)));
        Assert.Equal(14, still.Core.Anim2);
        Assert.Equal(6, CharacterStep.AnimationStateOf(still.Core));
        world.Physics.SetVelocity(moving.Index, new Vector3(5, 0, 0));
        world.Send(moving.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(1000, DamageType.None)));
        Assert.InRange(moving.Core.Anim2, 10, 13);
        for (var tick = 0; tick < 30; tick++)
        {
            world.Simulate();
        }

        Assert.Equal(14, still.Core.Anim2);
    }

    [Theory]
    [InlineData("", 17)]
    [InlineData("0.5", 10)]
    public void ASpawnAnimationHoldsTheCharacterStill(string duration, int ticks)
    {
        // 101462A0: SPAWN_ANIM on the whole body, immobile for SPAWN_DURATION or the animation less 1/7 s.
        var world = World();
        (string, string)[] keys = duration.Length == 0 ? [("SPAWN_ANIM", "animlist:2")] : [("SPAWN_ANIM", "animlist:2"), ("SPAWN_DURATION", duration)];
        var npc = Npc(world, "0,0,1", keys);
        const ObjectFlags Held = CharacterFlags.Immobile | CharacterFlags.Hidden;
        Assert.Equal(2, npc.Core.Anim2);
        Assert.Equal(Held, npc.Core.Flags & Held);
        for (var tick = 1; tick < ticks; tick++)
        {
            world.Simulate();
        }

        Assert.Equal(Held, npc.Core.Flags & Held);
        world.Simulate();
        Assert.Equal(ObjectFlags.None, npc.Core.Flags & Held);
    }

    [Fact]
    public void TheWeaponAndTheShieldComeFromTheRpgObject()
    {
        // 100CEF30, 1014B050: the first item with a model of inventory 0 and the first shield; the
        // weapon's ANIMTIMESCALE and ANIM_STANCE, the group of the walks.
        var world = World(
            TestWorld.Node("WEAPON_SWORD", ("RPGCLASS", "melee"), ("MODEL", @"weapons\sword"), ("ITEMTYPE", "0"), ("ATTACHROTTRACK", "12"), ("ATTACHPOINT", "1"), ("ATTACHANGLES", "0,0.25,0.5"), ("ANIMTIMESCALE", "1.5"), ("ANIM_STANCE", "20"), ("SOUND_ANIM1", "swing01")),
            TestWorld.Node("SHIELD_WOOD", ("MODEL", @"shields\wood"), ("ITEMTYPE", "256"), ("RPGCLASS", "shield"), ("ATTACHROTTRACK", "13"), ("ATTACHPOINT", "2")),
            TestWorld.Node("SPELL_FIRE", ("RPGCLASS", "summon"), ("ITEMTYPE", "0")));
        var keys = Keys("0,0,1");
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_HEALTH", "50"), ("SPELL_FIRE", ""), ("ITEM0", "Shield_Wood"), ("WEAPON_SWORD", ""));
        rpg.Value = "char";
        keys.Add(rpg);
        var npc = (CharacterObject)world[world.Create(keys)]!;
        var state = npc.State;
        Assert.Equal(world.Resources.Model(@"weapons\sword"), state.WeaponModel);
        Assert.Equal(12, state.WeaponNode);
        Assert.Equal(1, state.WeaponPoint);
        Assert.Equal(0.25f, state.WeaponTurnsY);
        Assert.Equal(0.5f, state.WeaponTurnsZ);
        Assert.Equal(1.5f, state.AnimationTimeScale);
        Assert.Equal(world.SoundNumber("swing01"), state.WeaponSound1);
        Assert.Equal(0, state.WeaponSound2);
        Assert.Equal(world.Resources.Model(@"shields\wood"), state.ShieldModel);
        Assert.Equal(13, state.ShieldNode);
        Assert.Equal(2, state.ShieldPoint);
        Assert.Equal(50, state.Health);
        Assert.Equal(20, (ushort)npc.Core.Anim0 >> 4);
        Assert.Equal(13, world.Send(npc.Index, new ObjectMessage(GameMessages.CharacterAnimation, 2, 3)));
        Assert.Equal(2, npc.Core.Anim2);
        Assert.Equal(13, npc.Rpg.Attribute("wait").Current);
        world.Simulate();
        Assert.Equal(21, npc.Animator.Walk);
    }

    // One tick of a new animator on a client: a player moving along +X, SPEED_FORWARD 8, the full
    // body animation (if any) started 5 ticks before.
    private static CharacterAnimator Tick(IAnimationSource source, float speed, int direction = 0, int animationState = 0, ObjectFlags flags = ObjectFlags.None, int group = 0, short fullBody = 0, bool player = true)
    {
        var core = default(ObjectCore);
        core.Flags = flags;
        core.Anim0 = (short)((group << 4) | animationState);
        core.Anim2 = fullBody;
        core.AnimationTick = Clock - 5;
        var state = CharacterState.Default with { SpeedForward = 8, MoveDirection = (byte)direction };
        var animator = new CharacterAnimator();
        animator.Tick(source, ref core, ref state, new AnimationInput(Clock, new Vector3(speed, 0, 0), Vector3.Zero, player), server: false);
        return animator;
    }

    // A client's animator at rest from 100 to 103, walking at 3 at 104 and 105.
    private static CharacterAnimator RestThenWalk(IAnimationSource source)
    {
        var animator = new CharacterAnimator();
        var core = default(ObjectCore);
        var state = CharacterState.Default with { SpeedForward = 8 };
        for (var clock = 100; clock < 106; clock++)
        {
            var velocity = new Vector3(clock < 104 ? 0 : 3, 0, 0);
            animator.Tick(source, ref core, ref state, new AnimationInput(clock, velocity, Vector3.Zero, Player: true), server: false);
        }

        return animator;
    }

    // A tick at rest, looking along +X.
    private static AnimationInput Still(int clock) => new(clock, Vector3.Zero, Vector3.Zero, Player: true);

    // An animator whose body has faced the heading for a tick.
    private static CharacterAnimator Facing(float heading)
    {
        var animator = new CharacterAnimator();
        animator.Receive(heading);
        animator.Receive(heading);
        return animator;
    }

    // An object's matrix looking at the pitch and the heading, somewhere in the world.
    private static Matrix4x4 View(float pitch, float heading)
    {
        var matrix = EngineAngles.Matrix(new Vector3(0, pitch, heading));
        matrix.Translation = new Vector3(5, 6, 7);
        return matrix;
    }

    private static void SameTurn(in Matrix4x4 expected, in Matrix4x4 actual)
    {
        float[] want = [expected.M11, expected.M12, expected.M13, expected.M21, expected.M22, expected.M23, expected.M31, expected.M32, expected.M33];
        float[] have = [actual.M11, actual.M12, actual.M13, actual.M21, actual.M22, actual.M23, actual.M31, actual.M32, actual.M33];
        for (var i = 0; i < want.Length; i++)
        {
            Assert.True(MathF.Abs(want[i] - have[i]) < 1e-4f, $"{expected} != {actual}");
        }
    }

    private static void Layer(in AnimationLayer layer, AnimationSequence? sequence, float time, int node, float weight, int flags)
    {
        Assert.Same(sequence, layer.Sequence);
        Assert.Equal(time, layer.Time, 4);
        Assert.Equal(node, layer.Node);
        Assert.Equal(weight, layer.Weight, 5);
        Assert.Equal((AnimationLayerFlags)flags, layer.Flags);
    }

    private static IEnumerable<int> Animations(AnimationChannel channel) => channel.Records.ToArray().Select(record => record.Animation);

    // A spine up from the root: the waist 9, the chest 8, the neck 10 and the head 11 one over the
    // other; nodes 1 to 7 hang from the root; one attach point at the chest.
    private static Skeleton Spine()
    {
        var nodes = new SkeletonNode[12];
        nodes[0] = new SkeletonNode(Vector3.Zero, 0, 8, -1, 0, 0);
        for (var i = 1; i <= 7; i++)
        {
            nodes[i] = new SkeletonNode(Vector3.Zero, 0, 0, 0, -1, -1);
        }

        nodes[9] = new SkeletonNode(new Vector3(0, 0, 40), 8, 1, 0, -1, -1);
        nodes[8] = new SkeletonNode(new Vector3(0, 0, 50), 9, 1, 9, -1, -1);
        nodes[10] = new SkeletonNode(new Vector3(0, 0, 60), 10, 1, 8, -1, -1);
        nodes[11] = new SkeletonNode(new Vector3(0, 0, 65), 0, 0, 10, -1, -1);
        return new Skeleton(nodes, [1, 2, 3, 4, 5, 6, 7, 9, 8, 10, 11], [new Vector3(10, 0, 50)]);
    }

    // A second's sequence of its own for each number up to 255 (the swimming, ladder and blocking
    // ones among them); the given ones of their own length and flags.
    private static TestSource Sequences(params (int Number, float Seconds, SequenceFlags Flags)[] special)
    {
        var sequences = new byte[256][];
        for (var number = 0; number < sequences.Length; number++)
        {
            sequences[number] = Sequence(1);
        }

        foreach (var (number, seconds, flags) in special)
        {
            sequences[number] = Sequence(seconds, flags);
        }

        var set = Set(sequences);
        return new TestSource(Enumerable.Range(0, sequences.Length).ToDictionary(number => number, number => set.Sequences[number]));
    }

    private static byte[] Sequence(float seconds, SequenceFlags flags = SequenceFlags.None) =>
        AnimationBuilder.Sequence((int)flags, 0, 0, new TestKey(seconds, [Quaternion.Identity], [Vector3.Zero]));

    private static AnimationSet Set(byte[][] sequences)
    {
        using var file = DataFile.Read(new MemoryStream(AnimationBuilder.Set(sequences)));
        return AnimationSet.Read(file);
    }

    // The room of the character tests with an animation list Anim_Test of 30 cells, cell N
    // sequence N of Test.xsa, and the RPG templates given.
    private static ServerWorld World(params RegistryNode[] rpgTemplates)
    {
        var files = new ResourceManager(Path.Combine(Path.GetTempPath(), "reclave-no-install"),
            TemplateLibrary.FromNodes([TestWorld.Node("Projectile", ("CLASSNAME", "Projectile"), ("VELOCITY", "10"))]),
            TemplateLibrary.FromNodes(rpgTemplates));
        files.AddWorld("Physics.xw", TestBsp.Level(100, 200, []));
        var sequences = new byte[30][];
        var list = new RegistryNode("ANIMLIST", "");
        for (var number = 0; number < sequences.Length; number++)
        {
            sequences[number] = Sequence(1);
            list.Add(new RegistryNode($"Cell{number}", $"Test:{number}"));
        }

        files.AddAnimationSet("Test", Set(sequences));
        files.AddAnimationList("Anim_Test", AnimationList.Merge("Anim_Test", ["Anim_Test"], [list]));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        return world;
    }

    // An NPC of Anim_Test, awake from the start.
    private static CharacterObject Npc(ServerWorld world, string origin, params (string Key, string Value)[] keys) =>
        (CharacterObject)world[world.Create(Keys(origin, keys))]!;

    private static RegistryNode Keys(string origin, params (string Key, string Value)[] keys) =>
        TestWorld.Node("character", [("CLASSNAME", "Character"), ("ORIGIN", origin), ("PHYS_WIDTH", "13"), ("AI_ACTIVATED", "1"), ("ANIMLIST", "Anim_Test"), .. keys]);

    // Sequences by number.
    private sealed class TestSource(Dictionary<int, AnimationSequence> sequences) : IAnimationSource
    {
        public AnimationSequence? Find(int animation) => sequences.GetValueOrDefault(animation);

        public TestSource Without(int animation) => new(sequences.Where(pair => pair.Key != animation).ToDictionary());
    }
}
