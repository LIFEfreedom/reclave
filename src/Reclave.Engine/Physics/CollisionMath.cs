using System.Numerics;
using Reclave.Formats.Models;

namespace Reclave.Engine.Physics;

/// <summary>
/// Contact tests of polygons and triangles that the BSP model and curved brushes share, ported from
/// MXR.dll with the engine's constants and orders of evaluation, including its quirks.
/// </summary>
public static class CollisionMath
{
    /// <summary>A plane with the normal n through a point (MXR.dll 1003F830).</summary>
    public static Plane PlaneThrough(Vector3 normal, Vector3 point) => new(normal, -Vector3.Dot(normal, point));

    /// <summary>The plane through three points, normal (b − a) × (c − a) made unit (10063D20).</summary>
    public static Plane PlaneOf(Vector3 a, Vector3 b, Vector3 c) => PlaneThrough(SafeNormalize(Vector3.Cross(b - a, c - a)), a);

    /// <summary>The engine's normalize: a zero vector stays zero (1002B3D0).</summary>
    public static Vector3 SafeNormalize(Vector3 v)
    {
        var length = v.Length();
        return length == 0 ? Vector3.Zero : v * (1 / length);
    }

    public static float Distance(in Plane plane, Vector3 point) => Vector3.Dot(plane.Normal, point) + plane.D;

    /// <summary>
    /// Intersects a segment in a skeleton node's local space with a convex XMD body. The inside is
    /// the non-positive side of every plane. A segment starting inside hits immediately, matching
    /// CXR_ThinSolid::IntersectLine (MXR.dll 100A4DA0).
    /// </summary>
    public static bool SegmentSolid(XmdSolid solid, Vector3 start, Vector3 end, out SolidHit hit) =>
        SegmentSolid(solid, start, end, 0, out hit);

    /// <summary>
    /// The same with the body grown by <paramref name="radius"/> on every plane: a segment that
    /// passes within the radius of the body hits it. The contact keeps the body's own plane and
    /// hit code; a segment starting inside the grown body hits at its start.
    /// </summary>
    public static bool SegmentSolid(XmdSolid solid, Vector3 start, Vector3 end, float radius, out SolidHit hit)
    {
        const float epsilon = 1e-5f;
        var enter = 0f;
        var exit = 1f;
        var enterPlane = -1;
        for (var i = 0; i < solid.Planes.Count; i++)
        {
            var plane = solid.Planes[i];
            var from = Distance(plane, start) - radius;
            var to = Distance(plane, end) - radius;
            if (from > epsilon && to > epsilon)
            {
                hit = default;
                return false;
            }

            if (from > epsilon)
            {
                var fraction = from / (from - to);
                if (fraction > enter)
                {
                    enter = fraction;
                    enterPlane = i;
                }
            }
            else if (to > epsilon)
            {
                exit = MathF.Min(exit, from / (from - to));
            }

            if (enter > exit)
            {
                hit = default;
                return false;
            }
        }

        var point = Vector3.Lerp(start, end, enter);
        if (enterPlane < 0)
        {
            var nearest = float.MaxValue;
            for (var i = 0; i < solid.Planes.Count; i++)
            {
                var distance = MathF.Abs(Distance(solid.Planes[i], point));
                if (distance < nearest)
                {
                    nearest = distance;
                    enterPlane = i;
                }
            }
        }

        if (enterPlane < 0)
        {
            hit = default;
            return false;
        }

        hit = new SolidHit(enter, point, solid.Planes[enterPlane], solid.Node, solid.HitCode);
        return true;
    }

