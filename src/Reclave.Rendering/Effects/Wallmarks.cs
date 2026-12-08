using System.Numerics;
using System.Runtime.CompilerServices;
using Reclave.Engine.Client;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;

namespace Reclave.Rendering;

/// <summary>
/// The permanent wallmarks of a world (the context +440 of MXR.dll's CXR_Model_BSP wallmark interface,
/// analysis/work/stage57/research-light-marks.md §2; part 5.7, fork 3 — the original's projection):
/// each mark is cut out of the faces of model 0 it covers (100C5CA0 → 100C53B0) — faces of surfaces
/// without nowallmark, facing the mark (n · Z ≥ 0.1), their plane within the tolerance of its place —
/// as polygons clipped to each face and to the layer ±tolerance along Z, every clipped polygon a
/// record of a ring of 384 vertices and 95 records, the oldest going first. Alpha falls with the
/// distance from the mark's plane and with the slant of the face. They draw after the opaque world
/// (priority 8) with the surface's depth offset, both sides. Curved brushes of a model with portal
/// leaves take marks too: each cell of a face's physics grid in the box is cut as two triangles when
/// the point one unit out of the cell's centre along Z lies in a portal leaf.
/// </summary>
public sealed class Wallmarks
{
    /// <summary>The ring's vertices (the interface is made with 384, GW:100C5E10).</summary>
    public const int RingVertices = 384;

    /// <summary>The ring's records, 384 / 4 less the one kept empty.</summary>
    public const int RingRecords = RingVertices / 4 - 1;

    private const float Priority = 8;
    private const int PolygonOffsetFlag = 0x8000;

    // The curved brushes of each model as marks see them, built on first use.
    private static readonly ConditionalWeakTable<BspModel, CurvedBrush[]> Curved = [];
    // Модель неизменна: рамки лиц вычисляются один раз, тени проверяют их каждый кадр.
    private static readonly ConditionalWeakTable<BspModel, FaceBounds[]> Bounds = [];

    private readonly Queue<Record> _records = new();
    private int _vertices;

    // ReviewV4 #242 (#151): the ring keeps the vertices themselves, as the original's does -
    // a record is a run of them, so a projection (every character's shadow, every frame)
    // allocates no array or polygon per clipped face. The live records are the _vertices
    // slots just before _head; a new run never reaches them, since the oldest leave first.
    private readonly MarkPoint[] _ring = new MarkPoint[RingVertices];
    private int _head;

    /// <summary>The records now in the ring.</summary>
    public int Count => _records.Count;

    public void Clear()
    {
        _records.Clear();
        _vertices = 0;
        _head = 0;
    }

    // ReviewV4 #242 (#151): the clip lists of one projection, lent to every Cut of an
    // Add - a mark's faces clip one after another, never nested.
    private readonly List<Point> _clipA = [];
    private readonly List<Point> _clipB = [];

    /// <summary>Projects a mark onto <paramref name="model"/> and adds its polygons to the ring.</summary>
    public void Add(BspModel model, in WallmarkRequest request, SurfaceMaterial? material) =>
        Project(model, request, new Target(null, this, material, _clipA, _clipB));

    /// <summary>The ring's polygons into the frame, each a fan in the reverse order, as 100C4B60 gives them.</summary>
    public void Emit(DynamicGeometry geometry, bool enabled = true, Func<Reclave.Engine.Physics.Box3, bool>? visible = null)
    {
        if (!enabled) { return; }
        foreach (var record in _records)
        {
            if (visible is not null)
            {
                var min = new Vector3(float.MaxValue); var max = new Vector3(float.MinValue);
                for (var i = 0; i < record.Count; i++)
                {
                    var position = PointOf(record, i).Position;
                    min = Vector3.Min(min, position); max = Vector3.Max(max, position);
                }
                // Полигон на плоскости стены: единица наружу включает тот же лист, что и проекция.
                var padding = new Vector3(1 + (record.Material?.WavePadding ?? 0));
                if (!visible(new Reclave.Engine.Physics.Box3(min - padding, max + padding))) continue;
            }
            var bias = 0f;
            if (record.Material is { } material && (material.Surface.Flags & (SurfaceFlags)PolygonOffsetFlag) != 0
                && material.Surface.Sequences is [{ KeyFrames: [var first, ..] }, ..])
            {
                // RndrD3D8 10025310: proj[2][2] += units · 0.01 / far — a constant offset of the depth.
                bias = first.PolygonOffset.Y * 0.01f / Math.Max(geometry.View.Far, 1);
            }

            geometry.Begin(record.Material, new DrawPriority(false, Priority, PointOf(record, 0).Position), record.Time, depthBias: bias);
            var at = geometry.Reserve(record.Count);
            for (var i = 0; i < record.Count; i++)
            {
                var point = PointOf(record, i);
                geometry.Vertex(point.Position, point.Uv, point.Color, record.Normal);
            }

            for (var i = record.Count - 1; i >= 2; i--)
            {
                geometry.Triangle(at, at + i, at + i - 1);
            }
        }
    }

