using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Engine.Server.Navigation;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Registry;
using Reclave.Game;
using Reclave.Game.Characters;
using Reclave.Game.Server;
using Reclave.Game.Server.AI;

namespace Reclave.XdfDump;

internal static partial class Program
{
    // Сценарии задают только внешние условия. Решения всех NPC исполняются штатно.
    private sealed class AiCorpusScene(ServerWorld world, string name)
    {
        internal static readonly string[] Names = ["celadia-smith-trigger", "celadia-smith-injury", "celadia-wolf-injury",
            "celadia-patrol-spotted", "celadia-cinematic", "celadia-peaceful", "temple-motion", "temple-combat", "temple-ranged", "temple-wraith", "temple-chase", "temple-encounter"];
        internal CharacterObject? Actor { get; private set; }
        internal int Trigger { get; private set; } = -1;
        internal int ReleasePath { get; private set; } = -1;
        internal bool Entered { get; set; }
        internal bool Peaceful => name is "celadia-peaceful" or "temple-motion";
        private bool _injured, _ordered;
        private Vector3? _obstaclePoint;
        private int _obstacleHit = -1, _detourPoints;

        internal void Prepare()
        {
            if (name == "temple-wraith")
            {
                var wraiths = world.Objects.OfType<CharacterObject>().Where(c => c.Ai.CoreType == "WRAITH").ToArray();
                Require(wraiths.Length == 4, "Требуются четыре ресурсных Wraith");
                foreach (var c in wraiths) { if (c.IsWaitingToSpawn) { world.Send(c.Index, new ObjectMessage(GameMessages.WaitSpawn)); } }
            }
            Actor = name switch
            {
                "celadia-smith-trigger" or "celadia-smith-injury" => world.FindAll("SM_sm_ch").OfType<CharacterObject>().Single(),
                "celadia-wolf-injury" => world.FindAll("smslgb_ch").OfType<CharacterObject>().Single(),
                "celadia-patrol-spotted" => world.FindAll("orcpat_ch").OfType<CharacterObject>().Single(),
                "celadia-cinematic" => world.FindAll("1att_ch2").OfType<CharacterObject>().Single(),
                "temple-wraith" => world.Objects.OfType<CharacterObject>().First(c => c.Ai.CoreType == "WRAITH"),
                "temple-ranged" => world.Objects.OfType<CharacterObject>().First(c => c.PlayerNumber < 0 && AiWorld.Valid(c)
                    && c.Rpg.Inventories[0].Items.Any(i => AiWeaponRules.Class(i.AiType) is >= 13 and <= 38)),
                "temple-combat" or "temple-chase" or "temple-encounter" => world.Objects.OfType<CharacterObject>().First(c => c.PlayerNumber < 0 && AiWorld.Valid(c)
                    && c.Ai.CoreType == "CHARACTER" && !c.Brain.ScriptBusy
                    && c.Rpg.Inventories[0].Items.Any(i => AiWeaponRules.Class(i.AiType) is >= 2 and <= 6)),
                _ => null,
            };
            if (name is "celadia-smith-trigger" or "celadia-smith-injury" or "celadia-wolf-injury" or "celadia-patrol-spotted")
            {
                if (Actor!.IsWaitingToSpawn) { world.Send(Actor.Index, new ObjectMessage(GameMessages.WaitSpawn)); }
            }
            if (name == "celadia-smith-trigger")
            {
                var node = world.Files.GetWorld(world.WorldName)!.Objects.Single(n => n.Children.Any(k => k.Key == "MESSAGE_INSTANT0"
                    && k.Value.Contains("smed_end", StringComparison.OrdinalIgnoreCase)));
                var model = world.Resources.WorldModel(int.Parse(node.Children.Single(k => k.Key == "BSPMODELINDEX").Value, CultureInfo.InvariantCulture));
                Trigger = world.Objects.OfType<TriggerExtObject>().Single(o => o.Core.Physics.Model == model).Index;
                ReleasePath = world.FindAll("smed_end").OfType<EnginePathObject>().Single().Index;
            }
            var bodies = world.Players.OfType<Player>().Select(p => (CharacterObject)world[p.Object]!).ToArray();
            foreach (var (body, p) in bodies.Select((b, i) => (b, i)))
            {
                if (name is "temple-combat" or "temple-ranged" or "temple-chase")
                { ServerWorld.EvalKey(body, new RegistryNode("TARGETNAME", $"AI_CORPUS_P{p}")); }
                world.Send(body.Index, new ObjectMessage(GameMessages.SetTeam, Peaceful ? -2 : Actor?.Team == 0 ? 1 : 0));
                if (Actor is null) { continue; }
                var origin = world.WorldMatrix(Actor.Index).Translation;
                Vector3 point;
                if (Trigger >= 0)
                {
                    var bounds = world.Physics.Bounds(Trigger); var center = (bounds.Min + bounds.Max) * .5f;
                    point = new(center.X + p * 32, bounds.Max.Y + 48, origin.Z + 16);
                }
                else if (name == "celadia-cinematic") { point = new(224, 64 + p * 32, 41); }
                else
                {
                    var facing = EngineAngles.Matrix(Actor.Motion.Look);
                    var distance = name is "temple-ranged" or "temple-wraith" ? 300 : name == "temple-chase" ? 480 : name == "temple-encounter" ? 128 : 60;
                    point = origin + new Vector3(facing.M11, facing.M12, 0) * (distance + p * 48) + Vector3.UnitZ;
                    if (name.StartsWith("temple", StringComparison.Ordinal))
                    {
                        point = world.Navigation?.Queries.Snap(point, 10, 1) ?? point;
                        Require(point != new Vector3(float.MaxValue), name + ": игрок вне навигации");
                        point += Vector3.UnitZ;
                    }
                    if (name == "temple-chase") { point = (_obstaclePoint ??= FindObstaclePoint(origin)) + new Vector3(0, p * 32, 0); }
                }
                world.Physics.Arrange(body.Index, Matrix4x4.CreateTranslation(point), default);
            }
            if (Peaceful) { foreach (var npc in world.Objects.OfType<CharacterObject>().Where(c => c.PlayerNumber < 0)) { npc.Brain.Wake(); } }
            // Команда боя на шестом такте должна приходить после первичной инициализации поведения.
            if (name is "temple-combat" or "temple-ranged" or "temple-chase") { Actor!.Brain.Wake(); }
        }

