using System.Numerics;

namespace Reclave.Formats.Models;

/// <summary>
/// Mesh deformation and attachment by a posed skeleton (analysis/formats/xmd.md, mesh deformation
/// and attaching to nodes). Node matrices come from <see cref="SkeletonPose.Matrices"/>.
/// </summary>
public static class Skinning
{
    /// <summary>
    /// CPU skinning (Cluster_TransformBones, MXR.dll 10044200): M = Σ w_k·B[node_k], p' = (p, 1)·M,
    /// n' = n·M₃ₓ₃ without renormalizing. A rigid cluster moves with node 0.
    /// </summary>
    /// <exception cref="ArgumentException">A weight names a node the matrices do not have, or a span is too short.</exception>
    public static void Transform(XmdCluster cluster, ReadOnlySpan<Matrix4x4> matrices, Span<Vector3> positions, Span<Vector3> normals)
    {
        var count = cluster.Positions.Length;
        if (positions.Length < count || normals.Length < count || matrices.IsEmpty)
        {
            throw new ArgumentException("The output spans are shorter than the cluster, or there are no node matrices.");
        }

        if (cluster.BoneWeights is not { } weights)
        {
            for (var v = 0; v < count; v++)
            {
                positions[v] = Vector3.Transform(cluster.Positions[v], matrices[0]);
                normals[v] = Vector3.TransformNormal(cluster.Normals[v], matrices[0]);
            }

            return;
        }

        for (var v = 0; v < count; v++)
        {
            var first = weights.First[v];
            var blend = default(Matrix4x4);
            for (var k = first; k < first + weights.Count[v]; k++)
            {
                var node = weights.Nodes[k];
                if ((uint)node >= (uint)matrices.Length)
                {
                    throw new ArgumentException($"Vertex {v} follows node {node}; the pose has {matrices.Length}.", nameof(matrices));
                }

                blend += matrices[node] * weights.Weights[k];
            }

            positions[v] = Vector3.Transform(cluster.Positions[v], blend);
            normals[v] = Vector3.TransformNormal(cluster.Normals[v], blend);
        }
    }

    /// <summary>
    /// The matrix of an item held by a character (GameClasses.dll 10132540, the same as the
    /// server's 100D38F0): the item's grip, point 0 of its skeleton, goes to the character's attach
    /// point, and the item turns by <c>ATTACHANGLES</c> (y and z in turns; x is not used) and with
    /// the node matrix: p_world = (p − grip)·Qz(z)·Qy(y)·B₃ₓ₃ + point·B.
    /// </summary>
    public static Matrix4x4 AttachMatrix(in Matrix4x4 node, Vector3 point, Vector3 grip, float turnsY, float turnsZ)
    {
        // Qz = [[c, s, 0], [−s, c, 0], [0, 0, 1]] and Qy = [[c, 0, −s], [0, 1, 0], [s, 0, c]] for row
        // vectors: the same as System.Numerics' rotations by the angle.
        var turn = Matrix4x4.CreateRotationZ(turnsZ * 2 * MathF.PI) * Matrix4x4.CreateRotationY(turnsY * 2 * MathF.PI);
        turn.Translation = -Vector3.Transform(grip, turn);
        var place = node;
        place.Translation = Vector3.Transform(point, node);
        return turn * place;
    }
}
