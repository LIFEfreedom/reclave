using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game.Characters;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    // Слоты оригинала: взгляд, ход, прыжок, оружие, предмет, стойка.
    private readonly int[] _orders = new int[6], _orderUntil = new int[6];
    private readonly ObjectReference[] _orderTargets = Enumerable.Repeat(ObjectReference.None, 6).ToArray();
    private Vector3 _scriptMove, _scriptLook, _scriptPoint;
    private string _scriptItem = "";
    private int _scriptWeapon, _scriptAnimation = -1, _scriptAnimationUntil;
    private ObjectReference _scriptFollow = ObjectReference.None, _maneuverTarget = ObjectReference.None, _scriptAttackTarget = ObjectReference.None;
    private int _followMode, _forcedManeuver = -1;
    private bool _scriptCatching, _scriptNoGravity, _previousNoGravity, _forceNoAttack;
    // Сценарная анимация полнотелая (импульс 6), иначе замещающая (импульс 5): GC:1009F0E0, флаг +8.
    private bool _scriptAnimationFullBody;
    private bool _scriptedAction;
    private Matrix4x4? _scriptMatrix;
    private Vector3? _scriptVelocity;
    public bool ScriptBusy => _scriptAnimation >= 0 || _scriptFollow.Index >= 0 || _forcedManeuver >= 0 || _orders.Any(o => o != 0);
    public ObjectReference ScriptFollow => _scriptFollow;
    public ReadOnlySpan<int> ScriptOrders => _orders;
    public void ClearScript()
    {
        if (_scriptAnimation >= 0) { Owner.AiStopScriptAnimation(_scriptAnimationFullBody); }
        _scriptAnimationFullBody = false;
        RestoreGravity(); Array.Clear(_orders); Array.Clear(_orderUntil); Array.Fill(_orderTargets, ObjectReference.None);
        _scriptAnimation = _forcedManeuver = -1; _scriptAnimationUntil = 0;
        _scriptFollow = _maneuverTarget = _scriptAttackTarget = ObjectReference.None; _followMode = 0; _scriptCatching = _forceNoAttack = false;
        _scriptMove = _scriptLook = _scriptPoint = Vector3.Zero; _scriptItem = ""; _scriptWeapon = 0;
        _scriptMatrix = null; _scriptVelocity = _flightVelocity = null;
        // GC:1009F170 → 1008C6A0: последний принятый абсолютный взгляд, до квантования кадра.
        _heading = Devices.AbsoluteYaw != float.MaxValue ? Devices.AbsoluteYaw : Owner.Motion.Look.Z;
        _dragonPosition = null; _dragonDeathMatrix = null;
        foreach (var weapon in _weapons) { weapon.CancelAttack(); }
        // GC:1009F170 очищает приказы, сохраняя запрос пути и уже занятые устройства.
    }
    private void RestoreGravity()
    {
        if (_scriptNoGravity)
        { Owner.Core.Flags = _previousNoGravity ? Owner.Core.Flags | CharacterFlags.NoGravity : Owner.Core.Flags & ~CharacterFlags.NoGravity; }
        _scriptNoGravity = false;
    }
    private void ScriptGravity()
    {
        if (_scriptNoGravity) { return; }
        _previousNoGravity = (Owner.Core.Flags & CharacterFlags.NoGravity) != 0;
        _scriptNoGravity = true; Owner.Core.Flags |= CharacterFlags.NoGravity; Devices.Jump();
    }
    private void PauseScript() { _orders[1] = 1; _scriptMove = Vector3.Zero; }
    private void AggressiveScript(ObjectReference target)
    {
        // Kam-Zara: активатор команды 36 может быть союзным игроком, а не целью атаки.
        if (Resolve(target) is not { } character || !Knowledge.Enemy(character)) { target = ObjectReference.None; }
        _orders[0] = _orders[3] = 23; _orderTargets[0] = _orderTargets[3] = target;
    }
    private void StartScriptFollow(ObjectReference target, int mode)
    {
        if (target.Index < 0) { return; }
        if (_scriptFollow == target && _followMode == mode) { return; }
        RestoreGravity(); ResetPath(); _catchPoint = Invalid;
        _scriptFollow = target; _followMode = mode; _orders[1] = 0;
        var index = World.Resolve(target);
        var delta = index >= 0 ? World.WorldMatrix(index).Translation - Position : Invalid;
        _scriptCatching = index < 0 || (double)delta.X * delta.X + (double)delta.Y * delta.Y >= 256;
        // GC:1009EE90 начинает/останавливает путь при назначении, до следующего Refresh.
        if (index >= 0 && mode is 0 or 2)
        { World.Send(index, new ObjectMessage(ObjectMessages.Impulse, _scriptCatching ? 0 : 1, Sender: Owner.Index)); }
    }
    private bool ScriptAction()
    {
        _scriptMatrix = null; _scriptVelocity = null;
        if (!ScriptBusy) { return false; }
        Devices.Context = "script";
        _scriptedAction = true;
        try { ExecuteScript(); }
        finally { _scriptedAction = false; }
        return true;
    }
    private void ExecuteScript()
    {
        if (_scriptAnimation >= 0 && World.Tick >= _scriptAnimationUntil) { _scriptAnimation = -1; }
        if (_forcedManeuver >= 0)
        {
            if (Resolve(_maneuverTarget) is { } enemy) { ExecuteManeuver(enemy, (AiManeuver)_forcedManeuver, !_forceNoAttack); }
            else { _forcedManeuver = -1; _maneuverTarget = ObjectReference.None; }
        }
        for (var slot = 0; slot < _orders.Length; slot++) { OrderAction(slot); }
        if ((Config.UseFlags & AiUseFlags.AlwaysAggressive) != 0 && Devices.ItemFree(0))
        { ScriptAttack(ObjectReference.None, false); }
        if (_scriptFollow.Index >= 0) { ScriptFollowAction(); }
    }
    private void OrderAction(int slot)
    {
        var order = _orders[slot]; var reference = _orderTargets[slot];
        var index = World.Resolve(reference); var target = index >= 0 ? World[index] : null;
        switch (order)
        {
            case 1:
                if (WraithFlight && _scriptMove == Vector3.Zero) { _flightVelocity = Vector3.Zero; }
                Devices.Move(_scriptMove); break;
            case 2: Devices.Look(_scriptLook.Y, _scriptLook.Z); break;
            case 3: Devices.Stance(true); break;
            case 4: if (Devices.Jump()) { _orders[slot] = 0; } break;
            case 5 when Owner.Rpg.Attribute("wait").Current == 0 && Devices.ItemFree(0):
                var command = _scriptWeapon == 0 ? ControlRecord.Command(ControlCommands.NextWeapon, [])
                    : _scriptWeapon == -1 ? ControlRecord.Command(ControlCommands.PreviousWeapon, [])
                    : ControlRecord.Command(ControlCommands.Weapon, [unchecked((byte)(_scriptWeapon - 1))]);
                if (Devices.Item(0, command, false)) { _orders[slot] = 0; }
                break;
            case 6 when Devices.ItemFree(1):
                if (_scriptItem is "0" or "-1")
                { Devices.Item(1, ControlRecord.Command(_scriptItem == "0" ? ControlCommands.NextItem : ControlCommands.PreviousItem, []), false); }
                else
                {
                    var item = Owner.Rpg.Inventories[1].Items.FirstOrDefault(i => i.AiType.Equals(_scriptItem, StringComparison.OrdinalIgnoreCase));
                    if (item is not null) { Owner.Rpg.Inventories[1].Select(item.ItemType, Owner.Rpg); }
                }
                _orders[slot] = 0; break;
            case 7 or 8:
                var remaining = _orderUntil[slot] - World.Tick;
                Devices.Item(order - 7, null, true, Math.Max(1, remaining));
                _orders[slot] = 0;
                break;
            case 9:
                if (Vector3.DistanceSquared(Position, _scriptPoint) < 64) { _orders[slot] = 0; ResetPath(); Devices.Move(Vector3.Zero); }
                else { MoveTo(_scriptPoint, Owner.State.SpeedForward); }
                break;
            case 10 or 11 or 13:
                if (target is null || target is CharacterObject c && !AiWorld.Valid(c)) { _orders[slot] = 0; }
                else
                {
                    LookAt(order != 10 && target is CharacterObject character ? Knowledge.Eye(character) : World.WorldMatrix(index).Translation);
                    if (order == 13 && target is CharacterObject aimed) { Weapon?.Aim(aimed, false); }
                }
                break;
            case 12:
                if (target is null || target is CharacterObject lost && !AiWorld.Valid(lost) || ScriptAttack(reference, true))
                { if (_orders[0] == 12) { _orders[0] = 0; } if (_orders[3] == 12) { _orders[3] = 0; } }
                break;
            case 23: ScriptAttack(reference, false); break;
        }
    }
    private void ApplyScriptItem(int inventory, int ticks, Vector3? point = null)
    {
        if (!AiWorld.Valid(Owner)) { return; }
        RefreshWeapons();
        if (inventory == 0)
        { if (point is { } aim) { Weapon?.AimAt(aim); } else { Weapon?.CancelAttack(); } }
        _orders[inventory + 3] = 0; Devices.ResetItem(inventory);
        Owner.AiApplyItem(inventory, ticks > 0);
        if (ticks > 0) { Devices.Item(inventory, null, true, ticks); }
    }

    private bool ScriptAttack(ObjectReference reference, bool once)
    {
        var enemy = Resolve(reference);
        if (reference.Index < 0 && !once)
        {
            enemy = Resolve(_scriptAttackTarget);
            // GC:1009ECC0: во время RPG-паузы сохраняется прежняя цель, поиск не выполняется.
            if (Owner.Rpg.Attribute("wait").Current == 0 && (enemy is null || Weapon?.InRange(enemy) != true))
            { enemy = Knowledge.Entries.Select(e => Resolve(e.Target)).FirstOrDefault(c => c is not null && Knowledge.Enemy(c) && Knowledge.Spotted(c) && Weapon?.InRange(c) == true); }
            _scriptAttackTarget = enemy is null ? ObjectReference.None : World.Reference(enemy.Index);
        }
        if (enemy is null)
        { return once && reference.Index < 0 && Owner.Rpg.Attribute("wait").Current == 0 && Devices.Item(0, null, true); }
        LookAt(Knowledge.Eye(enemy));
        return Weapon?.Aim(enemy, Owner.Rpg.Attribute("wait").Current == 0 && (once || Weapon.InRange(enemy))) == true;
    }
    private void ScriptFollowAction()
    {
        var index = World.Resolve(_scriptFollow);
        if (index < 0 || World[index] is CharacterObject c && !AiWorld.Valid(c))
        { _scriptFollow = ObjectReference.None; RestoreGravity(); ResetPath(); Devices.Move(Vector3.Zero); return; }
        var matrix = World.WorldMatrix(index); var position = matrix.Translation;
        var delta = position - Position; delta.Z = 0; var distance = delta.LengthSquared();
        // GC:1009F9A0: разность текущей и предыдущей позиции, без прогноза следующего такта.
        var velocity = AiWorld.Of(World).Motion(World[index]!);
        if (_followMode == 2)
        {
            velocity = World[index]!.Core.Velocity;
            if (World[index] is EnginePathObject path)
            {
                // GC:1009FF00: копирование скорости пути отдельно запрашивает его матрицу через 0,05 с.
                var nextTime = AttachMotion.Time(World.AttachWorld(), path.View, World.Tick + 1);
                velocity = path.MatrixAt(nextTime).Translation - path.CurrentMatrix.Translation;
            }
        }
        if (_followMode == 8)
        {
            ScriptGravity(); World.Send(index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: Owner.Index));
            _scriptMatrix = matrix; Devices.Move(Vector3.Zero); return;
        }
        void LookAlongPath()
        {
            var eye = WraithCore ? Position : Knowledge.Eye(Owner);
            LookAt(eye + new Vector3(matrix.M11, matrix.M12, matrix.M13));
        }
        if (_followMode == 5) { LookAlongPath(); MoveTowards(Position + velocity, Math.Min(Config.IdleSpeed, velocity.Length())); return; }
        if (_followMode == 1) { LookAlongPath(); MoveTowards(position, Math.Min(Config.IdleSpeed, Math.Max(velocity.Length(), MathF.Sqrt(distance)))); return; }
        if (_scriptCatching)
        {
            if (distance < 256) { _scriptCatching = false; }
            else if (Vector3.DistanceSquared(_catchPoint, Position) < 256) { _catchPoint = Snap(position, 10, 2); }
        }
        else if (distance > 1024) { _scriptCatching = true; _catchPoint = Snap(position, 10, 2); }
        World.Send(index, new ObjectMessage(ObjectMessages.Impulse, _scriptCatching ? 0 : 1, Sender: Owner.Index));
        if (_scriptCatching)
        {
            if (_catchPoint == Invalid) { _catchPoint = Snap(position, 20, 3); }
            if (_catchPoint == Invalid) { Idle(); }
            else { MoveTo(_catchPoint, Config.IdleSpeed); }
        }
        else
        {
            LookAlongPath();
            if (_followMode == 2) { ScriptGravity(); _scriptVelocity = velocity; Devices.Move(Vector3.Zero); }
            else { MoveTowards(position, Math.Min(Config.IdleSpeed, velocity.Length())); }
        }
    }
    public bool ScriptVelocityControlsAcceleration => _scriptVelocity is not null || _flightVelocity is not null;
    public void PrepareScriptMotion()
    {
        if (_scriptVelocity is { } velocity) { World.Physics.SetVelocity(Owner.Index, velocity); }
        else if (_flightVelocity is { } flight)
        {
            var service = AiWorld.Of(World);
            World.Physics.SetVelocity(Owner.Index, service.Enabled && service.MoveEnabled ? flight : Vector3.Zero);
        }
    }
    /// <summary>Привязка позы после общего шага; скорость режима 2 проходит через обычный шаг и столкновения.</summary>
    public void ApplyScriptMotion()
    {
        if (_scriptMatrix is { } attached) { World.Physics.PlaceInWorld(Owner.Index, attached); World.Physics.SetVelocity(Owner.Index, Vector3.Zero); }
        else { ApplyDragonMotion(); }
    }
    private void WriteScriptDiagnostics(BinaryWriter writer)
    {
        foreach (var array in new[] { _orders, _orderUntil }) { foreach (var i in array) { writer.Write(i); } }
        foreach (var r in _orderTargets.Concat([_scriptFollow, _maneuverTarget, _scriptAttackTarget, _scriptSender, _scriptActivator]))
        { writer.Write(r.Index); writer.Write(r.Generation); }
        WritePoint(writer, _scriptMove); WritePoint(writer, _scriptLook); WritePoint(writer, _scriptPoint);
        writer.Write(_scriptItem); writer.Write(_scriptWeapon); writer.Write(_scriptAnimation); writer.Write(_scriptAnimationUntil); writer.Write(_scriptAnimationFullBody);
        writer.Write(_followMode); writer.Write(_forcedManeuver); writer.Write(_scriptCatching); writer.Write(_scriptNoGravity);
        writer.Write(_previousNoGravity); writer.Write(_forceNoAttack);
        writer.Write(_scriptVelocity is not null); if (_scriptVelocity is { } velocity) { WritePoint(writer, velocity); }
        writer.Write(_scriptMatrix is not null);
        if (_scriptMatrix is { } matrix)
        { foreach (var p in new[] { new Vector3(matrix.M11, matrix.M12, matrix.M13), new(matrix.M21, matrix.M22, matrix.M23), new(matrix.M31, matrix.M32, matrix.M33), matrix.Translation }) { WritePoint(writer, p); } }
    }
}
