using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Tests;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Game.Server.Navigation;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AiParityTests
{
    [Fact]
    public void SceneScriptOnlyDoesNotDisableCombatAfterWorldChange()
    {
        var world = Room(); var intro = Npc(world, "intro", "0,0,1");
        world.Send(intro.Index, new ObjectMessage(0x1008));
        Assert.True(AiWorld.Of(world).ScriptOnly);
        world.Simulate(); Assert.True(AiWorld.Of(world).ScriptOnly);
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        Assert.False(AiWorld.Of(world).ScriptOnly);
        var npc = Npc(world, "npc", "0,0,1"); var enemy = Npc(world, "enemy", "60,0,1", 1);
        var attacks = 0;
        for (var i = 0; i < 120; i++)
        {
            Spot(npc, enemy); world.Simulate();
            if ((npc.State.Buttons & ControlButtons.Attack) != 0) { attacks++; }
        }
        Assert.True(attacks > 0);
        world.Send(npc.Index, new ObjectMessage(0x1008));
        world.Simulate(); Assert.True(AiWorld.Of(world).ScriptOnly);
        world.Send(npc.Index, new ObjectMessage(0x1009));
        Assert.False(AiWorld.Of(world).ScriptOnly);
        Assert.Equal(ObjectFlags.None, npc.Core.Flags & (CharacterFlags.Immobile | CharacterFlags.Hidden | CharacterFlags.CutsceneCamera));
    }

    [Fact]
    public void ACharacterPlacedFacingStraightDownHasAHeadingAndItsMindRuns()
    {
        // ReviewV11 W11-1: FallingPrincess of Ark_Moor_L, whose X axis is vertical. Its yaw was 0/0, and
        // the AI that looks where the character was placed ended the game two minutes into the last fight.
        var world = Room();
        var node = TestWorld.Node("npc", ("CLASSNAME", "Character"), ("TARGETNAME", "princess"), ("ORIGIN", "0,0,1"),
            ("ANGLES", "-270,-90,0"), ("AI_ACTIVATED", "1"), ("AI_BEHAVIOUR", "Hold"), ("PHYS_NOGRAVITY", "1"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_WAIT", "0")); rpg.Value = "char"; node.Add(rpg);
        var princess = Assert.IsType<CharacterObject>(world[world.Create(node)]);
        var axis = world.WorldMatrix(princess.Index);
        Assert.Equal((0f, 0f), (axis.M11, axis.M12));
        for (var i = 0; i < 40; i++) { world.Simulate(); Assert.True(float.IsFinite(princess.Motion.Look.Z)); }
    }

    private static ServerWorld Room(bool navigation = false, int width = 1000, bool blocked = false)
    {
        var weapon = TestWorld.Node("weapon_sword", ("RPGCLASS", "melee"), ("AI_TYPE", "MELEE_SWORD"), ("ITEMTYPE", "5"));
        var bow = TestWorld.Node("weapon_bow", ("RPGCLASS", "bow"), ("AI_TYPE", "RANGED_BOW"), ("ITEMTYPE", "20"));
        var files = TestWorld.Files(TemplateLibrary.FromNodes([weapon, bow]));
        files.AddWorld("Physics.xw", navigation ? TestBsp.NavigableLevel(1000, 300,
            NavigationBuilder.Grid(c => blocked || c.Z == 0 ? (byte)0 : (byte)1, 4, new(-1024, -256, 0))) : TestBsp.Level(width, 300, []));
        var world = new ServerWorld(TestWorld.ServerClasses(), files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        return world;
    }
    private static CharacterObject Npc(ServerWorld world, string name, string origin, int team = 0, bool always = true)
    {
        var node = TestWorld.Node("npc", ("CLASSNAME", "Character"), ("TARGETNAME", name), ("ORIGIN", origin),
            ("TEAM", team.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("AI_ACTIVATED", always ? "1" : "0"),
            ("AI_BEHAVIOUR", "Hold"), ("AI_PERSONALITY", "Berserker"), ("AI_REACTION", "0"), ("PHYS_NOGRAVITY", "1"));
        var rpg = TestWorld.Node("RPGOBJECT", ("WEAPON_SWORD", ""), ("ATTRIB_WAIT", "0")); rpg.Value = "char"; node.Add(rpg);
        return Assert.IsType<CharacterObject>(world[world.Create(node)]);
    }
    private static void Call(AiCore core, string method, params object[] arguments)
        => typeof(AiCore).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(core, arguments);
    private static T Field<T>(AiCore core, string name)
        => (T)typeof(AiCore).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(core)!;
    private static void SetField(AiCore core, string name, object value)
        => typeof(AiCore).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(core, value);
    private static void Place(CharacterObject npc, float x, float y = 0, float z = 1)
        => npc.World.Physics.Arrange(npc.Index, Matrix4x4.CreateTranslation(x, y, z), default);
    private static void Spot(CharacterObject observer, CharacterObject enemy)
        => observer.Brain.Knowledge.Entry(enemy).Set(AiFact.Spotted | AiFact.Detected | AiFact.SpotsUs, true);

    [Fact]
    public void EngageKeepsReachableTargetThenReconsidersAfterTenOutOfRangeUpdatesAndImmediatelyOnDeath()
    {
        var world = Room(); var npc = Npc(world, "npc", "0,0,1");
        var first = Npc(world, "first", "60,0,1", 1); var second = Npc(world, "second", "160,0,1", 1);
        AiWorld.Of(world).MoveEnabled = false;
        world.Simulate(); Spot(npc, first); Spot(npc, second);
        world.Simulate(); Assert.Equal(world.Reference(first.Index), npc.Brain.EngageTarget);
        Place(second, 40);
        for (var i = 0; i < 15; i++) { world.Simulate(); Assert.Equal(world.Reference(first.Index), npc.Brain.EngageTarget); }
        Assert.Equal(world.Reference(first.Index), npc.Brain.Target);
        Place(first, 400);
        Assert.NotNull(npc.Brain.Weapon); Assert.False(npc.Brain.Weapon.InRange(first));
        for (var i = 0; i < 9; i++) { world.Simulate(); Assert.Equal(world.Reference(first.Index), npc.Brain.EngageTarget); }
        world.Simulate(); Assert.True(npc.Brain.EngageTarget == world.Reference(second.Index),
            $"target={npc.Brain.Target}, engage={npc.Brain.EngageTarget}, updates={Field<int>(npc.Brain, PrivateMembers.AiCore.TargetUpdates)}, tick={npc.Brain.Tick}, script={npc.Brain.ScriptBusy}, weapon={npc.Brain.Weapon?.Class}, lod={npc.Brain.Lod}");
        world.Destroy(second.Index); world.Simulate(); Assert.Equal(world.Reference(first.Index), npc.Brain.EngageTarget);
    }

    [Fact]
    public void ForcedTargetAndForgottenKnowledgeDoNotReuseDestroyedGeneration()
    {
        var world = Room(); var npc = Npc(world, "npc", "0,0,1");
        var first = Npc(world, "forced", "200,0,1", 1); var second = Npc(world, "second", "60,0,1", 1);
        AiWorld.Of(world).MoveEnabled = false; world.Simulate();
        npc.Brain.SetBehaviour(AiBehaviourKind.Engage, "forced"); Spot(npc, second);
        for (var i = 0; i < 12; i++) { world.Simulate(); Assert.Equal(world.Reference(first.Index), npc.Brain.EngageTarget); }
        var old = npc.Brain.EngageTarget; world.Destroy(first.Index);
        var replacement = Npc(world, "replacement", "300,0,1", 0);
        world.Simulate(); Assert.NotEqual(old, world.Reference(replacement.Index));
        Assert.Equal(world.Reference(second.Index), npc.Brain.EngageTarget);
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 37));
        Assert.Equal(ObjectReference.None, npc.Brain.EngageTarget);
    }

    [Fact]
    public void PursuitRetainsItsPointUntilTheOriginalRefreshBoundary()
    {
        var world = Room(true); var npc = Npc(world, "npc", "0,0,1"); var enemy = Npc(world, "enemy", "800,0,1", 1);
        AiWorld.Of(world).MoveEnabled = false; world.Simulate();
        npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Pursue, enemy);
        var point = npc.Brain.Goal; var request = Field<PathRequest>(npc.Brain, PrivateMembers.AiCore.Request);
        Place(enemy, 840);
        for (var i = 0; i < 5; i++)
        { npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Pursue, enemy); Assert.Equal(point, npc.Brain.Goal); Assert.Same(request, Field<PathRequest>(npc.Brain, PrivateMembers.AiCore.Request)); }
        Place(enemy, 600, 150);
        while (npc.Brain.Tick % 50 != 0) { world.Simulate(); }
        npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Pursue, enemy);
        Assert.NotEqual(point, npc.Brain.Goal);
        var newPoint = npc.Brain.Goal; Place(npc, newPoint.X - 50, newPoint.Y); Place(enemy, 800, 100);
        npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Pursue, enemy);
        Assert.NotEqual(newPoint, npc.Brain.Goal);
    }

    [Fact]
    public void DeniedPursuitStillWaitsSwitchesWeaponAndActivatesThree()
    {
        var world = Room(); var npc = Npc(world, "npc", "0,0,1", always: false); var enemy = Npc(world, "enemy", "400,0,1", 1);
        npc.Brain.Wake(); world.Simulate(); npc.Ai.Evaluate("AI_USEFLAGS", "switchweapon");
        npc.Rpg.GiveItem(Assert.IsAssignableFrom<RpgWeapon>(new RpgFactory(world.Files.RpgTemplates).Create("weapon_bow")));
        npc.Brain.RefreshWeapons(); Assert.True(npc.Brain.Weapon!.Melee);
        AiWorld.Of(world).Configure("AI_NUMPURSUITS", "0");
        npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Pursue, enemy);
        Assert.Equal(3, npc.Brain.Activation); Assert.False(npc.Brain.Devices.MoveFree);
        Assert.Equal(-6, npc.Brain.PathState);
        var command = Assert.Single(npc.Brain.Devices.BuildFrame().Records, r => r.Type == ControlType.Command);
        Assert.Equal(ControlCommands.Weapon, command[0]); Assert.Equal(20, command[1]);
    }

    [Fact]
    public void WakeThreePreservesDeadlineTwoRefreshesItAndFourIsPermanent()
    {
        var world = Room(); var npc = Npc(world, "npc", "0,0,1", always: false);
        npc.Brain.Wake(3); var activationTick = Field<int>(npc.Brain, PrivateMembers.AiCore.ActivationTick);
        for (var i = 0; i < 6; i++) { world.Simulate(); npc.Brain.Wake(3); }
        Assert.Equal(activationTick, Field<int>(npc.Brain, PrivateMembers.AiCore.ActivationTick));
        npc.Brain.Wake(2); Assert.Equal(world.Tick, Field<int>(npc.Brain, PrivateMembers.AiCore.ActivationTick));
        world.Simulate(); npc.Brain.Wake(3); Assert.Equal(world.Tick, Field<int>(npc.Brain, PrivateMembers.AiCore.ActivationTick));
        npc.Brain.Wake(4); var permanentTick = Field<int>(npc.Brain, PrivateMembers.AiCore.ActivationTick);
        world.Simulate(); npc.Brain.Wake(2);
        Assert.Equal(4, npc.Brain.Activation); Assert.Equal(permanentTick, Field<int>(npc.Brain, PrivateMembers.AiCore.ActivationTick));
    }

    [Fact]
    public void ScriptObjectOrderUsesBaseSpeedAndReleaseRestoresAiLimit()
    {
        var world = Room(true); var npc = Npc(world, "npc", "0,0,1"); var goal = Npc(world, "goal", "500,0,1");
        npc.Ai.Evaluate("AI_MAXSPEED", "3"); world.Simulate();
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 28, Data: goal.Name));
        world.Simulate(); Assert.True(npc.Brain.ScriptBusy); Assert.True(npc.State.Move.X > .9f);
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 0));
        npc.Brain.Devices.BeginTick(); npc.Brain.MoveTowards(new(500, 0, 1), -1);
        Assert.Equal(3f, Field<float>(npc.Brain, PrivateMembers.AiCore.PreviousSpeed));
    }

    [Theory]
    [InlineData(1, 8f, false)] [InlineData(2, 8f, true)] [InlineData(3, 8f, false)] [InlineData(4, 1.6f, false)]
    public void PathModesUseHorizontalDistanceThroughCharacterPhysics(int mode, float expectedSpeed, bool jump)
    {
        var world = Room(); var npc = Npc(world, "npc", "0,0,1"); world.Simulate();
        npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.FollowPathPoint, new NextPathPoint(mode, 0, false, new(8, 0, 101)), 8f);
        Assert.Equal(expectedSpeed, Field<float>(npc.Brain, PrivateMembers.AiCore.PreviousSpeed), .001f);
        var frame = npc.Brain.Devices.BuildFrame(); var motion = npc.Motion;
        CharacterStep.Refresh(new ServerCharacterSide(world), npc.Index, ref npc.State, ref motion, frame, false);
        Assert.Equal(jump, (npc.State.Buttons & ControlButtons.Jump) != 0); Assert.True(npc.State.Move.X > 0);
        Assert.True(world.WorldMatrix(npc.Index).Translation.X > 0);
    }

    [Fact]
    public void JumpAddsHorizontalImpulseAndAirborneLegContinuesIt()
    {
        var world = Room(); var npc = Npc(world, "npc", "0,0,1"); world.Simulate();
        world.Physics.SetVelocity(npc.Index, Vector3.Zero);
        npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.FollowPathPoint, new NextPathPoint(2, 0, false, new(64, 0, 100)), 8f);
        Assert.Equal(1, npc.Core.Velocity.X);
        npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.FollowPathPoint, new NextPathPoint(1, 0, false, new(64, 0, 100)), 8f);
        Assert.Equal(2, npc.Core.Velocity.X);
    }

    [Fact]
    public void PartialPathArrivalStartsAnotherPursuitLeg()
    {
        var world = Room(true); var npc = Npc(world, "npc", "0,0,1"); var enemy = Npc(world, "enemy", "800,0,1", 1);
        world.Simulate(); npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Pursue, enemy);
        var request = Field<PathRequest>(npc.Brain, PrivateMembers.AiCore.Request); var follow = Field<PathFollow>(npc.Brain, PrivateMembers.AiCore.Follow);
        // Частичный поиск может закончиться далеко от противника.
        follow.Setup(request, world.WorldMatrix(npc.Index).Translation, [], Reclave.Engine.Server.Navigation.NavPath.Empty, true);
        SetField(npc.Brain, PrivateMembers.AiCore.PathStateBackingField, -5);
        npc.Brain.Devices.BeginTick(); npc.Brain.MoveTo(npc.Brain.Goal, 8, true);
        Assert.Equal(-5, npc.Brain.PathState); Assert.True(Field<bool>(npc.Brain, PrivateMembers.AiCore.PathArrived));
        npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Pursue, enemy);
        Assert.False(Field<bool>(npc.Brain, PrivateMembers.AiCore.PathArrived)); Assert.NotSame(request, Field<PathRequest>(npc.Brain, PrivateMembers.AiCore.Request));
    }

    [Fact]
    public void ACharacterStandsAndKeepsItsPathWhileTheNextLegIsSearched()
    {
        // ReviewV10 W-7, GC:100A3B00: at a node of the graph the way on takes several ticks to find.
        // The remake threw the whole path away there and asked for it again from the same spot.
        var world = Room(true); var npc = Npc(world, "npc", "0,0,1"); world.Simulate();
        var paths = NavigationTests.LazyWorld(); var start = NavigationTests.LazyStart(paths);
        var request = NavigationTests.ReadyRequest(paths, npc.Index); var follow = request.Follow();
        Place(npc, start.X, start.Y, start.Z);
        npc.Brain.Devices.BeginTick(); npc.Brain.MoveTo(request.Goal, 8); npc.Brain.ResetPath();
        SetField(npc.Brain, PrivateMembers.AiCore.Request, request);
        SetField(npc.Brain, PrivateMembers.AiCore.Follow, follow);
        SetField(npc.Brain, PrivateMembers.AiCore.PathStateBackingField, 3);

        var waited = 0;
        for (; waited < 500; waited++)
        {
            paths.Navigation.Tick++;
            SetField(npc.Brain, PrivateMembers.AiCore.MovedThisTick, false);
            npc.Brain.Devices.BeginTick();
            Assert.True(npc.Brain.MoveTo(request.Goal, 8));
            Assert.Same(follow, Field<PathFollow>(npc.Brain, PrivateMembers.AiCore.Follow));
            if (Field<bool>(npc.Brain, PrivateMembers.AiCore.MovedThisTick)) { break; }
        }

        Assert.InRange(waited, 2, 499);
    }

    [Fact]
    public void LowPathPointIssuesCrouchThroughPhysicsAndFullArrivalStops()
    {
        var world = Room(true); var npc = Npc(world, "npc", "0,0,1"); world.Simulate();
        world.Create(TestWorld.Node("ceiling", ("CLASSNAME", "Static"), ("ORIGIN", "50,0,120"),
            ("PHYSPRIM0", "BOX,20,100,80,0,0,0,,PHYSMODEL+PHYSOBJECT,CHARACTER")));
        var queries = AiWorld.Of(world).Paths!.Navigation.Queries;
        var goal = queries.Snap(new(200, 0, 1)); npc.Brain.Devices.BeginTick(); npc.Brain.MoveTo(goal, 8);
        for (var i = 0; i < 10 && Field<PathFollow?>(npc.Brain, PrivateMembers.AiCore.Follow) is null; i++)
        { npc.Brain.Devices.BeginTick(); npc.Brain.MoveTo(goal, 8); }
        var request = Field<PathRequest>(npc.Brain, PrivateMembers.AiCore.Request); var follow = Field<PathFollow>(npc.Brain, PrivateMembers.AiCore.Follow);
        Assert.NotNull(follow);
        var position = world.WorldMatrix(npc.Index).Translation;
        var leg = new Reclave.Engine.Server.Navigation.NavPath([
            new(position, queries.Cell(position), 4, 0, 0),
            new(new Vector3(64, 0, 1), queries.Cell(new(64, 0, 1)), 4, 0, 0),
            new(goal, queries.Cell(goal), 4, 0, 0)], 1, 0);
        follow.Setup(request, goal, [], leg, false);
        npc.Brain.Devices.BeginTick(); npc.Brain.MoveTo(goal, 8);
        var motion = npc.Motion;
        CharacterStep.Refresh(new ServerCharacterSide(world), npc.Index, ref npc.State, ref motion, npc.Brain.Devices.BuildFrame(), false);
        Assert.NotEqual(ControlButtons.None, npc.State.Buttons & ControlButtons.Crouch);
        for (var i = 0; i < 40 && world.WorldMatrix(npc.Index).Translation.X <= 75; i++)
        {
            npc.Brain.Devices.BeginTick(); npc.Brain.MoveTo(goal, 8);
            // CharacterObject меняет форму по кнопкам предыдущего кадра перед Refresh.
            CharacterStep.SetPhysics(new ServerCharacterSide(world), npc.Index, ref npc.State, ref motion,
                (npc.State.Buttons & ControlButtons.Crouch) != 0 ? CharacterPhysicsType.Crouching : CharacterPhysicsType.Standing);
            CharacterStep.Refresh(new ServerCharacterSide(world), npc.Index, ref npc.State, ref motion, npc.Brain.Devices.BuildFrame(), false);
        }
        Assert.True(world.WorldMatrix(npc.Index).Translation.X > 75,
            $"position={world.WorldMatrix(npc.Index).Translation}, type={CharacterStep.PhysicsTypeOf(npc.Core)}, path={npc.Brain.PathState}, move={npc.State.Move}");
        Place(npc, goal.X, goal.Y, goal.Z); npc.Brain.Devices.BeginTick(); npc.Brain.MoveTo(goal, 8);
        using var stream = typeof(AiParityTests).Assembly.GetManifestResourceStream("AiArrivalSequence.json")!;
        using var original = System.Text.Json.JsonDocument.Parse(stream);
        Assert.Equal(original.RootElement.GetProperty("pathState").GetInt32(), npc.Brain.PathState);
        Assert.Equal(original.RootElement.GetProperty("arrived").GetBoolean(), Field<bool>(npc.Brain, PrivateMembers.AiCore.PathArrived));
        CharacterStep.Refresh(new ServerCharacterSide(world), npc.Index, ref npc.State, ref motion, npc.Brain.Devices.BuildFrame(), false);
        Assert.Equal(Vector3.Zero, npc.State.Move);
    }

    [Fact]
    public void FailedPursuitEntersDetourAndReleasesSearch()
    {
        var world = Room(true); var npc = Npc(world, "npc", "0,0,1"); var enemy = Npc(world, "enemy", "400,2000,1", 1);
        world.Simulate(); npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Pursue, enemy);
        Assert.True(Field<bool>(npc.Brain, PrivateMembers.AiCore.PursuitDetour)); Assert.Null(Field<PathRequest?>(npc.Brain, PrivateMembers.AiCore.Request));
    }

    [Fact]
    public void FlankUsesShortClearStepInsteadOfFarSideOfEnemy()
    {
        var world = Room(); var npc = Npc(world, "npc", "0,0,1"); var enemy = Npc(world, "enemy", "150,0,1", 1);
        world.Simulate(); npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Flank, enemy, false);
        var point = Field<Vector3>(npc.Brain, PrivateMembers.AiCore.ChargeGoal);
        Assert.InRange(Vector3.Distance(world.WorldMatrix(npc.Index).Translation, point), 32.99f, 33.01f);
        Assert.NotEqual(new Vector3(float.MaxValue), point);
    }

    [Fact]
    public void EvasionIgnoresRemoteMeleeEnemies()
    {
        var world = Room(); var npc = Npc(world, "npc", "0,0,1");
        var sword = Npc(world, "sword", "60,0,1", 1); var remote = Npc(world, "remote", "0,180,1", 1);
        world.Simulate(); Spot(npc, sword); Spot(npc, remote);
        // GC:100A4910: готовый клинок угрожает только в направлении владельца.
        var motion = sword.Motion; motion.Look.Z = .5f;
        typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(sword, motion);
        npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Evade, sword, false, null!);
        var withRemote = npc.Brain.Devices.BuildFrame().Records.First(r => r.Type == ControlType.Move).DataArray();
        world.Destroy(remote.Index); npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Evade, sword, false, null!);
        var withoutRemote = npc.Brain.Devices.BuildFrame().Records.First(r => r.Type == ControlType.Move).DataArray();
        Assert.Equal(withoutRemote, withRemote);
    }

    [Fact]
    public void EvadeRetreatSpeedDoesNotDependOnTheWorldOrigin()
    {
        using var fixture = JsonDocument.Parse(typeof(AiParityTests).Assembly.GetManifestResourceStream("AiEvadeSequence.json")!);
        var rows = Fixture.Array(fixture.RootElement, "rows");
        Assert.Equal(5, rows[0].GetProperty("calls")[0].GetProperty("speed").GetSingle());
        Assert.Equal(8, rows[1].GetProperty("calls")[0].GetProperty("speed").GetSingle());
        foreach (var row in Fixture.NonEmpty(rows, "rows"))
        {
            var x = row.GetProperty("x").GetSingle(); var world = Room(width: 2000);
            var npc = Npc(world, "NPC", "0,0,1"); var enemy = Npc(world, "ENEMY", "36,0,1", 1);
            world.Simulate(); Place(npc, x); Place(enemy, x + 36); Spot(npc, enemy);
            var motion = npc.Motion; motion.Look = Vector3.Zero;
            typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(npc, motion);
            motion = enemy.Motion; motion.Look = new(0, 0, .5f);
            typeof(CharacterObject).GetField(PrivateMembers.CharacterObject.Motion, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(enemy, motion);
            npc.Ai.Evaluate("AI_EVADESPEED", "5"); npc.Brain.Devices.BeginTick(); npc.Brain.Devices.Look(0, 0);
            SetField(npc.Brain, PrivateMembers.AiCore.PreviousSpeed, -1f); SetField(npc.Brain, PrivateMembers.AiCore.PreviousCoefficient, -1f);
            world.DiagnosticRandomFraction = (_, _, _) => 0;
            Assert.True((bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.Evade, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(npc.Brain, [enemy, false, null])!);
            var move = Assert.Single(npc.Brain.Devices.BuildFrame().Records, record => record.Type == ControlType.Move);
            Assert.Equal(-160, BitConverter.ToInt16(move.DataArray(), 0));
        }
    }

    [Fact]
    public void EvasionSidestepsShooterAndDodgeCanTransitionToFlank()
    {
        var world = Room(); var npc = Npc(world, "npc", "0,0,1"); var shooter = Npc(world, "shooter", "0,150,1", 1);
        shooter.Rpg.GiveItem(Assert.IsAssignableFrom<RpgWeapon>(new RpgFactory(world.Files.RpgTemplates).Create("weapon_bow")));
        shooter.Rpg.Select(0, 20); shooter.Rpg.Inventories[0].Switch();
        world.Simulate(); Spot(npc, shooter); npc.Brain.Knowledge.Entry(shooter).Set(AiFact.Attacking, true);
        npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Evade, shooter, true, null!);
        Assert.False(npc.Brain.Devices.MoveFree);
        npc.Ai.Evaluate("AI_SKILL", "100"); SetField(npc.Brain, PrivateMembers.AiCore.ChargeTimer, 0);
        npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Dodge, shooter);
        Assert.Equal(1, Field<int>(npc.Brain, PrivateMembers.AiCore.ChargePhase)); Assert.InRange(Field<int>(npc.Brain, PrivateMembers.AiCore.ChargeTimer), 10, 30);
        npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Dodge, shooter);
        Assert.NotEqual(new Vector3(float.MaxValue), Field<Vector3>(npc.Brain, PrivateMembers.AiCore.ChargeGoal));
    }

    [Fact]
    public void DiagnosticsDescribeScenarioAndDeviceOwners()
    {
        var world = Room(); var npc = Npc(world, "npc", "0,0,1"); world.Simulate();
        world.Send(npc.Index, new ObjectMessage(GameMessages.AiImpulse, 2)); world.Simulate();
        using var text = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        npc.Brain.WriteDiagnostics(text);
        Assert.Contains("reason=сценарий", text.ToString(), StringComparison.Ordinal);
        Assert.Contains("move: script", text.ToString(), StringComparison.Ordinal);
        Assert.Contains("orders=", text.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void EvasionBetweenOpposingMeleeThreatsUsesPerpendicularStep()
    {
        var world = Room(); var npc = Npc(world, "npc", "0,0,1");
        var left = Npc(world, "left", "-50,0,1", 1); var right = Npc(world, "right", "50,0,1", 1);
        world.Simulate(); Spot(npc, left); Spot(npc, right); npc.Brain.Devices.BeginTick();
        Assert.True((bool)typeof(AiCore).GetMethod(PrivateMembers.AiCore.Evade, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(npc.Brain, [left, false, null])!);
        var motion = npc.Motion;
        CharacterStep.Refresh(new ServerCharacterSide(world), npc.Index, ref npc.State, ref motion, npc.Brain.Devices.BuildFrame(), false);
        Assert.True(Math.Abs(world.WorldMatrix(npc.Index).Translation.Y) > 0);
    }

    [Fact]
    public void BypassUsesWaypointAndTriesOppositeSideOfBlockedCorner()
    {
        var world = Room(); var npc = Npc(world, "npc", "0,0,1"); world.Simulate();
        world.Create(TestWorld.Node("wall", ("CLASSNAME", "Static"), ("ORIGIN", "0,45,100"),
            ("PHYSPRIM0", "BOX,100,25,100,0,0,0,,PHYSMODEL+PHYSOBJECT,CHARACTER")));
        SetField(npc.Brain, PrivateMembers.AiCore.LastWaypoint, new Vector3(300, 0, 1));
        npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Bypass, 8f);
        var point = Field<Vector3>(npc.Brain, PrivateMembers.AiCore.SideStep);
        Assert.NotEqual(new Vector3(float.MaxValue), point); Assert.True(point.Y < 0, $"Обход стены: {point}");
        var motion = npc.Motion;
        CharacterStep.Refresh(new ServerCharacterSide(world), npc.Index, ref npc.State, ref motion, npc.Brain.Devices.BuildFrame(), false);
        Assert.True(world.WorldMatrix(npc.Index).Translation.Y < 0);
    }

    [Fact]
    public void BypassWithoutFreePointJumpsAndRetriesAfterAnotherStall()
    {
        var world = Room(navigation: true, blocked: true); var npc = Npc(world, "npc", "0,0,1"); world.Simulate();
        foreach (var (x, y, sx, sy) in new[] { (30, 0, 10, 100), (-30, 0, 10, 100), (0, 30, 100, 10), (0, -30, 100, 10) })
        { world.Create(TestWorld.Node("wall", ("CLASSNAME", "Static"), ("ORIGIN", $"{x},{y},100"),
            ("PHYSPRIM0", $"BOX,{sx},{sy},100,0,0,0,,PHYSMODEL+PHYSOBJECT,CHARACTER"))); }
        npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Bypass, 8f);
        Assert.Equal(new Vector3(float.MaxValue), Field<Vector3>(npc.Brain, PrivateMembers.AiCore.SideStep));
        var frame = npc.Brain.Devices.BuildFrame(); var motion = npc.Motion;
        CharacterStep.Refresh(new ServerCharacterSide(world), npc.Index, ref npc.State, ref motion, frame, false);
        Assert.NotEqual(ControlButtons.None, npc.State.Buttons & ControlButtons.Jump);
        for (var i = 0; i < 6; i++) { npc.Brain.Devices.BeginTick(); Call(npc.Brain, PrivateMembers.AiCore.Bypass, 8f); }
        Assert.True(Field<AiStuck>(npc.Brain, PrivateMembers.AiCore.Stuck).Counter <= 3);
    }

    [Theory]
    [InlineData(1)] [InlineData(7)] [InlineData(9)]
    public void InjuryEndsAtNextTenTickPhaseAfterThatTicksAction(int phase)
    {
        var world = Room(); var npc = Npc(world, "npc", "0,0,1"); world.Simulate();
        while (npc.Brain.Tick % 10 != phase) { world.Simulate(); }
        npc.Brain.Damage(-1); Assert.True(Field<bool>(npc.Brain, PrivateMembers.AiCore.Injured));
        do { world.Simulate(); Assert.Equal(npc.Brain.Tick % 10 != 0, Field<bool>(npc.Brain, PrivateMembers.AiCore.Injured)); }
        while (npc.Brain.Tick % 10 != 0);
    }
}
