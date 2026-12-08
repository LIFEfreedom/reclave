using System.Collections.Frozen;
using System.Numerics;
using Reclave.Engine;
using Reclave.Engine.Physics;
using Reclave.Formats.Worlds;

namespace Reclave.Game;

/// <summary>
/// Client flags of the attach family (+308; analysis/gameplay/world.md §Движущиеся объекты): the
/// state of the time machine as clients see it.
/// </summary>
public static class AttachFlags
{
    /// <summary>The family's mark (100181A0); a hook follows only a target that has it.</summary>
    public const ObjectFlags Family = (ObjectFlags)0x10;

    /// <summary>Playing: the path time runs from the stored tick.</summary>
    public const ObjectFlags Running = (ObjectFlags)0x10000;

    /// <summary>Moved by the server along its path (FLAGS gamephysics, once it appeared).</summary>
    public const ObjectFlags GamePhysics = (ObjectFlags)0x20000;

    /// <summary>HELPAXIS gives the hooks' up axis.</summary>
    public const ObjectFlags HelpAxis = (ObjectFlags)0x40000;

    /// <summary>The path loops.</summary>
    public const ObjectFlags Loop = (ObjectFlags)0x80000;

    /// <summary>The path time runs backwards.</summary>
    public const ObjectFlags Reverse = (ObjectFlags)0x100000;

    /// <summary>Blocked by a big step: without a primitive until the path lets it back.</summary>
    public const ObjectFlags NonSolid = (ObjectFlags)0x200000;

    /// <summary>No matrix cache: the object follows moving targets while it stands.</summary>
    public const ObjectFlags Unreliable = (ObjectFlags)0x400000;

    /// <summary>Not drawn while stopped.</summary>
    public const ObjectFlags InvisibleWhenStopped = (ObjectFlags)0x800000;

    /// <summary>
    /// A gamephysics path that pushes (FLAGS pushing): what stands on it rides with it. The remake
    /// sends it so the client's prediction knows; the original kept it on the server.
    /// </summary>
    public const ObjectFlags Pushing = (ObjectFlags)0x1000000;
}

/// <summary>Which matrix function a class of the family has (its slot 31).</summary>
public enum AttachKind : byte
{
    /// <summary>Not of the family.</summary>
    None,

    /// <summary>The abstract Attach: where it stands.</summary>
    Attach,

    /// <summary>Hook: point 0's matrix.</summary>
    Hook,

    /// <summary>A rider-controlled hook, turned by its replicated siege aim.</summary>
    Siege,

    /// <summary>Hook_NoRotate: point 0's position, its own rotation.</summary>
    HookNoRotate,

    /// <summary>Hook_To_Target: at point 0, turned to point 1's target.</summary>
    HookToTarget,

    /// <summary>Hook_To_Line: at point 0, turned to where its reach meets the line of points 1 and 2.</summary>
    HookToLine,

    /// <summary>Engine_Rotate: turns about its axis, with pauses.</summary>
    EngineRotate,

    /// <summary>Engine_Wheel: turns by the way point 0's target went.</summary>
    EngineWheel,

    /// <summary>Engine_Path, Dynamic, Prefab: a baked path.</summary>
    Path,
}

/// <summary>The family's classes and their matrix functions.</summary>
public static class AttachClasses
{
    public static readonly FrozenDictionary<string, AttachKind> Kinds = new Dictionary<string, AttachKind>(StringComparer.OrdinalIgnoreCase)
    {
        ["Attach"] = AttachKind.Attach,
        ["AttachModel"] = AttachKind.Attach,
        ["Hook"] = AttachKind.Hook,
        ["Hook_Projectile"] = AttachKind.Hook,
        ["Hook_To_Circle"] = AttachKind.Hook,
        ["Siege"] = AttachKind.Siege,
        ["Hook_NoRotate"] = AttachKind.HookNoRotate,
        ["Hook_To_Target"] = AttachKind.HookToTarget,
        ["Hook_To_Line"] = AttachKind.HookToLine,
        ["Engine_Rotate"] = AttachKind.EngineRotate,
        ["Engine_Wheel"] = AttachKind.EngineWheel,
        ["Engine_Path"] = AttachKind.Path,
        ["Dynamic"] = AttachKind.Path,
        ["Prefab"] = AttachKind.Path,
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static AttachKind KindOf(string className) => Kinds.GetValueOrDefault(className);
}

/// <summary>
/// What the family sends clients besides the core (CAttachClientData's autovars, GameClasses.dll
/// 1001FA10; analysis/gameplay/world.md): the rest matrix, JUMP, the axis, the path resource, the
/// outer matrix, the time owner and LIGHTINGMODE. The core carries the rest: flags, the time in
/// AnimationTick, RESOURCEDATA / TYPE / sequence in Anim0…2, attach targets and points in the data
/// words (<see cref="AttachPoints"/>).
/// </summary>
[Replicated]
public partial record struct AttachState
{
    /// <summary>The rest matrix R: where the object stood when it appeared.</summary>
    public Vector3 RestPosition;

