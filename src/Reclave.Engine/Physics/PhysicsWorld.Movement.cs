using System.Numerics;

namespace Reclave.Engine.Physics;

public sealed partial class PhysicsWorld
{
    /// <summary>
    /// Moves an object from one local matrix to another if nothing blocks the way (Phys_MovePosition,
    /// slot 22: server 100B8B80, client 100CEA90). A child's matrices are taken through its parent,
    /// and the contact comes back in the parent's space. On success the object stands at the new
    /// matrix, and on the server 0x03 is queued to the mover for each object its INTERSECTNOTIFY
    /// wants and to each object that wants the mover.
    /// </summary>
    public bool MovePosition(int selection, int index, in Matrix4x4 oldLocal, in Matrix4x4 newLocal, bool wantInfo, ref CollisionInfo info)
    {
        if (!_objects.Exists(index))
        {
            return false;
        }

        var listA = _server ? PushEmptySelection() : -1;
        var listB = _server ? PushEmptySelection() : -1;
        try
        {
            if (wantInfo)
            {
                info = CollisionInfo.Create();
            }

            ref var core = ref _objects.Core(index);
            var from = oldLocal;
            var to = newLocal;
            var parent = core.Parent != 0 && _objects.Exists(core.Parent) ? core.Parent : 0;
            var translationOnly = (core.Flags & ObjectFlags.ParentTranslationOnly) != 0;
            var parentWorld = parent != 0 ? _bodies[parent].World : Matrix4x4.Identity;
            if (parent != 0)
            {
                if (translationOnly)
                {
                    from.Translation += parentWorld.Translation;
                    to.Translation += parentWorld.Translation;
                }
                else
                {
                    from = oldLocal * parentWorld;
                    to = newLocal * parentWorld;
                }
            }

            var notify = _server ? _objects.IntersectNotify(index) : CollisionFlags.None;
            var blocked = Intersects(selection, core.Physics, from, to, index, wantInfo, ref info, notify, listA, listB);
            if (parent != 0 && wantInfo && info.IsHit)
            {
                var back = translationOnly ? Matrix4x4.CreateTranslation(-parentWorld.Translation) : RigidInverse(parentWorld);
                info.Point = Vector3.Transform(info.Point, back);
                var normal = Vector3.TransformNormal(info.Plane.Normal, back);
                info.Plane = new Plane(normal, info.Plane.D - Vector3.Dot(normal, back.Translation));
            }

            if (blocked)
            {
                return false;
            }

            core.SetLocalMatrix(newLocal);
            Relink(index);
            if (_server)
            {
                foreach (var c in Selection(listA))
                {
                    _objects.Post(index, new ObjectMessage(PhysicsMessages.Intersection, c));
                }

                foreach (var c in Selection(listB))
                {
                    _objects.Post(c, new ObjectMessage(PhysicsMessages.Intersection, index));
                }
            }

            return true;
        }
        finally
        {
            if (_server)
            {
                PopSelection();
                PopSelection();
            }
        }
    }

    /// <summary>Phys_SetPosition (slot 21): <see cref="MovePosition"/> from the new matrix to itself.</summary>
    public bool SetPosition(int selection, int index, in Matrix4x4 local, bool wantInfo, ref CollisionInfo info) =>
        MovePosition(selection, index, local, local, wantInfo, ref info);

