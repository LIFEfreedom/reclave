using System.Numerics;
using Reclave.Formats.Surfaces;

namespace Reclave.Engine.Physics;

public sealed partial class PhysicsWorld
{
    /// <summary>
    /// A segment against one object (slot 58, 100A9860): only when the object's OBJECT_FLAGS meet
    /// <paramref name="intersectionFlags"/> or its INTERSECTIONFLAGS meet <paramref name="objectFlags"/>;
    /// then the object's own test (<see cref="IPhysicsObjects.OnIntersectLine"/>), which gets the
    /// caller's <see cref="CollisionInfo.TraceMode"/> when info is wanted and 0 otherwise. The contact,
    /// when earlier than the one in <paramref name="info"/>, replaces it with the object's index; the
    /// caller's trace mode stays.
    /// </summary>
    public bool IntersectObjectLine(int index, Vector3 from, Vector3 to, CollisionFlags objectFlags, CollisionFlags intersectionFlags, MediumFlags mask, bool wantInfo, ref CollisionInfo info)
    {
        if (!_objects.Exists(index))
        {
            return false;
        }

        ref readonly var core = ref _objects.Core(index);
        if ((core.Collision & intersectionFlags) == 0 && (core.Intersection & objectFlags) == 0)
        {
            return false;
        }

        var local = CollisionInfo.Create();
        if (wantInfo)
        {
            local.TraceMode = info.TraceMode;
        }

        if (!_objects.OnIntersectLine(index, from, to, mask, wantInfo, ref local))
        {
            return false;
        }

        if (wantInfo && local.IsHit && (!info.IsHit || local.Time < info.Time))
        {
            info = local with { Object = index, TraceMode = info.TraceMode };
        }

        return true;
    }

    /// <summary>
    /// A segment against the objects along it (slot 62, 100A3860): every object of the hash that the
    /// masks let through, but <paramref name="exclude"/>; without info the first hit answers. The
    /// world is an object like any other: a trace that should stop at walls needs WORLD in
    /// <paramref name="intersectionFlags"/>. A segment with an end not finite, or whose ends'
    /// coordinates add up in absolute value to more than 1 000 000, meets nothing.
    /// </summary>
    public bool IntersectLine(Vector3 from, Vector3 to, CollisionFlags objectFlags, CollisionFlags intersectionFlags, MediumFlags mask, int exclude, bool wantInfo, ref CollisionInfo info)
    {
        if (wantInfo)
        {
            info.IsHit = false;
        }

        if (!IsTraceable(from, to) || (objectFlags | intersectionFlags) == CollisionFlags.None)
        {
            return false;
        }

        var candidates = RentList();
        try
        {
            QueryHash(new Box3(Vector3.Min(from, to), Vector3.Max(from, to)), intersectionFlags, objectFlags, CollisionFlags.None, candidates);
            var hit = false;
            foreach (var c in candidates)
            {
                if (c != exclude && SegmentTouches(_bodies[c].Bounds, from, to) && IntersectObjectLine(c, from, to, objectFlags, intersectionFlags, mask, wantInfo, ref info))
                {
                    if (!wantInfo)
                    {
                        return true;
                    }

                    hit = true;
                }
            }

            return hit;
        }
        finally
        {
            ReturnList(candidates);
        }
    }

    /// <summary>
    /// A segment against the objects of a selection whose boxes it crosses (slot 63, 100A3600); the
    /// segments <see cref="IntersectLine"/> refuses meet nothing here either.
    /// </summary>
    public bool IntersectSelectionLine(int selection, Vector3 from, Vector3 to, CollisionFlags objectFlags, CollisionFlags intersectionFlags, MediumFlags mask, bool wantInfo, ref CollisionInfo info)
    {
        if (wantInfo)
        {
            info.IsHit = false;
        }

        if (!IsTraceable(from, to) || (objectFlags | intersectionFlags) == CollisionFlags.None)
        {
            return false;
        }

        var candidates = RentList();
        try
        {
            candidates.AddRange(Selection(selection));
            var hit = false;
            foreach (var c in candidates)
            {
                if (_objects.Exists(c) && SegmentTouches(_bodies[c].Bounds, from, to) && IntersectObjectLine(c, from, to, objectFlags, intersectionFlags, mask, wantInfo, ref info))
                {
                    if (!wantInfo)
                    {
                        return true;
                    }

                    hit = true;
                }
            }

            return hit;
        }
        finally
        {
            ReturnList(candidates);
        }
    }

