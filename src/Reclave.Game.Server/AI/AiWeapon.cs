using System.Numerics;
using System.Collections.Immutable;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game.Characters;
using Reclave.Game.Server.Rpg;

namespace Reclave.Game.Server.AI;

/// <summary>Состояние одного предмета. Действия проходят через RPG и устройства общего кадра.</summary>
public sealed class AiWeapon(AiCore core, RpgWeapon item)
{
    public RpgWeapon Item { get; } = item;
    public int Class { get; } = AiWeaponRules.Class(item.AiType);
    public bool Melee => AiWeaponRules.Melee(Class);
    public bool Ranged => AiWeaponRules.Ranged(Class);
    public float Accuracy { get; private set; }
    public float AimBonus { get; private set; }
    public int AttackCounter { get; private set; } = -1;
    public ObjectReference Target { get; private set; } = ObjectReference.None;
    private bool _armed, _pressed, _scriptAim;
    private Func<double>? _rngRating, _rngAim;
    private int _holdStarted = -1, _holdDuration;
    private Matrix4x4? _aim;
    private int _aimTick = -1;
    private float _bowPitch, _bowVelocity;
    private CharacterObject Owner => core.Owner;
    private ServerWorld World => Owner.World;
    private AiConfiguration Config => Owner.Ai;
    private static readonly ImmutableArray<float> BowElevation = Enumerable.Range(1, 10).Select(i => (float)(i * 200d / 18750 * .125)).ToImmutableArray();
    public bool Usable
    {
        get
        {
            if (Class == 0 || (Item.Flags & (RpgItemFlags.Removed | RpgItemFlags.Unselectable)) != 0) { return false; }
            if (Class is >= 20 and <= 33) { return Owner.Rpg.Attribute("mana").Current >= Item.AttackManaCost; }
            if ((Item.Flags & RpgItemFlags.NeedAmmo) == 0 || (Item.Flags & RpgItemFlags.NoConsume) != 0) { return true; }
            return Owner.AiAmmo(Item) is { } ammo ? ammo.NumItems > 0 || ammo.Loaded > 0 : Item.NumItems > 0;
        }
    }
    public (float Minimum, float Maximum) Range(CharacterObject? target)
    {
        if (Class is 18 or 19) { return AiDragonRules.Range(Class); }
        var width = target is null ? 0 : World.Physics.Bounds(target.Index).Max.X - World.Physics.Bounds(target.Index).Min.X;
        if (Melee) { return AiWeaponRules.MeleeRange(Class, width); }
        var maximum = Config.Number("AI_MAXSHOOTINGRANGE", float.MaxValue);
        var minimum = Class is 35 or 36 or 38 ? 100 : 0;
        if (Class == 34) { maximum = Math.Min(maximum, 600); }
        if (Class is 14 or 15)
        {
            var height = target is null ? 0 : core.Knowledge.Eye(target).Z - core.Knowledge.Eye(Owner).Z;
            maximum = Math.Min(maximum, Math.Max(0, 18750 - (height > 0 ? height * 2 : height)));
        }
        return (minimum, maximum);
    }
    public bool InRange(CharacterObject target)
    {
        if (Class is 18 or 19)
        {
            var matrix = World.WorldMatrix(Owner.Index);
            return Usable && AiDragonRules.InRange(Class, new(matrix.M11, matrix.M12, matrix.M13),
                core.Knowledge.Position(target) - core.Knowledge.Position(Owner));
        }
        // GC:10092CB0: дальняя досягаемость включает пригодность и LOS, иначе нужна погоня.
        if (Ranged && (!Usable || !core.Knowledge.Los(target))) { return false; }
        var (minimum, maximum) = Range(target);
        var distance = AiPerception.DistanceSquared(core.Knowledge.Position(Owner), core.Knowledge.Position(target));
        return (Melee || distance >= minimum * (double)minimum) && distance <= maximum * (double)maximum;
    }
    private double Motion(CharacterObject target, int mode)
    {
        var service = AiWorld.Of(World); var own = core.Knowledge.Position(Owner); var position = core.Knowledge.Position(target);
        var cache = -1f;
        return AiPerception.MovementFactor(own, own - service.Motion(Owner), position, position - service.Motion(target),
            Math.Max(1, Owner.State.SpeedForward), mode, target.Rpg.Attribute("wait").Current != 0, target.AiStealth, ref cache);
    }
    public int Rating(CharacterObject? target, bool selecting = false)
    {
        if (!Usable) { return 0; }
        if (target is null) { return AiWeaponRules.InitialScore(Class); }
        if (Class is 18 or 19)
        {
            var matrix = World.WorldMatrix(Owner.Index);
            return AiDragonRules.Rating(Class, new(matrix.M11, matrix.M12, matrix.M13),
                core.Knowledge.Position(target) - core.Knowledge.Position(Owner), Owner.Rpg.Attribute("wait").Current);
        }
        if (Class == 6)
        {
            var matrix = World.WorldMatrix(Owner.Index); var range = Range(target);
            return Owner.Rpg.Attribute("wait").Current != 0 ? 0 : AiDurzuRules.QuakeRating(
                core.Knowledge.Position(target) - core.Knowledge.Position(Owner), new(matrix.M11, matrix.M12, matrix.M13), range.Minimum, range.Maximum);
        }
        var waiting = !selecting && Owner.Rpg.Attribute("wait").Current != 0;
        var distance = AiWeaponRules.Length(Melee ? World.Physics.Bounds(target.Index).Center - World.Physics.Bounds(Owner.Index).Center
            : core.Knowledge.Position(target) - core.Knowledge.Position(Owner));
        if (Melee)
        {
            var range = Range(target);
            // Оценка кандидатов не расходует RNG: порог вероятности проверяет только текущий обработчик при атаке.
            return selecting ? distance < range.Maximum ? (int)((1 - (distance - range.Minimum) / (range.Maximum - range.Minimum)) * 100) : 0
                : AiWeaponRules.MeleeRating(distance, range.Minimum, range.Maximum, Config.Skill, waiting, (_rngRating ??= () => World.RandomFraction("AiWeapon.Rating.1", Owner.Index)));
        }
        if (waiting || !InRange(target) || !core.Knowledge.Los(target)) { return 0; }
        if (Target != World.Reference(target.Index)) { return Config.Skill; }
        var skill = Math.Min(99, Config.Skill + (int)Accuracy);
        var factor = (float)(Motion(target, 0) / ((100 - skill) * (double)Math.Max(distance, .001f)) * 407436.6543152521);
        var value = Motion(target, 1) * factor;
        if (distance < 100) { value *= .5; }
        return value > 150 ? 100 : (int)((1 - Math.Pow(value * .0066666668 - 1, 2)) * 100);
    }
    public void Tick()
    {
        // GC:100C7420: контакт исполняет RPG OnRefresh экипированного предмета.
        if (Class == 7) { return; }
        if (Class is 18 or 19)
        {
            // Оба предмета оригинальных данных — Summon: запрос 0x7009 возвращает 0, удержания нет.
            return;
        }
        var target = World.Resolve(Target) >= 0 ? World[Target.Index] as CharacterObject : null;
        var waiting = Owner.Rpg.Attribute("wait").Current != 0;
        var state = AiWeaponRules.AccuracyTick(Accuracy, AimBonus, AttackCounter, _armed,
            target is not null && AiWorld.Valid(target), target is null ? 0 : AiWeaponRules.AccuracyDelta(core.Tick, Accuracy,
                Config.Skill, Motion(target, 1), Motion(target, 2), waiting),
            target is not null && AiWorld.Of(World).Motion(target).LengthSquared() <= .01f, Config.AimBonus, waiting);
        Accuracy = state.Accuracy; AimBonus = state.Bonus; AttackCounter = state.Counter; _armed = false;
        if (!_scriptAim && (target is null || !AiWorld.Valid(target))) { Target = ObjectReference.None; _aim = null; _holdStarted = -1; }
        if (_holdStarted >= 0 && target is not null)
        {
            var duration = World.Tick - _holdStarted;
            var required = _holdDuration > 0 ? _holdDuration : Math.Clamp(Item.ChargeStart + (int)(Math.Max(0, _bowVelocity) / 150 * (Item.ChargeHold - Item.ChargeStart)),
                Math.Max(Item.QuickShotReleaseTime + 1, Item.ChargeStart), Math.Max(Item.ChargeStart, Item.ChargeHold));
            var hold = duration < required && Usable && InRange(target);
            core.Devices.Item(0, null, hold); _pressed = hold;
            if (!hold) { _holdStarted = -1; AttackCounter = 0; }
        }
    }
    public void CancelAttack()
    { _holdStarted = -1; _holdDuration = 0; _pressed = _armed = _scriptAim = false; _aim = null; _aimTick = -1; }
    public void Reset()
    {
        Accuracy = AimBonus = 0; AttackCounter = -1; Target = ObjectReference.None;
        _armed = _pressed = _scriptAim = false; _holdStarted = -1; _holdDuration = 0; _aim = null; _aimTick = -1; _bowPitch = _bowVelocity = 0;
    }
    internal void DragonAttack()
    {
        core.Devices.Item(0, null, true);
    }
    internal void AimAt(Vector3 point)
    {
        CancelAttack(); Target = ObjectReference.None; _scriptAim = true;
        var matrix = EngineAngles.Matrix(Owner.Motion.Look);
        var delta = point - core.Knowledge.Position(Owner);
        if (delta.LengthSquared() > 0)
        { var direction = Vector3.Normalize(delta); matrix.M11 = direction.X; matrix.M12 = direction.Y; matrix.M13 = direction.Z; }
        matrix.Translation = core.Knowledge.Eye(Owner); _aim = matrix;
    }

