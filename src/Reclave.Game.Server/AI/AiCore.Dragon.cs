using System.Globalization;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Game.Characters;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    private readonly List<ObjectReference> _dragonPaths = [];
    public ObjectReference DragonPath { get; private set; } = ObjectReference.None;
    public ObjectReference DragonTarget { get; private set; } = ObjectReference.None;
    public bool DragonFlying { get; private set; }
    public bool DragonDying { get; private set; }
    public bool DragonFireBlocked { get; private set; }
    public int DragonWait { get; private set; }
    private ObjectReference _dragonDeathPath = ObjectReference.None;
    private int _dragonTurnPause, _dragonSwitchDelay, _dragonLookTicks;
    private bool _dragonAimed;
    private float _dragonPitch = float.MaxValue, _dragonYaw = float.MaxValue;
    private Vector3? _dragonPosition;
    private Matrix4x4? _dragonDeathMatrix;
    private void ResetDragonBehaviour()
    {
        _dragonPaths.Clear(); DragonPath = DragonTarget = _dragonDeathPath = ObjectReference.None;
        DragonFlying = DragonDying = DragonFireBlocked = _dragonAimed = false;
        DragonWait = _dragonTurnPause = _dragonSwitchDelay = _dragonLookTicks = 0;
        _dragonPitch = _dragonYaw = float.MaxValue; _dragonPosition = null; _dragonDeathMatrix = null;
        if (!FlyerCore || Behaviour != AiBehaviourKind.Dragon) { return; }
        _dragonDeathPath = ObjectTarget(_argument ?? Config.Text("AI_BHVR_PARAM"), static o => o is EnginePathObject, allowSpecialNames: false);
        Owner.Core.Flags |= CharacterFlags.NoGravity;
    }
    private EnginePathObject? DragonResolve(ObjectReference reference)
        => World.Resolve(reference) is var index and >= 0 ? World[index] as EnginePathObject : null;
    private bool DragonCommand(string? command)
    {
        if (!FlyerCore || Behaviour != AiBehaviourKind.Dragon || command is null) { return false; }
        var parts = command.Split(';');
        switch (parts[0].Trim().ToUpperInvariant())
        {
            case "PATHS":
                _dragonPaths.Clear();
                foreach (var name in parts.Skip(1))
                {
                    var path = ObjectTarget(name, static o => o is EnginePathObject, allowSpecialNames: false);
                    if (path.Index < 0) { break; }
                    _dragonPaths.Add(path);
                }
                return true;
            case "RUNDONE": case "DIERUNDONE": DragonFlying = false; return true;
            case "FIREATWILL": DragonFireBlocked = false; return true;
            case "RANDOMWAIT":
                var seconds = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
                DragonWait = (int)Math.Clamp(seconds * 20d * World.RandomFraction("AiCore.DragonCommand.1", Owner.Index), int.MinValue, int.MaxValue); return true;
            case "ANIM_HOOVER":
                Owner.State.Options |= CharacterOptions.Hover;
                World.Send(Owner.Index, new ObjectMessage(GameMessages.CharacterAnimation, 2)); return true;
            case "ANIM_FLY":
                Owner.State.Options &= ~CharacterOptions.Hover;
                World.Send(Owner.Index, new ObjectMessage(GameMessages.CharacterAnimation, 0)); return true;
            default: return false;
        }
    }
    // GC:10070560: выбор пути и захват цели каждый занимают отдельный такт.
    private void DragonAction()
    {
        _dragonTurnPause--; _dragonSwitchDelay--;
        if (!DragonFlying && DragonWait > int.MinValue) { DragonWait--; }
        if (DragonDying || Owner.Rpg.Attribute("health").Current <= Config.Immortal) { DragonDeath(); return; }
        if (!DragonFlying)
        {
            Devices.Move(Vector3.Zero);
            if (DragonWait > 0 || _dragonPaths.Count == 0) { return; }
            var choices = _dragonPaths.Where(p => p != DragonPath).ToArray();
            if (choices.Length == 0) { choices = _dragonPaths.ToArray(); }
            DragonPath = choices[Math.Min(choices.Length - 1, (int)(World.RandomFraction("AiCore.DragonAction.1", Owner.Index) * choices.Length * .99989998f))];
            DragonFlying = DragonFireBlocked = true; return;
        }
        var target = Resolve(DragonTarget);
        if (target is not null && (Knowledge.Enemy(target) || DragonTarget == _forcedTarget) && Knowledge.Spotted(target))
        { DragonFire(target); }
        else
        {
            DragonTarget = ObjectReference.None;
            var best = double.MaxValue;
            foreach (var entry in Knowledge.Entries)
            {
                if (Resolve(entry.Target) is not { } enemy || !Knowledge.Enemy(enemy) || !Knowledge.Spotted(enemy)) { continue; }
                var distance = AiPerception.DistanceSquared(Position, Knowledge.Position(enemy));
                if (distance < best) { best = distance; DragonTarget = entry.Target; }
            }
        }
        DragonRail();
    }
    private void DragonRail()
    {
        if (!Devices.MoveFree) { return; }
        if (DragonResolve(DragonPath) is not { } path)
        { Devices.Move(Vector3.Zero); DragonPath = ObjectReference.None; return; }
        var world = World.WorldNumber; var life = Lifetime; var reference = DragonPath;
        World.Send(path.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: Owner.Index));
        var time = path.AdvanceTime();
        if (!Continuation(world, life) || Behaviour != AiBehaviourKind.Dragon || DragonPath != reference || DragonResolve(reference) != path) { return; }
        var next = path.MatrixAt(time + .05f);
        // GC:10070230 читает первый ряд следующей матрицы для взгляда, её translation — для PlaceAt.
        if (_dragonTurnPause <= 0) { DragonLook(Position + new Vector3(next.M11, next.M12, next.M13), 4, invertPitch: true); }
        Devices.Move(Vector3.Zero); _dragonPosition = next.Translation;
    }
    private void DragonDeath()
    {
        Devices.Move(Vector3.Zero);
        if (DragonResolve(_dragonDeathPath) is not { } path) { return; }
        var world = World.WorldNumber; var life = Lifetime;
        World.Send(path.Index, new ObjectMessage(ObjectMessages.Impulse, 1, Sender: Owner.Index));
        path.AdvanceTime();
        if (!Continuation(world, life) || Behaviour != AiBehaviourKind.Dragon || DragonResolve(_dragonDeathPath) != path) { return; }
        _dragonDeathMatrix = path.CurrentMatrix;
        if (!DragonDying) { World.Send(Owner.Index, new ObjectMessage(GameMessages.CharacterAnimation, 2)); DragonDying = true; }
    }
    private void DragonFire(CharacterObject target)
    {
        var weapon = Weapon;
        if (weapon is null || weapon.Class is not (18 or 19)) { return; }
        var delta = Knowledge.Position(target) - Position;
        var (minimum, maximum) = weapon.Range(target);
        var squared = AiPerception.DistanceSquared(Position, Knowledge.Position(target));
        if (_dragonSwitchDelay <= 0 && (squared < (double)minimum * minimum || squared > (double)maximum * maximum))
        {
            // Р15: Next каждые3 такта не должен отменять ещё не завершённую RPG-экипировку.
            var inventory = Owner.Rpg.Inventories[0];
            if (ReferenceEquals(inventory.Selected, inventory.Equipped))
            { Devices.Item(0, ControlRecord.Command(ControlCommands.NextWeapon, []), false); }
            _dragonSwitchDelay = 3;
        }
        if (DragonResolve(DragonPath) is not { } path) { return; }
        var matrix = World.WorldMatrix(path.Index);
        if (!AiDragonRules.FlightGate(new(matrix.M11, matrix.M12, matrix.M13), delta) || weapon.Rating(target) <= 0) { return; }
        _dragonTurnPause = 20;
        var position = Knowledge.Position(target);
        var point = new Vector3((float)(position.X + World.RandomFraction("AiCore.DragonFire.1", Owner.Index) * 32 - 16),
            (float)(position.Y + World.RandomFraction("AiCore.DragonFire.2", Owner.Index) * 32 - 16), (float)(position.Z + World.RandomFraction("AiCore.DragonFire.3", Owner.Index) * 32 - 16));
        // GC:1008EF30 запрашивает длительность 0x7009 и пишет кнопку: RPG исполняет общий кадр.
        if (!DragonFireBlocked && _dragonAimed && !_forceNoAttack) { weapon.DragonAttack(); _dragonAimed = false; }
        var muzzle = Owner.AiDragonWeaponMatrix().Translation;
        DragonLook(point, 1, muzzle); _dragonAimed = true;
    }
    private void DragonLook(Vector3 point, int ticks, Vector3? yawOrigin = null, bool invertPitch = false)
    {
        if (!Devices.LookFree) { return; }
        var delta = point - Position; var horizontal = point - (yawOrigin ?? Position);
        var length = Math.Sqrt((double)delta.X * delta.X + (double)delta.Y * delta.Y + (double)delta.Z * delta.Z);
        if (length == 0 || horizontal.X == 0 && horizontal.Y == 0) { return; }
        var angles = AiDragonRules.AimAngles(Position, yawOrigin ?? Position, point);
        var pitch = invertPitch ? -angles.X : angles.X; var yaw = angles.Y;
        // Р15: в оригинале AND теряет поворот при изменении только одной оси.
        if (pitch != _dragonPitch || yaw != _dragonYaw) { _dragonPitch = pitch; _dragonYaw = yaw; _dragonLookTicks = ticks; }
        if (_dragonLookTicks <= 0) { Devices.Look(0, 0); return; }
        static float Wrap(float angle) { while (angle > .5f) { angle--; } while (angle < -.5f) { angle++; } return angle; }
        Devices.Look(Wrap(_dragonPitch - Owner.Motion.Look.Y) / _dragonLookTicks, Wrap(_dragonYaw - Owner.Motion.Look.Z) / _dragonLookTicks);
        _dragonLookTicks--;
    }
    private void ApplyDragonMotion()
    {
        var service = AiWorld.Of(World);
        if (!service.Enabled || !service.MoveEnabled) { return; }
        if (_dragonDeathMatrix is { } death) { World.Physics.PlaceInWorld(Owner.Index, death); }
        else if (_dragonPosition is { } position) { World.Physics.PlaceAt(Owner.Index, position); }
        else { return; }
        World.Physics.SetVelocity(Owner.Index, Vector3.Zero);
    }
}
