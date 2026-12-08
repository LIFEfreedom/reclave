using System.Buffers.Binary;
using System.Numerics;
using Reclave.Formats.DataFiles;

namespace Reclave.Formats.Models;

/// <summary>
/// A node of a skeleton (CXR_SkeletonNode, read by MXR.dll 1002DEE0). The node turns about
/// <see cref="Center"/>, its joint in model space in the bind pose, by the rotation of track
/// <see cref="RotationTrack"/> and moves by track <see cref="MoveTrack"/> (−1: none). Its children
/// are <see cref="ChildCount"/> entries of the skeleton's child list from <see cref="FirstChild"/>.
/// </summary>
public readonly record struct SkeletonNode(Vector3 Center, int FirstChild, int ChildCount, int Parent, int RotationTrack, int MoveTrack);

/// <summary>
/// The skeleton of an .xmd model (CXR_Skeleton, MXR.dll 1002D8C0; SKELETON/ of a level of detail,
/// read by 1002EDC0): nodes, the lists of their children and the attach points. Node 0 is the root;
/// the engine walks the tree from it through the child lists, so nodes that no list names are
/// never posed (placeholder nodes of some characters). The bind pose is the rest pose: every node
/// matrix is the identity. See analysis/formats/xmd.md (skeleton).
/// </summary>
public sealed class Skeleton
{
    /// <summary>Init (1002E320) refuses more.</summary>
    public const int MaxRotationTracks = 128;

    /// <summary>Init (1002E320) refuses more.</summary>
    public const int MaxMoveTracks = 16;

    private const int NodeSize = 34;
    private const int AttachPointSize = 18;

    private readonly SkeletonNode[] _nodes;
    private readonly int[] _childIndices;
    private readonly Vector3[] _attachPoints;
    private readonly int[] _order;
    private readonly int[] _treeParents;

    /// <exception cref="InvalidDataException">The child lists do not form a tree from node 0, or too many tracks.</exception>
    public Skeleton(SkeletonNode[] nodes, int[] childIndices, Vector3[] attachPoints)
    {
        _nodes = nodes;
        _childIndices = childIndices;
        _attachPoints = attachPoints;
        _treeParents = new int[nodes.Length];
        _treeParents.AsSpan().Fill(-1);
        var order = new List<int>();
        for (var i = 0; i < nodes.Length; i++)
        {
            var node = nodes[i];
            if (node.FirstChild < 0 || node.ChildCount < 0 || (long)node.FirstChild + node.ChildCount > childIndices.Length)
            {
                throw new InvalidDataException($"Node {i} lists children outside NODEINDICES.");
            }

            if (i != 0 && (node.Parent < 0 || node.Parent >= nodes.Length))
            {
                throw new InvalidDataException($"Node {i} has parent {node.Parent}.");
            }
        }

        // Pre-order from node 0 through the child lists, the order of the engine's recursion (1002D5E0, 1002DA80).
        var stack = new Stack<int>();
        if (nodes.Length > 0)
        {
            stack.Push(0);
        }

        var reached = new bool[nodes.Length];
        while (stack.Count > 0)
        {
            var index = stack.Pop();
            if (reached[index])
            {
                throw new InvalidDataException($"Node {index} is reached twice from node 0.");
            }

            reached[index] = true;
            order.Add(index);
            var children = Children(index);
            for (var k = children.Length - 1; k >= 0; k--)
            {
                var child = children[k];
                if (child < 0 || child >= nodes.Length)
                {
                    throw new InvalidDataException($"Node {index} has child {child}.");
                }

                _treeParents[child] = index;
                stack.Push(child);
            }
        }

        _order = [.. order];
        // ReviewV9 F9-8: a node's track below −1 is no track either; a count below zero sized the pose's spans.
        RotationTracks = Math.Max(0, nodes.Length == 0 ? 0 : nodes.Max(node => node.RotationTrack) + 1);
        MoveTracks = Math.Max(2, nodes.Length == 0 ? 0 : nodes.Max(node => node.MoveTrack) + 1);
        if (RotationTracks > MaxRotationTracks || MoveTracks > MaxMoveTracks)
        {
            throw new InvalidDataException($"The skeleton uses {RotationTracks} rotation and {MoveTracks} move tracks.");
        }
    }

    public IReadOnlyList<SkeletonNode> Nodes => _nodes;

    /// <summary>NODEINDICES: the children lists of all nodes, one after another.</summary>
    public IReadOnlyList<int> ChildIndices => _childIndices;