    /// <summary>
    /// The base of <see cref="IPhysicsObjects.OnIntersectLine"/> (GameClasses.dll 10038D50): the
    /// object's primitive at its world matrix — turned whatever ROTATION says, moved by OFFSET, which
    /// turns with the object only with ROTATION — takes the segment: a model by its BSP, a box by its
    /// box. A sphere never does ("not implemented"), a point neither. The earliest contact wins.
    /// </summary>
    public bool IntersectPrimitiveLine(int index, Vector3 from, Vector3 to, MediumFlags mask, bool wantInfo, ref CollisionInfo info)
    {
        if (!_objects.Exists(index))
        {
            return false;
        }

        var state = _objects.Core(index).Physics;
        var matrix = _bodies[index].World;
        if ((state.Flags & PhysicsFlags.Offset) != 0)
        {
            matrix.Translation += state.Rotates ? Vector3.TransformNormal(state.Offset, matrix) : state.Offset;
        }

        var local = CollisionInfo.Create();
        bool hit;
        switch (state.Primitive)
        {
            case PrimitiveType.Model:
                if (PhysicsModel(state.Model) is not { } model)
                {
                    return false;
                }

                var transform = new ModelTransform(matrix);
                hit = wantInfo ? model.IntersectLine(transform, from, to, mask, ref local) : model.IntersectLine(transform, from, to, mask);
                break;
            case PrimitiveType.Box:
                hit = BuiltInShapes.BoxSegment(OrientedBox.FromRows(matrix, state.Size), from, to, wantInfo, ref local);
                break;
            default:
                return false;
        }

        if (!hit)
        {
            return false;
        }

        if (wantInfo && local.IsHit && (!info.IsHit || local.Time < info.Time))
        {
            info = local with { Object = index };
        }

        return true;
    }

    /// <summary>
    /// Whether two objects' primitives touch where they stand (slot 19 on both world matrices, as
    /// the teleport trigger asks it): the matrices as they are, ROTATION or not.
    /// </summary>
    public bool Touches(int index, int other)
    {
        if (!_objects.Exists(index) || !_objects.Exists(other))
        {
            return false;
        }

        var a = _bodies[index].World;
        var b = _bodies[other].World;
        var none = CollisionInfo.Create();
        return IntersectStates(_objects.Core(index).Physics, _objects.Core(other).Physics, a, a, b, b, false, ref none);
    }

    /// <summary>
    /// The medium at a point (slot 59, 100A4CF0): among the MODEL primitives of PHYSMODEL objects whose
    /// boxes hold the point, the medium with the smallest flags &amp; 0x1FF wins (solid first, air last);
    /// the default air (<see cref="MediumDescription.DefaultAir"/>) is where it starts, and a level's
    /// air, with the same flags, never replaces it. <paramref name="carrier"/> is the object whose
    /// model gave the medium, −1 for none.
    /// </summary>
    public MediumDescription GetMedium(Vector3 point, out int carrier)
    {
        carrier = -1;
        var best = MediumDescription.DefaultAir;
        var bestFlags = (uint)MediumFlags.Air;
        var candidates = RentList();
        try
        {
            QueryHash(new Box3(point, point), CollisionFlags.PhysModel, CollisionFlags.None, CollisionFlags.None, candidates);
            foreach (var c in candidates)
            {
                ref readonly var core = ref _objects.Core(c);
                if (core.Primitive != PrimitiveType.Model || PhysicsModel(core.PrimitiveModel) is not { } model)
                {
                    continue;
                }

                var medium = model.GetMedium(new ModelTransform(_bodies[c].World), point);
                if (medium.Flags != 0 && (medium.Flags & 0x1FF) < (bestFlags & 0x1FF))
                {
                    best = medium;
                    bestFlags = medium.Flags;
                    carrier = c;
                }
            }
        }
        finally
        {
            ReturnList(candidates);
        }

        return best;
    }