    private ref readonly MarkPoint PointOf(in Record record, int index) => ref _ring[(record.Start + index) % RingVertices];

    // AddVertices 100C5110: the oldest records leave until the new one fits.
    private void Push(SurfaceMaterial? material, List<Point> polygon, in Shade shade, float time)
    {
        var count = polygon.Count;
        if (count > RingVertices)
        {
            return;
        }

        while (_records.Count > 0 && (_vertices + count > RingVertices || _records.Count >= RingRecords))
        {
            _vertices -= _records.Dequeue().Count;
        }

        var start = _head;
        for (var i = 0; i < count; i++)
        {
            _ring[(start + i) % RingVertices] = shade.Of(polygon[i]);
        }

        _head = (start + count) % RingVertices;
        _records.Enqueue(new Record(material, start, count, shade.Normal, time));
        _vertices += count;
    }

    /// <summary>100C5CA0 over the flat faces of <paramref name="model"/>.</summary>
    internal static void Project(BspModel model, in WallmarkRequest request, List<Polygon> result)
        => Project(model, request, new Target(result, null, null, [], []));

    private static void Project(BspModel model, in WallmarkRequest request, in Target target)
    {
        var m = request.Matrix;
        var axisX = new Vector3(m.M11, m.M12, m.M13);
        var axisY = new Vector3(m.M21, m.M22, m.M23);
        var axisZ = new Vector3(m.M31, m.M32, m.M33);
        var place = m.Translation;
        var half = request.Size * 0.5f;
        var tolerance = request.Tolerance;

        // The world box of the mark's local box (±size/2, ±size/2, ±tolerance).
        var extent = (Vector3.Abs(axisX) * half) + (Vector3.Abs(axisY) * half) + (Vector3.Abs(axisZ) * tolerance);
        var min = place - extent;
        var max = place + extent;
        Span<Vector3> face = stackalloc Vector3[64];
        var bounds = Bounds.GetValue(model, FaceBounds.Of);
        for (var f = 0; f < model.Faces.Count; f++)
        {
            var bspFace = model.Faces[f];
            if ((bspFace.Flags & BspFace.DrawnFlag) == 0 || bspFace.VertexCount < 3 || bspFace.VertexCount > face.Length || (uint)bspFace.Surface >= (uint)model.Surfaces.Count
                || (model.Surfaces[bspFace.Surface].Flags & SurfaceFlags.NoWallmark) != 0 || !Touches(min, max, bounds[f].Min, bounds[f].Max))
            {
                continue;
            }

            for (var i = 0; i < bspFace.VertexCount; i++)
            {
                face[i] = model.Vertices[model.VertexIndices[bspFace.FirstIndex + i]];
            }

            // 100C5CA0 checks the face's plane, 100C53B0 again the plane of its first three vertices.
            var plane = model.Planes[bspFace.Plane];
            if (((request.Flags & 4) == 0 && Vector3.Dot(plane.Normal, axisZ) < 0.1f) || Math.Abs(Vector3.Dot(plane.Normal, place) + plane.D) > tolerance)
            {
                continue;
            }

            if (Cut(face[..bspFace.VertexCount], request, axisX, axisY, axisZ, place, target.ClipA, target.ClipB, out var shade) is { } polygon)
            {
                target.Take(polygon, shade, request.Time);
            }
        }

        // Curved brushes: only a model with portal leaves links them (100A9690).
        if (model.PortalLeafCount > 0)
        {
            foreach (var brush in Curved.GetValue(model, CurvedBrush.Of))
            {
                if (!Touches(min, max, brush.Min, brush.Max))
                {
                    continue;
                }

                foreach (var curved in brush.Faces)
                {
                    if ((uint)curved.Surface >= (uint)model.Surfaces.Count || (model.Surfaces[curved.Surface].Flags & SurfaceFlags.NoWallmark) != 0
                        || !Touches(min, max, curved.Min, curved.Max))
                    {
                        continue;
                    }

                    CutCurved(curved, min, max, request, model, null, target);
                }
            }
        }
    }

