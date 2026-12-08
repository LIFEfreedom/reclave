using System.Numerics;
using Reclave.Formats.Animations;

namespace Reclave.Formats.Models;

/// <summary>
/// A posed skeleton (CXR_SkeletonInstance, MXR.dll 1002D810): the rotation and move of every track
/// and the matrix of every node, which takes bind-pose vertices in model space straight to the
/// world (no inverse bind matrices: at rest all of them are the identity). Evaluation follows
/// CXR_Skeleton::EvalAnim (1002DC90); see analysis/formats/xmd.md (skeleton evaluation) and
/// analysis/formats/xsa.md (layers). Not thread-safe; one pose per animated object.
/// </summary>
public sealed class SkeletonPose
{
    // 1002E8D0: a layer from node 0 heavier than this replaces the pose.
    private const double FullWeight = 0.99900001;

    private readonly Quaternion[] _layerRotations;
    private readonly Vector3[] _layerMoves;
    private readonly bool[] _rotationDone;
    private readonly bool[] _walked;
    private readonly int[] _walkNodes;
    private readonly int[] _walkFlags;
    private readonly Matrix4x4[] _turns;
    private bool _turned;

    public SkeletonPose(Skeleton skeleton)
    {
        Skeleton = skeleton;
        Rotations = new Quaternion[Math.Max(1, skeleton.RotationTracks)];
        Rotations.AsSpan().Fill(Quaternion.Identity);
        Moves = new Vector3[skeleton.MoveTracks];
        Matrices = new Matrix4x4[skeleton.Nodes.Count];
        Matrices.AsSpan().Fill(Matrix4x4.Identity);
        _layerRotations = new Quaternion[Rotations.Length];
        _layerMoves = new Vector3[Moves.Length];
        _rotationDone = new bool[Rotations.Length];
        _walked = new bool[skeleton.Nodes.Count];
        _walkNodes = new int[skeleton.Nodes.Count];
        _walkFlags = new int[skeleton.Nodes.Count];
        _turns = new Matrix4x4[skeleton.Nodes.Count];
        _turns.AsSpan().Fill(Matrix4x4.Identity);
    }

    /// <summary>
    /// Turns a node's local matrix before its track's rotation, about the node's centre, as the game
    /// does to the local matrices of the spine and the head to look (GameClasses.dll 1013B170, then
    /// CXR_Skeleton slot 9 from the waist); <see cref="UpdateMatrices"/> applies it.
    /// </summary>
    public void Turn(int node, in Matrix4x4 rotation)
    {
        if ((uint)node < (uint)_turns.Length)
        {
            _turns[node] = rotation;
            _turned = true;
        }
    }

    /// <summary>Forgets the turns of <see cref="Turn"/>.</summary>
    public void ClearTurns()
    {
        if (_turned)
        {
            _turns.AsSpan().Fill(Matrix4x4.Identity);
            _turned = false;
        }
    }

    public Skeleton Skeleton { get; }

    /// <summary>Per rotation track (at least one, track 0 carrying the object's rotation).</summary>
    public Quaternion[] Rotations { get; }

    /// <summary>Per move track.</summary>
    public Vector3[] Moves { get; }

    /// <summary>Per node: bind pose to world. Nodes never reached from node 0 stay the identity.</summary>
    public Matrix4x4[] Matrices { get; }

    /// <summary>
    /// EvalAnim as characters and animated models call it (flags 0): the layers set the tracks,
    /// the root track takes the object's matrix — its rotation turns the model about the root's
    /// centre, its translation places it — and the node matrices follow. The animations' own root
    /// tracks are dropped.
    /// </summary>
    public void Evaluate(ReadOnlySpan<AnimationLayer> layers, in Matrix4x4 objectMatrix)
    {
        ApplyLayers(layers, keepRootTracks: false);
        Rotations[0] = EngineRotation.FromMatrix(objectMatrix);
        Moves[0] = objectMatrix.Translation;
        UpdateMatrices();
    }

