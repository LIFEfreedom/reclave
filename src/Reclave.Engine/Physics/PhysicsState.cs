using System.Numerics;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;

namespace Reclave.Engine.Physics;

/// <summary>
/// An object's physics state (CWO_PhysicsState, GameWorld.dll 100DC260; analysis/engine/physics.md
/// §Физическое состояние): at most one primitive, what the object is and what it bumps into, the
/// media solid for it and the one object it ignores. <see cref="ObjectCore"/> keeps it field by
/// field (<see cref="ObjectCore.Physics"/>).
/// </summary>
public record struct PhysicsState
{
    /// <summary>The primitive's type; None — the object has no primitive and collides with nothing.</summary>
    public PrimitiveType Primitive;

    /// <summary>The world resource number of a MODEL primitive.</summary>
    public ushort Model;

    /// <summary>A sphere's radius or a box's half extents, whole units as the engine keeps them.</summary>
    public byte SizeX;

    public byte SizeY;

    public byte SizeZ;

    /// <summary>The primitive's offset from the origin; counts only with <see cref="PhysicsFlags.Offset"/>.</summary>
    public short OffsetX;

    public short OffsetY;

    public short OffsetZ;

    public PhysicsFlags Flags;

    /// <summary>Media solid for this object; the BSP queries take it, built-in shapes ignore it.</summary>
    public MediumFlags MediumMask;

    /// <summary>The object never collided with, −1 for none; it does not collide with those that exclude it either.</summary>
    public short ExcludeObject;

    /// <summary>OBJECT_FLAGS: what the object is.</summary>
    public CollisionFlags Collision;

    /// <summary>INTERSECTIONFLAGS: what the object bumps into.</summary>
    public CollisionFlags Intersection;

    /// <summary>A new object's state (100DC260): no primitive, STATIC, solid + physsolid + glass, nothing excluded.</summary>
    public static PhysicsState Default => new()
    {
        Collision = CollisionFlags.Static,
        MediumMask = MediumFlags.Solid | MediumFlags.PhysSolid | MediumFlags.Glass,
        ExcludeObject = -1,
    };

    public readonly Vector3 Size => new(SizeX, SizeY, SizeZ);

    public readonly Vector3 Offset => new(OffsetX, OffsetY, OffsetZ);

    /// <summary>The primitive turns with the object; without it the physics sees only the object's translation.</summary>
    public readonly bool Rotates => (Flags & PhysicsFlags.Rotation) != 0;

    /// <summary>
    /// The longest step that cannot pass through an obstacle, MSD (100DA630): 32, at most the
    /// sphere's radius or the box's smallest half extent but not below 1, 10 000 for a point, 8 for a
    /// model.
    /// </summary>
    public readonly float MaxSafeDistance => Primitive switch
    {
        PrimitiveType.None => 32,
        PrimitiveType.Sphere => Math.Min(32, Math.Max(1f, SizeX)),
        PrimitiveType.Box => Math.Min(32, Math.Max(1f, Math.Min(SizeX, Math.Min(SizeY, SizeZ)))),
        PrimitiveType.Point => 10000,
        _ => 8,
    };

    /// <summary>Sets the one primitive; sizes and offsets are cut to the engine's bytes and shorts.</summary>
    public void SetPrimitive(PrimitiveType type, Vector3 size, Vector3 offset = default, int model = 0)
    {
        Primitive = type;
        Model = (ushort)model;
        SizeX = unchecked((byte)(long)size.X);
        SizeY = unchecked((byte)(long)size.Y);
        SizeZ = unchecked((byte)(long)size.Z);
        OffsetX = unchecked((short)(long)offset.X);
        OffsetY = unchecked((short)(long)offset.Y);
        OffsetZ = unchecked((short)(long)offset.Z);
    }
}

/// <summary>
/// What the physics needs from the world that owns the objects, the server's or a client's
/// (CWorld_PhysState's slots 23–27 and the class statics 14 and 15). Indices are the object table's.
/// </summary>
public interface IPhysicsObjects
{
    /// <summary>An object lives in the slot and is not destroyed.</summary>
    bool Exists(int index);

    /// <summary>The object's core: local matrix, hierarchy, physics state, velocities.</summary>
    ref ObjectCore Core(int index);

    /// <summary>The first child (+298), 0 for none.</summary>
    int FirstChild(int index);

    /// <summary>Whether the object reads its IMPACT contact: the physics attaches the CollisionInfo only then. Always false on a client.</summary>
    bool WantsImpactData(int index);

    /// <summary>The next child of the same parent (+302), 0 for none.</summary>
    int NextSibling(int index);

    /// <summary>INTERSECTNOTIFY (+452): whom the object wants to hear about; always none on a client.</summary>
    CollisionFlags IntersectNotify(int index);

    /// <summary>The BSP model a world resource number names, or null (models of other kinds are not physical).</summary>
    BspModel? GetBspModel(int resource);

    /// <summary>Event 0: the object's acceleration for a step, units per tick².</summary>
    Vector3 OnPhysicsAcceleration(int index, float step);

    /// <summary>Events 2–6 (<see cref="PhysicsEvent"/>); answers 1 and 2 change the step.</summary>
    int OnPhysicsEvent(int index, PhysicsEvent code, int other, float time, float step, Vector3 value, in CollisionInfo info);

    /// <summary>
    /// Static 14, OnIntersectLine: a segment against the object. The base is
    /// <see cref="PhysicsWorld.IntersectPrimitiveLine"/>; <paramref name="info"/> comes fresh, with the
    /// trace's <see cref="CollisionInfo.TraceMode"/> when info is wanted.
    /// </summary>
    bool OnIntersectLine(int index, Vector3 from, Vector3 to, MediumFlags mask, bool wantInfo, ref CollisionInfo info);

    /// <summary>Delivers a message now (slot 23) and returns the answer.</summary>
    int Send(int target, in ObjectMessage message);

    /// <summary>Queues a message until <see cref="DeliverPosted"/> (slot 24); a client drops it.</summary>
    void Post(int target, in ObjectMessage message);

    /// <summary>Delivers the queue, messages sent meanwhile included (slot 25).</summary>
    void DeliverPosted();
}