    /// <summary>
    /// The cells of a curved face in the box (100595D0), each as two triangles of its corners (10050F50)
    /// when the point one unit out of its centre along Z lies in a portal leaf (100C0FC0).
    /// </summary>
    internal static void CutCurved(CurvedFace face, Vector3 min, Vector3 max, in WallmarkRequest request, Func<Vector3, bool> inLeaf, List<Polygon> result)
        => CutCurved(face, min, max, request, null, inLeaf, new Target(result, null, null, [], []));

    // The leaf test is the model's own (LeafOf), or the tests' stand-in: no closure per face per projection.
    private static void CutCurved(CurvedFace face, Vector3 min, Vector3 max, in WallmarkRequest request, BspModel? model, Func<Vector3, bool>? inLeaf, in Target target)
    {
        var m = request.Matrix;
        var axisX = new Vector3(m.M11, m.M12, m.M13);
        var axisY = new Vector3(m.M21, m.M22, m.M23);
        var axisZ = new Vector3(m.M31, m.M32, m.M33);
        var place = m.Translation;
        Span<Vector3> triangle = stackalloc Vector3[3];
        for (var i = 0; i < face.Columns; i++)
        {
            for (var j = 0; j < face.Rows; j++)
            {
                var c00 = face.Point(i, j);
                var c10 = face.Point(i + 1, j);
                var c11 = face.Point(i + 1, j + 1);
                var c01 = face.Point(i, j + 1);
                var cellMin = Vector3.Min(Vector3.Min(c00, c10), Vector3.Min(c11, c01));
                var cellMax = Vector3.Max(Vector3.Max(c00, c10), Vector3.Max(c11, c01));
                if (cellMax.X < min.X || cellMax.Y < min.Y || cellMax.Z < min.Z || cellMin.X > max.X || cellMin.Y > max.Y || cellMin.Z > max.Z)
                {
                    continue;
                }

                var outside = ((c00 + (c10 + c11 + c01)) * 0.25f) + axisZ;
                if (model is not null ? LeafOf(model, outside) < 0 : !inLeaf!(outside))
                {
                    continue;
                }

                (triangle[0], triangle[1], triangle[2]) = (c11, c10, c00);
                if (Cut(triangle, request, axisX, axisY, axisZ, place, target.ClipA, target.ClipB, out var shade) is { } first)
                {
                    target.Take(first, shade, request.Time);
                }

                (triangle[0], triangle[1], triangle[2]) = (c01, c11, c00);
                if (Cut(triangle, request, axisX, axisY, axisZ, place, target.ClipA, target.ClipB, out shade) is { } second)
                {
                    target.Take(second, shade, request.Time);
                }
            }
        }
    }

    // 100C0FC0: the portal leaf of a point, down from node 1 to a structural leaf; -1 in solid space.
    private static int LeafOf(BspModel model, Vector3 point)
    {
        var index = 1;
        for (var depth = 0; depth < model.Nodes.Count && index > 0 && index < model.Nodes.Count; depth++)
        {
            var node = model.Nodes[index];
            if (node.IsStructuralLeaf)
            {
                return node.PortalLeaf;
            }

            if (node.IsLeaf)
            {
                return -1;
            }

            var plane = model.Planes[node.Plane];
            index = Vector3.Dot(plane.Normal, point) + plane.D < 0 ? node.Back : node.Front;
        }

        return -1;
    }

    // The original's box tests of brushes and faces: the box's max beyond the other's min, its min not beyond the other's max.
    private static bool Touches(Vector3 min, Vector3 max, Vector3 otherMin, Vector3 otherMax) =>
        max.X > otherMin.X && max.Y > otherMin.Y && max.Z > otherMin.Z && min.X <= otherMax.X && min.Y <= otherMax.Y && min.Z <= otherMax.Z;