    /// <summary>
    /// Moves an object by a vector, sliding along what stops it (Object_MoveSlide, slot 52,
    /// 100A6CC0): up to <paramref name="attempts"/> + 1 tries; after a contact the object goes up to
    /// 0.01 short of it and the rest of the vector loses its part into the plane, or runs along the
    /// line of two planes. A contact it cannot even reach pushes it a unit out along the plane's
    /// normal. Returns how much of the way was made, 1 — all.
    /// </summary>
    public float MoveSlide(int selection, int index, Vector3 delta, int attempts)
    {
        if (!_objects.Exists(index))
        {
            return 0;
        }

        Span<Plane> planes = stackalloc Plane[3];
        var count = 0;
        var moved = 0f;
        var info = CollisionInfo.Create();
        for (var attempt = 0; attempt < attempts + 1; attempt++)
        {
            var rest = 1 - moved;
            if (rest < 0.001f)
            {
                break;
            }

            var local = _objects.Core(index).LocalMatrix;
            var target = local;
            target.Translation += delta;
            if (MovePosition(selection, index, local, target, true, ref info))
            {
                return 1;
            }

            if (!info.IsHit)
            {
                break;
            }

            var time = info.Time - (0.01f / rest);
            if (time >= 0)
            {
                info.Time = time;
                if (time >= 0.0001f)
                {
                    var partial = target;
                    partial.Translation = Vector3.Lerp(local.Translation, target.Translation, time);
                    var none = CollisionInfo.Create();
                    if (!MovePosition(selection, index, local, partial, false, ref none))
                    {
                        // Slot 53, which would say how far is free, always answers 0: out along the normal.
                        var push = local;
                        push.Translation += info.Plane.Normal;
                        MovePosition(selection, index, local, push, false, ref none);
                        if (moved >= 1)
                        {
                            return moved;
                        }

                        continue;
                    }
                }
            }
            else
            {
                info.Time = 0;
            }

            planes[count++] = info.Plane;
            moved += info.Time * rest;
            if (count == 1)
            {
                delta -= Project(delta, planes[0].Normal);
            }
            else if (count == 2)
            {
                var line = Vector3.Cross(planes[0].Normal, planes[1].Normal);
                if (line.LengthSquared() < 0.001f)
                {
                    planes[0] = planes[1];
                    count = 1;
                    delta -= Project(delta, planes[0].Normal);
                }
                else
                {
                    delta = Project(delta, line);
                }
            }
            else
            {
                return moved;
            }

            if (moved >= 1)
            {
                return moved;
            }
        }

        return moved;
    }

    /// <summary>The physics step with the hash's candidates (slot 54): <see cref="Move(int, int, float, ref MoveParameters)"/> with no selection.</summary>
    public bool Move(int index, float step, ref MoveParameters parameters) => Move(-1, index, step, ref parameters);

