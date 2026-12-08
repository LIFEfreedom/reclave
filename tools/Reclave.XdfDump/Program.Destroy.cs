using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;

namespace Reclave.XdfDump;

internal static partial class Program
{
    // Проверяем реальные объёмы и скрипты отдельно: взрыв в центре объёма, без прямого 0x102.
    private static int DestroyCheck(string sbz1)
    {
        var files = new ResourceManager(sbz1, TemplateLibrary.Load(sbz1));
        var classes = new ServerClassRegistry();
        GameServerClasses.Register(classes);
        var world = new ServerWorld(classes, files, new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        var root = Path.Combine(sbz1, "Worlds");
        int maps = 0, cases = 0, destroyed = 0, explosions = 0, failed = 0, most = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*.xw", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.ChangeExtension(Path.GetRelativePath(root, file), null);
            world.ChangeWorld(name);
            var indices = world.Objects.OfType<TriggerDestroyObject>().Select(obj => obj.Index).ToArray();
            if (indices.Length == 0)
            {
                continue;
            }

            maps++;
            int mapDestroyed = 0, mapExplosions = 0;
            foreach (var index in indices)
            {
                // Новый исходный мир для каждого объёма: соседний TARGET не должен пройти за него.
                world.ChangeWorld(name);
                var target = (TriggerDestroyObject)world[index]!;
                var health = target.HitPoints;
                var bounds = world.Physics.Bounds(index);
                var center = (bounds.Min + bounds.Max) * 0.5f;
                var attempts = 0;
                while (!target.IsDestroyed && (attempts == 0 || target.HitPoints > 0) && attempts < 32)
                {
                    var before = target.HitPoints;
                    world.Create("explosion_bomb_normal", Matrix4x4.CreateTranslation(center));
                    attempts++;
                    if (!target.IsDestroyed && target.HitPoints >= before)
                    {
                        break;
                    }
                }

                cases++;
                explosions += attempts;
                mapExplosions += attempts;
                most = Math.Max(most, attempts);
                if (target.HitPoints <= 0 || target.IsDestroyed)
                {
                    destroyed++;
                    mapDestroyed++;
                }
                else
                {
                    failed++;
                    Console.WriteLine(Invariant($"FAIL {name}: trigger {index} '{target.Name}', HP {health}->{target.HitPoints}, {attempts} bomb waves"));
                }
            }

            Console.WriteLine(Invariant($"{name}: {mapDestroyed}/{indices.Length} destroyables, {mapExplosions} bomb waves"));
        }

        Console.WriteLine(Invariant($"destroy: {maps} worlds, {destroyed}/{cases} volumes, {explosions} bomb waves, most {most} per volume, {failed} failed"));
        return failed == 0 && cases > 0 ? 0 : 1;
    }

