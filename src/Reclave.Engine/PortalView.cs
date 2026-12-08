using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Formats.Worlds;

namespace Reclave.Engine;

/// <summary>Клиентский вид: PVS камеры и пересечение выпуклых проёмов порталов. Сеть его не использует.</summary>
public sealed class PortalView
{
    private readonly BspModel _model;
    private readonly WorldVisibility _pvs;
    private readonly bool[] _open = new bool[256];
    private readonly List<int> _boxLeaves = [];
    private readonly List<int>[] _faceLeaves;
    private readonly List<Vector2>?[] _windows;
    private readonly Queue<int> _pending = new();
    private bool _fallback;
    // ReviewV2 №159: многоугольники проёмов и клиппинга живут в переиспользуемых буферах —
    // на кадр ни одного списка. _windowPool держит окна видимых листьев между кадрами.
    private readonly List<Vector2>?[] _windowPool;
    private readonly List<Vector4> _clipA = [];
    private readonly List<Vector4> _clipB = [];
    private readonly List<Vector2> _projected = [];
    private readonly List<Vector2> _cutA = [];
    private readonly List<Vector2> _cutB = [];

    public PortalView(BspModel model)
    {
        _model = model;
        _pvs = WorldVisibility.Of(model) ?? throw new ArgumentException("Модель не содержит PVS.", nameof(model));
        _windows = new List<Vector2>?[_pvs.LeafCount];
        _windowPool = new List<Vector2>?[_pvs.LeafCount];
        VisibleLeaves = new bool[_pvs.LeafCount];
        VisibleFaces = new bool[model.Faces.Count];
        _faceLeaves = new List<int>[model.Faces.Count];
        for (var i = 0; i < _faceLeaves.Length; i++) _faceLeaves[i] = [];
        LinkFaces(1, 0);
        Reset();
    }

    public bool[] VisibleLeaves { get; }
    public bool[] VisibleFaces { get; }
    public int CameraLeaf { get; private set; }
    public int TestedPortals { get; private set; }
    public int VisibleLeafCount
    {
        get
        {
            var count = 0;
            for (var i = 0; i < VisibleLeaves.Length; i++) { if (VisibleLeaves[i]) count++; }
            return count;
        }
    }

    /// <summary>Число видимых граней без делегата на кадр (статистика кадра).</summary>
    public int VisibleFaceCount
    {
        get
        {
            var count = 0;
            for (var i = 0; i < VisibleFaces.Length; i++) { if (VisibleFaces[i]) count++; }
            return count;
        }
    }

    /// <summary>Р15: открыты все 256 номеров, а не каждый восьмой. Номера вне массива открыты.</summary>
    public void Reset() => Array.Fill(_open, true);
    public void SetState(int portal, bool open) { if ((uint)portal < (uint)_open.Length) _open[portal] = open; }
    public bool IsOpen(int portal) => (uint)portal >= (uint)_open.Length || _open[portal];

    /// <summary>Объём первого входа точный; несколько входов объединяются экранным прямоугольником, как MXR.</summary>
    public void Update(Vector3 eye, in Matrix4x4 viewProjection) => Update(eye, viewProjection, default, float.PositiveInfinity);

    /// <summary>
    /// То же с задней плоскостью мира ближе дальней плоскости проекции (туман, MXR100C9530): порталы
    /// режет проекция с этой дальней плоскостью, а грань, бокс которой целиком дальше
    /// <paramref name="backPlane"/> вдоль <paramref name="forward"/>, не видна.
    /// </summary>
    public void Update(Vector3 eye, in Matrix4x4 viewProjection, Vector3 forward, float backPlane)
    {
        UpdateLeaves(eye, viewProjection);
        var cull = float.IsFinite(backPlane);
        if (cull && _faceBounds is null)
        {
            _faceBounds = new (Vector3, Vector3)[_model.Faces.Count];
            for (var f = 0; f < _faceBounds.Length; f++)
            {
                var face = _model.Faces[f];
                var min = new Vector3(float.MaxValue);
                var max = new Vector3(float.MinValue);
                for (var i = 0; i < face.VertexCount; i++)
                {
                    var vertex = _model.Vertices[_model.VertexIndices[face.FirstIndex + i]];
                    min = Vector3.Min(min, vertex);
                    max = Vector3.Max(max, vertex);
                }
                _faceBounds[f] = face.VertexCount > 0 ? (min, max) : (eye, eye);
            }
        }

        for (var f = 0; f < VisibleFaces.Length; f++)
        {
            var links = _faceLeaves[f];
            var visible = _fallback || links.Count == 0;
            for (var l = 0; l < links.Count && !visible; l++) { visible = VisibleLeaves[links[l]]; }
            if (visible && cull)
            {
                var (min, max) = _faceBounds![f];
                visible = !Beyond(min, max, eye, forward, backPlane);
            }
            VisibleFaces[f] = visible;
        }
    }