    /// <summary>
    /// The media at several points, at most 32 (slots 60 and 61, 100A5560 and 100A5050): for each point
    /// as <see cref="GetMedium"/> does, over the PHYSMODEL objects of the hash around the points or,
    /// with <paramref name="selection"/> ≥ 0, of the selection; a medium taken from an object moves
    /// with it — its velocity gets the object's (moving water). A character asks for its three points
    /// so.
    /// </summary>
    public void GetMediums(int selection, ReadOnlySpan<Vector3> points, Span<MediumDescription> mediums)
    {
        if (points.Length > 32)
        {
            throw new ArgumentOutOfRangeException(nameof(points), "(Phys_GetMediums) Maximum number of points is 32.");
        }

        for (var i = 0; i < points.Length; i++)
        {
            mediums[i] = MediumDescription.DefaultAir;
        }

        if (points.IsEmpty)
        {
            return;
        }

        var candidates = RentList();
        try
        {
            if (selection < 0)
            {
                var box = new Box3(points[0], points[0]);
                foreach (var point in points)
                {
                    box = Box3.Union(box, new Box3(point, point));
                }

                QueryHash(box, CollisionFlags.PhysModel, CollisionFlags.None, CollisionFlags.None, candidates);
            }
            else
            {
                foreach (var c in Selection(selection))
                {
                    if (_objects.Exists(c) && (_objects.Core(c).Collision & CollisionFlags.PhysModel) != 0)
                    {
                        candidates.Add(c);
                    }
                }
            }

            foreach (var c in candidates)
            {
                ref readonly var core = ref _objects.Core(c);
                if (core.Primitive != PrimitiveType.Model || PhysicsModel(core.PrimitiveModel) is not { } model)
                {
                    continue;
                }

                var transform = new ModelTransform(_bodies[c].World);
                for (var i = 0; i < points.Length; i++)
                {
                    var medium = model.GetMedium(transform, points[i]);
                    if (medium.Flags != 0 && (medium.Flags & 0x1FF) < (mediums[i].Flags & 0x1FF))
                    {
                        mediums[i] = core.Velocity == Vector3.Zero ? medium : medium with { Velocity = medium.Velocity + core.Velocity };
                    }
                }
            }
        }
        finally
        {
            ReturnList(candidates);
        }
    }

    /// <summary>
    /// Whether a state moving from one matrix to another is blocked, with the contact (slot 20 with
    /// a CCollisionInfo, no notifications): the candidates of the selection, or of the hash with
    /// <paramref name="selection"/> −1; <paramref name="exclude"/> is skipped. A character probes the
    /// ground, a ladder's wall and the water's bottom so. A block the test gives no contact for (a box
    /// ending in solid space) answers true with no hit in the info.
    /// </summary>
    public bool IntersectState(int selection, in PhysicsState state, in Matrix4x4 from, in Matrix4x4 to, int exclude, ref CollisionInfo info)
    {
        info = CollisionInfo.Create() with { TraceMode = info.TraceMode };
        return Intersects(selection, state, from, to, exclude, true, ref info, CollisionFlags.None, -1, -1);
    }

