using System.Numerics;
using Reclave.Engine.Server.Navigation;
using Reclave.Formats.Navigation;

namespace Reclave.Game.Server.Navigation;

public sealed record GridLegTrace(Vector3 From, Vector3 To, int Limit, int Code,
    IReadOnlyList<(int Code, int Left)> Slices, IReadOnlyList<NavSearchNode> Nodes, NavPath Path);
public sealed record GraphRunTrace(int From, int To, int Limit, int Instance, List<(int Code, int Hit, int Left)> Steps);

/// <summary>Запрос GC:1009C260, фазы 0–12. Update расходует только бюджет раскрытий.</summary>
public sealed class PathRequest : IDisposable
{
    private readonly PathfindingWorld _world;
    private readonly int _budget;
    private int _gridNumber, _graphNumber = -1;
    private Vector3 _gridFrom = new(float.MaxValue), _gridTo = new(float.MaxValue);
    private int[] _startCandidates = [], _goalCandidates = [];
    private int _startIndex, _goalIndex, _fallbackIndex, _connectionIndex, _goalNext;
    private readonly List<int> _fallbacks = [], _goals = [];
    private bool _startStraight, _goalStraight;
    private bool _disposed;
    private PathFollow? _follow;

    public PathRequest(PathfindingWorld world, int owner, NavBody? body = null, int budget = 128, byte priority = 0, bool partial = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(owner);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(budget);
        _world = world; Owner = owner; Body = body ?? NavBody.Standard; _budget = budget; Priority = priority; Partial = partial;
        world.Register(this);
    }
    public int Owner { get; }
    public NavBody Body { get; }
    public byte Priority { get; private set; }
    public bool Partial { get; private set; }
    public int State { get; private set; } = -1;
    public int Phase { get; private set; }
    public int StartNode { get; private set; } = -1;
    public int GoalNode { get; private set; } = -1;
    public bool Direct { get; private set; }
    public Vector3 Start { get; private set; }
    public Vector3 Goal { get; private set; }
    public NavPath GridPath { get; private set; } = NavPath.Empty;
    public int[] GraphPath { get; private set; } = [];
    public bool Capture { get; set; }
    public HashSet<int> Phases { get; } = [];
    public List<GridLegTrace> Legs { get; } = [];
    public List<GraphRunTrace> Runs { get; } = [];
    internal PathfindingWorld World => _world;
    internal int Budget => _budget;
    internal void WriteDiagnostics(BinaryWriter writer)
    {
        writer.Write(Owner); writer.Write(Priority); writer.Write(Partial); writer.Write(State); writer.Write(Phase);
        writer.Write(_gridNumber); writer.Write(_graphNumber); writer.Write(_budget); writer.Write(_disposed);
        writer.Write(StartNode); writer.Write(GoalNode); writer.Write(Direct); writer.Write(_startStraight); writer.Write(_goalStraight);
        writer.Write(_startIndex); writer.Write(_goalIndex); writer.Write(_fallbackIndex); writer.Write(_connectionIndex); writer.Write(_goalNext);
        foreach (var point in new[] { Start, Goal, _gridFrom, _gridTo }) { AI.AiCore.WritePoint(writer, point); }
        foreach (var values in new IEnumerable<int>[] { _startCandidates, _goalCandidates, _fallbacks, _goals, GraphPath })
        { var array = values.ToArray(); writer.Write(array.Length); foreach (var value in array) { writer.Write(value); } }
        WritePath(writer, GridPath);
    }
    internal static void WritePath(BinaryWriter writer, NavPath path)
    {
        writer.Write(path.Cost); writer.Write(path.First); writer.Write(path.Points.Count);
        foreach (var point in path.Points)
        {
            AI.AiCore.WritePoint(writer, point.Position); writer.Write(point.Cell.X); writer.Write(point.Cell.Y); writer.Write(point.Cell.Z);
            writer.Write(point.Flags); writer.Write(point.Sx); writer.Write(point.Sy);
        }
    }
    private NavigationWorld Nav => _world.Navigation;
    private GraphSearch Graph => Nav.Graph!;
    private GridQueries Queries => Nav.Queries;
    private Vector3 NodeCenter(int node) => Queries.Center(Graph.NodeCell(node));
    private bool Straight(Vector3 a, Vector3 b) => Queries.Straight(a, b, Body, out _);
    private int AtPhase(int phase) { Phase = phase; Phases.Add(phase); return phase; }