    private (Vector3 Min, Vector3 Max)[]? _faceBounds;

    /// <summary>Бокс целиком дальше плоскости на <paramref name="distance"/> от глаза вдоль <paramref name="forward"/>.</summary>
    public static bool Beyond(Vector3 min, Vector3 max, Vector3 eye, Vector3 forward, float distance)
    {
        var centre = (min + max) * 0.5f;
        var extent = (max - min) * 0.5f;
        var reach = (MathF.Abs(forward.X) * extent.X) + (MathF.Abs(forward.Y) * extent.Y) + (MathF.Abs(forward.Z) * extent.Z);
        return Vector3.Dot(centre - eye, forward) - reach > distance;
    }

    private void UpdateLeaves(Vector3 eye, in Matrix4x4 viewProjection)
    {
        Array.Clear(VisibleLeaves);
        Array.Clear(_windows);
        _pending.Clear();
        TestedPortals = 0;
        CameraLeaf = _pvs.LeafOf(eye);
        // Камера в стене: консервативно показываем мир, не оставляем пустой кадр (Р15).
        _fallback = CameraLeaf < 0;
        if (_fallback) Array.Fill(VisibleLeaves, true);
        else
        {
            var camera = _windowPool[CameraLeaf] ??= [];
            camera.Clear();
            camera.Add(new(-1, -1)); camera.Add(new(1, -1)); camera.Add(new(1, 1)); camera.Add(new(-1, 1));
            _windows[CameraLeaf] = camera;
            VisibleLeaves[CameraLeaf] = true;
            _pending.Enqueue(CameraLeaf);
            var portals = _model.Portals!;
            var row = _pvs.Row(CameraLeaf);
            while (_pending.TryDequeue(out var leaf))
            {
                var record = portals.Leaves[leaf];
                for (var i = 0; i < record.PortalCount; i++)
                {
                    var portal = portals.Portals[portals.LeafPortals[record.FirstPortal + i]];
                    TestedPortals++;
                    if (portal.UserPortal != 0 && !IsOpen(portal.UserPortal)) continue;
                    var front = _model.Nodes[portal.FrontNode].PortalLeaf;
                    var back = _model.Nodes[portal.BackNode].PortalLeaf;
                    var next = front == leaf ? back : back == leaf ? front : 0;
                    if (next <= 0 || next >= VisibleLeaves.Length || !WorldVisibility.Sees(row, next)) continue;
                    var plane = _model.Planes[portal.Plane];
                    List<Vector2> polygon;
                    if (MathF.Abs(Vector3.Dot(plane.Normal, eye) + plane.D) < 0.001f)
                    {
                        _projected.Clear();
                        _projected.AddRange(_windows[leaf]!);
                        polygon = _projected;
                    }
                    else
                    {
                        ProjectInto(portal, viewProjection, _projected);
                        polygon = _projected;
                    }
                    polygon = IntersectInto(polygon, _windows[leaf]!, _cutA, _cutB);
                    if (polygon.Count < 3 || MathF.Abs(Area(polygon)) < 1e-10f) continue;
                    if (_windows[next] is { } previous)
                    {
                        var inside = true;
                        for (var p = 0; p < polygon.Count; p++)
                        {
                            if (!Contains(previous, polygon[p])) { inside = false; break; }
                        }
                        if (inside) continue;
                        var min = new Vector2(float.MaxValue);
                        var max = new Vector2(float.MinValue);
                        for (var p = 0; p < previous.Count; p++)
                        {
                            min = Vector2.Min(min, previous[p]);
                            max = Vector2.Max(max, previous[p]);
                        }
                        for (var p = 0; p < polygon.Count; p++)
                        {
                            min = Vector2.Min(min, polygon[p]);
                            max = Vector2.Max(max, polygon[p]);
                        }
                        previous.Clear();
                        previous.Add(min); previous.Add(new(max.X, min.Y));
                        previous.Add(max); previous.Add(new(min.X, max.Y));
                    }
                    else
                    {
                        var stored = _windowPool[next] ??= [];
                        stored.Clear();
                        stored.AddRange(polygon);
                        _windows[next] = stored;
                    }
                    VisibleLeaves[next] = true;
                    _pending.Enqueue(next);
                }
            }
        }
    }

