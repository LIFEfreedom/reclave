using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AiTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InitializationAndCoreTypeKeepExplicitKeys(bool reversed)
    {
        var world = PhysicsTests.Level([]);
        (string Key, string Value)[] values = [("AI_ACTIVATIONRANGE", "17"), ("AI_DEFAULTHEADING", "90"),
            ("AI_USERANGED", "123"), ("AI_ACTIVATIONTIME", "2"), ("AI_MAXSPEED", "13"),
            ("AI_BEHAVIOUR", "Lead"), ("AI_PATH", "route"), ("AI_LEADER", "friend"), ("AI_TYPE", "Wraith")];
        if (reversed) { Array.Reverse(values); }
        var keys = TestWorld.Node("npc", [("CLASSNAME", "Character"), ("ORIGIN", "0,0,1"), .. values]);
        var npc = Assert.IsType<CharacterObject>(world[world.Create(keys)]);
        npc.Ai.Initialize(8);
        npc.Ai.Initialize(6);
        Assert.Equal(17, npc.ActivationRange);
        Assert.Equal(0.25f, npc.Ai.DefaultHeading);
        Assert.Equal(123, npc.Ai.UseRanged);
        Assert.Equal(40, npc.Ai.ActivationTicks);
        Assert.Equal(13, npc.Ai.MaxSpeed);
        Assert.Equal("WRAITH", npc.Ai.CoreType);
        Assert.Equal(AiBehaviourKind.Lead, npc.Ai.Behaviour);
        Assert.Equal(74, (int)npc.Ai.Behaviour);
        Assert.Equal("route", npc.Ai.Path);
        Assert.Equal("friend", npc.Ai.Leader);
    }

    [Fact]
    public void DefaultsFollowPerceptionAndCharacterSpeedWhileGuardKeepsLeader()
    {
        var config = new AiConfiguration();
        config.Evaluate("AI_SIGHTRANGE", "2048");
        config.Evaluate("AI_BEHAVIOUR", "Guard");
        config.Evaluate("AI_LEADER", "named_ally");
        config.Evaluate("AI_REACTION", "0.175");
        config.Initialize(6);
        Assert.Equal(2048, config.ActivationRange);
        Assert.Equal(6, config.IdleSpeed);
        Assert.Equal(6, config.EvadeSpeed);
        Assert.Equal(6, config.MaxSpeed);
        Assert.Null(config.DefaultHeading);
        Assert.Equal(AiBehaviourKind.Guard, config.Behaviour);
        Assert.Equal("named_ally", config.Leader);
        Assert.Equal(7, config.ReactionTicks);
    }

    [Fact]
    public void CorrectEventKeepsCacheEqualToStoredKey()
    {
        // ReviewV3 #179: кэш Skill равен разбору текущего значения ключа, а не исправления.
        var config = new AiConfiguration();
        config.Evaluate("AI_SKILL", "10");
        config.CorrectEvent("AI_SKILL", "10", "90");
        Assert.Equal(90, config.Skill);
        Assert.Equal("90", config.Keys["AI_SKILL"]);
        var stale = new AiConfiguration();
        stale.Evaluate("AI_SKILL", "50");
        stale.CorrectEvent("AI_SKILL", "10", "90");
        Assert.Equal(50, stale.Skill);
        Assert.Equal("50", stale.Keys["AI_SKILL"]);
    }

    [Fact]
    public void AwarenessImpulseWidensSleepCheckRange()
    {
        var config = new AiConfiguration();
        config.Initialize(8);
        Assert.Equal(1024, config.ActivationRange);
        config.Evaluate("AI_AWARENESS", "16000");
        Assert.Equal(16000, config.Awareness);
        Assert.Equal(16000, config.ActivationRange);
    }

    [Fact]
    public void ExplicitActivationRangeSurvivesAwarenessImpulse()
    {
        var config = new AiConfiguration();
        config.Evaluate("AI_ACTIVATIONRANGE", "200");
        config.Initialize(8);
        config.Evaluate("AI_AWARENESS", "16000");
        Assert.Equal(200, config.ActivationRange);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(260, 255)]
    public void RankUsesOriginalClamp(int input, int expected)
    {
        var config = new AiConfiguration();
        config.Evaluate("AI_RANK", input.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(expected, config.Rank);
    }

    [Theory]
    [InlineData("-1", 0)]
    [InlineData("0x32", 50)]
    [InlineData("999", 100)]
    public void PerceptionUsesIntegerKeysAndOriginalClamp(string input, int expected)
    {
        var config = new AiConfiguration();
        config.Evaluate("AI_SIGHT", input); config.Evaluate("AI_HEARING", input);
        Assert.Equal(expected, config.Sight); Assert.Equal(expected, config.Hearing);
    }

    [Fact]
    public void SpecialKeysAndImmunityAreKeptWithoutInventingTheirActions()
    {
        var world = PhysicsTests.Level([]);
        var npc = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("npc",
            ("CLASSNAME", "Character"), ("AI_TYPE", "Dragon"), ("AI_MAXTURN", "225"), ("AI_ONSTART_IMMUNE", "0")))]);
        Assert.True(npc.IsImmune);
        Assert.Equal("0", npc.Ai.Keys["AI_ONSTART_IMMUNE"]);
        Assert.Equal("225", npc.Ai.Keys["AI_MAXTURN"]);
        Assert.Equal("DRAGON", npc.Ai.CoreType);
        Assert.False(npc.Ai.Evaluate("TEAM", "1"));
    }

    [Fact]
    public void DevicePriorityAndFrameOrderPreserveNpcSpeed()
    {
        var devices = new AiDevices();
        devices.BeginTick();
        Assert.True(devices.Look(0.125f, 0.75f));
        Assert.False(devices.Look(0, 0));
        Assert.True(devices.Move(new Vector3(2.5f, -1.5f, 0)));
        Assert.False(devices.Move(Vector3.Zero));
        Assert.True(devices.Jump());
        Assert.True(devices.Stance(true));
        Assert.True(devices.Item(0, ControlRecord.Command(ControlCommands.Weapon, [3]), true));
        Assert.True(devices.Item(1, ControlRecord.Command(ControlCommands.NextItem), true));
        var frame = devices.BuildFrame();
        Assert.Equal([ControlType.Look, ControlType.Look, ControlType.Move, ControlType.Command, ControlType.Command, ControlType.Buttons], frame.Records.Select(r => r.Type));
        Assert.All(frame.Records, r => Assert.Equal(1, r.Time));
        Assert.Equal(49152, frame.Records.Where(r => r.Type == ControlType.Look).Sum(r => r.Int16(4)));
        Assert.Equal(8192, frame.Records.Where(r => r.Type == ControlType.Look).Sum(r => r.Int16(2)));
        Assert.Equal(new Vector3(640, -384, 0), frame[2].Int16Vector);
        Assert.Equal(ControlButtons.Jump | ControlButtons.Crouch | ControlButtons.Attack | ControlButtons.Attack2, (ControlButtons)frame[^1].UInt32(0));
        Assert.Equal(new Vector3(256, -256, 0), ControlRecord.Move(new Vector3(2.5f, -1.5f, 0)).Int16Vector);
    }

    [Fact]
    public void HeldDevicesExpireAndTransientButtonsClear()
    {
        var devices = new AiDevices();
        devices.BeginTick();
        devices.Jump(); devices.Stance(true, 2); devices.PlaySound(4, 2); devices.PlayAnimation(9, 2);
        devices.Item(0, null, true, 2);
        devices.BuildFrame();
        devices.BeginTick();
        Assert.False(devices.PlaySound(5));
        Assert.False(devices.PlayAnimation(10));
        Assert.False(devices.Item(0, null, false));
        Assert.Equal(ControlButtons.Crouch | ControlButtons.Attack, (ControlButtons)devices.BuildFrame()[^1].UInt32(0));
        Assert.Equal(4, devices.Sound); Assert.Equal(9, devices.Animation);
        devices.BeginTick();
        Assert.Equal(ControlButtons.None, (ControlButtons)devices.BuildFrame()[^1].UInt32(0));
        Assert.Null(devices.Sound); Assert.Null(devices.Animation);
        Assert.True(devices.PlaySound(5));
        devices.Reset(); Assert.Null(devices.Sound);
    }

    [Theory]
    [InlineData(0.5f)]
    [InlineData(-0.5f)]
    [InlineData(0.75f)]
    [InlineData(-0.75f)]
    public void LargeTurnKeepsItsSignAndDoesNotAddPhysicsTime(float turn)
    {
        var a = StepFrame(turn);
        var b = StepFrame(0.125f);
        Assert.Equal(b.Position.Z, a.Position.Z);
        Assert.Equal(b.Velocity.Z, a.Velocity.Z);
        Assert.NotEqual(-1, a.Velocity.Z);
        var expected = (turn + 2) % 1;
        Assert.InRange(MathF.Abs(a.Heading - expected), 0, 0.0001f);

        static (Vector3 Position, Vector3 Velocity, float Heading) StepFrame(float yaw)
        {
            var world = PhysicsTests.Level([]);
            var npc = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("npc", ("CLASSNAME", "Character"), ("PHYS_WIDTH", "13"), ("ORIGIN", "0,0,80")))]);
            var motion = npc.Motion;
            npc.State.Options |= CharacterOptions.RawInput;
            npc.Core.Velocity = new Vector3(0, 0, -1);
            var devices = new AiDevices(); devices.BeginTick(); devices.Look(0, yaw);
            Assert.True(CharacterStep.Refresh(new ServerCharacterSide(world), npc.Index, ref npc.State, ref motion, devices.BuildFrame(), false));
            return (world.WorldMatrix(npc.Index).Translation, npc.Core.Velocity, motion.Angles.Z);
        }
    }

    [Fact]
    public void RawNpcSpeedReachesSharedPhysicsAboveBaseSpeed()
    {
        var normal = Travel(1);
        var fast = Travel(2.5f);
        Assert.True(normal.Distance > 0, $"normal={normal}, fast={fast}");
        Assert.True(fast.Distance > normal.Distance * 2, $"normal={normal}, fast={fast}");
        Assert.True(fast.Velocity > normal.Velocity * 2, $"normal={normal}, fast={fast}");

        static (float Distance, float Velocity) Travel(float speed)
        {
            var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
            var npc = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("npc",
                ("CLASSNAME", "Character"), ("PHYS_WIDTH", "13"), ("ORIGIN", "0,0,80"), ("PHYS_NOGRAVITY", "1")))]);
            npc.State.Options |= CharacterOptions.RawInput;
            var motion = npc.Motion;
            var devices = new AiDevices();
            for (var tick = 0; tick < 10; tick++)
            {
                devices.BeginTick(); devices.Move(new Vector3(speed, 0, 0));
                Assert.True(CharacterStep.Refresh(new ServerCharacterSide(world), npc.Index, ref npc.State, ref motion, devices.BuildFrame(), false));
            }
            var position = world.WorldMatrix(npc.Index).Translation;
            return (new Vector2(position.X, position.Y).Length(), new Vector2(npc.Core.Velocity.X, npc.Core.Velocity.Y).Length());
        }
    }

    [Fact]
    public void ExplicitStopReplacesThePreviousTickMovement()
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
        var npc = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("npc",
            ("CLASSNAME", "Character"), ("ORIGIN", "0,0,80"), ("PHYS_NOGRAVITY", "1")))]);
        npc.State.Options |= CharacterOptions.RawInput;
        var motion = npc.Motion;
        var side = new ServerCharacterSide(world);
        var devices = new AiDevices(); devices.BeginTick(); devices.Move(new Vector3(2.5f, 0, 0));
        Assert.True(CharacterStep.Refresh(side, npc.Index, ref npc.State, ref motion, devices.BuildFrame(), false));
        Assert.Equal(2.5f, npc.State.Move.X);
        var moving = npc.Core.Velocity.Length();
        Assert.True(moving > 0);
        devices.BeginTick(); Assert.True(devices.Move(Vector3.Zero));
        Assert.True(CharacterStep.Refresh(side, npc.Index, ref npc.State, ref motion, devices.BuildFrame(), false));
        Assert.Equal(Vector3.Zero, npc.State.Move);
        Assert.True(npc.Core.Velocity.Length() < moving);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlayerMoveIsClampedEvenWithRawInput(bool raw)
    {
        var world = PhysicsTests.Level([]);
        var player = world.AddPlayer(0);
        var npc = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("player",
            ("CLASSNAME", "Character"), ("ORIGIN", "0,0,1")), parameters: [player.Slot])]);
        if (raw) { npc.State.Options |= CharacterOptions.RawInput; }
        var motion = npc.Motion;
        Assert.True(CharacterStep.ApplyRecord(new ServerCharacterSide(world), npc.Index, ref npc.State, ref motion,
            ControlRecord.Move(640, -384, 0)));
        Assert.Equal(new Vector3(1, -1, 0), npc.State.Move);
    }

    [Fact]
    public void UnrepresentableCommandsFailExplicitly()
    {
        var devices = new AiDevices(); devices.BeginTick(); devices.Look(0, 100);
        Assert.Throws<InvalidOperationException>(() => devices.BuildFrame());
        devices.Reset(); Assert.Throws<ArgumentOutOfRangeException>(() => devices.Move(new Vector3(float.NaN, 0, 0)));
        devices.Move(new Vector3(128, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => devices.BuildFrame());
    }
}