    /// <summary>
    /// One physics step of <paramref name="step"/> ticks (Phys_Move, slot 55, 100A7150;
    /// analysis/engine/physics.md §Шаг физики): x += v·τ + a·τ²/2 and v += a·τ over sub-steps no
    /// longer than the object's MSD, at most five; a contact stops the object 0.01 short of it, tells
    /// the object hit (event 3), the mover (event 2) and sends the mover IMPACT (0x02), then steps up,
    /// bounces, pushes or slides as the object's flags say. Without ROTATION the object turns after
    /// the step, unchecked. Steps nest three deep at most (a push steps the pushed object). The queue
    /// of deferred messages is delivered on the way out. False when the nesting is too deep or the
    /// object vanished during the step.
    /// </summary>
    public bool Move(int selection, int index, float step, ref MoveParameters parameters)
    {
        if (_depth > MaxStepDepth)
        {
            return false;
        }

        _depth++;
        if (!_objects.Exists(index))
        {
            return Leave(true);
        }

        ref var core = ref _objects.Core(index);
        var a = parameters.HasAcceleration ? parameters.Acceleration : _objects.OnPhysicsAcceleration(index, step);
        if (!_objects.Exists(index))
        {
            return Leave(false);
        }

        // ReviewV2 №163: ROTATION и MSD читаются после события 0, как в physics.md (шаги 2→3), —
        // класс, меняющий примитив в событии, шагает с новым MSD.
        core = ref _objects.Core(index);
        var rotates = core.Physics.Rotates;
        var msd = core.Physics.MaxSafeDistance;
        var info = CollisionInfo.Create();

        // The fast path: the whole step within the safe distance. An object without ROTATION turns by
        // the step, as the slow path turns it; the engine turns it by a whole tick here (Р15).
        var stepSquared = step * step;
        if ((stepSquared * a.Length() * 0.5f) + (core.Velocity.Length() * step) < msd)
        {
            var target = StepMatrix(core, step, rotates);
            target.Translation += a * (stepSquared * 0.5f);
            if (MovePosition(selection, index, core.LocalMatrix, target, true, ref info))
            {
                core.Velocity += a * step;
                if (!rotates)
                {
                    TurnBy(index, step);
                }

                return Leave(true);
            }
        }

        var stepping = core.StepSize > 0;
        var stepHeight = 0f;
        var up = Vector3.Zero;
        Span<Plane> planes = stackalloc Plane[4];
        var planeCount = 0;
        var elapsed = 0f;
        var stop = false;
        for (var iteration = 0; step > 0 && iteration < 5 && !stop; iteration++)
        {
            var remaining = step - elapsed;
            var speed = core.Velocity.Length();
            var acceleration = a.Length();
            var path = (acceleration * remaining * remaining * 0.5f) + (speed * remaining);
            if (path < 0.001f)
            {
                break;
            }

            var tau = remaining;
            if (path > msd)
            {
                if (acceleration >= 0.001f)
                {
                    if (!SolveStep(acceleration * 0.5f, speed, -msd, out tau))
                    {
                        Log?.Invoke("(Phys_Move) Slow: No time solution.");
                        break;
                    }
                }
                else
                {
                    tau = remaining / path * msd;
                }
            }

            var target = StepMatrix(core, tau, rotates);
            target.Translation += a * (tau * tau * 0.5f);
            if (MovePosition(selection, index, core.LocalMatrix, target, true, ref info))
            {
                core.Velocity += a * tau;
                elapsed += tau;
                if (elapsed >= step)
                {
                    break;
                }

                continue;
            }

            if (!info.IsHit)
            {
                Log?.Invoke("(Phys_Move) Slow: CInfo false.");
                core.Velocity = Vector3.Zero;
                break;
            }

            var reach = MathF.Max(0, info.Time - (0.01f / tau));
            info.Time = reach;
            if (reach >= 0.0001f)
            {
                var partial = target;
                partial.Translation = Vector3.Lerp(core.Position, target.Translation, reach);
                var none = CollisionInfo.Create();
                if (!MovePosition(selection, index, core.LocalMatrix, partial, false, ref none))
                {
                    // Stuck: slot 53 always answers 0, so the object is pushed out along the normal.
                    MoveSlide(selection, index, info.Plane.Normal * (0.001f - info.Distance), 0);
                    core.Velocity = Vector3.Zero;
                    break;
                }
            }

            var advance = reach * tau;
            core.Velocity += a * advance;
            elapsed += advance;
            if (advance > 0.01f)
            {
                planeCount = 0;
            }

            var hit = info.Object;
            if (!parameters.NoSideEffects && hit >= 0 && _objects.Exists(hit))
            {
                var answer = _objects.OnPhysicsEvent(hit, PhysicsEvent.Hit, index, elapsed, tau, Vector3.Zero, info);
                if (!_objects.Exists(index))
                {
                    return Leave(false);
                }

                core = ref _objects.Core(index);
                if (answer == 2)
                {
                    return Finish(index, rotates, elapsed);
                }
            }

            var collided = _objects.OnPhysicsEvent(index, PhysicsEvent.Collided, 0, elapsed, tau, Vector3.Zero, info);
            if (!_objects.Exists(index))
            {
                return Leave(false);
            }

            core = ref _objects.Core(index);
            if (collided == 2)
            {
                return Finish(index, rotates, elapsed);
            }

            var impact = _objects.Send(index, new ObjectMessage(PhysicsMessages.Impact, hit, 0, 0,
                Data: _objects.WantsImpactData(index) ? info : null));
            if (!_objects.Exists(index))
            {
                return Leave(false);
            }

            core = ref _objects.Core(index);
            if (impact == 2)
            {
                return Finish(index, rotates, elapsed);
            }

            if (impact == 1 || collided == 1)
            {
                if (elapsed >= step)
                {
                    break;
                }

                continue;
            }

            var normal = info.Plane.Normal;

            // Step up: a vertical wall, once a step.
            if (stepping && MathF.Abs(normal.Z) < 0.001f && stepHeight == 0)
            {
                var ahead = core.Velocity + (a * 0.5f);
                ahead.Z = 0;
                if (ahead.LengthSquared() > 0.0001f)
                {
                    var saved = _bodies[index].World;
                    ahead = Normalize(ahead);
                    up = new Vector3(0, 0, core.StepSize);
                    stepHeight = MoveSlide(selection, index, up, 0) * core.StepSize;
                    if (MoveSlide(selection, index, ahead * 0.1f, 0) >= 0.99f
                        || (planeCount >= 1 && MathF.Abs(planes[0].Normal.Z) < 0.001f && MathF.Abs(normal.Z) < 0.001f
                            && (MoveSlide(selection, index, ahead - Project(ahead, planes[0].Normal), 0) >= 0.99f
                                || MoveSlide(selection, index, ahead - Project(ahead, new Vector3(normal.Z)), 0) >= 0.99f)))
                    {
                        core.Velocity.Z = MathF.Max(0, core.Velocity.Z);
                        a.Z = MathF.Max(0, a.Z);
                        if (elapsed >= step)
                        {
                            break;
                        }

                        continue;
                    }

                    up = Vector3.Zero;
                    stepHeight = 0;

                    // The engine puts back the saved world matrix as the local one.
                    var back = CollisionInfo.Create();
                    SetPosition(selection, index, saved, false, ref back);
                }
            }

            // Bounce off what is approached. The engine then adds the velocity of what was hit on top
            // of the reflected one; the remake does not (Р15): the reflection already takes it in.
            if (core.Elasticity != 0)
            {
                var hitVelocity = hit >= 0 && _objects.Exists(hit) ? _objects.Core(hit).Velocity : Vector3.Zero;
                var approach = -Vector3.Dot(core.Velocity - hitVelocity, normal);
                if (approach > 0.001f)
                {
                    core.Velocity += normal * (approach + (approach * core.Elasticity));
                    var bounced = _objects.OnPhysicsEvent(index, PhysicsEvent.Bounced, 0, elapsed, tau, new Vector3(approach, 0, 0), info);
                    if (!_objects.Exists(index))
                    {
                        return Leave(false);
                    }

                    core = ref _objects.Core(index);
                    if (bounced == 2)
                    {
                        return Finish(index, rotates, elapsed);
                    }

                    if (elapsed >= step)
                    {
                        break;
                    }

                    continue;
                }
            }

            // Push what can be pushed.
            if (!parameters.NoSideEffects && (core.PhysicsFlags & PhysicsFlags.Pusher) != 0
                && hit >= 0 && _objects.Exists(hit) && (_objects.Core(hit).PhysicsFlags & PhysicsFlags.Pushable) != 0)
            {
                var velocity = core.Velocity;
                var length = velocity.Length();
                var push = length <= 0.001f ? Vector3.Zero : velocity * (-Vector3.Dot(normal, velocity) / length);
                var saved = GetMotion(hit);
                var pushing = _objects.OnPhysicsEvent(index, PhysicsEvent.Pushing, hit, elapsed, tau, push, info);
                if (!_objects.Exists(index))
                {
                    return Leave(false);
                }

                core = ref _objects.Core(index);
                if (pushing == 2)
                {
                    return Finish(index, rotates, elapsed);
                }

                if (_objects.Exists(hit))
                {
                    SetVelocity(hit, push);
                    var pushed = new MoveParameters { HasAcceleration = true };
                    Move(-1, hit, step - elapsed, ref pushed);
                    SetMotion(hit, saved);
                }

                if (!_objects.Exists(index))
                {
                    return Leave(false);
                }

                core = ref _objects.Core(index);

                // The engine tries again from the world matrix, not the local one.
                var retry = CollisionInfo.Create();
                if (MovePosition(selection, index, _bodies[index].World, target, true, ref retry))
                {
                    var rest = (1 - reach) * tau;
                    core.Velocity += a * rest;
                    elapsed += rest;
                    planeCount = 0;
                    if (elapsed >= step)
                    {
                        break;
                    }

                    continue;
                }

                if (retry.Object != hit)
                {
                    if (elapsed >= step)
                    {
                        break;
                    }

                    continue;
                }

                var blocked = _objects.OnPhysicsEvent(index, PhysicsEvent.PushBlocked, 0, elapsed, tau, Vector3.Zero, info);
                if (!_objects.Exists(index))
                {
                    return Leave(false);
                }

                core = ref _objects.Core(index);
                if (blocked == 2)
                {
                    return Finish(index, rotates, elapsed);
                }
            }

            // Slide along up to three planes, or stop.
            if ((core.PhysicsFlags & PhysicsFlags.Slideable) != 0)
            {
                planes[planeCount++] = info.Plane;
                switch (planeCount)
                {
                    case 1:
                        SlideOnPlane(ref core, ref a, planes[0].Normal);
                        break;
                    case 2:
                        SlideOnPlanes(ref core, ref a, planes, ref planeCount);
                        break;
                    case 3:
                        if (Vector3.Cross(planes[2].Normal, planes[0].Normal).LengthSquared() < 0.0001f)
                        {
                            planes[0] = planes[1];
                        }

                        planes[1] = planes[2];
                        planeCount = 2;
                        SlideOnPlanes(ref core, ref a, planes, ref planeCount);
                        break;
                    default:
                        MoveSlide(selection, index, planes[3].Normal, 0);
                        planeCount = 0;
                        break;
                }
            }
            else
            {
                core.Velocity = Vector3.Zero;
                a = Vector3.Zero;
            }

            stop = elapsed >= step;
        }

        // Down again by what the step up climbed; the net climb goes out.
        if (stepping && stepHeight != 0)
        {
            var before = _bodies[index].World.Translation;
            MoveSlide(selection, index, -up, 5);
            var upSquared = up.LengthSquared();
            if (upSquared <= 0.0001f)
            {
                parameters.StepUp = stepHeight;
            }
            else
            {
                var down = Vector3.Dot(before - _bodies[index].World.Translation, up) / upSquared;
                if (down < 0.99f)
                {
                    parameters.StepUp = (1 - down) * stepHeight;
                }
            }
        }

        return Finish(index, rotates, elapsed);
    }

