using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.Rpg;

namespace Reclave.XdfDump;

internal static partial class Program
{
    /// <summary>Настоящие RPG-шаблоны, XSA и XMD: атака игрока, а не прямой Damage/Die.
    /// Без опций — прежний проход/провал на 32 единицах; --distances a,b,c — диагностический
    /// проход hit/miss по дистанциям, --trace — отрезки заметания промахнувшейся атаки и
    /// мировые боксы солидов жертвы (координаты от атакующего).</summary>
    private static int MeleeCheck(string sbz1, string[] options)
    {
        float[] distances = [32];
        var sweep = false;
        var trace = false;
        var moving = false;
        for (var i = 0; i < options.Length; i++)
        {
            if (options[i] == "--trace") { trace = true; }
            else if (options[i] == "--moving") { moving = true; }
            else if (options[i] == "--distances" && i + 1 < options.Length)
            {
                sweep = true;
                distances = options[++i].Split(',')
                    .Select(value => float.Parse(value, CultureInfo.InvariantCulture)).ToArray();
            }
            else { return Fail("melee-check: unknown option " + options[i]); }
        }

        var files = new ResourceManager(sbz1, TemplateLibrary.Load(sbz1));
        var classes = new ServerClassRegistry();
        GameServerClasses.Register(classes);
        var factory = new RpgFactory(files.RpgTemplates);
        var origin = new Vector3(10000, 10000, 10000);
        var cases = new[]
        {
            (Weapon: "weapon_sword_warrior", Crouch: false),
            (Weapon: "weapon_sword_warrior", Crouch: true),
            (Weapon: "weapon_axe_battle", Crouch: false),
            (Weapon: "weapon_hammer_war", Crouch: false),
            (Weapon: "weapon_dagger_ancient", Crouch: false),
        };
        var passed = 0;
        var total = 0;
        foreach (var test in cases)
        {
            foreach (var distance in distances)
            {
                total++;
                var lines = trace ? new List<string>() : null;
                var (hit, damage, playedAnimation, error) = MeleeCase(files, classes, factory, origin, test.Weapon, test.Crouch, distance, moving, lines);
                if (error is not null)
                {
                    if (!sweep) { return Fail(error); }
                    Console.WriteLine(Invariant($"Celadia_Village_L: {test.Weapon}, crouch {test.Crouch}, distance {distance}, ERROR {error}"));
                    continue;
                }

                Console.WriteLine(Invariant($"Celadia_Village_L: {test.Weapon}, crouch {test.Crouch}, distance {distance}, {(hit ? Invariant($"damage {damage} animation {playedAnimation}") : "MISS")}"));
                if (hit) { passed++; }
                else if (lines is not null)
                {
                    foreach (var line in lines) { Console.WriteLine("  " + line); }
                }
            }
        }

        if (sweep)
        {
            Console.WriteLine(Invariant($"melee sweep: {passed}/{total} attacks hit"));
            return 0;
        }

        Console.WriteLine(Invariant($"melee: {passed}/{cases.Length} real-animation attacks hit a real NPC"));
        return passed == cases.Length ? 0 : 1;
    }

