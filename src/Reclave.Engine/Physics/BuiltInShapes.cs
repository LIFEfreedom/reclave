using System.Numerics;

namespace Reclave.Engine.Physics;

/// <summary>
/// The world's own sphere and box models (CXR_PhysicsModel_Sphere / _Box, GameWorld.dll) and the
/// axis-aligned shortcut for two boxes (100A2F30). They test overlap only where the step ends; the
/// contact plane and time come from how the other primitive moved. Their quirks are the engine's:
/// see each method. A box's "local" coordinates use its axes as columns (1010EA60 / 1010EAC0).
/// </summary>
public static class BuiltInShapes
{
    /// <summary>
    /// Two boxes without rotation (100A2F30): overlap of the end positions per axis; the contact axis
    /// is the first one (x, y, z) on which the start positions were apart by more than −0.001, else
    /// the first overlapping by less than a unit; deeper on all three — a hit without info. The normal
    /// points from A towards B, the point is the middle of the centres clamped into both boxes and
    /// set on A's face; Time = clamp(1 − Distance / (m·n), 0, 1) for B's move m relative to A.
    /// </summary>
    public static bool AxisAlignedBoxes(Vector3 aOld, Vector3 aNew, Vector3 bOld, Vector3 bNew, Vector3 sizeA, Vector3 sizeB, bool wantInfo, ref CollisionInfo info)
    {
        var sum = sizeA + sizeB;
        if (MathF.Abs(aNew.X - bNew.X) - sum.X > 0 || MathF.Abs(aNew.Y - bNew.Y) - sum.Y > 0 || MathF.Abs(aNew.Z - bNew.Z) - sum.Z > 0)
        {
            return false;
        }

        if (!wantInfo)
        {
            return true;
        }

        var apart = new Vector3(MathF.Abs(aOld.X - bOld.X), MathF.Abs(aOld.Y - bOld.Y), MathF.Abs(aOld.Z - bOld.Z)) - sum;
        int axis;
        if (apart.X > -0.001f)
        {
            axis = 0;
        }
        else if (apart.Y > -0.001f)
        {
            axis = 1;
        }
        else if (apart.Z > -0.001f)
        {
            axis = 2;
        }
        else if (apart.X > -1)
        {
            axis = 0;
        }
        else if (apart.Y > -1)
        {
            axis = 1;
        }
        else if (apart.Z > -1)
        {
            axis = 2;
        }
        else
        {
            info.IsHit = false;
            return true;
        }

        var sign = Component(bOld, axis) - Component(aOld, axis) < 0 ? -1f : 1f;
        var normal = WithComponent(Vector3.Zero, axis, sign);
        var move = bNew - bOld - (aNew - aOld);
        info.IsHit = true;
        info.Distance = MathF.Abs(Component(aNew, axis) - Component(bNew, axis)) - Component(sum, axis) - 0.01f;
        var face = aNew + (normal * Component(sizeA, axis));
        info.Plane = CollisionMath.PlaneThrough(normal, face);
        var middle = Vector3.Lerp(aNew, bNew, 0.5f);
        middle = Vector3.Max(Vector3.Min(aNew + sizeA, middle), aNew - sizeA);
        middle = Vector3.Max(Vector3.Min(bNew + sizeB, middle), bNew - sizeB);
        middle = WithComponent(middle, axis, (sign * Component(sizeA, axis)) + Component(aNew, axis));
        info.Point = middle;
        info.LocalPoint = middle;
        var approach = Vector3.Dot(move, info.Plane.Normal);
        info.Time = move.Length() * -0.001f > approach ? Clamp01(1 - (info.Distance / approach)) : 1;
        return true;
    }