    /// <summary>100C53B0 for one polygon given by its vertices, clockwise seen from the side it faces.</summary>
    internal static Polygon? CutFace(ReadOnlySpan<Vector3> face, in WallmarkRequest request)
    {
        var m = request.Matrix;
        return Cut(face, request, new Vector3(m.M11, m.M12, m.M13), new Vector3(m.M21, m.M22, m.M23), new Vector3(m.M31, m.M32, m.M33), m.Translation, [], [], out var shade) is { } polygon
            ? shade.PolygonOf(polygon) : null;
    }

    /// <summary>
    /// 10063D20: the plane through a, b, c with the normal (b − a) × (c − a) in the x87's doubles stored
    /// as floats, normalized as 1002B3D0 does (zero stays zero), and d = −n · a.
    /// </summary>
    internal static (Vector3 Normal, float D) PlaneOf(Vector3 a, Vector3 b, Vector3 c)
    {
        var e1x = b.X - (double)a.X;
        var e1y = b.Y - a.Y;
        var e1z = b.Z - a.Z;
        var e2x = c.X - a.X;
        var e2y = c.Y - a.Y;
        var e2z = c.Z - (double)a.Z;
        var cross = new Vector3((float)((e2z * e1y) - (e2y * (double)e1z)), (float)((e1z * (double)e2x) - ((float)e2z * e1x)), (float)((e2y * e1x) - (e2x * (double)e1y)));
        var normal = DynamicGeometry.Normalize87(cross);
        return (normal, (float)-((normal.Z * (double)a.Z) + (normal.Y * (double)a.Y) + (a.X * (double)normal.X)));
    }

    // 100C53B0: one polygon, its plane through vertices 0, 2, 1. The cut lands in one of
    // the two lent lists (valid until the next Cut); the shade colours its points.
    private static List<Point>? Cut(ReadOnlySpan<Vector3> face, in WallmarkRequest request, Vector3 axisX, Vector3 axisY, Vector3 axisZ, Vector3 place, List<Point> first, List<Point> second, out Shade shade)
    {
        shade = default;
        if (face.Length < 3)
        {
            return null;
        }

        var (normal, d) = PlaneOf(face[0], face[2], face[1]);
        var both = (request.Flags & 4) != 0;
        var facing = Vector3.Dot(normal, axisZ);
        if (both)
        {
            if (Math.Abs(facing) < 0.000099999997f)
            {
                facing = 0.000099999997f;
            }
        }
        else if (facing < 0.1f)
        {
            return null;
        }

        var distance = Vector3.Dot(normal, place) + d;
        var tolerance = request.Tolerance;
        if (Math.Abs(distance) > tolerance)
        {
            return null;
        }

        // The mark's axes and place projected along Z onto the face's plane.
        var k = -1.0 / facing;
        var centre = place + (axisZ * (float)(distance * k));
        var x = axisX + (axisZ * (float)(Vector3.Dot(normal, axisX) * k));
        var y = axisY + (axisZ * (float)(Vector3.Dot(normal, axisY) * k));
        var size = request.Size;
        var p0 = centre - (x * (size * 0.5f)) - (y * (size * 0.5f));
        var p1 = p0 + (x * size);
        var p2 = p1 + (y * size);
        var p3 = p2 - (x * size);
        var polygon = first;
        polygon.Clear();
        polygon.Add(new Point(p0, new Vector2(1, 0)));
        polygon.Add(new Point(p1, new Vector2(0, 0)));
        polygon.Add(new Point(p2, new Vector2(0, 1)));
        polygon.Add(new Point(p3, new Vector2(1, 1)));

        // The fence: each edge's plane through the edge and the normal, the inside the face's; the layer ±tolerance along Z.
        var centroid = Vector3.Zero;
        foreach (var p in face)
        {
            centroid += p;
        }

        centroid /= face.Length;
        for (var i = 0; i < face.Length && polygon.Count >= 3; i++)
        {
            var a = face[i];
            var b = face[(i + face.Length - 1) % face.Length];
            var edgeNormal = Vector3.Cross(b - a, normal);
            if (edgeNormal.LengthSquared() == 0)
            {
                continue;
            }

            edgeNormal = Vector3.Normalize(edgeNormal);
            if (Vector3.Dot(edgeNormal, centroid - a) > 0)
            {
                edgeNormal = -edgeNormal;
            }

            polygon = Clip(polygon, edgeNormal, -Vector3.Dot(edgeNormal, a), ReferenceEquals(polygon, first) ? second : first);
        }

        if (polygon.Count >= 3)
        {
            polygon = Clip(polygon, axisZ, -Vector3.Dot(axisZ, place + (axisZ * tolerance)), ReferenceEquals(polygon, first) ? second : first);
        }

        if (polygon.Count >= 3)
        {
            polygon = Clip(polygon, -axisZ, Vector3.Dot(axisZ, place - (axisZ * tolerance)), ReferenceEquals(polygon, first) ? second : first);
        }

        if (polygon.Count < 3)
        {
            return null;
        }

        shade = new Shade(normal, (1.0 - facing) * (1.0 - facing), place, axisZ, tolerance, request.Flags);
        return polygon;
    }

