using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Formats.Surfaces;
using Reclave.Game.Characters;
using Reclave.Game.Server.Rpg;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    public enum DurzuDeathPhase { Fighting, Dying, Down, Finished = 4 }
    public DurzuDeathPhase DurzuDeath { get; private set; }
    public bool DurzuSpawnFrozen { get; private set; }
    public bool DurzuSpawnFlying { get; private set; }
    public Vector3 DurzuSpawnVelocity { get; private set; }
    public ObjectReference DurzuSpawnBoss { get; private set; } = ObjectReference.None;
    private bool DurzuCore => Config.CoreType == "DURZU";
    private bool DurzuSpawnCore => Config.CoreType == "DURZUSPAWN";
    private readonly List<ObjectReference> _durzuSpawns = [];
    private ObjectReference _durzuArea = ObjectReference.None;
    private int _durzuDeathWait, _durzuPause, _durzuTurnWait;
    private float _durzuScale = 1, _durzuTurn, _durzuBodyTurn;
    private bool _durzuAimed;
    private bool _durzuLiquid;
    private int _durzuJumpAnimation, _durzuJumpWait;
    private Vector3 _durzuHome;
    public int DurzuSpawnCount => _durzuSpawns.Count(r => World.Resolve(r) is var i and >= 0 && World.Send(i, new ObjectMessage(0x6401)) != 0);
    private void ResetDurzuBehaviour()
    {
        _durzuSpawns.Clear(); _durzuPause = _durzuTurnWait = 0; _durzuAimed = false;
        _durzuTurn = _durzuBodyTurn = 0;
        _durzuLiquid = false; _durzuJumpAnimation = _durzuJumpWait = 0; _durzuHome = Position;
        _durzuArea = DurzuCore && Behaviour == AiBehaviourKind.Durzu ? ObjectTarget(_argument ?? Config.Text("AI_AREA"), allowSpecialNames: false) : ObjectReference.None;
    }
    private void ResetDurzuSpawn()
    {
        DurzuDeath = DurzuDeathPhase.Fighting; _durzuDeathWait = 0; _durzuScale = 1;
        DurzuSpawnFrozen = DurzuSpawnFlying = false; DurzuSpawnVelocity = Vector3.Zero; DurzuSpawnBoss = ObjectReference.None;
    }
    private ObjectReference FindDurzu()
        => World.Objects.OfType<CharacterObject>().Where(c => c.Ai.CoreType == "DURZU" && AiWorld.Valid(c))
            .Select(c => World.Reference(c.Index)).FirstOrDefault(ObjectReference.None);
    private bool ColdWeapon(int attacker, DamageType type)
        => (type & DamageType.Cold) != 0 && World[attacker] is CharacterObject c && AiWorld.Valid(c)
            && c.Rpg.Inventories[0].Equipped is RpgWeapon w && (w.DamageType & DamageType.Cold) != 0;
    // GC:10080E00/100837B0: событие урона до проверки PHYS_IMMUNE, даже при нулевом количестве.
    internal void DurzuDamage(int attacker, DamageType type)
    {
        if (!ColdWeapon(attacker, type)) { return; }
        if (DurzuCore && DurzuDeath == DurzuDeathPhase.Down)
        {
            DurzuDeath = DurzuDeathPhase.Dying;
            Owner.AiStopAnimation();
            _durzuDeathWait = World.Send(Owner.Index, new ObjectMessage(GameMessages.CharacterAnimation, 220));
            World.Send(Owner.Index, new ObjectMessage(GameMessages.CharacterSound, 103));
            return;
        }
        if (!DurzuSpawnCore) { return; }
        World.Send(Owner.Index, new ObjectMessage(GameMessages.Immortal, 1));
        if (DurzuSpawnFrozen)
        {
            DurzuSpawnFlying = true;
            World.Send(Owner.Index, new ObjectMessage(GameMessages.Ghost, 1));
            var matrix = World.WorldMatrix(attacker);
            var direction = new Vector3(matrix.M11, matrix.M12, 0);
            DurzuSpawnVelocity = AiDurzuRules.Launch(direction, Config.Number("AI_FLIGHTSPEED", 10));
            DurzuSpawnBoss = FindDurzu();
            World.Physics.SetVelocity(Owner.Index, DurzuSpawnVelocity);
        }
        else
        {
            DurzuSpawnFrozen = true; _lifeTimer = -1;
            // GC:100837B0: the model slots shift down (+322 ← +324 ← +326, the last emptied) - the
            // gnome's MODEL1 StoneGnomeF, the cooled stone, becomes the body it shows with
            // RENDER_FIRST_ONLY. Its 0x1025 only marks cd+2288, which no animation record reads.
            Owner.Core.Model0 = Owner.Core.Model1; Owner.Core.Model1 = Owner.Core.Model2; Owner.Core.Model2 = 0;
            Release(); Owner.AiStopAnimation();
            var delta = Position - World.WorldMatrix(attacker).Translation;
            World.Physics.SetVelocity(Owner.Index, AiDurzuRules.Launch(delta, 10));
            var effect = Config.Text("AI_FREEZEEFFECT");
            if (effect.Length > 0) { World.Create(effect, World.WorldMatrix(Owner.Index), Owner.Index); }
        }
    }
    private bool DurzuRefresh()
    {
        if (DurzuSpawnCore && DurzuSpawnFrozen)
        {
            Devices.Move(Vector3.Zero);
            if (!DurzuSpawnFlying) { return true; }
            var boss = Resolve(DurzuSpawnBoss);
            if (boss is null) { DurzuSpawnBoss = FindDurzu(); boss = Resolve(DurzuSpawnBoss); }
            var direction = Position - PreviousPosition;
            var probe = Position + AiDurzuRules.Launch(direction, 32);
            if (boss is not null && AiPerception.DistanceSquared(Position, Knowledge.Position(boss)) < 40000
                || (World.Physics.GetMedium(probe, out _).MediumFlags & MediumFlags.Air) == 0)
            { DurzuSpawnExplode(boss); return true; }
            if (boss is not null) { DurzuSpawnVelocity = AiDurzuRules.Steer(DurzuSpawnVelocity, Knowledge.Position(boss) - Position); }
            _flightVelocity = DurzuSpawnVelocity;
            return true;
        }
        if (!DurzuCore) { return false; }
        if (DurzuDeath == DurzuDeathPhase.Dying)
        {
            Devices.Move(Vector3.Zero);
            if (--_durzuDeathWait <= 0)
            {
                DurzuDeath = DurzuDeathPhase.Finished;
                if (!_diedEvent) { _diedEvent = true; Event("ON_DIE"); }
            }
            return true;
        }
        if (DurzuDeath != DurzuDeathPhase.Fighting) { Devices.Move(Vector3.Zero); return true; }
        if (Owner.Rpg.Attribute("health").Current <= Config.Immortal + 10)
        {
            DurzuDeath = DurzuDeathPhase.Down; Release(); Devices.Move(Vector3.Zero);
            World.Send(Owner.Index, new ObjectMessage(GameMessages.Immortal, 1));
            World.Send(Owner.Index, new ObjectMessage(GameMessages.CharacterSound, 102));
            Owner.AiStopAnimation(); _durzuScale = 0;
            SetBodySurfaceTime(AiDurzuRules.DefeatedSurfaceTime);
            return true;
        }
        (_durzuScale, var surfaceTime) = AiDurzuRules.Cooling(_durzuScale, Owner.Rpg.Attribute("health").Current, Owner.Rpg.Attribute("maxhealth").Current);
        SetBodySurfaceTime(surfaceTime);
        return false;
    }
    // GC:100809A0: пишет cd+1820, только если float изменился; клиенты ведут по нему поверхности MODEL0.
    private void SetBodySurfaceTime(float time)
    {
        if (CharacterStep.SurfaceTimeOf(Owner.Core) != time) { CharacterStep.SetSurfaceTime(ref Owner.Core, time); }
    }
    private void DurzuSpawnExplode(CharacterObject? boss)
    {
        var world = World.WorldNumber; var life = Lifetime;
        var position = Position; var effect = Config.Text("AI_EXPLOSION");
        if (effect.Length > 0) { World.Create(effect, World.WorldMatrix(Owner.Index), Owner.Index); }
        if (!Continuation(world, life)) { return; }
        if (boss is not null)
        {
            var delta = Knowledge.Position(boss) - position;
            var amount = AiDurzuRules.ExplosionDamage(delta);
            if (amount > 0)
            { World.Send(boss.Index, new ObjectMessage(GameMessages.Damage, Data: new DamageInfo((ushort)amount, DamageType.Special) { Point = position })); }
        }
        if (Continuation(world, life)) { World.Destroy(Owner.Index); }
    }
    private void DurzuNewCharacter(CharacterObject character)
    {
        if (DurzuCore && DurzuDeath == DurzuDeathPhase.Fighting && Behaviour == AiBehaviourKind.Durzu
            && character.TemplateName.Equals("AI_StoneGnome_DurzuSpawn", StringComparison.OrdinalIgnoreCase))
        {
            var reference = World.Reference(character.Index);
            if (!_durzuSpawns.Contains(reference)) { _durzuSpawns.Add(reference); }
        }
    }
    private void DurzuAction()
    {
        _durzuSpawns.RemoveAll(r => World.Resolve(r) is not (>= 0) || World.Send(r.Index, new ObjectMessage(0x6401)) == 0);
        var target = Resolve(_forcedTarget) ?? Resolve(Target);
        if (_durzuLiquid || Tick % 10 == 0 && DurzuInLiquid())
        { DurzuLiquidAction(target); return; }
        if (target is null) { Idle(); return; }
        var direction = Knowledge.Position(target) - Position;
        var distance = AiPerception.DistanceSquared(Position, Knowledge.Position(target));
        var kind = AiDurzuRules.WeaponClass(DurzuSpawnCount, (int)Config.Number("AI_MAXSPAWN", 2), distance);
        if (_durzuPause > 0)
        { _durzuPause--; Devices.Move(Vector3.Zero); Devices.Look(0, 0); Weapon?.Aim(target, false); DurzuSelect(kind); return; }
        if (_durzuTurnWait > 0)
        {
            _durzuTurnWait--; Devices.Move(Vector3.Zero); Devices.Look(0, _durzuTurn);
            Owner.Animator.BodyYaw += _durzuBodyTurn;
            if (_durzuTurnWait == 0) { _durzuPause = (int)(5 / Math.Max(.01f, _durzuScale * _durzuScale)); }
            return;
        }
        var yaw = AngleTo(Position, Knowledge.Position(target), Owner.Animator.BodyYaw);
        if (Math.Abs(yaw) <= .125f) { LookAt(Knowledge.Eye(target)); }
        var weapon = Weapon;
        weapon?.Aim(target, false);
        var ready = weapon is not null && ((weapon.Class == 38 && kind == 38 && (_durzuAimed || weapon.Rating(target) > 50))
            || (weapon.Class == 6 && kind == 6 && (_durzuAimed || weapon.Rating(target) > 90)));
        if (_durzuAimed && (ready || Math.Abs(yaw) <= .125f))
        {
            weapon?.Aim(target, !_forceNoAttack); Devices.Move(Vector3.Zero); _durzuAimed = false;
            _durzuPause = (int)((World.RandomFraction("AiCore.DurzuAction.1", Owner.Index) * 20 + 50) / Math.Max(.01f, _durzuScale * _durzuScale)); return;
        }
        if (ready) { _durzuAimed = true; _durzuPause = (int)(5 / Math.Max(.01f, _durzuScale * _durzuScale)); Devices.Move(Vector3.Zero); return; }
        if (Math.Abs(yaw) > .125f)
        {
            Devices.Move(Vector3.Zero); Devices.Look(0, 0);
            var duration = World.Send(Owner.Index, new ObjectMessage(GameMessages.CharacterAnimation, yaw >= 0 ? 238 : 237));
            _durzuTurnWait = Math.Max(0, (int)(duration / Math.Max(.01f, _durzuScale)));
            _durzuBodyTurn = _durzuTurnWait == 0 ? 0 : Math.Clamp(yaw, -.25f, .25f) / _durzuTurnWait;
            _durzuTurn = _durzuTurnWait == 0 ? 0 : Math.Clamp(AngleTo(Position, Knowledge.Position(target), Owner.Motion.Look.Z), -.25f, .25f) / _durzuTurnWait;
            return;
        }
        if (weapon?.Class == 35 && weapon.Rating(target) > 0 && !_forceNoAttack)
        { weapon.Aim(target, true); _durzuPause = (int)(5 / Math.Max(.01f, Owner.State.AnimationTimeScale)); Devices.Move(Vector3.Zero); return; }
        DurzuSelect(kind);
        var ahead = Position + AiDurzuRules.Launch(direction, 128) + new Vector3(0, 0, 20);
        if (World.Resolve(_durzuArea) is var area and >= 0 && World[area] is AreaInfoObject box && !box.Contains(ahead))
        { Devices.Move(Vector3.Zero); }
        else { MoveTowards(Knowledge.Position(target), -1); }
    }
    private bool DurzuInLiquid()
        => ((World.Physics.GetMedium(Position, out _).MediumFlags
            | World.Physics.GetMedium(Position + new Vector3(0, 0, 32), out _).MediumFlags) & (MediumFlags)0x20) != 0;
    private void DurzuLiquidAction(CharacterObject? target)
    {
        if (!_durzuLiquid)
        { _durzuLiquid = true; _durzuJumpAnimation = _durzuJumpWait = 0; }
        else
        {
            var step = AiDurzuRules.LiquidStep(_durzuJumpAnimation, _durzuJumpWait, Position, PreviousPosition, Tick);
            _durzuJumpAnimation = step.Animation; _durzuJumpWait = step.Wait;
            if (step.Start)
            {
                _durzuJumpWait = World.Send(Owner.Index, new ObjectMessage(GameMessages.CharacterAnimation, step.Animation));
                if (step.Animation == 126) { World.Physics.SetVelocity(Owner.Index, new(0, 0, 50)); }
            }
            if (step.Stop) { Devices.Move(Vector3.Zero); }
            if (step.CheckMedium && !DurzuInLiquid()) { _durzuLiquid = false; }
        }
        if (Devices.MoveFree)
        {
            var point = target is null ? _durzuHome : Knowledge.Position(target);
            if (AiPerception.DistanceSquared(Position, point) < 1) { Devices.Move(Vector3.Zero); }
            else { MoveTowards(point, -1); }
        }
    }
    private void DurzuSelect(int kind)
    {
        var inventory = Owner.Rpg.Inventories[0];
        if (!ReferenceEquals(inventory.Selected, inventory.Equipped) || Weapon?.Class == kind) { return; }
        var weapon = _weapons.FirstOrDefault(w => w.Class == kind && w.Usable);
        if (weapon is not null && weapon.Item.ItemType is >= 0 and <= 255)
        { Devices.Item(0, ControlRecord.Command(ControlCommands.Weapon, [(byte)weapon.Item.ItemType]), false); }
    }
}
