namespace Reclave.Formats.Animations;

/// <summary>
/// How a layer from a node other than 0 blends into the pose (CXR_Skeleton slot 10, MXR.dll
/// 1002E470). Without flags the layer's rotations of the subtree are blended in as they are. The
/// flags act on the layer's node; 0x2 and 0x8 hand 0x1 and 0x4 down to the nodes below it.
/// </summary>
[Flags]
public enum AnimationLayerFlags
{
    None = 0,

    /// <summary>
    /// The node takes the layer's orientation in model space (the product of the layer's rotations
    /// from the node up to the root), whatever the pose above it does.
    /// </summary>
    ModelSpace = 0x1,

    /// <summary>Hands <see cref="ModelSpace"/> down to the nodes below.</summary>
    ModelSpaceBelow = 0x2,

    /// <summary>
    /// The layer's rotation with the yaw between the layer's and the pose's parent taken out,
    /// smoothed (a sine ease of the yaw in turns). Kept literally, including the parent rotation
    /// the engine multiplies in twice; see analysis/formats/xsa.md (layers).
    /// </summary>
    YawCorrected = 0x4,

    /// <summary>Hands <see cref="YawCorrected"/> down to the nodes below.</summary>
    YawCorrectedBelow = 0x8,

    /// <summary>Blends the move tracks too (all of them, by the layer's weight).</summary>
    Moves = 0x10,
}

/// <summary>
/// One layer of CXR_Skeleton::EvalAnim (24 bytes in the engine, laid out by MXR.dll 1002E8D0): a
/// sequence at a time in seconds, blended into the pose from <see cref="Node"/> with
/// <see cref="Weight"/>. A null sequence stands for the rest pose.
/// </summary>
public readonly record struct AnimationLayer(AnimationSequence? Sequence, float Time, int Node = 0, float Weight = 1, AnimationLayerFlags Flags = AnimationLayerFlags.None);
