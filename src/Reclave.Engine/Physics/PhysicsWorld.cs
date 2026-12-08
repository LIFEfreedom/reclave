using System.Numerics;
using Reclave.Formats.Surfaces;

namespace Reclave.Engine.Physics;

/// <summary>
/// The physics of one world's objects (CWorld_PhysState, GameWorld.dll; analysis/engine/physics.md),
/// shared by the server and the client: world matrices and boxes, the space hash, selections,
/// checked placement, the physics step with its events and reactions, traces and media. The owner
/// keeps the objects (<see cref="IPhysicsObjects"/>); this class keeps what the engine keeps beside
/// them. The server's variant also collects the intersection notifications (0x03). Not reentrant
/// across threads: one world, one thread.
/// </summary>
public sealed partial class PhysicsWorld
{
    /// <summary>Stack of selections (world+76): 16 lists.</summary>
    public const int SelectionDepth = 16;

    private const int MaxStepDepth = 2;
    private const int MaxChildren = 17;

    private readonly IPhysicsObjects _objects;
    private readonly bool _server;
    private readonly Body[] _bodies = new Body[WorldLimits.Objects];
    private readonly bool[] _updating = new bool[WorldLimits.Objects];
    private readonly SpaceHash _hash = new();
    private readonly Dictionary<int, BspCollision?> _models = [];
    private readonly List<int>[] _selections = [.. Enumerable.Range(0, SelectionDepth).Select(_ => new List<int>())];
    private readonly Stack<List<int>> _lists = new();
    private int _selectionCount;
    private int _depth;

    /// <param name="objects">The objects' owner.</param>
    /// <param name="server">
    /// The server's physics: the hash also answers INTERSECTNOTIFY, and a successful checked move
    /// queues 0x03 to both sides.
    /// </param>
    public PhysicsWorld(IPhysicsObjects objects, bool server)
    {
        _objects = objects;
        _server = server;
    }

    /// <summary>Console output of the physics ("Slow: CInfo false" and the like).</summary>
    public Action<string>? Log { get; set; }

    /// <summary>Старая и новая область объекта NAVIGATION после привязки, движения или удаления.</summary>
    public Action<Box3, Box3>? NavigationChanged { get; set; }

    /// <summary>Среды физической модели в мировой коробке для впекания динамического препятствия.</summary>
    public MediumFlags NavigationMediumFlags(int index, in Box3 box)
    {
        if (!_objects.Exists(index) || !IsPresent(index)) { return MediumFlags.None; }
        var state = _objects.Core(index).Physics;
        return state.Primitive == PrimitiveType.Model && PhysicsModel(state.Model) is { } model
            ? model.GetCombinedMediumFlags(new ModelTransform(_bodies[index].World), box) : MediumFlags.None;
    }

    /// <summary>Forgets every object and model: the world closes.</summary>
    public void Clear()
    {
        Array.Clear(_bodies);
        Array.Clear(_updating);
        _hash.Clear();
        _models.Clear();
        foreach (var list in _selections)
        {
            list.Clear();
        }

        _selectionCount = 0;
        _depth = 0;
    }

    /// <summary>The object's world matrix (+168) as the last relink left it; identity when there is no object.</summary>
    public Matrix4x4 WorldMatrix(int index) =>
        (uint)index < WorldLimits.Objects && _bodies[index].Present ? _bodies[index].World : Matrix4x4.Identity;

    /// <summary>The box of the object's state at its world matrix (+44).</summary>
    public Box3 Bounds(int index) => (uint)index < WorldLimits.Objects ? _bodies[index].Bounds : default;

    /// <summary>Whether the object has entered this physics (<see cref="Add"/>) and not left it.</summary>
    public bool IsPresent(int index) => (uint)index < WorldLimits.Objects && _bodies[index].Present;

    /// <summary>Whether the object is in the space hash now.</summary>
    public bool IsInHash(int index) => (uint)index < WorldLimits.Objects && _bodies[index].InHash;

