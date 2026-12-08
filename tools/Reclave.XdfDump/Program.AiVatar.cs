using System.Numerics;
using Reclave.Diagnostics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Game.Characters;

namespace Reclave.XdfDump;

internal static partial class Program
{
    // Команды уровня и попадания Special подаются явно; оружие Vatar выбирает и применяет автономно.
    private static void CheckVatarScripts(string sbz1, bool network = false, bool measure = false)
    {
        var ballistaHits = 0;
        var templates = TemplateLibrary.Load(sbz1); var first = Run(network); var second = Run(network);
        if (network) { CheckBossParity(first, Run(false), "Vatar"); }
        Require(first.Count == second.Count && first.Zip(second).All(p => p.First.AsSpan().SequenceEqual(p.Second)), "Vatar: повтор различается");
        Console.WriteLine($"ai-check vatar: телепорты/эффекты; 4 автономных RPG-атаки; Special21+21/{ballistaHits} → shield_off/bsprep → иммунитет0 → ON_DIE/endgame/0x128;1; csd07b/csd08 Hold; SHA-256 {first.Count} тактов × 2 совпадает");
        List<byte[]> Run(bool withNetwork)
        {
            var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
            var world = new ServerWorld(classes, new ResourceManager(sbz1, templates), new ServerOptions { PauseUntilLoaded = false, Seed = 1, GameClass = "GameCampaign" });
            using var measured = new TickMeasure("Vatar/resource-route", measure);
            using var mirrors = withNetwork ? new BossMirrors(world, sbz1) : null;
            var snapshots = new List<byte[]>();
            world.ChangeWorld("Vatar"); Step();
            var boss = world.Objects.OfType<CharacterObject>().Single(c => c.Ai.CoreType == "VATAR"); boss.Brain.Wake();
            Require(boss.Rpg.Attribute("health").Current == 3500 && boss.Brain.Behaviour == AiBehaviourKind.Vatar, "Vatar: исходный босс изменился");
            foreach (var name in new[] { "vat_teleffstart", "vat_teleffend", "vatar_teltrail" })
            { Require(world.FindAll(name).Count != 0, "Vatar: отсутствует эффект " + name); }
            Command("CLEARPOINTS"); Command("ADDPOINTS;" + string.Join(';', Enumerable.Range(1, 12).Select(i => "tele" + i)));
            Command("PLATTFORMPOINTS;tele1;tele4;tele4a;tele4b");
            Require(boss.Brain.VatarPoints.Count == 12 && boss.Brain.VatarPlatformPoints.Count == 4, "Vatar: точки арены/платформы не разобраны");
            Command("ONPLATTFORM"); Require(boss.Brain.VatarPlatformTime == 100, "Vatar: срок платформы изменился");
            Command("TELEPORTTIME;2;3"); Command("CLEARPOINTS"); Command("TELEPORTTO;tele11");
            var reference = boss.Brain.VatarPoint; var point = world.Resolve(reference); Require(point >= 0, "Vatar: tele11 не разрешён");
            var destination = world.WorldMatrix(point).Translation; var model = boss.Core.Model0;
            var sawHidden = false; var arrived = false;
            for (var tick = 0; tick < 160 && (!arrived || boss.Brain.VatarPhase != 0); tick++)
            {
                Step(); sawHidden |= boss.Core.Model0 == 0;
                arrived |= Vector3.DistanceSquared(world.WorldMatrix(boss.Index).Translation, destination) < 4;
            }
            if (!arrived) { boss.Brain.WriteDiagnostics(Console.Error); }
            Require(arrived && sawHidden && boss.Core.Model0 == model && boss.Brain.VatarPhase == 0,
                $"Vatar: незавершённое прибытие tele11, arrived={arrived}, hidden={sawHidden}, phase={boss.Brain.VatarPhase}, point={destination}, owner={world.WorldMatrix(boss.Index).Translation}");
            Require(boss.Rpg.Attribute("health").Current == 3500 && ((GameObject)world[ServerWorld.GameObjectIndex]!).LevelResult is null,
                "Vatar: телепорт изменил HP или выдал результат");
            foreach (var name in new[] { "vat_teleffstart", "vat_teleffend", "vatar_teltrail" })
            { Require(world.FindAll(name).All(o => o.Core.Data3 == -1), "Vatar: эффект не погашен " + name); }
            world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 2));
            var player = world.AddPlayer(0);
            var node = new RegistryNode("vatar_attacker", "");
            foreach (var (key, value) in new[] { ("CLASSNAME", "Character"), ("TARGETNAME", "vatar_attacker"), ("TEAM", "0"),
                ("MODEL", @"players\Knight\Knight"), ("ANIMLIST", "Anim_Paladin"), ("PHYS_WIDTH", "16"), ("PHYS_HEIGHT", "32"),
                ("AI_BEHAVIOUR", "Hold"), ("PHYS_NOGRAVITY", "1"), ("AI_SIGHT", "0"), ("AI_HEARING", "0") }) { node.Add(new(key, value)); }
            var attacker = (CharacterObject)world[world.Create(node, parameters: [player.Slot])]!;
            world.SetPlayerObject(player.Slot, attacker.Index); world.Send(attacker.Index, new ObjectMessage(GameMessages.Immortal, 1));
            PositionPlayer(400); Step(); world.Send(attacker.Index, new ObjectMessage(GameMessages.AiImpulse, 2));
            Require(boss.IsImmune, "Vatar: неуязвимость ON_SPAWN не установлена");
            var attacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 0));
            for (var tick = 0; tick < 1600 && attacks.Count < 3; tick++)
            {
                PositionPlayer(400); Step(); ObserveAttacks();
            }
            if (attacks.Count < 3) { boss.Brain.WriteDiagnostics(Console.Error); }
            Require(attacks.Contains("projectile_vatar_normal") && attacks.Contains("projectile_vatar_homing") && attacks.Contains("projectile_vatar_grenade"),
                $"Vatar: автономная магия отсутствует: {string.Join(',', attacks)}, LOS={boss.Brain.Knowledge.Los(attacker)}, boss={world.WorldMatrix(boss.Index).Translation}, player={world.WorldMatrix(attacker.Index).Translation}");
            for (var tick = 0; tick < 800 && !attacks.Contains("explosion_vatar_stomp"); tick++)
            { PositionPlayer(100); Step(); ObserveAttacks(); }
            if (!attacks.Contains("explosion_vatar_stomp")) { boss.Brain.WriteDiagnostics(Console.Error); }
            Require(attacks.Contains("explosion_vatar_stomp"), "Vatar: stomp не создан автономным RPG-ударом");
            world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 2));
            foreach (var damage in world.Objects.Where(o => o.Owner == boss.Index && o is DamageObject).ToArray()) { world.Destroy(damage.Index); }
            world.Send(attacker.Index, new ObjectMessage(GameMessages.Ghost, 1));
            HitRelay("hstrig2", 21); HitRelay("hstrig", 21);
            var ballista = world.FindAll("bltrig").OfType<TriggerExtObject>().Single();
            for (var tick = 0; tick < 240 && (ballista.Flags & TriggerExtFlags.Waitspawn) != 0; tick++) { Step(); }
            Require((ballista.Flags & TriggerExtFlags.Waitspawn) == 0, "Vatar: shield_off не включил реле баллисты");
            HitRelay("bltrig", 24);
            for (var tick = 0; tick < 240 && boss.IsImmune; tick++) { Step(); }
            Require(!boss.IsImmune && world.FindAll("vatarsheild").All(o => o.IsDestroyed), "Vatar: bsprep не снял щит/неуязвимость");
            world.Send(boss.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: new DamageInfo(65535, DamageType.Special)));
            var game = (GameObject)world[ServerWorld.GameObjectIndex]!;
            for (var tick = 0; tick < 240 && game.LevelResult is null; tick++) { Step(); }
            Require(boss.IsDead && game.LevelResult == 1, "Vatar: смерть/ON_DIE/endgame не выдали победу");
            foreach (var map in new[] { "csd07b", "csd08" })
            {
                world.ChangeWorld(map); Step();
                var actor = world.Objects.OfType<CharacterObject>().Single(c => c.Ai.CoreType == "VATAR");
                Require(actor.Brain.Behaviour == AiBehaviourKind.Hold && actor.Team == -2, map + ": override изменился");
                Require(world.Send(actor.Index, new ObjectMessage(GameMessages.AiImpulse, 120, Data: "TELEPORTTO;tele11")) == 0, map + ": роликовый Vatar принял телепорт");
                for (var tick = 0; tick < 10; tick++) { Step(); }
                Require(actor.Brain.VatarPhase == 0, map + ": роликовый Vatar начал телепорт");
            }
            mirrors?.Complete();
            return snapshots;
            void Step() { mirrors?.BeforeTick(); measured.Simulate(world); mirrors?.AfterTick(); snapshots.Add(System.Security.Cryptography.SHA256.HashData(AiSnapshot(world))); }
            void Command(string command) => Require(world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 120, Data: command)) == 1, "Vatar: команда отвергнута " + command);
            void PositionPlayer(float distance)
            {
                var matrix = world.WorldMatrix(boss.Index); matrix.Translation += new Vector3(0, distance, 80);
                world.Physics.PlaceInWorld(attacker.Index, matrix); world.Physics.SetVelocity(attacker.Index, Vector3.Zero);
            }
            void ObserveAttacks()
            {
                foreach (var obj in world.Objects.Where(o => o.Owner == boss.Index && o.TemplateName.StartsWith("projectile_vatar_", StringComparison.OrdinalIgnoreCase)
                    || o.Owner == boss.Index && o.TemplateName.Equals("explosion_vatar_stomp", StringComparison.OrdinalIgnoreCase))) { attacks.Add(obj.TemplateName); }
            }
            void HitRelay(string name, int hits)
            {
                var relay = world.FindAll(name).OfType<TriggerExtObject>().Single(); var reference = world.Reference(relay.Index);
                world.Send(relay.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: new DamageInfo(100, DamageType.Fire)));
                for (var hit = 0; hit < hits; hit++)
                {
                    world.Send(relay.Index, new ObjectMessage(GameMessages.Damage, Sender: attacker.Index, Data: new DamageInfo(2, DamageType.Special)));
                    // Таймлайн hsit/blm ждёт следующего импульса после каждого маркера0x1.
                    Step();
                    if (!relay.IsDestroyed) { continue; }
                    Require(hit == hits - 1 || name == "bltrig" && !boss.IsImmune && world.FindAll("vatarsheild").Count == 0,
                        $"Vatar: реле разрушено раньше HP без завершения сценария {name}, Special={hit + 1}");
                    if (name == "bltrig") { ballistaHits = hit + 1; }
                    Require(world.Resolve(reference) < 0, "Vatar: разрушенное реле сохранило поколение " + name); return;
                }
                Require(false, "Vatar: реле не разрушено Special " + name);
            }
        }
    }
}