    // Slot 20 (server 100B7DB0, client 100CE090): whether a state moving from one matrix to another
    // is blocked. Candidates come from the hash around both places or from a selection; the mover
    // itself, the state's excluded object and objects excluding the mover are skipped. A candidate
    // blocks when OBJECT_FLAGS of one meet INTERSECTIONFLAGS of the other; it is noted in list A when
    // its OBJECT_FLAGS meet the mover's INTERSECTNOTIFY and in list B when its INTERSECTNOTIFY meets
    // the mover's OBJECT_FLAGS. With info the contact of the least Distance is kept, its normal
    // pointing at the mover, and its velocity is how the contact point moves with the object hit in
    // a tick. Without info and lists the first blocking contact answers.
    private bool Intersects(int selection, in PhysicsState state, in Matrix4x4 oldMatrix, in Matrix4x4 newMatrix, int exclude, bool wantInfo, ref CollisionInfo info, CollisionFlags notify, int listA, int listB)
    {
        if (state.Primitive == PrimitiveType.None)
        {
            return false;
        }

        var from = state.Rotates ? oldMatrix : Matrix4x4.CreateTranslation(oldMatrix.Translation);
        var to = state.Rotates ? newMatrix : Matrix4x4.CreateTranslation(newMatrix.Translation);
        var candidates = RentList();
        try
        {
            if (selection < 0)
            {
                var box = Box3.Union(StateBounds(state, from), StateBounds(state, to));
                QueryHash(box, state.Intersection | (listA < 0 ? CollisionFlags.None : notify), state.Collision, listB < 0 ? CollisionFlags.None : state.Collision, candidates);
            }
            else
            {
                candidates.AddRange(Selection(selection));
            }

            var a = listA >= 0 ? Selection(listA) : null;
            var b = listB >= 0 ? Selection(listB) : null;
            var dedupeA = a is { Count: > 0 };
            var dedupeB = b is { Count: > 0 };
            var gather = a is not null || b is not null || wantInfo;
            var blocker = -1;
            var local = CollisionInfo.Create();
            foreach (var c in candidates)
            {
                if (c == exclude || c == state.ExcludeObject || !_objects.Exists(c))
                {
                    continue;
                }

                var other = _objects.Core(c).Physics;
                // No "exclude >= 0" guard, like the original (GW:100B7DB0 compares unconditionally):
                // with exclude -1 every candidate excluded by default (-1) is skipped too, so such
                // a query sees almost no one; the quirk stays for fidelity, with no current caller passing -1.
                if (other.ExcludeObject == exclude)
                {
                    continue;
                }

                var blocking = (state.Collision & other.Intersection) != 0 || (other.Collision & state.Intersection) != 0;
                var toA = a is not null && (notify & other.Collision) != 0;
                var toB = b is not null && (state.Collision & _objects.IntersectNotify(c)) != 0;
                if (!blocking && !toA && !toB)
                {
                    continue;
                }

                var at = other.Rotates ? _bodies[c].World : Matrix4x4.CreateTranslation(_bodies[c].World.Translation);
                local.IsHit = false;
                bool hit;
                if (c <= exclude)
                {
                    hit = IntersectStates(state, other, from, to, at, at, wantInfo, ref local);
                    if (hit)
                    {
                        local.Plane = new Plane(-local.Plane.Normal, -local.Plane.D);
                    }
                }
                else
                {
                    hit = IntersectStates(other, state, at, at, from, to, wantInfo, ref local);
                }

                if (!hit)
                {
                    continue;
                }

                if (toA && (!dedupeA || !a!.Contains(c)))
                {
                    a!.Add(c);
                }

                if (toB && (!dedupeB || !b!.Contains(c)))
                {
                    b!.Add(c);
                }

                if (blocking)
                {
                    if (!wantInfo)
                    {
                        blocker = c;
                    }
                    else if (!info.IsHit || (local.IsHit && local.Distance < info.Distance))
                    {
                        local.Object = c;
                        info = local;
                        blocker = c;
                    }
                }

                if (!gather)
                {
                    return true;
                }
            }

            if (wantInfo && info.IsHit && blocker >= 0 && _objects.Exists(blocker))
            {
                ref readonly var hitCore = ref _objects.Core(blocker);
                var world = _bodies[blocker].World;
                var next = world * VelocityMatrix(hitCore, 1f);
                next.Translation = world.Translation + hitCore.Velocity;
                info.Velocity = Vector3.Transform(info.LocalPoint, next) - Vector3.Transform(info.LocalPoint, world);
            }

            return blocker >= 0;
        }
        finally
        {
            ReturnList(candidates);
        }
    }