    public Quaternion RestRotation;

    /// <summary>JUMP: the object 0x20 goes on to from <see cref="JumpTick"/> + 1 ticks of path time.</summary>
    public ushort JumpTarget;
    public ushort JumpGeneration;

    /// <summary>JUMP's time in ticks, minus one; 0 — none.</summary>
    public int JumpTick;

    /// <summary>AXIS or HELPAXIS, normalized and turned by the outer matrix.</summary>
    public Vector3 Axis;

    /// <summary>The world resource of the paths (<c>XWD:world:0</c>, a prefab's own file for its objects).</summary>
    public ushort PathResource;

    /// <summary>The outer matrix a prefab placed the object with; paths are multiplied by it.</summary>
    public Vector3 OuterPosition;

    public Quaternion OuterRotation;

    /// <summary>The object whose time this one follows (0x209, a siege engine), 0 for none.</summary>
    public ushort TimeOwner;

    /// <summary>LIGHTINGMODE: 0 path time, 1 lightmaps, 2 full light.</summary>
    public byte LightingMode;

    public float SiegeYaw;

    public float SiegePitch;

    public float SiegeCharge;

    public byte SiegePhase;

    public ushort SiegeRider;

    /// <summary>The object the rider looks from; 0 means the siege itself.</summary>
    public ushort SiegeCamera;

    public float SiegeLimitX;

    public float SiegeLimitY;

    public int SiegePhaseTick;

    public int SiegeChargeDuration;

    public int SiegeReleaseDuration;

    public float SiegeReleaseCharge;

    public byte SiegeAcceleratedRelease;

    /// <summary>The path time supplied to the machine's ENGINES (Siege::0x208).</summary>
    public readonly float SiegeEngineTime(float now)
    {
        if (SiegePhase == 1)
        {
            return SiegeChargeDuration <= 0 ? 1
                : Math.Clamp((now - SiegePhaseTick) / SiegeChargeDuration, 0, 1);
        }

        if (SiegePhase != 2)
        {
            return 0;
        }

        var progress = SiegeReleaseDuration <= 0 ? 1
            : Math.Clamp((now - SiegePhaseTick) / SiegeReleaseDuration, 0, 1);
        if (SiegeAcceleratedRelease != 0)
        {
            progress *= progress;
            progress *= progress;
        }

        return SiegeReleaseCharge * (1 - progress);
    }

    /// <summary>The rest matrix R.</summary>
    public readonly Matrix4x4 Rest => Compose(RestRotation, RestPosition);

    /// <summary>The outer matrix M_ext.</summary>
    public readonly Matrix4x4 Outer => Compose(OuterRotation, OuterPosition);

    public void SetRest(in Matrix4x4 matrix)
    {
        RestPosition = matrix.Translation;
        RestRotation = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(matrix));
    }

    public void SetOuter(in Matrix4x4 matrix)
    {
        OuterPosition = matrix.Translation;
        OuterRotation = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(matrix));
    }

    private static Matrix4x4 Compose(Quaternion rotation, Vector3 position)
    {
        var matrix = Matrix4x4.CreateFromQuaternion(rotation);
        matrix.Translation = position;
        return matrix;
    }
}

