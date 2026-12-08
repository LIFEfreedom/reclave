using System.Numerics;
using Reclave.Formats.Navigation;

namespace Reclave.Engine.Server.Navigation;

public readonly record struct NavSearchNode(NavCell Cell, int Parent, int G, int H, int Flags, int ZFraction, int Vx, int Vy, int Vz);
public readonly record struct NavPoint(Vector3 Position, NavCell Cell, int Flags, int Sx = 1, int Sy = 0);

/// <summary>Результат с исходными флагами точек и стоимостью узла до сокращения частичного конца.</summary>
public sealed record NavPath(IReadOnlyList<NavPoint> Points, int Cost, int First)
{
    public static NavPath Empty => new([], 0, 0);
}

/// <summary>Инкрементальный BlockNav без переоткрытия; исправления Р15 включены всегда.</summary>
public sealed class GridSearch
{
    public const int Capacity = 4096;
    private readonly GridQueries _grid;
    private readonly NavSearchNode[] _pool;
    private readonly Dictionary<NavCell, int> _visited = [];
    private readonly NavigationHeap _heap;
    private NavCell _start;
    private NavCell _goal;
    private Vector3 _startPosition;
    private Vector3 _goalPosition;
    private int _r, _h, _standing, _found = -1, _last = -1;

    public GridSearch(GridQueries grid, int capacity = Capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _grid = grid;
        _pool = new NavSearchNode[capacity];
        _heap = new NavigationHeap(capacity, i => _pool[i].G + _pool[i].H);
    }
    public int Issued { get; private set; }
    public int Expanded { get; private set; }
    public int Status { get; private set; }
    public int OpenCount => _heap.Count;
    public IReadOnlyList<NavSearchNode> Nodes => new ArraySegment<NavSearchNode>(_pool, 0, Issued);

    /// <summary>0 — поиск начат; 3/4/5 — занята цель/старт вне/цель вне.</summary>
    public int Start(Vector3 from, Vector3 to, NavBody body)
    {
        Issued = Expanded = 0;
        _found = _last = -1;
        _heap.Clear(); _visited.Clear();
        _startPosition = from; _goalPosition = to;
        _start = _grid.RawCell(from); _goal = _grid.RawCell(to);
        _r = GridQueries.Radius(body.Width); _h = GridQueries.Height(body.SittingHeight); _standing = GridQueries.Height(body.StandingHeight);
        if (_grid.Outside(_start, _r, _h)) { return Status = 4; }
        if (_grid.Outside(_goal, _r, _h)) { return Status = 5; }
        if (!_grid.BoxFree(_goal, _r, _h)) { return Status = 3; }
        Status = _grid.BoxFree(_start, _r, _h) ? 6 : 2;
        var n = new NavSearchNode(_start, -1, 0, Heuristic(_start), _grid.Ground(_start, _r) ? 0 : 1, 0, 0, 0, 0);
        _pool[Issued++] = n; _visited[_start] = _last = 0; _heap.Push(0);
        return 0;
    }

    private static ReadOnlySpan<int> Directions => [-1, -1, -1, 0, -1, 1, 0, 1, 1, 1, 1, 0, 1, -1, 0, -1];
    private static int Length(int x, int y, int z) => (int)Math.Sqrt((float)(256.0 * ((double)x * x + (double)y * y + (double)z * z)));
    private int Heuristic(NavCell c) => Length(_goal.X - c.X, _goal.Y - c.Y, _goal.Z - c.Z) & 0xFFFF;