    // Slot 19 (100A3360): the primitive of the lower type code plays the model A, the other moves;
    // when the roles swap the normal turns round. The engine keeps the earliest of several pairs;
    // an object has one primitive, so there is one pair.
    private bool IntersectStates(in PhysicsState first, in PhysicsState second, in Matrix4x4 firstOld, in Matrix4x4 firstNew, in Matrix4x4 secondOld, in Matrix4x4 secondNew, bool wantInfo, ref CollisionInfo info)
    {
        if (wantInfo)
        {
            info.IsHit = false;
        }

        if (first.Primitive == PrimitiveType.None || second.Primitive == PrimitiveType.None)
        {
            return false;
        }

        var local = CollisionInfo.Create();
        bool hit;
        if ((byte)first.Primitive <= (byte)second.Primitive)
        {
            hit = IntersectPrimitives(first, second, firstOld, firstNew, secondOld, secondNew, wantInfo, ref local);
        }
        else
        {
            hit = IntersectPrimitives(second, first, secondOld, secondNew, firstOld, firstNew, wantInfo, ref local);
            if (hit)
            {
                local.Plane = new Plane(-local.Plane.Normal, -local.Plane.D);
            }
        }

        if (hit && wantInfo)
        {
            info = local;
        }

        return hit;
    }

    // Slot 18, Phys_IntersectPrimitives (100A3FF0): model A stands at its new place, B moves. Two
    // boxes without ROTATION meet as axis-aligned boxes. Otherwise offsets count with OFFSET (turned
    // with the matrix's columns, unlike everywhere else), and B starts from B_old · A_new · A_old⁻¹ —
    // the engine's order, right only while A does not turn. A model takes a sphere, a box or a point;
    // a sphere takes a sphere and, without info, a box; a box takes a box and a point. MODEL–MODEL
    // and anything with a point as A never meet.
    private bool IntersectPrimitives(in PhysicsState a, in PhysicsState b, in Matrix4x4 aOld, in Matrix4x4 aNew, in Matrix4x4 bOld, in Matrix4x4 bNew, bool wantInfo, ref CollisionInfo info)
    {
        if (a.Primitive == PrimitiveType.Box && b.Primitive == PrimitiveType.Box && !a.Rotates && !b.Rotates)
        {
            var offsetA = (a.Flags & PhysicsFlags.Offset) != 0 ? a.Offset : Vector3.Zero;
            var offsetB = (b.Flags & PhysicsFlags.Offset) != 0 ? b.Offset : Vector3.Zero;
            return BuiltInShapes.AxisAlignedBoxes(
                aOld.Translation + offsetA,
                aNew.Translation + offsetA,
                bOld.Translation + offsetB,
                bNew.Translation + offsetB,
                a.Size,
                b.Size,
                wantInfo,
                ref info);
        }

        var aNewO = WithColumnOffset(a, aNew);
        var bOldO = WithColumnOffset(b, bOld);
        var bNewO = WithColumnOffset(b, bNew);
        var bStart = bOldO * aNew * RigidInverse(aOld);
        switch (a.Primitive)
        {
            case PrimitiveType.Model:
                if (PhysicsModel(a.Model) is not { } model)
                {
                    return false;
                }

                var transform = new ModelTransform(aNewO);
                switch (b.Primitive)
                {
                    case PrimitiveType.Model:
                        return false;
                    case PrimitiveType.Sphere:
                        return wantInfo
                            ? model.IntersectSphere(transform, bNewO.Translation, b.SizeX, b.MediumMask, ref info)
                            : model.IntersectSphere(transform, bNewO.Translation, b.SizeX, b.MediumMask);
                    case PrimitiveType.Box:
                        var start = OrientedBox.FromRows(bStart, b.Size);
                        var end = OrientedBox.FromRows(bNewO, b.Size);
                        return wantInfo
                            ? model.IntersectBox(transform, start, end, b.MediumMask, ref info)
                            : model.IntersectBox(transform, start, end, b.MediumMask);
                    case PrimitiveType.Point:
                        var pointEnd = bNew.Translation - (aNew.Translation - aOld.Translation);
                        if (wantInfo)
                        {
                            return model.IntersectLine(transform, bOld.Translation, pointEnd, b.MediumMask, ref info);
                        }

                        // The engine's line without info looks at leaves and misses solid space, so a
                        // POINT could be put inside a wall (analysis/gameplay/physics.md §Лучи). The
                        // remake checks the faces as the line with info does and, as the box test does,
                        // refuses an end in solid space or in a medium of the mask (Р15).
                        var faces = CollisionInfo.Create();
                        return model.IntersectPoint(transform, pointEnd, b.MediumMask)
                            || (bOld.Translation != pointEnd && model.IntersectLine(transform, bOld.Translation, pointEnd, b.MediumMask, ref faces));
                    default:
                        throw new InvalidOperationException($"(Phys_IntersectPrimitives) Invalid primitive {b.Primitive}.");
                }

            case PrimitiveType.Sphere:
                return b.Primitive switch
                {
                    PrimitiveType.Sphere => BuiltInShapes.SphereSphere(aNewO, a.SizeX, bNewO.Translation, b.SizeX, wantInfo, ref info),
                    PrimitiveType.Box => BuiltInShapes.SphereBox(aNewO.Translation, a.SizeX, OrientedBox.FromRows(bNewO, b.Size), ref info),
                    PrimitiveType.Point => false,
                    _ => throw new InvalidOperationException($"(Phys_IntersectPrimitives) Invalid primitive {b.Primitive}."),
                };
            case PrimitiveType.Box:
                var box = OrientedBox.FromRows(aNewO, a.Size);
                switch (b.Primitive)
                {
                    case PrimitiveType.Box:
                        return BuiltInShapes.BoxBox(box, OrientedBox.FromRows(bStart, b.Size), OrientedBox.FromRows(bNewO, b.Size), wantInfo, ref info);
                    case PrimitiveType.Point:
                        // The engine starts this segment at uninitialized memory; the remake starts it
                        // where a model's point starts (a deviation).
                        var pointEnd = bNew.Translation - (aNew.Translation - aOld.Translation);
                        return BuiltInShapes.BoxSegment(box, bOld.Translation, pointEnd, wantInfo, ref info);
                    default:
                        throw new InvalidOperationException($"(Phys_IntersectPrimitives) Invalid primitive {b.Primitive}.");
                }

            default:
                return false;
        }
    }

