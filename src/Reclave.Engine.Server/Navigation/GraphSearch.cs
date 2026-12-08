using Reclave.Formats.Navigation;

namespace Reclave.Engine.Server.Navigation;

public readonly record struct GraphSearchNode(int Node, int Parent, int G, int H);

/// <summary>Граф и два экземпляра A* на мир; изменяемые рёбра не разделяются между мирами.</summary>
public sealed class GraphSearch
{
    private readonly Dictionary<int, List<int>> _buckets = [];
    private readonly int _multX, _multZ, _bucketCount;
    private readonly byte[] _states;
    private readonly Instance[] _instances;

    public GraphSearch(NavigationGraph graph, NavCell gridSize)
    {
        Graph = graph;
        var s = graph.Step;
        var nx = (gridSize.X + s - 1) / s; var ny = (gridSize.Y + s - 1) / s; var nz = (gridSize.Z + 5 * s - 1) / (5 * s);
        _multX = (ushort)(ny * nz); _multZ = (ushort)nz; _bucketCount = nx * ny * nz;
        for (var i = graph.Nodes.Count - 1; i >= 0; i--)
        {
            var key = Bucket(graph.Nodes[i].Cell);
            if (key < 0) { continue; }
            if (!_buckets.TryGetValue(key, out var bucket)) { _buckets[key] = bucket = []; }
            bucket.Add(i);
        }
        _states = [.. graph.Edges.Select(e => (byte)((e.Cost << 2) | 3))];
        _instances = [new Instance(this), new Instance(this)];
    }
    public NavigationGraph Graph { get; }
    public IReadOnlyList<byte> EdgeStates => _states;
    public NavCell NodeCell(int node) => (uint)node < Graph.Nodes.Count ? Graph.Nodes[node].Cell : new(-1, -1, -1);
    private int Bucket(NavCell c)
    {
        var b = unchecked((short)(_multX * (c.X / Graph.Step) + _multZ * (c.Y / Graph.Step) + c.Z / (5 * Graph.Step)));
        return b < 0 || b >= _bucketCount ? -1 : b;
    }
    public int[] Near(NavCell cell)
    {
        var found = new List<int>(); var distances = new List<long>(); var s = Graph.Step;
        for (var x = -s; x <= s; x += s)
        for (var y = -s; y <= s; y += s)
        for (var z = -s; z <= s; z += s)
        {
            var key = Bucket(new(unchecked((short)(cell.X + x)), unchecked((short)(cell.Y + y)), unchecked((short)(cell.Z + z))));
            if (!_buckets.TryGetValue(key, out var bucket)) { continue; }
            foreach (var node in bucket)
            {
                var distance = cell.DistanceSquared(NodeCell(node));
                if (distance <= (long)s * s && !found.Contains(node)) { found.Add(node); distances.Add(distance); }
            }
        }
        Sort(found, distances, 0, found.Count - 1);
        return [.. found];
    }
    private static void Sort(List<int> nodes, List<long> distances, int lo, int hi)
    {
        while (lo < hi)
        {
            // Исходный pivot — абсолютный индекс, включая рекурсивную правую часть.
            var pivot = distances[(hi - lo) / 2]; var i = lo; var j = hi;
            while (true)
            {
                while (i < hi && distances[i] < pivot) { i++; }
                while (j > lo && distances[j] > pivot) { j--; }
                if (i > j) { break; }
                (nodes[i], nodes[j]) = (nodes[j], nodes[i]); (distances[i], distances[j]) = (distances[j], distances[i]);
                i++; j--; if (i > j) { break; }
            }
            if (lo < j) { Sort(nodes, distances, lo, j); }
            if (i >= hi) { break; }
            lo = i;
        }
    }
    public int Start(int from, int to, IReadOnlyList<int>? fallback = null, int user = 0, int limit = -1, int id = -1)
    {
        if ((uint)from >= Graph.Nodes.Count || (uint)to >= Graph.Nodes.Count) { return -1; }
        for (var i = 0; i < _instances.Length; i++)
        {
            var instance = _instances[i];
            if (!instance.Busy && (id == -1 || instance.LastId == -1 || instance.LastId != id))
            { instance.Start(from, to, fallback ?? [], user, limit); return i; }
        }
        return -1;
    }
    public int Step(int index, ref int budget, out int fallback, bool wantFallback = false)
    {
        fallback = -1;
        return (uint)index < _instances.Length && _instances[index].Busy
            ? _instances[index].Step(ref budget, out fallback, wantFallback) : -1;
    }
    public IReadOnlyList<GraphSearchNode> Nodes(int index) => _instances[index].Pool;
    public int State(int index) => _instances[index].State;
    public int ResultIndex(int index) => _instances[index].ResultIndex;
    public int User(int index) => (uint)index < _instances.Length && _instances[index].Busy ? _instances[index].User : 0;
    public bool IsBusy(int index) => (uint)index < _instances.Length && _instances[index].Busy;
    public int[]? PathTo(int index, int node) => (uint)index < _instances.Length && _instances[index].Busy ? _instances[index].PathTo(node) : null;
    public int[]? Result(int index, bool partial = false) => (uint)index < _instances.Length && _instances[index].Busy ? _instances[index].Result(partial) : null;
    public void Release(int index, int id)
    {
        if ((uint)index < _instances.Length) { _instances[index].Release(id); }
    }
    public void Disable(int from, int to) => ChangeEdge(from, to, null);
    public void SetCost(int from, int to, int cost) => ChangeEdge(from, to, cost);
    private void ChangeEdge(int from, int to, int? cost)
    {
        if ((uint)from >= Graph.Nodes.Count || (uint)to >= Graph.Nodes.Count) { return; }
        var node = Graph.Nodes[from];
        for (var i = node.FirstEdge; i < node.FirstEdge + node.EdgeCount; i++)
        {
            if (Graph.Edges[i].To != to) { continue; }
            _states[i] = cost is { } value ? unchecked((byte)((_states[i] & 3) | (4 * Math.Min(value / 64, 63)))) : (byte)(_states[i] & ~1);
            return;
        }
    }