    private int Add(int parent, int dx, int dy, int dzq, int flags, int vx, int vy, int vz, int extra)
    {
        var p = _pool[parent];
        var zq = 4 * p.Cell.Z + p.ZFraction + dzq;
        var c = new NavCell(unchecked((short)(p.Cell.X + dx)), unchecked((short)(p.Cell.Y + dy)), unchecked((short)(zq >> 2)));
        if (_grid.Outside(c, _r, _h)) { return 5; }
        if (_visited.ContainsKey(c)) { return 3; }
        if (!_grid.BoxFree(c, _r, _h, -dx, -dy, p.Cell.Z - c.Z)) { return 4; }
        if (Issued == _pool.Length) { Status = 7; return 2; }
        var index = Issued++;
        _pool[index] = new(new(-12345, -12345, -12345), -1, 0, 0, 0, 0, vx, vy, vz);
        if (vz < -24) { return 1; }
        var cost = (int)MathF.Round((float)(Length(dx, dy, dzq / 4) * (double)0.45f), MidpointRounding.ToEven);
        if (vz < -8) { cost -= 8 * vz + 64; }
        var (ground, cliff) = _grid.GroundCliff(c, _r);
        if (ground)
        { cost = (int)(cost + 4.0 * (_r == 1 ? cliff : cliff * 9.0 / ((2 * _r + 1) * (2 * _r + 1)))); }
        else
        {
            flags |= 1;
            if (((p.Flags | flags) & 4) != 0) { flags |= 4; cost *= 3; }
        }
        _pool[index] = new(c, parent, (p.G + extra + cost) & 0xFFFF, Heuristic(c), flags & 15, zq & 3, vx, vy, vz);
        _heap.Push(index); _visited[c] = index;
        return 0;
    }
    private void Expand(int index)
    {
        var n = _pool[index]; var c = n.Cell;
        if ((n.Flags & 1) == 0)
        {
            for (var i = 0; i < Directions.Length; i += 2)
            {
                var dx = Directions[i]; var dy = Directions[i + 1];
                if (Add(index, dx, dy, 0, 0, 0, 0, 0, 0) != 4) { continue; }
                if (Add(index, dx, dy, 4, 0, 0, 0, 0, 0) != 4) { continue; }
                if (Add(index, dx, dy, 8, 2, 0, 0, 0, 0) != 4) { continue; }
                if (Add(index, dx, dy, 16, 2, 0, 0, 0, 16) != 4) { continue; }
                if (Add(index, dx, dy, 24, 2, 0, 0, 0, 32) != 4) { continue; }
                Add(index, dx, dy, 28, 2, 0, 0, 0, 64);
            }
            if ((_grid.Value(new(c.X, c.Y, c.Z - 1)) & 5) != 0)
            {
                for (var i = 0; i < Directions.Length; i += 2)
                {
                    var dx = Directions[i]; var dy = Directions[i + 1];
                    if ((_grid.Value(new(c.X - dx, c.Y - dy, c.Z - 1)) & 1) == 0
                        && (_grid.Value(new(c.X + dx, c.Y + dy, c.Z - 2)) & 1) != 0)
                    { Add(index, dx, dy, 4, 6, dx, dy, 4, 0); }
                }
            }
            return;
        }
        if (n.Vx == 0 && n.Vy == 0 && n.Vz >= -4)
        { Add(index, 0, 0, -4, 0, 0, 0, n.Vz - 4, 0); return; }
        for (var k = 0; k < 4; k++)
        {
            if (Add(index, n.Vx, n.Vy, n.Vz + 4 * k, 0, n.Vx, n.Vy, n.Vz - 1, 0) != 4) { return; }
            if (n.Vz >= -4 * (k + 1)) { Add(index, 0, 0, -4, 0, 0, 0, n.Vz - 4, 0); }
        }
    }

    public int Step(ref int budget, int maxTotal = -1)
    {
        if (_found >= 0) { return 0; }
        budget = Math.Max(2, budget);
        var index = _heap.Pop();
        if (index < 0) { return Status; }
        while (true)
        {
            var n = _pool[index];
            if (Math.Abs(n.Cell.X - _goal.X) <= 2 && Math.Abs(n.Cell.Y - _goal.Y) <= 2 && Math.Abs(n.Cell.Z - _goal.Z) <= 2)
            { _found = index; return 0; }
            Expand(index); budget--; Expanded++;
            if (maxTotal > 0 && Expanded > maxTotal) { return 6; }
            if (budget <= 0) { return 1; }
            _last = index; index = _heap.Pop();
            if (index < 0) { return Status; }
            if (Status == 2) { Status = 6; }
        }
    }

    /// <summary>Частичный конец выбирается без int16 усечений и без потери ближней вершины.</summary>
    public NavPath Result(bool partial = false)
    {
        if (_found >= 0) { return Build(_found, false); }
        if (!partial || Issued == 0) { return NavPath.Empty; }
        var candidate = _heap.Pop();
        if (candidate >= 0)
        {
            _heap.Push(candidate);
            if (_pool[candidate].Cell.DistanceSquared(_start) > 1024) { return Build(candidate, true); }
        }
        if (_last >= 0 && _pool[_last].Cell.DistanceSquared(_start) > 1024) { return Build(_last, true); }
        var best = long.MaxValue; var chosen = Issued - 1;
        for (var i = Issued - 1; i >= 0; i -= Issued / 128 + 1)
        {
            var n = _pool[i];
            if (n.Cell.X == -12345) { continue; }
            if (n.Cell.DistanceSquared(_start) > 1024) { return Build(i, true); }
            var distance = n.Cell.DistanceSquared(_goal);
            if (distance > 0 && distance < best) { best = distance; chosen = i; }
        }
        return Build(chosen, true);
    }

