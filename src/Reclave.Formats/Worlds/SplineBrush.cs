using System.Buffers.Binary;
using System.Numerics;
using Reclave.Formats.DataFiles;

namespace Reclave.Formats.Worlds;

/// <summary>
/// A cubic curve in power form: <c>P(t) = A + B·t + C·t² + D·t³</c>, t in [0, 1], from vertex
/// <see cref="Start"/> to vertex <see cref="End"/>. <see cref="Face0"/> and <see cref="Face1"/> are
/// the faces on either side (-1 for none). <see cref="Tessellation"/> > 0 fixes the number of segments (clamped to <see cref="MaxTessellation"/>, ReviewV3 №208); otherwise
/// <see cref="Length"/> and <see cref="Angle"/> (how much the edge bends) set it.
/// </summary>
public readonly record struct SplineEdge(Vector3 A, Vector3 B, Vector3 C, Vector3 D, int Flags, int Tessellation, int Start, int End, int Face0, int Face1, float Length, float Angle)
{
    public Vector3 Evaluate(float t) => A + (t * (B + (t * (C + (t * D)))));

    public Vector3 Derivative(float t) => B + (t * ((2 * C) + (3 * t * D)));

    /// <summary>
    /// The computed fine level never exceeds 16 (T2 = clamp(angle/k, 1, 16)); an explicit
    /// Tessellation bypasses that computation, so it is clamped to the same ceiling: a 32767
    /// grid would allocate ~13 GB, and the original ceiling for explicit values is undocumented.
    /// </summary>
    internal const float MaxTessellation = 16;


    /// <summary>
    /// Segments along the edge for drawing (MXR.dll 1005E810): the fixed count (clamped to <see cref="MaxTessellation"/>, ReviewV3 №208), or a level between a
    /// coarse (10052CE0) and a fine one (10052D90) picked by <paramref name="detail"/>, the engine's
    /// XR_SPLINETESSLEVEL (0..1, default 0.5).
    /// </summary>
    public float Level(float detail = 0.5f)
    {
        if (Tessellation > 0)
        {
            return Math.Min(Tessellation, MaxTessellation);
        }

        var k = Math.Max(5.0, 12.0 - (Length * 1.5 * 0.0078125));
        var ratio = Angle / k;
        var coarse = Math.Clamp((float)(ratio + (Math.Sqrt(0.7f) * ((Angle * (double)0.011111111f) - ratio))), 1f, 8f);
        var fine = Math.Clamp(ratio, 1.0, 16.0);
        var level = coarse + ((fine - coarse) * Math.Clamp(detail, 0f, 1f));
        return level - coarse < 0.001 ? coarse : (float)level;
    }

    /// <summary>
    /// MXR100573F0: адаптивный уровень по расстоянию камеры до отрезка ребра.
    /// Нижнюю границу грубой сетки и флаги соседних граней проверяет вызывающий код.
    /// </summary>
    public float CameraLevel(Vector3 eye, Vector3 start, Vector3 end) => (float)CameraLevelValue(eye, start, end);

    internal double CameraLevelValue(Vector3 eye, Vector3 start, Vector3 end)
    {
        if (Tessellation > 0) { return Math.Min(Tessellation, MaxTessellation); }
        var k = (float)Math.Max(5.0, 12.0 - (Length * 0.0078125));
        var distance = SegmentDistance(eye, start, end) - 32.0;
        var reach = Length * 1.5;
        var storedReach = (float)reach;
        if (reach > distance) { distance = storedReach; }
        var ratio = storedReach / distance;
        var fine = Angle / (double)k;
        var value = ((1.0 - ratio) * ((Angle * (double)0.011111111f) - fine)) + fine - 1.0;
        return ((Math.Abs(value) - Math.Abs(value - 15.0) + 15.0) * 0.5) + 1.0;
    }

    // MXR100638F0: расстояние до отрезка; промежуточные float и порядок
    // произведений сохранены, чтобы край ребра одинаково выбирался в JIT/AOT.
    private static double SegmentDistance(Vector3 eye, Vector3 start, Vector3 end)
    {
        var x = eye.X - (double)start.X;
        var y = eye.Y - (double)start.Y;
        var z = eye.Z - (double)start.Z;
        var dx = (float)(end.X - (double)start.X);
        var dy = (float)(end.Y - (double)start.Y);
        var edgeZ = end.Z - (double)start.Z;
        var dz = (float)edgeZ;
        if ((edgeZ * z) + (dy * y) + (dx * x) <= 0)
        {
            return Math.Sqrt((z * z) + (y * y) + (x * x));
        }

        var afterX = (float)(eye.X - (double)end.X);
        var afterY = (float)(eye.Y - (double)end.Y);
        var endZ = eye.Z - (double)end.Z;
        var afterZ = (float)endZ;
        if ((endZ * dz) + (afterY * (double)dy) + (afterX * (double)dx) >= 0)
        {
            return Math.Sqrt((afterZ * (double)afterZ) + (afterY * (double)afterY) + (afterX * (double)afterX));
        }

        var crossZ = (afterY * (double)dx) - (dy * (double)afterX);
        var crossY = (dz * (double)afterX) - (afterZ * (double)dx);
        var crossX = (afterZ * (double)dy) - (afterY * (double)dz);
        return Math.Sqrt((crossZ * crossZ) + (crossY * crossY) + (crossX * crossX))
            / Math.Sqrt((dz * (double)dz) + (dy * (double)dy) + (dx * (double)dx));
    }
}