/// <summary>
/// Attach points in the data words (GameClasses.dll 10017860, 1001E460, 1001E3D0): targets of points
/// 0 and 1 in word 0, 2 and 3 in word 1, 16 bits each; points 0…3 packed in words 2…5 relative to the
/// rest position, 11/11/10 bits over [−1024, 1024) rounding down (z in steps of 2). Engine_Rotate
/// keeps ACCELERATION, the pause, the turn and SPEED in words 4…7 instead.
/// </summary>
public static class AttachPoints
{
    public static int Target(in ObjectCore core, int point) => point switch
    {
        0 => core.Data0 & 0xFFFF,
        1 => (short)(core.Data0 >> 16),
        2 => core.Data1 & 0xFFFF,
        _ => (short)(core.Data1 >> 16),
    };

    public static void SetTarget(ref ObjectCore core, int point, int target)
    {
        var word = point < 2 ? 0 : 1;
        var shift = (point & 1) * 16;
        var value = (uint)core.Data(word);
        value = (value & ~(0xFFFFu << shift)) | (((uint)target & 0xFFFF) << shift);
        core.SetData(word, unchecked((int)value));
    }

    /// <summary>Point <paramref name="point"/>'s offset from the rest position.</summary>
    public static Vector3 Offset(in ObjectCore core, int point) => Unpack(unchecked((uint)core.Data(2 + point)));

    public static void SetOffset(ref ObjectCore core, int point, Vector3 offset) => core.SetData(2 + point, unchecked((int)Pack(offset)));

    public static uint Pack(Vector3 v)
    {
        const double scale = 1.0 / 2048;
        var x = unchecked((uint)(long)(((scale * v.X) + 0.5) * 4294967296.0)) & 0xFFE00000;
        var y = unchecked((uint)(long)(((scale * v.Y) + 0.5) * 2097152.0)) & 0x1FFC00;
        var z = unchecked((uint)(long)(((scale * v.Z) + 0.5) * 1024.0)) & 0x3FF;
        return x | y | z;
    }

    public static Vector3 Unpack(uint q) => new(
        (float)(((q & 0xFFE00000) * (1.0 / 4294967296.0)) - 0.5) * 2048,
        (float)(((q & 0x1FFC00) * (1.0 / 2097152.0)) - 0.5) * 2048,
        (float)(((q & 0x3FF) * (1.0 / 1024.0)) - 0.5) * 2048);

    /// <summary>Engine_Rotate's parameters as floats in words 4…7.</summary>
    public static (float Acceleration, float Pause, float Turn, float Speed) Rotation(in ObjectCore core) => (
        BitConverter.Int32BitsToSingle(core.Data4),
        BitConverter.Int32BitsToSingle(core.Data5),
        BitConverter.Int32BitsToSingle(core.Data6),
        BitConverter.Int32BitsToSingle(core.Data7));
}

/// <summary>Where the family's paths are.</summary>
public static class AttachPaths
{
    /// <summary>An element of the path record an XWD resource names (<c>XWD:file.xw:k</c>), or null.</summary>
    public static PathElement? Find(ResourceManager files, MapResources resources, int resource, int element)
    {
        if (resource <= 0 || resource >= resources.Count || resources.ClassOf(resource) != ResourceClass.WorldData)
        {
            return null;
        }

        var file = ResourceNames.Rest(resources.NameOf(resource));
        var record = 0;
        var colon = file.LastIndexOf(':');
        if (colon > 0 && int.TryParse(file.AsSpan(colon + 1), out var parsed))
        {
            record = parsed;
            file = file[..colon];
        }

        return files.GetWorld(file)?.Paths(record)?[element];
    }
}

/// <summary>
/// ReviewV4 #242 (#151): resolved path elements, kept so that a path object moved every tick
/// or drawn every frame does not cut the resource name anew. ReviewV7 D7-2: an answer holds
/// only for the name it was found under - a world change brings a new table whose numbers
/// start over, and a client's table may set a number later or anew.
/// </summary>
public sealed class PathElementCache
{
    private readonly Dictionary<(int Resource, int Element), (string Name, PathElement? Element)> _found = [];
    private MapResources? _resources;

    public PathElement? Find(ResourceManager files, MapResources resources, int resource, int element)
    {
        // A new world's table: the last world's answers are dropped, not kept for nothing.
        if (!ReferenceEquals(_resources, resources))
        {
            _found.Clear();
            _resources = resources;
        }

        // NameOf hands back the stored string, so the check allocates nothing.
        var name = resources.NameOf(resource);
        if (_found.TryGetValue((resource, element), out var cached) && ReferenceEquals(cached.Name, name))
        {
            return cached.Element;
        }

        var found = AttachPaths.Find(files, resources, resource, element);
        _found[(resource, element)] = (name, found);
        return found;
    }
}

