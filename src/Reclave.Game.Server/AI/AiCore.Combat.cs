using System.Numerics;
using System.Collections.Immutable;
using Reclave.Engine.Server;
using Reclave.Engine.Physics;
using Reclave.Game.Characters;
using Reclave.Game.Server.Rpg;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    private static readonly ImmutableArray<string> ManeuverKeys = ["AI_WAIT", "AI_CHARGE", "AI_FLANK", "AI_RIPOSTE", "AI_STANDFAST", "AI_DODGE"];
    public AiPersonalityKind Personality { get; private set; } = AiPersonalityKind.Normal;
    public AiManeuver Maneuver { get; private set; } = AiManeuver.Wait;
    private ObjectReference _forcedTarget = ObjectReference.None;
    public ObjectReference EngageTarget { get; private set; } = ObjectReference.None;
    private int _targetUpdates;
    private AiBehaviourKind? _combat;
    private bool _rangedEvading, _injured, _maneuverBlocking;
    // ReviewV4 #242 (#180): Entries.Any boxed the dictionary enumerator on every ranged tick.
    private bool UnderAttack => _injured || Knowledge.AnyConfirmed(AiFact.Attacking);
    private int _meleeThreshold, _shotThreshold, _patience, _maneuverTicks = 60, _combatPause = -1, _switchUntil, _blockTick = -100;
    private readonly int[] _maneuverWeights = new int[6];
    // ReviewV6 #267 (A6-1, plan item 3): cached random delegates - a fresh closure
    // per CanAttack/Rating call cost ~64 B in the settled combat tick.
    private Func<double>? _rngCanAttackMelee, _rngCanAttackRanged, _rngPatience, _rngChoose, _rngRangedEvade;
    private int _situationMovement, _situationFacing;
    private Vector3 _refuge = Invalid;
    // GC:core+2436/+2440/+2424 общие для Charge, Flank и Dodge.
    private int _escapeIndex = -1, _chargePhase, _chargeTimer;
    private Vector3 _chargeGoal = Invalid;
    private Vector3 _pursuitPoint = Invalid;
    private bool _pursuitDetour, _cautiousApproach;
    private int _approachTicks, _approachUntil;
    private float _approachDistance;
    private readonly List<ObjectReference> _escapePoints = [];
    public void SetPersonality(AiPersonalityKind personality)
    { Personality = personality; _meleeThreshold = _shotThreshold = _patience = 0; _combat = null; _rangedEvading = _cautiousApproach = false; }
    private void ResetCombat()
    {
        _combat = null; _rangedEvading = _maneuverBlocking = false; _forcedTarget = ObjectReference.None; Maneuver = AiManeuver.Wait;
        EngageTarget = ObjectReference.None; _targetUpdates = 0; _injured = false;
        _tauntAnimation = -1;
        _pursuitPoint = Invalid; _pursuitDetour = _cautiousApproach = false;
        _approachTicks = _approachUntil = 0; _approachDistance = 0;
        _switchUntil = 0;
        _maneuverTicks = 60; _combatPause = -1;
        _situationMovement = _situationFacing = 0; _blockTick = -100;
        _refuge = _chargeGoal = Invalid; _chargePhase = 0; _chargeTimer = -1; _escapeIndex = -1; _escapePoints.Clear();
    }
    private bool CombatAction()
    {
        var entering = _combat is null;
        var enemy = CombatTarget();
        if (enemy is null)
        {
            if (_combat == AiBehaviourKind.Avoid || Behaviour == AiBehaviourKind.Avoid) { Avoid(); return true; }
            if (Behaviour is AiBehaviourKind.Engage or AiBehaviourKind.Ambush)
            {
                _combat = Behaviour;
                _rangedEvading = _rangedEvading ? !Knowledge.Entries.Select(e => Resolve(e.Target)).OfType<CharacterObject>()
                    .Any(c => (Knowledge.Enemy(c) && Knowledge.SpotsUs(c) && Knowledge.Detected(c) && Knowledge.Los(c)) || Knowledge.Attacking(c))
                    : WantsCautiousApproach();
                if (!_rangedEvading || !Evade(null)) { Idle(); }
                Goal = _pursuitPoint = Invalid; ResetPath(); return true;
            }
            _combat = null; return false;
        }
        if (Behaviour is AiBehaviourKind.Engage or AiBehaviourKind.Ambush or AiBehaviourKind.Avoid) { _combat = Behaviour; }
        else if (_combat is null)
        {
            _combat = Personality switch
            {
                AiPersonalityKind.Passive => null, AiPersonalityKind.Coward => AiBehaviourKind.Avoid,
                AiPersonalityKind.Sneaker => SneakerCombat(), _ => AiBehaviourKind.Engage,
            };
        }
        if (_combat is null) { return false; }
        if (entering)
        {
            StopPath(); _wander = Invalid; _wanderSpeed = 0;
            // GC:100A30E0 сбрасывает расследование целиком: поворот к шуму тоже, иначе следующий
            // шум после боя идёт в расследование без задержки и реплики (ReviewV2 A5, №146).
            _investigating = false; _noise = Invalid; _noiseTurning = false;
        }
        if (_combat == AiBehaviourKind.Avoid) { Avoid(); return true; }
        if (_combat == AiBehaviourKind.Ambush && Knowledge.Attacking(enemy))
        {
            // Р15: Passive не создаёт подповедение; остаёмся на месте, не разыменовываем null.
            if (Personality != AiPersonalityKind.Passive) { _combat = Personality == AiPersonalityKind.Coward ? AiBehaviourKind.Avoid : AiBehaviourKind.Engage; }
        }
        Engage(enemy, _combat == AiBehaviourKind.Ambush); return true;
    }
    private CharacterObject? CombatTarget()
    {
        var forced = Resolve(_forcedTarget);
        if (forced is not null) { Target = _forcedTarget; }
        var enemy = forced ?? Resolve(EngageTarget);
        if (forced is null && enemy is not null && (!Knowledge.Enemy(enemy) || !Knowledge.Spotted(enemy))) { enemy = null; }
        if (enemy is null)
        {
            if (_combat is not null) { Observe(); }
            enemy = Resolve(Target); _targetUpdates = 0;
        }
        else if (forced is null && Weapon is { Usable: true } weapon && !weapon.InRange(enemy) && ++_targetUpdates % 10 == 0)
        { Observe(); enemy = Resolve(Target) ?? enemy; }
        var reference = enemy is null ? ObjectReference.None : World.Reference(enemy.Index);
        if (reference != EngageTarget)
        {
            Goal = _pursuitPoint = enemy is null ? Invalid : Snap(Knowledge.Position(enemy));
            _chargeGoal = Invalid;
            _pursuitDetour = _cautiousApproach = false;
            EngageTarget = reference;
        }
        return enemy;
    }
    private AiBehaviourKind SneakerCombat()
    {
        var enemies = AiWorld.Of(World).Characters.Where(Knowledge.Enemy).ToArray();
        var observers = enemies.Count(Knowledge.SpotsUs); var attackers = enemies.Count(Knowledge.Attacking);
        return observers == 0 && attackers == 0 ? AiBehaviourKind.Ambush : observers <= 1 && observers + attackers <= 2 ? AiBehaviourKind.Engage : AiBehaviourKind.Avoid;
    }
    private bool CanAttack(CharacterObject enemy)
    {
        if (Personality == AiPersonalityKind.Passive || Weapon is not { Usable: true } weapon || ShouldBlock(enemy)) { return false; }
        var rating = weapon.Rating(enemy);
        if (weapon.Melee)
        {
            if (_meleeThreshold == 0) { _meleeThreshold = AiCombatRules.Threshold(Personality, false, _rngCanAttackMelee ??= () => World.RandomFraction("AiCore.CanAttack.1", Owner.Index)); }
            if (_meleeThreshold > rating) { return false; }
            _meleeThreshold = 0; return rating > 0;
        }
        if (_shotThreshold == 0) { _shotThreshold = AiCombatRules.Threshold(Personality, true, _rngCanAttackRanged ??= () => World.RandomFraction("AiCore.CanAttack.2", Owner.Index)); }
        if (_patience == 0) { _patience = AiCombatRules.Patience(Personality, _rngPatience ??= () => World.RandomFraction("AiPersonality.Patience", Owner.Index)); }
        var allowed = rating >= _shotThreshold || rating > 0 && Tick % (_patience / 3 + 1) == 0 && _patience < World.RandomFraction("AiCore.CanAttack.4", Owner.Index) * 100;
        if (allowed) { _shotThreshold = _patience = 0; }
        else if (_patience > 0 && Owner.Rpg.Attribute("wait").Current == 0) { _patience--; }
        return allowed;
    }
    // GC:100A0EA0 с рейтингом щита 1008FF40: щит в руке и годен, свой `wait` 0, чужое оружие
    // блокируемое; без цели (enemy null) — блокируемость не спрашивается.
    private bool ShieldRating(CharacterObject? enemy)
    {
        if (ZuranaCore && !_zuranaShieldEnabled) { return false; }
        if (Owner.Rpg.Inventories[1].Equipped is not { } shield
            || shield is not RpgShield && !shield.AiType.Equals("SHIELD_MAGIC", StringComparison.OrdinalIgnoreCase)) { return false; }
        var attacker = enemy?.Rpg.Inventories[0].Equipped as RpgWeapon;
        var usable = (shield.Flags & RpgItemFlags.Removed) == 0;
        if (shield.AiType.Equals("SHIELD_MAGIC", StringComparison.OrdinalIgnoreCase))
        { var weapon = Weapon?.Item; usable &= weapon is not null && Config.UseFlags.HasFlag(AiUseFlags.MagicShield) && _injured
                && Config.Skill >= 25 && Owner.Rpg.Attribute("mana").Current >= weapon.ShieldManaCost * 60 / Math.Max(1, weapon.ShieldManaDrawDelay); }
        return AiWeaponRules.BlockRating(usable, Owner.Rpg.Attribute("wait").Current != 0, enemy is null, attacker is not null,
            (int)(attacker?.DamageType ?? 0)) > 0;
    }
    // Слот 12 личности: Berserker — никогда (1009D540), Coward — по рейтингу щита (1009D2B0), прочие —
    // ещё и цель атакует, а щит не поднимался последние 10 тактов (1009CC50). `alwaysblock` сюда не
    // входит: он поднимает щит только в погоне (Pursue), иначе ИИ с ним никогда не атакует (CanAttack).
    private bool ShouldBlock(CharacterObject enemy) => Personality != AiPersonalityKind.Berserker && ShieldRating(enemy)
        && (Personality == AiPersonalityKind.Coward || Knowledge.Attacking(enemy) && Tick - _blockTick >= 10);
    private void Block(CharacterObject enemy)
    { if (ShouldBlock(enemy)) { RaiseShield(); } }
    // Слот 49 ядра (GC:100A5680), его зовут WAIT (100A6170) и занятый жест (100A56D0): щит по одному
    // рейтингу, без условий личности.
    private void ShieldBlock(CharacterObject? enemy)
    { if (ShieldRating(enemy)) { RaiseShield(); } }
    // Нажатие щита (1008FD70).
    private void RaiseShield()
    { if (Devices.Item(1, null, true)) { _blockTick = Tick; } }
    private void Engage(CharacterObject enemy, bool stationary)
    {
        LookAt(Knowledge.Eye(enemy));
        if (Config.UseRanged >= 0 && Tick % 20 == 0 && Tick >= _switchUntil)
        { SwitchWeapon(Vector3.DistanceSquared(Position, Knowledge.Position(enemy)) < Config.UseRanged * Config.UseRanged ? 2 : 1); _switchUntil = Tick + 20; }
        if (Weapon is not { Usable: true } weapon)
        { SwitchWeapon(); Devices.Move(Vector3.Zero); return; }
        var held = Behaviour == AiBehaviourKind.Hold && HoldLeash();
        if (weapon.Ranged)
        {
            Cost = Math.Max(Cost, 5);
            bool HeldByEnemy() => AnyMeleeThreat();
            var shockwave = weapon.Item.ClassName.Equals("stafffire", StringComparison.OrdinalIgnoreCase)
                && (Config.UseFlags & AiUseFlags.Shockwave) != 0 && (Owner.Core.Flags & CharacterFlags.Blocking) != 0
                && Owner.Rpg.Attribute("mana").Current >= weapon.Item.ShockwaveManaCost && HeldByEnemy();
            var attack = shockwave || CanAttack(enemy);
            weapon.Aim(enemy, attack);
            if (stationary || held || attack) { Goal = _pursuitPoint = Invalid; ResetPath(); Devices.Move(Vector3.Zero); }
            else if (weapon.InRange(enemy))
            {
                Block(enemy);
                var meleeThreat = Personality is AiPersonalityKind.Normal or AiPersonalityKind.Sneaker && AnyMeleeThreat();
                // GC:100A4C90 читает уже подтверждённые ATTACKING, не опрашивает новые факты.
                var attacked = UnderAttack;
                _rangedEvading = AiCombatRules.RangedEvade(Personality, _rangedEvading, meleeThreat, attacked,
                    Owner.Rpg.Attribute("wait").Current, weapon.AttackCounter,
                    _rngRangedEvade ??= () => World.RandomFraction("AiCore.Engage.3", Owner.Index));
                if (!_rangedEvading || !(Config.Skill < World.RandomFraction("AiCore.Engage.4", Owner.Index) * 100 && RetreatFromMelee(enemy)) && !Evade(enemy))
                { Devices.Move(Vector3.Zero); }
                else if ((Config.UseFlags & AiUseFlags.SwitchWeapon) != 0 && Tick % 10 == 0 && Tick >= _switchUntil
                    && World.RandomFraction("AiCore.Engage.1", Owner.Index) < .3 && HeldByEnemy() && weapon.Class is not (>= 20 and <= 33))
                { SwitchWeapon(2); _switchUntil = Tick + 40 + (int)(World.RandomFraction("AiCore.Engage.2", Owner.Index) * 60); }
                Goal = _pursuitPoint = Invalid; ResetPath();
            }
            else { Pursue(enemy); }
            return;
        }
        var service = AiWorld.Of(World); var owner = World.Reference(Owner.Index);
        var distance = AiPerception.DistanceSquared(Position, Knowledge.Position(enemy));
        var priority = (byte)Math.Clamp((int)(255 * (1 - distance / 65536)), 0, 255);
        var queue = HasAlliedPlayer ? service.AllyMelee : service.EnemyMelee;
        var token = queue.Request(owner, priority, World.Tick);
        service.Pursuits.Request(owner, Priority, World.Tick);
        if (stationary || held) { weapon.Aim(enemy, token && CanAttack(enemy)); Block(enemy); Devices.Move(Vector3.Zero); UpdateMeleeCost(); return; }
        if (!MeleeThreat(enemy))
        {
            if (weapon.Rating(enemy) != 0)
            {
                Maneuver = AiManeuver.Charge; _situationMovement = _situationFacing = 0;
                _chargePhase = 0; _chargeTimer = -1; _chargeGoal = Invalid; _combatPause = -1;
                ExecuteManeuver(enemy, token ? AiManeuver.Charge : AiManeuver.Wait);
                Cost = Math.Max(Cost, 10);
            }
            else
            {
                Maneuver = AiManeuver.Wait; _situationMovement = _situationFacing = 0;
                _chargeGoal = Invalid; _chargePhase = 0; _chargeTimer = -1; _combatPause = -1;
                MaybeSwitchMeleeWeapon(); Pursue(enemy); BattleVoice(enemy); UpdateMeleeCost(enemy);
            }
            return;
        }
        SelectMeleeManeuver(enemy, token);
        if (_combatPause > 0) { Devices.Move(Vector3.Zero); _combatPause--; }
        if (_maneuverBlocking)
        {
            if (_injured || ManeuverShield is null) { _maneuverBlocking = false; }
            // GC:1007A9A0: блокировка приёма занимает устройство, но не нажимает вторую атаку.
            else { Devices.Item(1, null, false); }
        }
        if (!token)
        {
            ExecuteManeuver(enemy, _injured ? AiManeuver.StandFast : AiManeuver.Wait, false);
            UpdateMeleeCost();
            return;
        }
        ExecuteManeuver(enemy, Maneuver);
        UpdateMeleeCost();
    }
    private void MaybeSwitchMeleeWeapon()
    {
        if ((Config.UseFlags & AiUseFlags.SwitchWeapon) != 0 && Tick % 5 == 0 && Tick >= _switchUntil
            && World.RandomFraction("AiCore.Engage.5", Owner.Index) < .4)
        { SwitchWeapon(); _switchUntil = Tick + 40 + (int)(World.RandomFraction("AiCore.Engage.6", Owner.Index) * 60); }
    }
    private bool RetreatFromMelee(CharacterObject enemy)
    {
        var paths = AiWorld.Of(World).Paths;
        if (!MeleeThreat(enemy) || paths is null) { return false; }
        var from = Snap(Position, 2, 1); var to = Snap(2 * Position - Knowledge.Position(enemy), 2, 1);
        var point = Invalid;
        if (from != Invalid && to != Invalid)
        { _ = paths.Navigation.Queries.Straight(from, to, _request?.Body ?? Reclave.Engine.Server.Navigation.NavBody.Standard, out point); }
        if (point == Invalid || AiPerception.DistanceSquared(point, from) < 144) { Devices.Move(Vector3.Zero); }
        else { MoveTowards(point, -1); }
        return true;
    }
    private void UpdateMeleeCost(CharacterObject? pursuing = null)
    {
        if (Weapon?.AttackCounter >= 0 || Position != PreviousPosition
            && (pursuing is null || AiPerception.DistanceSquared(Position, Knowledge.Position(pursuing)) < 40000))
        { Cost = Math.Max(Cost, 10); }
    }
    private void SelectMeleeManeuver(CharacterObject enemy, bool token)
    {
        if (_injured)
        {
            Maneuver = AiManeuver.Dodge;
            _maneuverTicks = 20 + (int)(World.RandomFraction("AiCore.Engage.Injured", Owner.Index) * 80);
            return;
        }
        if (Lod <= 1) { Maneuver = AiManeuver.StandFast; return; }
        // GC:1007A9A0: остаток уменьшается при каждом действии, решение привязано к фазе AI-такта.
        var expired = _maneuverTicks-- < 0;
        if (!expired && (!token || Tick % AiCombatRules.DecisionPeriod(Config.Skill, Maneuver == AiManeuver.Wait) != 0)) { return; }
        if (!expired)
        {
            if (World.RandomFraction("AiCore.Engage.7", Owner.Index) * 50 < Config.Skill) { AnalyzeSituation(enemy); }
            else { _situationMovement = _situationFacing = 0; }
        }
        else { _maneuverTicks = 20 + (int)(World.RandomFraction("AiCore.Engage.Expired", Owner.Index) * 80); }
        var old = Maneuver;
        for (var k = 0; k < ManeuverKeys.Length; k++) { _maneuverWeights[k] = (int)Config.Number(ManeuverKeys[k], 10); }
        var configured = _maneuverWeights;
        Maneuver = AiCombatRules.Choose(Personality, expired ? AiManeuver.Wait : old,
            expired ? 0 : _situationMovement, expired ? 0 : _situationFacing, configured,
            (_rngChoose ??= () => World.RandomFraction("AiCombatRules.Choose", Owner.Index)));
        if (expired && (Maneuver == old || old == AiManeuver.Wait && Maneuver == AiManeuver.StandFast
            || old == AiManeuver.StandFast && Maneuver == AiManeuver.Wait))
        { Maneuver = old == AiManeuver.Charge ? AiManeuver.Flank : AiManeuver.Charge; }
        _chargeGoal = Invalid;
        if (expired || Maneuver != old)
        {
            _chargePhase = 0; _chargeTimer = -1;
            if (!expired) { _maneuverTicks = 60 + (int)(World.RandomFraction("AiCore.Engage.9", Owner.Index) * 140); }
            if (Maneuver != AiManeuver.Wait && old != AiManeuver.Wait && _combatPause <= 0)
            { _combatPause = (int)(World.RandomFraction("AiCore.Engage.10", Owner.Index) * (Config.Skill >= 50 ? 5 : 10)); }
        }
        if (!expired)
        {
            _maneuverBlocking = (Config.UseFlags & AiUseFlags.AlwaysBlock) == 0 && ManeuverShield is not null
                && !_injured && _situationMovement != 1 && _situationFacing != 4
                && Config.Skill < World.RandomFraction("AiCore.Engage.8", Owner.Index) * 50;
        }
    }
    private void AnalyzeSituation(CharacterObject enemy)
    {
        var position = Knowledge.Position(enemy);
        var bearing = AiPerception.Angle(position, Position, enemy.Motion.Look.Z);
        // GC:1007A5C0 не опрашивает атаку у цели, повёрнутой спиной.
        if (Math.Abs(bearing) > .375) { _situationMovement = 0; _situationFacing = 1; return; }
        var motion = AiWorld.Of(World).Motion(enemy);
        var movement = AiPerception.Angle(position - motion, position, (float)(bearing + enemy.Motion.Look.Z));
        var attacking = Knowledge.Attacking(enemy);
        (_situationMovement, _situationFacing) = AiCombatRules.Situation(bearing, motion.LengthSquared(), movement,
            attacking, !attacking && Threat(enemy, 1));
    }
    private void Pursue(CharacterObject enemy)
    {
        // GC:100A4EF0: с `alwaysblock` погоня держит щит каждый такт, рейтинг щита — без цели.
        if ((Config.UseFlags & AiUseFlags.AlwaysBlock) != 0) { ShieldBlock(null); }
        var service = AiWorld.Of(World);
        var position = Knowledge.Position(enemy);
        if (_cautiousApproach)
        {
            var threats = service.Characters.Where(Knowledge.Enemy).ToArray();
            var safe = Personality == AiPersonalityKind.Sneaker ? !threats.Any(Knowledge.Los)
                : !threats.Any(c => Knowledge.Attacking(c) || Knowledge.Spotted(c) && Knowledge.Detected(c) && Knowledge.Los(c));
            if (safe) { _cautiousApproach = false; }
            else if (Weapon?.Melee == true && _approachTicks % 20 == 19
                && Math.Pow(_approachDistance - (_approachTicks / 19) * 64, 2) < Vector3.DistanceSquared(Position, position))
            { _cautiousApproach = false; _approachUntil = World.Tick + 40 + (int)(World.RandomFraction("AiCore.Pursue.1", Owner.Index) * 60); }
        }
        else if (World.Tick > _approachUntil && WantsCautiousApproach())
        {
            _cautiousApproach = true; _approachTicks = 0; _approachDistance = Vector3.Distance(Position, position);
            _pursuitPoint = Invalid; ResetPath();
        }
        if (_cautiousApproach && Evade(enemy, destination: position)) { _approachTicks++; return; }
        _cautiousApproach = false; _approachUntil = World.Tick + 20 + (int)(World.RandomFraction("AiCore.Pursue.2", Owner.Index) * 40);
        if (_pursuitDetour)
        {
            if (!Evade(enemy, destination: position)) { Devices.Move(Vector3.Zero); }
            if (Tick % 100 == 0 && (Vector3.DistanceSquared(position, _pursuitPoint) > 4096 || World.RandomFraction("AiCore.Pursue.3", Owner.Index) < .2))
            { _pursuitDetour = false; _pursuitPoint = Invalid; ResetPath(); }
            return;
        }
        var distance = Vector3.DistanceSquared(Position, position);
        if (distance <= 2304) { Devices.Move(Vector3.Zero); return; }
        if (!service.Pursuits.Request(World.Reference(Owner.Index), Priority, World.Tick) && !HasAlliedPlayer)
        {
            ExecuteManeuver(enemy, AiManeuver.Wait, false); ResetPath();
            if (Weapon?.Melee == true && (Config.UseFlags & AiUseFlags.SwitchWeapon) != 0) { SwitchWeapon(1); }
            Wake(3); return;
        }
        var update = _pursuitPoint == Invalid || _pathArrived || Vector3.DistanceSquared(Position, _pursuitPoint) < 4096
            || Tick % 50 == 0 && Vector3.DistanceSquared(position, _pursuitPoint) > Math.Max(4096, distance * .04f);
        if (update)
        {
            _pursuitPoint = service.Paths is null ? position : Snap(position, 2, 1);
            ResetPath();
        }
        if (_pursuitPoint == Invalid || !MoveTo(_pursuitPoint, -1, true) || PathState is 0 or 4)
        {
            _pursuitDetour = true; _pursuitPoint = position; ResetPath();
            if (Weapon?.Melee == true && (Config.UseFlags & AiUseFlags.SwitchWeapon) != 0) { SwitchWeapon(1); }
            Wake(3);
        }
    }
    private bool WantsCautiousApproach()
    {
        if (Personality is AiPersonalityKind.Berserker or AiPersonalityKind.Passive) { return false; }
        if (_injured) { return true; }
        if (Personality != AiPersonalityKind.Coward && (Config.UseFlags & AiUseFlags.AlwaysBlock) == 0
            && Config.Skill * Config.Skill <= World.RandomFraction("AiCore.WantsCautiousApproach.1", Owner.Index) * 9900 + 100) { return false; }
        var count = SnapshotEntries();
        for (var i = 0; i < count; i++)
        { if (Resolve(_observeSnapshot[i].Target) is CharacterObject c && (Threat(c, 0) || Knowledge.Attacking(c))) { return true; } }
        return false;
    }
    private void ExecuteManeuver(CharacterObject enemy, AiManeuver maneuver, bool attack = true)
    {
        if (maneuver == AiManeuver.Wait)
        {
            if (attack) { MaybeSwitchMeleeWeapon(); }
            if (_tauntAnimation >= 0) { Taunt(enemy); return; }
            var squared = AiPerception.DistanceSquared(Position, Knowledge.Position(enemy));
            if (squared < 4096 && Evade(enemy)) { return; }
            if (Weapon?.Ranged != true)
            {
                if (squared > 10000 && Tick % 10 == 0 && Config.Number("AI_TAUNTCHANCE", 20)
                    > World.RandomFraction("AiCore.Wait.Taunt", Owner.Index) * 200) { Taunt(enemy); return; }
                ShieldBlock(enemy);
            }
            Idle();
            return;
        }
        if (maneuver == AiManeuver.Riposte)
        {
            if (attack && Devices.ItemFree(0) && CanAttack(enemy)) { Weapon?.Aim(enemy, true); }
            ExecuteManeuver(enemy, AiCombatRules.Riposte(Weapon?.AttackCounter ?? -1), attack);
            return;
        }
        if (maneuver == AiManeuver.Dodge)
        { Dodge(enemy); return; }
        LookAt(Knowledge.Eye(enemy)); var weapon = Weapon;
        var started = attack && Devices.ItemFree(0) && CanAttack(enemy);
        weapon?.Aim(enemy, started);
        // CHARGE/FLANK/STANDFAST (100AB7D0, 100A5830, 100A62E0): атака, иначе щит по рейтингу ядра
        // (100A0EA0, без условий личности), иначе взгляд на цель.
        if (!started) { ShieldBlock(enemy); }
        var position = Knowledge.Position(enemy); var distance = Vector3.DistanceSquared(Position, position);
        switch (maneuver)
        {
            // 100A62E0 после выбора ещё зовёт слот 49 (100A5680): щит поднимается и при начатой атаке.
            case AiManeuver.StandFast: ShieldBlock(enemy); Devices.Move(Vector3.Zero); break;
            case AiManeuver.Wait:
                if (_tauntAnimation >= 0 || Tick % 100 == 0 && Lod > 1) { Taunt(enemy); }
                if (distance >= 4096 || !Evade(enemy)) { Devices.Move(Vector3.Zero); }
                break;
            case AiManeuver.Dodge: Dodge(enemy); break;
            case AiManeuver.Shield:
                if (Owner.Rpg.Inventories[1].Equipped is RpgShield) { Block(enemy); Charge(enemy, started); } else { Dodge(enemy); }
                break;
            case AiManeuver.Flank:
                Flank(enemy, attack); break;
            default: Charge(enemy, started); break;
        }
    }
    private void Flank(CharacterObject enemy, bool attack = true)
    {
        var position = Knowledge.Position(enemy);
        if (_chargeGoal == Invalid || Tick % 40 == 0 || Vector3.DistanceSquared(Position, _chargeGoal) < 256)
        {
            var angle = enemy.Motion.Look.Z * Math.Tau;
            var forward = new Vector3((float)Math.Cos(angle), (float)-Math.Sin(angle), 0);
            var bearing = AiPerception.Angle(position, Position, enemy.Motion.Look.Z);
            var desired = Math.Abs(bearing) > .375 ? position : Math.Abs(bearing) > .25 ? position - forward * 48
                : position + new Vector3(-forward.Y, forward.X, 0) * (bearing < 0 ? 96 : -96);
            var heading = AiPerception.Angle(Position, desired, 0, false);
            var goal = FreeCombatPoint(heading, 2 * Owner.State.SpeedForward + 17, .0625, .0625);
            if (goal != Invalid) { _chargeGoal = goal; }
        }
        if (_chargeGoal != Invalid) { MoveTowards(_chargeGoal, Vector3.DistanceSquared(Position, position) < 40000 ? 4 : Owner.State.SpeedForward); }
        else if (!Evade(enemy)) { ExecuteManeuver(enemy, AiManeuver.Charge, attack); }
    }
    private void Dodge(CharacterObject enemy)
    {
        if (_chargePhase == 1)
        {
            ExecuteManeuver(enemy, AiManeuver.Flank);
            if (--_chargeTimer <= 0) { _chargePhase = 0; _chargeTimer = -1; }
            return;
        }
        if (ShouldBlock(enemy)) { Block(enemy); }
        else if (Devices.ItemFree(0) && Config.Skill > World.RandomFraction("AiCore.Dodge.Attack", Owner.Index) * 100
            && CanAttack(enemy)) { Weapon?.Aim(enemy, true); }
        if (!Evade(enemy)) { ExecuteManeuver(enemy, AiManeuver.Wait, false); }
        if (_chargeTimer < 0) { _chargeTimer = 10 + (int)(World.RandomFraction("AiCore.Dodge.1", Owner.Index) * (Config.Skill / 2 + 10)); }
        else if (_chargeTimer > 0) { _chargeTimer--; }
        else
        {
            var chance = (int)(2 * Config.Skill - Config.Skill * Config.Skill * .01f);
            _chargePhase = chance > World.RandomFraction("AiCore.Dodge.2", Owner.Index) * 100 ? 1 : 3;
            _chargeTimer = 10 + (int)(World.RandomFraction("AiCore.Dodge.3", Owner.Index) * (_chargePhase == 1 ? 20 : 40));
        }
    }
    private void Charge(CharacterObject enemy, bool started)
    {
        var point = Knowledge.Position(enemy); var delta = point - Position;
        var distance = AiPerception.DistanceSquared(Position, point);
        // GC:100AB83F: таймер отхода начинается только ближе 48 единиц после попытки атаки.
        if (started && distance < 2304 && _chargePhase != 1)
        { _chargePhase = 1; _chargeTimer = Owner.Rpg.Attribute("wait").Current / 2 + (int)(World.RandomFraction("AiCore.Charge.1", Owner.Index) * 20); }
        if (_chargePhase == 3)
        { Devices.Move(Vector3.Zero); if (--_chargeTimer <= 0) { _chargePhase = 0; } return; }
        if (_chargePhase == 2)
        {
            if (--_chargeTimer <= 0 || _chargeGoal == Invalid || Vector3.DistanceSquared(Position, _chargeGoal) < 1024)
            { _chargePhase = 3; _chargeTimer = (int)((World.RandomFraction("AiCore.Charge.2", Owner.Index) + 1) * 10); Devices.Move(Vector3.Zero); }
            else { MoveTowards(_chargeGoal, -1); }
            return;
        }
        var minimum = Weapon?.Range(null).Minimum ?? 0;
        if (distance < 1296 || distance < minimum * minimum && Owner.Rpg.Attribute("wait").Current > 5)
        { Devices.Move(Vector3.Zero); }
        else if (delta.Z is > 32 and < 64 && distance < 6400 && delta.X * delta.X + delta.Y * delta.Y < 4096)
        { JumpTowards(point); }
        else
        {
            if (_chargeGoal == Invalid || Vector3.DistanceSquared(point, _chargeGoal) > 1024)
            { _chargeGoal = AiWorld.Of(World).Paths is null ? Invalid : Snap(point, 8, 1); }
            if (_chargeGoal != Invalid) { MoveTo(_chargeGoal, -1, true); }
            else { MoveTowards(point, distance < 2304 ? .5f : 1); }
        }
        if (_chargePhase == 1 && --_chargeTimer <= 0)
        {
            var radius = 48 + (float)World.RandomFraction("AiCore.Charge.3", Owner.Index) * 16;
            var heading = AiPerception.Angle(point, Position, 0, false);
            _chargeGoal = FreeCombatPoint(heading, radius, .25);
            _chargePhase = _chargeGoal == Invalid ? 3 : 2;
            _chargeTimer = _chargePhase == 2 ? 20 : (int)((World.RandomFraction("AiCore.Charge.4", Owner.Index) + 1) * 10);
        }
    }
    private Vector3 FreeCombatPoint(double heading, float radius, double step, double? spread = null)
    {
        // GC:100A45C0 принимает направление как float, до вычисления sin/cos.
        heading = (float)heading;
        var paths = AiWorld.Of(World).Paths;
        var side = World.RandomFraction("AiCore.FreeCombatPoint.1", Owner.Index) <= .5 ? -1 : 1;
        var count = (int)Math.Round((spread ?? step) / step);
        for (var i = 0; i <= 2 * count; i++)
        {
            var offset = ((i + 1) / 2) * step * (i % 2 == 1 ? -side : side);
            var angle = (heading + offset) * Math.Tau;
            var point = Position + new Vector3((float)(Math.Cos(angle) * radius), (float)-Math.Sin(angle) * radius, 0);
            if (paths is not null) { point = Snap(point, 5, 0); }
            if (point == Invalid) { continue; }
            if (paths is not null)
            {
                // GC:100A45C0: навигационная прямая уже решает допуск точки.
                var start = Snap(Position, -1, 0);
                if (start != Invalid && paths.Navigation.Queries.Straight(start, point, _request?.Body ?? Reclave.Engine.Server.Navigation.NavBody.Standard, out _)) { return point; }
                continue;
            }
            var from = World.WorldMatrix(Owner.Index); from.Translation = Position + Vector3.UnitZ;
            var to = from; to.Translation = point + Vector3.UnitZ;
            var info = CollisionInfo.Create();
            if (!World.Physics.IntersectState(-1, Owner.Core.Physics, from, to, Owner.Index, ref info)) { return point; }
        }
        return Invalid;
    }
    private bool Evade(CharacterObject? enemy, bool lateral = false, Vector3? destination = null)
    {
        var away = Vector3.Zero; var last = Vector3.Zero;
        var melee = !lateral && AnyMeleeThreat();
        // AnyMeleeThreat uses the same snapshot buffer; copy again before walking it.
        var threatCount = SnapshotEntries();
        for (var threatIndex = 0; threatIndex < threatCount; threatIndex++)
        {
            if (Resolve(_observeSnapshot[threatIndex].Target) is not CharacterObject threat || !Knowledge.Enemy(threat)) { continue; }
            if (!melee || !Threat(threat, 1)) { continue; }
            var vector = Position - Knowledge.Position(threat); vector.Z = 0; var squared = vector.LengthSquared();
            if (squared <= 0) { continue; }
            last = vector * ((Knowledge.Attacking(threat) ? 2 : 1) / squared);
            away += last;
        }
        if (away == Vector3.Zero && last != Vector3.Zero)
        { away = new(-last.Y, last.X, 0); if (World.RandomFraction("AiCore.Evade.1", Owner.Index) > .5) { away = -away; } }
        var point = Invalid;
        if (away.LengthSquared() > 0)
        { point = FreeCombatPoint(AiPerception.Angle(Position, Position + away, 0, false), 2 * Owner.State.SpeedForward + 17, .125, .25); }
        if (point == Invalid)
        {
            CharacterObject? shooter = null; var shooterSpotted = false; var shooterDistance = float.MaxValue;
            for (var threatIndex = 0; threatIndex < threatCount; threatIndex++)
            {
                if (Resolve(_observeSnapshot[threatIndex].Target) is not CharacterObject candidate || !Knowledge.Enemy(candidate)) { continue; }
                if (!Threat(candidate, 2) && !Knowledge.Attacking(candidate)) { continue; }
                var spotted = Knowledge.Spotted(candidate);
                var distance = Vector3.DistanceSquared(Position, Knowledge.Position(candidate));
                if (shooter is null || spotted && !shooterSpotted || spotted == shooterSpotted && distance < shooterDistance)
                { shooter = candidate; shooterSpotted = spotted; shooterDistance = distance; }
            }
            if (shooter is null) { return false; }
            if (ShouldBlock(shooter) && (Vector3.DistanceSquared(Position, Knowledge.Position(shooter)) < 160000 || Knowledge.Awareness(shooter)))
            {
                Block(shooter);
                if (destination is { } goal) { MoveTo(goal, -1, true); }
                else { Devices.Move(Vector3.Zero); }
                return true;
            }
            var heading = AiPerception.Angle(Position, Knowledge.Position(shooter), 0, false);
            var side = World.RandomFraction("AiCore.Evade.2", Owner.Index) <= .5 ? -.25 : .25;
            if (destination is { } desired)
            { side = AiPerception.Angle(Position, desired, (float)heading, false) < 0 ? -.25 : .25; }
            point = FreeCombatPoint(heading + side, 48, .125);
            if (point == Invalid) { point = FreeCombatPoint(heading - side, 48, .125); }
        }
        if (point == Invalid) { return false; }
        var backward = Vector3.Dot(point - Position, new Vector3((float)Math.Cos(Owner.Motion.Look.Z * Math.Tau), (float)-Math.Sin(Owner.Motion.Look.Z * Math.Tau), 0)) < 0;
        MoveTowards(point, backward ? Config.EvadeSpeed : Owner.State.SpeedForward); ResetPath(); return true;
    }
    // GC:100A0E10 перебирает записи знания в их порядке, до первой угрозы.
    private bool AnyMeleeThreat()
    {
        var count = SnapshotEntries();
        for (var i = 0; i < count; i++)
        { if (Resolve(_observeSnapshot[i].Target) is CharacterObject c && MeleeThreat(c)) { return true; } }
        return false;
    }
    // ReviewV6 #267 (A6-1, plan item 3): the settled combat tick walks the reused
    // entry snapshot instead of materializing Entries with LINQ per call.
    private int SnapshotEntries()
    {
        if (_observeSnapshot.Length < Knowledge.Entries.Count) { _observeSnapshot = new AiKnowledgeEntry[Knowledge.Entries.Count]; }
        return Knowledge.CopyEntries(_observeSnapshot);
    }
    private bool MeleeThreat(CharacterObject enemy)
    {
        if (!Knowledge.Enemy(enemy) || enemy.Rpg.Inventories[0].Equipped is not RpgWeapon item || !AiWeaponRules.Melee(AiWeaponRules.Class(item.AiType))) { return false; }
        var own = World.Physics.Bounds(Owner.Index); var other = World.Physics.Bounds(enemy.Index);
        var range = 4d * (own.Max.X - own.Min.X + other.Max.X - other.Min.X);
        return AiPerception.DistanceSquared(Position, Knowledge.Position(enemy)) < range * range
            && Knowledge.SpotsUs(enemy) && Knowledge.Detected(enemy);
    }
    private bool RangedThreat(CharacterObject enemy) => Threat(enemy, 2);
    private bool Threat(CharacterObject enemy, int mode)
    {
        // GC:100A4910: оба режима сначала опрашивают Detected/SpotsUs, затем тип оружия.
        if (enemy.Rpg.Inventories[0].Equipped is not RpgWeapon item || !Knowledge.Enemy(enemy)
            || !Knowledge.Detected(enemy) || !Knowledge.SpotsUs(enemy)) { return false; }
        if (AiWeaponRules.Melee(AiWeaponRules.Class(item.AiType)))
        {
            return mode != 2 && (Knowledge.Attacking(enemy) || enemy.Rpg.Attribute("wait").Current == 0
                && AiPerception.DistanceSquared(Position, Knowledge.Position(enemy)) < 10000
                && Math.Abs(AiPerception.Angle(Knowledge.Position(enemy), Position, enemy.Motion.Look.Z)) < .15000001);
        }
        if (mode == 1) { return false; }
        if (Knowledge.Attacking(enemy)) { return true; }
        if (enemy.Rpg.Attribute("wait").Current != 0) { return false; }
        var delta = Knowledge.Position(enemy) - Position;
        var distance = Math.Sqrt((double)delta.X * delta.X + (double)delta.Y * delta.Y);
        var x = (float)((float)Math.Cos(enemy.Motion.Look.Z * 2d * Math.PI) * distance + delta.X);
        var y = (float)-Math.Sin(enemy.Motion.Look.Z * 2d * Math.PI) * distance + delta.Y;
        return x * (double)x + y * y < 10000 && Knowledge.Los(enemy);
    }
    private void Avoid()
    {
        var service = AiWorld.Of(World);
        var target = Resolve(_forcedTarget) ?? Resolve(Target);
        var threats = target is not null && Knowledge.Enemy(target) && Knowledge.Detected(target) && Knowledge.SpotsUs(target)
            ? new[] { target } : service.Characters.Where(c => Knowledge.Enemy(c) && Knowledge.Detected(c)).ToArray();
        if (_refuge == Invalid || Vector3.DistanceSquared(Position, _refuge) < 1024)
        {
            var allies = service.Characters.Where(Knowledge.Friend).ToArray();
            var sectors = new int[16];
            foreach (var threat in threats)
            {
                var point = Knowledge.Position(threat); var distance = AiPerception.DistanceSquared(Position, point);
                var weight = AiCombatRules.ThreatWeight(distance) * (Knowledge.SpotsUs(threat) ? 2 : 1)
                    * (Knowledge.Los(threat) ? 3 : 1) * (Knowledge.Attacking(threat) ? 2 : 1);
                var sector = RefugeSector(point);
                sectors[sector] += 2 * weight; sectors[(sector + 15) & 15] += weight; sectors[(sector + 1) & 15] += weight;
            }
            var safest = AiCombatRules.RefugeSector(sectors);
            _refuge = Invalid;
            if (threats.Length == 0 || sectors[safest] < 16)
            {
                foreach (var ally in allies.Where(c => threats.Length == 0 || RefugeSector(Knowledge.Position(c)) == safest)
                    .OrderByDescending(c => Config.Keys.Any(k => k.Key.StartsWith("AI_FRIEND", StringComparison.OrdinalIgnoreCase) && k.Value.Equals(c.Name, StringComparison.OrdinalIgnoreCase)))
                    .ThenBy(c => AiPerception.DistanceSquared(Position, Knowledge.Position(c))))
                {
                    var point = service.Paths is null ? Knowledge.Position(ally) : Snap(Knowledge.Position(ally), 10, 5);
                    if (point != Invalid) { _refuge = point; break; }
                }
            }
            if (threats.Length > 0 && sectors[safest] < 32 && _refuge == Invalid)
            {
                var heading = safest / 16d + 1d / 32;
                foreach (var offset in new[] { 0d, 1d / 32, -1d / 32, 1d / 16, -1d / 16, 1d / 8, -1d / 8, .5 })
                {
                    var angle = (heading + offset) * Math.Tau;
                    var point = Position + new Vector3((float)Math.Cos(angle), (float)-Math.Sin(angle), 0) * 96;
                    if (service.Paths is not null) { point = Snap(point, 4, 1); }
                    if (point != Invalid) { _refuge = point; break; }
                }
            }
        }
        if (Evade(target)) { return; }
        if (_refuge == Invalid) { Devices.Stance(true); Devices.Move(Vector3.Zero); }
        else { MoveTo(_refuge, -1); }
    }
    private int RefugeSector(Vector3 point)
    {
        var angle = AiPerception.Angle(Position, point, 0, false);
        if (angle < 0) { angle++; }
        return (int)(angle * 16) & 15;
    }
    private void Escape()
    {
        // Р15: выбрать элемент до обращения к индексу -1, проверить исчезнувшие ссылки.
        if (_escapePoints.Count == 0)
        { foreach (var point in World.FindAll(_argument ?? Config.Text("AI_POSITION"))) { _escapePoints.Add(World.Reference(point.Index)); } }
        _escapePoints.RemoveAll(p => World.Resolve(p) < 0);
        if (_escapePoints.Count == 0) { Idle(); return; }
        if (_escapeIndex < 0 || _escapeIndex >= _escapePoints.Count) { _escapeIndex = World.Random(_escapePoints.Count); }
        var goal = World.WorldMatrix(_escapePoints[_escapeIndex].Index).Translation;
        if (Vector3.DistanceSquared(Position, goal) < 1024) { Idle(); return; }
        var pointGoal = AiWorld.Of(World).Paths is null ? goal : Snap(goal, 8, 1);
        if (pointGoal == Invalid || !MoveTo(pointGoal, Config.IdleSpeed)) { _escapeIndex = -1; ResetPath(); }
    }
}