/// <summary>How a spline face maps texture coordinates, bits 11-12 of its flags.</summary>
public enum SplineTextureMode
{
    /// <summary>Affine in the patch parameters: s = m0·u + m2·v + m4, t = m1·u + m3·v + m5.</summary>
    Parametric = 0,

    /// <summary>Planar like BSP faces: s = m0·x + m2·y + m4·z + m6, t = m1·x + m3·y + m5·z + m7.</summary>
    Planar = 1,

    /// <summary>Parametric too; only the editor treats it differently.</summary>
    ParametricAlternate = 2,

    None = 3,
}

/// <summary>
/// A four-sided curved patch bounded by the edges <c>EDGEINDICES[FirstEdge..FirstEdge+3]</c>.
/// <see cref="Mapping"/> holds the eight texture mapping floats in file order;
/// <see cref="Lightmap"/> indexes the world's LIGHTMAPINFO2 when <see cref="LightmapFlag"/> is set.
/// <see cref="LightmapParameters"/> are the stored lightmap UV scale and offset for a lightmap of
/// its own; the engine replaces them from LIGHTMAPINFO2 (see <see cref="BspLightmaps.SplineTexel"/>).
/// </summary>
public readonly record struct SplineFace(
    int Flags,
    int EdgeCount,
    int FirstEdge,
    int Surface,
    int LightmapCount,
    int Lightmap,
    float[] Mapping,
    Vector4 LightmapParameters,
    Vector3 BoundsMin,
    Vector3 BoundsMax)
{
    public const int LightmapFlag = 0x4;
    /// <summary>MXR: видимость грани в текущем проходе; этот бит обновляется перед выбором сетки.</summary>
    public const int VisibleFlag = 0x100;

    public SplineTextureMode TextureMode => (SplineTextureMode)((Flags >> 11) & 3);

    public bool HasLightmap => (Flags & LightmapFlag) != 0;
}

/// <summary>
/// A tessellated spline face: <see cref="Columns"/> x <see cref="Rows"/> points, point (column i,
/// row j) at index i·Rows + j, with its patch parameters (u, v).
/// </summary>
public sealed record SplinePatch(int Columns, int Rows, Vector3[] Positions, Vector2[] Parameters)
{
    /// <summary>
    /// Triangles in the engine's strip order (column pairs, (i+1, j), (i, j), ...): clockwise seen
    /// from the side the face normal points to, like BSP faces.
    /// </summary>
    public SplineTriangles Triangles() => new(Columns, Rows);
}

/// <summary>
/// A tessellated spline face kept for the next one (<see cref="SplineBrush.TessellateLevels(int, ReadOnlySpan{float}, SplineGrid)"/>):
/// the arrays grow to the largest face and are written again, so a rebuild allocates nothing once
/// they are large enough; point (column i, row j) at index i·Rows + j, as in <see cref="SplinePatch"/>.
/// </summary>
public sealed class SplineGrid
{
    public int Columns { get; private set; }

    public int Rows { get; private set; }

    /// <summary>Columns × Rows.</summary>
    public int Count => Columns * Rows;

    public ReadOnlySpan<Vector3> Positions => PositionArray.AsSpan(0, Count);

    public ReadOnlySpan<Vector2> Parameters => ParameterArray.AsSpan(0, Count);

    internal Vector3[] PositionArray { get; private set; } = [];

    internal Vector2[] ParameterArray { get; private set; } = [];

    /// <summary>The triangles in the engine's strip order, as <see cref="SplinePatch.Triangles"/>.</summary>
    public SplineTriangles Triangles() => new(Columns, Rows);

    internal void Resize(int columns, int rows)
    {
        (Columns, Rows) = (columns, rows);
        if (PositionArray.Length < columns * rows)
        {
            PositionArray = new Vector3[columns * rows];
            ParameterArray = new Vector2[columns * rows];
        }
    }

    internal SplinePatch ToPatch() => new(Columns, Rows, Positions.ToArray(), Parameters.ToArray());
}