/// <summary>An object as the matrix functions see it: its core, family state, kind and world matrix.</summary>
public readonly record struct AttachView(int Index, AttachKind Kind, ObjectCore Core, AttachState State, Matrix4x4 World);

/// <summary>The matrix an object last computed and the path time it was for (10017B10); unreliable objects skip it.</summary>
public sealed class AttachCache
{
    public float Time { get; set; } = -1;

    public Matrix4x4 Matrix { get; set; } = Matrix4x4.Identity;

    public void Reset() => Time = -1;
}

/// <summary>What the matrix functions need from a side's world.</summary>
public interface IAttachWorld
{
    /// <summary>An object of the world, family or not; false when there is none.</summary>
    bool TryGetObject(int index, out AttachView view);

    /// <summary>The object's matrix cache, or null.</summary>
    AttachCache? Cache(int index);

    /// <summary>A path element of a world resource (XWD), or null.</summary>
    PathElement? Path(int resource, int element);

    /// <summary>The time its owner gives an object (0x208); 0 when the owner does not answer.</summary>
    float OwnerTime(int owner, int index, float now);
}

/// <summary>
/// Where the family's objects are at a moment (GameClasses.dll 10019040, 10017B10, 10019C60 and the
/// classes' slot 31): the same code on the server, for objects it moves or is asked about, and on
/// clients, which draw every object of the family by it at their own tick and fraction. Row
/// vectors; the engine's rotations (<see cref="PhysicsWorld.AxisTurns"/>).
/// </summary>
public static class AttachMotion
{
    private const int MaxDepth = 16;

    /// <summary>
    /// The path time in seconds at <paramref name="now"/> ticks (10019040): a time owner's answer;
    /// while running (now − T)·0.05, or (T − now)·0.05 in reverse; stopped T·0.05.
    /// </summary>
    public static float Time(IAttachWorld world, in AttachView obj, float now)
    {
        if (obj.State.TimeOwner != 0)
        {
            return world.OwnerTime(obj.State.TimeOwner, obj.Index, now);
        }

        var stored = obj.Core.AnimationTick;
        if ((obj.Core.Flags & AttachFlags.Running) == 0)
        {
            return (float)(stored * 0.05);
        }

        return (float)(((obj.Core.Flags & AttachFlags.Reverse) != 0 ? stored - now : now - stored) * 0.05);
    }

    /// <summary>The same world with every cache off: what the matrix functions give from the objects alone.</summary>
    public static IAttachWorld WithoutCaches(IAttachWorld world) => new Uncached(world);

    /// <summary>The object's matrix at its own time at <paramref name="now"/> ticks.</summary>
    public static Matrix4x4 Current(IAttachWorld world, int index, float now) =>
        world.TryGetObject(index, out var obj) ? Cached(world, obj, Time(world, obj, now), now, 0) : Matrix4x4.Identity;

    /// <summary>
    /// The matrix at path time <paramref name="time"/> through the object's cache (10017B10): the
    /// cache answers for the same time unless the object is unreliable. The cache is keyed by its
    /// own time only, so a stopped hook keeps the matrix it first computed, as in the engine.
    /// </summary>
    public static Matrix4x4 Cached(IAttachWorld world, in AttachView obj, float time, float now, int depth)
    {
        var cache = world.Cache(obj.Index);
        if (cache is not null && (obj.Core.Flags & AttachFlags.Unreliable) == 0 && cache.Time == time)
        {
            return cache.Matrix;
        }

        var matrix = MatrixAt(world, obj, time, now, depth);
        if (cache is not null)
        {
            cache.Time = time;
            cache.Matrix = matrix;
        }

        return matrix;
    }