    // MCCDyn 10058080: расстояния округляются в float; пересечение требует
    // разных сторон за допуском 1e-4. Координаты и UV интерполируются через
    // разность в x87, без SIMD Lerp, который может создать лишний полигон.
    private static List<Point> Clip(List<Point> polygon, Vector3 normal, float d, List<Point> scratch)
    {
        const float epsilon = 0.000099999997f;
        // ReviewV4 #242 (#151 rest): clip distances are scratch - the stack serves
        // every polygon a mark produces, no per-clip heap array per face per frame.
        Span<float> distances = polygon.Count <= 64 ? stackalloc float[polygon.Count] : new float[polygon.Count];
        var inside = false;
        var outside = false;
        for (var i = 0; i < polygon.Count; i++)
        {
            var distance = (float)(Dot87(normal, polygon[i].Position) + d);
            distances[i] = distance;
            inside |= distance <= 0;
            outside |= distance > 0;
        }

        if (!inside) { scratch.Clear(); return scratch; }
        if (!outside) { return polygon; }
        scratch.Clear();
        var result = scratch;
        for (var i = 0; i < polygon.Count; i++)
        {
            var previous = (i + polygon.Count - 1) % polygon.Count;
            var a = polygon[previous];
            var b = polygon[i];
            var da = distances[previous];
            var db = distances[i];
            if (da < epsilon)
            {
                result.Add(a);
            }

            if ((da < -epsilon && db > epsilon) || (da >= epsilon && db < -epsilon))
            {
                var delta = b.Position - a.Position;
                var denominator = Dot87(normal, delta);
                if (denominator == 0) { continue; }
                var t = (-1.0 / denominator) * da;
                var position = new Vector3((float)((delta.X * t) + a.Position.X),
                    (float)((delta.Y * t) + a.Position.Y), (float)((delta.Z * t) + a.Position.Z));
                var uv = new Vector2((float)(((b.Uv.X - (double)a.Uv.X) * t) + a.Uv.X),
                    (float)(((b.Uv.Y - (double)a.Uv.Y) * t) + a.Uv.Y));
                result.Add(new Point(position, uv));
            }
        }

        return result;
    }

    private static double Dot87(Vector3 normal, Vector3 point) =>
        (normal.Z * (double)point.Z) + (normal.Y * (double)point.Y) + (normal.X * (double)point.X);

    private readonly record struct Point(Vector3 Position, Vector2 Uv);

    /// <summary>A vertex of a mark: its place, UV and colour.</summary>
    public readonly record struct MarkPoint(Vector3 Position, Vector2 Uv, uint Color);

    /// <summary>A clipped polygon of a mark and its face's normal.</summary>
    public sealed record Polygon(MarkPoint[] Points, Vector3 Normal);

    private readonly record struct FaceBounds(Vector3 Min, Vector3 Max)
    {
        public static FaceBounds[] Of(BspModel model) => [.. model.Faces.Select(face =>
        {
            var min = new Vector3(float.MaxValue); var max = new Vector3(float.MinValue);
            for (var i = 0; i < face.VertexCount; i++)
            {
                var point = model.Vertices[model.VertexIndices[face.FirstIndex + i]];
                min = Vector3.Min(min, point); max = Vector3.Max(max, point);
            }
            return new FaceBounds(min, max);
        })];
    }

