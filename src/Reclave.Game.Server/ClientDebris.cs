using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Engine.Server;
using Reclave.Formats.Surfaces;

namespace Reclave.Game.Server;

/// <summary>
/// What the server's objects tell the client class ClientDebris through the world
/// (<see cref="ServerWorld.SendClassMessage"/>; analysis/work/stage57/research-trails-hits.md):
/// debris off a surface a blow or a burst arrow hit, sparks of a shield's block.
/// </summary>
internal static class ClientDebrisEvents
{
    /// <summary>
    /// '@' for a contact (GameClasses.dll 100D8E40): none without a contact, without a surface or
    /// with a sky surface (MEDIUM_FLAGS 0x40000 of its base keyframe). <paramref name="direction"/>
    /// is the blow's, normalised by the caller as the original did.
    /// </summary>
    public static void Hit(ServerWorld world, in CollisionInfo hit, Vector3 direction)
    {
        if (!hit.IsHit || hit.Surface is not { } surface
            || ((surface.BaseFrame?.Medium.MediumFlags ?? MediumFlags.None) & MediumFlags.Sky) != 0)
        {
            return;
        }

        world.SendClassMessage(ClientDebris.ClassName, hit.Point, ClientDebris.DebrisMessage(hit.Point, hit.Plane.Normal, direction));
    }

    /// <summary>'A' at the point of a shield's block (100D8DD0).</summary>
    public static void Block(ServerWorld world, Vector3 point) =>
        world.SendClassMessage(ClientDebris.ClassName, point, ClientDebris.SparksMessage(point));
}