    /// <summary>
    /// Blends the layers into the tracks in order (1002E8D0). No layers: the rest pose. A layer
    /// from node 0 heavier than 0.999 replaces all tracks; a lighter one is blended in (nlerp for
    /// rotations, lerp for moves). A layer from another node changes only the rotations of that
    /// node's subtree, each track once, as its <see cref="AnimationLayerFlags"/> say; moves only with
    /// <see cref="AnimationLayerFlags.Moves"/>. Without <paramref name="keepRootTracks"/> every layer's
    /// track 0 is the identity and zero first.
    /// </summary>
    public void ApplyLayers(ReadOnlySpan<AnimationLayer> layers, bool keepRootTracks)
    {
        var rotationCount = Skeleton.RotationTracks;
        var moveCount = Moves.Length;
        if (layers.IsEmpty)
        {
            Rotations.AsSpan().Fill(Quaternion.Identity);
            Array.Clear(Moves);
            return;
        }

        foreach (var layer in layers)
        {
            var rotations = _layerRotations.AsSpan(0, rotationCount);
            if (layer.Sequence is { } sequence)
            {
                sequence.Evaluate(layer.Time, rotations, _layerMoves);
            }
            else
            {
                rotations.Fill(Quaternion.Identity);
                Array.Clear(_layerMoves);
            }

            if (!keepRootTracks)
            {
                _layerRotations[0] = Quaternion.Identity;
                _layerMoves[0] = Vector3.Zero;
            }

            var weight = layer.Weight;
            if (layer.Node == 0 && weight > FullWeight)
            {
                rotations.CopyTo(Rotations);
                _layerMoves.AsSpan(0, moveCount).CopyTo(Moves);
            }
            else if (layer.Node == 0)
            {
                for (var i = 0; i < rotationCount; i++)
                {
                    Rotations[i] = EngineRotation.NLerp(Rotations[i], _layerRotations[i], weight);
                }

                LerpMoves(weight);
            }
            else
            {
                Array.Clear(_rotationDone);
                ApplySubtree(layer.Node, weight, (int)layer.Flags & 0xFFFF);
                if ((layer.Flags & AnimationLayerFlags.Moves) != 0)
                {
                    LerpMoves(weight);
                }
            }
        }
    }

    /// <summary>
    /// The node matrices from the tracks (slots 7 and 9, 1002D5E0 and 1002DA80), from node 0 with
    /// the identity above it: L_n = [R(rotation) | −move], turned about the centre c_n, then
    /// B_n = L'_n · B_parent, so p·B_n = ((p − c_n)·R_n + c_n + m_n)·B_parent.
    /// </summary>
    public void UpdateMatrices()
    {
        var nodes = Skeleton.Nodes;
        // Indexed, not foreach: Order is an IReadOnlyList, whose boxed enumerator cost 32 B per
        // pose - on the server, every AI line-of-sight trace that reached a character
        // (ReviewV4 #242, #180).
        var order = Skeleton.Order;
        for (var i = 0; i < order.Count; i++)
        {
            var index = order[i];
            var node = nodes[index];
            var local = node.RotationTrack >= 0 && node.RotationTrack < Skeleton.RotationTracks
                ? EngineRotation.ToMatrix(Rotations[node.RotationTrack])
                : Matrix4x4.Identity;
            if (_turned)
            {
                local = _turns[index] * local;
            }

            if (node.MoveTrack >= 0 && node.MoveTrack < Moves.Length)
            {
                local.Translation = -Moves[node.MoveTrack];
            }

            local.Translation = node.Center - Vector3.Transform(node.Center, local);
            var parent = Skeleton.TreeParent(index);
            Matrices[index] = parent < 0 ? local : local * Matrices[parent];
        }
    }

