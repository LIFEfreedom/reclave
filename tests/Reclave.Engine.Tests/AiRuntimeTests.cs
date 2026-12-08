using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Game.Server.Rpg;
using Reclave.Formats.Registry;
using Reclave.Formats.Tests;
using Reclave.Formats.Worlds;
using System.Reflection;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AiRuntimeTests
{
    private static CharacterObject Npc(ServerWorld world, params (string Key, string Value)[] keys)
        => Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("npc", new (string Key, string Value)[] { ("CLASSNAME", "Character"),
            ("ORIGIN", "0,0,80"), ("PHYS_NOGRAVITY", "1"), ("AI_ACTIVATED", "1"), ("TEAM", "0") }.Concat(keys)
            .GroupBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.Last()).ToArray()))]);
    private static ServerWorld Room() => PhysicsTests.RoomOf(TestBsp.Level(1000, 300, []), "GameCampaign");
    private static ServerWorld NavigableRoom() => PhysicsTests.RoomOf(TestBsp.NavigableLevel(1000, 300,
        NavigationBuilder.Grid(c => c.Z == 0 ? (byte)0 : (byte)1, 4, new(-1024, -256, 0))), "GameCampaign");

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void MoveToResumesAfterSearchPlacesBecomeAvailable(bool partial)
    {
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"));
        world.Simulate();
        var paths = AiWorld.Of(world).Paths!;
        Assert.True(paths.GridPlaces.Request(500, 255, world.Tick));
        Assert.True(paths.GridPlaces.Request(501, 255, world.Tick));
        var goal = paths.Navigation.Queries.Snap(new Vector3(900, 0, 1), 8, 1);
        Assert.NotEqual(new Vector3(float.MaxValue), goal);
        npc.Brain.Devices.BeginTick();
        Assert.True(npc.Brain.MoveTo(goal, 8, partial));
        Assert.Equal(2, npc.Brain.PathState);

        paths.GridPlaces.Release(500, world.Tick); paths.GridPlaces.Release(501, world.Tick);
        npc.Brain.Devices.BeginTick();
        Assert.True(npc.Brain.MoveTo(goal, 8, partial));
        Assert.Equal(3, npc.Brain.PathState);
        var start = world.WorldMatrix(npc.Index).Translation;
        var motion = npc.Motion;
        Assert.True(CharacterStep.Refresh(new ServerCharacterSide(world), npc.Index, ref npc.State,
            ref motion, npc.Brain.Devices.BuildFrame(), false));
        Assert.True(npc.State.Move.X > 0);
        Assert.True(world.WorldMatrix(npc.Index).M41 > start.X);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void MoveToRetriesNavigationAfterReturningToGrid(bool partial)
    {
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"));
        world.Simulate();
        var queries = AiWorld.Of(world).Paths!.Navigation.Queries;
        var goal = queries.Snap(new Vector3(500, 0, 1), 8, 1);
        Assert.NotEqual(new Vector3(float.MaxValue), goal);
        world.Physics.Arrange(npc.Index, Matrix4x4.CreateTranslation(0, -1000, 1), default);
        npc.Brain.Devices.BeginTick();
        Assert.True(npc.Brain.MoveTo(goal, 8, partial));
        Assert.Equal(-4, npc.Brain.PathState);

        world.Physics.Arrange(npc.Index, Matrix4x4.CreateTranslation(0, 0, 1), default);
        Assert.NotEqual(new Vector3(float.MaxValue), queries.Snap(new Vector3(0, 0, 1), 8, 1));
        npc.Brain.Devices.BeginTick();
        Assert.True(npc.Brain.MoveTo(goal, 8, partial));
        Assert.Equal(3, npc.Brain.PathState);
    }

    [Fact]
    public void ConfirmationsExpiryHoldAndFirstWeakestAreIndependent()
    {
        var a = new ObjectReference(10, 1); var b = new ObjectReference(11, 1); var c = new ObjectReference(12, 1);
        var queue = new AiActivity(new AiActivity.Holder[] { new(a, 5, 100, 100), new(b, 5, 100, 100) }, 20);
        for (var tick = 101; tick <= 121; tick++)
        {
            Assert.True(queue.Request(a, 5, tick)); Assert.True(queue.Request(b, 5, tick));
            Assert.Equal(tick > 120, queue.Request(c, 6, tick));
        }
        Assert.Equal(c, queue.Holders[0].Owner); Assert.Equal(b, queue.Holders[1].Owner);
        Assert.True(queue.Request(a, 1, 124));
        Assert.Equal(a, queue.Holders[1].Owner);
        queue.Release(a); Assert.Equal(124, queue.Holders[1].Confirmed);
    }
    [Fact]
    public void GenerationAndImmunePriorityDoNotBecomeAnOldHolder()
    {
        var queue = new AiActivity(1, 5); var a = new ObjectReference(10, 1); var replacement = new ObjectReference(10, 2);
        Assert.True(queue.Request(a, 255, 10)); Assert.True(queue.Request(a, 255, 100));
        Assert.False(queue.Request(replacement, 254, 101));
        queue.Release(replacement); Assert.Equal(a, queue.Holders[0].Owner);
        Assert.True(queue.Request(replacement, 0, 102));
    }
    [Theory]
    [InlineData(20, false, 3)] [InlineData(21, false, 2)] [InlineData(40, false, 2)]
    [InlineData(41, false, 1)] [InlineData(60, false, 1)] [InlineData(61, false, 0)]
    [InlineData(41, true, 2)] [InlineData(61, true, 1)]
    public void LodHasOriginalBoundaries(int cost, bool ally, int expected) => Assert.Equal(expected, AiCore.LodFromCost(cost, ally));
    [Fact]
    public void DetectedMemoryUsesItsOwnBitAndPendingSpottedSurvivesLoss()
    {
        var detected = new AiKnowledgeEntry(new(2, 1)); detected.Set(AiFact.Detected, true); detected.Tick(99);
        Assert.True((detected.Checked & AiFact.Detected) != 0); detected.Tick(100);
        Assert.False((detected.Checked & AiFact.Detected) != 0);
        var attacking = new AiKnowledgeEntry(new(3, 1)); attacking.Set(AiFact.Attacking, true); attacking.Set(AiFact.Detected, false); attacking.Tick(99);
        Assert.False((attacking.Checked & AiFact.Detected) != 0);
        detected.Schedule(AiFact.Spotted, true, 4); detected.Tick(103); Assert.False(detected.Has(AiFact.Spotted));
        detected.Set(AiFact.Los, false); detected.Tick(104); Assert.True(detected.Has(AiFact.Spotted));
    }
    [Fact]
    public void HoldReturnsToPostThroughCharacterPhysics()
    {
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"));
        world.Simulate(); var post = world.WorldMatrix(npc.Index).Translation;
        world.Physics.PlaceAt(npc.Index, post + new Vector3(200, 0, 0));
        for (var tick = 0; tick < 120; tick++) { world.Simulate(); }
        Assert.True(Vector3.Distance(world.WorldMatrix(npc.Index).Translation, post) < 40,
            $"position={world.WorldMatrix(npc.Index).Translation}, post={post}, goal={npc.Brain.Goal}, path={npc.Brain.PathState}, move={npc.State.Move}, lod={npc.Brain.Lod}, flags={npc.Core.Flags}");
        Assert.True(npc.Brain.Cost >= 1); Assert.Equal(AiBehaviourKind.Hold, npc.Brain.Behaviour);
    }
    [Theory]
    [InlineData("Patrol")] [InlineData("Lead")]
    public void MissingPatrolPathHoldsSpawnInsteadOfWorldOrigin(string behaviour)
    {
        var world = NavigableRoom(); var npc = Npc(world, ("ORIGIN", "300,100,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", behaviour), ("AI_PATH", "absent"));
        var start = world.WorldMatrix(npc.Index).Translation;
        for (var tick = 0; tick < 100; tick++) { world.Simulate(); }
        Assert.True(Vector2.Distance(new(world.WorldMatrix(npc.Index).M41, world.WorldMatrix(npc.Index).M42), new(start.X, start.Y)) < 1);
        Assert.Equal(-1, npc.Brain.PatrolPath.Index);
    }
    [Theory]
    [InlineData("Follow")] [InlineData("Guard")]
    public void NamedLeaderAndGenerationArePreserved(string behaviour)
    {
        var world = NavigableRoom(); var leader = Npc(world, ("TARGETNAME", "leader"), ("ORIGIN", "400,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"));
        var follower = Npc(world, ("ORIGIN", "0,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", behaviour), ("AI_LEADER", "leader"));
        for (var tick = 0; tick < 100; tick++) { world.Simulate(); }
        Assert.Equal(world.Reference(leader.Index), follower.Brain.Leader);
        Assert.True(Vector3.Distance(world.WorldMatrix(leader.Index).Translation, world.WorldMatrix(follower.Index).Translation) < 110,
            $"leader={world.WorldMatrix(leader.Index).Translation}, follower={world.WorldMatrix(follower.Index).Translation}, goal={follower.Brain.Goal}, path={follower.Brain.PathState}");
        var old = world.Reference(leader.Index); world.Destroy(leader.Index);
        var stranger = Npc(world, ("TARGETNAME", "stranger"), ("ORIGIN", "500,0,80"));
        Assert.Equal(leader.Index, stranger.Index); Assert.NotEqual(old, world.Reference(stranger.Index));
        for (var tick = 0; tick < 20; tick++) { world.Simulate(); }
        Assert.Equal(-1, follower.Brain.Leader.Index);
    }
    [Fact]
    public void DamageStopsPeacefulMovementWhileKeepingRoot()
    {
        var world = Room(); var enemy = Npc(world, ("TEAM", "1"), ("ORIGIN", "25,0,80"), ("AI_BEHAVIOUR", "Hold"));
        var npc = Npc(world, ("AI_BEHAVIOUR", "Survive"), ("AI_REACTION", "0"));
        npc.Brain.Damage(enemy.Index); world.Simulate();
        Assert.True(npc.Brain.Knowledge.Entry(enemy).Has(AiFact.Hostile));
        Assert.Equal(world.Reference(enemy.Index), npc.Brain.Target);
        Assert.Equal(Vector3.Zero, npc.State.Move); Assert.Equal(AiBehaviourKind.Survive, npc.Brain.Behaviour);
    }
    [Fact]
    public void PassiveKnowledgeAndWorldResourcesDoNotLeak()
    {
        var first = Room(); var second = Room(); var a = Npc(first); var b = Npc(second);
        var one = AiWorld.Of(first); var two = AiWorld.Of(second);
        Assert.NotSame(one.Pursuits, two.Pursuits);
        Assert.True(one.Pursuits.Request(first.Reference(a.Index), 255, first.Tick));
        Assert.True(two.Pursuits.Request(second.Reference(b.Index), 0, second.Tick));
        a.Brain.Died(); Assert.True(one.Pursuits.Holders.All(h => h.Owner.Index <= 0));
        Assert.Contains(two.Pursuits.Holders, h => h.Owner == second.Reference(b.Index));
        first.ChangeWorld("next", objects: []); Assert.True(AiWorld.Of(first).Pursuits.Holders.All(h => h.Owner.Index <= 0));
    }
    [Theory]
    [InlineData("Wraith")] [InlineData("DurzuSpawn")] [InlineData("Dragon")]
    public void SpecialCoreKeepsTypeAndAcceptsExplicitGroundHold(string type)
    {
        var world = Room(); var npc = Npc(world, ("AI_TYPE", type), ("AI_BEHAVIOUR", "Hold"));
        var position = world.WorldMatrix(npc.Index).Translation;
        for (var tick = 0; tick < 100; tick++) { world.Simulate(); }
        Assert.True(npc.Brain.SupportsGroundBehaviour);
        Assert.Equal(type.ToUpperInvariant(), npc.Ai.CoreType);
        Assert.Equal(AiBehaviourKind.Hold, npc.Brain.Behaviour);
        Assert.Equal(position, world.WorldMatrix(npc.Index).Translation);
    }
    [Fact]
    public void TimersDeathAndRespawnReleaseKnowledgeAndActivity()
    {
        var world = Room(); var npc = Npc(world, ("AI_LIFETIMER", "0"), ("AI_LIFEDRAIN", "20"));
        var health = npc.Rpg.Attribute("health"); health.Current = 2;
        world.Simulate(); Assert.Equal(1, health.Current); world.Simulate(); Assert.True(npc.IsDead);
        Assert.Empty(npc.Brain.Knowledge.Entries);
        var temporary = Npc(world, ("AI_DESTROYTIMER", "0.1"));
        for (var tick = 0; tick < 3; tick++) { world.Simulate(); }
        Assert.Null(world[temporary.Index]);
        var immortal = Npc(world, ("AI_IMMORTAL", "3"), ("AI_LIFETIMER", "0"), ("AI_LIFEDRAIN", "2000"));
        world.Simulate(); Assert.Equal(3, immortal.Rpg.Attribute("health").Current); Assert.False(immortal.IsDead);
    }
    [Fact]
    public void DisabledMovementKeepsPerceptionAndOneRefreshPerWorldTick()
    {
        var world = Room(); var npc = Npc(world); var service = AiWorld.Of(world); service.MoveEnabled = false;
        npc.Brain.MoveTowards(new(100, 0, 80), 8); world.Simulate();
        var tick = npc.Brain.Tick; npc.Brain.Refresh(false); Assert.Equal(tick, npc.Brain.Tick);
        Assert.Equal(Vector3.Zero, npc.State.Move);
    }
    [Fact]
    public void ExploreRouteResetKeepsThreeConfirmedTokens()
    {
        var world = NavigableRoom();
        var npcs = Enumerable.Range(0, 4).Select(n => Npc(world, ("AI_BEHAVIOUR", "Explore"),
            ("ORIGIN", $"{n * 80},0,1"), ("PHYS_NOGRAVITY", "0"))).ToArray();
        world.Simulate(); var queue = AiWorld.Of(world).Pursuits;
        Assert.Equal(3, queue.Holders.Count(h => h.Owner.Index > 0));
        var holders = queue.Holders.Select(h => h.Owner).ToArray();
        foreach (var npc in npcs.Where(n => holders.Contains(world.Reference(n.Index))))
        { npc.Brain.MoveTo(new(300, 0, 12), 8, true); npc.Brain.ResetPath(); }
        Assert.Equal(holders, queue.Holders.Select(h => h.Owner));
        world.Simulate(); Assert.Equal(holders, queue.Holders.Select(h => h.Owner));
        var waiting = npcs.Single(n => !holders.Contains(world.Reference(n.Index)));
        Assert.Equal(Vector3.Zero, waiting.State.Move);
    }
    [Fact]
    public void PatrolResolvesPathCreatedAfterItsCharacter()
    {
        PathKey[][][] paths = [[[new(0, new(0, 0, 80), Quaternion.Identity),
            new(20, new(200, 0, 80), Quaternion.Identity)]]];
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(paths), "GameCampaign");
        var npc = Npc(world, ("AI_BEHAVIOUR", "Patrol"), ("AI_PATH", "late"));
        var path = Assert.IsType<EnginePathObject>(world[world.Create(TestWorld.Node("path",
            ("CLASSNAME", "engine_path"), ("TARGETNAME", "late"), ("RESOURCEDATA", "0"), ("FLAGS", "GamePhysics")))]);
        world.Simulate(); world.Simulate(); world.Simulate();
        Assert.Equal(world.Reference(path.Index), npc.Brain.PatrolPath);
        Assert.True(npc.State.Move.X > 0);
    }
    [Theory]
    [InlineData("waitspawn")] [InlineData("spawndead")]
    public void InactiveLifecycleDoesNotRunBehaviour(string flags)
    {
        var world = Room(); var npc = Npc(world, ("FLAGS", flags));
        var initialTick = npc.Brain.Tick;
        for (var i = 0; i < 20; i++) { world.Simulate(); }
        Assert.Equal(initialTick, npc.Brain.Tick);
        if (flags == "waitspawn")
        {
            Assert.True(npc.IsWaitingToSpawn);
            world.Send(npc.Index, new ObjectMessage(GameMessages.WaitSpawn, 0));
            world.Simulate(); Assert.True(npc.Brain.Tick > 0);
        }
        else { Assert.True(npc.IsDead); }
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void LineOfSightRequiresTargetHitAndStopsAtWallsButNotGlass(bool glass)
    {
        var files = TestWorld.Files();
        files.AddWorld("Physics.xw", glass ? TestBsp.RoomWorld(1000, 300, 50) : TestBsp.Level(1000, 300, []));
        files.AddXmd(@"XMD:players\ai", CombatTests.Model(
            [CombatTests.Box(new Vector3(0, 0, 64), new Vector3(4), 0)], [Vector3.Zero]));
        var world = new ServerWorld(TestWorld.ServerClasses(), files,
            new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("MODEL", @"players\ai"), ("PHYS_HEIGHT", "100"));
        var target = Npc(world, ("ORIGIN", glass ? "0,100,1" : "100,0,1"), ("TEAM", "1"), ("MODEL", @"players\ai"), ("PHYS_HEIGHT", "100"));
        world.Simulate(); Assert.True(npc.Brain.Knowledge.Los(target),
            $"eyes {npc.Brain.Knowledge.Eye(npc)} -> {npc.Brain.Knowledge.Eye(target)}, model {target.Core.Model0}, collision {target.Core.Physics.Collision}");
        world.Physics.Arrange(target.Index, Matrix4x4.CreateTranslation(1500, 0, 1), default);
        world.Simulate();
        npc.Brain.Knowledge.Entry(target).Invalidate(AiFact.Los);
        Assert.False(npc.Brain.Knowledge.Los(target));
    }
    [Fact]
    public void ReschedulingAppliesPriorPendingAndSoundStartsOnce()
    {
        var e = new AiKnowledgeEntry(new(2, 1));
        e.Schedule(AiFact.Spotted, true, 4); e.Schedule(AiFact.Detected, true, 8);
        Assert.True(e.Has(AiFact.Spotted)); Assert.False(e.Has(AiFact.Detected));
        Assert.Equal(AiFact.Detected, e.Pending);
        var devices = new AiDevices(); devices.BeginTick();
        Assert.True(devices.PlaySound(123, 3)); Assert.True(devices.SoundStarted);
        devices.BeginTick(); Assert.Equal(123, devices.Sound); Assert.False(devices.SoundStarted);
        Assert.False(devices.PlaySound(456)); devices.BeginTick(); devices.BeginTick();
        Assert.Null(devices.Sound); Assert.True(devices.PlaySound(456));
    }
    [Fact]
    public void SecondLivingPlayerWakesNpcAndActivationThreeSleepsAgain()
    {
        var world = Room();
        var npc = Npc(world, ("AI_ACTIVATED", "0"), ("AI_ACTIVATIONRANGE", "200"), ("AI_ACTIVATIONTIME", "0"));
        var initialTick = npc.Brain.Tick;
        var far = world.AddPlayer(0);
        var farBody = world.Create(TestWorld.Node("far", ("CLASSNAME", "Character"), ("ORIGIN", "900,0,80"), ("PHYS_NOGRAVITY", "1")), parameters: [far.Slot]);
        world.SetPlayerObject(far.Slot, farBody);
        for (var i = 0; i < 10; i++) { world.Simulate(); }
        Assert.Equal(0, npc.Brain.Activation); Assert.Equal(initialTick, npc.Brain.Tick);
        var near = world.AddPlayer(1);
        var player = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("near", ("CLASSNAME", "Character"),
            ("ORIGIN", "100,0,80"), ("PHYS_NOGRAVITY", "1")), parameters: [near.Slot])]);
        world.SetPlayerObject(near.Slot, player.Index);
        for (var i = 0; i < 10; i++) { world.Simulate(); }
        Assert.Equal(2, npc.Brain.Activation); Assert.True(npc.Brain.Tick > initialTick);
        world.Destroy(player.Index);
        npc.Brain.Wake(3);
        for (var i = 0; i < 10; i++) { world.Simulate(); }
        Assert.Equal(1, npc.Brain.Activation);
        var sleepingTick = npc.Brain.Tick;
        for (var i = 0; i < 10; i++) { world.Simulate(); }
        Assert.Equal(sleepingTick, npc.Brain.Tick);
    }
    [Fact]
    public void FriendlyDamageWakesWithoutDeclaringAnEnemy()
    {
        var world = Room(); var npc = Npc(world); var ally = Npc(world, ("ORIGIN", "100,0,80"));
        npc.Brain.Damage(ally.Index);
        Assert.True(npc.Brain.Active); Assert.False(npc.Brain.Knowledge.Entry(ally).Has(AiFact.Hostile));
    }
    [Fact]
    public void LeadWaitsForNamedFriendAndStopsWhenPathDisappears()
    {
        PathKey[][][] paths = [[[new(0, new(0, 0, 80), Quaternion.Identity), new(20, new(200, 0, 80), Quaternion.Identity)]]];
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(paths), "GameCampaign");
        var lead = Npc(world, ("AI_BEHAVIOUR", "Lead"), ("AI_PATH", "route"), ("AI_FRIEND0", "follower"));
        var follower = Npc(world, ("TARGETNAME", "follower"), ("ORIGIN", "500,0,80"), ("AI_BEHAVIOUR", "Hold"));
        var path = Assert.IsType<EnginePathObject>(world[world.Create(TestWorld.Node("route", ("CLASSNAME", "engine_path"),
            ("TARGETNAME", "route"), ("RESOURCEDATA", "0"), ("FLAGS", "GamePhysics")))]);
        for (var i = 0; i < 3; i++) { world.Simulate(); }
        Assert.Equal(world.Reference(follower.Index), lead.Brain.Leader); Assert.Equal(Vector3.Zero, lead.State.Move);
        world.Physics.Arrange(follower.Index, Matrix4x4.CreateTranslation(100, 0, 80), default);
        for (var i = 0; i < 3; i++) { world.Simulate(); }
        Assert.True(lead.State.Move.X > 0);
        world.Destroy(path.Index); world.Simulate();
        Assert.Equal(Vector3.Zero, lead.State.Move); Assert.Equal(AiBehaviourKind.Lead, lead.Brain.Behaviour);
    }
    // ReviewV2 #145: the leader waits for the nearest friendly living player, not the
    // first one in object order; when the current one drifts away and another comes close,
    // the leader switches to it instead of waiting.
    [Fact]
    // ReviewV2 #145: the switch to the nearest player applies only while the current
    // follower is a player; a named AI_FRIEND stays the follower even when it falls
    // behind and a player is close (single-player behaviour must not change).
    public void LeadKeepsNamedFriendWhenPlayerIsNearer()
    {
        PathKey[][][] paths = [[[new(0, new(0, 0, 80), Quaternion.Identity), new(20, new(200, 0, 80), Quaternion.Identity)]]];
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(paths), "GameCampaign");
        var lead = Npc(world, ("AI_BEHAVIOUR", "Lead"), ("AI_PATH", "route"), ("AI_FRIEND0", "follower"));
        var follower = Npc(world, ("TARGETNAME", "follower"), ("ORIGIN", "500,0,80"), ("AI_BEHAVIOUR", "Hold"));
        var player = world.AddPlayer(0);
        var body = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("player", ("CLASSNAME", "Character"),
            ("ORIGIN", "100,0,80"), ("PHYS_NOGRAVITY", "1"), ("TEAM", "0")), parameters: [player.Slot])]);
        world.SetPlayerObject(player.Slot, body.Index);
        Assert.IsType<EnginePathObject>(world[world.Create(TestWorld.Node("route", ("CLASSNAME", "engine_path"),
            ("TARGETNAME", "route"), ("RESOURCEDATA", "0"), ("FLAGS", "GamePhysics")))]);
        for (var i = 0; i < 3; i++) { world.Simulate(); }
        Assert.Equal(world.Reference(follower.Index), lead.Brain.Leader);
        Assert.Equal(Vector3.Zero, lead.State.Move);
    }

    [Fact]
    public void LeadFollowsTheNearestFriendlyPlayer()
    {
        PathKey[][][] paths = [[[new(0, new(0, 0, 80), Quaternion.Identity), new(20, new(200, 0, 80), Quaternion.Identity)]]];
        var world = PhysicsTests.RoomOf(TestBsp.RoomWorld(paths), "GameCampaign");
        var lead = Npc(world, ("AI_BEHAVIOUR", "Lead"), ("AI_PATH", "route"));
        var far = world.AddPlayer(0);
        var farBody = world.Create(TestWorld.Node("far", ("CLASSNAME", "Character"), ("ORIGIN", "500,0,80"),
            ("PHYS_NOGRAVITY", "1"), ("TEAM", "0")), parameters: [far.Slot]);
        world.SetPlayerObject(far.Slot, farBody);
        var near = world.AddPlayer(1);
        var nearBody = Assert.IsType<CharacterObject>(world[world.Create(TestWorld.Node("near", ("CLASSNAME", "Character"),
            ("ORIGIN", "100,0,80"), ("PHYS_NOGRAVITY", "1"), ("TEAM", "0")), parameters: [near.Slot])]);
        world.SetPlayerObject(near.Slot, nearBody.Index);
        Assert.IsType<EnginePathObject>(world[world.Create(TestWorld.Node("route", ("CLASSNAME", "engine_path"),
            ("TARGETNAME", "route"), ("RESOURCEDATA", "0"), ("FLAGS", "GamePhysics")))]);
        for (var i = 0; i < 3; i++) { world.Simulate(); }
        Assert.Equal(world.Reference(nearBody.Index), lead.Brain.Leader);
        Assert.True(lead.State.Move.X > 0);

        // The near player leaves and the far one comes close: the leader switches without jitter.
        world.Physics.Arrange(nearBody.Index, Matrix4x4.CreateTranslation(600, 0, 80), default);
        world.Physics.Arrange(farBody, Matrix4x4.CreateTranslation(150, 0, 80), default);
        for (var i = 0; i < 3; i++) { world.Simulate(); }
        Assert.Equal(world.Reference(farBody), lead.Brain.Leader);
        Assert.True(lead.State.Move.X > 0);
    }

    [Fact]
    public void HoldAtLowLodDoesNotSpendMovementAndRespawnClearsPendingFacts()
    {
        var world = Room(); var npc = Npc(world, ("AI_BEHAVIOUR", "Hold"));
        var enemy = Npc(world, ("TEAM", "1"), ("ORIGIN", "500,0,80"));
        world.Simulate(); npc.Brain.SetLod(0, true);
        world.Physics.Arrange(npc.Index, Matrix4x4.CreateTranslation(300, 0, 80), default);
        world.Simulate(); Assert.Equal(Vector3.Zero, npc.State.Move);
        npc.Brain.Knowledge.Entry(enemy).Schedule(AiFact.Spotted, true, 10);
        npc.Brain.Spawn();
        Assert.Empty(npc.Brain.Knowledge.Entries); Assert.Equal(-6, npc.Brain.PathState);
        Assert.Equal(0, npc.Brain.Cost);
    }
    [Fact]
    public void InvestigationMovesTowardNoiseThenReturnsToHoldPost()
    {
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"),
            ("AI_PERSONALITY", "PASSIVE"), ("AI_REACTION", "0"));
        // ReviewV3 #175: шум по 0x6002 поднимается только о враге (GC:100B00F7), источник расследования — чужой команды. Повод с leash ниже — тоже о враге.
        var source = Npc(world, ("ORIGIN", "200,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "1"));
        world.Simulate(); var post = world.WorldMatrix(npc.Index).Translation;
        Assert.True(npc.Brain.Message(new ObjectMessage(0x6002, source.Index)));
        for (var i = 0; i < 30; i++) { world.Simulate(); }
        Assert.True(world.WorldMatrix(npc.Index).M41 > post.X + 32);
        world.Destroy(source.Index);
        for (var i = 0; i < 720; i++) { world.Simulate(); }
        Assert.Equal(AiBehaviourKind.Hold, npc.Brain.Behaviour);
        Assert.True(Vector2.Distance(new(world.WorldMatrix(npc.Index).M41, world.WorldMatrix(npc.Index).M42), new(post.X, post.Y)) < 40);
        Assert.DoesNotContain(AiWorld.Of(world).Pursuits.Holders, holder => holder.Owner == world.Reference(npc.Index));
    }
    [Fact]
    public void AlertAboutStrangerRaisesNoNoiseForCivilians()
    {
        // ReviewV4 No.237 (A4-2): 0x6002 about a stranger sets HOSTILE like the original
        // 0x88, but a civilian (-2) raises no noise and does not investigate: 100A2C40
        // is always false for it, so the mark alone never makes an enemy of it.
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"),
            ("AI_PERSONALITY", "PASSIVE"), ("AI_REACTION", "0"), ("TEAM", "-2"));
        var stranger = Npc(world, ("ORIGIN", "200,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "1"));
        world.Simulate(); var post = world.WorldMatrix(npc.Index).Translation;
        Assert.True(npc.Brain.Message(new ObjectMessage(0x6002, stranger.Index)));
        var entry = Assert.Single(npc.Brain.Knowledge.Entries, e => e.Target == world.Reference(stranger.Index));
        Assert.True(entry.Has(AiFact.Detected));
        Assert.True(entry.Has(AiFact.Hostile));
        for (var i = 0; i < 60; i++) { world.Simulate(); }
        var after = world.WorldMatrix(npc.Index).Translation;
        Assert.True(Vector2.Distance(new(after.X, after.Y), new(post.X, post.Y)) < 1);
    }

    [Fact]
    public void AlertAboutCivilianRaisesNoNoiseForASoldier()
    {
        // ReviewV6 #284 (#237 rest): the owner is on a real team and the target is a
        // civilian (-2) - the HOSTILE mark is set, but 100A2C40 is always false for
        // -2, so no noise follows. The mutant deciding by Knowledge.Enemy (which
        // counts the mark just set) sends the soldier to investigate.
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"),
            ("AI_PERSONALITY", "PASSIVE"), ("AI_REACTION", "0"), ("TEAM", "0"));
        var civilian = Npc(world, ("ORIGIN", "200,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "-2"));
        world.Simulate();
        Assert.True(npc.Brain.Message(new ObjectMessage(0x6002, civilian.Index)));
        var entry = Assert.Single(npc.Brain.Knowledge.Entries, e => e.Target == world.Reference(civilian.Index));
        Assert.True(entry.Has(AiFact.Hostile));
        // The noise itself is the observable: it never fired, so nothing investigates.
        var noise = typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseField, Private)!.GetValue(npc.Brain);
        Assert.Equal(new Vector3(float.MaxValue), noise);
    }

    [Fact]
    public void AlertAboutDeclaredEnemyOfOwnTeamRaisesNoNoise()
    {
        // ReviewV6 #284 (#237 rest): an explicit negative relation makes Enemy()
        // true, but the noise still follows only the team function - a declared
        // enemy of the NPC's own team raises none.
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"),
            ("AI_PERSONALITY", "PASSIVE"), ("AI_REACTION", "0"), ("TEAM", "0"));
        var declared = Npc(world, ("ORIGIN", "200,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "0"));
        npc.Brain.Knowledge.SetRelation(declared, -1);
        world.Simulate();
        Assert.True(npc.Brain.Message(new ObjectMessage(0x6002, declared.Index)));
        var noise = typeof(AiCore).GetField(PrivateMembers.AiCore.NoiseField, Private)!.GetValue(npc.Brain);
        Assert.Equal(new Vector3(float.MaxValue), noise);
    }
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void UnconfiguredEventNamesAllocateNothing()
    {
        // ReviewV4 No.242 (A4-3): Event() over records without a match must not allocate - the
        // [9..] slice built a string per record per call.
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "0"));
        npc.Ai.Evaluate("AI_EVENT_ON_NOTHING0", "0x111;$this;0;");
        npc.Ai.Evaluate("AI_EVENT_ON_NOTHING1", "0x111;$this;0;");
        var fireMethod = typeof(AiCore).GetMethod(PrivateMembers.AiCore.EventMethod, Private);
        Assert.NotNull(fireMethod);
        var fire = (Func<string, ObjectReference, bool, bool>)fireMethod.CreateDelegate(typeof(Func<string, ObjectReference, bool, bool>), npc.Brain);
        var names = new string[50];
        for (var i = 0; i < names.Length; i++) { names[i] = "ON_NOTHING" + i; fire(names[i], default, false); }
        world.Simulate();
        var next = 0;
        var (silent, report) = FrameAllocationTests.Measure(() => fire(names[next++ % names.Length], default, false));
        Assert.True(silent, report);
    }

    [Fact]
    public void SettledSpottedAndDetectedAllocateNothing()
    {
        // ReviewV4 No.242 (A4-3): cached facts must not build closures per tick per entry.
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "0"));
        var foe = Npc(world, ("ORIGIN", "200,0,1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "1"));
        var entry = npc.Brain.Knowledge.Entry(foe);
        entry.Set(AiFact.Spotted | AiFact.Detected, true);
        Assert.True(npc.Brain.Knowledge.Spotted(foe));
        Assert.True(npc.Brain.Knowledge.Detected(foe));
        var (silent, report) = FrameAllocationTests.Measure(() =>
        {
            Assert.True(npc.Brain.Knowledge.Spotted(foe));
            Assert.True(npc.Brain.Knowledge.Detected(foe));
        });
        Assert.True(silent, report);
    }

    [Fact]
    public void SettledAttackingAllocatesNothing()
    {
        // ReviewV4 #242 (A5-2): Attacking() answers from the cached fact like
        // Spotted/Detected - the uncached closure cost bytes on every tick of a fight.
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "0"));
        var foe = Npc(world, ("ORIGIN", "200,0,1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "1"));
        npc.Brain.Knowledge.Entry(foe).Set(AiFact.Attacking, true);
        _ = npc.Brain.Knowledge.Attacking(foe);
        var (silent, report) = FrameAllocationTests.Measure(() => _ = npc.Brain.Knowledge.Attacking(foe));
        Assert.True(silent, report);
    }

    [Fact]
    public void SettledRefreshWeaponsAllocatesNothing()
    {
        // ReviewV4 #242 (A5-2): RefreshWeapons runs every tick; with an unchanged
        // inventory it must not materialize weapon arrays or sequences.
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "0"));
        npc.Brain.RefreshWeapons();
        var (silent, report) = FrameAllocationTests.Measure(() => npc.Brain.RefreshWeapons());
        Assert.True(silent, report);
    }
    [Fact]
    public void SettledRefreshWeaponsWithArmedNpcAllocatesNothing()
    {
        // ReviewV6 #267 (A6-1): the unarmed test above missed the boxing of the
        // IReadOnlyList enumerator - an armed NPC paid ~40 B per RefreshWeapons call.
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "0"));
        var item = Assert.IsAssignableFrom<RpgWeapon>(new RpgFactory(TemplateLibrary.FromNodes([
            TestWorld.Node("weapon", ("RPGCLASS", "melee"), ("AI_TYPE", "MELEE_SWORD"), ("ITEMTYPE", "5"))])).Create("weapon"));
        npc.Rpg.Inventories[0].Give(item); npc.Rpg.Inventories[0].Select(item.ItemType, npc.Rpg); npc.Rpg.Inventories[0].Switch();
        npc.Brain.RefreshWeapons();
        Assert.NotNull(npc.Brain.Weapon);
        var (silent, report) = FrameAllocationTests.Measure(() => npc.Brain.RefreshWeapons());
        Assert.True(silent, report);
    }

    [Fact]
    public void SettledAiWorldOfAllocatesNothing()
    {
        // ReviewV6 #267 (A6-1): Of() rebuilds its character lists every tick; with
        // reused buffers a settled world must not allocate in the rebuild itself.
        var world = NavigableRoom();
        _ = Npc(world, ("ORIGIN", "0,0,1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "0"));
        _ = Npc(world, ("ORIGIN", "200,0,1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "1"));
        world.Simulate(); _ = AiWorld.Of(world);
        world.Simulate(); _ = AiWorld.Of(world);
        // ReviewV7 N7-4: Simulate's own Refresh calls Of first, so a measured Of after
        // Simulate only ever hit the same-tick cache and the rebuild went unmeasured.
        // Rewinding the service's tick makes the measured call do the rebuild itself; the
        // rewind (a boxed -1 through reflection) runs outside the measurement.
        var tickField = typeof(AiWorld).GetField(PrivateMembers.AiWorld.TickField, Private);
        Assert.NotNull(tickField);
        var (silent, report) = FrameAllocationTests.Measure(() => _ = AiWorld.Of(world), prepare: () => tickField.SetValue(AiWorld.Of(world), -1));
        Assert.True(silent, report);
    }

    [Fact]
    public void ObserveReusesItsSnapshot()
    {
        // ReviewV4 No.242 (A4-3): the target scan must not copy the entries per tick.
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "0"));
        var foe = Npc(world, ("ORIGIN", "200,0,1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "1"));
        var entry = npc.Brain.Knowledge.Entry(foe);
        entry.Set(AiFact.Spotted | AiFact.Detected, true);
        var observeMethod = typeof(AiCore).GetMethod(PrivateMembers.AiCore.Observe, Private);
        Assert.NotNull(observeMethod);
        var observe = (Action)observeMethod.CreateDelegate(typeof(Action), npc.Brain);
        observe();
        var (silent, report) = FrameAllocationTests.Measure(observe);
        Assert.True(silent, report);
    }

    [Fact]
    public void MeleeWithoutHandlerLeavesNoEventTick()
    {
        // ReviewV4 No.242 (A4-3): without an ON_IN_MELEE handler the melee line must not run Event().
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "0"));
        var foe = Npc(world, ("ORIGIN", "50,0,1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "1"));
        npc.Brain.Knowledge.Entry(foe).Set(AiFact.Attacking, true);
        for (var i = 0; i < 5; i++) { world.Simulate(); }
        var ticksField = typeof(AiCore).GetField(PrivateMembers.AiCore.EventTicksField, Private);
        Assert.NotNull(ticksField);
        var ticks = (Dictionary<string, int>)ticksField.GetValue(npc.Brain)!;
        Assert.DoesNotContain("ON_IN_MELEE", ticks.Keys);
    }

    [Fact]
    public void PurgeStaleKeepsMembersWithLiveFacts()
    {
        // ReviewV4 No.243 (#176): the linear purge drops only members with no live entry
        // or a lost fact - a dropped negation would purge fresh members and refire events.
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "0"));
        var foe = Npc(world, ("ORIGIN", "200,0,1"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "1"));
        var reference = world.Reference(foe.Index);
        npc.Brain.Knowledge.Entry(foe).Set(AiFact.Detected, true);
        var purge = typeof(AiCore).GetMethod(PrivateMembers.AiCore.PurgeStale, Private);
        Assert.NotNull(purge);
        var eventsField = typeof(AiCore).GetField(PrivateMembers.AiCore.DetectedEventsField, Private);
        Assert.NotNull(eventsField);
        var events = (HashSet<ObjectReference>)eventsField.GetValue(npc.Brain)!;
        events.Add(reference);
        purge.Invoke(npc.Brain, [events, AiFact.Detected]);
        Assert.Contains(reference, events);
        npc.Brain.Knowledge.Entry(foe).Set(AiFact.Detected, false);
        purge.Invoke(npc.Brain, [events, AiFact.Detected]);
        Assert.DoesNotContain(reference, events);
        // ReviewV5 A5-1 (filed under ReviewV4 #243): a member with no live knowledge
        // entry at all (destroyed target) is purged too - keeping it would refire
        // ON_AREA_SECURE and the event voices on every later tick.
        var ghost = new ObjectReference(999, 1);
        events.Add(ghost);
        purge.Invoke(npc.Brain, [events, AiFact.Detected]);
        Assert.DoesNotContain(ghost, events);
    }

    [Fact]
    public void AlertAboutAllySetsDetectedWithoutLeavingPost()
    {
        // ReviewV3 #175 (GC:100B0065->100B0136): 0x6002 о союзнике ставит только DETECTED, шум не поднимается.
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"),
            ("AI_PERSONALITY", "PASSIVE"), ("AI_REACTION", "0"));
        var ally = Npc(world, ("ORIGIN", "200,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"));
        world.Simulate(); var post = world.WorldMatrix(npc.Index).Translation;
        Assert.True(npc.Brain.Message(new ObjectMessage(0x6002, ally.Index)));
        var entry = Assert.Single(npc.Brain.Knowledge.Entries, e => e.Target == world.Reference(ally.Index));
        Assert.True(entry.Has(AiFact.Detected));
        Assert.False(entry.Has(AiFact.Hostile));
        for (var i = 0; i < 60; i++) { world.Simulate(); }
        var after = world.WorldMatrix(npc.Index).Translation;
        Assert.True(Vector2.Distance(new(after.X, after.Y), new(post.X, post.Y)) < 1);
    }
    [Fact]
    public void HoldSemicolonZeroLeashKeepsInvestigationAtPost()
    {
        var world = NavigableRoom();
        var npc = Npc(world, ("ORIGIN", "0,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"),
            ("AI_POSITION", ";0;0"), ("AI_REACTION", "0"));
        var source = Npc(world, ("ORIGIN", "200,0,1"), ("PHYS_NOGRAVITY", "0"), ("AI_BEHAVIOUR", "Hold"), ("TEAM", "1"));
        world.Simulate(); var post = world.WorldMatrix(npc.Index).Translation;
        npc.Brain.Message(new ObjectMessage(0x6002, source.Index));
        for (var i = 0; i < 40; i++)
        {
            world.Simulate(); Assert.Equal(Vector3.Zero, npc.State.Move);
            Assert.True(Vector2.Distance(new(world.WorldMatrix(npc.Index).M41, world.WorldMatrix(npc.Index).M42), new(post.X, post.Y)) < 1);
        }
    }
    [Fact]
    public void DeletedCharactersDoNotRemainInMotionHistory()
    {
        var world = Room(); var npc = Npc(world);
        world.Simulate(); var identity = world.Reference(npc.Index);
        Assert.True(AiWorld.Of(world).Pursuits.Request(identity, 255, world.Tick));
        world.Destroy(npc.Index);
        Assert.DoesNotContain(AiWorld.Of(world).Pursuits.Holders, holder => holder.Owner == identity);
        world.Simulate();
        var ai = AiWorld.Of(world);
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        ai.WriteDiagnostics(writer); writer.Flush(); stream.Position = 0;
        using var reader = new BinaryReader(stream);
        // Заголовок диагностики: номер мира, такт, текущая/предыдущая стоимость, два переключателя.
        for (var i = 0; i < 4; i++) { reader.ReadInt32(); }
        reader.ReadBoolean(); reader.ReadBoolean(); reader.ReadBoolean();
        Assert.Equal(0, reader.ReadInt32()); Assert.Equal(0, reader.ReadInt32());
        Assert.Empty(ai.Characters);
    }
    [Fact]
    public void LineOfSightTracesBodyWhenHeadIsOutsideCharacterBox()
    {
        var files = TestWorld.Files(); files.AddWorld("Physics.xw", TestBsp.Level(1000, 300, []));
        files.AddXmd(@"XMD:players\ai_body", CombatTests.Model(
            [CombatTests.Box(new Vector3(0, 0, 30), new Vector3(8, 8, 12), 0)], [Vector3.Zero]));
        var world = new ServerWorld(TestWorld.ServerClasses(), files,
            new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" });
        world.ChangeWorld("Physics", [TestWorld.Node("world", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        var npc = Npc(world, ("ORIGIN", "0,0,1"));
        var target = Npc(world, ("ORIGIN", "100,0,1"), ("TEAM", "1"), ("MODEL", @"players\ai_body"));
        world.Simulate();
        Assert.True(npc.Brain.Knowledge.Eye(target).Z > world.Physics.Bounds(target.Index).Max.Z);
        Assert.True(npc.Brain.Knowledge.Los(target));
    }
    [Fact]
    public void KnownBehaviourImpulsesExecuteAndUnknownImpulsesAreDiagnosed()
    {
        var world = Room(); var npc = Npc(world, ("AI_BEHAVIOUR", "Hold"));
        var log = new List<string>(); world.Log = log.Add;
        Assert.True(npc.Brain.Message(new ObjectMessage(GameMessages.AiImpulse, 74)));
        Assert.Equal(AiBehaviourKind.Lead, npc.Brain.Behaviour);
        Assert.True(npc.Brain.Message(new ObjectMessage(GameMessages.AiImpulse, 70)));
        Assert.Equal(AiBehaviourKind.Escape, npc.Brain.Behaviour);
        npc.Brain.Died(); Assert.False(npc.Brain.Active);
        Assert.False(npc.Brain.Message(new ObjectMessage(GameMessages.AiImpulse, 80)));
        Assert.True(npc.Brain.Active); Assert.Equal(AiBehaviourKind.Escape, npc.Brain.Behaviour);
        var diagnostic = Assert.Single(log);
        Assert.Contains("импульс 80 не обработан;", diagnostic, StringComparison.Ordinal);
        Assert.Contains($"адресат={npc.Name}, ядро={npc.Ai.CoreType}, такт={world.Tick}", diagnostic, StringComparison.Ordinal);
    }
    [Fact]
    public void RespawnResetsLookAndSpeedRegulatorsToFreshCoreState()
    {
        var world = Room(); var npc = Npc(world, ("AI_BEHAVIOUR", "Hold"), ("AI_DEFAULTHEADING", "90"));
        for (var i = 0; i < 100; i++) { world.Simulate(); }
        npc.Brain.Wake(); npc.Brain.Devices.BeginTick(); npc.Brain.MoveTowards(new Vector3(200, 0, 80), 4);
        npc.Brain.Spawn(); var respawned = Snapshot(npc.Brain);
        var fresh = new AiCore(npc); fresh.Spawn(); var expected = Snapshot(fresh);
        Assert.Equal(expected, respawned);

        static byte[] Snapshot(AiCore core)
        {
            using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
            core.WriteDiagnostics(writer); writer.Flush(); var bytes = stream.ToArray();
            // Начальная случайная фаза различается; всё остальное после Spawn должно быть новым.
            Array.Clear(bytes, 0, sizeof(int)); return bytes;
        }
    }
}