    /// <summary>Points in model space in the bind pose, known by number (GetAttachPoint, 1002D7B0).</summary>
    public IReadOnlyList<Vector3> AttachPoints => _attachPoints;

    /// <summary>The highest rotation track plus one (Init, 1002E320).</summary>
    public int RotationTracks { get; }

    /// <summary>The highest move track plus one, at least 2.</summary>
    public int MoveTracks { get; }

    /// <summary>Nodes reached from node 0 in the order the engine visits them; the others are never posed.</summary>
    public IReadOnlyList<int> Order => _order;

    public ReadOnlySpan<int> Children(int node) => _childIndices.AsSpan(_nodes[node].FirstChild, _nodes[node].ChildCount);

    /// <summary>The node whose child list holds this one, or −1 for node 0 and nodes never reached.</summary>
    public int TreeParent(int node) => _treeParents[node];

    /// <summary>Reads a SKELETON/ directory: NODES, NODEINDICES and the optional ATTACHPOINTS.</summary>
    /// <exception cref="InvalidDataException">The skeleton is malformed.</exception>
    public static Skeleton Read(DataFile file, DataFileEntry directory)
    {
        var nodesEntry = directory.Find("NODES") ?? throw new InvalidDataException("SKELETON has no NODES.");
        var indicesEntry = directory.Find("NODEINDICES") ?? throw new InvalidDataException("SKELETON has no NODEINDICES.");
        var nodesData = file.ReadData(nodesEntry);
        var count = nodesEntry.UserData0;
        if (count < 0 || (long)count * NodeSize > nodesData.Length)
        {
            throw new InvalidDataException("NODES is shorter than its count.");
        }

        var nodes = new SkeletonNode[count];
        for (var i = 0; i < count; i++)
        {
            var span = nodesData.AsSpan(i * NodeSize, NodeSize);
            if (BinaryPrimitives.ReadUInt16LittleEndian(span) != 0x100)
            {
                throw new InvalidDataException($"Unsupported skeleton node version 0x{BinaryPrimitives.ReadUInt16LittleEndian(span):X}.");
            }

            var rotation = Int16(span, 0x1E);
            nodes[i] = new SkeletonNode(
                Vector(span, 2),
                Int16(span, 0x10),
                Int16(span, 0x12),
                Int16(span, 0x14),
                rotation,
                rotation == 1 ? 1 : Int16(span, 0x20)); // 1002DEE0: the pelvis track always moves
        }

        var indicesData = file.ReadData(indicesEntry);
        if (indicesEntry.UserData0 < 0 || indicesEntry.UserData0 * 2L > indicesData.Length)
        {
            throw new InvalidDataException("NODEINDICES is shorter than its count.");
        }

        var indices = new int[indicesEntry.UserData0];
        for (var i = 0; i < indices.Length; i++)
        {
            indices[i] = Int16(indicesData, i * 2);
        }

        var points = Array.Empty<Vector3>();
        if (directory.Find("ATTACHPOINTS") is { } pointsEntry)
        {
            var data = file.ReadData(pointsEntry);
            if (pointsEntry.UserData0 < 0 || (long)pointsEntry.UserData0 * AttachPointSize > data.Length)
            {
                throw new InvalidDataException("ATTACHPOINTS is shorter than its count.");
            }

            points = new Vector3[pointsEntry.UserData0];
            for (var i = 0; i < points.Length; i++)
            {
                // CXR_SkeletonAttachPoint (1002E190): uint16 version 0x100, two unread uint16, float3.
                var span = data.AsSpan(i * AttachPointSize, AttachPointSize);
                if (BinaryPrimitives.ReadUInt16LittleEndian(span) != 0x100)
                {
                    throw new InvalidDataException("Unsupported attach point version.");
                }

                points[i] = Vector(span, 6);
            }
        }

        return new Skeleton(nodes, indices, points);
    }

    private static int Int16(ReadOnlySpan<byte> span, int offset) => BinaryPrimitives.ReadInt16LittleEndian(span[offset..]);

    private static Vector3 Vector(ReadOnlySpan<byte> span, int offset) => new(
        BinaryPrimitives.ReadSingleLittleEndian(span[offset..]),
        BinaryPrimitives.ReadSingleLittleEndian(span[(offset + 4)..]),
        BinaryPrimitives.ReadSingleLittleEndian(span[(offset + 8)..]));
}