    /// <summary>
    /// An object entered the world at its local matrix: world matrix, box and hash (Object_Init
    /// places it by slot 39 before its keys are read; its state is still the default one then).
    /// </summary>
    public void Add(int index)
    {
        _bodies[index] = new Body { Present = true };
        Relink(index);
    }

    /// <summary>The object left the world: out of the hash.</summary>
    public void Remove(int index)
    {
        if ((uint)index < WorldLimits.Objects)
        {
            if (_bodies[index].Navigation) { NavigationChanged?.Invoke(_bodies[index].Bounds, _bodies[index].Bounds); }
            _hash.Remove(index);
            _bodies[index] = default;
        }
    }

    /// <summary>
    /// After any change of place (slot 17, 100A2D70): world matrix from the local one and the parent's
    /// (only the parent's translation with ParentTranslationOnly), box, hash — out of it while
    /// HASHDIRTY (0x40) is set — and the same for the children, without collision checks.
    /// </summary>
    public void Relink(int index)
    {
        if (!_objects.Exists(index))
        {
            return;
        }

        ref var core = ref _objects.Core(index);
        ref var body = ref _bodies[index];
        var oldBounds = body.Bounds;
        var wasNavigation = body.Navigation;
        body.Present = true;
        body.World = ComposeWorld(core);
        body.Bounds = StateBounds(core.Physics, body.World);
        body.Navigation = (core.Collision & CollisionFlags.Navigation) != 0;
        if (wasNavigation || body.Navigation) { NavigationChanged?.Invoke(oldBounds, body.Bounds); }
        if ((core.Flags & ObjectFlags.HashDirty) != 0)
        {
            _hash.Remove(index);
            body.InHash = false;
        }
        else
        {
            _hash.Insert(index, body.Bounds);
            body.InHash = true;
        }

        if (_objects.FirstChild(index) != 0)
        {
            UpdateTree(index);
        }
    }

    /// <summary>
    /// The box of a state placed by a matrix (slot 14, 100A29C0): ±8 around the matrix's translation
    /// and the primitive's box.
    /// </summary>
    public Box3 StateBounds(in PhysicsState state, in Matrix4x4 matrix)
    {
        var center = matrix.Translation;
        var box = new Box3(center - new Vector3(8), center + new Vector3(8));
        return state.Primitive == PrimitiveType.None ? box : Box3.Union(box, PrimitiveBounds(state, matrix));
    }

    // ---- Checked placement (slots 35, 39–42) and velocities (44–47), hash switches (50, 51) ----

    /// <summary>
    /// Replaces the object's physics state if the new one fits where the object is (slot 35,
    /// 100A9AE0); false — something blocks it and nothing changes.
    /// </summary>
    public bool SetPhysics(int index, in PhysicsState state)
    {
        if (!_objects.Exists(index))
        {
            return false;
        }

        var world = _bodies[index].World;
        var none = CollisionInfo.Create();
        if (Intersects(-1, state, world, world, index, false, ref none, CollisionFlags.None, -1, -1))
        {
            return false;
        }

        _objects.Core(index).Physics = state;
        Relink(index);
        return true;
    }

    /// <summary>
    /// Replaces the object's physics state and moves it to <paramref name="position"/> at once, if the
    /// new state fits there (slot 36, 100A9A20): checked against the hash without the object, without
    /// info or notifications; the world matrix with the new position becomes the local one. A
    /// character changes its box so — standing, crouching, dead. False — nothing changes.
    /// </summary>
    public bool SetPhysicsAt(int index, in PhysicsState state, Vector3 position)
    {
        if (!_objects.Exists(index))
        {
            return false;
        }

        var matrix = _bodies[index].World;
        matrix.Translation = position;
        var none = CollisionInfo.Create();
        if (Intersects(-1, state, matrix, matrix, index, false, ref none, CollisionFlags.None, -1, -1))
        {
            return false;
        }

        ref var core = ref _objects.Core(index);
        core.Physics = state;
        core.SetLocalMatrix(matrix);
        Relink(index);
        return true;
    }

