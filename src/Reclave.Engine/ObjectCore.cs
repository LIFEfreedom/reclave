using System.Collections.Immutable;
using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;

namespace Reclave.Engine;

/// <summary>
/// Client flags of an object (+308, key CLIENTFLAGS). What each bit does in the engine:
/// analysis/engine/server.md §Флаги +308 у движка. Bits from 0x10000 up belong to classes.
/// </summary>
[Flags]
public enum ObjectFlags : uint
{
    None = 0,

    /// <summary>Not drawn.</summary>
    Invisible = 0x1,

    /// <summary>Seen from everywhere: always in a view, whatever the visibility says.</summary>
    LinkInfinite = 0x2,

    /// <summary>Never sent to clients.</summary>
    NoUpdate = 0x4,

    /// <summary>No OnRefresh on the server; the client draws it without interpolation.</summary>
    NoRefresh = 0x8,

    Predict = 0x10,

    HighPrecision = 0x20,

    HashDirty = 0x40,

    Velocity = 0x80,

    /// <summary>Send the velocity (+84): the object's own for all clients, or one client's (prediction).</summary>
    SendVelocity = 0x100,

    /// <summary>Send the angular velocity (+68): the object's own or one client's.</summary>
    SendRotation = 0x200,

    /// <summary>Destroyed during the tick; the slot is freed at the tick's end.</summary>
    Destroyed = 0x800,

    /// <summary>Drawn in pass 1, before visibility: the world, the sky, user portals.</summary>
    FirstPass = 0x1000,

    /// <summary>Follows only the parent's translation, not its rotation.</summary>
    ParentTranslationOnly = 0x2000,

    /// <summary>The visibility box turns with the object (GW:100DC8D0); without it the box only moves with it.</summary>
    BoundsByMatrix = 0x4000,
}

/// <summary>Sizes both sides share.</summary>
public static class WorldLimits
{
    /// <summary>Places in the object table; index 0 is never an object, the game object is 1.</summary>
    public const int Objects = 2048;
}

/// <summary>Game time: the server ticks 20 times a second, objects count time in ticks.</summary>
public static class TickTime
{
    public const int PerSecond = 20;

    public const float Seconds = 1f / PerSecond;
}

/// <summary>
/// The part of every object that goes to clients (docs/architecture.md, Р8): the fields of the
/// original's CWObject_CoreData that it sent (analysis/engine/server.md §Что уходит клиентам),
/// the physics state among them; velocities travel only to clients told to predict
/// (<see cref="ForClients"/>). The server writes it, the replicator sends its difference with each
/// client's mirror, the client copy holds the same struct. The local matrix, the parent and the
/// physics state change only inside the engine — in <see cref="PhysicsWorld"/> and the server's
/// world — so the physics' world matrices, boxes and space hash always agree with the core: classes
/// move objects and change their primitives through the world's physics (docs/architecture.md
/// §Физика).
/// </summary>
[Replicated]
public partial record struct ObjectCore
{
    /// <summary>Translation of the local matrix (+104), relative to the parent if there is one.</summary>
    public Vector3 Position { get; internal set; }

    /// <summary>Rotation of the local matrix. The zero quaternion reads as no rotation.</summary>
    public Quaternion Rotation { get; internal set; }

    /// <summary>Index of the parent (+296), 0 for none.</summary>
    public ushort Parent { get; internal set; }

    public ObjectFlags Flags;

    /// <summary>The tick animations count from (+328): the creation tick, moved by ANIMTIME.</summary>
    public float AnimationTick;

    /// <summary>Three animation words (+332…+336, ANIM0…2); classes put their own data there.</summary>
    public short Anim0;

    public short Anim1;

    public short Anim2;

    /// <summary>Three model slots (+322): numbers of world resources, 0 for empty.</summary>
    public ushort Model0;

    public ushort Model1;

    public ushort Model2;

    /// <summary>Two looping sounds (+338).</summary>
    public ushort Sound0;

    public ushort Sound1;