/// <summary>
/// The triangles of a <see cref="Columns"/> × <see cref="Rows"/> grid in the engine's strip
/// order: per column pair the strip (i+1, 0), (i, 0), (i+1, 1), (i, 1), …, every second triangle turned
/// so all wind alike. Walked by value - a foreach allocates nothing (archive issue #242).
/// </summary>
public readonly record struct SplineTriangles(int Columns, int Rows) : IEnumerable<(int A, int B, int C)>
{
    /// <summary>2·(Rows − 1) per column pair.</summary>
    public int Count => Columns < 2 || Rows < 2 ? 0 : (Columns - 1) * 2 * (Rows - 1);

    public Enumerator GetEnumerator() => new(Columns, Rows);

    IEnumerator<(int A, int B, int C)> IEnumerable<(int A, int B, int C)>.GetEnumerator() => GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator(int columns, int rows) : IEnumerator<(int A, int B, int C)>
    {
        private int _column;
        private int _k = -1;

        public readonly (int A, int B, int C) Current
        {
            get
            {
                var (k, column) = (_k, _column);
                return (k & 1) == 0
                    ? (Strip(column, rows, k), Strip(column, rows, k + 1), Strip(column, rows, k + 2))
                    : (Strip(column, rows, k + 1), Strip(column, rows, k), Strip(column, rows, k + 2));
            }
        }

        // Strip point k of column pair i: (i+1, k/2) for even k, (i, k/2) for odd.
        private static int Strip(int column, int rows, int k) => ((column + ((k & 1) == 0 ? 1 : 0)) * rows) + (k >> 1);

        readonly object System.Collections.IEnumerator.Current => Current;

        public bool MoveNext()
        {
            if (rows < 2) { return false; }
            if (++_k + 2 >= rows * 2)
            {
                _k = 0;
                _column++;
            }

            return _column + 1 < columns;
        }

        public void Reset() => (_column, _k) = (0, -1);

        public readonly void Dispose() { }
    }
}

/// <summary>
/// One SPLINEBRUSH directory of a BSP model (CSplineBrush, reader MXR.dll 1005F540): curved
/// four-sided patches over cubic edges, in the model's own coordinates. Position 10050CA0, normal
/// 10051210, texture coordinates 10050850, tessellation 10055C90 / 10055E10.
/// Layout: analysis/formats/bsp.md.
/// </summary>
public sealed class SplineBrush
{
    public const int EdgeSize = 68;
    public const int FaceSize = 88;
    private const int ReversedBit = 0x8000;
    private const int StepFromEndBit = 0x10000;
    private const int LengthSamples = 20;
    private readonly Vector3 _boundsCenter;
    private readonly float _boundsRadius;
    private readonly float _adaptiveDistance;
    private readonly float[] _coarseLevels;
    private readonly bool[] _visibleEdges;
    private readonly Vector4[][] _visibilityPlanes;

    private SplineBrush(int flags, Vector3[] vertices, SplineEdge[] edges, int[] edgeIndices, SplineFace[] faces)
    {
        Flags = flags;
        Vertices = vertices;
        Edges = edges;
        EdgeIndices = edgeIndices;
        Faces = faces;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var normalMin = Vector3.Zero;
        var normalMax = Vector3.Zero;
        _visibilityPlanes = new Vector4[faces.Length][];
        // ReviewV9 F9-4: the samples follow the brush's vertex bounds, once per brush - read for
        // every face, a brush of 3 MB took 30 s.
        var samples = faces.Length == 0 ? 0 : VisibilitySamples(vertices);
        for (var f = 0; f < faces.Length; f++)
        {
            var bounds = SampledBounds(f);
            min = Vector3.Min(min, bounds.Min);
            max = Vector3.Max(max, bounds.Max);
            _visibilityPlanes[f] = BuildVisibilityPlanes(f, samples);
            foreach (var plane in _visibilityPlanes[f])
            {
                var normal = new Vector3(plane.X, plane.Y, plane.Z);
                normalMin = Vector3.Min(normalMin, normal);
                normalMax = Vector3.Max(normalMax, normal);
            }
        }
        min += normalMin;
        max += normalMax;
        Bounds = (min, max);
        _boundsCenter = new((float)((min.X + (double)max.X) * 0.5), (float)((min.Y + (double)max.Y) * 0.5), (float)((min.Z + (double)max.Z) * 0.5));
        var dx = max.X - (double)min.X;
        var dy = max.Y - (double)min.Y;
        var dz = max.Z - (double)min.Z;
        _boundsRadius = (float)(Math.Sqrt((dz * dz) + (dy * dy) + (dx * dx)) * 0.5);
        _coarseLevels = new float[edges.Length];
        _visibleEdges = new bool[edges.Length];
        for (var i = 0; i < edges.Length; i++)
        {
            var edge = edges[i];
            _coarseLevels[i] = edge.Level(0);
            var faceFlags = (edge.Face0 >= 0 ? faces[edge.Face0].Flags : 0) | (edge.Face1 >= 0 ? faces[edge.Face1].Flags : 0);
            _visibleEdges[i] = (faceFlags & SplineFace.VisibleFlag) != 0;
            var reach = edge.Length * 1.5 * (double)3.3333333f;
            if (reach > _adaptiveDistance) { _adaptiveDistance = (float)reach; }
        }
        _adaptiveDistance = (float)(_adaptiveDistance + 32.0);
    }

    /// <summary>The PARAMETERS word (the editor's SPLINE_FLAGS; 0 in every file, read by nobody).</summary>
    public int Flags { get; }

    public IReadOnlyList<Vector3> Vertices { get; }

    public IReadOnlyList<SplineEdge> Edges { get; }

    /// <summary>MXR1005CDB0: границы сетки 9 × 9, расширенные нормалями опорных плоскостей.</summary>
    public (Vector3 Min, Vector3 Max) Bounds { get; }