    // A primitive's matrix with its OFFSET, the offset dotted with the matrix's rows (100A3FF0).
    private static Matrix4x4 WithColumnOffset(in PhysicsState state, in Matrix4x4 matrix)
    {
        if ((state.Flags & PhysicsFlags.Offset) == 0)
        {
            return matrix;
        }

        var o = state.Offset;
        var result = matrix;
        result.Translation += state.Rotates
            ? new Vector3(
                (o.X * matrix.M11) + (o.Y * matrix.M12) + (o.Z * matrix.M13),
                (o.X * matrix.M21) + (o.Y * matrix.M22) + (o.Z * matrix.M23),
                (o.X * matrix.M31) + (o.Y * matrix.M32) + (o.Z * matrix.M33))
            : o;
        return result;
    }

    // Whether slots 62 and 63 take a segment (100A3860, 100A3600): finite ends whose coordinates add
    // up in absolute value, in the engine's order, to 1 000 000 at most (flt_10146FD4).
    private static bool IsTraceable(Vector3 from, Vector3 to) =>
        float.IsFinite(from.X) && float.IsFinite(from.Y) && float.IsFinite(from.Z) && float.IsFinite(to.X) && float.IsFinite(to.Y) && float.IsFinite(to.Z)
        && MathF.Abs(from.X) + MathF.Abs(to.Z) + MathF.Abs(to.Y) + MathF.Abs(to.X) + MathF.Abs(from.Z) + MathF.Abs(from.Y) <= 1_000_000f;

    // Whether a segment crosses a box (100A1DF0), by slabs.
    private static bool SegmentTouches(in Box3 box, Vector3 from, Vector3 to)
    {
        var enter = 0f;
        var leave = 1f;
        var d = to - from;
        for (var axis = 0; axis < 3; axis++)
        {
            var start = BuiltInShapes.Component(from, axis);
            var delta = BuiltInShapes.Component(d, axis);
            var min = BuiltInShapes.Component(box.Min, axis);
            var max = BuiltInShapes.Component(box.Max, axis);
            if (MathF.Abs(delta) < 1e-12f)
            {
                if (start < min || start > max)
                {
                    return false;
                }

                continue;
            }

            var t0 = (min - start) / delta;
            var t1 = (max - start) / delta;
            if (t0 > t1)
            {
                (t0, t1) = (t1, t0);
            }

            enter = MathF.Max(enter, t0);
            leave = MathF.Min(leave, t1);
            if (enter > leave)
            {
                return false;
            }
        }

        return true;
    }
}