    /// <summary>Eight words of class data for the client (m_Data, +344…+375).</summary>
    public int Data0;

    public int Data1;

    public int Data2;

    public int Data3;

    public int Data4;

    public int Data5;

    public int Data6;

    public int Data7;

    /// <summary>
    /// The one physics primitive (CWO_PhysicsState +8…+10): its type, None when the object has
    /// none. The fields below describe it; analysis/engine/physics.md §Физическое состояние.
    /// </summary>
    public PrimitiveType Primitive { get; internal set; }

    /// <summary>The world resource number of a MODEL primitive.</summary>
    public ushort PrimitiveModel { get; internal set; }

    /// <summary>Sizes as bytes: a sphere's radius, a box's half extents.</summary>
    public byte PrimitiveSizeX { get; internal set; }

    public byte PrimitiveSizeY { get; internal set; }

    public byte PrimitiveSizeZ { get; internal set; }

    /// <summary>The primitive's offset from the origin; counts only with <see cref="PhysicsFlags.Offset"/>.</summary>
    public short PrimitiveOffsetX { get; internal set; }

    public short PrimitiveOffsetY { get; internal set; }

    public short PrimitiveOffsetZ { get; internal set; }

    public PhysicsFlags PhysicsFlags { get; internal set; }

    /// <summary>OBJECT_FLAGS: what the object is.</summary>
    public CollisionFlags Collision { get; internal set; }

    /// <summary>INTERSECTIONFLAGS: what the object bumps into.</summary>
    public CollisionFlags Intersection { get; internal set; }

    /// <summary>Media solid for this object (default solid, physsolid and glass).</summary>
    public MediumFlags MediumMask { get; internal set; }

    /// <summary>The object this one never collides with, −1 for none (EXCLUDEOWNER takes the owner).</summary>
    public short ExcludeObject { get; internal set; }

    /// <summary>Units per tick (+84); goes to clients only with the flag for that client (stage 3).</summary>
    public Vector3 Velocity;

    /// <summary>The axis of the angular velocity (+68).</summary>
    public Vector3 RotationAxis;

    /// <summary>Turns per tick about <see cref="RotationAxis"/> (+80).</summary>
    public float RotationSpeed;

    /// <summary>PHYS_FRICTION (+376), 0.4 by default; the engine never reads it.</summary>
    public float Friction;

    /// <summary>Bounce elasticity (+380), 0 — no bounce.</summary>
    public float Elasticity;

    /// <summary>PHYS_STEPSIZE (+384): how high the object steps up.</summary>
    public float StepSize;

    /// <summary>The primitive's sizes as a vector.</summary>
    public readonly Vector3 PrimitiveSize => new(PrimitiveSizeX, PrimitiveSizeY, PrimitiveSizeZ);

    /// <summary>The primitive's offset as a vector.</summary>
    public readonly Vector3 PrimitiveOffset => new(PrimitiveOffsetX, PrimitiveOffsetY, PrimitiveOffsetZ);

    /// <summary>The physics state these fields describe (CWO_PhysicsState); set through <see cref="PhysicsWorld.SetPhysics"/>.</summary>
    public PhysicsState Physics
    {
        readonly get => new()
        {
            Primitive = Primitive,
            Model = PrimitiveModel,
            SizeX = PrimitiveSizeX,
            SizeY = PrimitiveSizeY,
            SizeZ = PrimitiveSizeZ,
            OffsetX = PrimitiveOffsetX,
            OffsetY = PrimitiveOffsetY,
            OffsetZ = PrimitiveOffsetZ,
            Flags = PhysicsFlags,
            MediumMask = MediumMask,
            ExcludeObject = ExcludeObject,
            Collision = Collision,
            Intersection = Intersection,
        };
        internal set
        {
            Primitive = value.Primitive;
            PrimitiveModel = value.Model;
            PrimitiveSizeX = value.SizeX;
            PrimitiveSizeY = value.SizeY;
            PrimitiveSizeZ = value.SizeZ;
            PrimitiveOffsetX = value.OffsetX;
            PrimitiveOffsetY = value.OffsetY;
            PrimitiveOffsetZ = value.OffsetZ;
            PhysicsFlags = value.Flags;
            MediumMask = value.MediumMask;
            ExcludeObject = value.ExcludeObject;
            Collision = value.Collision;
            Intersection = value.Intersection;
        }
    }

