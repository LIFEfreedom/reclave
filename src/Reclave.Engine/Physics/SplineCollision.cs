using System.Numerics;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;

namespace Reclave.Engine.Physics;

/// <summary>
/// The physics mesh of one face of a curved brush (MXR.dll 10054B70; analysis/engine/collision.md
/// §Кривые браши): the cells of <see cref="SplineBrush.GridLevels"/> over the patch, bounds from
/// <see cref="SplineBrush.SampledBounds"/>.
/// </summary>
internal sealed class SplineCollisionFace
{
    public required int Columns { get; init; }

    public required int Rows { get; init; }

    /// <summary>Patch points (i/Columns, j/Rows), point (i, j) at i·(Rows + 1) + j.</summary>
    public required Vector3[] Points { get; init; }

    /// <summary>Bounds of each cell's four corners, cell (i, j) at i·Rows + j.</summary>
    public required Box3[] Cells { get; init; }

    public required Box3 Bounds { get; init; }

    public required Surface? Surface { get; init; }

    /// <summary>The medium of the surface's base frame: the line and the box test it against their mask.</summary>
    public required MediumFlags Medium { get; init; }

    public Vector3 Point(int i, int j) => Points[(i * (Rows + 1)) + j];
}

/// <summary>A curved brush as physics sees it: its faces' meshes and their union bound.</summary>
internal sealed class SplineCollision
{
    private SplineCollision(SplineCollisionFace[] faces, Box3 bounds)
    {
        Faces = faces;
        Bounds = bounds;
    }

    public SplineCollisionFace[] Faces { get; }

    public Box3 Bounds { get; }