    // A run of Count ring vertices from Start (wrapping past the end) and its face's normal.
    private readonly record struct Record(SurfaceMaterial? Material, int Start, int Count, Vector3 Normal, float Time);

    // How a cut polygon's points are coloured. Alpha by the distance from the mark's plane and
    // by the slant: (1 − clamp(|(P − T)·Z| / tol)) · (1 − (1 − n·Z)⁴) · 255; Slant is (1 − n·Z)².
    private readonly record struct Shade(Vector3 Normal, double Slant, Vector3 Place, Vector3 AxisZ, float Tolerance, int Flags)
    {
        public MarkPoint Of(in Point p)
        {
            uint color;
            if ((Flags & 1) != 0)
            {
                color = 0xFFFFFFFF;
            }
            else
            {
                var t = Math.Abs(Vector3.Dot(p.Position - Place, AxisZ)) / (double)Tolerance;
                var alpha = (int)((1.0 - ((Math.Abs(t) - Math.Abs(t - 1.0) + 1.0) * 0.5)) * (1.0 - (Slant * Slant)) * 255.0);
                color = (Flags & 2) != 0 ? unchecked((uint)((65793 * alpha) - 0x1000000)) : ((uint)alpha << 24) + 0xFFFFFF;
            }

            return new MarkPoint(p.Position, p.Uv, color);
        }

        public Polygon PolygonOf(List<Point> polygon)
        {
            var points = new MarkPoint[polygon.Count];
            for (var i = 0; i < points.Length; i++) { points[i] = Of(polygon[i]); }
            return new Polygon(points, Normal);
        }
    }

    // Where a projection's polygons go: straight into a ring (Add, no allocation), or as
    // polygons into a list (the static entries the tests read). The clip lists are lent.
    private readonly struct Target(List<Polygon>? list, Wallmarks? ring, SurfaceMaterial? material, List<Point> clipA, List<Point> clipB)
    {
        public List<Point> ClipA => clipA;
        public List<Point> ClipB => clipB;

        public void Take(List<Point> polygon, in Shade shade, float time)
        {
            if (ring is not null) { ring.Push(material, polygon, shade, time); }
            else { list!.Add(shade.PolygonOf(polygon)); }
        }
    }

    /// <summary>A face of a curved brush as marks see it: its physics grid (cell (i, j) between points (i, j) and (i + 1, j + 1)), bounds and surface.</summary>
    internal sealed class CurvedFace(int columns, int rows, Vector3[] points, Vector3 min, Vector3 max, int surface)
    {
        public int Columns => columns;

        public int Rows => rows;

        public Vector3 Min => min;

        public Vector3 Max => max;

        public int Surface => surface;

        public Vector3 Point(int i, int j) => points[(i * (rows + 1)) + j];

        /// <summary>The grid of <see cref="SplineBrush.GridLevels"/> at u = i / columns, v = j / rows.</summary>
        public static CurvedFace Of(SplineBrush brush, int face)
        {
            var (levelU, levelV) = brush.GridLevels(face);
            int columns = 1 << levelU, rows = 1 << levelV;
            var points = new Vector3[(columns + 1) * (rows + 1)];
            for (var i = 0; i <= columns; i++)
            {
                for (var j = 0; j <= rows; j++)
                {
                    points[(i * (rows + 1)) + j] = brush.Evaluate(face, i / (float)columns, j / (float)rows);
                }
            }

            var (min, max) = brush.SampledBounds(face);
            return new CurvedFace(columns, rows, points, min, max, brush.Faces[face].Surface);
        }
    }

    private sealed record CurvedBrush(Vector3 Min, Vector3 Max, CurvedFace[] Faces)
    {
        public static CurvedBrush[] Of(BspModel model) =>
        [
            .. model.SplineBrushes.Select(brush =>
            {
                var faces = Enumerable.Range(0, brush.Faces.Count).Select(f => CurvedFace.Of(brush, f)).ToArray();
                var min = faces.Aggregate(new Vector3(float.MaxValue), (m, f) => Vector3.Min(m, f.Min));
                var max = faces.Aggregate(new Vector3(float.MinValue), (m, f) => Vector3.Max(m, f.Max));
                return new CurvedBrush(min, max, faces);
            }),
        ];
    }
}