    /// <summary>Бокс, не связанный ни с одним листом, консервативно видим, как SceneGraph.</summary>
    public bool Sees(in Box3 box)
    {
        if (_fallback) return true;
        _pvs.LeavesOf(box, _boxLeaves);
        if (_boxLeaves.Count == 0) return true;
        for (var i = 0; i < _boxLeaves.Count; i++) { if (VisibleLeaves[_boxLeaves[i]]) return true; }
        return false;
    }

    private void LinkFaces(int index, int leaf)
    {
        if (index == 0) return;
        var node = _model.Nodes[index];
        if ((node.Flags & 1) != 0) leaf = node.PortalLeaf;
        if (node.IsLeaf)
        {
            if (leaf <= 0 || leaf >= VisibleLeaves.Length) return;
            for (var i = 0; i < node.FaceCount; i++)
            {
                var links = _faceLeaves[_model.FaceIndices[node.FirstFace + i]];
                if (!links.Contains(leaf)) links.Add(leaf);
            }
        }
        else { LinkFaces(node.Front, leaf); LinkFaces(node.Back, leaf); }
    }

    private void ProjectInto(BspPortal portal, in Matrix4x4 matrix, List<Vector2> result)
    {
        _clipA.Clear();
        for (var i = 0; i < portal.VertexCount; i++)
            _clipA.Add(Vector4.Transform(new Vector4(_model.Vertices[_model.VertexIndices[portal.FirstIndex + i]], 1), matrix));
        var polygon = _clipA;
        // Проём может быть ближе near plane: режем по положительному W, иначе соседняя комната исчезнет.
        for (var side = 0; side < 6 && polygon.Count >= 3; side++)
        {
            var output = polygon == _clipA ? _clipB : _clipA;
            output.Clear();
            var previous = polygon[^1];
            var a = ClipDistance(previous, side);
            for (var p = 0; p < polygon.Count; p++)
            {
                var point = polygon[p];
                var b = ClipDistance(point, side);
                if ((a >= 0) != (b >= 0)) output.Add(previous + ((point - previous) * (a / (a - b))));
                if (b >= 0) output.Add(point);
                previous = point; a = b;
            }
            polygon = output;
        }
        result.Clear();
        for (var p = 0; p < polygon.Count; p++)
        {
            var point = polygon[p];
            if (point.W > 0) result.Add(new Vector2(point.X / point.W, point.Y / point.W));
        }
        if (Area(result) < 0) result.Reverse();
    }

    private static float ClipDistance(Vector4 p, int side) => side switch
    { 0 => p.W + p.X, 1 => p.W - p.X, 2 => p.W + p.Y, 3 => p.W - p.Y, 4 => p.W - 1e-5f, _ => p.W - p.Z };
    private static float Cross(Vector2 a, Vector2 b) => (a.X * b.Y) - (a.Y * b.X);
    private static float Area(List<Vector2> polygon)
    {
        var area = 0f;
        for (var i = 0; i < polygon.Count; i++) area += Cross(polygon[i], polygon[(i + 1) % polygon.Count]);
        return area;
    }
    private static bool Contains(List<Vector2> polygon, Vector2 point)
    {
        for (var i = 0; i < polygon.Count; i++)
            if (Cross(polygon[(i + 1) % polygon.Count] - polygon[i], point - polygon[i]) < -1e-6f) return false;
        return true;
    }
    /// <summary>Пересечение для тестов; кадр пользуется <see cref="IntersectInto"/> без аллокаций.</summary>
    internal static List<Vector2> Intersect(List<Vector2> polygon, List<Vector2> window)
    {
        var result = IntersectInto(polygon, window, new List<Vector2>(), new List<Vector2>());
        return new List<Vector2>(result);
    }

    // Пересечение многоугольника с окном в скратч-буферы; возвращает буфер с результатом.
    private static List<Vector2> IntersectInto(List<Vector2> polygon, List<Vector2> window, List<Vector2> a, List<Vector2> b)
    {
        var from = polygon;
        var to = a;
        for (var i = 0; i < window.Count && from.Count >= 3; i++)
        {
            var origin = window[i];
            var edge = window[(i + 1) % window.Count] - origin;
            // После клиппинга соседние вершины могут различаться только округлением.
            // Такое ребро задаёт случайную полуплоскость и способно скрыть весь следующий проём.
            if (edge.LengthSquared() < 1e-12f) continue;
            to.Clear();
            var previous = from[^1];
            var p = Cross(edge, previous - origin);
            for (var q = 0; q < from.Count; q++)
            {
                var point = from[q];
                var qd = Cross(edge, point - origin);
                if ((p >= 0) != (qd >= 0)) to.Add(previous + ((point - previous) * (p / (p - qd))));
                if (qd >= 0) to.Add(point);
                previous = point; p = qd;
            }
            from = to;
            to = from == a ? b : a;
        }
        return from;
    }
}