    /// <summary>
    /// A sphere against a convex polygon (MXR.dll 100CCBC0; BSP faces 100CD510 do the same): the
    /// polygon's plane must be within the radius, then each edge either has the centre on its inner
    /// side or gives a contact with the edge or its vertex. The centre over the polygon touches in its
    /// projection with the polygon's plane — on either side; otherwise the nearest edge or vertex
    /// touches with a plane from it to the centre. A vertex found too far keeps the previous vertex
    /// for the next edge, and an edge found too far ends the test with no contact, as in the engine.
    /// With info, fills Distance (contact distance − radius), the plane and the local point.
    /// </summary>
    public static bool SpherePolygon(ReadOnlySpan<Vector3> vertices, in Plane plane, Vector3 center, float radius, bool wantInfo, ref CollisionInfo info)
    {
        var d = Distance(plane, center);
        if (-radius > d || d > radius)
        {
            return false;
        }

        var count = vertices.Length;
        var best = radius + radius;
        var inside = 0u;
        var contact = false;
        var contactPlane = default(Plane);
        var contactPoint = default(Vector3);
        var previous = vertices[count - 1];
        for (var i = 0; i < count; i++)
        {
            var current = vertices[i];
            var w = center - current;
            var e = previous - current;
            var cross = Vector3.Cross(w, e);
            var edgeLengthSquared = e.LengthSquared();
            var lineDistance = cross.Length() / MathF.Sqrt(edgeLengthSquared);
            if (Vector3.Dot(cross, plane.Normal) <= 0)
            {
                inside |= 1u << i;
                previous = current;
                continue;
            }

            var t = Vector3.Dot(e, w) / edgeLengthSquared;
            if (t < 0)
            {
                var distance = w.Length();
                if (distance > radius)
                {
                    continue;
                }

                if (!wantInfo)
                {
                    return true;
                }

                if (distance < best)
                {
                    best = distance;
                    contactPlane = PlaneThrough(SafeNormalize(w), current);
                    contactPoint = current;
                }

                contact = true;
                previous = current;
                continue;
            }

            if (t > 1)
            {
                var toPrevious = center - previous;
                var distance = toPrevious.Length();
                if (distance > radius)
                {
                    continue;
                }

                if (!wantInfo)
                {
                    return true;
                }

                if (distance < best)
                {
                    best = distance;
                    contactPlane = PlaneThrough(SafeNormalize(toPrevious), previous);
                    contactPoint = previous;
                }

                contact = true;
                previous = current;
                continue;
            }

            var edgeDistance = MathF.Abs(lineDistance);
            if (edgeDistance > radius)
            {
                return false;
            }

            if (!wantInfo)
            {
                return true;
            }

            if (edgeDistance < best)
            {
                best = edgeDistance;
                var projection = e * (Vector3.Dot(w, e) / edgeLengthSquared);
                contactPlane = PlaneThrough(SafeNormalize(w - projection), current);
                contactPoint = current + (e * t);
            }

            contact = true;
            previous = current;
        }

        // 1 << count wraps at 32 vertices on x86 and in C# alike: such a polygon is never "inside".
        var all = (1u << count) - 1;
        if (!wantInfo)
        {
            return contact || inside == all;
        }

        if (inside == all)
        {
            info.IsHit = true;
            info.Plane = plane;
            info.Distance = MathF.Abs(d) - radius;
            info.LocalPoint = center - (plane.Normal * d);
            info.Velocity = Vector3.Zero;
            return true;
        }

        if (contact)
        {
            info.IsHit = true;
            info.Distance = best - radius;
            info.Plane = contactPlane;
            info.LocalPoint = contactPoint;
            info.Velocity = Vector3.Zero;
            return true;
        }

        return false;
    }

    /// <summary>
    /// A segment against a triangle from either side (MXR.dll 10059790 with its last argument 1): the
    /// ends on opposite sides of the plane through <paramref name="a"/>, <paramref name="b"/>,
    /// <paramref name="c"/> (an end on it counts), and the end inside the three planes through the
    /// start and each edge. The point is where the segment meets the triangle's plane.
    /// </summary>
    public static bool SegmentTriangle(Vector3 p0, Vector3 p1, Vector3 a, Vector3 b, Vector3 c, out Vector3 point)
    {
        point = default;
        var plane = PlaneOf(a, b, c);
        Plane edge0, edge1, edge2;
        if (Distance(plane, p0) <= 0)
        {
            if (Distance(plane, p1) < 0)
            {
                return false;
            }

            edge0 = PlaneOf(p0, a, b);
            edge1 = PlaneOf(p0, b, c);
            edge2 = PlaneOf(p0, c, a);
        }
        else
        {
            if (Distance(plane, p1) > 0)
            {
                return false;
            }

            edge0 = PlaneOf(p0, b, a);
            edge1 = PlaneOf(p0, c, b);
            edge2 = PlaneOf(p0, a, c);
        }

        if (Distance(edge0, p1) < 0 || Distance(edge1, p1) < 0 || Distance(edge2, p1) < 0)
        {
            return false;
        }

        // 10062C80: the start itself when the segment runs along the plane.
        var direction = p1 - p0;
        var along = Vector3.Dot(plane.Normal, direction);
        point = along == 0 ? p0 : p0 + (direction * (Distance(plane, p0) * (-1 / along)));
        return true;
    }

