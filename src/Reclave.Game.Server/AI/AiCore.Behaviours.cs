using System.Numerics;
using Reclave.Engine.Server;
using Reclave.Engine;
using Reclave.Game.Characters;
using Reclave.Formats.Registry;

namespace Reclave.Game.Server.AI;

public sealed partial class AiCore
{
    private ObjectReference _leader = ObjectReference.None, _path = ObjectReference.None;
    public ObjectReference Leader => _leader;
    public ObjectReference PatrolPath => _path;
    private string? _argument;
    private Vector3 _post = Invalid, _postOrigin = Invalid, _wander = Invalid, _center = Invalid, _catchPoint = Invalid;
    private float _wanderSpeed, _postHeading;
    private bool _catching, _pathStarted, _following, _heldBack, _postRetry;
    private int _holdDelay;
    private float _holdDistance = -1, _holdMaxDistance = -1;
    private Vector3 _rootCenter = Invalid, _rootWander = Invalid, _rootGoal = Invalid;
    private float _rootWanderSpeed;
    private bool _rootFollowing;
    public void SetBehaviour(AiBehaviourKind behaviour, string? argument = null)
    {
        Release(); ResetCombat(); Behaviour = behaviour; _argument = argument;
        ResetWraithBehaviour();
        ResetDragonBehaviour();
        ResetDurzuBehaviour();
        ResetVatarBehaviour();
        ResetZuranaBehaviour();
        if (behaviour is AiBehaviourKind.Engage or AiBehaviourKind.Ambush or AiBehaviourKind.Avoid
            && Resolve(ObjectTarget(argument ?? Config.Text("AI_TARGET"), static o => o is CharacterObject c && AiWorld.Valid(c), allowSpecialNames: false)) is CharacterObject target)
        { _forcedTarget = World.Reference(target.Index); }
        _leader = _path = ObjectReference.None;
        Goal = _wander = _center = _post = _postOrigin = _catchPoint = Invalid;
        _wanderSpeed = 0; _catching = _pathStarted = _following = _heldBack = false; _holdDelay = 0;
        _rootCenter = _rootWander = _rootGoal = Invalid; _rootWanderSpeed = 0; _rootFollowing = false;
        _holdDistance = Config.Number("AI_DISTANCE", -1); _holdMaxDistance = Config.Number("AI_MAXDISTANCE", -1);
        _postHeading = _heading;
        if (behaviour == AiBehaviourKind.Hold) { SetPost(); }
        if (behaviour == AiBehaviourKind.Explore)
        {
            var name = _argument ?? Config.Text("AI_POSITION");
            _center = name.Length > 0 && World.FindRandom(name) is { } center ? Snap(World.WorldMatrix(center.Index).Translation) : Invalid;
        }
        if (behaviour is AiBehaviourKind.Patrol or AiBehaviourKind.Lead) { FindPath(); }
        if (behaviour is AiBehaviourKind.Follow or AiBehaviourKind.Guard) { FindLeader(true); }
    }
    private void TakeAction()
    {
        if (CombatAction()) { return; }
        if (_noise != Invalid && !_investigating)
        {
            if (_noiseUntil > 0)
            {
                _noiseUntil--;
                TurnToNoise();
                if (!_noiseVoice) { _noiseVoice = Speak(61, 1); }
                if (!Evade(null)) { Idle(); }
                return;
            }
            _noiseTurning = false; _investigating = true;
            _rootCenter = _center; _rootWander = _wander; _rootGoal = Goal;
            _rootWanderSpeed = _wanderSpeed; _rootFollowing = _following; _following = false;
            var patience = AiCombatRules.Patience(Personality, () => World.RandomFraction("AiPersonality.Patience", Owner.Index));
            _investigateUntil = Tick + 5 * (patience + 20); ResetPath();
            _center = Snap(_noise); _wander = Invalid;
        }
        if (_investigating && Tick >= _investigateUntil)
        {
            _investigating = false; _noise = Invalid; ResetPath();
            _center = _rootCenter; _wander = _rootWander; Goal = _rootGoal;
            _wanderSpeed = _rootWanderSpeed; _following = _rootFollowing;
            AiWorld.Of(World).Pursuits.Release(World.Reference(Owner.Index));
        }
        if (_investigating)
        {
            StopPath();
            if (Behaviour == AiBehaviourKind.Hold && HoldLeash()) { return; }
            Explore(); return;
        }
        IdleVoice();
        switch (Behaviour)
        {
            case AiBehaviourKind.Survive: Survive(false); break;
            case AiBehaviourKind.Explore: Explore(); break;
            case AiBehaviourKind.Hold: Hold(); break;
            case AiBehaviourKind.Patrol: Patrol(false); break;
            case AiBehaviourKind.Lead: Patrol(true); break;
            case AiBehaviourKind.Escape: Escape(); break;
            case AiBehaviourKind.Follow:
            case AiBehaviourKind.Guard: Follow(); break;
            default: Idle(); break;
        }
    }
    private void TurnToNoise()
    {
        if (_noiseTurning && _looking) { ApplySmoothLook(); return; }
        _noiseTurning = true;
        var reasoning = Config.Number("AI_REASONING", 50);
        float heading;
        if (World.RandomFraction("AiCore.TakeAction.1", Owner.Index) < reasoning * reasoning / .5d * .000099999997)
        {
            var angle = AiPerception.Angle(Position, _noise, Owner.Motion.Look.Z);
            heading = Owner.Motion.Look.Z + (angle < 0 ? -.49900001f : .49900001f);
        }
        else
        {
            var side = World.RandomFraction("AiCore.NoiseTurn.1", Owner.Index) < .5 ? -1 : 1;
            heading = (float)((World.RandomFraction("AiCore.NoiseTurn.2", Owner.Index) + 1) * .25 * side + Owner.Motion.Look.Z);
        }
        SmoothLookGoal(heading, 4 * Config.ReactionTicks);
    }
    private void SetPost()
    {
        var parts = (_argument ?? Config.Text("AI_POSITION")).Split(';');
        var name = parts[0];
        if (parts.Length > 1) { _holdDistance = ObjectPlacement.ParseFloat(parts[1]); }
        if (parts.Length > 2) { _holdMaxDistance = ObjectPlacement.ParseFloat(parts[2]); }
        var position = Position;
        if (name.Length > 0 && World.FindRandom(name) is { } target)
        { var matrix = World.WorldMatrix(target.Index); position = matrix.Translation; _postHeading = EngineAngles.FromMatrix(matrix).Z; }
        _postOrigin = position; _post = Snap(position); _postRetry = _post == Invalid;
    }
    private void Hold()
    {
        if (_post == Invalid && _postRetry && Tick % 100 == 0)
        { _post = Snap(_postOrigin, -1, 10); _postRetry = false; }
        _heading = _postHeading;
        if (_post != Invalid && Vector3.DistanceSquared(Position, _post) > 1024)
        { if (!MoveTo(_post, Config.IdleSpeed)) { ResetPath(); } }
        else { Idle(); }
    }
    private bool HoldLeash()
    {
        var max = _holdMaxDistance;
        var soft = _holdDistance;
        var distance = _post == Invalid ? 0 : Vector3.DistanceSquared(Position, _post);
        if (max == 0 && (_post == Invalid || distance < 256)) { Idle(); return true; }
        var hardLimit = max >= 0 && distance > max * max;
        var softLimit = soft >= 0 && distance > soft * soft;
        if (hardLimit || softLimit && (_heldBack || World.RandomFraction("AiCore.HoldLeash.1", Owner.Index) < .1))
        {
            if (!_heldBack) { _heldBack = true; _holdDelay = 20 + (int)(World.RandomFraction("AiCore.HoldLeash.2", Owner.Index) * 40); ResetPath(); }
        }
        else { _heldBack = false; }
        if (!_heldBack) { return false; }
        if (_holdDelay > 0) { _holdDelay--; Idle(); }
        else if (Goal == _post || World.RandomFraction("AiCore.HoldLeash.3", Owner.Index) < .1) { MoveTo(_post, Config.IdleSpeed); }
        else { Idle(); }
        return true;
    }
    private bool LeaderValid(CharacterObject candidate, bool forced) => Knowledge.Friend(candidate)
        && (forced || candidate.PlayerNumber >= 0 || candidate.Ai.Rank > Config.Rank);
    // A4: the leader waits for the nearest friendly living player (as Vatar/Zurana pick
    // targets: closest first, ties to the lower player number), not the first one in object
    // order. Players is already limited to the living; the 300-unit cap keeps the switch
    // stable: while the current follower is inside it, no re-pick happens.
    private CharacterObject? NearestPlayer(double maxDistanceSquared = double.PositiveInfinity)
        => AiWorld.Of(World).Players.Where(Knowledge.Friend)
            .Select(c => (Character: c, Distance: AiPerception.DistanceSquared(Position, Knowledge.Position(c))))
            .Where(c => c.Distance <= maxDistanceSquared)
            .OrderBy(c => c.Distance).ThenBy(c => c.Character.PlayerNumber).FirstOrDefault().Character;
    private void FindLeader(bool forced)
    {
        var name = _argument ?? Config.Leader;
        if (name.Length > 0)
        {
            _leader = ObjectTarget(name, o => o is CharacterObject named && LeaderValid(named, forced), allowSpecialNames: false);
            return;
        }
        var candidate = AiWorld.Of(World).Characters.Where(c => LeaderValid(c, false))
            .Select(c => (Character: c, Distance: Vector3.DistanceSquared(Position, Knowledge.Position(c))))
            .Where(c => c.Distance < 40000).OrderBy(c => c.Distance).FirstOrDefault().Character;
        if (candidate is not null) { _leader = World.Reference(candidate.Index); }
    }
    private void Follow()
    {
        var forced = (_argument ?? Config.Leader).Length > 0;
        var leader = Resolve(_leader);
        if (leader is null || !LeaderValid(leader, forced))
        { _leader = ObjectReference.None; if (Tick % 10 == 0) { FindLeader(forced); } leader = Resolve(_leader); }
        if (leader is null) { ResetPath(); Idle(); return; }
        var position = Knowledge.Position(leader);
        var distance = AiPerception.DistanceSquared(Position, position);
        if (distance <= 10000) { _heading = leader.Motion.Look.Z; ResetPath(); Goal = Invalid; Idle(); return; }
        if (Lod <= 1) { Idle(); return; }
        var speed = FollowSpeed(distance, Config.IdleSpeed, AiWorld.Of(World).Motion(leader).Length());
        var goal = Goal == Invalid || Vector3.DistanceSquared(position, Goal) >= 1024 ? Snap(position, 8, 0) : Invalid;
        MoveTo(goal, speed);
    }
    public static float FollowSpeed(double distanceSquared, float idleSpeed, float leaderMotion)
        => distanceSquared <= 10000 ? 0 : distanceSquared <= 22500 ? MathF.Min(idleSpeed, MathF.Max(1.5f, leaderMotion))
            : distanceSquared <= 40000 ? (idleSpeed + 1.5f) / 2 : idleSpeed;
    private void FindPath()
    {
        var name = _argument ?? Config.Path;
        _postOrigin = Position; _post = Snap(Position); _postHeading = _heading; _postRetry = _post == Invalid;
        if (World.FindRandom(name) is EnginePathObject path && path.ClassName.Equals("engine_path", StringComparison.OrdinalIgnoreCase))
        { _path = World.Reference(path.Index); }
        else { _path = ObjectReference.None; }
    }
    private EnginePathObject? PathObject => World.Resolve(_path) is var index and >= 0 && World[index] is EnginePathObject path ? path : null;
    private void StopPath()
    { if (PathObject is { } path) { World.Send(path.Index, new ObjectMessage(0x110, 0, Sender: Owner.Index)); _catching = true; _pathStarted = false; } }
    private void Patrol(bool lead)
    {
        var path = PathObject;
        if (path is null) { Hold(); return; }
        // GC:1007E970 читает опубликованную матрицу объекта пути (CWO+168/+216).
        var matrix = World.WorldMatrix(path.Index);
        var position = matrix.Translation;
        if (lead)
        {
            var follower = Resolve(_leader);
            if (follower is null)
            {
                foreach (var friend in Config.Keys.Where(k => k.Key.StartsWith("AI_FRIEND", StringComparison.OrdinalIgnoreCase)))
                {
                    if (World.FindRandom(friend.Value) is CharacterObject named && Knowledge.Friend(named))
                    { follower = named; break; }
                }
                follower ??= NearestPlayer();
                if (follower is not null) { _leader = World.Reference(follower.Index); }
            }
            else if (follower.PlayerNumber >= 0
                && Vector3.DistanceSquared(Knowledge.Position(follower), Position) >= 90000
                && NearestPlayer(90000) is { } nearer && !ReferenceEquals(nearer, follower))
            { _leader = World.Reference(nearer.Index); follower = nearer; }
            if (follower is null || Vector3.DistanceSquared(Knowledge.Position(follower), Position) >= 90000
                && (_catchPoint == Invalid || Vector3.DistanceSquared(Knowledge.Position(follower), _catchPoint) >= 90000))
            { StopPath(); Idle(); if (follower is not null && Tick % 20 == 0) { LookAt(Knowledge.Eye(follower)); } return; }
        }
        if (Lod <= 1) { StopPath(); Idle(); return; }
        if (!_pathStarted) { World.Send(path.Index, new ObjectMessage(0x110, 1, Sender: Owner.Index)); _pathStarted = true; }
        var delta = position - Position; delta.Z = 0;
        var distance = delta.LengthSquared();
        if (_catching)
        {
            if (_pathArrived || distance < (lead ? 256 : 1024)) { _catching = false; }
            else if (Vector3.DistanceSquared(Position, _catchPoint) < (lead ? 256 : 1024)) { _catchPoint = Snap(position, 10, 1); }
        }
        else if (distance > 1024) { _catching = true; _catchPoint = Snap(position, 10, 1); }
        LookAt(Knowledge.Eye(Owner) + new Vector3(matrix.M11, matrix.M12, matrix.M13));
        if (_catching)
        {
            World.Send(path.Index, new ObjectMessage(0x110, 0, Sender: Owner.Index));
            if (_catchPoint == Invalid) { _catchPoint = Snap(position, 20, 3); }
            if (_catchPoint == Invalid) { Idle(); }
            else { MoveTo(_catchPoint, Config.IdleSpeed); }
        }
        else
        {
            World.Send(path.Index, new ObjectMessage(0x110, 1, Sender: Owner.Index));
            // GC:1007E970: скорость берётся из уже выполненного шага пути (CWO+216 − CWO+280).
            var pathSpeed = AiWorld.Of(World).Motion(path).Length();
            MoveTowards(position, MathF.Min(Config.IdleSpeed, pathSpeed));
        }
    }
    private void Explore()
    {
        if (!AiWorld.Of(World).Pursuits.Request(World.Reference(Owner.Index), Priority, World.Tick)) { Idle(); return; }
        if (Lod <= 1) { Idle(); return; }
        if (_center != Invalid)
        {
            if (Vector3.DistanceSquared(Position, _center) > 1024)
            { MoveTo(_center, MathF.Max(Owner.State.SpeedForward * .75f, Config.IdleSpeed), true); return; }
            _center = Invalid; ResetPath();
        }
        Survive(true);
    }
    private void Survive(bool explore)
    {
        if (Tick % (explore ? 500 : 100) == 0 && !_investigating)
        { FindLeader(false); if (Resolve(_leader) is not null) { _following = true; _wander = Invalid; } }
        if (_following)
        {
            if (Resolve(_leader) is null || explore && Tick % 100 == 0 && World.RandomFraction("AiCore.Survive.1", Owner.Index) < .01)
            { _following = false; ResetPath(); }
            else { Follow(); return; }
        }
        if (Lod <= 1) { Idle(); return; }
        if (Tick % 10 == 0 && World.RandomFraction("AiCore.Survive.2", Owner.Index) < .1) { _heading += (float)(World.RandomFraction("AiCore.Survive.3", Owner.Index) * .5 - .25); }
        SmoothLook(_heading, .2f, explore ? .25f : .125f);
        if (_wander != Invalid && _wanderSpeed > 0)
        {
            if (Tick % 100 == 0)
            {
                var r = World.RandomFraction("AiCore.Survive.4", Owner.Index);
                if (r < .2) { _wanderSpeed = MathF.Max(2, (float)(r * _wanderSpeed * 5)); }
                else if (r > .8) { _wanderSpeed *= (float)((1 - r) * 5 + 1); }
            }
            if (!MoveTo(_wander, explore ? MathF.Max(Owner.State.SpeedForward * .75f, Config.IdleSpeed) : MathF.Min(Config.IdleSpeed, _wanderSpeed), true))
            { _wander = Wander(200, explore ? .2 : .3); _wanderSpeed = (float)(Owner.State.SpeedForward * World.RandomFraction("AiCore.Survive.5", Owner.Index) * 1.5 + 2); }
            if (Tick % 100 == 0 && World.RandomFraction("AiCore.Survive.6", Owner.Index) < .1 || Vector3.DistanceSquared(Position, _wander) < 10000)
            {
                if (World.RandomFraction("AiCore.Survive.7", Owner.Index) < .5) { _wander = Invalid; _wanderSpeed = 0; }
                else { _wander = Wander(400, explore ? .2 : .3); _wanderSpeed = (float)(Owner.State.SpeedForward * World.RandomFraction("AiCore.Survive.8", Owner.Index) * 1.5 + 2); }
            }
        }
        else
        {
            if (Tick % 50 == 0 && World.RandomFraction("AiCore.Survive.9", Owner.Index) < .2)
            { _wander = Wander(400, explore ? .2 : .3); _wanderSpeed = (float)(Owner.State.SpeedForward * World.RandomFraction("AiCore.Survive.10", Owner.Index) + 2); }
            Idle();
        }
    }
    private Vector3 Wander(float radius, double allyChance)
    {
        if (World.RandomFraction("AiCore.Wander.1", Owner.Index) < allyChance)
        {
            var allies = AiWorld.Of(World).Characters.Where(Knowledge.Friend).ToArray();
            if (allies.Length > 0)
            {
                var p = Snap(Knowledge.Position(allies[Math.Min(allies.Length - 1, (int)(World.RandomFraction("AiCore.Wander.2", Owner.Index) * allies.Length))]), 10, 5);
                if (p != Invalid) { return p; }
            }
        }
        var heading = Owner.Motion.Look.Z;
        var random = World.RandomFraction("AiCore.Wander.3", Owner.Index);
        if (random < .3) { heading -= (float)(random * .5); }
        else if (random > .7) { heading += (float)((1 - random) * .5); }
        var queries = AiWorld.Of(World).Paths?.Navigation.Queries;
        if (queries is null) { return Invalid; }
        for (var r = radius; r > 48; r *= .5f)
        {
            for (var k = 0; k <= 8; k++)
            {
                var angle = (heading + (k + 1) / 2 * .125 * (k % 2 == 0 ? -1 : 1)) * 2 * Math.PI;
                var p = Snap(Position + new Vector3((float)Math.Cos(angle) * r, (float)-Math.Sin(angle) * r, 0), 10, 5);
                if (p == Invalid) { continue; }
                var cell = queries.Cell(p); var free = 0;
                for (var x = -1; x <= 1; x++)
                { for (var y = -1; y <= 1; y++) { if ((queries.Value(cell with { X = (short)(cell.X + x), Y = (short)(cell.Y + y) }) & 2) != 0) { free++; } } }
                if (free > 5) { return p; }
            }
        }
        return Invalid;
    }
}