    /// <summary>
    /// MXR1005E5D0: уровни общих рёбер в локальных координатах камеры.
    /// False выбирает сохранённую сетку качества; true — адаптивную сетку.
    /// </summary>
    public bool CameraLevels(Vector3 eye, float detail, Span<float> levels, ReadOnlySpan<bool> visibleFaces = default)
    {
        if (levels.Length != Edges.Count) { throw new ArgumentException("Spline edge level count does not match.", nameof(levels)); }
        if (!visibleFaces.IsEmpty && visibleFaces.Length != Faces.Count) { throw new ArgumentException("Spline face visibility count does not match.", nameof(visibleFaces)); }
        if (Faces.Count == 0) { return false; }
        var dx = eye.X - (double)_boundsCenter.X;
        var dy = eye.Y - (double)_boundsCenter.Y;
        var dz = eye.Z - (double)_boundsCenter.Z;
        if (Math.Sqrt((dz * dz) + (dy * dy) + (dx * dx)) - _boundsRadius > _adaptiveDistance)
        {
            // The levels are still written: a caller reading them after a false
            // (the renderer's shared-edge pass) must never see stale or zero levels.
            for (var i = 0; i < Edges.Count; i++) { levels[i] = Edges[i].Level(detail); }
            return false;
        }
        var adaptive = false;
        for (var i = 0; i < Edges.Count; i++)
        {
            var edge = Edges[i];
            var visible = visibleFaces.IsEmpty ? _visibleEdges[i]
                : (edge.Face0 >= 0 && visibleFaces[edge.Face0]) || (edge.Face1 >= 0 && visibleFaces[edge.Face1]);
            if (!visible) { levels[i] = edge.Level(detail); continue; }
            var level = edge.CameraLevelValue(eye, Vertices[edge.Start], Vertices[edge.End]);
            if (level - _coarseLevels[i] >= 0.001)
            {
                levels[i] = (float)level;
                adaptive = true;
            }
            else { levels[i] = _coarseLevels[i]; }
        }
        return adaptive;
    }

    /// <summary>MXR10059990: камера находится с лицевой стороны хотя бы одной опорной плоскости.</summary>
    public bool IsFacing(int face, Vector3 eye)
    {
        var planes = _visibilityPlanes[face];
        // Последняя плоскость — усреднённая: она расширяет границы,
        // но не входит в face+30, по которому 10059990 проверяет видимость.
        for (var i = 0; i + 1 < planes.Length; i++)
        {
            var plane = planes[i];
            if ((plane.X * (double)eye.X) + (plane.Z * (double)eye.Z) + (plane.Y * (double)eye.Y) + plane.W > 0) { return true; }
        }
        return false;
    }

    // Samples a side of the visibility planes takes, by the size of the brush's vertex box.
    private static int VisibilitySamples(Vector3[] vertices)
    {
        var vertexMin = vertices.Aggregate(Vector3.Min);
        var vertexMax = vertices.Aggregate(Vector3.Max);
        var dx = vertexMax.X - (double)vertexMin.X;
        var dy = vertexMax.Y - (double)vertexMin.Y;
        var dz = vertexMax.Z - (double)vertexMin.Z;
        var scale = (float)(Math.Sqrt((dz * dz) + (dy * dy) + (dx * dx)) * 0.00390625);
        return Math.Min(5, (int)Math.Round(scale - 0.5, MidpointRounding.ToEven) + 3);
    }

    private Vector4[] BuildVisibilityPlanes(int face, int samples)
    {
        var slots = Slots(face);
        bool Straight(int slot)
        {
            var c = Edges[slots[slot] & (ReversedBit - 1)].C;
            return Math.Abs(c.X) < 0.001 && Math.Abs(c.Y) < 0.001 && Math.Abs(c.Z) < 0.001;
        }
        var columns = Straight(0) && Straight(2) ? 2 : samples;
        var rows = Straight(1) && Straight(3) ? 2 : samples;
        var planes = new List<Vector4>();
        var normalSum = Vector3.Zero;
        var pointSum = Vector3.Zero;
        for (var i = 0; i < columns; i++)
        {
            for (var j = 0; j < rows; j++)
            {
                var u = (float)(i / (double)(columns - 1));
                var v = (float)(j / (double)(rows - 1));
                var normal = Normal(face, u, v);
                var point = Evaluate(face, u, v);
                var plane = new Vector4(normal, (float)(-((point.X * (double)normal.X) + (point.Z * (double)normal.Z) + (point.Y * (double)normal.Y))));
                normalSum += normal;
                pointSum += point;
                if (!planes.Any(p => Math.Abs((-p.W * (double)p.Z * plane.Z) + (-p.W * (double)p.Y * plane.Y) + (-p.W * (double)p.X * plane.X) + plane.W) < 0.001f
                    && Math.Abs((plane.Z * (double)p.Z) + (plane.X * (double)p.X) + (plane.Y * (double)p.Y) - 1.0) < 0.001f)) { planes.Add(plane); }
            }
        }
        var length = Math.Sqrt((normalSum.X * (double)normalSum.X) + (normalSum.Z * (double)normalSum.Z) + (normalSum.Y * (double)normalSum.Y));
        var average = length > 0 ? new Vector3((float)(normalSum.X / length), (float)(normalSum.Y / length), (float)(normalSum.Z / length)) : Vector3.Zero;
        var pointAverage = new Vector3((float)(pointSum.X / (double)(columns * rows)), (float)(pointSum.Y / (double)(columns * rows)), (float)(pointSum.Z / (double)(columns * rows)));
        planes.Add(new Vector4(average, (float)(-((pointAverage.X * (double)average.X) + (pointAverage.Z * (double)average.Z) + (pointAverage.Y * (double)average.Y)))));
        return planes.ToArray();
    }