    /// <summary>The class's matrix at path time <paramref name="time"/> (slot 31, message 0x204).</summary>
    public static Matrix4x4 MatrixAt(IAttachWorld world, in AttachView obj, float time, float now, int depth)
    {
        switch (obj.Kind)
        {
            case AttachKind.Hook:
                return PointZero(world, obj, now, depth);
            case AttachKind.Siege:
                return Siege(world, obj, now, depth);
            case AttachKind.HookNoRotate:
            {
                var matrix = obj.State.Rest;
                matrix.Translation = PointZero(world, obj, now, depth).Translation;
                return matrix;
            }

            case AttachKind.HookToTarget:
                return HookToTarget(world, obj, now, depth);
            case AttachKind.HookToLine:
                return HookToLine(world, obj, now, depth);
            case AttachKind.EngineRotate:
                return EngineRotate(world, obj, time, now, depth);
            case AttachKind.EngineWheel:
                return EngineWheel(world, obj, now, depth);
            case AttachKind.Path:
                return Path(world, obj, time, now, depth);
            default:
                return obj.World;
        }
    }

    /// <summary>Whether two matrices are equal within <paramref name="epsilon"/> (1001E6B0).</summary>
    public static bool Equal(in Matrix4x4 a, in Matrix4x4 b, float epsilon)
    {
        if (MathF.Abs(a.M11 - b.M11) > epsilon || MathF.Abs(a.M41 - b.M41) > epsilon)
        {
            return false;
        }

        var sum = MathF.Abs(a.M12 - b.M12) + MathF.Abs(a.M13 - b.M13) + MathF.Abs(a.M14 - b.M14)
            + MathF.Abs(a.M21 - b.M21) + MathF.Abs(a.M22 - b.M22) + MathF.Abs(a.M23 - b.M23) + MathF.Abs(a.M24 - b.M24)
            + MathF.Abs(a.M31 - b.M31) + MathF.Abs(a.M32 - b.M32) + MathF.Abs(a.M33 - b.M33) + MathF.Abs(a.M34 - b.M34)
            + MathF.Abs(a.M42 - b.M42) + MathF.Abs(a.M43 - b.M43) + MathF.Abs(a.M44 - b.M44);
        return 14.0f * epsilon > sum;
    }

    /// <summary>
    /// Point <paramref name="point"/>'s matrix now (10019C60): the rest rotation at the point's rest
    /// position when it is its own target; carried by a family target's move from its rest to its
    /// current matrix; only the position when the target is missing or not of the family.
    /// </summary>
    public static Matrix4x4 PointMatrix(IAttachWorld world, in AttachView obj, int point, float now, int depth)
    {
        var rest = obj.State.Rest;
        var position = rest.Translation + AttachPoints.Offset(obj.Core, point);
        var target = AttachPoints.Target(obj.Core, point);
        var matrix = rest;
        matrix.Translation = position;
        if (target == obj.Index)
        {
            return matrix;
        }

        if (depth < MaxDepth && world.TryGetObject(target, out var other) && (other.Core.Flags & AttachFlags.Family) != 0)
        {
            var carried = Cached(world, other, Time(world, other, now), now, depth + 1);
            return matrix * PhysicsWorld.RigidInverse(other.State.Rest) * carried;
        }

        return Matrix4x4.CreateTranslation(position);
    }

    // M0 (1001A1F0): point 0's matrix, or where the object stands without point 0.
    private static Matrix4x4 PointZero(IAttachWorld world, in AttachView obj, float now, int depth) =>
        AttachPoints.Target(obj.Core, 0) != 0 ? PointMatrix(world, obj, 0, now, depth) : obj.World;

    private static Matrix4x4 Siege(IAttachWorld world, in AttachView obj, float now, int depth)
    {
        var basis = AttachPoints.Target(obj.Core, 0) != 0
            ? PointMatrix(world, obj, 0, now, depth)
            : obj.State.Rest;
        return Matrix4x4.CreateRotationY(-obj.State.SiegePitch * MathF.Tau)
            * Matrix4x4.CreateRotationZ(-obj.State.SiegeYaw * MathF.Tau)
            * basis;
    }

    // Rows x^, y^ = norm(z × x^), z^ = x^ × y^ (100204C0).
    private static Matrix4x4 Frame(Vector3 x, Vector3 z)
    {
        var ax = Normalize(x);
        var ay = Normalize(Vector3.Cross(z, ax));
        var az = Vector3.Cross(ax, ay);
        return new Matrix4x4(ax.X, ax.Y, ax.Z, 0, ay.X, ay.Y, ay.Z, 0, az.X, az.Y, az.Z, 0, 0, 0, 0, 1);
    }

