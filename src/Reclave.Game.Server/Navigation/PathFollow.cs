using System.Numerics;
using Reclave.Engine.Server.Navigation;

namespace Reclave.Game.Server.Navigation;

public readonly record struct NextPathPoint(int Code, int Flags, bool Arrival, Vector3 Position);

/// <summary>Ленивые участки графа и точки GC:1009A570. Движение остаётся задачей World.Physics.</summary>
public sealed class PathFollow : IDisposable
{
    private PathRequest? _request;
    private Vector3 _goal = new(float.MaxValue), _currentEnd = new(float.MaxValue), _nextEnd = new(float.MaxValue);
    private int[] _graph = [];
    private NavPath _leg = NavPath.Empty, _nextLeg = NavPath.Empty;
    private int _legNumber, _legCode = -1, _pointCode, _crouch;
    private bool _straight, _nextStraight, _cut;
    private NavPoint _scratch;
    public int GraphIndex { get; private set; } = -1;
    public int PointIndex { get; private set; } = -1;
    public bool HasLazySearch => _legNumber != 0 && _request is not null;
    internal bool HasPath => _request is not null;
    internal void WriteDiagnostics(BinaryWriter writer)
    {
        writer.Write(GraphIndex); writer.Write(PointIndex); writer.Write(_legNumber); writer.Write(_legCode);
        writer.Write(_pointCode); writer.Write(_crouch); writer.Write(_straight); writer.Write(_nextStraight); writer.Write(_cut);
        foreach (var point in new[] { _goal, _currentEnd, _nextEnd, _scratch.Position }) { AI.AiCore.WritePoint(writer, point); }
        writer.Write(_scratch.Cell.X); writer.Write(_scratch.Cell.Y); writer.Write(_scratch.Cell.Z);
        writer.Write(_scratch.Flags); writer.Write(_scratch.Sx); writer.Write(_scratch.Sy);
        writer.Write(_graph.Length); foreach (var node in _graph) { writer.Write(node); }
        PathRequest.WritePath(writer, _leg); PathRequest.WritePath(writer, _nextLeg);
    }

    internal void Setup(PathRequest request, Vector3 goal, int[] graph, NavPath path, bool straight)
    { Clear(); _request = request; _goal = goal; _graph = graph.ToArray(); _straight = straight; if (!straight) { _leg = Copy(path); } }
    private static NavPath Copy(NavPath path) => new(path.Points.ToArray(), path.Cost, path.First);
    public void Clear()
    {
        if (_request is not null && _legNumber != 0) { _request.ReleaseLazy(_legNumber); }
        _request = null; _legNumber = 0; _goal = _currentEnd = _nextEnd = new(float.MaxValue);
        _graph = []; _leg = _nextLeg = NavPath.Empty; _straight = _nextStraight = _cut = false;
        GraphIndex = PointIndex = -1; _legCode = -1; _pointCode = _crouch = 0;
    }
    public void Dispose() => Clear();
    internal void LoseLazy()
    {
        if (_legNumber == 0) { return; }
        _request?.ReleaseLazy(_legNumber);
        _legNumber = 0; _legCode = 8;
    }
    private NavPoint At(NavPath path, int index)
    { if ((uint)index < path.Points.Count) { _scratch = path.Points[index]; } return _scratch; }
    private static double Distance(Vector3 a, Vector3 b)
    { var x = (double)a.X - b.X; var y = (double)a.Y - b.Y; var z = (double)a.Z - b.Z; return x * x + y * y + z * z; }
    private static double TolerantDistance(Vector3 a, Vector3 b)
    { var x = (double)(a.X - b.X); var y = (double)(a.Y - b.Y); var z = Math.Max(0, Math.Abs((double)(a.Z - b.Z)) - 8); return x * x + y * y + z * z; }
    private static Vector3 Normal(Vector3 p)
    {
        var length = Math.Sqrt((double)p.X * p.X + (double)p.Y * p.Y + (double)p.Z * p.Z);
        return length == 0 ? Vector3.Zero : new((float)(p.X / length), (float)(p.Y / length), (float)(p.Z / length));
    }
    private static Vector3 Scale(Vector3 p, double scale) => new((float)(p.X * scale), (float)(p.Y * scale), (float)(p.Z * scale));
    private bool Straight(Vector3 a, Vector3 b) => _request!.World.Navigation.Queries.Straight(a, b, _request.Body, out _);
    private Vector3 Center(int node) => _request!.World.Navigation.Queries.Center(_request.World.Navigation.Graph!.NodeCell(node));

