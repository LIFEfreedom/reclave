using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Client;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;
using Reclave.Protocol;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class EffectTests
{
    [Fact]
    public void RandomModelsAndSpawnCountsStayInsideBothInclusiveLimits()
    {
        var world = World();
        var models = new HashSet<string>();
        var counts = new HashSet<int>();
        for (var iteration = 0; iteration < 64; iteration++)
        {
            var model = world.Create(TestWorld.Node("effect", ("CLASSNAME", "Ext_Model"),
                ("RANDMODEL", @"effects\spark,3")));
            var name = world.Resources.NameOf(world[model]!.Core.Model0);
            Assert.True(name is @"XMD:effects\spark1" or @"XMD:effects\spark2" or @"XMD:effects\spark3");
            models.Add(name);
            world.Destroy(model);
            var spawn = world.Create(TestWorld.Node("spawn", ("CLASSNAME", "Explosion_Spawn"),
                ("SPAWN", "Counter"), ("MINSPAWN", "2"), ("MAXSPAWN", "4")));
            world.Simulate();
            var references = Assert.IsType<ExplosionSpawnObject>(world[spawn]).Spawned;
            Assert.InRange(references.Count, 2, 4);
            counts.Add(references.Count);
            foreach (var reference in references) world.Destroy(world.Resolve(reference));
            world.Destroy(spawn);
        }
        Assert.Equal(3, models.Count);
        Assert.Contains(2, counts);
        Assert.Contains(4, counts);
    }

    [Fact]
    public void ExtModelKeepsItsLoopAndLivesThroughDurationTick()
    {
        var world = World();
        var index = world.Create(TestWorld.Node("effect", ("CLASSNAME", "Ext_Model"), ("DURATION", "0.1"),
            ("SOUND", "existing"), ("RANDMODEL", @"effects\spark,3")));
        var effect = Assert.IsType<ExtModelObject>(world[index]);
        Assert.Equal(2, effect.DurationTicks);
        Assert.Equal("SND:existing", world.Resources.NameOf(effect.Core.Sound0));
        Assert.True(world.Resources.NameOf(effect.Core.Model0) is @"XMD:effects\spark1" or @"XMD:effects\spark2" or @"XMD:effects\spark3");

        world.Simulate();
        world.Simulate();
        Assert.Same(effect, world[index]);
        world.Simulate();
        Assert.Null(world[index]);
    }

    [Fact]
    public void DamageAddsTheWeaponsDamageAndUsesSkillOver255()
    {
        var factory = Factory();
        var characterNode = new RegistryNode("RPGOBJECT", "char");
        characterNode.Add(new RegistryNode("SKILL_BOW", "0.5"));
        var character = Assert.IsType<RpgChar>(factory.Create(characterNode));
        var weapon = Assert.IsType<RpgWeapon>(factory.Create("test_bow"));
        var world = World();
        var passport = new EffectPassport
        {
            Character = character,
            Weapon = weapon,
            WeaponDamage = weapon.Damage,
            WeaponDamageType = weapon.DamageType,
        };
        var index = world.Create(TestWorld.Node("damage", ("CLASSNAME", "Damage"), ("DAMAGE", "50, fire")),
            Matrix4x4.Identity, data: passport);
        var damage = Assert.IsType<DamageObject>(world[index]);
        Assert.Equal(50, damage.Damage.Amount);
        Assert.Equal(DamageType.Fire | DamageType.Pierce, damage.Damage.Type);

        var noSkill = Assert.IsType<RpgWeapon>(factory.Create("test_unskilled"));
        var zero = world.Create(TestWorld.Node("damage", ("CLASSNAME", "Damage"), ("DAMAGE", "50")), Matrix4x4.Identity,
            data: passport with { Weapon = noSkill, WeaponDamage = noSkill.Damage });
        Assert.Equal(100, Assert.IsType<DamageObject>(world[zero]).Damage.Amount);
    }

    [Fact]
    public void RadiusDamageAttenuatesAndHonorsExclusions()
    {
        var world = World();
        var center = Character(world, "0,0,1");
        var excluded = Character(world, "0,40,1");
        var wave = new RadiusDamageInfo(new Vector3(0, 0, 1), 100, DamageType.None, 100, 0);
        EffectArea.SendRadius(world, wave, -1, world.Reference(excluded.Index));

        Assert.Equal(0, center.State.Health);
        Assert.Equal(100, excluded.State.Health);

        var edgeWorld = World();
        var edge = Character(edgeWorld, "63,0,1");
        EffectArea.SendRadius(edgeWorld, wave, -1);
        Assert.InRange(edge.State.Health, 49, 51);
    }

    [Fact]
    public void RadiusDamageBreaksANamedTriggerDestroyAtZeroHitPoints()
    {
        var world = World();
        var trigger = world.Create(TestWorld.Node("crate", ("CLASSNAME", "Trigger_Destroy"),
            ("TARGETNAME", "crate"), ("HITPOINTS", "100"), ("ORIGIN", "0,0,0"),
            ("PHYSPRIM0", "BOX,10,10,10,0,0,0,0,trigger,0")));
        var explosion = TestWorld.Node("explosion", ("CLASSNAME", "Explosion"), ("SHOCKWAVE", "100, 0, 50, crush"));

        world.Create(explosion, Matrix4x4.Identity);
        Assert.NotNull(world[trigger]);
        Assert.False(world[trigger]!.IsDestroyed);
        world.Create(explosion, Matrix4x4.Identity);
        Assert.Null(world[trigger]);
    }

    [Fact]
    public void ExplosionStoresCameraShakeOnCharactersInItsSmallCube()
    {
        var world = World();
        var character = Character(world, "20,0,1");

        world.Create(TestWorld.Node("explosion", ("CLASSNAME", "Explosion"),
            ("CAMERASHAKE", "128, 4, 0.5, 3")), Matrix4x4.Identity);

        // The range only picks the targets (GC:10152EE0 keeps strength, ticks and speed).
        Assert.Equal(4, character.State.ShakeStrength);
        Assert.Equal(10u, character.State.ShakeDuration);
        Assert.Equal(3, character.State.ShakeSpeed);
        Assert.Equal(character.State.Clock, character.State.ShakeStart);
    }

    [Fact]
    public void PainBoxKeepsFiveVictimsAndRepeatsOnTheExactInterval()
    {
        var world = World();
        var victims = Enumerable.Range(0, 6).Select(i => Character(world, $"{i * 32},0,1")).ToArray();
        var index = world.Create(TestWorld.Node("pain", ("CLASSNAME", "PainBox"), ("DAMAGE", "10,,0.1")));
        var pain = Assert.IsType<PainBoxObject>(world[index]);

        foreach (var victim in victims)
        {
            world.Send(index, new ObjectMessage(PhysicsMessages.Intersection, victim.Index));
        }

        Assert.Equal(5, pain.VictimCount);
        Assert.All(victims, victim => Assert.Equal(90, victim.State.Health));
        world.Send(index, new ObjectMessage(PhysicsMessages.Intersection, victims[^1].Index));
        Assert.Equal(90, victims[^1].State.Health);
        world.Simulate();
        world.Simulate();
        world.Send(index, new ObjectMessage(PhysicsMessages.Intersection, victims[^1].Index));
        Assert.Equal(80, victims[^1].State.Health);
    }

    [Fact]
    public void StaffShockwaveDamagesOnItsFirstRefreshThenEveryInterval()
    {
        // GC:100D73A0: the countdown starts at 0, so the first refresh damages; the period is the
        // interval (R15 no. 4; the original's is interval + 1).
        var world = World();
        var victim = Character(world, "0,0,1");
        var index = world.Create(TestWorld.Node("wave", ("CLASSNAME", "StaffShockwave"),
            ("RADIUS", "20"), ("RADIUSGROWTH", "20"), ("FORCE", "0"), ("DAMAGE", "10,,0.1")),
            Matrix4x4.CreateTranslation(0, 0, 1));
        var wave = Assert.IsType<StaffShockwaveObject>(world[index]);

        world.Simulate();
        Assert.Equal(1, wave.CurrentRadius);
        Assert.Equal(90, victim.State.Health);
        world.Simulate();
        Assert.Equal(2, wave.CurrentRadius);
        Assert.Equal(90, victim.State.Health);
        world.Simulate();
        Assert.Equal(3, wave.CurrentRadius);
        Assert.Equal(80, victim.State.Health);
    }

    [Fact]
    public void AGrowingWaveNeverDamagesAtItsFullRadiusWhenItDiesFirst()
    {
        // quakestrike: 600 units/s up to 600, 1 s, every 0.5 s - hits at radius 30 and 330 only.
        var world = World();
        var near = Character(world, "300,0,1"); var far = Character(world, "450,0,1");
        var wave = Assert.IsType<StaffShockwaveObject>(world[world.Create(TestWorld.Node("wave", ("CLASSNAME", "StaffShockwave"),
            ("RADIUS", "600"), ("RADIUSGROWTH", "600"), ("FORCE", "0"), ("DURATION", "1"), ("DAMAGE", "300,,0.5")),
            Matrix4x4.CreateTranslation(0, 0, 1))]);
        for (var i = 0; i < 40 && !wave.IsDestroyed; i++) { world.Simulate(); }
        Assert.True(near.State.Health < 100);
        Assert.Equal(100, far.State.Health);
    }

    [Theory]
    [InlineData(null)] [InlineData("0")] [InlineData("-20")]
    public void StaffShockwaveWithoutPositiveGrowthUsesFullRadiusAndHitsMultipleTargets(string? growth)
    {
        var world = World(); var near = Character(world, "20,0,1"); var other = Character(world, "-40,0,1");
        var outside = Character(world, "200,0,1");
        var keys = TestWorld.Node("wave", ("CLASSNAME", "StaffShockwave"),
            ("RADIUS", "100"), ("FORCE", "0"), ("DAMAGE", "50,,0.05"));
        if (growth is not null) keys.SetValue("RADIUSGROWTH", growth);
        var wave = Assert.IsType<StaffShockwaveObject>(world[world.Create(keys)]);
        world.Simulate();
        Assert.Equal(100, wave.CurrentRadius);
        Assert.True(near.State.Health < 100); Assert.True(other.State.Health < 100);
        Assert.Equal(100, outside.State.Health);
    }

    [Fact]
    public void AttachModelRejectsALethalHeadHitAndDamagesAnAcceptedCarrier()
    {
        var world = World();
        var victim = Character(world, "0,0,1");
        var refused = new EffectPassport
        {
            Collision = CollisionInfo.Create() with { IsHit = true, Object = victim.Index, Node = 20, HitCode = 3 },
        };
        var keys = TestWorld.Node("arrow", ("CLASSNAME", "AttachModel"), ("ATTACHTYPE", "leathal"),
            ("ALLOWATTACHEDONLY", "1"), ("DAMAGE", "10,,0.1"));
        Assert.Equal(-1, world.Create(keys, Matrix4x4.Identity, data: refused));

        var accepted = refused with
        {
            Collision = refused.Collision!.Value with { Node = 1, HitCode = 0 },
        };
        var index = world.Create(keys, Matrix4x4.Identity, data: accepted);
        Assert.Equal(victim.Index, Assert.IsType<AttachModelObject>(world[index]).Carrier);
        world.Simulate();
        world.Simulate();
        Assert.Equal(90, victim.State.Health);
        world.Simulate();
        Assert.Equal(90, victim.State.Health);
        world.Simulate();
        Assert.Equal(80, victim.State.Health);
    }

    [Fact]
    public void AttachModelClientFollowsServerCoreUpdates()
    {
        using var harness = new Harness(1, level:
        [
            TestWorld.Node("effect", ("CLASSNAME", "AttachModel"), ("ORIGIN", "1,2,3")),
        ]);
        harness.Load();
        var server = Assert.IsType<AttachModelObject>(harness.World.Objects.Single(obj => obj is AttachModelObject));
        var client = harness.Clients[0].World;
        Assert.IsType<AttachModelClient>(client[server.Index]!.Class);

        harness.World.Physics.PlaceAt(server.Index, new Vector3(10, 20, 30));
        harness.Frame();

        Assert.Equal(harness.World.WorldMatrix(server.Index).Translation,
            client[server.Index]!.WorldMatrix.Translation);
    }

    [Fact]
    public void ExplosionSpawnUsesAnInclusiveConfiguredCount()
    {
        var world = World();
        var index = world.Create(TestWorld.Node("spawn", ("CLASSNAME", "Explosion_Spawn"),
            ("SPAWN", "Counter"), ("MINSPAWN", "2"), ("MAXSPAWN", "4"), ("SPAWNDELAY", "0")));
        var spawn = Assert.IsType<ExplosionSpawnObject>(world[index]);

        world.Simulate();

        Assert.InRange(spawn.Spawned.Count, 2, 4);
        Assert.All(spawn.Spawned, reference => Assert.True(world.Resolve(reference) >= 0));
    }

    // ReviewV2 #140: a reset that cannot make a gnome solid telefrags it (GC:100D7CA0 sends
    // Ghost, and on a 0 answer Telefrag from itself); without the answer check the gnome stays a
    // bodyless ghost until the end of the map. Two speedless spawns share one spot in one tick,
    // so the second can never go solid — with no physics ticks in between, nothing can drift.
    [Fact]
    public void ExplosionSpawnResetTelefragsAGnomeThatCannotGoSolid()
    {
        var world = World();
        var index = world.Create(TestWorld.Node("spawn", ("CLASSNAME", "Explosion_Spawn"),
            ("ORIGIN", "0,30,1"), ("SPAWN", "Character"), ("MINSPAWN", "2"), ("MAXSPAWN", "2"),
            ("MINSPEED", "0"), ("MAXSPEED", "0"), ("SPAWNDELAY", "0"), ("RESETCHARDELAY", "0.05")));
        world.Simulate();

        var spawn = Assert.IsType<ExplosionSpawnObject>(world[index]);
        Assert.Equal(2, spawn.Spawned.Count);
        var secondIndex = world.Resolve(spawn.Spawned[1]);
        Assert.True(secondIndex >= 0);
        Assert.True(Assert.IsType<CharacterObject>(world[secondIndex]).IsDead);

        // The first gnome went solid and mortal instead: alive, no Ghost flag, immunity
        // cleared, and it actually takes damage.
        var firstIndex = world.Resolve(spawn.Spawned[0]);
        Assert.True(firstIndex >= 0);
        var first = Assert.IsType<CharacterObject>(world[firstIndex]);
        Assert.False(first.IsDead);
        Assert.Equal(0, (int)(first.Core.Flags & CharacterFlags.Ghost));
        Assert.False(first.IsImmune);
        var health = first.Rpg.Attribute("health").Current;
        world.Send(firstIndex, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(10, DamageType.Suffocate)));
        Assert.Equal(health - 10, first.Rpg.Attribute("health").Current);
    }

    // ReviewV2 #140: DURATION one tick short of SPAWNDELAY + RESETCHARDELAY still resets (the
    // lifetime check runs after the reset, as 100DA7F0 runs at the end of 100D7CA0).
    [Fact]
    public void ExplosionSpawnResetStillHappensWhenDurationEndsOnResetTick()
    {
        var world = World();
        var index = world.Create(TestWorld.Node("spawn", ("CLASSNAME", "Explosion_Spawn"),
            ("ORIGIN", "0,30,1"), ("SPAWN", "Character"), ("MINSPAWN", "1"), ("MAXSPAWN", "1"),
            ("MINSPEED", "0"), ("MAXSPEED", "0"), ("SPAWNDELAY", "0"), ("RESETCHARDELAY", "0.5"),
            ("DURATION", "0.46")));
        var spawn = Assert.IsType<ExplosionSpawnObject>(world[index]);
        Assert.Equal(9, spawn.DurationTicks);
        for (var tick = 0; tick < 12; tick++)
        {
            world.Simulate();
        }

        Assert.Null(world[index]);
        var gnomeIndex = world.Resolve(Assert.Single(spawn.Spawned));
        Assert.True(gnomeIndex >= 0);
        var gnome = Assert.IsType<CharacterObject>(world[gnomeIndex]);
        Assert.False(gnome.IsDead);
        Assert.Equal(0, (int)(gnome.Core.Flags & CharacterFlags.Ghost));
        Assert.Equal(1, (gnome.Core.Data3 >> 12) & 0xF);
    }

    [Fact]
    public void SeededCombatAndEmitterReplayTheSameStateBytesAfterEveryTick()
    {
        var first = Replay();
        var second = Replay();
        Assert.Equal(first.Length, second.Length);
        for (var tick = 0; tick < first.Length; tick++)
        {
            Assert.Equal(first[tick], second[tick]);
        }

        static byte[][] Replay()
        {
            var world = World();
            var target = Character(world, "0,30,1");
            target.Rpg.Attribute("maxhealth").Current = target.Rpg.Attribute("health").Current = 10000;
            var emitter = world.Create(TestWorld.Node("emitter", ("CLASSNAME", "Emitter"),
                ("SPAWN", "BurstArrow"), ("QUANTITY", "8"), ("WIDTH", "32"),
                ("VELOCITY", "10"), ("DISTORTION", "0.01")));
            var states = new byte[80][];
            for (var tick = 0; tick < states.Length; tick++)
            {
                if (tick % 10 == 0)
                {
                    world.Send(emitter, new ObjectMessage(ObjectMessages.Impulse));
                    world.Create(TestWorld.Node("wave", ("CLASSNAME", "StaffShockwave"),
                        ("DURATION", "0.5"), ("RADIUS", "100"), ("RADIUSGROWTH", "200"),
                        ("DAMAGE", "3,,0.1")), Matrix4x4.Identity);
                }

                world.Create(TestWorld.Node("effect", ("CLASSNAME", "Ext_Model"),
                    ("DURATION", "0.1-0.3"), ("RANDMODEL", @"effects\spark,3"), ("RANDANIM0", "1")));
                world.Simulate();
                var writer = new NetWriter(1024);
                foreach (var obj in world.Objects.OrderBy(obj => obj.Index))
                {
                    writer.WriteInt32(obj.Index);
                    writer.WriteUInt16(obj.Generation);
                    writer.WriteInt32(obj.Guid);
                    writer.WriteInt32(obj.Owner);
                    var baseline = default(ObjectCore);
                    ObjectCore.WriteDelta(ref writer, in obj.Core, in baseline);
                    if (obj is CharacterObject character)
                    {
                        var stateBaseline = default(Reclave.Game.Characters.CharacterState);
                        Reclave.Game.Characters.CharacterState.WriteDelta(ref writer, in character.State, in stateBaseline);
                    }
                }

                states[tick] = writer.Written.ToArray();
            }

            Assert.True(target.State.Health < 10000);
            Assert.Equal(64, Assert.IsType<EmitterObject>(world[emitter]).Emitted.Count);
            return states;
        }
    }

    private static ServerWorld World()
    {
        var world = new ServerWorld(TestWorld.ServerClasses(), TestWorld.Files(), new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld("Effects", [TestWorld.Node("WORLDSPAWN", ("CLASSNAME", "WORLDSPAWN"), ("BSPMODELINDEX", "0"))]);
        return world;
    }

    private static RpgFactory Factory()
    {
        var bow = TestWorld.Node("test_bow", ("RPGCLASS", "summon"), ("DAMAGE", "50, pierce"), ("SKILL", "bow"));
        var unskilled = TestWorld.Node("test_unskilled", ("RPGCLASS", "summon"), ("DAMAGE", "50"), ("SKILL", "-1"));
        return new RpgFactory(TemplateLibrary.FromNodes([bow, unskilled]));
    }

    private static CharacterObject Character(ServerWorld world, string origin)
    {
        var keys = TestWorld.Node("character", ("CLASSNAME", "Character"), ("ORIGIN", origin),
            ("PHYS_WIDTH", "13"), ("AI_ACTIVATED", "1"));
        var rpg = TestWorld.Node("RPGOBJECT", ("ATTRIB_HEALTH", "100"), ("ATTRIB_MAXHEALTH", "100"));
        rpg.Value = "char";
        keys.Add(rpg);
        return Assert.IsType<CharacterObject>(world[world.Create(keys)]);
    }
}