    /// <summary>
    /// Whether a triangle and a box are apart, and by which axis (MXR.dll 100EA690, Eberly's test):
    /// 0 — they overlap; 1 — the triangle's normal; 2–4 — box axis 0–2; 5–13 — box axis i × edge j
    /// for i = (k − 5) / 3 and edges V1 − V0, V2 − V0, V2 − V1.
    /// </summary>
    public static int TriangleBoxSeparation(Vector3 v0, Vector3 v1, Vector3 v2, in OrientedBox box) =>
        TriangleBoxSeparation(new Vector3D(v0), new Vector3D(v1), new Vector3D(v2), box);

    internal static int TriangleBoxSeparation(in Vector3D v0, in Vector3D v1, in Vector3D v2, in OrientedBox box)
    {
        var e0 = v1 - v0;
        var e1 = v2 - v0;
        var n = Vector3D.Cross(e0, e1);
        var d = v0 - new Vector3D(box.Center);
        var a0 = new Vector3D(box.AxisX);
        var a1 = new Vector3D(box.AxisY);
        var a2 = new Vector3D(box.AxisZ);
        double x0 = box.Extents.X, x1 = box.Extents.Y, x2 = box.Extents.Z;

        var na0 = Vector3D.Dot(n, a0);
        var na1 = Vector3D.Dot(n, a1);
        var na2 = Vector3D.Dot(n, a2);
        if (Math.Abs(x2 * na2) + Math.Abs(x1 * na1) + Math.Abs(x0 * na0) < Math.Abs(Vector3D.Dot(n, d)))
        {
            return 1;
        }

        var e0a0 = Vector3D.Dot(e0, a0);
        var e1a0 = Vector3D.Dot(e1, a0);
        if (ApartOnAxis(Vector3D.Dot(d, a0), e0a0, e1a0, x0))
        {
            return 2;
        }

        var e0a1 = Vector3D.Dot(e0, a1);
        var e1a1 = Vector3D.Dot(e1, a1);
        if (ApartOnAxis(Vector3D.Dot(d, a1), e0a1, e1a1, x1))
        {
            return 3;
        }

        var e0a2 = Vector3D.Dot(e0, a2);
        var e1a2 = Vector3D.Dot(e1, a2);
        if (ApartOnAxis(Vector3D.Dot(d, a2), e0a2, e1a2, x2))
        {
            return 4;
        }

        // Axes box axis × edge: the triangle projects to {p, p + s} (the third vertex coincides).
        var p = Vector3D.Dot(Vector3D.Cross(a0, e0), d);
        if (ApartOnEdgeAxis(p, na0, Math.Abs(x2 * e0a1) + Math.Abs(x1 * e0a2)))
        {
            return 5;
        }

        var q = Vector3D.Dot(Vector3D.Cross(a0, e1), d);
        if (ApartOnEdgeAxis(q, -na0, Math.Abs(x2 * e1a1) + Math.Abs(x1 * e1a2)))
        {
            return 6;
        }

        if (ApartOnEdgeAxis(q - p, -na0, Math.Abs(x2 * (e1a1 - e0a1)) + Math.Abs(x1 * (e1a2 - e0a2))))
        {
            return 7;
        }

        p = Vector3D.Dot(Vector3D.Cross(a1, e0), d);
        if (ApartOnEdgeAxis(p, na1, Math.Abs(x2 * e0a0) + Math.Abs(x0 * e0a2)))
        {
            return 8;
        }

        q = Vector3D.Dot(Vector3D.Cross(a1, e1), d);
        if (ApartOnEdgeAxis(q, -na1, Math.Abs(x2 * e1a0) + Math.Abs(x0 * e1a2)))
        {
            return 9;
        }

        if (ApartOnEdgeAxis(q - p, -na1, Math.Abs(x2 * (e1a0 - e0a0)) + Math.Abs(x0 * (e1a2 - e0a2))))
        {
            return 10;
        }

        p = Vector3D.Dot(Vector3D.Cross(a2, e0), d);
        if (ApartOnEdgeAxis(p, na2, Math.Abs(x1 * e0a0) + Math.Abs(x0 * e0a1)))
        {
            return 11;
        }

        q = Vector3D.Dot(Vector3D.Cross(a2, e1), d);
        if (ApartOnEdgeAxis(q, -na2, Math.Abs(x1 * e1a0) + Math.Abs(x0 * e1a1)))
        {
            return 12;
        }

        if (ApartOnEdgeAxis(q - p, -na2, Math.Abs(x1 * (e1a0 - e0a0)) + Math.Abs(x0 * (e1a1 - e0a1))))
        {
            return 13;
        }

        return 0;
    }