    /// <summary>
    /// Moves an object to a local matrix in one tick (Object_MoveTo, slot 56, 100A8F20): the velocity
    /// is the way there, the angular velocity the turn there (from the engine's quaternions, conj(from)
    /// ⊗ to), then a physics step of one tick. Paths move their objects so, and what stands on them
    /// gets their velocity in the contact.
    /// </summary>
    public bool MoveTo(int index, in Matrix4x4 local, ref MoveParameters parameters)
    {
        if (!_objects.Exists(index))
        {
            return true;
        }

        ref var core = ref _objects.Core(index);
        var motion = MotionTo(core.LocalMatrix, local);
        core.Velocity = motion.Velocity;
        core.RotationAxis = motion.RotationAxis;
        core.RotationSpeed = motion.RotationSpeed;
        return Move(-1, index, 1f, ref parameters);
    }

    /// <summary>
    /// The velocities that take <paramref name="current"/> to <paramref name="local"/> in a tick, as
    /// <see cref="MoveTo"/> sets them: the way there, and the turn there from the engine's
    /// quaternions (conj(from) ⊗ to) as an axis and turns.
    /// </summary>
    public static Motion MotionTo(in Matrix4x4 current, in Matrix4x4 local)
    {
        var from = EngineQuaternion(current);
        from = new Quaternion(-from.X, -from.Y, -from.Z, from.W);
        var to = EngineQuaternion(local);
        var turn = Hamilton(from, to);
        var velocity = local.Translation - current.Translation;
        var axis = new Vector3(turn.X, turn.Y, turn.Z);
        var axisSquared = axis.LengthSquared();
        if (axisSquared <= 0.000001f)
        {
            return new Motion(Vector3.UnitX, 0, velocity);
        }

        // The matrices of a long turn drift from unit length, and past ±1 the arc cosine is NaN.
        var angle = Math.Acos(Math.Clamp(turn.W, -1, 1));
        return new Motion(axis * (1 / MathF.Sqrt(axisSquared)), (float)((angle + angle) * 0.1591549430918953), velocity);
    }

