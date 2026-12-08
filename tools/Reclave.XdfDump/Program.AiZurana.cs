using System.Numerics;
using Reclave.Diagnostics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game;
using Reclave.Game.Server;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static void CheckZuranaSafe(string sbz1, bool network = false, bool measure = false)
    {
        var first = Run(network); var second = Run(network);
        if (network) { CheckBossParity(first, Run(false), "Zurana PLAYER_SAFE"); }
        Require(first.Count == second.Count && first.Zip(second).All(p => p.First.AsSpan().SequenceEqual(p.Second)), "Zurana PLAYER_SAFE: повтор различается");
        Console.WriteLine($"ai-check zurana PLAYER_SAFE: ближние/дальние жесты, остановка и ранение; SHA-256 {first.Count} тактов ×2 совпадает; размещение задано явно");
        List<byte[]> Run(bool withNetwork)
        {
            var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
            var world = new ServerWorld(classes, new ResourceManager(sbz1), new ServerOptions { PauseUntilLoaded = false, Seed = 1, GameClass = "GameCampaign" });
            using var measured = new TickMeasure("Zurana/player-safe", measure);
            using var mirrors = withNetwork ? new BossMirrors(world, sbz1) : null;
            var snapshots = new List<byte[]>(); world.ChangeWorld("Underworld_II");
            var game = (GameObject)world[ServerWorld.GameObjectIndex]!;
            var boss = (CharacterObject)world.FindRandom("Zurana")!;
            var player = world.AddPlayer(0);
            world.Send(game.Index, new ObjectMessage(ObjectMessages.ClientConnected, player.Client));
            world.Send(game.Index, new ObjectMessage(ObjectMessages.ClientEntered, player.Client));
            var source = (CharacterObject)world[player.Object]!;
            var idle = ControlRecord.Buttons(ControlButtons.None); idle.Time = 1; player.Receive(idle);
            world.Send(boss.Index, new ObjectMessage(GameMessages.WaitSpawn, 0));
            foreach (var body in new[] { boss, source })
            {
                world.Send(body.Index, new ObjectMessage(GameMessages.Ghost, 1));
                world.Send(body.Index, new ObjectMessage(GameMessages.Immortal, 1));
            }
            world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 76));
            world.Send(boss.Index, new ObjectMessage(0x6400, Data: "PLAYER_SAFE"));
            var near = false; var far = false;
            for (var tick = 0; tick < 480; tick++)
            {
                Place(boss, new(0, -1000, 500)); Place(source, new(tick < 120 ? 100 : 200, -1000, 500));
                Step(); Require(boss.Brain.ZuranaMode == 2 && boss.State.Move == Vector3.Zero, "Zurana PLAYER_SAFE: режим/стоянка изменились");
                if (!boss.Brain.Devices.AnimationStarted) { continue; }
                var animation = boss.Brain.Devices.Animation!.Value;
                if (animation >= 252) { far = true; Require(animation is 252 or 253, "Zurana: неверная дальняя группа HighSwat"); }
                else { near = true; Require(animation is >= 246 and <= 248, "Zurana: неверная ближняя группа HighSwat"); }
            }
            Require(near && far, "Zurana PLAYER_SAFE: обе группы жестов не запущены");
            boss.Brain.Damage(source.Index); Step();
            Require(boss.Brain.Devices.AnimationFree, "Zurana PLAYER_SAFE: ранение не освободило анимацию");
            mirrors?.Complete();
            return snapshots;
            void Step() { mirrors?.BeforeTick(); measured.Simulate(world); mirrors?.AfterTick(); snapshots.Add(System.Security.Cryptography.SHA256.HashData(AiSnapshot(world))); }
            void Place(CharacterObject body, Vector3 position)
            {
                var at = world.WorldMatrix(body.Index); at.Translation = position;
                world.Physics.Place(body.Index, at); world.Physics.SetVelocity(body.Index, Vector3.Zero);
            }
        }
    }

    // Стадийный стенд: явный спавн/размещение/события Special; полный бой и источник попадания ещё впереди.
    private static void CheckZuranaStages(string sbz1, bool network = false, bool measure = false)
    {
        var first = Run(network); var second = Run(network);
        if (network) { CheckBossParity(first, Run(false), "Zurana stages"); }
        Require(first.Count == second.Count && first.Zip(second).All(p => p.First.AsSpan().SequenceEqual(p.Second)), "Zurana: повтор различается");
        Console.WriteLine($"ai-check zurana: Underworld_II, DUCK/Crush/head/STEAM/recoil → Special×6 → Copying_ep/12.9 → новое тело HP3000/камера/золото → FIGHTCOPY/атака → ON_DIE/0x128;0; SHA-256 {first.Count} тактов ×2 совпадает; явное размещение/попадания, полный бой не проверен");
        List<byte[]> Run(bool withNetwork)
        {
            var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
            var world = new ServerWorld(classes, new ResourceManager(sbz1), new ServerOptions { PauseUntilLoaded = false, Seed = 1, GameClass = "GameCampaign" });
            using var measured = new TickMeasure("Zurana/stages", measure);
            using var mirrors = withNetwork ? new BossMirrors(world, sbz1) : null;
            var snapshots = new List<byte[]>(); world.ChangeWorld("Underworld_II");
            var game = (GameObject)world[ServerWorld.GameObjectIndex]!;
            var boss = (CharacterObject)world.FindRandom("Zurana")!;
            var target = (CharacterObject)world.FindRandom("Zurana_Copy")!;
            Require(boss.IsWaitingToSpawn && target.IsWaitingToSpawn, "Zurana: WaitSpawn исходных тел изменился");
            var player = world.AddPlayer(0);
            world.Send(game.Index, new ObjectMessage(ObjectMessages.ClientConnected, player.Client));
            world.Send(game.Index, new ObjectMessage(ObjectMessages.ClientEntered, player.Client));
            var source = (CharacterObject)world[player.Object]!;
            world.Send(source.Index, new ObjectMessage(GameMessages.Immortal, 1));
            world.Send(source.Index, new ObjectMessage(GameMessages.Ghost, 1));
            world.Send(source.Index, new ObjectMessage(GameMessages.AddCoins, 79));
            world.Send(boss.Index, new ObjectMessage(GameMessages.WaitSpawn));
            Require(!boss.IsWaitingToSpawn && !boss.IsDestroyed, "Zurana: исходный босс не появился");
            world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 2));
            var at = world.WorldMatrix(boss.Index); at.Translation += new Vector3(200, 0, 0);
            world.Physics.PlaceInWorld(source.Index, at);
            for (var i = 0; i < 11; i++) { Step(); }
            world.Send(boss.Index, new ObjectMessage(GameMessages.Ghost, 1));
            world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 76));
            world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 120, Data: "DUCK_N_GRAB;missing;missing;ZRecoil_ep"));
            Step();
            Require(boss.Brain.ZuranaMode == 1 && boss.Brain.ZuranaHead != new Vector3(float.MaxValue)
                && boss.Brain.ZuranaHand != new Vector3(float.MaxValue), "Zurana: поза/режим захвата не вычислены");
            world.Send(source.Index, new ObjectMessage(GameMessages.AiImpulse, 55, Data: "5000"));
            world.Send(source.Index, new ObjectMessage(GameMessages.Immortal, 0));
            var caught = world.WorldMatrix(source.Index); caught.Translation = boss.Brain.ZuranaHand;
            Require(world.Physics.PlaceInWorld(source.Index, caught), "Zurana: размещение игрока у лапы отклонено");
            Step(); Require(source.State.Health < 5000 && !source.IsDead, "Zurana: захват не нанёс Crush живому игроку");
            world.Send(source.Index, new ObjectMessage(GameMessages.Immortal, 1));
            var muzzle = world.FindRandom("Muzzle")!; var steamAt = world.WorldMatrix(muzzle.Index);
            steamAt.Translation = boss.Brain.ZuranaHead;
            Require(world.Physics.PlaceInWorld(muzzle.Index, steamAt), "Zurana: явное размещение Muzzle отклонено");
            world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 120, Data: "STEAM;Muzzle")); Step();
            Require(boss.Brain.ZuranaSteamTime == 1 && boss.Brain.ZuranaStage == 0 && boss.IsImmune,
                "Zurana: пар ошибочно стал Special или не вернул иммунитет");
            Step();
            Require(world.FindRandom("block_exit") is null, "Zurana: пар не запустил исходный ZRecoil_ep");
            // Изолировать прежний стадийный стенд от пауз/анимаций, запущенных recoil.
            world.Send(boss.Index, new ObjectMessage(GameMessages.AiImpulse, 2));
            for (var stage = 1; stage <= 6; stage++)
            {
                world.Send(boss.Index, new ObjectMessage(GameMessages.Damage, Sender: source.Index, Data: new DamageInfo(0, DamageType.Special)));
                Require(boss.Brain.ZuranaStage == stage, $"Zurana: стадия{stage} не принята");
                if (stage < 6)
                {
                    var effect = world.FindRandom("stage" + stage);
                    Require(effect is { Core.Data3: -2 } && world.WorldMatrix(effect.Index).M43 > world.WorldMatrix(boss.Index).M43 + 279,
                        $"Zurana: stage{stage} не включён у головы");
                    for (var i = 0; i < 11; i++) { Step(); }
                }
            }
            Require(!boss.IsImmune && world.FindRandom("stage5") is null, "Zurana: шестая стадия не сняла иммунитет/эффект");
            for (var i = 0; i < 280 && player.Object == source.Index; i++) { Step(); }
            Require(player.Object != source.Index, $"Zurana: Copying_ep не выполнил вселение, copySpawn={target.IsWaitingToSpawn}, copyDead={target.IsDead}, sourceDead={source.IsDead}");
            var body = (CharacterObject)world[player.Object]!;
            Require(target.IsDestroyed && body.TemplateName.Equals("Ai_Special_Zurana_Copy", StringComparison.OrdinalIgnoreCase)
                && body.State.Health == 3000 && body.Coins == 79 && body.UsesClientControlFrames && body.State.CameraStandHead.Z > 0,
                $"Zurana: тело копии неверно, HP={body.State.Health}, coins={body.Coins}, template={body.TemplateName}, control={body.UsesClientControlFrames}");
            Require(source.PlayerNumber == -1 && game.Records[player.Client].PreviousHost == world.Reference(source.Index), "Zurana: прежнее тело не освобождено");
            for (var i = 0; i < 4; i++) { Step(); }
            Require(source.Team == -2 && !source.IsDestroyed, "Zurana: Copying_ep не применил паузу/TEAM-2 к прежнему активатору");
            for (var i = 0; i < 30; i++) { Step(); }
            Require(boss.Brain.ZuranaMode == 3 && boss.Brain.ZuranaCopyTarget == world.Reference(body.Index)
                && boss.Brain.EngageTarget == world.Reference(body.Index), "Zurana: FIGHTCOPY не перешёл на новое тело игрока");
            world.Send(body.Index, new ObjectMessage(GameMessages.Ghost, 1));
            var fighting = world.WorldMatrix(body.Index);
            var facing = world.WorldMatrix(boss.Index); fighting.Translation = facing.Translation + new Vector3(facing.M11, facing.M12, 0) * 60;
            Require(world.Physics.PlaceInWorld(body.Index, fighting), "Zurana: размещение копии у босса отклонено");
            for (var i = 0; i < 100 && body.State.Health == 3000; i++) { Step(); }
            Require(body.State.Health < 3000 && !body.IsDead, "Zurana: FIGHTCOPY не атаковал новое тело");
            world.Send(body.Index, new ObjectMessage(GameMessages.Telefrag)); Step();
            Require(body.IsDead && game.LevelResult == 0, "Zurana: ON_DIE копии не дал поражение");
            mirrors?.Complete();
            return snapshots;
            void Step() { mirrors?.BeforeTick(); measured.Simulate(world); mirrors?.AfterTick(); snapshots.Add(System.Security.Cryptography.SHA256.HashData(AiSnapshot(world))); }
        }
    }
}