    /// <summary>
    /// A moving box against a triangle (MXR.dll 100ECB40): whether the box at the end of the step
    /// overlaps the triangle, and with info, the contact plane. Among the 13 axes along which the box
    /// moves (|axis · m| ≥ 0.001, m — the centre's move), turned against the move, the one with the
    /// least depth the box could have reached this step wins; with none, the axis that parted them at
    /// the start. Distance is the deepest box corner behind the plane minus 0.001, the point the end
    /// centre projected on the plane, Time = clamp(1 − Distance / (n·m), 0, 1), or 1 when the box does
    /// not move onto the plane.
    /// </summary>
    public static bool TriangleBox(Vector3 v0, Vector3 v1, Vector3 v2, in OrientedBox start, in OrientedBox end, bool wantInfo, ref CollisionInfo info)
    {
        var t0 = new Vector3D(v0);
        var t1 = new Vector3D(v1);
        var t2 = new Vector3D(v2);
        if (!wantInfo)
        {
            return TriangleBoxSeparation(t0, t1, t2, end) == 0;
        }

        var e0 = t1 - t0;
        var e1 = t2 - t0;
        var normal = Vector3D.Cross(e0, e1);
        if (normal.LengthSquared() < 0.0001)
        {
            return false;
        }

        var e2 = t2 - t1;
        if (TriangleBoxSeparation(t0, t1, t2, end) != 0)
        {
            return false;
        }

        var move = new Vector3D(end.Center) - new Vector3D(start.Center);
        normal = normal.Normalized();
        var best = -100001.0;
        var plane = default(PlaneD);
        TryAxis(end, t0, t1, t2, move, normal, false, ref best, ref plane);
        TryAxis(end, t0, t1, t2, move, new Vector3D(end.AxisX), false, ref best, ref plane);
        TryAxis(end, t0, t1, t2, move, new Vector3D(end.AxisY), false, ref best, ref plane);
        TryAxis(end, t0, t1, t2, move, new Vector3D(end.AxisZ), false, ref best, ref plane);
        for (var i = 0; i < 3; i++)
        {
            var axis = new Vector3D(end.Axis(i));
            TryAxis(end, t0, t1, t2, move, Vector3D.Cross(axis, e0), true, ref best, ref plane);
            TryAxis(end, t0, t1, t2, move, Vector3D.Cross(axis, e1), true, ref best, ref plane);
            TryAxis(end, t0, t1, t2, move, Vector3D.Cross(axis, e2), true, ref best, ref plane);
        }

        if (best < -100000)
        {
            var separation = TriangleBoxSeparation(t0, t1, t2, start);
            var axis = separation switch
            {
                <= 1 => normal,
                <= 4 => new Vector3D(start.Axis(separation - 2)),
                _ => Vector3D.Cross(new Vector3D(start.Axis((separation - 5) / 3)), ((separation - 5) % 3) switch
                {
                    0 => e0,
                    1 => e1,
                    _ => e2,
                }).Normalized(),
            };

            // 100ECAA0: turned against the move, whatever the depth.
            if (Vector3D.Dot(move, axis) >= 0)
            {
                axis = -axis;
            }

            plane = SupportPlane(axis, t0, t1, t2);
        }

        var contactPlane = new Plane((float)plane.Normal.X, (float)plane.Normal.Y, (float)plane.Normal.Z, (float)plane.D);
        info.IsHit = true;
        info.Plane = contactPlane;
        info.Velocity = Vector3.Zero;
        info.Distance = (float)end.DeepestDistance(contactPlane.Normal, contactPlane.D) - 0.001f;
        info.LocalPoint = end.Center - (contactPlane.Normal * Distance(contactPlane, end.Center));
        info.Point = info.LocalPoint;
        var approach = Vector3D.Dot(plane.Normal, move);
        if (approach >= move.Length() * -0.001000000047497451)
        {
            info.Time = 1;
        }
        else
        {
            var t = 1 - (info.Distance / approach);
            info.Time = (float)((Math.Abs(t) - Math.Abs(t - 1) + 1) * 0.5);
        }

        return true;
    }