    /// <summary>
    /// <see cref="MoveTo"/> for a world matrix (slot 57, 100A9000): a child's target becomes
    /// world · parent⁻¹ (the parent's rotation counts even with ParentTranslationOnly).
    /// </summary>
    public bool MoveToWorld(int index, in Matrix4x4 world, ref MoveParameters parameters)
    {
        if (!_objects.Exists(index))
        {
            return false;
        }

        var parent = _objects.Core(index).Parent;
        if (parent == 0)
        {
            return MoveTo(index, world, ref parameters);
        }

        if (!_objects.Exists(parent))
        {
            return false;
        }

        return MoveTo(index, world * RigidInverse(_bodies[parent].World), ref parameters);
    }

    /// <summary>
    /// A rotation matrix as the engine's quaternion (Shepperd's method, 100A9330): the matrix is the
    /// standard column-vector rotation of the quaternion stored by rows.
    /// </summary>
    public static Quaternion EngineQuaternion(in Matrix4x4 m)
    {
        Span<float> q = stackalloc float[4];
        var trace = m.M11 + m.M22 + m.M33;
        if (trace > 0)
        {
            var root = MathF.Sqrt(trace + 1);
            var s = 0.5f / root;
            q[3] = 0.5f * root;
            q[0] = (Element(m, 2, 1) - Element(m, 1, 2)) * s;
            q[1] = (Element(m, 0, 2) - Element(m, 2, 0)) * s;
            q[2] = (Element(m, 1, 0) - Element(m, 0, 1)) * s;
        }
        else
        {
            var i = m.M22 > m.M11 ? 1 : 0;
            if (m.M33 > Element(m, i, i))
            {
                i = 2;
            }

            var j = (i + 1) % 3;
            var k = (j + 1) % 3;
            var root = MathF.Sqrt(Element(m, i, i) - (Element(m, k, k) + Element(m, j, j)) + 1);
            q[i] = 0.5f * root;
            var s = 0.5f / root;
            q[3] = (Element(m, k, j) - Element(m, j, k)) * s;
            q[j] = (Element(m, j, i) + Element(m, i, j)) * s;
            q[k] = (Element(m, k, i) + Element(m, i, k)) * s;
        }

        return new Quaternion(q[0], q[1], q[2], q[3]);
    }

