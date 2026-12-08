using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Game;
using Reclave.Game.Server;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int ProjectileCheck(string sbz1)
    {
        var templates = TemplateLibrary.Load(sbz1);
        var files = new ResourceManager(sbz1, templates);
        var classes = new ServerClassRegistry();
        GameServerClasses.Register(classes);
        CollisionInfo? impact = null;
        ProjectileObject? current = null;
        void Record(ProjectileObject shot, CollisionInfo hit)
        {
            if (ReferenceEquals(shot, current)) impact ??= hit;
        }
        foreach (var name in new[] { "Tracer", "Projectile_Tracer" })
            classes.Register(name, () => new RouteTracer(Record));
        classes.Register("BurstArrow", () => new RouteArrow(Record));
        foreach (var name in new[] { "Bouncer", "Projectile_Bouncer", "Bomb" })
            classes.Register(name, () => new RouteBouncer(Record));
        foreach (var name in new[] { "Homing", "Projectile_Homing" })
            classes.Register(name, () => new RouteHoming(Record));
        var candidates = templates.Names.Where(name => !KnownDeadTemplates.Contains(name))
            .Select(name =>
            {
                var request = new RegistryNode(name, "");
                request.SetValue("CLASSNAME", name);
                return (Name: name, Keys: templates.Evaluate(request));
            })
            .Where(item => classes.Create(item.Keys.GetValue("CLASSNAME") ?? "") is ProjectileObject shot
                && (shot is InstantObject || shot is TracerObject
                    && (item.Keys.GetValue("VELOCITY") ?? "").Split('-').Any(value => ObjectPlacement.ParseFloat(value) > 0)))
            .ToArray();
        var world = new ServerWorld(classes, files, new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        int passed = 0, cases = 0, failed = 0, bodyHits = 0, wallHits = 0, wallPasses = 0, excluded = 0, ownerGone = 0;
        foreach (var map in new[] { "Csd01", "Wilderness_II", "Deserted_Temple", "Zuranas_Mansion", "Vatar" })
        {
            var before = passed;
            foreach (var (name, keys) in candidates)
            {
                foreach (var route in new[] { "wall", "body", "owner-gone" })
                {
                    world.ChangeWorld(map);
                    var start = world.Objects.FirstOrDefault(obj => obj.ClassName.Equals("Info_Player_Start", StringComparison.OrdinalIgnoreCase));
                    if (start is null) return Fail(map + ": no player start for projectile routes");
                    var at = world.WorldMatrix(start.Index).Translation + new Vector3(0, 0, 1);
                    var owner = world.Create("template_paladin", Matrix4x4.CreateTranslation(at));
                    world.Send(owner, new ObjectMessage(GameMessages.Immortal, 1));
                    var matrix = Matrix4x4.Identity;
                    CharacterObject? target = null;
                    CollisionInfo expected;
                    if (route == "wall")
                    {
                        expected = CollisionInfo.Create();
                        matrix = Matrix4x4.CreateRotationY(MathF.PI / 2);
                        foreach (var offset in new[] { Vector3.Zero, new Vector3(64, 0, 0), new Vector3(-64, 0, 0),
                            new Vector3(0, 64, 0), new Vector3(0, -64, 0) })
                        {
                            matrix.Translation = at + offset + new Vector3(0, 0, 64);
                            var floor = CollisionInfo.Create() with { TraceMode = 2 };
                            if (world.Physics.IntersectLine(matrix.Translation, at + offset - new Vector3(0, 0, 128),
                                CollisionFlags.Projectile, (CollisionFlags)0xFFFF, (MediumFlags)0x0B, owner, true, ref floor)
                                && floor.IsHit && ((world[floor.Object]?.Core.Collision ?? CollisionFlags.None) & (CollisionFlags)0x7) != 0)
                            {
                                expected = floor;
                                break;
                            }
                        }
                        if (!expected.IsHit)
                        {
                            return Fail(map + ": no BSP floor for projectile routes");
                        }
                    }
                    else
                    {
                        var targetKeys = new RegistryNode("target", "");
                        targetKeys.SetValue("CLASSNAME", "Character");
                        targetKeys.SetValue("MODEL", @"players\knight\knight");
                        targetKeys.SetValue("PHYS_GHOST", "1");
                        targetKeys.SetValue("PHYS_NOGRAVITY", "1");
                        targetKeys.SetValue("PHYS_WIDTH", "13");
                        targetKeys.SetValue("PHYS_HEIGHT", "32");
                        targetKeys.SetValue("AI_ACTIVATED", "1");
                        foreach (var material in new[] { "SKIN", "CLOTH", "LEATHER", "CHAIN", "PLATE", "OTHER" })
                            targetKeys.SetValue("PROTECTION_FACTOR_" + material, "0, All=0");
                        target = (CharacterObject)world[world.Create(targetKeys, Matrix4x4.CreateTranslation(at + new Vector3(32, 0, 0)))]!;
                        world.Send(target.Index, new ObjectMessage(GameMessages.SetTeam, ((CharacterObject)world[owner]!).Team + 1));
                        // Ищем открытый короткий коридор у старта; не меняем BSP или ключи снаряда.
                        expected = CollisionInfo.Create();
                        var distance = Math.Max(32, ObjectPlacement.ParseFloat(keys.GetValue("STARTOFFSET") ?? "0") + 32);
                        foreach (var direction in new[] { Vector3.UnitX, Vector3.UnitY, -Vector3.UnitX, -Vector3.UnitY })
                        {
                            world.Physics.PlaceAt(target.Index, at + direction * distance);
                            foreach (var height in new[] { 35, 45, 25 })
                            {
                                var from = at + new Vector3(0, 0, height);
                                var to = from + direction * (distance + 16);
                                var hit = CollisionInfo.Create() with { TraceMode = 2 };
                                if (world.Physics.IntersectLine(from, to, CollisionFlags.Projectile, (CollisionFlags)0x27,
                                    (MediumFlags)0x0B, owner, true, ref hit) && hit.IsHit && hit.Object == target.Index
                                    && hit.HitCode < 70)
                                {
                                    expected = hit;
                                    matrix = Matrix4x4.CreateRotationZ(MathF.Atan2(direction.Y, direction.X));
                                    matrix.Translation = from;
                                    break;
                                }
                            }
                            if (expected.IsHit) break;
                        }
                        if (!expected.IsHit) return Fail(map + ": no posed body route for " + name);
                        if (target.IsWaitingForPlace || target.IsDead || target.State.Health != 100)
                            return Fail(map + ": invalid target for " + name);
                    }

                    impact = null;
                    var index = world.Create(name, matrix, owner, data: new EffectPassport
                    { WeaponDamage = 17, SpeedMode = 2, Fraction = 1 });
                    var shot = world[index] as ProjectileObject;
                    if (shot is null) return Fail(map + ": could not create " + name);
                    current = shot;
                    var wallIgnored = route == "wall" && ((shot.Core.Primitive != PrimitiveType.None
                        ? shot.Core.Physics.Intersection
                        : RouteTracer.ObjectMask(keys.GetValue("COLLISIONOBJECTS") ?? "world+characters")) & (CollisionFlags)0x7) == 0;
                    if (route != "wall" && shot.Core.Primitive != PrimitiveType.None
                        && (shot.Core.Physics.Intersection & CollisionFlags.Character) == 0)
                    {
                        excluded++;
                        continue;
                    }
                    if (route == "owner-gone" && shot is InstantObject)
                    {
                        excluded++;
                        continue; // Instant уже попал во время Create; это не полёт после смерти.
                    }
                    if (route == "owner-gone")
                    {
                        ((CharacterObject)world[owner]!).Die(-1, DamageType.None);
                        world.Destroy(owner);
                        var reused = world.Create("Ext_Model", Matrix4x4.CreateTranslation(at));
                        if (reused != owner || shot.Owner != -1) return Fail("owner slot was not safely reused");
                    }

                    // До таймаута, чтобы взрыв по времени не засчитался как попадание.
                    var budget = Math.Min(40, shot.DurationTicks < 0 ? 40 : Math.Max(0, shot.DurationTicks));
                    for (var tick = 0; tick < budget && !shot.IsDestroyed && impact is null
                        && (target is null || target.State.Health == 100) && !shot.IsStopped; tick++) world.Simulate();
                    cases++;
                    bool success;
                    if (wallIgnored)
                        success = impact is null && !shot.IsStopped && !shot.IsDestroyed
                            && world.WorldMatrix(shot.Index).Translation.Z < expected.Point.Z - 8;
                    else if (route == "wall")
                        success = impact is { IsHit: true } wallHit
                            && wallHit.Object == expected.Object
                            && ((world[wallHit.Object]?.Core.Collision ?? CollisionFlags.None) & (CollisionFlags)0x7) != 0
                            || shot is InstantObject && shot.IsStopped
                                && Vector3.Distance(world.WorldMatrix(shot.Index).Translation, expected.Point) < 32;
                    else
                        success = target!.State.Health < 100 && (impact is { IsHit: true } collision
                            ? collision.Object == target.Index && collision.HitCode < 70
                            : shot is InstantObject or HomingSkelAnimObject && shot.IsStopped
                                && Vector3.Distance(world.WorldMatrix(shot.Index).Translation, expected.Point) < 20);
                    if (success)
                    {
                        passed++;
                        if (wallIgnored) wallPasses++;
                        else if (route == "wall") wallHits++;
                        else bodyHits++;
                        if (route == "owner-gone") ownerGone++;
                    }
                    else
                    {
                        failed++;
                        Console.WriteLine(Invariant($"FAIL {map}/{name}/{route}: pos {world.WorldMatrix(shot.Index).Translation}, velocity {shot.Core.Velocity}, stopped {shot.IsStopped}, impact {impact?.Object}, health {target?.State.Health}, waiting {target?.IsWaitingForPlace}, duration {shot.DurationTicks}"));
                    }
                }
            }
            Console.WriteLine(Invariant($"{map}: {passed - before} projectile routes passed"));
        }
        Console.WriteLine(Invariant($"projectiles: {candidates.Length} templates, {passed}/{cases} routes, {wallHits} walls, {wallPasses} walls ignored by mask, {bodyHits} body hits ({ownerGone} after owner slot reuse), {excluded} intentional exclusions, {failed} failed"));
        return failed == 0 && cases > 0 ? PlayerProjectileRoutes(world) : 1;
    }

    // Тот же оружейный цикл, но дальняя цель и время до исходного предела BurstArrow.
    // BSP, скорость, гравитация, прицел и паспорт оружия не подменяются; стены могут прервать полёт.
    private static int PlayerProjectileRoutes(ServerWorld world)
    {
        int cases = 0, completed = 0, shots = 0, created = 0, removed = 0;
        float farthest = 0;
        var longest = 0f;
        foreach (var map in new[] { "Csd01", "Wilderness_II", "Deserted_Temple", "Zuranas_Mansion", "Vatar" })
        {
            world.ChangeWorld(map);
            var start = world.Objects.First(obj => obj.ClassName.Equals("Info_Player_Start", StringComparison.OrdinalIgnoreCase));
            var slot = world.AddPlayer(int.MaxValue - 1);
            var at = world.WorldMatrix(start.Index);
            at.Translation += Vector3.UnitZ;
            var player = world.Create(GameObject.DefaultCharacter, at, parameters: [slot.Slot]);
            var playerReference = world.Reference(player);
            world.SetPlayerObject(slot.Slot, player);
            world.Send(player, new ObjectMessage(GameMessages.Immortal, 1));
            world.Simulate();
            var check = new RangedFightCheck(world, player, minimumTargetDistance: 1024, settleTicks: 400);
            try
            {
                for (var tick = 0; tick < check.RequiredTicks && check.Failure is null; tick++)
                {
                    check.BeforeSimulate();
                    world.Simulate();
                    check.AfterSimulate();
                }

                Console.WriteLine(Invariant($"{map}: player routes {check.Summary()}, farthest {check.FarthestFlight:0.###} from actor, longest moving flight {check.LongestFlightTicks} ticks"));
                if (check.Failure is not null || check.Cases == 0 || check.Completed != check.Cases
                    || check.Skipped != 0 || check.Created != check.Removed)
                {
                    return Fail(map + ": " + (check.Failure ?? "incomplete player routes or remaining effects") + "; " + check.RemainingEffects);
                }

                cases += check.Cases;
                completed += check.Completed;
                shots += check.Shots;
                created += check.Created;
                removed += check.Removed;
                farthest = Math.Max(farthest, check.FarthestFlight);
                longest = Math.Max(longest, check.LongestFlightTicks);
            }
            finally
            {
                check.Dispose();
                world.Destroy(world.Resolve(playerReference));
                world.RemovePlayer(slot);
            }
        }

        Console.WriteLine(Invariant($"player routes: {completed}/{cases} cycles, {shots} shots, {created}/{removed} effects, farthest {farthest:0.###}, longest moving flight {longest} ticks"));
        return farthest > 256 && longest > 20 ? 0 : Fail("player routes did not exercise a long moving flight");
    }

    // Наблюдатели вызывают исходную обработку: физика и ключи шаблонов остаются настоящими.
    private sealed class RouteTracer(Action<ProjectileObject, CollisionInfo> record) : TracerObject
    {
        public static CollisionFlags ObjectMask(string value)
        {
            var mask = ParseObjectMask(value);
            return mask == CollisionFlags.None ? (CollisionFlags)0x27 : mask;
        }
        protected override int OnImpactMessage(in CollisionInfo hit) { record(this, hit); return base.OnImpactMessage(hit); }
        protected override int OnTraceImpact(in CollisionInfo hit) { record(this, hit); return base.OnTraceImpact(hit); }
    }
    private sealed class RouteArrow(Action<ProjectileObject, CollisionInfo> record) : BurstArrowObject
    {
        protected override int OnImpactMessage(in CollisionInfo hit) { record(this, hit); return base.OnImpactMessage(hit); }
        protected override int OnTraceImpact(in CollisionInfo hit) { record(this, hit); return base.OnTraceImpact(hit); }
    }
    private sealed class RouteBouncer(Action<ProjectileObject, CollisionInfo> record) : BouncerObject
    {
        protected override int OnImpactMessage(in CollisionInfo hit) { record(this, hit); return base.OnImpactMessage(hit); }
        protected override int OnTraceImpact(in CollisionInfo hit) { record(this, hit); return base.OnTraceImpact(hit); }
    }
    private sealed class RouteHoming(Action<ProjectileObject, CollisionInfo> record) : HomingObject
    {
        protected override int OnImpactMessage(in CollisionInfo hit) { record(this, hit); return base.OnImpactMessage(hit); }
        protected override int OnTraceImpact(in CollisionInfo hit) { record(this, hit); return base.OnTraceImpact(hit); }
    }
}