    // A box axis: the triangle spans p + {0, d0, d1} against the box's [−x, x].
    private static bool ApartOnAxis(double p, double d0, double d1, double x) =>
        p > x ? p + Math.Min(0, Math.Min(d0, d1)) > x : p < -x && p + Math.Max(0, Math.Max(d0, d1)) < -x;

    // An edge axis: the triangle spans {p, p + s} against [−r, r].
    private static bool ApartOnEdgeAxis(double p, double s, double r) =>
        p > r ? p + s > r : p < -r && p + s < -r;

    // One axis of the contact search (100EC8F0): skipped when shorter than √0.001 or when the box
    // does not move along it; the plane faces the moving box and passes through the triangle's
    // farthest vertex along it; it wins when its depth is within the step's reach and above the best.
    private static void TryAxis(in OrientedBox box, in Vector3D v0, in Vector3D v1, in Vector3D v2, in Vector3D move, Vector3D axis, bool normalize, ref double best, ref PlaneD plane)
    {
        if (axis.LengthSquared() < 0.001000000047497451)
        {
            return;
        }

        if (normalize)
        {
            axis = axis.Normalized();
        }

        var speed = Vector3D.Dot(move, axis);
        if (Math.Abs(speed) < 0.001000000047497451)
        {
            return;
        }

        if (speed > 0)
        {
            axis = -axis;
            speed = -speed;
        }

        var candidate = SupportPlane(axis, v0, v1, v2);
        var depth = DeepestDistance(box, candidate.Normal, candidate.D);
        if (depth >= speed - 0.001000000047497451 && depth > best)
        {
            best = depth;
            plane = candidate;
        }
    }

    // The plane with normal axis through the triangle's vertex farthest along it (100EC840).
    private static PlaneD SupportPlane(in Vector3D axis, in Vector3D v0, in Vector3D v1, in Vector3D v2)
    {
        var top = v0;
        var most = Vector3D.Dot(v0, axis);
        if (Vector3D.Dot(v1, axis) > most)
        {
            top = v1;
            most = Vector3D.Dot(v1, axis);
        }

        if (Vector3D.Dot(v2, axis) > most)
        {
            top = v2;
        }

        return new PlaneD(axis, -Vector3D.Dot(top, axis));
    }

    // 100EDF20: the box's deepest corner against a plane kept in doubles.
    private static double DeepestDistance(in OrientedBox box, in Vector3D normal, double d) =>
        Vector3D.Dot(new Vector3D(box.Center), normal) + d
        - (Math.Abs(Vector3D.Dot(new Vector3D(box.AxisX), normal)) * box.Extents.X)
        - (Math.Abs(Vector3D.Dot(new Vector3D(box.AxisY), normal)) * box.Extents.Y)
        - (Math.Abs(Vector3D.Dot(new Vector3D(box.AxisZ), normal)) * box.Extents.Z);
}

/// <summary>A segment's first contact with an XMD convex body, in the body's node space.</summary>
public readonly record struct SolidHit(float Fraction, Vector3 Point, Plane Plane, int Node, int HitCode);

/// <summary>A vector in double precision, as the engine's box tests keep it.</summary>
internal readonly record struct Vector3D(double X, double Y, double Z)
{
    public Vector3D(Vector3 v)
        : this(v.X, v.Y, v.Z)
    {
    }

    public static Vector3D operator -(in Vector3D a, in Vector3D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    public static Vector3D operator -(in Vector3D a) => new(-a.X, -a.Y, -a.Z);

    public static double Dot(in Vector3D a, in Vector3D b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    public static Vector3D Cross(in Vector3D a, in Vector3D b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    public double LengthSquared() => Dot(this, this);

    public double Length() => Math.Sqrt(LengthSquared());

    /// <summary>The engine's normalize in doubles: a zero vector stays zero (10064160).</summary>
    public Vector3D Normalized()
    {
        var length = Length();
        return length == 0 ? default : new Vector3D(X / length, Y / length, Z / length);
    }
}

/// <summary>A plane in double precision.</summary>
internal readonly record struct PlaneD(Vector3D Normal, double D);