    /// <summary>
    /// The physics of a new object (CWO_PhysicsState's constructor, GameClasses.dll 10036270, and
    /// CWObject_CoreData's, 100350C0): <see cref="PhysicsState.Default"/>, friction 0.4.
    /// </summary>
    internal void ResetPhysics()
    {
        Physics = PhysicsState.Default;
        Friction = 0.4f;
    }

    /// <summary>The core as clients get it without flags of their own: no velocities.</summary>
    public readonly ObjectCore ForClients() => ForClient(ObjectFlags.None);

    /// <summary>
    /// The core as one client gets it (GameWorld.dll 100DC960): the flags with that client's own
    /// (the record «object × client» — 0x20, 0x100, 0x200), the velocity only with
    /// <see cref="ObjectFlags.SendVelocity"/> and the angular velocity only with
    /// <see cref="ObjectFlags.SendRotation"/> among them — the object's own or the client's. The game
    /// object gives a player's character 0x120 for its client (GameClasses.dll 10050830); every
    /// character sends its velocity to all (0x100 of its own, 101462A0).
    /// </summary>
    public readonly ObjectCore ForClient(ObjectFlags clientFlags)
    {
        var copy = this;
        copy.Flags |= clientFlags;
        if ((copy.Flags & ObjectFlags.SendVelocity) == 0)
        {
            copy.Velocity = default;
        }

        if ((copy.Flags & ObjectFlags.SendRotation) == 0)
        {
            copy.RotationAxis = default;
            copy.RotationSpeed = 0;
        }

        return copy;
    }

    /// <summary>The local matrix, rows as vectors (p · M).</summary>
    public readonly Matrix4x4 LocalMatrix
    {
        get
        {
            var matrix = Matrix4x4.CreateFromQuaternion(Rotation);
            matrix.Translation = Position;
            return matrix;
        }
    }

    /// <summary>Sets translation and rotation from a rigid matrix; outside the engine objects move through the physics.</summary>
    internal void SetLocalMatrix(in Matrix4x4 matrix)
    {
        Position = matrix.Translation;
        Rotation = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(matrix));
    }

    public readonly int Model(int slot) => slot switch
    {
        0 => Model0,
        1 => Model1,
        2 => Model2,
        _ => throw new ArgumentOutOfRangeException(nameof(slot)),
    };

    public void SetModel(int slot, int resource)
    {
        var value = checked((ushort)resource);
        switch (slot)
        {
            case 0:
                Model0 = value;
                break;
            case 1:
                Model1 = value;
                break;
            case 2:
                Model2 = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(slot));
        }
    }

    public readonly int Sound(int slot) => slot switch
    {
        0 => Sound0,
        1 => Sound1,
        _ => throw new ArgumentOutOfRangeException(nameof(slot)),
    };

    public void SetSound(int slot, int resource)
    {
        var value = checked((ushort)resource);
        switch (slot)
        {
            case 0:
                Sound0 = value;
                break;
            case 1:
                Sound1 = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(slot));
        }
    }

    public readonly int Data(int word) => word switch
    {
        0 => Data0,
        1 => Data1,
        2 => Data2,
        3 => Data3,
        4 => Data4,
        5 => Data5,
        6 => Data6,
        7 => Data7,
        _ => throw new ArgumentOutOfRangeException(nameof(word)),
    };

    public void SetData(int word, int value)
    {
        switch (word)
        {
            case 0:
                Data0 = value;
                break;
            case 1:
                Data1 = value;
                break;
            case 2:
                Data2 = value;
                break;
            case 3:
                Data3 = value;
                break;
            case 4:
                Data4 = value;
                break;
            case 5:
                Data5 = value;
                break;
            case 6:
                Data6 = value;
                break;
            case 7:
                Data7 = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(word));
        }
    }
}

