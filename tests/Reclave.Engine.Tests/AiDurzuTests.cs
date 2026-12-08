using System.Numerics;
using System.Text.Json;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Game.Server.Rpg;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class AiDurzuTests
{
    [Fact]
    public void SpecialSelectionSendsItemTypeInsteadOfTheWeaponListIndex()
    {
        var (world, boss, _, attacker) = Room();
        var summon = TestWorld.Node("spawn_weapon", ("RPGCLASS", "summon"), ("ITEMTYPE", "42"), ("AI_TYPE", "RANGED_SPAWNBALL"));
        var weapon = Assert.IsAssignableFrom<RpgWeapon>(new RpgFactory(TemplateLibrary.FromNodes([summon])).Create("spawn_weapon"));
        Assert.True(boss.Rpg.GiveItem(weapon).Accepted);
        boss.Brain.RefreshWeapons();
        boss.Brain.Knowledge.Entry(attacker).Set(AiFact.Spotted, true);
        world.Physics.PlaceAt(attacker.Index, new(700, 0, 10));
        Run(world, 3);
        Assert.Same(weapon, boss.Rpg.Inventories[0].Selected);
    }
    [Fact]
    public void LiquidJumpTransitionsMatchOriginalDll()
    {
        using var golden = JsonDocument.Parse(typeof(AiDurzuTests).Assembly.GetManifestResourceStream("Durzu.json")!);
        static Vector3 Point(JsonElement p) => new(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle());
        foreach (var sample in Fixture.Rows(golden.RootElement, "liquid"))
        {
            var step = AiDurzuRules.LiquidStep(sample.GetProperty("animation").GetInt32(), sample.GetProperty("wait").GetInt32(),
                Point(sample.GetProperty("position")), Point(sample.GetProperty("previous")), sample.GetProperty("tick").GetInt32());
            Assert.Equal(sample.GetProperty("result").GetInt32(), step.Animation);
            Assert.Equal(sample.GetProperty("remaining").GetInt32(), step.Start ? 5 : step.Wait);
            Assert.Equal(sample.GetProperty("started").GetInt32(), step.Start ? step.Animation : 0);
            Assert.Equal(sample.GetProperty("stopped").GetBoolean(), step.Stop);
            Assert.Equal(sample.GetProperty("checkMedium").GetBoolean(), step.CheckMedium);
            Assert.Equal(sample.GetProperty("launched").GetBoolean(), step.Start && step.Animation == 126);
        }
    }
    [Fact]
    public void LiquidJumpAppliesUpwardPhysicsImpulseWithoutCombatTarget()
    {
        var world = PhysicsTests.RoomOf(TestBsp.Level(1000, 400,
            [TestBrush.Box(new(-100, -100, 0), new(100, 100, 100), TestBsp.Water)]), "GameCampaign");
        var boss = Assert.IsType<CharacterObject>(world[world.Create(Character("boss", "Durzu", "0,0,40", 1))]);
        var highest = 40f;
        for (var tick = 0; tick < 35; tick++) { world.Simulate(); highest = Math.Max(highest, world.WorldMatrix(boss.Index).M43); }
        Assert.True(highest > 100, $"height={highest}"); Assert.False(boss.IsDead);
    }
    [Fact]
    public void AnotherColdHitCanRelaunchFlyingSpawn()
    {
        var (world, _, spawn, attacker) = Room(); Cold(world, spawn, attacker); Cold(world, spawn, attacker);
        var matrix = Matrix4x4.CreateRotationZ(MathF.PI / 2); matrix.Translation = new(-50, 0, 10);
        world.Physics.PlaceInWorld(attacker.Index, matrix); Cold(world, spawn, attacker);
        Close(new(0, 20, 0), spawn.Brain.DurzuSpawnVelocity);
    }
    [Fact]
    public void ExplosionAndSteeringMatchOriginalDll()
    {
        using var golden = JsonDocument.Parse(typeof(AiDurzuTests).Assembly.GetManifestResourceStream("Durzu.json")!);
        static Vector3 Point(JsonElement p) => new(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle());
        foreach (var sample in Fixture.Rows(golden.RootElement, "blast"))
        { Assert.Equal(sample.GetProperty("damage").GetInt32(), AiDurzuRules.ExplosionDamage(Point(sample.GetProperty("delta")))); }
        foreach (var sample in Fixture.Rows(golden.RootElement, "flight"))
        { Close(Point(sample.GetProperty("result")), AiDurzuRules.Steer(Point(sample.GetProperty("velocity")), Point(sample.GetProperty("delta")))); }
    }
    [Fact]
    public void QuakeFistMatchesOriginalStrictRangeAndForwardSphere()
    {
        using var golden = JsonDocument.Parse(typeof(AiDurzuTests).Assembly.GetManifestResourceStream("Durzu.json")!);
        static Vector3 Point(JsonElement p) => new(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle());
        foreach (var sample in Fixture.Rows(golden.RootElement, "quake"))
        { Assert.Equal(sample.GetProperty("rating").GetInt32(), sample.GetProperty("wait").GetBoolean() ? 0 : AiDurzuRules.QuakeRating(Point(sample.GetProperty("delta")), Point(sample.GetProperty("forward")), 256, 600)); }
    }
    [Fact]
    public void BossColdPhaseGuardMatchesOriginalDll()
    {
        using var golden = JsonDocument.Parse(typeof(AiDurzuTests).Assembly.GetManifestResourceStream("Durzu.json")!);
        foreach (var sample in Fixture.Rows(golden.RootElement, "bossCold"))
        {
            var (world, boss, _, attacker) = Room(); var phase = sample.GetProperty("phase").GetInt32();
            if (phase != 0)
            {
                world.Send(boss.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(65535, DamageType.Special))); world.Simulate();
                if (phase is 1 or 4) { Cold(world, boss, attacker); }
                if (phase == 4) { world.Simulate(); }
            }
            if (!sample.GetProperty("equippedCold").GetBoolean()) { attacker.Rpg.RemoveItem(attacker.Rpg.Inventories[0].Equipped!); }
            world.Send(boss.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: new DamageInfo(0,
                sample.GetProperty("cold").GetBoolean() ? DamageType.Cold : DamageType.Fire)));
            Assert.Equal(sample.GetProperty("result").GetInt32(), (int)boss.Brain.DurzuDeath);
        }
    }
    [Fact]
    public void ColdTransitionsMatchOriginalDllWithEquippedWeaponGuard()
    {
        using var golden = JsonDocument.Parse(typeof(AiDurzuTests).Assembly.GetManifestResourceStream("Durzu.json")!);
        foreach (var sample in Fixture.Rows(golden.RootElement, "freeze"))
        {
            var (world, boss, spawn, attacker) = Room();
            if (sample.GetProperty("frozenBefore").GetBoolean()) { Cold(world, spawn, attacker); }
            var forward = sample.GetProperty("forward");
            var matrix = Matrix4x4.CreateRotationZ(MathF.Atan2(forward[1].GetSingle(), forward[0].GetSingle()));
            matrix.Translation = new(-50, 0, 10); world.Physics.PlaceInWorld(attacker.Index, matrix);
            if (!sample.GetProperty("equippedCold").GetBoolean()) { attacker.Rpg.RemoveItem(attacker.Rpg.Inventories[0].Equipped!); }
            world.Send(spawn.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index,
                Data: new DamageInfo(0, sample.GetProperty("cold").GetBoolean() ? DamageType.Cold : DamageType.Fire)));
            Assert.Equal(sample.GetProperty("frozen").GetBoolean(), spawn.Brain.DurzuSpawnFrozen);
            Assert.Equal(sample.GetProperty("flying").GetBoolean(), spawn.Brain.DurzuSpawnFlying);
            if (spawn.Brain.DurzuSpawnFlying)
            {
                var velocity = sample.GetProperty("velocity"); Close(new(velocity[0].GetSingle(), velocity[1].GetSingle(), velocity[2].GetSingle()), spawn.Brain.DurzuSpawnVelocity);
                Assert.Equal(world.Reference(boss.Index), spawn.Brain.DurzuSpawnBoss);
            }
        }
    }
    [Fact]
    public void FreezeConsumesColdBeforeHealthDamageStopsLifeDrainAndLaunchUsesAttackerHeading()
    {
        var (world, boss, spawn, attacker) = Room();
        Assert.Equal(1, world.Send(spawn.Index, new ObjectMessage(0x6401)));
        Cold(world, spawn, attacker); Assert.True(spawn.IsImmune); Assert.Equal(100, spawn.State.Health);
        Assert.Equal(0, world.Send(spawn.Index, new ObjectMessage(0x6401)));
        Run(world, 650); Assert.False(spawn.IsDead); Assert.False(spawn.IsDestroyed);
        var matrix = Matrix4x4.CreateRotationZ(MathF.PI / 2); matrix.Translation = new(-50, 0, 10); world.Physics.PlaceInWorld(attacker.Index, matrix);
        Cold(world, spawn, attacker); Close(new(0, 20, 0), spawn.Brain.DurzuSpawnVelocity);
        Assert.True(spawn.Brain.DurzuSpawnFlying); Assert.Equal(world.Reference(boss.Index), spawn.Brain.DurzuSpawnBoss);
    }
    [Fact]
    public void SpawnExplosionDealsSpecialToSameTeamBossAndDestroysOnlyTheProjectile()
    {
        var (world, boss, spawn, attacker) = Room(); Cold(world, spawn, attacker); Cold(world, spawn, attacker);
        var matrix = world.WorldMatrix(spawn.Index); matrix.Translation = world.WorldMatrix(boss.Index).Translation - new Vector3(150, 0, 0);
        world.Physics.PlaceInWorld(spawn.Index, matrix); world.Simulate();
        Assert.True(spawn.IsDestroyed); Assert.InRange(boss.State.Health, 1583, 1584); Assert.False(boss.IsDead);
    }
    [Fact]
    public void FlyingSpawnMovesNormallyAndDoesNotSteerOutsideTheCone()
    {
        var (world, boss, spawn, attacker) = Room(); Cold(world, spawn, attacker); Cold(world, spawn, attacker);
        var before = world.WorldMatrix(spawn.Index).Translation; world.Simulate();
        Assert.True(world.WorldMatrix(spawn.Index).Translation.X > before.X);
        Close(new(20, 0, 0), spawn.Brain.DurzuSpawnVelocity);
        var matrix = world.WorldMatrix(boss.Index); matrix.Translation = new(0, 500, 10); world.Physics.PlaceInWorld(boss.Index, matrix);
        world.Simulate(); Close(new(20, 0, 0), spawn.Brain.DurzuSpawnVelocity);
    }
    [Fact]
    public void GenerationReuseCannotTurnUnrelatedCharacterIntoHomingBoss()
    {
        var (world, boss, spawn, attacker) = Room(); Cold(world, spawn, attacker); Cold(world, spawn, attacker);
        var reference = spawn.Brain.DurzuSpawnBoss; world.Destroy(boss.Index);
        world.Create(Character("replacement", "Character", "500,0,10", 0)); world.Simulate();
        Assert.Equal(-1, world.Resolve(reference)); Assert.Equal(ObjectReference.None, spawn.Brain.DurzuSpawnBoss);
        Assert.False(spawn.IsDestroyed);
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void AiOrMovementSwitchStopsFlightAndCanResume(bool disableAi)
    {
        var (world, _, spawn, attacker) = Room(); Cold(world, spawn, attacker); Cold(world, spawn, attacker);
        var ai = AiWorld.Of(world); if (disableAi) { ai.Enabled = false; } else { ai.MoveEnabled = false; }
        var before = world.WorldMatrix(spawn.Index).Translation; Run(world, 2); Close(before, world.WorldMatrix(spawn.Index).Translation);
        ai.Enabled = ai.MoveEnabled = true; world.Simulate(); Assert.True(world.WorldMatrix(spawn.Index).Translation.X > before.X);
    }
    [Fact]
    public void DownBossAcceptsOnlyColdWithEquippedColdWeaponThenFiresDieEventOnce()
    {
        var (world, boss, _, attacker) = Room(); world.Send(boss.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(65535, DamageType.Special)));
        world.Simulate(); Assert.Equal(1, boss.State.Health); Assert.True(boss.IsImmune); Assert.Equal(AiCore.DurzuDeathPhase.Down, boss.Brain.DurzuDeath);
        world.Send(boss.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: new DamageInfo(100, DamageType.Fire)));
        Assert.Equal(AiCore.DurzuDeathPhase.Down, boss.Brain.DurzuDeath);
        Cold(world, boss, attacker); Assert.Equal(AiCore.DurzuDeathPhase.Dying, boss.Brain.DurzuDeath);
        world.Simulate(); Assert.Equal(AiCore.DurzuDeathPhase.Finished, boss.Brain.DurzuDeath);
        Assert.False(boss.IsDead); Assert.Equal(1, boss.State.Health);
        Assert.Equal(1, ((GameObject)world[ServerWorld.GameObjectIndex]!).LevelResult);
        var resultTick = ((GameObject)world[ServerWorld.GameObjectIndex]!).LevelResultTick; Run(world, 5);
        Assert.Equal(resultTick, ((GameObject)world[ServerWorld.GameObjectIndex]!).LevelResultTick);
    }
    [Fact]
    public void FreezingShiftsTheModelSlotsSoTheCooledStoneShows()
    {
        // GC:100837B0: +322 ← +324 ← +326, the last emptied; MODEL1 of Ai_Stonegnome_L0 is StoneGnomeF.
        var (world, _, spawn, attacker) = Room();
        (spawn.Core.Model0, spawn.Core.Model1, spawn.Core.Model2) = (11, 12, 13);
        Cold(world, spawn, attacker);
        Assert.Equal((12, 13, 0), (spawn.Core.Model0, spawn.Core.Model1, spawn.Core.Model2));
        Cold(world, spawn, attacker); Assert.True(spawn.Brain.DurzuSpawnFlying);
        Assert.Equal((12, 13, 0), (spawn.Core.Model0, spawn.Core.Model1, spawn.Core.Model2));
    }
    [Fact]
    public void SpawnResetsFrozenAndFlyingStateWithoutChangingGroundOverride()
    {
        var (world, _, spawn, attacker) = Room(); Cold(world, spawn, attacker); Cold(world, spawn, attacker);
        spawn.Brain.SetBehaviour(AiBehaviourKind.Hold); Assert.True(spawn.Brain.DurzuSpawnFlying);
        spawn.Brain.Spawn(); Assert.False(spawn.Brain.DurzuSpawnFrozen); Assert.False(spawn.Brain.DurzuSpawnFlying);
        Assert.Equal(ObjectReference.None, spawn.Brain.DurzuSpawnBoss);
    }
    [Fact]
    public void OnlyNewSummonedTemplateCountsAndFrozenDestroyedOrReusedReferencesAreRemoved()
    {
        var (world, boss, _, attacker) = Room();
        var summoned = Assert.IsType<CharacterObject>(world[world.Create("AI_StoneGnome_DurzuSpawn", Matrix4x4.CreateTranslation(0, 200, 10))]);
        world.Simulate(); Assert.Equal(1, boss.Brain.DurzuSpawnCount);
        Cold(world, summoned, attacker); world.Simulate(); Assert.Equal(0, boss.Brain.DurzuSpawnCount);
        world.Destroy(summoned.Index); var reused = Assert.IsType<CharacterObject>(world[world.Create(Character("unrelated", "DurzuSpawn", "0,200,10", 1))]);
        world.Simulate(); Assert.Equal(0, boss.Brain.DurzuSpawnCount); Assert.Equal(1, world.Send(reused.Index, new ObjectMessage(0x6401)));
        Assert.Equal(1, world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 78))); Assert.Equal(AiBehaviourKind.Durzu, boss.Brain.Behaviour);
    }
    [Fact]
    public void LavaCoolingMatchesOriginalDllBitForBit()
    {
        // GC:10081510 в эмуляторе: бой целиком (удары, лечение — шкала прыгает вверх сразу, поражение)
        // и случайные шаги; время cd+1820 и шкала this+2644 — побитно.
        using var golden = JsonDocument.Parse(typeof(AiDurzuTests).Assembly.GetManifestResourceStream("Durzu.json")!);
        static float F(JsonElement row, string name) => BitConverter.UInt32BitsToSingle(row.GetProperty(name).GetUInt32());
        static uint Bits(float value) => BitConverter.SingleToUInt32Bits(value);
        var cooled = 0;
        foreach (var sample in Fixture.Rows(golden.RootElement, "cooling"))
        {
            var phase = sample.GetProperty("phase").GetInt32();
            var health = sample.GetProperty("health").GetInt32();
            if (phase != 0)
            {
                // Умирающий, поверженный и добитый босс время не трогает.
                Assert.Equal(sample.GetProperty("time").GetUInt32(), sample.GetProperty("resultTime").GetUInt32());
                continue;
            }

            if (health <= sample.GetProperty("immortal").GetInt32() + 10)
            {
                Assert.Equal(Bits(AiDurzuRules.DefeatedSurfaceTime), sample.GetProperty("resultTime").GetUInt32());
                Assert.Equal(0u, sample.GetProperty("resultScale").GetUInt32());
                continue;
            }

            var (scale, time) = AiDurzuRules.Cooling(F(sample, "scale"), health, sample.GetProperty("maximum").GetInt32());
            Assert.Equal(sample.GetProperty("resultScale").GetUInt32(), Bits(scale));
            Assert.Equal(sample.GetProperty("resultTime").GetUInt32(), Bits(time));
            Assert.Equal(sample.GetProperty("dirty").GetBoolean(), time != F(sample, "time"));
            cooled++;
        }

        Assert.True(cooled > 600, $"cooled={cooled}");
    }
    [Fact]
    public void BodySurfaceTimeFollowsHealthOnlyForTheBoss()
    {
        var (world, boss, spawn, attacker) = Room();
        // Полное здоровье: шкала 1 даёт оригинальное −9,5e−8, а не ноль.
        var (scale, time) = AiDurzuRules.Cooling(1, 2000, 2000);
        Assert.Equal(time, CharacterStep.SurfaceTimeOf(boss.Core));
        Assert.True(time is < 0 and > -1e-6f, $"{time}");
        world.Send(boss.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(500, DamageType.Special)));
        Assert.Equal(1500, boss.Rpg.Attribute("health").Current);
        for (var tick = 0; tick < 40; tick++)
        {
            world.Simulate();
            (scale, time) = AiDurzuRules.Cooling(scale, 1500, 2000);
            Assert.Equal(BitConverter.SingleToUInt32Bits(time), BitConverter.SingleToUInt32Bits(CharacterStep.SurfaceTimeOf(boss.Core)));
        }

        Assert.InRange(time, .79f, .81f);
        Assert.Equal(0, spawn.Core.Data0); Assert.Equal(0, attacker.Core.Data0);
        world.Send(boss.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(65535, DamageType.Special)));
        Run(world, 3);
        Assert.Equal(AiCore.DurzuDeathPhase.Down, boss.Brain.DurzuDeath);
        Assert.Equal(5.99f, CharacterStep.SurfaceTimeOf(boss.Core));
        Assert.Equal(0, spawn.Core.Data0); Assert.Equal(0, attacker.Core.Data0);
    }
    [Theory]
    [InlineData(0, 2, 599, 38)] [InlineData(2, 2, 599, 6)] [InlineData(2, 2, 600, 35)] [InlineData(2, 2, 601, 35)]
    public void WeaponChoiceUsesSpawnCapAndInclusiveSixHundred(int spawns, int maximum, int distance, int expected)
        => Assert.Equal(expected, AiDurzuRules.WeaponClass(spawns, maximum, distance * distance));
    private static RegistryNode Character(string name, string type, string origin, int team)
        => TestWorld.Node(name, ("CLASSNAME", "Character"), ("TARGETNAME", name), ("AI_TYPE", type), ("AI_ACTIVATED", "1"),
            ("AI_BEHAVIOUR", type == "Durzu" ? "Durzu" : "Hold"), ("ORIGIN", origin), ("TEAM", team.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("AI_SIGHT", "0"), ("AI_HEARING", "0"), ("AI_LIFETIMER", "30"), ("AI_LIFEDRAIN", "10"), ("AI_FLIGHTSPEED", "20"), ("PHYS_NOGRAVITY", "1"));
    private static (ServerWorld World, CharacterObject Boss, CharacterObject Spawn, CharacterObject Attacker) Room()
    {
        var cold = TestWorld.Node("ice", ("RPGCLASS", "summon"), ("ITEMTYPE", "1"), ("DAMAGE", "1, Cold"));
        var files = new ResourceManager(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "reclave-no-install"),
            TemplateLibrary.FromNodes([Character("AI_StoneGnome_DurzuSpawn", "DurzuSpawn", "0,0,0", 1)]), TemplateLibrary.FromNodes([cold]));
        files.AddWorld("Physics.xw", TestBsp.RoomWorld());
        var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
        var world = new ServerWorld(classes, files, new ServerOptions { PauseUntilLoaded = false, GameClass = "GameCampaign" }); world.ChangeWorld("Physics.xw");
        var bossNode = Character("boss", "Durzu", "600,0,10", 1);
        bossNode.Add(new("PROTECTION_FACTOR_SKIN", "0, All=0"));
        bossNode.Add(new("AI_IMMORTAL", "1")); bossNode.Add(new("AI_EVENT_ON_DIE", "0x128;$game;1"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_HEALTH", "2000"), ("ATTRIB_MAXHEALTH", "2000")); rpg.Value = "char"; bossNode.Add(rpg);
        var boss = Assert.IsType<CharacterObject>(world[world.Create(bossNode)]);
        var spawn = Assert.IsType<CharacterObject>(world[world.Create(Character("spawn", "DurzuSpawn", "0,0,10", 1))]);
        var attacker = Assert.IsType<CharacterObject>(world[world.Create(Character("attacker", "Character", "-50,0,10", 0))]);
        attacker.Rpg.GiveItem((RpgItem)new RpgFactory(files.RpgTemplates).Create("ice")!);
        attacker.Rpg.Inventories[0].Select(1, attacker.Rpg); attacker.Rpg.Inventories[0].Switch();
        world.Simulate(); return (world, boss, spawn, attacker);
    }
    private static void Cold(ServerWorld world, CharacterObject target, CharacterObject attacker)
        => world.Send(target.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: new DamageInfo(10, DamageType.Cold)));
    private static void Run(ServerWorld world, int ticks) { for (var i = 0; i < ticks; i++) { world.Simulate(); } }
    private static void Close(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < .001f, $"{expected} != {actual}");
}