    private static (bool Hit, int Damage, int Animation, string? Error) MeleeCase(ResourceManager files, ServerClassRegistry classes,
        RpgFactory factory, Vector3 origin, string weaponName, bool crouch, float distance, bool moving, List<string>? trace)
    {
        var world = new ServerWorld(classes, files, new ServerOptions { PauseUntilLoaded = false });
        if (trace is not null) { world.DiagnosticMeleeTrace = trace.Add; }
        world.ChangeWorld("Celadia_Village_L");
        var slot = world.AddPlayer(0);
        var actorIndex = world.Create(GameObject.DefaultCharacter,
            Matrix4x4.CreateTranslation(origin), parameters: [slot.Slot]);
        if (world[actorIndex] is not CharacterObject actor
            || factory.Create(weaponName) is not RpgMelee weapon)
        {
            return (false, 0, 0, "melee: cannot create player or " + weaponName);
        }

        var target = world.Objects.OfType<CharacterObject>().FirstOrDefault(obj => obj.Name == "ORCPAT_CH");
        if (target is null || target.IsWaitingToSpawn || target.IsImmune || target.Team == actor.Team)
        {
            return (false, 0, 0, "melee: Celadia_Village_L has no damageable ORCPAT_CH");
        }

        world.SetPlayerObject(slot.Slot, actor.Index);
        // Изолируем удар от BSP и перемещения; XSA, крепление клинка и тела XMD — настоящие.
        world.Send(actor.Index, new ObjectMessage(GameMessages.Flight, 1));
        world.Send(target.Index, new ObjectMessage(GameMessages.Flight, 1));
        foreach (var item in actor.Rpg.Inventories[0].Items.ToArray()) actor.Rpg.RemoveItem(item);
        actor.Rpg.GiveItem(weapon);
        if (!actor.Rpg.Select(0, weapon.ItemType, forced: true)) return (false, 0, 0, "melee: cannot select " + weaponName);
        target.Rpg.Attribute("maxhealth").Current = target.Rpg.Attribute("health").Current = 20000;
        target.State.Health = 20000;
        var before = target.State.Health;
        var animation = AnimationReferences.Parse(world.Resources, weapon.Attacks[crouch ? 6 : 0].Animation);
        if (!moving && (actor.Animations.Find(animation) is not { } sequence
            || !sequence.Keys.Any(key => key.Event is { Type: 1, C: 0 })))
        {
            return (false, 0, 0, "melee: missing real Type=1/C=0 animation for " + weaponName);
        }

        var idle = ControlRecord.Buttons(ControlButtons.None);
        idle.Time = 1;
        slot.Receive(idle);
        var played = false;
        for (var tick = 0; tick < 120; tick++)
        {
            // Мишень не блокирует и не атакует: здесь проверяется геометрия удара игрока.
            // Arrange, а не PlaceAt: PlaceAt отказывает, когда боксы персонажей перекрываются,
            // и мишень осталась бы на точке появления уровня — дистанция была бы не та.
            world.Send(target.Index, new ObjectMessage(GameMessages.AiImpulse, 2));
            world.Physics.Arrange(actor.Index, Matrix4x4.CreateTranslation(origin), default);
            world.Physics.Arrange(target.Index, Matrix4x4.CreateTranslation(origin + new Vector3(distance, 0, 0)), default);
            if (moving)
            {
                var move = ControlRecord.Move(256, 0, 0);
                move.Time = ControlQueue.FrameMs;
                move.Number = (ushort)(tick + 1);
                slot.Receive(move);
            }

            var buttons = crouch ? ControlButtons.Crouch : ControlButtons.None;
            if (tick is >= 40 and < 42) buttons |= ControlButtons.Attack;
            var record = ControlRecord.Buttons(buttons);
            record.Time = ControlQueue.FrameMs;
            record.Number = (ushort)(tick + 1);
            slot.Receive(record);
            world.Simulate();
            if (trace is not null)
            {
                var actorAt = world.WorldMatrix(actor.Index).Translation - origin;
                var targetAt = world.WorldMatrix(target.Index).Translation - origin;
                trace.Add(Invariant($"tick {tick} actor ({actorAt.X:0.0},{actorAt.Y:0.0},{actorAt.Z:0.0}) target ({targetAt.X:0.0},{targetAt.Y:0.0},{targetAt.Z:0.0})"));
            }

            played |= actor.Core.Anim2 == animation;
            if (target.State.Health >= before) continue;
            if (!moving && !played) return (false, 0, 0, "melee: damage without the expected animation for " + weaponName);
            return (true, before - target.State.Health, actor.Core.Anim2, null);
        }

        return (false, 0, actor.Core.Anim2, null);
    }
}
