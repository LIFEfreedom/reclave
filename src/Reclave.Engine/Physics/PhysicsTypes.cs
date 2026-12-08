using System.Collections.Immutable;
using System.Numerics;

namespace Reclave.Engine.Physics;

/// <summary>
/// OBJECT_FLAGS (GameWorld.dll 10193AE8; analysis/engine/physics.md §Маски объекта): what an object
/// is (<see cref="ObjectCore.Collision"/>), what it bumps into (<see cref="ObjectCore.Intersection"/>)
/// and whom it wants to hear about (INTERSECTNOTIFY). A and B collide when A.Collision &amp;
/// B.Intersection or B.Collision &amp; A.Intersection.
/// </summary>
[Flags]
public enum CollisionFlags : ushort
{
    None = 0,
    World = 0x1,
    PhysModel = 0x2,
    PhysObject = 0x4,
    Pickup = 0x8,
    Player = 0x10,
    Character = 0x20,
    Projectile = 0x40,
    Static = 0x80,
    Light = 0x100,
    Sound = 0x200,
    Trigger = 0x400,
    Debris = 0x800,
    Navigation = 0x1000,
    WorldTeleport = 0x2000,
    Use = 0x4000,
}

/// <summary>PHYSFLAGS (GameWorld.dll 10193C40); the engine reads only rotation, pusher, pushable, slideable and offset.</summary>
[Flags]
public enum PhysicsFlags : ushort
{
    None = 0,

    /// <summary>The primitive turns with the object and angular velocity integrates with collision checks.</summary>
    Rotation = 0x1,

    /// <summary>Pushes <see cref="Pushable"/> objects.</summary>
    Pusher = 0x2,

    Pushable = 0x4,

    /// <summary>Slides along up to three contact planes instead of stopping.</summary>
    Slideable = 0x8,

    Friction = 0x10,
    PhysMovement = 0x20,
    RotationFrictionSlide = 0x40,
    RotationFrictionRotate = 0x80,

    /// <summary>The primitive's offset counts.</summary>
    Offset = 0x100,

    RotationReflect = 0x200,
    RotationVelocityReflect = 0x400,
}

/// <summary>The type of an object's one physics primitive (GameWorld.dll 10193A30); None — no primitive.</summary>
public enum PrimitiveType : byte
{
    None = 0,

    /// <summary>A model of the world's resources, by number; only BSP models are physical.</summary>
    Model = 1,

    /// <summary>Size X is the radius.</summary>
    Sphere = 2,

    /// <summary>Sizes are half extents.</summary>
    Box = 6,

    Point = 7,
}

/// <summary>What the physics step tells a class (static 15, OnPhysicsEvent; analysis/engine/physics.md §OnPhysicsEvent).</summary>
public enum PhysicsEvent
{
    /// <summary>To the mover once a step: the class gives the acceleration.</summary>
    Acceleration = 0,

    /// <summary>To the mover after a contact; answer 1 — no reaction, 2 — stop the step.</summary>
    Collided = 2,

    /// <summary>To the object hit; the other is the mover; answer 2 stops the mover's step.</summary>
    Hit = 3,

    /// <summary>To the mover after a bounce; the value's X is the approach speed.</summary>
    Bounced = 4,

    /// <summary>To a pusher whose pushed object did not move.</summary>
    PushBlocked = 5,

    /// <summary>To a pusher before it pushes; the other is the pushed object, the value its push velocity.</summary>
    Pushing = 6,
}

/// <summary>What the physics step is asked for and answers (params of Phys_Move, GameWorld.dll 100A7150).</summary>
public record struct MoveParameters
{
    /// <summary>No side effects: no event 3 to the object hit and no pushing (the client's prediction).</summary>
    public bool NoSideEffects;

    /// <summary>The acceleration is <see cref="Acceleration"/>, not asked from the class.</summary>
    public bool HasAcceleration;

    public Vector3 Acceleration;

    /// <summary>Out: how high the mover climbed by stepping up.</summary>
    public float StepUp;
}

/// <summary>Messages the physics sends (analysis/gameplay/objects.md §Каталог кодов).</summary>
public static class PhysicsMessages
{
    /// <summary>To the mover right after a contact: P0 — the object hit, data — the contact.</summary>
    public const int Impact = 0x02;

    /// <summary>Deferred to the end of the physics step: P0 — the object intersecting.</summary>
    public const int Intersection = 0x03;
}

/// <summary>Flag names of level keys that describe physics (GameWorld.dll 10193AE8, 10193C40, 10193A30).</summary>
public static class PhysicsKeyFlags
{
    /// <summary>OBJECT_FLAGS names; a name's position is its bit.</summary>
    public static readonly ImmutableArray<string> Collision =
        ["WORLD", "PHYSMODEL", "PHYSOBJECT", "PICKUP", "PLAYER", "CHARACTER", "PROJECTILE", "STATIC", "LIGHT", "SOUND", "TRIGGER", "DEBRIS", "NAVIGATION", "WORLDTELEPORT", "USE"];

    /// <summary>PHYSFLAGS names.</summary>
    public static readonly ImmutableArray<string> Physics =
        ["ROTATION", "PUSHER", "PUSHABLE", "SLIDEABLE", "FRICTION", "PHYSMOVEMENT", "ROTFRICTION_SLIDE", "ROTFRICTION_ROT", "OFFSET", "ROTREFLECT", "ROTVELREFLECT"];

    /// <summary>Primitive type names; codes 3–5 are the unused "$$$".</summary>
    public static readonly ImmutableArray<string> Primitives = ["", "MODEL", "SPHERE", "$$$", "$$$", "$$$", "BOX", "POINT"];

    /// <summary>What may follow a PHYSPRIM's flags.</summary>
    public static readonly ImmutableArray<string> ExcludeOwner = ["EXCLUDEOWNER"];
}