    public NextPathPoint Next(Vector3 current, float radiusCells = 16)
    {
        _scratch = new(Vector3.Zero, default, 0, 0, 0);
        if (_request is null || current == new Vector3(float.MaxValue)) { return new(0, 0, false, new(float.MaxValue)); }
        // Номер мог быть переиспользован сборщиком без уведомления следования.
        if (_legNumber != 0 && !_request.OwnsLazy(_legNumber)) { LoseLazy(); }
        var distance = TolerantDistance(current, _goal);
        if (distance < 64) { _pointCode = _crouch = 0; return new(distance < 16 ? 4 : 3, 0, true, _goal); }
        if (_straight && _graph.Length == 0) { ArrivalBit(current, _goal - current); _pointCode = 0; return new(0, _crouch, false, _goal); }
        var nav = _request.World.Navigation;
        var cell = nav.Queries.Cell(current);
        if (PointIndex == -1) { PointIndex = 0; }
        if (_graph.Length == 0) { return FollowLeg(current); }
        if (GraphIndex == -1) { GraphIndex = 0; _currentEnd = Center(_graph[0]); _nextEnd = new(float.MaxValue); }
        if (!_cut && GraphIndex < _graph.Length && nav.Graph!.NodeCell(_graph[GraphIndex]).DistanceSquared(cell) < (double)radiusCells * radiusCells)
        {
            GraphIndex++; _cut = false; _nextLeg = NavPath.Empty; _nextStraight = false;
            _nextEnd = GraphIndex >= _graph.Length ? _goal : Center(_graph[GraphIndex]);
            if (Straight(current, _nextEnd)) { _currentEnd = _nextEnd; _straight = true; }
            else if (Straight(_currentEnd, _nextEnd)) { _nextStraight = true; }
            else { _legCode = 8; }
        }
        if (_legCode == 8) { _legNumber = _request.StartLazy(_currentEnd, _nextEnd); _legCode = _legNumber != 0 ? 1 : 8; }
        if (_legNumber == 0) { return GraphWaypoint(current); }
        var budget = _request.Budget; var code = 1;
        while (budget > 0)
        {
            var amount = Math.Min(budget, 8); var left = amount; code = nav.StepGrid(_legNumber, ref left); budget += left - amount;
            if (code != 1) { break; }
        }
        _legCode = code;
        if (code == 0)
        {
            _nextLeg = nav.GridResult(_legNumber); _request.ReleaseLazy(_legNumber); _legNumber = 0;
            if (_nextLeg.Cost != 0) { nav.Graph!.SetCost(PreviousNode(), CurrentNode(), _nextLeg.Cost); }
            _legCode = -1; return GraphWaypoint(current);
        }
        if (code == 1) { return GraphWaypoint(current); }
        if (code is 8 or 9) { _legCode = 8; return GraphWaypoint(current); }
        nav.Graph!.Disable(PreviousNode(), CurrentNode()); var saved = _currentEnd; Clear(); return new(5, 0, false, saved);
    }
    private int PreviousNode() => GraphIndex > 0 && GraphIndex - 1 < _graph.Length ? _graph[GraphIndex - 1] : -1;
    private int CurrentNode() => (uint)GraphIndex < _graph.Length ? _graph[GraphIndex] : -1;
    private void ShiftLeg()
    {
        if (_nextLeg.Points.Count > 0) { PointIndex = 0; _leg = Copy(_nextLeg); }
        _nextLeg = NavPath.Empty; _currentEnd = _nextEnd; _nextEnd = new(float.MaxValue); _straight = _nextStraight;
        _nextStraight = _cut = false;
    }
    private NextPathPoint GraphWaypoint(Vector3 current)
    {
        if (!_cut && (_nextStraight || _nextLeg.Points.Count > 0))
        {
            if (!_straight && PointIndex >= _leg.Points.Count - 1) { _cut = true; _currentEnd = current; }
            else if (_straight || (At(_leg, PointIndex).Flags & 3) == 0) { CornerCut(current); }
        }
        if (_cut && TolerantDistance(current, _currentEnd) < 64) { ShiftLeg(); }
        return Waypoint(current);
    }
    private void CornerCut(Vector3 current)
    {
        if (_nextStraight)
        {
            var projection = _currentEnd + Scale(Normal(_nextEnd - _currentEnd), Math.Sqrt(Distance(current, _currentEnd)));
            if (Straight(current, projection)) { _currentEnd = projection; _cut = true; }
        }
        else
        {
            var index = Math.Max(0, Math.Min((int)(Math.Sqrt(Distance(current, _currentEnd)) / 8 - 1), _nextLeg.First - 2));
            var point = At(_nextLeg, index).Position;
            if (Straight(current, point)) { _currentEnd = point; _cut = true; }
        }
    }
    private NextPathPoint Waypoint(Vector3 current)
    {
        if (_cut) { ArrivalBit(current, _currentEnd - current); _pointCode = 0; return new(0, _crouch, false, _currentEnd); }
        if (TolerantDistance(current, _currentEnd) < 64)
        {
            if (!_nextStraight && _nextLeg.Points.Count == 0)
            { _pointCode = _crouch = 0; if (_legCode == -1) { _legCode = 8; } return new(5, 0, false, _currentEnd); }
            ShiftLeg();
        }
        if (_straight) { ArrivalBit(current, _currentEnd - current); _pointCode = 0; return new(0, _crouch, false, _currentEnd); }
        return FollowLeg(current);
    }
    private bool Contains(int index, Vector3 current)
    {
        if ((uint)index >= _leg.Points.Count) { return false; }
        var p = _leg.Points[index].Position; var x = (double)current.X - p.X; var y = (double)current.Y - p.Y;
        var z = Math.Max(0, Math.Abs((double)current.Z - p.Z) - 8); return Math.Sqrt(x * x + y * y + z * z) <= 8;
    }
    private NextPathPoint FollowLeg(Vector3 current)
    {
        if (_leg.Points.Count == 0) { Clear(); return new(5, 0, false, new(float.MaxValue)); }
        if (Contains(PointIndex, current)) { return Advance(); }
        for (var i = PointIndex + 1; i < _leg.Points.Count; i++)
        { if (Contains(i, current)) { PointIndex = i; return Advance(); } }
        if ((_leg.Points[PointIndex].Flags & 2) == 0 || Distance(current, _leg.Points[PointIndex].Position) >= 256) { return LegPoint(); }
        _pointCode = 2; PointIndex++; SkipIntermediate();
        if ((uint)PointIndex < _leg.Points.Count)
        {
            while (PointIndex < _leg.Points.Count)
            {
                var flags = _leg.Points[PointIndex].Flags;
                if ((flags & 4) != 0) { _crouch |= 1; }
                if ((flags & 1) == 0) { break; }
                PointIndex++;
            }
            if (PointIndex == _leg.Points.Count) { PointIndex--; }
        }
        return LegPoint();
    }
    private void SkipIntermediate()
    { while (PointIndex < _leg.Points.Count && (_leg.Points[PointIndex].Flags & 8) != 0) { PointIndex++; } }
    private NextPathPoint Advance()
    {
        var flags = _leg.Points[PointIndex].Flags;
        var next = PointIndex + 1 < _leg.Points.Count ? _leg.Points[PointIndex + 1].Flags : 0;
        _crouch = ((flags | next) & 4) != 0 ? 1 : 0;
        if (PointIndex == _leg.Points.Count - 1) { Clear(); return new(4, 0, false, new(float.MaxValue)); }
        _pointCode = (flags & 2) != 0 ? 2 : flags & 1; PointIndex++; SkipIntermediate();
        if ((At(_leg, PointIndex).Flags & 16) != 0) { _pointCode = 3; }
        return LegPoint();
    }
    private NextPathPoint LegPoint()
    {
        var result = new NextPathPoint(_pointCode, _crouch & 1, false, At(_leg, PointIndex).Position);
        if (_pointCode == 2) { _pointCode = 1; }
        return result;
    }
    private void ArrivalBit(Vector3 current, Vector3 direction)
    {
        var req = _request!; var grid = req.World.Navigation.Queries;
        var probe = current + Scale(Normal(direction), 8);
        var a = grid.Cell(current); var b = grid.Cell(probe);
        if (a.X == b.X && a.Y == b.Y) { _crouch = 0; return; }
        var buffer = b with { Z = unchecked((short)(b.Z + GridQueries.Height(req.Body.SittingHeight))) };
        _crouch = grid.BoxFreeUnits(buffer, req.Body.Width, req.Body.SittingHeight,
            unchecked((short)(a.X - b.X)), unchecked((short)(a.Y - b.Y)), unchecked((short)(a.Z - b.Z))) ? 0 : 1;
    }
}
