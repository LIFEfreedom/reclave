using Reclave.Engine;
using Reclave.Engine.Server;
using System.Numerics;
using Reclave.Engine.Server.Navigation;
using Reclave.Formats.Surfaces;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    private bool ZuranaCore => Config.CoreType == "ZURANA";
    public int ZuranaStage { get; private set; }
    private int _zuranaStageTick;
    private readonly ObjectReference[] _zuranaStages = new ObjectReference[5];
    private bool _zuranaStagesFound;
    private bool _zuranaShieldEnabled;
    public int ZuranaMode { get; private set; }
    public int ZuranaSteamTime { get; private set; } = -1;
    public Vector3 ZuranaHead { get; private set; } = Invalid;
    public Vector3 ZuranaHand { get; private set; } = Invalid;
    public ObjectReference ZuranaCopyTarget { get; private set; } = ObjectReference.None;
    private ObjectReference _zuranaAnchor = ObjectReference.None, _zuranaSecond = ObjectReference.None, _zuranaRecoil = ObjectReference.None;
    private Vector3 _zuranaHome = Invalid, _zuranaGoal = Invalid, _zuranaSteam = Invalid, _zuranaSteamForward;
    private string _zuranaCopyName = "";
    private int _zuranaResume, _zuranaAnimation, _zuranaAnimationWait, _zuranaGrabCooldown;
    internal static NavBody ZuranaBody => new(24, 256, 200, 48, 128);

    private void ResetZuranaBehaviour()
    {
        ZuranaMode = _zuranaResume = _zuranaAnimation = _zuranaAnimationWait = _zuranaGrabCooldown = 0;
        ZuranaSteamTime = -1;
        ZuranaHead = ZuranaHand = _zuranaHome = _zuranaGoal = _zuranaSteam = Invalid;
        _zuranaSteamForward = Vector3.Zero; _zuranaCopyName = "";
        ZuranaCopyTarget = _zuranaAnchor = _zuranaSecond = _zuranaRecoil = ObjectReference.None;
    }

    private bool ZuranaCommand(string? command)
    {
        if (!ZuranaCore || Behaviour != AiBehaviourKind.Zurana || command is null) { return false; }
        var parts = command.Split(';'); var mode = ZuranaMode;
        ObjectReference Argument(int i) => i < parts.Length ? ObjectTarget(parts[i], allowSpecialNames: false) : ObjectReference.None;
        switch (parts[0].Trim().ToUpperInvariant())
        {
            case "DUCK_N_GRAB": case "PLAYER_SAFE":
                mode = parts[0].Trim().Equals("DUCK_N_GRAB", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
                if (ZuranaMode == mode) { return true; }
                _zuranaAnchor = Argument(1); _zuranaSecond = Argument(2); _zuranaRecoil = Argument(3);
                _zuranaGoal = Invalid; ResetPath(); break;
            case "STEAM":
                if (World.Resolve(Argument(1)) is var source and >= 0)
                {
                    var at = World.WorldMatrix(source); _zuranaSteam = at.Translation;
                    _zuranaSteamForward = new(at.M11, at.M12, at.M13); ZuranaSteamTime = 0;
                }
                break;
            case "FIGHTCOPY":
                if (ZuranaMode == 3) { return true; }
                mode = 3; _zuranaCopyName = parts.Length > 1 ? parts[1].Trim() : "";
                ZuranaCopyTarget = Argument(1); _forcedTarget = ZuranaCopyTarget;
                if (Resolve(ZuranaCopyTarget) is { } copy) { Knowledge.SetRelation(copy, -1); }
                _zuranaAnchor = _zuranaSecond = _zuranaRecoil = ObjectReference.None; ResetPath(); break;
            // GC:10080BF0 лишь проверяет тип ядра, вызывающая функция игнорирует результат.
            case "FADE_IN": break;
            default: return false;
        }
        // Р15: STEAM/FADE_IN в жидкости не затирают отложенный режим текущим режимом 4.
        if (mode != ZuranaMode)
        { if (ZuranaMode is 4 or 5 or 6) { _zuranaResume = mode; } else { ZuranaMode = mode; } }
        Wake(); return true;
    }

    private CharacterObject? ZuranaPlayer() => AiWorld.Of(World).Players.Where(AiWorld.Valid)
        .OrderBy(c => Vector3.DistanceSquared(Position, Knowledge.Position(c))).ThenBy(c => c.PlayerNumber).FirstOrDefault();
    private bool ZuranaInLiquid() => ((World.Physics.GetMedium(Position, out _).MediumFlags
        | World.Physics.GetMedium(Position + new Vector3(0, 0, 32), out _).MediumFlags) & MediumFlags.Liquid) != 0;

    private void ZuranaAction()
    {
        if (_zuranaHome == Invalid) { _zuranaHome = Position; }
        if (ZuranaSteamTime >= 0 && ZuranaSteamTime < int.MaxValue) { ZuranaSteamTime++; }
        if (_zuranaGrabCooldown > 0) { _zuranaGrabCooldown--; }
        if (ZuranaMode == 4 || Tick % 10 == 0 && ZuranaInLiquid())
        {
            if (ZuranaMode != 4) { _zuranaResume = ZuranaMode; ZuranaMode = 4; ResetPath(); }
            else if (AiZuranaRules.LiquidLift(Position - PreviousPosition))
            { World.Physics.SetVelocity(Owner.Index, new Vector3(0, 0, 50)); }
            MoveTo(_zuranaHome, -1);
            if (Tick % 10 == 0 && !ZuranaInLiquid()) { ZuranaMode = _zuranaResume; ResetPath(); }
            return;
        }
        switch (ZuranaMode)
        {
            case 1: ZuranaDuck(); break;
            case 2:
                if (ZuranaPlayer() is { } player) { Taunt(player); }
                Devices.Move(Vector3.Zero); break;
            case 3:
                // GC:10076990 -> 0x6300;1 включает предмет второй руки (GC:10080AB0).
                _zuranaShieldEnabled = true;
                var target = Resolve(ZuranaCopyTarget);
                // Р15: после вселения имя принадлежит новому телу игрока; чужой переиспользованный слот не подходит.
                target ??= AiWorld.Of(World).Players.Where(c => AiWorld.Valid(c) && string.Equals(c.Name, _zuranaCopyName, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(c => Vector3.DistanceSquared(Position, Knowledge.Position(c))).ThenBy(c => c.PlayerNumber).FirstOrDefault();
                if (target is null) { _forcedTarget = EngageTarget = ObjectReference.None; ResetPath(); Devices.Move(Vector3.Zero); break; }
                ZuranaCopyTarget = _forcedTarget = World.Reference(target.Index); Knowledge.SetRelation(target, -1);
                if (Weapon?.Item.ItemType != 1) { Devices.Item(0, ControlRecord.Command(ControlCommands.Weapon, [1]), false); }
                LookAt(Knowledge.Position(target) + new Vector3(0, 0, 100));
                EngageTarget = _forcedTarget; Engage(target, false); break;
            default:
                if (!CombatAction()) { Idle(); } break;
        }
    }

    private IEnumerable<CharacterObject> ZuranaEnemies() => Knowledge.Entries
        .Select(entry => Resolve(entry.Target)).OfType<CharacterObject>().Where(Knowledge.Enemy);

    private void ZuranaDuck()
    {
        if (_zuranaAnimationWait <= 0) { Owner.AiStopAnimation(); _zuranaAnimation = 0; }
        else { _zuranaAnimationWait--; }
        TurnBodyToLook(.1f);
        var grabbed = _zuranaAnimation == 1 && ZuranaHand != Invalid
            ? ZuranaEnemies().FirstOrDefault(c => AiZuranaRules.InGrab(Knowledge.Position(c) - ZuranaHand)) : null;
        if (World.Resolve(_zuranaAnchor) is var anchor and >= 0)
        {
            var at = World.WorldMatrix(anchor); _zuranaHome = at.Translation;
            LookAt(Position + new Vector3(at.M11, at.M12, at.M13), false);
            if (_zuranaGoal == Invalid) { _zuranaGoal = Snap(_zuranaHome, 8, 1); if (_zuranaGoal == Invalid) { _zuranaGoal = Position; } }
            // GC:1007791A: x87-сравнение, движение пока distance² >= 1024.
            if (Vector3.DistanceSquared(Position, _zuranaGoal) >= 1024) { MoveTo(_zuranaGoal, -1); return; }
        }
        (ZuranaHead, ZuranaHand) = Owner.AiZuranaPoints();
        Devices.Move(Vector3.Zero); Devices.Stance(true);
        if (ZuranaSteamTime == 1 && ZuranaHead != Invalid && AiZuranaRules.SteamHit(ZuranaHead - _zuranaSteam))
        {
            var worldNumber = World.WorldNumber; var lifetime = Lifetime;
            if (World.Resolve(_zuranaRecoil) is var recoil and >= 0) { World.Send(recoil, new ObjectMessage(ObjectMessages.Impulse, 1)); }
            if (!Continuation(worldNumber, lifetime)) { return; }
            World.Send(Owner.Index, new ObjectMessage(GameMessages.Immortal, 0));
            World.Send(Owner.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo(500, DamageType.Fire)));
            if (!Continuation(worldNumber, lifetime) || Owner.IsDead) { return; }
            World.Send(Owner.Index, new ObjectMessage(GameMessages.Immortal, 1));
            return; // +168=-1 в конструкторе DLL: WAIT сразу возвращается в прежний режим.
        }
        if (ZuranaSteamTime is > 1 and < 50) { return; }
        if (grabbed is not null)
        {
            if (_zuranaGrabCooldown == 0)
            { ZuranaCrush(grabbed, 250, 4, .8f); _zuranaGrabCooldown = 20; }
            return;
        }
        if (_zuranaAnimation == 0 && ZuranaEnemies().Any(c => AiZuranaRules.CanStartGrab(Knowledge.Position(c) - Position)))
        { _zuranaAnimation = 1; ZuranaAnimate(World.RandomFraction("AiCore.ZuranaDuck.1", Owner.Index) < .5 ? 35 : 36); }
        else if (_zuranaAnimation != 3)
        {
            if (_zuranaAnimationWait == 0 && Tick % 10 == 0 && World.RandomFraction("AiCore.ZuranaDuck.2", Owner.Index) < .2)
            { _zuranaAnimation = 3; ZuranaAnimate(World.RandomFraction("AiCore.ZuranaDuck.3", Owner.Index) < .5 ? 21 : 22); }
        }
        else if (ZuranaHand != Invalid)
        {
            var worldNumber = World.WorldNumber; var lifetime = Lifetime;
            foreach (var enemy in ZuranaEnemies().ToArray())
            {
                if (AiWorld.Valid(enemy) && AiZuranaRules.InSwat(Knowledge.Position(enemy) - ZuranaHand))
                { ZuranaCrush(enemy, 5, 2, .4f); if (!Continuation(worldNumber, lifetime) || Owner.IsDead) { return; } }
            }
        }
    }
    private void ZuranaAnimate(int animation)
        => _zuranaAnimationWait = World.Send(Owner.Index, new ObjectMessage(GameMessages.CharacterAnimation, animation));
    private void ZuranaCrush(CharacterObject enemy, ushort damage, float strength, float lift)
        => World.Send(enemy.Index, new ObjectMessage(GameMessages.Damage, Sender: Owner.Index,
            Data: new DamageInfo(damage, DamageType.Crush) { Point = ZuranaHand, Force = AiZuranaRules.GrabForce(Knowledge.Position(enemy) - ZuranaHand, strength, lift) }));

    private void ResetZuranaSpawn()
    {
        ZuranaStage = _zuranaStageTick = 0; _zuranaStagesFound = false;
        _zuranaShieldEnabled = false;
        Array.Fill(_zuranaStages, ObjectReference.None);
    }

    // Стадии реагируют на тип события до PHYS_IMMUNE, независимо от количества урона.
    internal void ZuranaDamage(int attacker, DamageType type)
    {
        if (!ZuranaCore || Owner.PlayerNumber >= 0 || (type & DamageType.Special) == 0 || ZuranaStage >= 6) { return; }
        World.Send(Owner.Index, new ObjectMessage(GameMessages.Immortal, 1));
        if (!AiZuranaRules.AdvanceStage(ZuranaStage, World.Tick, _zuranaStageTick)) { return; }
        if (!_zuranaStagesFound)
        {
            _zuranaStagesFound = true;
            for (var i = 0; i < _zuranaStages.Length; i++) { _zuranaStages[i] = ObjectTarget($"stage{i + 1}"); }
        }
        var stage = ZuranaStage++;
        _zuranaStageTick = World.Tick;
        if (stage < 5 && World.Resolve(_zuranaStages[stage]) is var current and > 0)
        {
            if (stage > 0 && World.Resolve(_zuranaStages[stage - 1]) is var previous and > 0) { World.Destroy(previous); }
            var player = AiWorld.Of(World).Players.OrderBy(c => System.Numerics.Vector3.DistanceSquared(Position, Knowledge.Position(c)))
                .ThenBy(c => c.PlayerNumber).FirstOrDefault();
            var at = World.WorldMatrix(current);
            at.Translation = Position + AiZuranaRules.StageOffset(player is null ? null : Knowledge.Position(player) - Position);
            World.Send(current, new ObjectMessage(GameMessages.ModelParameter, 1));
            World.Physics.PlaceInWorld(current, at);
        }
        else if (stage == 5)
        {
            World.Send(Owner.Index, new ObjectMessage(GameMessages.Immortal, 0));
            if (World.Resolve(_zuranaStages[4]) is var last and > 0) { World.Destroy(last); }
            if (World.FindRandom("Copying_ep") is { } copying)
            { World.Send(copying.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: attacker)); }
        }
    }
}
