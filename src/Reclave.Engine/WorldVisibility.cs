using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Formats.Worlds;

namespace Reclave.Engine;

/// <summary>
/// What the portal leaves of a world see of each other (analysis/engine/visibility.md;
/// docs/plans/stage-4-network.md, step 7): the leaf of a point and the leaves of a box as the
/// engine's scene graph finds them, and the PVS rows, each decoded once. The server's interest uses
/// it; the client's culling can later. A leaf always sees itself — four rows of the game are shorter
/// than their leaf count, and the original filled their tail with the previous row's bits, so the last
/// leaf of Ark_Moor_D, Ark_Moor_L, Deserted_Temple and Zuranas_Mansion could miss its own objects (Р15).
/// </summary>
public sealed class WorldVisibility
{
    private readonly BspModel _model;
    private readonly BspPortals _portals;
    private readonly byte[]?[] _rows;
    private readonly Stack<int> _pending = new();

    private WorldVisibility(BspModel model, BspPortals portals)
    {
        _model = model;
        _portals = portals;
        _rows = new byte[portals.LeafCount][];
    }

    /// <summary>Portal leaves the tree uses; PVS rows cover them.</summary>
    public int LeafCount => _portals.LeafCount;

    /// <summary>The visibility of a world's model 0, or null when it has no PVS (prefabs, models opened as worlds).</summary>
    public static WorldVisibility? Of(BspModel? model) =>
        model?.Portals is { HasVisibility: true, LeafCount: > 1 } portals ? new WorldVisibility(model, portals) : null;

    /// <summary>
    /// The portal leaf of a point (MXR.dll 100C0F10): down from node 1 to the first node with flag 1,
    /// behind a plane when n·p + d &lt; 0. −1 when the point lies outside the leaves — in a wall, which
    /// is leaf 0 in some worlds and no leaf in others (the original saw nothing from the first and
    /// everything from the second; the caller decides).
    /// </summary>
    public int LeafOf(Vector3 point)
    {
        var index = 1;
        for (var depth = 0; depth < _model.Nodes.Count; depth++)
        {
            var node = _model.Nodes[index];
            if ((node.Flags & 1) != 0)
            {
                return node.PortalLeaf > 0 && node.PortalLeaf < LeafCount ? node.PortalLeaf : -1;
            }

            if (node.IsLeaf)
            {
                return -1;
            }

            var plane = _model.Planes[node.Plane];
            index = Vector3.Dot(plane.Normal, point) + plane.D < 0 ? node.Back : node.Front;
        }

        return -1;
    }

    /// <summary>
    /// The structural leaves a box touches, as the scene graph links an element (MXR.dll 100BF8E0, the
    /// same descent as the physics' boxes): a child is entered when the box's farthest corner is in
    /// front of the plane by a whole unit — distances truncated to integers —, or its nearest corner
    /// behind it by one; children 0 are skipped. None: the box lies in a wall or outside the level, and
    /// the graph puts it everywhere.
    /// </summary>
    public void LeavesOf(in Box3 box, List<int> leaves)
    {
        leaves.Clear();
        _pending.Clear();
        _pending.Push(1);
        while (_pending.TryPop(out var index))
        {
            var node = _model.Nodes[index];
            if (node.IsStructuralLeaf)
            {
                if (node.PortalLeaf > 0 && node.PortalLeaf < LeafCount && !leaves.Contains(node.PortalLeaf))
                {
                    leaves.Add(node.PortalLeaf);
                }

                continue;
            }

            if (node.IsLeaf)
            {
                continue;
            }

            var plane = _model.Planes[node.Plane];
            var n = plane.Normal;
            var far = new Vector3(n.X >= 0 ? box.Max.X : box.Min.X, n.Y >= 0 ? box.Max.Y : box.Min.Y, n.Z >= 0 ? box.Max.Z : box.Min.Z);
            var near = new Vector3(n.X >= 0 ? box.Min.X : box.Max.X, n.Y >= 0 ? box.Min.Y : box.Max.Y, n.Z >= 0 ? box.Min.Z : box.Max.Z);
            if ((int)(Vector3.Dot(n, far) + plane.D) > 0.001f && node.Front != 0)
            {
                _pending.Push(node.Front);
            }

            if ((int)(Vector3.Dot(n, near) + plane.D) < -0.001f && node.Back != 0)
            {
                _pending.Push(node.Back);
            }
        }
    }

    /// <summary>The PVS row of a leaf, decoded once with a clean buffer, its own bit set: bit i (byte i >> 3) — leaf i may be seen.</summary>
    public ReadOnlySpan<byte> Row(int leaf)
    {
        if (_rows[leaf] is not { } row)
        {
            row = new byte[_portals.RowBytes];
            _portals.DecodeRow(leaf, row);
            row[leaf >> 3] |= (byte)(1 << (leaf & 7));
            _rows[leaf] = row;
        }

        return row;
    }

    /// <summary>Whether a row lets <paramref name="leaf"/> be seen.</summary>
    public static bool Sees(ReadOnlySpan<byte> row, int leaf) => (uint)(leaf >> 3) < (uint)row.Length && (row[leaf >> 3] & (1 << (leaf & 7))) != 0;
}