    /// <summary>
    /// Sphere against sphere where the step ends (101028D0): A's centre is its matrix's translation.
    /// With info the normal points from A to B, Distance = |d| − (ra + rb); the plane (n, −ra) and the
    /// point n·ra are relative to A's centre, as the engine leaves them.
    /// </summary>
    public static bool SphereSphere(in Matrix4x4 a, float radiusA, Vector3 centerB, float radiusB, bool wantInfo, ref CollisionInfo info)
    {
        var d2 = Vector3.DistanceSquared(a.Translation, centerB);
        var reach = radiusB + radiusA;
        if (d2 >= reach * reach)
        {
            return false;
        }

        if (wantInfo)
        {
            info.Distance = MathF.Sqrt(d2) - reach;
            var normal = CollisionMath.SafeNormalize(centerB - a.Translation);
            info.IsHit = true;
            info.Plane = new Plane(normal, -radiusA);
            info.Point = normal * radiusA;
            info.LocalPoint = Vector3.Transform(normal * radiusA, RigidInverse(a));
            info.Velocity = Vector3.Zero;
        }

        return true;
    }

    /// <summary>
    /// Sphere against a box where the step ends (10101670): overlap only, never info. The box distance
    /// counts p − e past both faces (1010FA40), so a sphere beyond a box's negative face looks farther
    /// than it is, as in the engine.
    /// </summary>
    public static bool SphereBox(Vector3 center, float radius, in OrientedBox box, ref CollisionInfo info)
    {
        info.IsHit = false;
        var local = ToLocal(box, center);
        var excess = Vector3.Zero;
        for (var i = 0; i < 3; i++)
        {
            var p = Component(local, i);
            var e = box.Extent(i);
            excess = WithComponent(excess, i, p < -e || p > e ? p - e : 0);
        }

        return radius * radius > excess.LengthSquared();
    }

