using Reclave.Engine;

namespace Reclave.Game;

/// <summary>Class-owned core flags shared by projectile servers and clients.</summary>
public static class ProjectileObjectFlags
{
    public const ObjectFlags Stopped = (ObjectFlags)0x10000;
    public const ObjectFlags Attached = (ObjectFlags)0x20000;
    public const ObjectFlags InSky = (ObjectFlags)0x80000;

    /// <summary>
    /// The remake's own (decisions.md 58): a staff's shot, which the client lights in the colour of its
    /// particles, brighter the larger they are. The original has neither the bit nor the light.
    /// </summary>
    public const ObjectFlags StaffGlow = (ObjectFlags)0x40000;
}