    /// <summary>
    /// Brings the velocity towards <paramref name="target"/> by at most |<paramref name="step"/>| (slot
    /// 49, 100A9FD0): axes whose step is 0 keep their velocity, the others move along the difference.
    /// A character's drag works so, once per physics step.
    /// </summary>
    public void AccelerateTo(int index, Vector3 target, Vector3 step)
    {
        if (!_objects.Exists(index))
        {
            return;
        }

        ref var core = ref _objects.Core(index);
        var v = core.Velocity;
        var dx = step.X == 0 ? 0 : target.X - v.X;
        var dy = step.Y == 0 ? 0 : target.Y - v.Y;
        var dz = step.Z == 0 ? 0 : target.Z - v.Z;
        var difference = (float)Math.Sqrt(((double)dz * dz) + ((double)dy * dy) + ((double)dx * dx));
        if (difference <= 0)
        {
            return;
        }

        var reach = Math.Sqrt(((double)step.Z * step.Z) + ((double)step.Y * step.Y) + ((double)step.X * step.X));
        var s = reach > difference ? difference : (float)reach;
        var k = (double)s / difference;
        if (step.X != 0)
        {
            v.X = (float)((k * dx) + v.X);
        }

        if (step.Y != 0)
        {
            v.Y = (float)((k * dy) + v.Y);
        }

        if (step.Z != 0)
        {
            v.Z = (float)((k * dz) + v.Z);
        }

        core.Velocity = v;
    }

    /// <summary>
    /// Puts the object at a local matrix if its state fits there (slot 39, 100A9C00); the check takes
    /// the matrix as a world one, as the engine does.
    /// </summary>
    public bool Place(int index, in Matrix4x4 local)
    {
        if (!_objects.Exists(index) || Blocked(index, local))
        {
            return false;
        }

        _objects.Core(index).SetLocalMatrix(local);
        Relink(index);
        return true;
    }

    /// <summary>
    /// Moves the object to a position keeping its world rotation, if it fits (slot 40, 100A9B50); the
    /// world matrix with the new position becomes the local one.
    /// </summary>
    public bool PlaceAt(int index, Vector3 position)
    {
        if (!_objects.Exists(index))
        {
            return false;
        }

        var matrix = _bodies[index].World;
        matrix.Translation = position;
        if (Blocked(index, matrix))
        {
            return false;
        }

        _objects.Core(index).SetLocalMatrix(matrix);
        Relink(index);
        return true;
    }

    /// <summary>
    /// Turns the object keeping its world position (slot 41, 100A9DB0): a child is never checked, an
    /// object without ROTATION neither.
    /// </summary>
    public bool Turn(int index, in Matrix4x4 rotation)
    {
        if (!_objects.Exists(index))
        {
            return false;
        }

        ref var core = ref _objects.Core(index);
        var matrix = rotation;
        matrix.Translation = _bodies[index].World.Translation;
        if (core.Parent == 0 && core.Physics.Rotates && Blocked(index, matrix))
        {
            return false;
        }

        core.SetLocalMatrix(matrix);
        Relink(index);
        return true;
    }

    /// <summary>
    /// Puts the object at a local matrix with its velocities, unchecked, and relinks it: the client's
    /// prediction putting a copy where the server will have it for the frame it steps.
    /// </summary>
    public void Arrange(int index, in Matrix4x4 local, in Motion motion)
    {
        if (!_objects.Exists(index))
        {
            return;
        }

        ref var core = ref _objects.Core(index);
        core.SetLocalMatrix(local);
        core.Velocity = motion.Velocity;
        core.RotationAxis = motion.RotationAxis;
        core.RotationSpeed = motion.RotationSpeed;
        Relink(index);
    }