    /// <summary>
    /// Four per face, walking the patch (0,0) → (1,0) → (1,1) → (0,1): edge index in the low 15 bits,
    /// bit 15 = the face walks the edge from its end to its start, bit 16 = tessellation steps start at
    /// the u = 1 (slots 0, 2) or v = 1 (slots 1, 3) side.
    /// </summary>
    public IReadOnlyList<int> EdgeIndices { get; }

    public IReadOnlyList<SplineFace> Faces { get; }

    /// <summary>
    /// Point of face <paramref name="face"/> at patch parameters (u, v): the mean of the two ruled
    /// surfaces between opposite edges, P = ½·[(1−v)·E0(u) + v·E2(1−u) + u·E1(v) + (1−u)·E3(1−v)],
    /// each Ek walked backwards when its reversed bit is set. The patch meets a bent edge only at the
    /// edge's ends; on the boundary it runs halfway between the curve and its chord.
    /// </summary>
    public Vector3 Evaluate(int face, float u, float v)
    {
        var e = Slots(face);
        var sum = AddEdge(Vector3.Zero, e[0], u, 0, 1 - v);
        sum = AddEdge(sum, e[2], u, 2, v);
        sum = AddEdge(sum, e[1], v, 1, u);
        sum = AddEdge(sum, e[3], v, 3, 1 - u);
        return sum * 0.5f;
    }

    /// <summary>Unit normal at (u, v): the cross product of the patch's analytic partial derivatives.</summary>
    public Vector3 Normal(int face, float u, float v)
    {
        var e = Slots(face);
        var du = AddEdgeDerivative(Vector3.Zero, e[0], u, 0, 1 - v);
        du = AddEdgeDerivative(du, e[2], u, 2, v);
        du = AddEdge(du, e[1], v, 1, 1);
        du = AddEdge(du, e[3], v, 3, -1);
        var dv = AddEdgeDerivative(Vector3.Zero, e[1], v, 1, u);
        dv = AddEdgeDerivative(dv, e[3], v, 3, 1 - u);
        dv = AddEdge(dv, e[0], u, 0, -1);
        dv = AddEdge(dv, e[2], u, 2, 1);
        var normal = new Vector3((float)((dv.Z * (double)du.Y) - (dv.Y * (double)du.Z)),
            (float)((du.Z * (double)dv.X) - (dv.Z * (double)du.X)),
            (float)((dv.Y * (double)du.X) - (du.Y * (double)dv.X)));
        var length = Math.Sqrt((normal.Z * (double)normal.Z) + (normal.Y * (double)normal.Y) + (normal.X * (double)normal.X));
        var inverse = length > 0 ? 1.0 / length : 0;
        return new((float)(inverse * normal.X), (float)(inverse * normal.Y), (float)(inverse * normal.Z));
    }

    // MXR10063060/10063250: каждый вызов складывает кубику с float-аккумулятором.
    // Вычисление целого Vector3-полинома перед умножением меняет границы и видимость.
    private Vector3 AddEdge(Vector3 sum, int index, float s, int slot, float weight)
    {
        var edge = Edges[index & (ReversedBit - 1)];
        var t = Forward(index, slot) ? s : 1 - s;
        var b = t * (double)weight;
        var square = t * (double)t;
        var c = (float)(weight * square);
        var d = square * t * weight;
        return new((float)((d * edge.D.X) + (c * (double)edge.C.X) + (b * edge.B.X) + (weight * (double)edge.A.X) + sum.X),
            (float)((d * edge.D.Y) + (c * (double)edge.C.Y) + (b * edge.B.Y) + (weight * (double)edge.A.Y) + sum.Y),
            (float)((d * edge.D.Z) + (c * (double)edge.C.Z) + (b * edge.B.Z) + (weight * (double)edge.A.Z) + sum.Z));
    }

    private Vector3 AddEdgeDerivative(Vector3 sum, int index, float s, int slot, float weight)
    {
        var edge = Edges[index & (ReversedBit - 1)];
        var forward = Forward(index, slot);
        var t = forward ? s : 1 - s;
        if (!forward) { weight = -weight; }
        var product = t * (double)weight;
        var c = product + product;
        var d = t * (double)t * weight * 3.0;
        return new((float)((d * edge.D.X) + (c * edge.C.X) + (weight * (double)edge.B.X) + sum.X),
            (float)((d * edge.D.Y) + (c * edge.C.Y) + (weight * (double)edge.B.Y) + sum.Y),
            (float)((d * edge.D.Z) + (c * edge.C.Z) + (weight * (double)edge.B.Z) + sum.Z));
    }