    public int New(Vector3 start, Vector3 goal, byte? priority = null, bool? partial = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ClearFollow();
        Release(); Start = start; Goal = goal; Priority = priority ?? Priority; Partial = partial ?? Partial;
        State = -1; Phase = 0; StartNode = GoalNode = -1; Direct = _startStraight = _goalStraight = false;
        _startCandidates = _goalCandidates = []; _startIndex = _goalIndex = _fallbackIndex = _connectionIndex = _goalNext = 0;
        _fallbacks.Clear(); _goals.Clear(); Phases.Clear(); Legs.Clear(); Runs.Clear(); GridPath = NavPath.Empty; GraphPath = [];
        return Update();
    }
    internal void PlaceLost(bool graph)
    {
        if (!graph) { _follow?.LoseLazy(); }
        if (graph ? _graphNumber != -1 : _gridNumber != 0) { Release(graph ? 2 : 1); }
    }
    public void Release(int kinds = 3)
    {
        if ((kinds & 2) != 0)
        { GraphIfPresentRelease(); _graphNumber = -1; _world.GraphPlaces.Release(Owner, Nav.Tick); }
        if ((kinds & 1) != 0)
        { Nav.ReleaseGrid(_gridNumber, Nav.Tick); _gridNumber = 0; _world.GridPlaces.Release(Owner, Nav.Tick); _gridFrom = _gridTo = new(float.MaxValue); }
    }
    private void GraphIfPresentRelease() { if (_graphNumber != -1) { Nav.Graph?.Release(_graphNumber, Nav.Tick); } }
    public void Dispose()
    { if (!_disposed) { ClearFollow(); Release(); _world.Unregister(this); _disposed = true; } }
    private void ClearFollow() { _follow?.Clear(); _follow = null; }
    private int StartGrid(Vector3 from, Vector3 to)
    {
        Release(1);
        if (!_world.GridPlaces.Request(Owner, Priority, Nav.Tick)) { return 0; }
        var n = Nav.StartGrid(from, to, Body, Owner, Nav.Tick);
        if (n == 0)
        { _world.CollectGrid(); n = Nav.StartGrid(from, to, Body, Owner); if (n == 0) { Release(1); } }
        return n;
    }
    private int TakeGraph(int from, int to, IReadOnlyList<int> fallback, int limit)
    {
        Release(2);
        if (!_world.GraphPlaces.Request(Owner, Priority, Nav.Tick)) { return -1; }
        var n = Graph.Start(from, to, fallback, Owner, limit, Nav.Tick);
        if (Capture) { Runs.Add(new(from, to, limit, n, [])); }
        if (n == -1)
        { _world.CollectGraph(); n = Graph.Start(from, to, fallback, Owner, limit); if (n == -1) { Release(2); } }
        return n;
    }
    private int GridLeg(Vector3 from, Vector3 to, ref int budget, bool save, bool partial, int limit)
    {
        if (from == new Vector3(float.MaxValue) || to == new Vector3(float.MaxValue) || budget <= 0)
        { Release(1); return 4; }
        if (_gridNumber == 0 || from != _gridFrom || to != _gridTo)
        {
            _gridNumber = StartGrid(from, to);
            if (_gridNumber == 0) { Release(1); return 2; }
            _gridFrom = from; _gridTo = to;
        }
        var slices = Capture ? new List<(int, int)>() : null;
        var code = 1;
        while (budget > 0)
        {
            var amount = Math.Min(budget, 8); var left = amount;
            code = Nav.StepGrid(_gridNumber, ref left, limit); budget += left - amount;
            slices?.Add((code, left)); if (code != 1) { break; }
        }
        if (code == 1) { return 1; }
        var resultCode = code == 0 ? 3 : code is 6 or 7 ? 0 : code is -2 or -1 ? 2 : 4;
        if (save && (code == 0 || (partial && code is 6 or 7))) { GridPath = Nav.GridResult(_gridNumber, partial); }
        if (Capture && resultCode != 2)
        {
            Legs.Add(new(from, to, limit, resultCode, slices!, Nav.GridNodes(_gridNumber).ToArray(),
                save && (code == 0 || (partial && code is 6 or 7)) ? GridPath : NavPath.Empty));
        }
        Release(1); return resultCode;
    }
    private int GraphStep(ref int budget, out int hit)
    {
        var code = Graph.Step(_graphNumber, ref budget, out hit, true);
        if (Capture && Runs.Count > 0) { Runs[^1].Steps.Add((code, hit, budget)); }
        return code;
    }
    private static int Distance(Vector3 a, Vector3 b)
    {
        var x = (double)a.X - b.X; var y = (double)a.Y - b.Y; var z = (double)a.Z - b.Z;
        return unchecked((int)(long)(x * x + y * y + 2 * z * z));
    }
    public int Update()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (State == 4) { return 4; }
        var budget = _budget;
        if (State != 1)
        {
            State = 1; var distance = Distance(Start, Goal);
            if (distance < 768 * 768 && Straight(Start, Goal)) { Direct = true; return State = 3; }
            return Nav.Graph is not null && distance >= 256 * 256 && Body.Width <= 24 && Body.SittingHeight <= 32
                ? Phase0(ref budget) : Phase12(ref budget);
        }
        return Phase switch
        {
            0 => Phase0(ref budget), 1 => Phase1(ref budget), 2 => Phase2(ref budget), 3 => Phase3(ref budget),
            4 => Phase4(ref budget), 5 => Phase5(ref budget), 6 => Phase6(ref budget), 7 => Phase7(ref budget),
            8 => Phase8(ref budget), 9 => Phase9(ref budget), 10 => Connections(false, ref budget),
            11 => Connections(true, ref budget), 12 => Phase12(ref budget), _ => 4,
        };
    }
    private int Phase0(ref int budget)
    {
        AtPhase(0); _startCandidates = Graph.Near(Queries.Cell(Start)); _startIndex = 0;
        return _startCandidates.Length > 0 ? Phase1(ref budget) : Phase12(ref budget);
    }
    private int Phase1(ref int budget)
    {
        AtPhase(1);
        for (var i = _startIndex; i < _startCandidates.Length; i++)
        {
            var node = _startCandidates[i];
            if (!Straight(Start, NodeCenter(node))) { continue; }
            StartNode = node; _startCandidates[i] = -1; _startIndex = i + 1; _startStraight = true; GridPath = NavPath.Empty;
            return GoalNode == -1 ? Phase3(ref budget) : Phase6(ref budget);
        }
        return Phase2(ref budget);
    }
    private int Phase2(ref int budget)
    {
        AtPhase(2);
        for (var i = 0; i < _startCandidates.Length; i++)
        {
            var node = _startCandidates[i]; if (node == -1) { continue; }
            // Р15 / №4: начальная нога ищется от старта запроса.
            var code = GridLeg(Start, NodeCenter(node), ref budget, true, false, 4 * Graph.Graph.Step);
            if (code == 3)
            {
                StartNode = node; _startCandidates[i] = -1; _startStraight = false;
                return GoalNode == -1 ? Phase3(ref budget) : Phase6(ref budget);
            }
            if (code is 1 or 2) { State = 1; return code; }
            _startCandidates[i] = -1;
            if (budget <= 0) { return State = 1; }
        }
        return Phase12(ref budget);
    }
    private int Phase3(ref int budget)
    {
        AtPhase(3); _goalCandidates = Graph.Near(Queries.Cell(Goal)); _goalIndex = 0;
        return _goalCandidates.Length > 0 ? Phase4(ref budget) : Phase12(ref budget);
    }
    private int Phase4(ref int budget)
    {
        AtPhase(4);
        for (var i = _goalIndex; i < _goalCandidates.Length; i++)
        {
            var node = _goalCandidates[i];
            if (!Straight(NodeCenter(node), Goal)) { continue; }
            GoalNode = node; _goals.Add(node); _goalIndex = i + 1; _goalCandidates[i] = -1; _goalStraight = true;
            return Phase6(ref budget);
        }
        return Phase5(ref budget);
    }
    private int Phase5(ref int budget)
    {
        AtPhase(5);
        for (var i = 0; i < _goalCandidates.Length; i++)
        {
            var node = _goalCandidates[i]; if (node == -1) { continue; }
            var code = GridLeg(NodeCenter(node), Goal, ref budget, false, false, Graph.Graph.Step * Graph.Graph.Step / 2);
            if (code == 3) { GoalNode = node; _goals.Add(node); _goalCandidates[i] = -1; _goalStraight = false; return Phase6(ref budget); }
            if (code is 1 or 2) { State = 1; return code; }
            _goalCandidates[i] = -1; if (budget <= 0) { return State = 1; }
        }
        _goalCandidates = [];
        if (_goals.Count > 0) { _goalNext = _goals.Count; return Phase9(ref budget); }
        return Phase12(ref budget);
    }
    private int Phase6(ref int budget)
    {
        if (Phase != 6) { if (_graphNumber != -1) { Release(2); } }
        AtPhase(6);
        if (_graphNumber == -1)
        {
            _graphNumber = TakeGraph(StartNode, GoalNode, _goalCandidates, -1); _fallbacks.Clear();
            if (_graphNumber == -1) { State = 1; return 2; }
        }
        while (budget > 0)
        {
            var code = GraphStep(ref budget, out var hit);
            if (code == -1) { Release(); State = 1; return 2; }
            if (code == 1) { GraphPath = Graph.Result(_graphNumber)!; State = 3; Release(); return 3; }
            if (code == 2) { _fallbacks.Add(hit); continue; }
            if (code == 3) { continue; }
            if (_fallbacks.Count > 0) { _fallbackIndex = 0; return _goalStraight ? Phase7(ref budget) : Phase8(ref budget); }
            if (Partial) { GraphPath = Graph.Result(_graphNumber, true) ?? GraphPath; }
            Release(); return Phase9(ref budget);
        }
        return State = 1;
    }
    private int Phase7(ref int budget)
    {
        AtPhase(7);
        for (var i = _fallbackIndex; i < _fallbacks.Count; i++)
        {
            var node = _fallbacks[i];
            if (!Straight(NodeCenter(node), Goal)) { continue; }
            if (Graph.PathTo(_graphNumber, node) is { } path) { GraphPath = path; State = 3; Release(); return 3; }
            _fallbacks[i] = -1;
        }
        return Phase8(ref budget);
    }
    private int ExhaustedFallbacks(ref int budget)
    {
        if (Partial) { GraphPath = Graph.Result(_graphNumber, true) ?? GraphPath; }
        Release(); return Phase9(ref budget);
    }
    private int Phase8(ref int budget)
    {
        AtPhase(8);
        for (var i = 0; i < _fallbacks.Count; i++)
        {
            if (budget <= 0) { return ExhaustedFallbacks(ref budget); }
            var node = _fallbacks[i]; if (node == -1) { continue; }
            var code = GridLeg(NodeCenter(node), Goal, ref budget, false, false, 4 * Graph.Graph.Step);
            if (code == 3)
            {
                if (Graph.PathTo(_graphNumber, node) is { } path) { GraphPath = path; State = 3; Release(); return 3; }
                _fallbacks[i] = -1; continue;
            }
            if (code is 1 or 2) { State = 1; return code; }
            var goal = Array.IndexOf(_goalCandidates, node); if (goal >= 0) { _goalCandidates[goal] = -1; }
            _fallbacks[i] = -1;
        }
        return ExhaustedFallbacks(ref budget);
    }
    private int Phase9(ref int budget)
    {
        AtPhase(9);
        if (_goalCandidates.Length > 0) { return Connections(true, ref budget); }
        if (_goals.Count == 0) { return Phase12(ref budget); }
        if (_goalNext >= _goals.Count) { _goalNext = 0; GoalNode = _goals[0]; return Connections(false, ref budget); }
        GoalNode = _goals[_goalNext++]; return Phase6(ref budget);
    }
    private static void MarkHit(int[] candidates, int hit)
    {
        if (candidates.Length == 0 || candidates[0] <= 0) { return; }
        var j = 0;
        while (hit != candidates[j])
        {
            j++;
            if (j >= candidates.Length) { throw new InvalidDataException("Запасная цель отсутствует в кандидатах."); }
            if (j >= candidates[j]) { return; }
        }
        candidates[j] = -1;
    }
    private int Connections(bool goal, ref int budget)
    {
        if (!goal && Phase != 10) { Release(2); }
        AtPhase(goal ? 11 : 10);
        var candidates = goal ? _goalCandidates : _startCandidates;
        int Next(ref int left)
        {
            _connectionIndex = 0;
            return goal ? (_goalStraight ? Phase4(ref left) : Phase5(ref left)) : (_startStraight ? Phase1(ref left) : Phase2(ref left));
        }
        while (true)
        {
            while (_connectionIndex < candidates.Length && candidates[_connectionIndex] == -1) { _connectionIndex++; }
            if (_connectionIndex >= candidates.Length) { return Next(ref budget); }
            if (_graphNumber == -1)
            {
                _graphNumber = TakeGraph(goal ? GoalNode : StartNode, candidates[_connectionIndex], candidates, 4 * Graph.Graph.Step);
                if (_graphNumber == -1) { return Next(ref budget); }
            }
            while (true)
            {
                if (budget <= 0) { return State = 1; }
                var code = GraphStep(ref budget, out var hit);
                if (code == 1) { candidates[_connectionIndex] = -1; Release(2); _connectionIndex++; break; }
                if (code == 2) { MarkHit(candidates, hit); continue; }
                if (code == 3) { continue; }
                _connectionIndex++; break;
            }
        }
    }
    private int Phase12(ref int budget)
    { AtPhase(12); return State = GridLeg(Start, Goal, ref budget, true, Partial, -1); }

    /// <summary>Передаёт путь в активное следование этого запроса; прежнее следование очищается.</summary>
    public PathFollow Follow()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ClearFollow();
        var follow = new PathFollow();
        if (State == 3)
        {
            if (Direct) { follow.Setup(this, Goal, [], NavPath.Empty, true); }
            else if (Phase == 12) { follow.Setup(this, Goal, [], GridPath, false); }
            else { follow.Setup(this, Goal, GraphPath, GridPath, _startStraight); }
        }
        else if (Partial)
        {
            if (Phase == 12)
            { if (GridPath.Points.Count > 0) { follow.Setup(this, GridPath.Points[^1].Position, [], GridPath, false); } }
            else
            {
                if (GraphPath.Length == 0 && Phase == 6 && _graphNumber != -1) { GraphPath = Graph.Result(_graphNumber, true) ?? []; }
                if (GraphPath.Length > 0) { follow.Setup(this, NodeCenter(GraphPath[^1]), GraphPath, GridPath, _startStraight); }
                else if (Nav.Graph is not null && Graph.NodeCell(StartNode) != new NavCell(-1, -1, -1))
                {
                    if (_startStraight) { follow.Setup(this, NodeCenter(StartNode), [], NavPath.Empty, true); }
                    else if (GridPath.Points.Count > 0) { follow.Setup(this, NodeCenter(StartNode), [], GridPath, false); }
                }
            }
        }
        _follow = follow;
        return follow;
    }
    internal int StartLazy(Vector3 from, Vector3 to)
    {
        if (_disposed) { return 0; }
        if (!_world.GridPlaces.Request(Owner, Priority, Nav.Tick)) { return 0; }
        var n = Nav.StartGrid(from, to, Body, Owner, Nav.Tick);
        if (n == 0)
        { _world.CollectGrid(); n = Nav.StartGrid(from, to, Body, Owner); if (n == 0) { Release(1); } }
        return n;
    }
    internal bool OwnsLazy(int number) => !_disposed && Nav.GridUser(number) == Owner;
    internal void ReleaseLazy(int number)
    {
        if (!OwnsLazy(number)) { return; }
        Nav.ReleaseGrid(number, Nav.Tick); _world.GridPlaces.Release(Owner, Nav.Tick); _gridFrom = _gridTo = new(float.MaxValue);
    }
}