        private Vector3 FindObstaclePoint(Vector3 origin)
        {
            var nav = world.Navigation ?? throw new InvalidOperationException("Нет навигации для обхода");
            for (var radius = 256; radius <= 768; radius += 128)
            for (var angle = 0; angle < 16; angle++)
            {
                var point = nav.Queries.Snap(origin + new Vector3(MathF.Cos(angle * MathF.Tau / 16), MathF.Sin(angle * MathF.Tau / 16), 0) * radius, 10, 1);
                if (point == new Vector3(float.MaxValue) || Math.Abs(point.Z - origin.Z) > 96) { continue; }
                var info = CollisionInfo.Create() with { TraceMode = 1 };
                if (!world.Physics.IntersectLine(origin + Vector3.UnitZ * 32, point + Vector3.UnitZ * 32,
                    CollisionFlags.World, (CollisionFlags)0x24, (MediumFlags)3, Actor!.Index, true, ref info) || !info.IsHit) { continue; }
                var search = new GridSearch(nav.Queries); var budget = 16384;
                if (search.Start(origin, point, new NavBody(24, 32, 64, 12, 48)) == 0 && search.Step(ref budget) == 0
                    && search.Result().Points.Count > 2)
                { _obstacleHit = info.Object; _detourPoints = search.Result().Points.Count; return point + Vector3.UnitZ; }
            }
            throw new InvalidOperationException("Не найден достижимый обход препятствия");
        }

        internal void BeforeTick(int tick)
        {
            if (name.EndsWith("injury", StringComparison.Ordinal) && !_injured && tick == 6)
            {
                Require(Actor!.Brain.ScriptBusy, name + ": нет сценарного блока перед ранением");
                var player = world.Players.OfType<Player>().First();
                world.Post(Actor!.Index, new ObjectMessage(GameMessages.Damage, Sender: player.Object, Data: new DamageInfo(1, DamageType.None)));
                _injured = true;
            }
            if (name is "temple-combat" or "temple-ranged" or "temple-chase" && !_ordered && tick == 6)
            {
                var player = world.Players.OfType<Player>().First();
                world.Post(Actor!.Index, new ObjectMessage(GameMessages.AiImpulse, 72, player.Object, player.Object, Data: world[player.Object]!.Name));
                _ordered = true;
            }
            foreach (var player in world.Players.OfType<Player>())
            {
                if (world[player.Object] is not CharacterObject actor || !AiWorld.Valid(actor)) { continue; }
                var direction = Trigger >= 0 && !Entered ? -Vector3.UnitY
                    : name == "celadia-cinematic" && tick <= 10 ? -Vector3.UnitX
                    : name == "temple-chase" && tick is > 40 and <= 100 ? Vector3.UnitY : Vector3.Zero;
                var move = ControlRecord.Move(direction == Vector3.Zero ? Vector3.Zero : AiCore.MoveVector(Vector3.Zero, direction, actor.Motion.Look.Z, 1));
                move.Time = ControlQueue.FrameMs; player.Receive(move);
                player.Receive(ControlRecord.Buttons(ControlButtons.None));
            }
        }
        internal void Write(Utf8JsonWriter w)
        {
            w.WriteStartObject(); w.WriteString("name", name); w.WriteNumber("actor", Actor?.Index ?? -1);
            w.WriteNumber("trigger", Trigger); w.WriteBoolean("entered", Entered); w.WriteBoolean("injured", _injured); w.WriteBoolean("ordered", _ordered);
            if (Actor is not null) { w.WriteBoolean("actorValid", AiWorld.Valid(Actor)); w.WriteBoolean("actorScripted", Actor.Brain.ScriptBusy); }
            if (_obstaclePoint is { } point)
            { WriteAiPoint(w, "obstaclePoint", point); w.WriteNumber("obstacleHit", _obstacleHit); w.WriteNumber("detourPoints", _detourPoints); }
            w.WriteBoolean("scriptOnly", AiWorld.Of(world).ScriptOnly); w.WriteNumber("players", world.Players.OfType<Player>().Count()); w.WriteEndObject();
        }
    }
}