    /// <summary>Texture coordinates in texels of the surface's reference texture at (u, v) and the point there.</summary>
    public Vector2 TextureCoordinates(int face, float u, float v, Vector3 position)
    {
        var f = Faces[face];
        var m = f.Mapping;
        return f.TextureMode switch
        {
            SplineTextureMode.Planar => new Vector2(
                (m[0] * position.X) + (m[2] * position.Y) + (m[4] * position.Z) + m[6],
                (m[1] * position.X) + (m[3] * position.Y) + (m[5] * position.Z) + m[7]),
            SplineTextureMode.None => Vector2.Zero,
            _ => new Vector2((m[0] * u) + (m[2] * v) + m[4], (m[1] * u) + (m[3] * v) + m[5]),
        };
    }

    /// <summary>
    /// Tessellates a face the way the renderer does at load (MXR.dll 10055C90, 10055E10): each side
    /// takes the level of its edge (<see cref="SplineEdge.Level"/>, <paramref name="detail"/> =
    /// XR_SPLINETESSLEVEL), the grid gets ceil(level) segments per direction from the finer of the two
    /// opposite edges, and every side steps by 1/level of its own edge from the end bit 16 names, so
    /// that neighbouring faces produce the same points on a shared edge.
    /// </summary>
    public SplinePatch Tessellate(int face, float detail = 0.5f)
    {
        var grid = new SplineGrid();
        Tessellate(face, detail, grid);
        return grid.ToPatch();
    }

    /// <summary><see cref="Tessellate(int, float)"/> into a grid kept by the caller: nothing is allocated once it is large enough.</summary>
    public void Tessellate(int face, float detail, SplineGrid grid)
    {
        var e = Slots(face);
        Span<float> level = stackalloc float[4];
        for (var k = 0; k < 4; k++)
        {
            level[k] = Edges[e[k] & (ReversedBit - 1)].Level(detail);
        }

        TessellateLevels(face, level, grid);
    }

    /// <summary>Строит грань по четырём уровням её рёбер в порядке EDGEINDICES.</summary>
    public SplinePatch TessellateLevels(int face, ReadOnlySpan<float> level)
    {
        var grid = new SplineGrid();
        TessellateLevels(face, level, grid);
        return grid.ToPatch();
    }

    /// <summary>
    /// <see cref="TessellateLevels(int, ReadOnlySpan{float})"/> into a grid kept by the caller: a
    /// spline rebuild tessellates every face of a brush whenever the camera changes its levels, and
    /// the grid grows to the largest face once (archive issue #242).
    /// </summary>
    public void TessellateLevels(int face, ReadOnlySpan<float> level, SplineGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        if (level.Length != 4) { throw new ArgumentException("A spline face needs four edge levels.", nameof(level)); }
        // ReviewV3 F-5: cap the levels at the computed ceiling (see MaxTessellation) before
        // sizing the grid: an explicit 32767 would allocate ~13 GB here.
        Span<float> capped = stackalloc float[4];
        for (var k = 0; k < 4; k++) { capped[k] = Math.Clamp(level[k], 1f, SplineEdge.MaxTessellation); }

        var e = Slots(face);
        var columns = (int)MathF.Round(Math.Max(capped[0], capped[2]) - 0.001f - 0.5f, MidpointRounding.ToEven) + 2;
        var rows = (int)MathF.Round(Math.Max(capped[3], capped[1]) - 0.001f - 0.5f, MidpointRounding.ToEven) + 2;
        grid.Resize(columns, rows);
        var positions = grid.PositionArray;
        var parameters = grid.ParameterArray;
        float du0 = 1 / capped[0], du2 = 1 / capped[2], dv1 = 1 / capped[1], dv3 = 1 / capped[3];

        int column, columnStep;
        float u0, u2;
        if ((e[0] & StepFromEndBit) != 0)
        {
            (column, columnStep, u0, u2, du0, du2) = (columns - 1, -1, 1f, 1f, -du0, -du2);
        }
        else
        {
            (column, columnStep, u0, u2) = (0, 1, 0f, 0f);
        }

        int firstRow, rowStep;
        float v1, v3;
        if ((e[1] & StepFromEndBit) != 0)
        {
            (firstRow, rowStep, v1, v3, dv1, dv3) = (rows - 1, -1, 1f, 1f, -dv1, -dv3);
        }
        else
        {
            (firstRow, rowStep, v1, v3) = (0, 1, 0f, 0f);
        }

        void Put(int col, int row, Vector3 position, float u, float v)
        {
            positions[(col * rows) + row] = position;
            parameters[(col * rows) + row] = new Vector2(u, v);
        }

        // A boundary column at u = 0 (slot 3) or u = 1 (slot 1): corners are the vertices themselves.
        void Column(int col, float u, int slot, float v, float dv)
        {
            var row = firstRow;
            Put(col, row, Chord(e[slot], slot, v), u, v);
            row += rowStep;
            v = Clamp01(v + dv);
            for (var n = 0; n < rows - 2; n++)
            {
                Put(col, row, Boundary(e[slot], slot, v), u, v);
                row += rowStep;
                v = Clamp01(v + dv);
            }

            Put(col, row, Chord(e[slot], slot, v), u, v);
        }

        if (columnStep < 0)
        {
            Column(column, 1, 1, v1, dv1);
        }
        else
        {
            Column(column, 0, 3, v3, dv3);
        }

        column += columnStep;
        u0 = Clamp01(u0 + du0);
        u2 = Clamp01(u2 + du2);
        var d0 = Clamp01(v1 + dv1);
        var c0 = Clamp01(v3 + dv3);
        for (var n = 0; n < columns - 2; n++)
        {
            var row = firstRow;
            if (rowStep < 0)
            {
                Put(column, row, Boundary(e[2], 2, u2), u2, 1);
            }
            else
            {
                Put(column, row, Boundary(e[0], 0, u0), u0, 0);
            }

            row += rowStep;
            var (d, c) = (d0, c0);
            var slope = u2 - u0;
            for (var m = 0; m < rows - 2; m++)
            {
                // The point where the line from (u0, 0) to (u2, 1) crosses the one from (0, c) to (1, d).
                var rise = d - c;
                var u = ((slope * c) + u0) / (1 - (rise * slope));
                var v = (u * rise) + c;
                Put(column, row, Evaluate(face, u, v), u, v);
                row += rowStep;
                d = Clamp01(d + dv1);
                c = Clamp01(c + dv3);
            }

            if (rowStep < 0)
            {
                Put(column, row, Boundary(e[0], 0, u0), u0, 0);
            }
            else
            {
                Put(column, row, Boundary(e[2], 2, u2), u2, 1);
            }

            column += columnStep;
            u0 = Clamp01(u0 + du0);
            u2 = Clamp01(u2 + du2);
        }

        if (columnStep < 0)
        {
            Column(column, 0, 3, v3, dv3);
        }
        else
        {
            Column(column, 1, 1, v1, dv1);
        }
    }