    /// <summary>
    /// Box A against a box moving from <paramref name="start"/> to <paramref name="end"/> (1010FCF0):
    /// overlap at the end by 15 axes; with info the contact axis is the one among B's three, A's three
    /// and their nine products (normalized) where B's deepest corner behind the plane through A's
    /// farthest point, facing B's move, is highest. Time = clamp(1 − Distance / (m·n), 0, 1), or 1 when
    /// B does not move onto the plane (m·n ≥ −0.001).
    /// </summary>
    public static bool BoxBox(in OrientedBox a, in OrientedBox start, in OrientedBox end, bool wantInfo, ref CollisionInfo info)
    {
        if (!wantInfo)
        {
            return BoxSeparation(a, end) == 0;
        }

        if (BoxSeparation(a, end) != 0)
        {
            return false;
        }

        var move = end.Center - start.Center;
        var best = -100000f;
        var found = false;
        var plane = default(Plane);
        for (var i = 0; i < 3; i++)
        {
            found |= BoxAxis(end, a, move, end.Axis(i), false, ref best, ref plane);
        }

        for (var i = 0; i < 3; i++)
        {
            found |= BoxAxis(end, a, move, a.Axis(i), false, ref best, ref plane);
        }

        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                found |= BoxAxis(end, a, move, Vector3.Cross(end.Axis(i), a.Axis(j)), true, ref best, ref plane);
            }
        }

        info.Plane = plane;
        info.Distance = (float)end.DeepestDistance(plane.Normal, plane.D) - 0.001f;
        info.IsHit = found;
        var centerDistance = CollisionMath.Distance(plane, end.Center);
        info.Point = end.Center - (plane.Normal * centerDistance);
        info.LocalPoint = info.Point;
        info.Velocity = Vector3.Zero;
        var approach = Vector3.Dot(move, plane.Normal);
        info.Time = approach >= -0.001f ? 1 : Clamp01(1 - (info.Distance / approach));
        return true;
    }

    /// <summary>
    /// A segment against box A (10102AA0): a start inside the box is a hit without info; otherwise the
    /// segment is clipped slab by slab and the entry point is the contact, Time its fraction of the
    /// segment, Distance its distance from the start, the plane that of the face it lies on.
    /// </summary>
    public static bool BoxSegment(in OrientedBox a, Vector3 from, Vector3 to, bool wantInfo, ref CollisionInfo info)
    {
        var p0 = ToLocal(a, from);
        var p1 = ToLocal(a, to);
        info.IsHit = false;
        if (MathF.Abs(p0.X) <= a.Extents.X && MathF.Abs(p0.Y) <= a.Extents.Y && MathF.Abs(p0.Z) <= a.Extents.Z)
        {
            return true;
        }

        if (!ClipSegment(a.Extents, p0, p1, out var entry))
        {
            return false;
        }

        if (!wantInfo)
        {
            return true;
        }

        info.LocalPoint = entry;
        info.Distance = Vector3.Distance(p0, entry);
        info.Time = Vector3.Distance(p0, entry) / Vector3.Distance(p0, p1);
        info.Point = ToWorld(a, entry);
        info.Plane = FacePlane(a, entry);
        info.Surface = null;
        info.IsHit = true;
        return true;
    }

    /// <summary>
    /// Whether two boxes are apart and by which of the 15 axes (1010F2E0): 0 — overlap; 1–3 — A's
    /// axes, 4–6 — B's, 7–15 — A's axis i × B's axis j.
    /// </summary>
    public static int BoxSeparation(in OrientedBox a, in OrientedBox b)
    {
        var d = b.Center - a.Center;
        float r00 = Vector3.Dot(a.AxisX, b.AxisX), r01 = Vector3.Dot(a.AxisX, b.AxisY), r02 = Vector3.Dot(a.AxisX, b.AxisZ);
        float r10 = Vector3.Dot(a.AxisY, b.AxisX), r11 = Vector3.Dot(a.AxisY, b.AxisY), r12 = Vector3.Dot(a.AxisY, b.AxisZ);
        float r20 = Vector3.Dot(a.AxisZ, b.AxisX), r21 = Vector3.Dot(a.AxisZ, b.AxisY), r22 = Vector3.Dot(a.AxisZ, b.AxisZ);
        float t0 = Vector3.Dot(d, a.AxisX), t1 = Vector3.Dot(d, a.AxisY), t2 = Vector3.Dot(d, a.AxisZ);
        float q00 = MathF.Abs(r00), q01 = MathF.Abs(r01), q02 = MathF.Abs(r02);
        float q10 = MathF.Abs(r10), q11 = MathF.Abs(r11), q12 = MathF.Abs(r12);
        float q20 = MathF.Abs(r20), q21 = MathF.Abs(r21), q22 = MathF.Abs(r22);
        Vector3 ea = a.Extents, eb = b.Extents;
        if ((q02 * eb.Z) + (q01 * eb.Y) + (q00 * eb.X) + ea.X < MathF.Abs(t0))
        {
            return 1;
        }

        if ((q12 * eb.Z) + (q11 * eb.Y) + (q10 * eb.X) + ea.Y < MathF.Abs(t1))
        {
            return 2;
        }

        if ((q22 * eb.Z) + (q21 * eb.Y) + (q20 * eb.X) + ea.Z < MathF.Abs(t2))
        {
            return 3;
        }

        if ((q10 * ea.Y) + (q00 * ea.X) + (q20 * ea.Z) + eb.X < MathF.Abs(Vector3.Dot(d, b.AxisX)))
        {
            return 4;
        }

        if ((q11 * ea.Y) + (q01 * ea.X) + (q21 * ea.Z) + eb.Y < MathF.Abs(Vector3.Dot(d, b.AxisY)))
        {
            return 5;
        }

        if ((q12 * ea.Y) + (q02 * ea.X) + (q22 * ea.Z) + eb.Z < MathF.Abs(Vector3.Dot(d, b.AxisZ)))
        {
            return 6;
        }

        if ((q20 * ea.Y) + (q10 * ea.Z) + (q02 * eb.Y) + (q01 * eb.Z) < MathF.Abs((t2 * r10) - (r20 * t1)))
        {
            return 7;
        }

        if ((q21 * ea.Y) + (q11 * ea.Z) + (q02 * eb.X) + (q00 * eb.Z) < MathF.Abs((t2 * r11) - (r21 * t1)))
        {
            return 8;
        }

        if ((q22 * ea.Y) + (q12 * ea.Z) + (q00 * eb.Y) + (q01 * eb.X) < MathF.Abs((t2 * r12) - (r22 * t1)))
        {
            return 9;
        }

        if ((q20 * ea.X) + (q00 * ea.Z) + (q12 * eb.Y) + (q11 * eb.Z) < MathF.Abs((r20 * t0) - (t2 * r00)))
        {
            return 10;
        }

        if ((q10 * eb.Z) + (q12 * eb.X) + (q21 * ea.X) + (q01 * ea.Z) < MathF.Abs((r21 * t0) - (t2 * r01)))
        {
            return 11;
        }

        if ((q10 * eb.Y) + (q11 * eb.X) + (q22 * ea.X) + (q02 * ea.Z) < MathF.Abs((r22 * t0) - (t2 * r02)))
        {
            return 12;
        }

        if ((q00 * ea.Y) + (q10 * ea.X) + (q22 * eb.Y) + (q21 * eb.Z) < MathF.Abs((t1 * r00) - (r10 * t0)))
        {
            return 13;
        }

        if ((q20 * eb.Z) + (q22 * eb.X) + (q01 * ea.Y) + (q11 * ea.X) < MathF.Abs((t1 * r01) - (r11 * t0)))
        {
            return 14;
        }

        if ((q02 * ea.Y) + (q12 * ea.X) + (q20 * eb.Y) + (q21 * eb.X) >= MathF.Abs((t1 * r02) - (r12 * t0)))
        {
            return 0;
        }

        return 15;
    }

    /// <summary>A world point in a box's coordinates by the engine's convention: (p − c) · A (1010EA60).</summary>
    public static Vector3 ToLocal(in OrientedBox box, Vector3 point)
    {
        var d = point - box.Center;
        return new Vector3(
            (d.Z * box.AxisZ.X) + (d.Y * box.AxisY.X) + (d.X * box.AxisX.X),
            (d.Z * box.AxisZ.Y) + (d.Y * box.AxisY.Y) + (d.X * box.AxisX.Y),
            (d.Z * box.AxisZ.Z) + (d.Y * box.AxisY.Z) + (d.X * box.AxisX.Z));
    }

    /// <summary>A box's coordinates back in the world: c + A · l (1010EAC0).</summary>
    public static Vector3 ToWorld(in OrientedBox box, Vector3 local) => new(
        Vector3.Dot(box.AxisX, local) + box.Center.X,
        Vector3.Dot(box.AxisY, local) + box.Center.Y,
        Vector3.Dot(box.AxisZ, local) + box.Center.Z);

    /// <summary>
    /// The rigid inverse the engine uses (100252B0, 1001F2E0): the 3×3 transposed, translation −t · R³ᵀ.
    /// </summary>
    public static Matrix4x4 RigidInverse(in Matrix4x4 m) => new(
        m.M11, m.M21, m.M31, 0,
        m.M12, m.M22, m.M32, 0,
        m.M13, m.M23, m.M33, 0,
        -((m.M13 * m.M43) + (m.M41 * m.M11) + (m.M12 * m.M42)),
        -((m.M22 * m.M42) + (m.M41 * m.M21) + (m.M23 * m.M43)),
        -((m.M32 * m.M42) + (m.M41 * m.M31) + (m.M43 * m.M33)),
        1);

    // One axis of the box contact search (1010FB20): shorter than √0.001 — skipped; the plane faces
    // B's move and passes through A's farthest point along it; it wins when B's deepest corner behind
    // it is higher than the best so far.
    private static bool BoxAxis(in OrientedBox moving, in OrientedBox fixedBox, Vector3 move, Vector3 axis, bool normalize, ref float best, ref Plane plane)
    {
        if (axis.LengthSquared() < 0.001f)
        {
            return false;
        }

        if (normalize)
        {
            axis = CollisionMath.SafeNormalize(axis);
        }

        var normal = Vector3.Dot(move, axis) >= 0 ? -axis : axis;
        var d = -Support(fixedBox, normal);
        var depth = (float)moving.DeepestDistance(normal, d);
        if (depth > best)
        {
            best = depth;
            plane = new Plane(normal, d);
            return true;
        }

        return false;
    }

    // The farthest projection of a box along a normal (1010EB80): c·n + Σ half size · |axis·n|.
    private static float Support(in OrientedBox box, Vector3 normal) =>
        Vector3.Dot(box.Center, normal)
        + (MathF.Abs(Vector3.Dot(box.AxisX, normal)) * box.Extents.X)
        + (MathF.Abs(Vector3.Dot(box.AxisY, normal)) * box.Extents.Y)
        + (MathF.Abs(Vector3.Dot(box.AxisZ, normal)) * box.Extents.Z);

    // The face plane a box-local point lies on (1010F1B0), back in the world; none — the engine
    // prints a warning and takes (1, 0, 0) with d = 1.
    private static Plane FacePlane(in OrientedBox box, Vector3 local)
    {
        var normal = Vector3.Zero;
        var d = 0f;
        var axis = 0;
        for (; axis < 3; axis++)
        {
            var e = box.Extent(axis);
            var p = Component(local, axis);
            if (MathF.Abs(e + p) < 0.001f)
            {
                normal = WithComponent(normal, axis, -1);
                d = e;
                break;
            }

            if (MathF.Abs(p - e) < 0.001f)
            {
                normal = WithComponent(normal, axis, 1);
                d = -e;
                break;
            }
        }

        if (axis == 3)
        {
            normal = Vector3.UnitX;
            d = 1;
        }

        var world = new Vector3(
            (normal.Z * box.AxisX.Z) + (normal.Y * box.AxisX.Y) + (normal.X * box.AxisX.X),
            (normal.Z * box.AxisY.Z) + (normal.Y * box.AxisY.Y) + (normal.X * box.AxisY.X),
            (normal.Z * box.AxisZ.Z) + (normal.Y * box.AxisZ.Y) + (normal.X * box.AxisZ.X));
        return new Plane(world, d - Vector3.Dot(box.Center, world));
    }

    // Clips a local segment to the box slab by slab (1010ECE0); the entry point is the clipped start.
    private static bool ClipSegment(Vector3 extents, Vector3 p0, Vector3 p1, out Vector3 entry)
    {
        entry = default;
        for (var axis = 0; axis < 3; axis++)
        {
            var e = Component(extents, axis);
            var a = Component(p0, axis);
            var b = Component(p1, axis);
            if (a >= b)
            {
                if (b > e || a < -e)
                {
                    return false;
                }

                if (b < -e)
                {
                    p1 = Vector3.Lerp(p1, p0, (-e - b) / (a - b));
                    p1 = WithComponent(p1, axis, -e);
                }

                if (a > e)
                {
                    p0 = Vector3.Lerp(p0, p1, (a - e) / (a - Component(p1, axis)));
                    p0 = WithComponent(p0, axis, e);
                }
            }
            else
            {
                if (a > e || b < -e)
                {
                    return false;
                }

                if (a < -e)
                {
                    p0 = Vector3.Lerp(p0, p1, (-e - a) / (b - a));
                    p0 = WithComponent(p0, axis, -e);
                }

                if (b > e)
                {
                    p1 = Vector3.Lerp(p1, p0, (b - e) / (b - Component(p0, axis)));
                    p1 = WithComponent(p1, axis, e);
                }
            }
        }

        entry = p0;
        return true;
    }

    private static float Clamp01(float x) => (MathF.Abs(x) - MathF.Abs(x - 1) + 1) * 0.5f;

    internal static float Component(Vector3 v, int i) => i switch
    {
        0 => v.X,
        1 => v.Y,
        _ => v.Z,
    };

    internal static Vector3 WithComponent(Vector3 v, int i, float value) => i switch
    {
        0 => v with { X = value },
        1 => v with { Y = value },
        _ => v with { Z = value },
    };
}