/// <summary>
/// A message to an object (CWObject_Message, analysis/gameplay/objects.md §Структура): a code, two
/// numbers, the sender's index (−1 — none), two vectors and data of the code's own type.
/// </summary>
public readonly record struct ObjectMessage(int Code, int Param0 = 0, int Param1 = 0, int Sender = -1, Vector3 Vector0 = default, Vector3 Vector1 = default, object? Data = null);

/// <summary>Flag lists of level keys (GameClasses.dll 1000936A).</summary>
public static class KeyFlags
{
    /// <summary>CLIENTFLAGS names; a name's position is its bit.</summary>
    public static readonly ImmutableArray<string> ClientFlags = ["INVISIBLE", "LINKINFINITE", "NOUPDATE", "NOREFRESH", "PREDICT", "HIGHPRECISION", "HASHDIRTY", "VELOCITY"];

    /// <summary>SERVERFLAGS names: which modes create the object at load.</summary>
    public static readonly ImmutableArray<string> ServerFlags = ["S0", "S1", "S2", "S3", "S4", "S5", "S6", "S7"];

    /// <summary>
    /// A flag list: names ignoring case, a name's position in <paramref name="names"/> is its bit,
    /// or numbers (<c>0x…</c>, digits, a leading '-'), OR-ed together; separators are space, ',' and
    /// '+'. Unknown names count for nothing.
    /// </summary>
    public static int Parse(string? value, ImmutableArray<string> names)
    {
        var result = 0;
        var text = (value ?? "").AsSpan();
        foreach (var range in text.SplitAny(" ,+"))
        {
            var token = text[range].Trim();
            if (token.IsEmpty)
            {
                continue;
            }

            if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase) || char.IsAsciiDigit(token[0]) || token[0] == '-')
            {
                result |= Number(token.ToString());
                continue;
            }

            for (var bit = 0; bit < names.Length; bit++)
            {
                if (token.Equals(names[bit], StringComparison.OrdinalIgnoreCase))
                {
                    result |= 1 << bit;
                }
            }
        }

        return result;
    }

    /// <summary>
    /// An integer key as the engine reads it (CStr::Val_int, GameClasses.dll 1000310A): C strtoul with
    /// base 0 over the leading number — hex after 0x, octal after a leading 0, decimal otherwise; a
    /// minus wraps (−1 stays −1); past 32 bits (ERANGE) and without digits it is 0.
    /// </summary>
    public static int Number(string text)
    {
        var span = text.AsSpan().TrimStart();
        var negative = span.StartsWith("-");
        span = negative || span.StartsWith("+") ? span[1..] : span;
        var radix = 10;
        if (span.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && span.Length > 2 && char.IsAsciiHexDigit(span[2]))
        {
            radix = 16;
            span = span[2..];
        }
        else if (span.StartsWith("0"))
        {
            radix = 8;
        }

        ulong value = 0;
        foreach (var c in span)
        {
            var digit = char.IsAsciiDigit(c) ? c - '0' : char.IsAsciiLetter(c) ? char.ToUpperInvariant(c) - 'A' + 10 : 99;
            if (digit >= radix)
            {
                break;
            }

            value = (value * (ulong)radix) + (ulong)digit;
            if (value > uint.MaxValue)
            {
                return 0;
            }
        }

        return unchecked((int)(uint)(negative ? 0 - value : value));
    }

    /// <summary>
    /// A key in seconds as ticks (every class's reading, e.g. GameClasses.dll 1006D2F0): the float
    /// times 20, truncated — 7.2 s is 143 ticks, 0.35 s is 6.
    /// </summary>
    public static int Ticks(string text) => (int)(ObjectPlacement.ParseFloat(text) * (double)TickTime.PerSecond);
}
