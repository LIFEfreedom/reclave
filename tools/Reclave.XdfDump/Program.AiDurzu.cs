using System.Numerics;
using Reclave.Diagnostics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Game.Server.Rpg;
using Reclave.Game.Characters;

namespace Reclave.XdfDump;

internal static partial class Program
{
    // Автономные атаки на исходных ресурсах; попадания Frost Sword подаются сообщениями.
    private static void CheckDurzuScripts(string sbz1, bool network = false, bool measure = false)
    {
        var templates = TemplateLibrary.Load(sbz1); var first = Run(network); var second = Run(network);
        if (network) { CheckBossParity(first, Run(false), "Durzu"); }
        Require(first.Count == second.Count && first.Zip(second).All(p => p.First.AsSpan().SequenceEqual(p.Second)), "Durzu: повтор различается");
        Console.WriteLine($"ai-check durzu: Outland_Wastes, 18 размещений; SpawnBall/лава/QuakeFist; Explosion_Spawn → гном → Cold/Cold → Special → добивание → Wingamer/0x128;1; SHA-256 {first.Count} тактов × 2 совпадает");
        List<byte[]> Run(bool withNetwork)
        {
            var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
            var world = new ServerWorld(classes, new ResourceManager(sbz1, templates), new ServerOptions { PauseUntilLoaded = false, Seed = 1 });
            using var measured = new TickMeasure("Durzu/resource-route", measure);
            using var mirrors = withNetwork ? new BossMirrors(world, sbz1) : null;
            world.ChangeWorld("Outland_Wastes"); var snapshots = new List<byte[]>(); Step();
            var boss = world.Objects.OfType<CharacterObject>().Single(c => c.Ai.CoreType == "DURZU");
            var game = (GameObject)world[ServerWorld.GameObjectIndex]!;
            Require(world.Objects.OfType<CharacterObject>().Count(c => c.Ai.CoreType == "DURZUSPAWN") == 18, "Durzu: перепись гномов изменилась");
            Require(boss.Rpg.Attribute("health").Current == 2000 && boss.Ai.Immortal == 1, "Durzu: неверные HP/immortal");
            world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 2)); boss.Brain.Wake();
            var node = new RegistryNode("ice_attacker", "");
            foreach (var (key, value) in new[] { ("CLASSNAME", "Character"), ("TARGETNAME", "ice_attacker"), ("TEAM", "0"), ("AI_ACTIVATED", "1"),
                ("MODEL", @"players\Knight\Knight"), ("ANIMLIST", "Anim_Paladin"), ("PHYS_WIDTH", "16"), ("PHYS_HEIGHT", "32"),
                ("AI_BEHAVIOUR", "Hold"), ("PHYS_NOGRAVITY", "1"), ("AI_SIGHT", "0"), ("AI_HEARING", "0") }) { node.Add(new(key, value)); }
            var rpg = new RegistryNode("RPGOBJECT", "char"); rpg.Add(new("WEAPON_SWORD_FROST", "")); node.Add(rpg);
            var targetMatrix = world.WorldMatrix(boss.Index);
            targetMatrix.Translation += new Vector3(targetMatrix.M11, targetMatrix.M12, 0) * 400;
            var attacker = (CharacterObject)world[world.Create(node, targetMatrix)]!; Step();
            // Оружие ядра заполняется первым активным обновлением после Wake.
            Require(boss.Brain.Weapons.Select(w => w.Class).Order().SequenceEqual([6, 35, 38]), "Durzu: отсутствует ресурсное оружие");
            world.Send(attacker.Index, new ObjectMessage(GameMessages.AiImpulse, 2));
            Require(attacker.Rpg.Inventories[0].Equipped is RpgWeapon frost && (frost.DamageType & DamageType.Cold) != 0, "Durzu: оружие не ледяное");
            world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 78));
            var fired = false;
            for (var i = 0; i < 200 && !fired; i++)
            {
                boss.Brain.Knowledge.Entry(attacker).Set(AiFact.Spotted, true); Step();
                fired = world.Objects.OfType<ProjectileObject>().Any(p => p.TemplateName.Equals("lavaball_spawn", StringComparison.OrdinalIgnoreCase));
            }
            if (!fired)
            {
                boss.Brain.WriteDiagnostics(Console.Error);
                var from = boss.Brain.Knowledge.Eye(boss); var to = boss.Brain.Knowledge.Eye(attacker);
                var info = CollisionInfo.Create() with { TraceMode = 1 };
                world.Physics.IntersectLine(from, to, 0, (CollisionFlags)0x24, (Reclave.Formats.Surfaces.MediumFlags)3, boss.Index, true, ref info);
                Console.Error.WriteLine($"Durzu LOS: {from} → {to}, hit={info.IsHit}, object={info.Object}, class={world[info.Object]?.ClassName}");
            }
            Require(fired, $"Durzu: автономный SpawnBall не создан; weapon={boss.Brain.Weapon?.Class}, wait={boss.Rpg.Attribute("wait").Current}, rating={boss.Brain.Weapon?.Rating(attacker)}, LOS={boss.Brain.Knowledge.Los(attacker)}, owner={world.WorldMatrix(boss.Index).Translation}, target={world.WorldMatrix(attacker.Index).Translation}");
            world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 2));
            foreach (var projectile in world.Objects.OfType<ProjectileObject>().Where(p => p.Owner == boss.Index).ToArray()) { world.Destroy(projectile.Index); }
            world.Send(boss.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(100, DamageType.Fire)));
            Require(boss.State.Health == 2000, "Durzu: Fire прошёл защиту");
            var one = Spawn(); var two = Spawn(); Require(boss.Brain.DurzuSpawnCount == 2, $"Durzu: 0x6401 не учёл два призванных гнома; count={boss.Brain.DurzuSpawnCount}");
            CheckAttack("lavaball", 700); CheckAttack("quakestrike", 300);
            world.Send(attacker.Index, new ObjectMessage(GameMessages.Ghost, 1));
            Hit(one, 150); Require(boss.State.Health is >= 1583 and <= 1584 && boss.Brain.DurzuSpawnCount == 1, "Durzu: неверный первый Special-урон/счётчик");
            Hit(two, 100);
            for (var i = 0; i < 3; i++) { Hit(Spawn(), 100); }
            Require(boss.State.Health == 1 && boss.IsImmune && boss.Brain.DurzuDeath == AiCore.DurzuDeathPhase.Down, "Durzu: порог immortal+10 не сработал");
            Require(game.LevelResult is null, "Durzu: победа до добивания");
            world.Send(boss.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: new DamageInfo(1, DamageType.Cold)));
            Require(boss.Brain.DurzuDeath == AiCore.DurzuDeathPhase.Dying, "Durzu: Cold от Frost Sword не добил босса");
            for (var i = 0; i < 600 && game.LevelResult is null; i++) { Step(); }
            Require(game.LevelResult == 1 && boss.Brain.DurzuDeath == AiCore.DurzuDeathPhase.Finished, "Durzu: анимация/ON_DIE/Wingamer не завершились");
            mirrors?.Complete();
            return snapshots;
            void CheckAttack(string template, int distance)
            {
                for (var i = 0; i < 100 && boss.Rpg.Attribute("wait").Current > 0; i++) { Step(); }
                var matrix = world.WorldMatrix(boss.Index); matrix.Translation += new Vector3(0, distance, 120);
                world.Physics.PlaceInWorld(attacker.Index, matrix);
                world.Physics.SetVelocity(attacker.Index, Vector3.Zero);
                world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 0));
                var attacked = false;
                for (var i = 0; i < 240 && !attacked; i++)
                {
                    boss.Brain.Knowledge.Entry(attacker).Set(AiFact.Spotted, true); Step();
                    attacked = world.Objects.Any(o => o.Owner == boss.Index && o.TemplateName.Equals(template, StringComparison.OrdinalIgnoreCase));
                }
                if (!attacked) { boss.Brain.WriteDiagnostics(Console.Error); }
                Require(attacked, $"Durzu: {template} не создан; spawns={boss.Brain.DurzuSpawnCount}, wait={boss.Rpg.Attribute("wait").Current}, LOS={boss.Brain.Knowledge.Los(attacker)}, own={world.WorldMatrix(boss.Index).Translation}, target={world.WorldMatrix(attacker.Index).Translation}, body={boss.Animator.BodyYaw}, look={boss.Motion.Look}, turn237={boss.Animations.Find(237)?.Duration}, rating={boss.Brain.Weapon?.Rating(attacker)}, accuracy={boss.Brain.Weapon?.Accuracy}, usable={boss.Brain.Weapon?.Usable}");
                world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 2));
                foreach (var effect in world.Objects.Where(o => o.Owner == boss.Index && o.TemplateName.Equals(template, StringComparison.OrdinalIgnoreCase)).ToArray())
                { world.Destroy(effect.Index); }
            }
            CharacterObject Spawn()
            {
                var previous = world.Objects.OfType<CharacterObject>().Where(c => c.Ai.CoreType == "DURZUSPAWN").Select(c => world.Reference(c.Index)).ToHashSet();
                var matrix = world.WorldMatrix(boss.Index); matrix.Translation += new Vector3(-500, 0, 100);
                Require(world.Create("explosion_stonegnome_spawn", matrix) >= 0, "Durzu: взрыв не создан"); Step(); Step();
                var spawn = world.Objects.OfType<CharacterObject>().Single(c => c.Ai.CoreType == "DURZUSPAWN" && !previous.Contains(world.Reference(c.Index)));
                // Изолируем счётчик призыва от боя гномов и следующих взрывов стенда.
                world.Send(spawn.Index, new ObjectMessage(GameMessages.AiImpulse, 2));
                world.Send(spawn.Index, new ObjectMessage(GameMessages.Ghost, 1));
                world.Send(spawn.Index, new ObjectMessage(GameMessages.Immortal, 1));
                matrix.Translation += new Vector3(-1000 - previous.Count * 150, -1000, 100);
                world.Physics.PlaceInWorld(spawn.Index, matrix);
                // Создание эффекта может завершиться после прохода NPC: ждём регистрацию ядра.
                Step();
                return spawn;
            }
            void Hit(CharacterObject spawn, int distance)
            {
                var matrix = world.WorldMatrix(boss.Index); matrix.Translation -= new Vector3(distance, 0, 0); world.Physics.PlaceInWorld(spawn.Index, matrix);
                matrix = Matrix4x4.Identity; matrix.Translation = world.WorldMatrix(spawn.Index).Translation - new Vector3(100, 0, 0); world.Physics.PlaceInWorld(attacker.Index, matrix);
                world.Send(spawn.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: new DamageInfo(1, DamageType.Cold)));
                Require(spawn.Brain.DurzuSpawnFrozen && world.Send(spawn.Index, new ObjectMessage(0x6401)) == 0, "Durzu: первая заморозка/запрос не сработали");
                world.Send(spawn.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: new DamageInfo(1, DamageType.Cold)));
                Require(spawn.Brain.DurzuSpawnFlying, "Durzu: второй Cold не запустил гнома"); Step(); Step();
                Require(spawn.IsDestroyed, "Durzu: гном не взорвался у босса");
            }
            void Step() { mirrors?.BeforeTick(); measured.Simulate(world); mirrors?.AfterTick(); snapshots.Add(System.Security.Cryptography.SHA256.HashData(AiSnapshot(world))); }
        }
    }
}