    public static SplineCollision Build(SplineBrush brush, IReadOnlyList<Surface> surfaces)
    {
        var faces = new SplineCollisionFace[brush.Faces.Count];
        var bounds = new Box3(new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (var f = 0; f < faces.Length; f++)
        {
            var face = brush.Faces[f];
            var (levelU, levelV) = brush.GridLevels(f);
            int columns = 1 << levelU, rows = 1 << levelV;
            var points = new Vector3[(columns + 1) * (rows + 1)];
            for (var i = 0; i <= columns; i++)
            {
                for (var j = 0; j <= rows; j++)
                {
                    points[(i * (rows + 1)) + j] = brush.Evaluate(f, i / (float)columns, j / (float)rows);
                }
            }

            var cells = new Box3[columns * rows];
            for (var i = 0; i < columns; i++)
            {
                for (var j = 0; j < rows; j++)
                {
                    var a = points[(i * (rows + 1)) + j];
                    var b = points[((i + 1) * (rows + 1)) + j];
                    var c = points[(i * (rows + 1)) + j + 1];
                    var d = points[((i + 1) * (rows + 1)) + j + 1];
                    cells[(i * rows) + j] = new Box3(Vector3.Min(Vector3.Min(a, b), Vector3.Min(c, d)), Vector3.Max(Vector3.Max(a, b), Vector3.Max(c, d)));
                }
            }

            var (faceMin, faceMax) = brush.SampledBounds(f);
            var faceBounds = new Box3(faceMin, faceMax);

            var surface = face.Surface >= 0 && face.Surface < surfaces.Count ? surfaces[face.Surface] : null;
            faces[f] = new SplineCollisionFace
            {
                Columns = columns,
                Rows = rows,
                Points = points,
                Cells = cells,
                Bounds = faceBounds,
                Surface = surface,
                Medium = surface?.BaseFrame?.Medium.MediumFlags ?? MediumFlags.None,
            };
            bounds = Box3.Union(bounds, faceBounds);
        }

        return new SplineCollision(faces, bounds);
    }

    /// <summary>
    /// A segment against the brush (MXR.dll 1005E150, 10059CF0): bounds first, then faces whose
    /// surface medium meets the mask, cells by bounds, each cell split along its (1, 0)–(0, 1) diagonal
    /// and tested from either side. The earliest contact along the segment wins; the surface of the
    /// contact is left as it was, as in the engine.
    /// </summary>
    public bool IntersectLine(Vector3 p0, Vector3 p1, MediumFlags mask, bool wantInfo, ref CollisionInfo info)
    {
        var segment = new Box3(Vector3.Min(p0, p1), Vector3.Max(p0, p1));
        if (!segment.Overlaps(Bounds))
        {
            return false;
        }

        var found = false;
        foreach (var face in Faces)
        {
            if (face.Surface is null || (face.Medium & mask) == 0 || !segment.Overlaps(face.Bounds))
            {
                continue;
            }

            for (var i = 0; i < face.Columns; i++)
            {
                for (var j = 0; j < face.Rows; j++)
                {
                    if (!segment.Overlaps(face.Cells[(i * face.Rows) + j]))
                    {
                        continue;
                    }

                    var c00 = face.Point(i, j);
                    var c10 = face.Point(i + 1, j);
                    var c01 = face.Point(i, j + 1);
                    var c11 = face.Point(i + 1, j + 1);
                    if (LineTriangle(p0, p1, c00, c10, c01, wantInfo, ref info, ref found) && !wantInfo)
                    {
                        return true;
                    }

                    if (LineTriangle(p0, p1, c10, c11, c01, wantInfo, ref info, ref found) && !wantInfo)
                    {
                        return true;
                    }
                }
            }
        }

        return found;
    }

    /// <summary>
    /// A sphere against the brush (MXR.dll 100CE2E0): bounds, cells, each cell split along its
    /// (0, 0)–(1, 1) diagonal and tested as a polygon; media are not checked. The contact deepest into
    /// its plane wins, with the face's surface.
    /// </summary>
    public bool IntersectSphere(Vector3 center, float radius, bool wantInfo, ref CollisionInfo info)
    {
        var query = new Box3(center - new Vector3(radius), center + new Vector3(radius));
        if (!query.Overlaps(Bounds))
        {
            return false;
        }

        var found = false;
        Span<Vector3> polygon = stackalloc Vector3[3];
        foreach (var face in Faces)
        {
            if (!query.Overlaps(face.Bounds))
            {
                continue;
            }

            for (var i = 0; i < face.Columns; i++)
            {
                for (var j = 0; j < face.Rows; j++)
                {
                    if (!query.Overlaps(face.Cells[(i * face.Rows) + j]))
                    {
                        continue;
                    }

                    var c00 = face.Point(i, j);
                    var c10 = face.Point(i + 1, j);
                    var c01 = face.Point(i, j + 1);
                    var c11 = face.Point(i + 1, j + 1);
                    for (var half = 0; half < 2; half++)
                    {
                        // 100CD1E0 takes (a, b, c) as the polygon {a, c, b} with normal (b − a) × (c − a).
                        var (a, b, c) = half == 0 ? (c00, c10, c11) : (c00, c11, c01);
                        polygon[0] = a;
                        polygon[1] = c;
                        polygon[2] = b;
                        var local = CollisionInfo.Create();
                        if (!CollisionMath.SpherePolygon(polygon, CollisionMath.PlaneOf(a, b, c), center, radius, wantInfo, ref local))
                        {
                            continue;
                        }

                        if (!wantInfo)
                        {
                            return true;
                        }

                        found = true;
                        local.Surface = face.Surface;
                        if (!info.IsHit || (local.IsHit && local.Distance < info.Distance))
                        {
                            info = local;
                        }
                    }
                }
            }
        }

        return found;
    }

    /// <summary>
    /// A moving box against the brush (MXR.dll 100CFF10): the query box (both boxes' bounds grown by
    /// 1) against the brush and faces with the engine's strict and loose edges, faces whose medium meets
    /// the mask, cells split along (0, 0)–(1, 1), each triangle tested at the end of the step. The
    /// earliest contact wins, with the face's surface.
    /// </summary>
    public bool IntersectBox(in OrientedBox start, in OrientedBox end, in Box3 query, MediumFlags mask, bool wantInfo, ref CollisionInfo info)
    {
        if (!LooseOverlap(query, Bounds))
        {
            return false;
        }

        var found = false;
        foreach (var face in Faces)
        {
            if ((face.Medium & mask) == 0 || !LooseOverlap(query, face.Bounds))
            {
                continue;
            }

            for (var i = 0; i < face.Columns; i++)
            {
                for (var j = 0; j < face.Rows; j++)
                {
                    if (!query.Overlaps(face.Cells[(i * face.Rows) + j]))
                    {
                        continue;
                    }

                    var c00 = face.Point(i, j);
                    var c10 = face.Point(i + 1, j);
                    var c01 = face.Point(i, j + 1);
                    var c11 = face.Point(i + 1, j + 1);
                    for (var half = 0; half < 2; half++)
                    {
                        var (a, b, c) = half == 0 ? (c00, c10, c11) : (c00, c11, c01);
                        var local = CollisionInfo.Create();
                        if (!CollisionMath.TriangleBox(a, b, c, start, end, wantInfo, ref local))
                        {
                            continue;
                        }

                        if (!wantInfo)
                        {
                            return true;
                        }

                        found = true;
                        local.Surface = face.Surface;
                        if (!info.IsHit || (local.IsHit && local.Time < info.Time))
                        {
                            info = local;
                        }
                    }
                }
            }
        }

        return found;
    }

    // The box query's test of brush and face bounds: its max strictly above their min, its min at
    // most their max (100CFF10).
    private static bool LooseOverlap(in Box3 query, in Box3 bounds) =>
        query.Max.X > bounds.Min.X && query.Max.Y > bounds.Min.Y && query.Max.Z > bounds.Min.Z &&
        query.Min.X <= bounds.Max.X && query.Min.Y <= bounds.Max.Y && query.Min.Z <= bounds.Max.Z;

    // One triangle of a line test: a contact counts only when it comes before the best one so far.
    private static bool LineTriangle(Vector3 p0, Vector3 p1, Vector3 a, Vector3 b, Vector3 c, bool wantInfo, ref CollisionInfo info, ref bool found)
    {
        if (!CollisionMath.SegmentTriangle(p0, p1, a, b, c, out var point))
        {
            return false;
        }

        if (!wantInfo)
        {
            return true;
        }

        var t = Vector3.Distance(p0, point) / Vector3.Distance(p0, p1);
        if (!info.IsHit || t < info.Time)
        {
            info.LocalPoint = point;
            info.Plane = CollisionMath.PlaneOf(a, b, c);
            info.Distance = CollisionMath.Distance(info.Plane, p1);
            info.Time = t;
            info.IsHit = true;
            found = true;
        }

        return true;
    }
}