    private static Vector3 Normalize(Vector3 v)
    {
        var length = v.Length();
        return length == 0 ? Vector3.Zero : v / length;
    }

    private static Vector3 UpAxis(in AttachView obj) => obj.State.Axis == Vector3.Zero ? Vector3.UnitZ : obj.State.Axis;

    // Hook_To_Target (1001D1A0): at point 0, turned so that point 1's rest offset points at its target.
    private static Matrix4x4 HookToTarget(IAttachWorld world, in AttachView obj, float now, int depth)
    {
        var m0 = PointZero(world, obj, now, depth);
        if (AttachPoints.Target(obj.Core, 1) == 0)
        {
            return m0;
        }

        var a = m0.Translation;
        var b = PointMatrix(world, obj, 1, now, depth).Translation;
        var rest = obj.State.Rest;
        var point = rest.Translation + AttachPoints.Offset(obj.Core, 1);
        var near = Vector3.DistanceSquared(point, b) > 0.01f ? point : rest.Translation;
        var up = (obj.Core.Flags & AttachFlags.HelpAxis) != 0 ? UpAxis(obj) : Normalize(Vector3.Cross(near - a, b - a));
        var turn = Matrix4x4.Transpose(Frame(AttachPoints.Offset(obj.Core, 1), up)) * Frame(b - a, up);
        var matrix = turn * rest;
        matrix.Translation = a;
        return matrix;
    }

    // Hook_To_Line (1001D5D0): at point 0, turned to where a circle of point 1's reach meets the line
    // through points 1 and 2 — the meeting nearer point 2.
    private static Matrix4x4 HookToLine(IAttachWorld world, in AttachView obj, float now, int depth)
    {
        var m0 = PointZero(world, obj, now, depth);
        if (AttachPoints.Target(obj.Core, 1) == 0 || AttachPoints.Target(obj.Core, 2) == 0)
        {
            return m0;
        }

        var a = m0.Translation;
        var l1 = PointMatrix(world, obj, 1, now, depth).Translation;
        var l2 = PointMatrix(world, obj, 2, now, depth).Translation;
        var direction = Normalize(l2 - l1);
        var foot = l1 - (direction * Vector3.Dot(l1 - a, direction));
        var height = Vector3.Distance(a, foot);
        var rest = obj.State.Rest;
        var reach = Vector3.Distance(rest.Translation + AttachPoints.Offset(obj.Core, 1), rest.Translation);
        var along = reach >= height ? MathF.Sqrt((reach * reach) - (height * height)) : 0.0001f;
        var minus = foot - (direction * along);
        var plus = foot + (direction * along);
        var chosen = Vector3.DistanceSquared(minus, l2) <= Vector3.DistanceSquared(plus, l2) ? minus : plus;
        var near = Vector3.DistanceSquared(plus, minus) > 0.01f ? plus : rest.Translation;
        var up = (obj.Core.Flags & AttachFlags.HelpAxis) != 0 ? UpAxis(obj) : Normalize(Vector3.Cross(near - a, minus - a));
        var turn = Matrix4x4.Transpose(Frame(AttachPoints.Offset(obj.Core, 1), up)) * Frame(chosen - a, up);
        var matrix = turn * rest;
        matrix.Translation = a;
        return matrix;
    }

    // Engine_Rotate (1001A610): turns SPEED + ACCELERATION·τ per second for the turn part of every
    // period, holding still for the pause.
    private static Matrix4x4 EngineRotate(IAttachWorld world, in AttachView obj, float time, float now, int depth)
    {
        var (acceleration, pause, turn, speed) = AttachPoints.Rotation(obj.Core);
        var period = turn + pause;
        var tau = time;
        if (period > 0)
        {
            var n = MathF.Floor(time / period);
            var rest = time - (n * period);
            tau = rest > turn ? (n + 1) * turn : (n * turn) + rest;
        }

        var turns = (speed * tau) + (acceleration * tau * tau);
        return Turned(world, obj, PhysicsWorld.AxisTurns(UpAxis(obj), turns), now, depth);
    }