    private static int ProjectileTriggerCheck(string sbz1)
    {
        const string map = "Zuranas_Mansion";
        var files = new ResourceManager(sbz1, TemplateLibrary.Load(sbz1));
        var classes = new ServerClassRegistry();
        GameServerClasses.Register(classes);
        classes.Register("trigger_ext", () => new ObservedProjectileTrigger());
        classes.Register("bomb", () => new ObservedBomb());
        var world = new ServerWorld(classes, files, new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
        world.ChangeWorld(map);
        var sources = files.GetWorld(map)!.Objects.Select((node, index) => (node, index))
            .Where(source => source.node.GetValue("INTERSECTIONFLAGS")?.Contains("Projectile", StringComparison.OrdinalIgnoreCase) == true)
            .ToArray();
        if (sources.Length != 6) return Fail(Invariant($"{map}: expected six source projectile triggers, found {sources.Length}"));
        var triggers = sources.Select(source =>
        {
            var model = world.Resources.WorldModel(KeyFlags.Number(source.node.GetValue("BSPMODELINDEX") ?? "-1"));
            var target = world.Objects.OfType<ObservedProjectileTrigger>().Single(trigger => trigger.Core.Physics.Model == model);
            var controller = SimpleMessage.Parse(source.node.GetValue("MESSAGE_INSTANT0") ?? "").Target;
            return (Source: source.index, Index: target.Index, Controller: controller,
                Notification: (target.IntersectNotify & CollisionFlags.Projectile) != 0);
        }).ToArray();

        int passed = 0, cases = 0;
        foreach (var trigger in triggers)
        {
            // Ищем короткий вход в настоящий объём. Перед каждой попыткой восстанавливаем мир;
            // физический бокс подтверждает маршрут, который затем повторяют стрела и бомба.
            Vector3 route = default;
            foreach (var direction in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY,
                         -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
            {
                if (Probe(trigger.Source, trigger.Index, trigger.Controller,
                    trigger.Notification ? "box" : "arrow", direction, searching: true))
                {
                    route = direction;
                    break;
                }
            }

            cases += 4;
            if (route == default)
            {
                Console.WriteLine(Invariant($"FAIL {map}: trigger {trigger.Source}, no route activates its script"));
                continue;
            }

            passed++;
            if (Probe(trigger.Source, trigger.Index, trigger.Controller, trigger.Notification ? "arrow" : "box", route)) passed++;
            if (Probe(trigger.Source, trigger.Index, trigger.Controller, "bomb", route)) passed++;
            if (Probe(trigger.Source, trigger.Index, trigger.Controller, "point", route)) passed++;
        }

        Console.WriteLine(Invariant($"projectile triggers: {map}, {triggers.Length} volumes, {passed}/{cases} cases"));
        return passed == cases ? 0 : 1;

        bool Probe(int source, int index, string controller, string mode, Vector3 direction, bool searching = false)
        {
            world.ChangeWorld(map);
            var target = (ObservedProjectileTrigger)world[index]!;
            var destroyable = target.Flags.HasFlag(TriggerExtFlags.Destroyable);
            var receiver = world.FindRandom(controller);
            var skeleton = controller.StartsWith("SKEL", StringComparison.Ordinal) && controller.EndsWith("CTRL", StringComparison.Ordinal)
                ? world.FindRandom(controller[..^4]) as CharacterObject : null;
            if (receiver is null || receiver is AttachObject { IsRunning: true }
                || receiver is MergedSolidObject mergedBefore && mergedBefore.Core.Model0 == 0
                || skeleton is { IsWaitingToSpawn: false }) return false;
            var bounds = world.Physics.Bounds(index);
            var center = (bounds.Min + bounds.Max) * 0.5f;
            var keys = new RegistryNode("trigger-check", "");
            keys.SetValue("CLASSNAME", mode switch
            {
                "arrow" => "projectile_burstarrow_normal",
                "bomb" => "projectile_bomb_normal",
                _ => "Projectile",
            });
            keys.SetValue("VELOCITY", mode == "point" ? "0" : "20");
            keys.SetValue("GRAVITY", "0");
            if (mode == "box")
            {
                keys.SetValue("DAMAGE", "10");
                keys.SetValue("PHYSPRIM0", "BOX,1,1,1,0,0,0,,PROJECTILE,WORLD+PHYSMODEL+PHYSOBJECT");
            }
            if (mode == "point") keys.SetValue("PHYSPRIM0", "POINT,0,0,0,0,0,0,,PROJECTILE,0");
            var matrix = Matrix4x4.CreateRotationY(-MathF.Asin(direction.Z))
                * Matrix4x4.CreateRotationZ(MathF.Atan2(direction.Y, direction.X));
            matrix.Translation = mode == "point" ? center : center - direction * 40;
            var owner = world.Create("Ext_Model", Matrix4x4.Identity);
            if (world[world.Create(ObjectPlacement.WithMatrix(keys, matrix), owner: owner)] is not ProjectileObject shot) return false;
            var primitive = shot.Core.Primitive;
            var selected = false;
            var touching = false;
            if (mode == "point")
            {
                var selection = world.Physics.PushEmptySelection();
                try
                {
                    var query = target.Core.Physics;
                    query.Intersection = CollisionFlags.Projectile;
                    world.Physics.SelectIntersecting(selection, world.WorldMatrix(index), query);
                    selected = world.Physics.GetSelection(selection).Contains(shot.Index);
                    touching = world.Physics.Touches(index, shot.Index) && world.Physics.Touches(shot.Index, index);
                }
                finally
                {
                    world.Physics.PopSelection();
                }
            }
            var bounced = false;
            for (var tick = 0; tick < 10 && !shot.IsDestroyed; tick++)
            {
                world.Simulate();
                bounced |= shot is ObservedBomb bomb && bomb.BouncedOff.Contains(index)
                    && Vector3.Dot(shot.Core.Velocity, direction) < -0.01f;
            }

            // Проверка объёма не должна завершаться побочной волной тайм-аута бомбы. Оставшиеся
            // тики нужны только настоящему ENGINE_PATH: Skel4 будит персонажа через 1,1 с.
            if (!shot.IsDestroyed) world.Destroy(shot.Index);
            for (var tick = 0; tick < 26; tick++) world.Simulate();

            var fired = target.Activators.Contains(shot.Index) || target.Activators.Contains(owner);
            var notification = (target.IntersectNotify & CollisionFlags.Projectile) != 0;
            // Бокс наносит 10 прямого урона. У настоящей бомбы BOUNCE_DAMAGE=0:
            // от твёрдого Destroyable она отскакивает, не входя в объём уведомления.
            var expected = mode switch
            {
                "arrow" => destroyable,
                "bomb" => !destroyable && notification,
                // Нулевая скорость не делает шаг движения/уведомление: отличие относится
                // к геометрическим Touches/SelectIntersecting, а не к автоматическому Fire.
                "point" => false,
                _ => destroyable || notification,
            };
            var script = receiver switch
            {
                AttachObject attach => attach.IsRunning,
                MergedSolidObject merged => merged.Core.Model0 == 0,
                _ => false,
            };
            var awakened = skeleton is { IsWaitingToSpawn: false } && skeleton.Core.Primitive != PrimitiveType.None;
            var correct = fired == expected && script == expected && (skeleton is null || awakened == expected)
                && (mode != "arrow" || !destroyable || target.IsDestroyed)
                && (mode != "bomb" || bounced == destroyable)
                && (mode != "point" || primitive == (destroyable ? PrimitiveType.None : PrimitiveType.Point)
                    && selected == !destroyable && touching == !destroyable);
            if (correct || !searching)
            {
                Console.WriteLine(Invariant($"{(correct ? "PASS" : "FAIL")} {map}: source {source}, {mode}, primitive={primitive}, destroyable={destroyable}, fired={fired}, script={script}, spawned={awakened}, bounced={bounced}, selected={selected}, touching={touching}, route={direction}"));
            }

            return correct;
        }
    }

    // Обёртка наблюдает реальный Fire, не заменяет его сообщения или условия срабатывания.
    private sealed class ObservedProjectileTrigger : TriggerExtObject
    {
        public List<int> Activators { get; } = [];
        protected override void Fire(int activator)
        {
            base.Fire(activator);
            Activators.Add(activator);
        }
    }

    private sealed class ObservedBomb : BouncerObject
    {
        public HashSet<int> BouncedOff { get; } = [];

        protected override int OnImpactMessage(in CollisionInfo hit)
        {
            var result = base.OnImpactMessage(hit);
            if (result == 0) BouncedOff.Add(hit.Object);
            return result;
        }
    }
}