    public bool Aim(CharacterObject target, bool attack)
    {
        if (_scriptAim) { _scriptAim = false; _aim = null; _aimTick = -1; }
        var reference = World.Reference(target.Index);
        if (Target != reference) { Accuracy = AimBonus = 0; Target = reference; _aimTick = -1; }
        _armed = true;
        var eye = core.Knowledge.Eye(Owner); var point = core.Knowledge.Eye(target);
        if (!attack || !Usable || _holdStarted >= 0 || !core.Devices.ItemFree(0)) { return false; }
        if (Ranged && Class == 15)
        {
            _aim = RangedAim(target);
            if (Class == 15 && Owner.AiAmmo(Item)?.ClassName.Equals("sniperammo", StringComparison.OrdinalIgnoreCase) != true)
            {
                var ammoKind = Owner.AiAmmo(Item)?.AiType.ToUpperInvariant() switch
                { "AMMO_BURST_EXPLOSIVE" => 8, "AMMO_BURST_FIRE" => 7, "AMMO_BURST" => 6, _ => 0 };
                // ReviewV4 #242 (#180): a span - BowAim took an IReadOnlyList, which boxed the
                // ImmutableArray on every bow shot (24 B).
                var aim = AiWeaponRules.BowAim(eye, point, BowElevation.AsSpan(), ammoKind == 8 ? 1.8f : 1.2f, 150, 0x7fff, ammoKind);
                _bowPitch = aim.Pitch; _bowVelocity = aim.Velocity;
                if (!aim.Valid) { return false; }
                _holdStarted = World.Tick; _holdDuration = 0;
                var direction = _aim.Value;
                var angles = EngineAngles.FromMatrix(direction); angles.Y = _bowPitch;
                direction = EngineAngles.Matrix(angles); direction.Translation = eye; _aim = direction;
            }
        }
        if (Item.ClassName.Equals("staffsummon", StringComparison.OrdinalIgnoreCase)
            && (Config.UseFlags & AiUseFlags.Summon) != 0 && Owner.Rpg.Attribute("mana").Current >= 100)
        { _holdStarted = World.Tick; _holdDuration = Math.Max(2, Item.SummonThreshold + 2); }
        if (Class == 34 && Item.ClassName.Equals("thresholdsummon", StringComparison.OrdinalIgnoreCase))
        {
            _holdStarted = World.Tick;
            var distance = AiWeaponRules.Length(point - eye);
            _holdDuration = distance > 300 ? Math.Max(1, Item.LongThrowThreshold) : 1;
        }
        if (!core.Devices.Item(0, null, true)) { return false; }
        _pressed = true;
        var fire = AiWeaponRules.AccuracyFire(Accuracy, AttackCounter, true, true);
        Accuracy = fire.Accuracy; AttackCounter = fire.Counter;
        return true;
    }
    private Matrix4x4 RangedAim(CharacterObject target)
    {
        var orientation = EngineAngles.Matrix(Owner.Motion.Look); var box = World.Physics.Bounds(target.Index);
        return AiWeaponRules.AimSpread(core.Knowledge.Eye(Owner), core.Knowledge.Eye(target), new(orientation.M21, orientation.M22, orientation.M23),
            new(orientation.M31, orientation.M32, orientation.M33), core.Knowledge.Position(Owner), core.Knowledge.Position(target),
            box.Min, box.Max, Config.Skill, Accuracy, Config.HitRatio, Motion(target, 0),
            _rngAim ??= () => World.RandomFraction("AiWeapon.Aim.1", Owner.Index));
    }
    public Matrix4x4? AimMatrix
    {
        get
        {
            if (!_scriptAim && Class == 11) { return Owner.AiVatarStompMatrix(); }
            if (!_scriptAim && Class is 18 or 19) { return Owner.AiDragonWeaponMatrix(); }
            if (!_scriptAim && Ranged && Class != 15 && World.Resolve(Target) >= 0 && World[Target.Index] is CharacterObject target)
            {
                // GC:1014F7C0: общая RPG получает одну матрицу прицела в такте персонажа.
                if (_aimTick != World.Tick) { _aim = RangedAim(target); _aimTick = World.Tick; }
                return _aim;
            }
            return _scriptAim || Target != ObjectReference.None && World.Resolve(Target) >= 0 ? _aim : null;
        }
    }
    internal void WriteDiagnostics(BinaryWriter writer)
    {
        writer.Write(Item.Name); writer.Write(Item.ItemType); writer.Write(Class); writer.Write(Accuracy); writer.Write(AimBonus);
        writer.Write(AttackCounter); writer.Write(Target.Index); writer.Write(Target.Generation); writer.Write(_armed); writer.Write(_pressed); writer.Write(_scriptAim);
        writer.Write(_holdStarted); writer.Write(_holdDuration); writer.Write(_bowPitch); writer.Write(_bowVelocity); writer.Write(_aimTick); writer.Write(_aim is not null);
        if (_aim is { } matrix)
        { foreach (var point in new[] { new Vector3(matrix.M11, matrix.M12, matrix.M13), new(matrix.M21, matrix.M22, matrix.M23), new(matrix.M31, matrix.M32, matrix.M33), matrix.Translation }) { AiCore.WritePoint(writer, point); } }
    }
}