    private bool Crouch(NavCell c)
    {
        if (c.Z > _grid.Size.Z - _standing) { return true; }
        for (var x = c.X - _r; x <= c.X + _r; x++)
        for (var y = c.Y - _r; y <= c.Y + _r; y++)
        for (var z = c.Z + _h; z < c.Z + _standing; z++)
        {
            var v = _grid.Value(new(x, y, z));
            if ((v & 1) == 0 || (v & 8) != 0) { return true; }
        }
        return false;
    }
    private NavPath Build(int index, bool partial)
    {
        var cost = _pool[index].G;
        if (partial)
        { while ((_pool[index].Flags & 3) != 0 && _pool[index].Parent >= 0) { index = _pool[index].Parent; } }
        var sequence = new List<int>();
        for (var i = index; i >= 0; i = _pool[i].Parent) { sequence.Add(i); }
        sequence.Reverse();
        for (var i = sequence.Count - 2; i > 0; i--)
        {
            var flags = _pool[sequence[i]].Flags;
            if ((flags & 1) != 0 && (flags & 2) == 0 && (_pool[sequence[i - 1]].Flags & 1) == 0 && (_pool[sequence[i + 1]].Flags & 1) == 0)
            { sequence.RemoveAt(i); }
        }
        var points = new NavPoint[sequence.Count];
        var next = 0;
        for (var i = points.Length - 1; i >= 0; i--)
        {
            var n = _pool[sequence[i]];
            points[i] = new(_grid.Center(n.Cell), n.Cell, next | (Crouch(n.Cell) ? 4 : 0) | (n.Flags & 1));
            next = (n.Flags & 2) != 0 ? 2 : 0;
        }
        points[0] = points[0] with { Position = _startPosition };
        if (_found >= 0) { points[^1] = points[^1] with { Position = _goalPosition }; }
        Postprocess(points);
        var first = Array.FindIndex(points, p => (p.Flags & 0xF0783) != 0);
        return new(points, cost, first < 0 ? points.Length : first);
    }

    private static int Octant(NavPoint p) => (p.Sx, p.Sy) switch
    { (-1, -1) => 3, (-1, 0) => 4, (-1, 1) => 5, (0, -1) => 2, (0, 1) => 6, (1, -1) => 1, (1, 1) => 7, _ => 0 };
    private static void Postprocess(NavPoint[] points)
    {
        var n = points.Length;
        points[0] = points[0] with { Flags = points[0].Flags | 16 };
        for (var i = 0; i < n - 1; i++)
        {
            var sx = Math.Sign(points[i + 1].Cell.X - points[i].Cell.X); var sy = Math.Sign(points[i + 1].Cell.Y - points[i].Cell.Y);
            if ((sx | sy) == 0) { sx = i == 0 ? 1 : points[i - 1].Sx; sy = i == 0 ? 0 : points[i - 1].Sy; }
            points[i] = points[i] with { Sx = sx, Sy = sy };
        }
        if (n > 1) { points[^1] = points[^1] with { Flags = points[^1].Flags | 16, Sx = points[^2].Sx, Sy = points[^2].Sy }; }
        for (var i = 0; i < n; i++)
        {
            var flags = points[i].Flags;
            if (i > 0)
            {
                var d = (Octant(points[i]) - Octant(points[i - 1]) + 8) % 8;
                if (d > 1 && d != 7) { if (d <= 4) { flags |= 32; } if (d >= 4) { flags |= 64; } }
            }
            if (i > 0 && i < n - 1 && (((points[i - 1].Flags & 1) != 0 && (flags & 96) != 0)
                || ((flags & 2) != 0 && (flags & 96) != 0)
                || (points[i].Cell.X == points[i + 1].Cell.X && points[i].Cell.Y == points[i + 1].Cell.Y))) { flags |= 16; }
            points[i] = points[i] with { Flags = flags };
        }
        var changedDirection = false;
        bool Cut(int i, int k)
        {
            if (i == 0 || i == n - 1) { return false; }
            var p = points[i]; var anchor = points[k];
            if ((p.Flags & 1) != 0 && (points[i - 1].Flags & 3) != 0) { return true; }
            if (p.Flags != anchor.Flags || (p.Flags & 0x60072) != 0
                || ((points[i + 1].Flags & 4) != 0 && (p.Flags & 4) == 0)) { return false; }
            var same = p.Sx == anchor.Sx && p.Sy == anchor.Sy;
            if ((p.Flags & 0x91980) != 0) { return same; }
            if (i == k + 1) { changedDirection = false; }
            if (!same)
            {
                changedDirection = true;
                var a = Octant(p); var b = Octant(anchor);
                return ((a + 1) % 8 == b || a == (b + 1) % 8) && i - k <= 3;
            }
            return !changedDirection || i - k <= 3;
        }
        for (var k = 0; k < n - 1;)
        {
            var i = k + 1;
            while (Cut(i, k)) { points[i] = points[i] with { Flags = points[i].Flags | 8 }; i++; }
            k = i;
        }
    }
}