    // Engine_Wheel (1001CED0): turned by how far point 0's target carried it from its rest, over the
    // circumference of point 1's radius (64 without one).
    private static Matrix4x4 EngineWheel(IAttachWorld world, in AttachView obj, float now, int depth)
    {
        var rest = obj.State.Rest;
        var p0 = rest.Translation + AttachPoints.Offset(obj.Core, 0);
        var radius = Vector3.Distance(rest.Translation + AttachPoints.Offset(obj.Core, 1), p0);
        radius = radius == 0 ? 64 : radius;
        var way = p0 - PointMatrix(world, obj, 0, now, depth).Translation;
        var turns = way.Length() / (2 * MathF.PI * radius);
        var axis = UpAxis(obj);
        if (Vector3.Dot(way, axis) < 0)
        {
            turns = -turns;
        }

        return Turned(world, obj, PhysicsWorld.AxisTurns(axis, turns), now, depth);
    }

    // A turn in the object's own axes: at rest without point 0; with it, carried by point 0's target.
    private static Matrix4x4 Turned(IAttachWorld world, in AttachView obj, in Matrix4x4 turn, float now, int depth)
    {
        var rest = obj.State.Rest;
        if (AttachPoints.Target(obj.Core, 0) == 0)
        {
            return turn * rest;
        }

        var turned = rest * turn;
        turned.Translation = rest.Translation;
        return turned * PhysicsWorld.RigidInverse(rest) * PointMatrix(world, obj, 0, now, depth);
    }

    // Engine_Path (1001C490): the key matrix of the sequence at the time, by the outer matrix, carried
    // by point 0's target when it has one; where it stands without a path.
    private static Matrix4x4 Path(IAttachWorld world, in AttachView obj, float time, float now, int depth)
    {
        var element = obj.Core.Anim0 != -1 ? world.Path(obj.State.PathResource, obj.Core.Anim0) : null;
        var loop = (obj.Core.Flags & AttachFlags.Loop) != 0;
        if (element is null || !element.Evaluate(obj.Core.Anim2, time, loop, obj.Core.Anim1, out var key))
        {
            return obj.World;
        }

        return key * PathTransform(world, obj, now, depth);
    }

    private static Matrix4x4 PathTransform(IAttachWorld world, in AttachView obj, float now, int depth)
    {
        var outer = obj.State.Outer;
        if (Equal(outer, Matrix4x4.Identity, 0.001f)) outer = Matrix4x4.Identity;

        if (AttachPoints.Target(obj.Core, 0) == 0)
        {
            return outer;
        }

        var point = obj.State.Rest;
        point.Translation += AttachPoints.Offset(obj.Core, 0);
        return outer * PhysicsWorld.RigidInverse(point) * PointMatrix(world, obj, 0, now, depth);
    }

    /// <summary>Бокс всего пути с полями для провода и искр; общий расчёт для рендера и серверного PVS.</summary>
    public static Box3? PathBox(IAttachWorld world, in AttachView obj, float now, float padding)
    {
        var path = obj.Core.Anim0 != -1 ? world.Path(obj.State.PathResource, obj.Core.Anim0) : null;
        if (path?.PositionBounds(obj.Core.Anim2, (obj.Core.Flags & AttachFlags.Loop) != 0, obj.Core.Anim1) is not { } bounds) return null;
        var transform = PathTransform(world, obj, now, 0);
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var i = 0; i < 8; i++)
        {
            var p = Vector3.Transform(new Vector3((i & 1) == 0 ? bounds.Min.X : bounds.Max.X,
                (i & 2) == 0 ? bounds.Min.Y : bounds.Max.Y, (i & 4) == 0 ? bounds.Min.Z : bounds.Max.Z), transform);
            min = Vector3.Min(min, p); max = Vector3.Max(max, p);
        }
        return new Box3(min - new Vector3(padding), max + new Vector3(padding));
    }

    private sealed class Uncached(IAttachWorld world) : IAttachWorld
    {
        public bool TryGetObject(int index, out AttachView view) => world.TryGetObject(index, out view);

        public AttachCache? Cache(int index) => null;

        public PathElement? Path(int resource, int element) => world.Path(resource, element);

        public float OwnerTime(int owner, int index, float now) => world.OwnerTime(owner, index, now);
    }
}