    private sealed class Instance
    {
        private readonly GraphSearch _owner;
        private readonly Dictionary<int, int> _visited = [];
        private readonly NavigationHeap _heap;
        private IReadOnlyList<int> _fallback = [];
        private int _from, _to, _limit;
        public Instance(GraphSearch owner)
        {
            _owner = owner;
            _heap = new NavigationHeap(1024, i => Pool[i].G + Pool[i].H);
        }
        public List<GraphSearchNode> Pool { get; } = [];
        public bool Busy { get; private set; }
        public int LastId { get; private set; } = -1;
        public int State { get; private set; } = 4;
        public int User { get; private set; }
        public int ResultIndex { get; private set; } = -1;
        private int Heuristic(int node)
        {
            var h = unchecked((short)(int)Math.Sqrt(_owner.NodeCell(node).DistanceSquared(_owner.NodeCell(_to))));
            return h >= 0x7FFF ? 0x7FFF : h;
        }
        public void Start(int from, int to, IReadOnlyList<int> fallback, int user, int limit)
        {
            Clear(); Busy = true; _from = from; _to = to; _fallback = fallback.ToArray(); User = user; _limit = limit;
            Pool.Add(new(from, -1, 0, Heuristic(from))); _visited[from] = 0; _heap.Push(0); State = 3;
        }
        private void Clear()
        { Pool.Clear(); _heap.Clear(); _visited.Clear(); ResultIndex = -1; State = 4; User = 0; _fallback = []; }
        public void Release(int id) { Busy = false; LastId = id; Clear(); }
        public int Step(ref int budget, out int fallback, bool wantFallback)
        {
            fallback = -1;
            if (State is not (2 or 3)) { return State; }
            var index = _heap.Pop();
            if (index < 0) { return State = 0; }
            while (true)
            {
                var current = Pool[index];
                if (current.Node == _to) { ResultIndex = index; return State = 1; }
                budget--;
                var node = _owner.Graph.Nodes[current.Node];
                for (var i = node.FirstEdge; i < node.FirstEdge + node.EdgeCount; i++)
                {
                    var target = _owner.Graph.Edges[i].To; var state = _owner._states[i];
                    if ((state & 3) != 3 || _visited.ContainsKey(target)) { continue; }
                    var g = current.G + 4 * (state >> 2); var h = Heuristic(target);
                    if (_limit >= 0 && g + h > _limit) { continue; }
                    if (Pool.Count == 1024) { return State = 0; }
                    var added = Pool.Count;
                    Pool.Add(new(target, index, unchecked((short)g), h)); _visited[target] = added; _heap.Push(added);
                }
                if (wantFallback && _fallback.Contains(current.Node)) { fallback = current.Node; return State = 2; }
                if (budget <= 0) { return State = 3; }
                index = _heap.Pop(); if (index < 0) { return State = 0; }
            }
        }
        private int[] Build(int index)
        {
            var path = new List<int>();
            for (var i = index; i >= 0; i = Pool[i].Parent) { path.Add(Pool[i].Node); }
            path.Reverse(); return [.. path];
        }
        public int[]? PathTo(int node)
        {
            if (State == 4) { return null; }
            if (node == -1) { return Result(false); }
            return _visited.TryGetValue(node, out var index) ? Build(index) : null;
        }
        public int[]? Result(bool partial)
        {
            if (State == 4) { return null; }
            State = 1;
            if (ResultIndex >= 0) { return Build(ResultIndex); }
            if (!partial || Pool.Count == 0) { return null; }
            var threshold = _owner.NodeCell(_from).DistanceSquared(_owner.NodeCell(_to)) / 4;
            var best = long.MaxValue; var selected = -1; var nearest = Pool.Count - 1;
            for (var i = Pool.Count - 1; i >= 0; i -= Pool.Count / 128 + 1)
            {
                var d = _owner.NodeCell(Pool[i].Node).DistanceSquared(_owner.NodeCell(_to));
                if (d < threshold) { selected = i; }
                else if (d > 0 && d < best) { best = d; nearest = i; }
            }
            return Build(selected >= 0 ? selected : nearest);
        }
    }
}