    /// <summary>
    /// Puts the object at a world matrix if it fits there (slot 42, 100A9E90); a child's local matrix
    /// becomes world · parent⁻¹. No notifications.
    /// </summary>
    public bool PlaceInWorld(int index, in Matrix4x4 world)
    {
        if (!_objects.Exists(index) || Blocked(index, world))
        {
            return false;
        }

        ref var core = ref _objects.Core(index);
        var local = world;
        if (core.Parent != 0)
        {
            if (!_objects.Exists(core.Parent))
            {
                return false;
            }

            local = world * RigidInverse(_bodies[core.Parent].World);
        }

        core.SetLocalMatrix(local);
        Relink(index);
        return true;
    }

    /// <summary>Slot 44.</summary>
    public void SetVelocity(int index, Vector3 velocity)
    {
        if (_objects.Exists(index))
        {
            _objects.Core(index).Velocity = velocity;
        }
    }

    /// <summary>Slot 46.</summary>
    public void AddVelocity(int index, Vector3 velocity)
    {
        if (_objects.Exists(index))
        {
            _objects.Core(index).Velocity += velocity;
        }
    }

    /// <summary>Angular velocity (slot 47): an axis and turns per tick about it.</summary>
    public void SetRotationVelocity(int index, Vector3 axis, float turns)
    {
        if (_objects.Exists(index))
        {
            ref var core = ref _objects.Core(index);
            core.RotationAxis = axis;
            core.RotationSpeed = turns;
        }
    }

    /// <summary>Both velocities at once (slot 45, the 28 bytes at +68).</summary>
    public void SetMotion(int index, in Motion motion)
    {
        if (_objects.Exists(index))
        {
            ref var core = ref _objects.Core(index);
            core.RotationAxis = motion.RotationAxis;
            core.RotationSpeed = motion.RotationSpeed;
            core.Velocity = motion.Velocity;
        }
    }

    /// <summary>Both velocities of an object (+68).</summary>
    public Motion GetMotion(int index)
    {
        if (!_objects.Exists(index))
        {
            return default;
        }

        ref readonly var core = ref _objects.Core(index);
        return new Motion(core.RotationAxis, core.RotationSpeed, core.Velocity);
    }

    /// <summary>
    /// Takes the object out of the hash until <see cref="EnableHash"/> (slot 50, 100A9840): it sets
    /// HASHDIRTY, and the next relink leaves the object out.
    /// </summary>
    public void DisableHash(int index)
    {
        if (_objects.Exists(index))
        {
            _objects.Core(index).Flags |= ObjectFlags.HashDirty;
        }
    }

    /// <summary>Back into the hash (slot 51, 100AA130).</summary>
    public void EnableHash(int index)
    {
        if (!_objects.Exists(index))
        {
            return;
        }

        ref var core = ref _objects.Core(index);
        if ((core.Flags & ObjectFlags.HashDirty) == 0)
        {
            return;
        }

        core.Flags &= ~ObjectFlags.HashDirty;
        ref var body = ref _bodies[index];
        if (!body.InHash)
        {
            _hash.Insert(index, body.Bounds);
            body.InHash = true;
            if (body.Navigation) { NavigationChanged?.Invoke(body.Bounds, body.Bounds); }
        }
    }

    // ---- Selections (slots 73–97) ----

    /// <summary>A new empty selection on top of the stack (slot 74); its number is its place.</summary>
    public int PushEmptySelection()
    {
        if (_selectionCount >= SelectionDepth)
        {
            throw new InvalidOperationException("Selection stack overflow.");
        }

        _selections[_selectionCount].Clear();
        return _selectionCount++;
    }

    /// <summary>A copy of the top selection on top of the stack (slot 73).</summary>
    public int PushSelection()
    {
        var top = _selectionCount - 1;
        var selection = PushEmptySelection();
        if (top >= 0)
        {
            _selections[selection].AddRange(_selections[top]);
        }

        return selection;
    }

    /// <summary>Drops the top selection (slot 75).</summary>
    public void PopSelection()
    {
        if (_selectionCount == 0)
        {
            throw new InvalidOperationException("Selection stack underflow.");
        }

        _selections[--_selectionCount].Clear();
    }

    /// <summary>The objects of a selection (slot 95).</summary>
    public IReadOnlyList<int> GetSelection(int selection) => Selection(selection);