    /// <summary>
    /// The physics grid of a face (MXR.dll 10054B70; analysis/engine/collision.md §Кривые браши):
    /// 2^LevelU × 2^LevelV cells, each direction 0 when both its edges are flat (no quadratic term),
    /// else 0…3 by the longer of its edges' lengths as polylines through 20 points (100535A0): up to
    /// 16, 64, 192, more. The engine keeps them in bits 8–11 and 12–15 of the face's word +4.
    /// </summary>
    public (int LevelU, int LevelV) GridLevels(int face)
    {
        var e = Slots(face);
        for (var k = 0; k < 4; k++)
        {
            e[k] &= ReversedBit - 1;
        }

        return (Grid(Edges[e[0]], Edges[e[2]]), Grid(Edges[e[1]], Edges[e[3]]));

        static int Grid(in SplineEdge a, in SplineEdge b)
        {
            if (IsFlat(a) && IsFlat(b))
            {
                return 0;
            }

            var length = Math.Max(CurveLength(a), CurveLength(b));
            return length <= 16 ? 0 : length <= 64 ? 1 : length <= 192 ? 2 : 3;
        }
    }

    /// <summary>The bounds of a face from a 9 × 9 sampling of its patch, as the engine recomputes them at load (1005CDB0).</summary>
    public (Vector3 Min, Vector3 Max) SampledBounds(int face)
    {
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (var k = 0; k <= 8; k++)
        {
            for (var l = 0; l <= 8; l++)
            {
                var p = Evaluate(face, k * 0.125f, l * 0.125f);
                (min, max) = (Vector3.Min(min, p), Vector3.Max(max, p));
            }
        }

        return (min, max);
    }

