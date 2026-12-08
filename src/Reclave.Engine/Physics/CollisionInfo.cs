using System.Numerics;
using Reclave.Formats.Surfaces;

namespace Reclave.Engine.Physics;

/// <summary>
/// What a query found (CCollisionInfo, 0x90 bytes; analysis/engine/collision.md §CCollisionInfo):
/// the earliest or deepest contact, in world space once the query returns. Created empty with
/// <see cref="Create"/>; a query that finds nothing leaves it as it was.
/// </summary>
public record struct CollisionInfo
{
    /// <summary>A contact was found (bit 0 of +0).</summary>
    public bool IsHit;

    /// <summary>
    /// How a trace looks at models (bits 2–7 of +0), set by the caller: 0 — boxes, 1 — a box (the AI),
    /// 2 — skeleton bodies and mesh (weapons, projectiles, aim). The world hands it to the class of
    /// each object it traces (slot 58, 100A9860), and a contact it takes over keeps the caller's
    /// (10100B40).
    /// </summary>
    public byte TraceMode;

    /// <summary>The index of the object hit (bits 8–31 of +0), −1 for none; the world writes it.</summary>
    public int Object;

    /// <summary>The fraction of the way to the contact, 0…1 (+4).</summary>
    public float Time;

    /// <summary>How far the end is from the contact plane; below 0 — how deep it went in (+8).</summary>
    public float Distance;

    /// <summary>The contact point in the world (+12).</summary>
    public Vector3 Point;

    /// <summary>The contact point in the model's space while the query runs (+24).</summary>
    public Vector3 LocalPoint;

    /// <summary>How far the contact point on the object hit moves in a tick (+104); models leave 0.</summary>
    public Vector3 Velocity;

    /// <summary>The contact plane, its normal pointing from the obstacle to the mover (+120).</summary>
    public Plane Plane;

    /// <summary>The surface of the face hit (+136), or null.</summary>
    public Surface? Surface;

    /// <summary>The skeleton node that placed an XMD hit body (+36), or −1.</summary>
    public int Node;

    /// <summary>The hit-location code of an XMD body (+140), or 0.</summary>
    public int HitCode;

    /// <summary>The inverse world matrix of <see cref="Node"/> (+40).</summary>
    public Matrix4x4 NodeInverse;

    public static CollisionInfo Create() => new() { Object = -1, Node = -1 };
}
