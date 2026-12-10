using System.Numerics;
using Reclave.Game.Server.Navigation;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    private PathRequest? _request;
    private PathFollow? _follow;
    public int PathState { get; private set; } = -6;
    public Vector3 Goal { get; private set; } = Invalid;
    private Vector3 _lastWaypoint = Invalid, _sideStep = Invalid;
    private readonly AiStuck _stuck = new();
    private float _previousSpeed = -1, _previousCoefficient = -1;
    private bool _movedThisTick;
    private bool _bypassing, _jumpImpulse, _pathArrived;
    public void ResetPath()
    {
        _follow?.Dispose(); _follow = null; _request?.Dispose(); _request = null;
        PathState = -6; _stuck.Reset(); _lastWaypoint = _sideStep = Invalid; ResetFlightPath();
        _bypassing = _jumpImpulse = _pathArrived = false;
        // Р15: смена маршрута Explore не освобождает его токен активности.
    }
    private Vector3 Snap(Vector3 position, int radius = 8, int horizontal = 1)
        => WraithFlight ? position : AiWorld.Of(World).Paths?.Navigation.Queries.Snap(position, radius, horizontal) ?? Invalid;
    // GC:100A7610: дробная часть через усечение, оба граничных полуоборота сохраняют знак.
    internal static float BodyHeading(float body, float look, float factor)
    {
        var delta = (double)look - body; delta -= Math.Truncate(delta);
        if (delta < -.5) { delta++; } else if (delta > .5) { delta--; }
        return (float)(body + delta * factor);
    }
    private void TurnBodyToLook(float factor)
        => Owner.Animator.BodyYaw = BodyHeading(Owner.Animator.BodyYaw, Owner.Motion.Look.Z, factor);
    public void LookAt(Vector3 point, bool pitch = true)
    {
        var from = pitch && !WraithCore ? Knowledge.Eye(Owner) : Position;
        var delta = point - from;
        var yaw = (float)AiPerception.Angle(from, point, Owner.Motion.Look.Z, false);
        var vertical = pitch ? (float)(Math.Atan2(delta.Z, Math.Sqrt((double)delta.X * delta.X + (double)delta.Y * delta.Y)) / (2 * Math.PI)) : 0;
        Devices.Look(vertical - Owner.Motion.Look.Y, yaw);
    }
    private void Idle()
    {
        if (WraithFlight) { _flightVelocity = Vector3.Zero; }
        Devices.Move(Vector3.Zero);
        SmoothLook(_heading, .1f, .125f);
    }
    private float _lookGoal;
    private int _lookTicks;
    private bool _looking;
    private void SmoothLook(float heading, float chance, float spread)
    {
        if (!Devices.LookFree) { return; }
        if (!_looking)
        {
            if (World.RandomFraction("AiCore.SmoothLook.1", Owner.Index) >= chance) { return; }
            _lookTicks = 25 + (int)(World.RandomFraction("AiCore.SmoothLook.3", Owner.Index) * 50);
            _lookGoal = heading + (float)(World.RandomFraction("AiCore.SmoothLook.2", Owner.Index) * spread * 2 - spread);
            _looking = true;
        }
        ApplySmoothLook();
    }
    private void SmoothLookGoal(float heading, int ticks)
    {
        if (!Devices.LookFree) { return; }
        // Р15: GC:100A6660 ошибочно требует изменения сразу yaw и pitch.
        if (!_looking || heading != _lookGoal) { _lookGoal = heading; _lookTicks = ticks; _looking = true; }
        ApplySmoothLook();
    }
    private void ApplySmoothLook()
    {
        if (!Devices.LookFree) { return; }
        var remaining = _lookTicks;
        if (remaining <= 0 || _lookGoal == Owner.Motion.Look.Z && Owner.Motion.Look.Y == 0)
        { _looking = false; Devices.Look(0, 0); return; }
        var yaw = (double)_lookGoal - Owner.Motion.Look.Z; yaw -= Math.Truncate(yaw);
        if (yaw < -.5) { yaw++; } else if (yaw > .5) { yaw--; }
        // Исходный yaw умножается на округлённое float обратное время; pitch — на double.
        Devices.Look((float)(-(double)Owner.Motion.Look.Y / remaining), (float)(yaw * (float)(1d / remaining)));
        _lookTicks--;
    }
    public static (float Move, float Speed, float Coefficient) MoveCoefficient(float speed, float limit, float baseSpeed,
        float previousSpeed, float previousCoefficient, float traveled)
    {
        if (limit <= 0) { return (0, 0, 0); }
        var rmax = limit / (baseSpeed > 0 ? baseSpeed : 8);
        if (speed == -1 || speed >= limit) { return (rmax, limit, rmax); }
        double coefficient = rmax;
        if (previousSpeed != -1)
        {
            var adjustment = ((double)previousCoefficient * previousSpeed - traveled) / Math.Max(previousSpeed, rmax);
            coefficient = rmax + Math.Clamp(adjustment, -.5f * rmax, .5f * rmax);
        }
        return ((float)Math.Clamp(coefficient / limit * speed, 0, rmax), Math.Clamp(speed, 0, limit), (float)coefficient);
    }
    public void MoveTowards(Vector3 point, float speed)
    {
        if (point == Invalid || !Devices.MoveFree && (WraithCore || FlyerCore)) { return; }
        if (WraithCore) { WraithMoveTowards(point, speed); return; }
        if (FlyerCore) { FlyerMoveTowards(point, speed); return; }
        _movedThisTick = true;
        Cost = Math.Max(Cost, 2);
        var delta = Position - PreviousPosition; delta.Z = 0;
        var output = MoveCoefficient(speed, _scriptedAction ? Owner.State.SpeedForward : Config.MaxSpeed,
            Owner.State.SpeedForward, _previousSpeed, _previousCoefficient, delta.Length());
        _previousSpeed = output.Speed; _previousCoefficient = output.Coefficient;
        if (Devices.LookFree)
        { LookAt(point, false); Devices.Move(new(output.Move, 0, 0)); }
        else
        {
            Devices.Move(MoveVector(Position, point, Owner.Motion.Look.Z + Devices.Yaw, output.Move));
        }
    }
    public static Vector3 MoveVector(Vector3 own, Vector3 point, float heading, float coefficient)
    {
        var angle = (float)AiPerception.Angle(own, point, heading, false);
        static double Table(int index)
        {
            var encoded = index & 0xffff; var i = encoded >> 8; var fraction = encoded & 255;
            var first = (float)Math.Sin(i * .0078125 * Math.PI);
            var second = (float)Math.Sin(((i + 1) & 255) * .0078125 * Math.PI);
            return ((double)second - first) * fraction * .00390625 + first;
        }
        var sinIndex = (int)Math.Round(angle * -2d * Math.PI * 10430.378350470453);
        var cosIndex = (int)Math.Round(angle * 2d * Math.PI * 10430.378350470453) + 0x4000;
        return new((float)(Table(cosIndex) * coefficient), (float)Table(sinIndex) * coefficient, 0);
    }
    public bool MoveTo(Vector3 point, float speed, bool partial = false)
    {
        if (WraithFlight) { return WraithMoveTo(point, speed); }
        if (FlyerCore) { return FlyerMoveTo(point, speed); }
        if (!Devices.MoveFree) { return false; }
        if (point != Invalid && point != Goal) { ResetPath(); Goal = point; }
        if (Goal == Invalid) { Idle(); return false; }
        if (_pathArrived) { Idle(); return true; }
        if (speed == -1) { speed = Owner.State.SpeedForward; }
        var paths = AiWorld.Of(World).Paths;
        if (paths is null) { PathState = -4; MoveTowards(Goal, speed); return true; }
        Cost = Math.Max(Cost, 5);
        if (_bypassing && (!_scriptedAction || _orders[1] == 9) && Bypass(speed)) { return true; }
        if (PathState is not (1 or 2 or 3 or -5))
        {
            var start = Snap(Position, 8, 1);
            if (start == Invalid) { start = Snap(Position, 20, 0); }
            if (start == Invalid) { PathState = -4; MoveTowards(Goal, speed); return true; }
            _request?.Dispose();
            _request = new(paths, Owner.Index, priority: Priority, partial: partial, body: ZuranaCore ? ZuranaBody : null);
            PathState = _request.New(start, Goal);
        }
        else if (PathState is 1 or 2) { PathState = _request!.Update(); }
        if (_follow is null && (PathState == 3 || partial && PathState is 0 or 2))
        {
            _follow = _request!.Follow();
            // Ожидание места может ещё не иметь точек: запрос должен продолжаться в следующем такте.
            if (!_follow.HasPath) { _follow.Dispose(); _follow = null; }
            else if (PathState != 3) { PathState = -5; }
        }
        if (_follow is null) { Idle(); return PathState is not (0 or 4); }
        var next = _follow.Next(Position);
        if (next.Arrival || next.Code == 4 && next.Position == Invalid)
        {
            // GC:100A3B00: прибытие отмечается отдельно от результата поиска.
            _pathArrived = true; _lastWaypoint = Invalid; Idle(); return true;
        }
        if (next.Position == Invalid) { ResetPath(); Idle(); return false; }
        if (next.Code == 5)
        {
            // GC:100A3B00: the next leg is still being searched for. It stands and keeps the path:
            // dropped here, the search began anew at the same node each time and some routes never
            // arrived (ReviewV10 W-7). A leg that failed answers with no position on the next call.
            _lastWaypoint = next.Position; _stuck.Reset(); _jumpImpulse = false;
            Idle(); return true;
        }
        Devices.Stance((next.Flags & 1) != 0);
        var waypoint = next.Position;
        if (waypoint != _lastWaypoint) { _stuck.Reset(); }
        _lastWaypoint = waypoint;
        if ((!_scriptedAction || _orders[1] == 9) && _stuck.Check(Position, waypoint, Devices.MoveFree))
        {
            Bypass(speed); return true;
        }
        FollowPathPoint(next, speed);
        return true;
    }
    private static float HorizontalDistance(Vector3 from, Vector3 to)
        => Vector2.Distance(new(from.X, from.Y), new(to.X, to.Y));
    private void JumpTowards(Vector3 point)
    { Devices.Jump(); MoveTowards(point, HorizontalDistance(Position, point)); }
    private void FollowPathPoint(NextPathPoint next, float speed)
    {
        var distance = HorizontalDistance(Position, next.Position);
        switch (next.Code)
        {
            case 2:
                JumpTowards(next.Position);
                _jumpImpulse = distance > 32;
                if (_jumpImpulse) { AddJumpImpulse(next.Position); }
                break;
            case 1:
                MoveTowards(next.Position, distance);
                if (_jumpImpulse && distance > 12) { AddJumpImpulse(next.Position); }
                else { _jumpImpulse = false; }
                break;
            case 3: _jumpImpulse = false; MoveTowards(next.Position, Math.Min(speed, distance)); break;
            case 4: _jumpImpulse = false; MoveTowards(next.Position, .2f * Math.Min(speed, distance)); break;
            default: _jumpImpulse = false; MoveTowards(next.Position, speed); break;
        }
    }
    private void AddJumpImpulse(Vector3 point)
    {
        var direction = point - Position; direction.Z = 0;
        if (direction.LengthSquared() > 0) { World.Physics.AddVelocity(Owner.Index, Vector3.Normalize(direction)); }
    }
    private bool Bypass(float speed)
    {
        if (!_bypassing)
        {
            _bypassing = true; _stuck.Reset();
            var point = _lastWaypoint != Invalid ? _lastWaypoint : Goal;
            var heading = point == Invalid ? Owner.Motion.Look.Z : AiPerception.Angle(Position, point, 0, false);
            var side = World.RandomFraction("AiCore.Bypass.2", Owner.Index) < .5 ? 1 : -1;
            heading += (float)((.2 + World.RandomFraction("AiCore.Bypass.1", Owner.Index) * .1) * side);
            _sideStep = FreeCombatPoint(heading, 64, .125, .25);
            if (_sideStep == Invalid) { _sideStep = FreeCombatPoint(heading + .5, 64, .125, .25); }
        }
        else if (_stuck.Check(Position, _lastWaypoint, Devices.MoveFree, bypass: true, alternative: _sideStep))
        {
            _sideStep = FreeCombatPoint(World.RandomFraction("AiCore.Bypass.3", Owner.Index), 64, .25, 1);
            _stuck.Reset();
        }
        if (Tick % 10 == 0 && World.RandomFraction("AiCore.Bypass.4", Owner.Index) < .1
            || _sideStep != Invalid && Vector3.DistanceSquared(Position, _sideStep) < 256)
        { ResetPath(); return false; }
        if (_sideStep == Invalid) { Devices.Jump(); Devices.Move(Vector3.Zero); }
        else { MoveTowards(_sideStep, Math.Min(speed, HorizontalDistance(Position, _sideStep))); }
        return true;
    }
}