    // The Hamilton product a ⊗ b (100A94B0).
    private static Quaternion Hamilton(Quaternion a, Quaternion b) => new(
        (b.W * a.X) + (a.W * b.X) + (a.Y * b.Z) - (a.Z * b.Y),
        (a.W * b.Y) + (a.Z * b.X) + (b.W * a.Y) - (a.X * b.Z),
        (a.W * b.Z) + (b.W * a.Z) + (b.Y * a.X) - (b.X * a.Y),
        (a.W * b.W) - (b.X * a.X) - (b.Y * a.Y) - (a.Z * b.Z));

    private static float Element(in Matrix4x4 m, int row, int column) => (row, column) switch
    {
        (0, 0) => m.M11,
        (0, 1) => m.M12,
        (0, 2) => m.M13,
        (1, 0) => m.M21,
        (1, 1) => m.M22,
        (1, 2) => m.M23,
        (2, 0) => m.M31,
        (2, 1) => m.M32,
        _ => m.M33,
    };

    // The larger root of p·τ² + q·τ + r = 0 (100A6C60).
    private static bool SolveStep(float p, float q, float r, out float root)
    {
        var inverse = 1 / p;
        var half = q * inverse * -0.5f;
        var discriminant = (half * half) - (inverse * r);
        if (discriminant < 0)
        {
            root = 0;
            return false;
        }

        root = half + MathF.Sqrt(discriminant);
        return true;
    }

    // Where the object's velocities take its local matrix in τ ticks: turned by the angular
    // velocity with ROTATION, the translation moved by v·τ.
    private static Matrix4x4 StepMatrix(in ObjectCore core, float tau, bool rotates)
    {
        var local = core.LocalMatrix;
        if (!rotates)
        {
            local.Translation += core.Velocity * tau;
            return local;
        }

        var motion = VelocityMatrix(core, tau);
        var result = local * motion;
        result.Translation = local.Translation + motion.Translation;
        return result;
    }

    // The velocity loses its part into the plane; so does the acceleration.
    private static void SlideOnPlane(ref ObjectCore core, ref Vector3 a, Vector3 normal)
    {
        core.Velocity -= Project(core.Velocity, normal);
        a -= Project(a, normal);
    }

    // Along the line of two planes; nearly parallel planes leave the second alone.
    private static void SlideOnPlanes(ref ObjectCore core, ref Vector3 a, Span<Plane> planes, ref int count)
    {
        var line = Vector3.Cross(planes[0].Normal, planes[1].Normal);
        if (line.LengthSquared() >= 0.0001f)
        {
            line = Normalize(line);
            core.Velocity = Project(core.Velocity, line);
            a = Project(a, line);
        }
        else
        {
            planes[0] = planes[1];
            count = 1;
            SlideOnPlane(ref core, ref a, planes[0].Normal);
        }
    }

    // The turn an object without ROTATION makes after its step, unchecked: L = L · R(ω, time).
    // ReviewV2 №160: без поворота матрица и границы те же, что MovePosition уже внёс в хэш, —
    // перевставка (Remove по ячейкам и добавление) пропускается. Порядок в ячейках на запросы
    // не влияет: QueryHash сортирует результат по индексу.
    private void TurnBy(int index, float time)
    {
        ref var core = ref _objects.Core(index);
        var turn = VelocityMatrix(core, time);
        if (!IsIdentityRotation(turn))
        {
            var local = core.LocalMatrix;
            var turned = local * turn;
            turned.Translation = local.Translation;
            core.SetLocalMatrix(turned);
            Relink(index);
        }
    }

    private bool Finish(int index, bool rotates, float elapsed)
    {
        if (!rotates && _objects.Exists(index))
        {
            TurnBy(index, elapsed);
        }

        return Leave(true);
    }

    private bool Leave(bool result)
    {
        _depth--;
        _objects.DeliverPosted();
        return result;
    }
}