    /// <summary>Every object of the world (slot 76).</summary>
    public void SelectAll(int selection)
    {
        var list = Selection(selection);
        for (var i = 1; i < WorldLimits.Objects; i++)
        {
            if (_objects.Exists(i) && !list.Contains(i))
            {
                list.Add(i);
            }
        }
    }

    /// <summary>One object, once (slot 77).</summary>
    public void Select(int selection, int index)
    {
        var list = Selection(selection);
        if (_objects.Exists(index) && !list.Contains(index))
        {
            list.Add(index);
        }
    }

    /// <summary>Takes an object out of a selection (slot 87).</summary>
    public void Deselect(int selection, int index) => Selection(selection).Remove(index);

    /// <summary>Slot 93.</summary>
    public bool IsSelected(int selection, int index) => Selection(selection).Contains(index);

    /// <summary>
    /// Objects of the hash whose boxes touch a box and whose OBJECT_FLAGS, INTERSECTIONFLAGS or (on the
    /// server) INTERSECTNOTIFY meet <paramref name="mask"/> (slot 83, 100AABF0).
    /// </summary>
    public void SelectBox(int selection, in Box3 box, CollisionFlags mask)
    {
        var found = RentList();
        try
        {
            QueryHash(box, mask, mask, mask, found);
            AddAll(selection, found);
        }
        finally
        {
            ReturnList(found);
        }
    }

    /// <summary>
    /// Objects whose primitives touch a state placed at a matrix (slot 86, 100AAD80): every object of
    /// the hash in the state's box that collides with it by OBJECT_FLAGS and INTERSECTIONFLAGS, tested
    /// primitive against primitive where it stands. Triggers find their activators so.
    /// </summary>
    public void SelectIntersecting(int selection, in Matrix4x4 matrix, in PhysicsState state)
    {
        if (state.Primitive == PrimitiveType.None)
        {
            return;
        }

        var candidates = RentList();
        var found = RentList();
        try
        {
            QueryHash(StateBounds(state, matrix), (CollisionFlags)0xFFFF, (CollisionFlags)0xFFFF, (CollisionFlags)0xFFFF, candidates);
            foreach (var c in candidates)
            {
                if (c == state.ExcludeObject || !_objects.Exists(c))
                {
                    continue;
                }

                var other = _objects.Core(c).Physics;
                if ((other.Intersection & state.Collision) == 0 && (other.Collision & state.Intersection) == 0)
                {
                    continue;
                }

                var at = other.Rotates ? _bodies[c].World : Matrix4x4.CreateTranslation(_bodies[c].World.Translation);
                var none = CollisionInfo.Create();
                if (IntersectStates(other, state, at, at, matrix, matrix, false, ref none))
                {
                    found.Add(c);
                }
            }

            AddAll(selection, found);
        }
        finally
        {
            ReturnList(candidates);
            ReturnList(found);
        }
    }

    /// <summary>The same for a state standing at a point without rotation (slot 85).</summary>
    public void SelectIntersecting(int selection, Vector3 point, in PhysicsState state) =>
        SelectIntersecting(selection, Matrix4x4.CreateTranslation(point), state);

    // ---- Helpers ----

    /// <summary>
    /// The rigid inverse the engine uses (100252B0): the rotation transposed, the translation turned
    /// back by it.
    /// </summary>
    public static Matrix4x4 RigidInverse(in Matrix4x4 m) => BuiltInShapes.RigidInverse(m);

    /// <summary>
    /// The engine's rotation by an axis and turns (1009F920): the axis as given, angle 2π·turns; as a
    /// row-vector matrix it turns the other way than Matrix4x4.CreateFromAxisAngle.
    /// </summary>
    public static Matrix4x4 AxisTurns(Vector3 axis, float turns)
    {
        var angle = (turns + (double)turns) * Math.PI;
        var c = (float)Math.Cos(angle);
        var s = (float)Math.Sin(angle);
        float x = axis.X, y = axis.Y, z = axis.Z;
        var t = 1 - c;
        return new Matrix4x4(
            ((1 - (x * x)) * c) + (x * x), (t * y * x) - (s * z), (t * z * x) + (s * y), 0,
            (t * y * x) + (s * z), ((1 - (y * y)) * c) + (y * y), (t * z * y) - (s * x), 0,
            (t * z * x) - (s * y), (t * z * y) + (s * x), ((1 - (z * z)) * c) + (z * z), 0,
            0, 0, 0, 1);
    }

