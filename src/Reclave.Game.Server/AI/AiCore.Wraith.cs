using System.Numerics;
using Reclave.Engine.Server;
using Reclave.Engine.Physics;
using Reclave.Game.Characters;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    public enum WraithPhase { Idle, Wander, Approach, Dive }
    public WraithPhase WraithState { get; private set; }
    public ObjectReference WraithTarget { get; private set; } = ObjectReference.None;
    public int WraithAttacksRemaining => _wraithAttacks;
    private ObjectReference _wraithArea = ObjectReference.None;
    private int _wraithAttacks = -1;
    private bool _wraithReturning, _wraithLifeDrain, _wraithContactPending;
    // Р15 (#85): стартовый wait=5→1 не считается перезарядкой успешного контакта.
    internal void WraithContact()
    {
        if (WraithCore && _wraithAttacks > 0) { _wraithContactPending = true; }
    }
    private float WraithRadius => Config.Number("AI_DISTANCE", 100) < 0 ? 100 : Config.Number("AI_DISTANCE", 100);
    private void ResetWraithBehaviour()
    {
        WraithState = WraithPhase.Idle; WraithTarget = ObjectReference.None; _wraithReturning = false;
        _wraithArea = WraithCore && Behaviour == AiBehaviourKind.Wraith
            ? ObjectTarget(_argument ?? Config.Text("AI_AREA"), allowSpecialNames: false) : ObjectReference.None;
    }
    private void WraithLifeTimer()
    {
        // GC:10086200: +2500 — LIFETIMER, не DESTROYTIMER; обычная смерть сохраняет труп и ON_DIE.
        if (!_wraithContactPending || Owner.Rpg.Attribute("wait").Current != 1) { return; }
        _wraithContactPending = false;
        if (_wraithAttacks > 0 && --_wraithAttacks == 0)
        { _lifeTimer = Config.Seconds("AI_WRAITHTIMER"); _wraithLifeDrain = true; }
    }
    private void WraithPhaseTo(WraithPhase phase)
    {
        if (WraithState == phase) { return; }
        WraithState = phase; ResetPath(); Goal = Invalid;
    }
    private CharacterObject? WraithEnemy()
    {
        if (Resolve(WraithTarget) is { } current && Knowledge.Enemy(current) && Knowledge.Spotted(current)) { return current; }
        var previous = WraithTarget; WraithTarget = ObjectReference.None;
        double closest = double.MaxValue;
        foreach (var entry in Knowledge.Entries)
        {
            if (Resolve(entry.Target) is not { } candidate || !Knowledge.Enemy(candidate) || !Knowledge.Spotted(candidate)) { continue; }
            var distance = AiPerception.DistanceSquared(Position, Knowledge.Position(candidate));
            if (distance < closest) { closest = distance; WraithTarget = entry.Target; }
        }
        if (previous != WraithTarget) { ResetPath(); Goal = Invalid; }
        return Resolve(WraithTarget);
    }
    private void WraithAction()
    {
        if (!WraithFlight) { Idle(); return; }
        switch (WraithState)
        {
            case WraithPhase.Idle: WraithIdle(); break;
            case WraithPhase.Wander: WraithWander(); break;
            case WraithPhase.Approach: WraithApproach(); break;
            case WraithPhase.Dive: WraithDive(); break;
        }
    }
    private bool WraithReady(CharacterObject target)
        => AiWraithRules.InTurnCone(Position, PreviousPosition, FlightForward, World.Physics.Bounds(target.Index).Center, FlightTurn)
            // GC10075EE7–10075EF6: fcompp сравнивает (radius/2)² с расстоянием; заход начинается снаружи.
            && AiPerception.DistanceSquared(Position, Knowledge.Position(target)) >= WraithRadius * (double)WraithRadius * .25
            && Knowledge.Los(target);
    private void WraithIdle()
    {
        if (WraithEnemy() is not null) { WraithWander(); return; }
        WraithPhaseTo(WraithPhase.Idle);
        if (World.Resolve(_wraithArea) >= 0 && World[_wraithArea.Index] is AreaInfoObject area)
        {
            if (_wraithReturning && Tick % 10 == 0 && area.Contains(Position))
            { _wraithReturning = false; Goal = Invalid; }
            else if (!_wraithReturning && Tick % 5 == 0 && !area.Contains(Position) && !area.Contains(Goal))
            { _wraithReturning = true; Goal = WraithAreaPoint(area); }
        }
        if (Goal == Invalid || AiPerception.DistanceSquared(Position, Goal) <= 256)
        {
            var random = (float)World.RandomFraction("AiCore.WraithIdle.1", Owner.Index);
            var variation = (float)(FlightSpeedLimit * (double)random * 10);
            var radius = (float)(FlightSpeedLimit * 5d + variation);
            MoveTo(WraithRandomPoint(radius), Config.IdleSpeed); _wraithReturning = false;
        }
        else { MoveTo(Invalid, Config.IdleSpeed); }
        IdleVoice();
    }
    private void WraithWander()
    {
        var target = WraithEnemy();
        if (target is null) { WraithIdle(); return; }
        if (WraithReady(target)) { WraithApproach(); return; }
        WraithPhaseTo(WraithPhase.Wander);
        var point = World.Physics.Bounds(target.Index).Center;
        if (Goal == Invalid) { MoveTo(WraithOrbitPoint(target), -1); }
        else if (AiPerception.DistanceSquared(Position, Goal) >= 64) { MoveTo(Invalid, -1); }
        else if (AiWraithRules.InTurnCone(Position, PreviousPosition, FlightForward, point, FlightTurn))
        { MoveTo(WraithOrbitPoint(target), -1); }
        else { MoveTo(Position + (point - Position) * .2f, -1); }
    }
    private void WraithApproach()
    {
        WraithPhaseTo(WraithPhase.Approach);
        var target = WraithEnemy();
        if (target is null) { WraithIdle(); return; }
        var point = World.Physics.Bounds(target.Index).Center;
        if (Owner.Rpg.Attribute("wait").Current != 0)
        { LookAt(point); Idle(); ResetPath(); Goal = Invalid; return; }
        if (Weapon?.Rating(target) != 0 && Weapon is not null && AiWraithRules.Contains(World.Physics.Bounds(target.Index), World.Physics.Bounds(Owner.Index).Center))
        { WraithDive(); return; }
        MoveTo(AiWraithRules.RetargetApproach(Position, Knowledge.Position(target), point, Goal) ? point : Invalid, -1);
    }
    private void WraithDive()
    {
        if (WraithState != WraithPhase.Dive)
        {
            WraithPhaseTo(WraithPhase.Dive); Goal = WraithRandomPoint(WraithRadius);
            // GC:10075CB0: в тесноте, где ни одна точка не свободна, призрак пролетает цель прямо вперёд.
            // Без этого цели не было, пике не кончалось, и он висел на месте (ReviewV12 W12-1).
            if (Goal == Invalid) { Goal = Position + FlightForward * WraithRadius; }
        }
        if (AiWraithRules.DiveFinished(Position, Goal)) { WraithWander(); }
        else { MoveTo(Invalid, -1); }
    }
    private bool WraithPointFree(Vector3 point)
    {
        var queries = AiWorld.Of(World).Paths?.Navigation.Queries;
        // GC:100A08C0: размер навигационного тела хранится в CD+2315/+2317, не в мировом bbox.
        return queries is null || queries.BoxFreeUnits(queries.Cell(point), Owner.State.Width, Owner.State.CrouchHeight);
    }
    private Vector3 WraithRandomPoint(float radius)
    {
        var matrix = AiWraithRules.RandomFlightFrame(World.WorldMatrix(Owner.Index),
            (float)(World.RandomFraction("AiCore.WraithRandomPoint.1", Owner.Index) * .0625), (float)(World.RandomFraction("AiCore.WraithRandomPoint.2", Owner.Index) * .0625), (float)(World.RandomFraction("AiCore.WraithRandomPoint.3", Owner.Index) * .0625));
        foreach (var point in AiWraithRules.HalfSphere(matrix, radius, 48))
        { if (WraithPointFree(point)) { return point; } }
        return Invalid;
    }
    private Vector3 WraithOrbitPoint(CharacterObject target)
    {
        var bearing = AiPerception.Angle(Knowledge.Position(target), Position, 0, false);
        var heading = bearing + (World.RandomFraction("AiCore.WraithOrbitPoint.1", Owner.Index) - .5) * .5;
        var matrix = Reclave.Game.Characters.EngineAngles.Matrix(new(0, 0, (float)heading));
        matrix.Translation = World.Physics.Bounds(target.Index).Center;
        foreach (var point in AiWraithRules.HalfSphere(matrix, WraithRadius, 32))
        { if (WraithPointFree(point) && WraithTargetVisible(point, target)) { return point; } }
        // GC10075C26: при отказе всех точек используется ось цели со знаком исходного пеленга.
        var targetMatrix = World.WorldMatrix(target.Index);
        return matrix.Translation + new Vector3(targetMatrix.M11, targetMatrix.M12, targetMatrix.M13)
            * (Math.Abs(bearing) <= .25 ? WraithRadius : -WraithRadius);
    }
    private bool WraithTargetVisible(Vector3 from, CharacterObject target)
    {
        // GC100759A0 → 100A1E30: одна трасса к центру bbox, не две точки зрительного LOS.
        var info = CollisionInfo.Create() with { TraceMode = 1 };
        return World.Physics.IntersectLine(from, World.Physics.Bounds(target.Index).Center, 0, (CollisionFlags)0x24,
            (Reclave.Formats.Surfaces.MediumFlags)3, Owner.Index, true, ref info) && info.IsHit && info.Object == target.Index;
    }
    private Vector3 WraithAreaPoint(AreaInfoObject area)
    {
        var bounds = World.Physics.Bounds(area.Index);
        if (AiWraithRules.Contains(bounds, Position))
        {
            Vector3[] directions = [Vector3.UnitZ, -Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitX, -Vector3.UnitX];
            for (var distance = 32; distance <= (bounds.Max - bounds.Min).Length() + 32; distance += 32)
            {
                foreach (var direction in directions)
                { var point = Position + direction * distance; if (AiWraithRules.Contains(bounds, point) && area.Contains(point)) { return point; } }
            }
        }
        var size = bounds.Max - bounds.Min;
        return bounds.Center + new Vector3((float)(World.RandomFraction("AiCore.WraithAreaPoint", Owner.Index) - .5) * size.X,
            (float)(World.RandomFraction("AiCore.WraithAreaPoint", Owner.Index) - .5) * size.Y, (float)(World.RandomFraction("AiCore.WraithAreaPoint", Owner.Index) - .5) * size.Z);
    }
    private bool WraithCore => Config.CoreType == "WRAITH";
    private bool WraithFlight => WraithCore && (Owner.Core.Flags & CharacterFlags.Ghost) != 0;
    // GC:100A06E0 читает cd+2324 (SPEED_FORWARD), независимо от AI_MAXSPEED.
    private float FlightSpeedLimit => Owner.State.SpeedForward;
    private Vector3? _flightVelocity;
    private Vector3 _flightCenter = Invalid, _flightAxis = Invalid;
    private float _flightSpeed;
    private int _flightTurns;
    private float FlightTurn => Config.Text("AI_MAXTURN").Length == 0
        ? (float)(Math.PI / 16) : (float)(Config.Number("AI_MAXTURN", 225) * Math.PI / 3600);
    private Vector3 FlightForward
    {
        get { var matrix = World.WorldMatrix(Owner.Index); return new(matrix.M11, matrix.M12, matrix.M13); }
    }
    private void ResetFlightPath()
    { _flightCenter = _flightAxis = _flyerSide = Invalid; _flightTurns = 0; _flightSpeed = 0; }
    private void WraithMoveTowards(Vector3 point, float speed)
    {
        if (Devices.LookFree) { LookAt(point); }
        _flightVelocity = AiWraithRules.Velocity(Position, point, speed, FlightSpeedLimit);
        // GC:10086020: полёт пишет скорость физики, без наземной записи Move.
    }
    private bool WraithMoveTo(Vector3 point, float speed)
    {
        if (!Devices.MoveFree) { return false; }
        if (speed == -1) { speed = FlightSpeedLimit; }
        if (speed != _flightSpeed) { ResetPath(); _flightSpeed = speed; }
        // GC:10085BE0: новая цель сбрасывает сохранённую скорость до следующего такта.
        if (point != Invalid && point != Goal) { ResetPath(); Goal = point; }
        if (Goal == Invalid) { Idle(); return false; }
        var turn = FlightTurn;
        if (turn <= 0)
        { _flightVelocity = Vector3.Zero; LookAt(Goal); return true; }
        if (_flightCenter == Invalid)
        {
            if (AiWraithRules.TurnCircle(Position, PreviousPosition, FlightForward, Goal, _flightSpeed, turn,
                out _flightCenter, out _flightAxis)) { _flightTurns = 0; }
        }
        else if (AiWraithRules.InTurnCone(Position, PreviousPosition, FlightForward, Goal, turn))
        { _flightCenter = _flightAxis = Invalid; _flightTurns = 0; }
        if (_flightCenter == Invalid) { WraithMoveTowards(Goal, _flightSpeed); }
        else if (_flightTurns++ <= 2 * Math.PI / turn)
        { WraithMoveTowards(AiWraithRules.TurnPoint(Position, PreviousPosition, FlightForward, _flightCenter, turn), _flightSpeed); }
        else { _flightVelocity = Vector3.Zero; LookAt(Goal); }
        return true;
    }
}
