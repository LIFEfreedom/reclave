using System.Numerics;
using Reclave.Engine;
using Reclave.Game.Characters;

namespace Reclave.Game;

/// <summary>
/// Class-owned core flags of <c>Ext_Model</c> and its subclasses (+308, GC:100DD0B0, 100DCA70): the
/// client reads them to build the animation state and the matrix (100DC580, 100DDD40).
/// </summary>
public static class ExtModelObjectFlags
{
    /// <summary>Stuck in something: a projectile that hit, an attach model on its carrier (the bit of <see cref="ProjectileObjectFlags.Attached"/>).</summary>
    public const ObjectFlags Attached = (ObjectFlags)0x20000;

    /// <summary>RANDPERMODEL: the client adds a random number of its own to anim0 of every slot.</summary>
    public const ObjectFlags RandomPerModel = (ObjectFlags)0x100000;

    /// <summary>RENDERFLAGS NoRot: the axes of the drawing matrix are the identity's.</summary>
    public const ObjectFlags NoRotation = (ObjectFlags)0x200000;

    /// <summary>RENDERFLAGS ZRot: the drawing matrix keeps only its heading.</summary>
    public const ObjectFlags ZRotation = (ObjectFlags)0x400000;

    /// <summary>
    /// The remake's own (decisions.md 58): a staff's shield that is up, which the client lights in the
    /// colour of its models; cleared when the shield is let go and fades. The original has no such bit.
    /// </summary>
    public const ObjectFlags StaffShieldGlow = (ObjectFlags)0x40000;
}

/// <summary>
/// The data words of an <c>Ext_Model</c> as the original lays them out (100DD0B0, 100DC580): COLORS0…3
/// in m_Data[0…3] (+344…+356), stored as their complement so that a key never set reads 0xFFFFFFFF;
/// ANIMATTR0/1 in m_Data[4…5] (+360/+364), the bits of a float. 0x1012 writes COLORS3. m_Data[6]
/// (+368) is a projectile's muzzle offset, m_Data[7] (+372) the skeleton node a stuck one hangs on
/// (<see cref="NodeAttachment"/>).
/// </summary>
public static class ExtModelWords
{
    /// <summary>The first of the four COLORS words.</summary>
    public const int Colors = 0;

    /// <summary>The first of the two ANIMATTR words.</summary>
    public const int AnimationAttributes = 4;

    /// <summary>COLORS<paramref name="index"/> as the animation state gets it.</summary>
    public static uint Color(in ObjectCore core, int index) => ~(uint)core.Data(Colors + index);

    /// <summary>The word that stores a COLORS key of <paramref name="color"/>.</summary>
    public static int StoredColor(uint color) => (int)~color;

    /// <summary>ANIMATTR<paramref name="index"/>.</summary>
    public static float AnimationAttribute(in ObjectCore core, int index) => BitConverter.Int32BitsToSingle(core.Data(AnimationAttributes + index));
}

/// <summary>
/// An object hung on a skeleton node of its parent (AttachModel GC:100DCA70 → 100E20A0, a stuck
/// arrow 100E36C0 → 100D8850): the parent is the core's, the node is m_Data[7] (+372) and the local
/// matrix is relative to that node's matrix, so the world matrix is local · node of the parent's
/// pose at the frame. Node 0 is no node: such a child hangs on its parent as any other.
/// </summary>
public static class NodeAttachment
{
    /// <summary>
    /// To a character's copy on the client: data — a StrongBox for the matrix of node P0 in its pose
    /// at the frame; 1 when it gave one (the original's client message 33, the animation state with
    /// the skeleton the parent answers, 100D8850).
    /// </summary>
    public const int NodeMatrixMessage = 0x21;

    /// <summary>The node the object hangs on, or 0.</summary>
    public static int Node(in ObjectCore core) => core.Parent != 0 && core.Data7 > 0 ? core.Data7 : 0;

    /// <summary>The world matrix by the node's matrix in the parent's pose.</summary>
    public static Matrix4x4 WorldMatrix(in ObjectCore core, in Matrix4x4 node) => core.LocalMatrix * node;

    /// <summary>The world matrix by the parent's pose; null without the node in it.</summary>
    public static Matrix4x4? WorldMatrix(in ObjectCore core, CharacterPose pose)
    {
        var node = Node(core);
        return node > 0 && node < pose.Pose.Matrices.Length ? WorldMatrix(core, pose.Pose.Matrices[node]) : null;
    }
}