    /// <summary>
    /// The object's motion over <paramref name="time"/> ticks as a matrix (100DB3B0, 100DB330): the
    /// rotation by its angular velocity and the translation velocity × time; at exactly one tick an
    /// angular speed of 0.0001 turns or less is none.
    /// </summary>
    public static Matrix4x4 VelocityMatrix(in ObjectCore core, float time)
    {
        Matrix4x4 matrix;
        if (time == 1f)
        {
            matrix = MathF.Abs(core.RotationSpeed) <= 0.0001f ? Matrix4x4.Identity : AxisTurns(core.RotationAxis, core.RotationSpeed);
            matrix.Translation = core.Velocity;
        }
        else
        {
            matrix = AxisTurns(core.RotationAxis, time * core.RotationSpeed);
            matrix.Translation = core.Velocity * time;
        }

        return matrix;
    }

    private static bool IsIdentityRotation(in Matrix4x4 m) =>
        m.M11 == 1 && m.M12 == 0 && m.M13 == 0 && m.M21 == 0 && m.M22 == 1 && m.M23 == 0 && m.M31 == 0 && m.M32 == 0 && m.M33 == 1;

    // A vector's part along a direction (100A9290); none along a zero direction.
    private static Vector3 Project(Vector3 v, Vector3 direction)
    {
        var d2 = direction.LengthSquared();
        return d2 == 0 ? Vector3.Zero : direction * (Vector3.Dot(v, direction) / d2);
    }

    // Normalizes, leaving a zero vector zero (1009FA80).
    private static Vector3 Normalize(Vector3 v)
    {
        var length = v.Length();
        return length == 0 ? Vector3.Zero : v * (1 / length);
    }

    private List<int> Selection(int selection) =>
        selection >= 0 && selection < _selectionCount ? _selections[selection] : throw new ArgumentOutOfRangeException(nameof(selection));

    // Appends found objects: straight into an empty selection, once each into a filled one (slot 77).
    private void AddAll(int selection, List<int> found)
    {
        var list = Selection(selection);
        var dedupe = list.Count > 0;
        foreach (var index in found)
        {
            if (!dedupe || !list.Contains(index))
            {
                list.Add(index);
            }
        }
    }

    private List<int> RentList() => _lists.Count > 0 ? _lists.Pop() : [];

    private void ReturnList(List<int> list)
    {
        list.Clear();
        _lists.Push(list);
    }

    // Objects of the hash whose boxes touch the box and whose OBJECT_FLAGS meet mask1,
    // INTERSECTIONFLAGS mask2 or, on the server, INTERSECTNOTIFY mask3 (100A0D20); by index.
    private void QueryHash(in Box3 box, CollisionFlags mask1, CollisionFlags mask2, CollisionFlags mask3, List<int> result)
    {
        var start = result.Count;
        _hash.Query(box, result);
        var kept = start;
        for (var i = start; i < result.Count; i++)
        {
            var index = result[i];
            if (!_objects.Exists(index) || !_bodies[index].Bounds.Overlaps(box))
            {
                continue;
            }

            ref readonly var core = ref _objects.Core(index);
            if ((core.Collision & mask1) != 0 || (core.Intersection & mask2) != 0 || (_server && (_objects.IntersectNotify(index) & mask3) != 0))
            {
                result[kept++] = index;
            }
        }

        result.RemoveRange(kept, result.Count - kept);
        result.Sort(start, result.Count - start, null);
    }