    /// <exception cref="InvalidDataException">An entry is missing or out of range.</exception>
    public static SplineBrush Read(DataFile file, DataFileEntry directory)
    {
        var parameters = directory.Find("PARAMETERS");
        var flags = 0;
        if (parameters is not null)
        {
            var data = file.ReadData(parameters);
            if (parameters.UserData0 != 4 || data.Length < 4)
            {
                throw new InvalidDataException($"Unsupported spline brush PARAMETERS version {parameters.UserData0}.");
            }

            flags = BinaryPrimitives.ReadInt32LittleEndian(data);
        }

        var vertices = ReadArray(file, directory, "VERTICES", 12, span => Vector(span, 0));
        var edges = ReadArray(file, directory, "EDGES", EdgeSize, span => new SplineEdge(
            Vector(span, 0),
            Vector(span, 12),
            Vector(span, 24),
            Vector(span, 36),
            BinaryPrimitives.ReadUInt16LittleEndian(span[48..]),
            BinaryPrimitives.ReadInt16LittleEndian(span[50..]),
            BinaryPrimitives.ReadUInt16LittleEndian(span[52..]),
            BinaryPrimitives.ReadUInt16LittleEndian(span[54..]),
            BinaryPrimitives.ReadInt16LittleEndian(span[56..]),
            BinaryPrimitives.ReadInt16LittleEndian(span[58..]),
            BinaryPrimitives.ReadSingleLittleEndian(span[60..]),
            BinaryPrimitives.ReadSingleLittleEndian(span[64..])));
        var edgeIndices = ReadArray(file, directory, "EDGEINDICES", 4, span => BinaryPrimitives.ReadInt32LittleEndian(span));
        var faces = ReadArray(file, directory, "FACES", FaceSize, span =>
        {
            var mapping = new float[8];
            for (var i = 0; i < mapping.Length; i++)
            {
                mapping[i] = BinaryPrimitives.ReadSingleLittleEndian(span[(16 + (i * 4))..]);
            }

            return new SplineFace(
                BinaryPrimitives.ReadUInt16LittleEndian(span),
                BinaryPrimitives.ReadUInt16LittleEndian(span[2..]),
                BinaryPrimitives.ReadInt32LittleEndian(span[4..]),
                BinaryPrimitives.ReadInt32LittleEndian(span[8..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[12..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[14..]),
                mapping,
                new Vector4(Single(span, 48), Single(span, 52), Single(span, 56), Single(span, 60)),
                Vector(span, 64),
                Vector(span, 76));
        });

        foreach (var edge in edges)
        {
            if (edge.Start >= vertices.Length || edge.End >= vertices.Length)
            {
                throw new InvalidDataException("Spline edge vertex out of range.");
            }
            if (edge.Face0 >= faces.Length || edge.Face1 >= faces.Length)
            {
                throw new InvalidDataException("Spline edge face out of range.");
            }
        }

        foreach (var index in edgeIndices)
        {
            if ((index & (ReversedBit - 1)) >= edges.Length)
            {
                throw new InvalidDataException("Spline edge index out of range.");
            }
        }

        foreach (var face in faces)
        {
            if (face.EdgeCount != 4 || face.FirstEdge < 0 || (long)face.FirstEdge + face.EdgeCount > edgeIndices.Length)
            {
                throw new InvalidDataException("Spline face edges out of range.");
            }
        }

        return new SplineBrush(flags, vertices, edges, edgeIndices, faces);
    }

    // A face's four EDGEINDICES words by value (archive issue #242): Normal and Evaluate run per
    // vertex of every spline rebuild, and an array of them was an allocation each.
    private EdgeSlots Slots(int face)
    {
        var first = Faces[face].FirstEdge;
        var slots = default(EdgeSlots);
        for (var k = 0; k < 4; k++) { slots[k] = EdgeIndices[first + k]; }
        return slots;
    }

    [System.Runtime.CompilerServices.InlineArray(4)]
    private struct EdgeSlots
    {
        private int _first;
    }

    // Slots 0 and 1 run with the face parameter, slots 2 and 3 against it; bit 15 flips that.
    private static bool Forward(int index, int slot) => ((index & ReversedBit) == 0) == (slot < 2);

    private Vector3 Edge(int index, float s, int slot) =>
        Edges[index & (ReversedBit - 1)].Evaluate(Forward(index, slot) ? s : 1 - s);

    // The straight line between the edge's corners at face parameter s.
    private Vector3 Chord(int index, int slot, float s)
    {
        var edge = Edges[index & (ReversedBit - 1)];
        var (from, to) = Forward(index, slot) ? (edge.Start, edge.End) : (edge.End, edge.Start);
        return Vector3.Lerp(Vertices[from], Vertices[to], s);
    }

    // A point on the patch boundary: halfway between the chord and the edge curve (same as Evaluate there).
    private Vector3 Boundary(int index, int slot, float s) => (Chord(index, slot, s) + Edge(index, s, slot)) * 0.5f;

    // Length of the edge curve as a polyline through 20 points (MXR.dll 100535A0).
    private static float CurveLength(in SplineEdge edge)
    {
        var length = 0f;
        var previous = edge.Evaluate(0);
        for (var i = 1; i < LengthSamples; i++)
        {
            var point = edge.Evaluate(i / (float)(LengthSamples - 1));
            length += Vector3.Distance(point, previous);
            previous = point;
        }

        return length;
    }

    // An edge without a quadratic term is straight for physics (10051B20).
    private static bool IsFlat(in SplineEdge edge) =>
        MathF.Abs(edge.C.X) < 0.001f && MathF.Abs(edge.C.Y) < 0.001f && MathF.Abs(edge.C.Z) < 0.001f;

    // (|x| − |x − 1| + 1) / 2, the engine's clamp to [0, 1].
    private static float Clamp01(float x) => (MathF.Abs(x) - MathF.Abs(x - 1) + 1) * 0.5f;

    private static T[] ReadArray<T>(DataFile file, DataFileEntry directory, string name, int elementSize, Func<ReadOnlySpan<byte>, T> read)
    {
        var entry = directory.Find(name) ?? throw new InvalidDataException($"SPLINEBRUSH has no {name} entry.");
        var count = entry.UserData0;
        if (count < 0 || (long)count * elementSize != entry.DataSize)
        {
            throw new InvalidDataException($"SPLINEBRUSH {name}: {entry.DataSize} bytes do not hold {count} elements of {elementSize}.");
        }

        var data = file.ReadData(entry);
        var items = new T[count];
        for (var i = 0; i < count; i++)
        {
            items[i] = read(data.AsSpan(i * elementSize, elementSize));
        }

        return items;
    }

    private static Vector3 Vector(ReadOnlySpan<byte> span, int offset) =>
        new(Single(span, offset), Single(span, offset + 4), Single(span, offset + 8));

    private static float Single(ReadOnlySpan<byte> span, int offset) =>
        BinaryPrimitives.ReadSingleLittleEndian(span[offset..]);
}