    // 1002E470: the rotation of the node's track (once per layer), then its children with the
    // flags handed down: 0x1 needs 0x2 and 0x4 needs 0x8 to reach them. The engine recurses; here a
    // stack walks the same pre-order and each node at most once (ReviewV9 F9-1): the constructor
    // checks the child lists only on the tree from node 0, and a layer may start outside it, so a
    // cycle, a shared child or a chain thousands deep in a damaged model must not overflow the stack.
    private void ApplySubtree(int start, float weight, int flags)
    {
        var nodes = Skeleton.Nodes;
        if (start < 0 || start >= nodes.Count)
        {
            return;
        }

        Array.Clear(_walked);
        var depth = 0;
        _walkNodes[depth] = start;
        _walkFlags[depth++] = flags;
        _walked[start] = true;
        while (depth > 0)
        {
            depth--;
            var index = _walkNodes[depth];
            var nodeFlags = _walkFlags[depth];
            ApplyNode(index, weight, nodeFlags);
            var below = nodeFlags & ((nodeFlags >> 1) | (nodeFlags & 0xAAAA));
            var children = Skeleton.Children(index);
            for (var k = children.Length - 1; k >= 0; k--)
            {
                var child = children[k];
                if (child < 0 || child >= nodes.Count || _walked[child])
                {
                    continue;
                }

                _walked[child] = true;
                _walkNodes[depth] = child;
                _walkFlags[depth++] = below;
            }
        }
    }

    private void ApplyNode(int index, float weight, int flags)
    {
        var node = Skeleton.Nodes[index];
        var track = node.RotationTrack;
        if (track < 0 || _rotationDone[track])
        {
            return;
        }

        _rotationDone[track] = true;
        Quaternion target;
        if ((flags & (int)AnimationLayerFlags.YawCorrected) != 0)
        {
            target = YawCorrected(index, node.Parent);
        }
        else if ((flags & (int)AnimationLayerFlags.ModelSpace) != 0)
        {
            var parent = Accumulate(node.Parent, Rotations, Quaternion.Identity);
            target = EngineRotation.Multiply(Accumulate(index, _layerRotations, Quaternion.Identity), Quaternion.Conjugate(parent));
        }
        else
        {
            target = _layerRotations[track];
        }

        Rotations[track] = EngineRotation.NLerp(Rotations[track], target, weight);
    }

    // The 0x4 branch of 1002E470, in the engine's order. D is the pose's parent orientation turned
    // into the layer's; its yaw a (turns, 0..1) is eased to s = (sin((a − ½)π) + 1)/2 and taken out.
    // The layer orientation is accumulated onto the layer's parent orientation instead of the
    // identity, so the parent's rotation enters twice.
    private Quaternion YawCorrected(int index, int parent)
    {
        var layerParent = Accumulate(parent, _layerRotations, Quaternion.Identity);
        var poseParent = Accumulate(parent, Rotations, Quaternion.Identity);
        var difference = EngineRotation.ToMatrix(EngineRotation.Multiply(Quaternion.Conjugate(poseParent), layerParent));
        var yaw = EngineRotation.AngleTurns(difference.M11, difference.M12);
        yaw = yaw < 0 ? yaw + 1 : yaw;
        var eased = (MathF.Sin((yaw - 0.5f) * MathF.PI) + 1) * 0.5f;
        var (sin, cos) = MathF.SinCos(eased * 2 * MathF.PI);
        var unturn = new Matrix4x4(cos, -sin, 0, 0, sin, cos, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
        var layer = Accumulate(index, _layerRotations, layerParent);
        var turned = EngineRotation.Multiply(layer, EngineRotation.FromMatrix(unturn));
        return EngineRotation.Multiply(turned, Quaternion.Conjugate(poseParent));
    }

    // 1002DC00: start ⊗ q[node] ⊗ q[parent] ⊗ … up to, not including, node 0 — the node's rotation
    // in model space; a node without a rotation track adds nothing.
    private Quaternion Accumulate(int index, Quaternion[] tracks, Quaternion start)
    {
        var nodes = Skeleton.Nodes;
        for (var steps = 0; index > 0 && index < nodes.Count && steps < nodes.Count; steps++)
        {
            var track = nodes[index].RotationTrack;
            if (track >= 0)
            {
                start = EngineRotation.Multiply(start, tracks[track]);
            }

            index = nodes[index].Parent;
        }

        return start;
    }

    private void LerpMoves(float weight)
    {
        for (var i = 0; i < Moves.Length; i++)
        {
            Moves[i] = ((_layerMoves[i] - Moves[i]) * weight) + Moves[i];
        }
    }
}