    // Whether the object's state would be blocked standing at a matrix (the check of slots 35–42).
    private bool Blocked(int index, in Matrix4x4 matrix)
    {
        var none = CollisionInfo.Create();
        return Intersects(-1, _objects.Core(index).Physics, matrix, matrix, index, false, ref none, CollisionFlags.None, -1, -1);
    }

    private Matrix4x4 ComposeWorld(in ObjectCore core)
    {
        var local = core.LocalMatrix;
        if (core.Parent == 0 || !_objects.Exists(core.Parent))
        {
            return local;
        }

        var parent = _bodies[core.Parent].World;
        if ((core.Flags & ObjectFlags.ParentTranslationOnly) != 0)
        {
            local.Translation += parent.Translation;
            return local;
        }

        return local * parent;
    }

    // The children follow their parent without collision checks (slot 16, 100A2B20): at most 17 per
    // level, each put in the hash whatever its HASHDIRTY says, as the engine does.
    private void UpdateTree(int index)
    {
        if (_updating[index])
        {
            Log?.Invoke("(CWorld_PhysState::Phys_UpdateTree_r) Recursion.");
            return;
        }

        _updating[index] = true;
        var child = _objects.FirstChild(index);
        for (var n = 0; child != 0 && n < MaxChildren && _objects.Exists(child); n++)
        {
            ref var core = ref _objects.Core(child);
            ref var body = ref _bodies[child];
            var oldBounds = body.Bounds;
            var wasNavigation = body.Navigation;
            body.Present = true;
            body.World = ComposeWorld(core);
            body.Bounds = StateBounds(core.Physics, body.World);
            body.Navigation = (core.Collision & CollisionFlags.Navigation) != 0;
            if (wasNavigation || body.Navigation) { NavigationChanged?.Invoke(oldBounds, body.Bounds); }
            _hash.Insert(child, body.Bounds);
            body.InHash = true;
            if (_objects.FirstChild(child) != 0)
            {
                UpdateTree(child);
            }

            child = _objects.NextSibling(child);
        }

        _updating[index] = false;
    }

    // The box of one primitive (slot 15, 100A3C50): without ROTATION only the translation counts,
    // the offset only with OFFSET (turned as a row vector); a point or no type ±16, a model its
    // model's box, a sphere radius + 16, a box its box.
    private Box3 PrimitiveBounds(in PhysicsState state, in Matrix4x4 matrix)
    {
        var m = state.Rotates ? matrix : Matrix4x4.CreateTranslation(matrix.Translation);
        if ((state.Flags & PhysicsFlags.Offset) != 0)
        {
            var offset = state.Offset;
            m.Translation += state.Rotates ? Vector3.TransformNormal(offset, m) : offset;
        }

        var t = m.Translation;
        switch (state.Primitive)
        {
            case PrimitiveType.Model:
                return PhysicsModel(state.Model) is { } model ? model.Bounds(m) : new Box3(t, t);
            case PrimitiveType.Sphere:
                var reach = new Vector3((float)(state.SizeX + 0.000099999997 + 16.0));
                return new Box3(t - reach, t + reach);
            case PrimitiveType.Box:
                return OrientedBox.FromRows(m, state.Size).Bounds();
            default:
                return new Box3(t - new Vector3(16), t + new Vector3(16));
        }
    }

    // The physics model of a MODEL primitive: BSP models only, built once per world.
    private BspCollision? PhysicsModel(int resource)
    {
        if (resource <= 0)
        {
            return null;
        }

        if (!_models.TryGetValue(resource, out var model))
        {
            model = _objects.GetBspModel(resource) is { } bsp ? new BspCollision(bsp) : null;
            _models[resource] = model;
        }

        return model;
    }

    private struct Body
    {
        public Matrix4x4 World;
        public Box3 Bounds;
        public bool Present;
        public bool InHash;
        public bool Navigation;
    }
}

/// <summary>An object's two velocities (+68…+95): angular as an axis and turns per tick, and linear.</summary>
public readonly record struct Motion(Vector3 RotationAxis, float RotationSpeed, Vector3 Velocity);
