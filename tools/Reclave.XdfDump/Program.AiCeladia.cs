using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Engine.Client;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;
using Reclave.Game.Client;
using Reclave.Protocol;
using Reclave.Transport;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static void CheckCeladiaScripts(string sbz1)
    {
        var templates = TemplateLibrary.Load(sbz1);
        foreach (var scenario in new[] { "smith-trigger", "smith-injury", "wolf-injury", "patrol-spotted" })
        {
            var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
            var world = new ServerWorld(classes, new ResourceManager(sbz1, templates), new ServerOptions { PauseUntilLoaded = false });
            world.ChangeWorld("Celadia_Village_L"); world.Simulate();
            var actorName = scenario.StartsWith("smith", StringComparison.Ordinal) ? "SM_sm_ch" : scenario == "wolf-injury" ? "smslgb_ch" : "orcpat_ch";
            var actor = (CharacterObject)world.FindAll(actorName).Single();
            if (actor.IsWaitingToSpawn) { world.Send(actor.Index, new ObjectMessage(GameMessages.WaitSpawn)); }
            for (var i = 0; i < 4; i++) { world.Simulate(); }
            Require(actor.Brain.ScriptBusy, scenario + ": нет исходного сценарного блока");
            var player = world.AddPlayer(0);
            world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientConnected, player.Slot));
            world.Send(ServerWorld.GameObjectIndex, new ObjectMessage(ObjectMessages.ClientEntered, player.Slot));
            var enemy = (CharacterObject)world[player.Object]!;
            var origin = world.WorldMatrix(actor.Index).Translation;
            var attackEdges = 0; var wasAttacking = false; var releaseTick = -1;
            var trigger = -1; var entered = false;
            if (scenario == "smith-trigger")
            {
                // Отбор по исходным ключам вместо предположения о runtime-индексе 385.
                var node = world.Files.GetWorld("Celadia_Village_L")!.Objects.Single(n => n.Children.Any(k => k.Key == "MESSAGE_INSTANT0" && k.Value.Contains("smed_end", StringComparison.OrdinalIgnoreCase)));
                var model = node.Children.Single(k => k.Key == "BSPMODELINDEX").Value;
                var resource = world.Resources.WorldModel(int.Parse(model, System.Globalization.CultureInfo.InvariantCulture));
                trigger = world.Objects.OfType<TriggerExtObject>().Single(o => o.Core.Physics.Model == resource).Index;
                var bounds = world.Physics.Bounds(trigger); var center = (bounds.Min + bounds.Max) * .5f;
                world.Physics.Arrange(enemy.Index, Matrix4x4.CreateTranslation(center.X, bounds.Max.Y + 48, origin.Z + 16), default);
                Console.WriteLine($"celadia {scenario}: trigger={trigger}, bounds={bounds}, player={world.WorldMatrix(enemy.Index).Translation}");
            }
            else
            {
                var facing = EngineAngles.Matrix(actor.Motion.Look);
                world.Physics.Arrange(enemy.Index, Matrix4x4.CreateTranslation(origin + new Vector3(facing.M11, facing.M12, 0) * 60 + Vector3.UnitZ), default);
                if (scenario.EndsWith("injury", StringComparison.Ordinal))
                { world.Send(actor.Index, new ObjectMessage(GameMessages.Damage, Sender: enemy.Index, Data: new DamageInfo(1, DamageType.None))); }
            }
            actor.Brain.WriteDiagnostics(Console.Out);
            for (var t = 0; t < 300; t++)
            {
                var direction = scenario == "smith-trigger" && !entered
                    ? AiCore.MoveVector(Vector3.Zero, -Vector3.UnitY, enemy.Motion.Look.Z, 1) : Vector3.Zero;
                var move = ControlRecord.Move((short)(direction.X * 256), (short)(direction.Y * 256), 0); move.Time = ControlQueue.FrameMs;
                player.Receive(move);
                var buttons = ControlRecord.Buttons(ControlButtons.None); buttons.Time = ControlQueue.FrameMs; player.Receive(buttons);
                world.Simulate();
                if (trigger >= 0)
                {
                    var bounds = world.Physics.Bounds(trigger); var position = world.WorldMatrix(enemy.Index).Translation;
                    if (position.X >= bounds.Min.X && position.X <= bounds.Max.X && position.Y >= bounds.Min.Y && position.Y <= bounds.Max.Y)
                    { entered = true; }
                }
                if (!actor.Brain.ScriptBusy && releaseTick < 0)
                {
                    releaseTick = t; var path = world.FindAll("smed_end").OfType<EnginePathObject>().SingleOrDefault();
                    Console.WriteLine($"celadia {scenario}: release={t}, path={path?.PathTime ?? -1}");
                    actor.Brain.WriteDiagnostics(Console.Out);
                }
                var attacking = (actor.State.Buttons & ControlButtons.Attack) != 0;
                if (attacking && !wasAttacking) { attackEdges++; } wasAttacking = attacking;
            }
            Console.WriteLine($"celadia {scenario}: final player={world.WorldMatrix(enemy.Index).Translation}, move={enemy.State.Move}, health={enemy.State.Health}, entered={entered}");
            Require(releaseTick >= 0, scenario + ": блок не освободился");
            if (scenario == "smith-trigger") { Require(entered, scenario + ": игрок не вошёл в объём"); }
            if (scenario == "wolf-injury") { Require(releaseTick is >= 28 and <= 33, scenario + ": неверная задержка 1,5 с"); }
            if (scenario == "patrol-spotted") { Require(world.FindAll("orcpat").Count == 0, scenario + ": патрульный путь не удалён"); }
            Require(attackEdges > 0, scenario + ": нет атаки после освобождения");
            Console.WriteLine($"ai-check celadia: {scenario}, release={releaseTick}, entered={entered}, attacks={attackEdges}");
        }
        CheckCeladiaAfterCinematic(sbz1);
    }

    private static void CheckCeladiaAfterCinematic(string sbz1)
    {
        var files = new ResourceManager(sbz1);
        var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
        var world = new ServerWorld(classes, files);
        using var network = new ServerNetwork(world, new ServerNetworkOptions { Schema = Schema });
        var listener = new LoopbackListener(); network.AddListener(listener, trusted: true);
        var clientClasses = new ClientClassRegistry(); GameClientClasses.Register(clientClasses);
        var client = new ClientWorld(clientClasses, files);
        using var session = new ServerSession(listener.Connect(), client, new ClientSessionOptions { Schema = Schema });
        var clock = new LocalClock(); session.Start(); world.ChangeWorld("Csd01");
        CharacterObject? player = null; var joined = -1; var firstAttack = -1; var attacks = 0; var pressed = false;
        for (var t = 0; t < 1000; t++)
        {
            if (t == 250)
            {
                // Контролируемое предусловие из пользовательского снимка: катсцена включила 0x1008.
                var actor = world.Objects.OfType<CharacterObject>().First();
                world.Send(actor.Index, new ObjectMessage(0x1008));
                Require(AiWorld.Of(world).ScriptOnly, "cinematic: режим сценария не включён");
                world.ChangeWorld("Celadia_Village_L");
                Require(!AiWorld.Of(world).ScriptOnly, "cinematic: режим старой сцены блокирует бой в новом мире");
            }
            if (world.WorldName == "Celadia_Village_L" && client.WorldName == world.WorldName
                && session.State == SessionState.InGame && player is null)
            {
                player = world[client.PlayerObject] as CharacterObject;
                Require(player is not null, "cinematic: игрок не появился после смены мира");
                joined = t;
                // Снаружи штатного 1att_trig; дальше только команды и физика, без WaitSpawn/ранения NPC.
                world.Physics.Arrange(player!.Index, Matrix4x4.CreateTranslation(224, 64, 41), default);
            }
            if (player is not null)
            {
                var direction = t - joined < 10 ? AiCore.MoveVector(Vector3.Zero, -Vector3.UnitX, player.Motion.Look.Z, 1) : Vector3.Zero;
                var move = ControlRecord.Move(direction); move.Time = ControlQueue.FrameMs;
                client.Controls.Add(move, out _); client.Controls.Add(ControlRecord.Buttons(ControlButtons.None), out _);
                session.SendControls();
            }
            network.ReceiveAll(); world.Simulate(); network.SendUpdates(); session.ReceiveAll(clock);
            if (player is null) { continue; }
            var fighter = world.FindAll("1att_ch2").OfType<CharacterObject>().Single();
            var attacking = (fighter.State.Buttons & ControlButtons.Attack) != 0;
            if (attacking && !pressed) { attacks++; if (firstAttack < 0) { firstAttack = t - joined; } }
            pressed = attacking;
        }
        Require(player is not null && attacks >= 3 && player.State.Health < player.Rpg.Attribute("maxhealth").Current,
            "cinematic: первый NPC не атакует повторно/не наносит урон после перехода");
        Console.WriteLine($"ai-check celadia: cinematic-world-change, firstAttack={firstAttack}, attacks={attacks}, health={player!.State.Health}");
    }
}
