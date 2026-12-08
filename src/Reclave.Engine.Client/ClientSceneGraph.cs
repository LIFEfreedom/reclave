using System.Numerics;
using Reclave.Engine.Physics;

namespace Reclave.Engine.Client;

/// <summary>
/// The client's scene graph for the refresh (#30; analysis/engine/visibility.md §Клиент): an object
/// is linked to the portal leaves its box touches — the box of the models in its slots in units of 8
/// (<see cref="VisibilityBox"/>) where the frame draws it (<see cref="ClientObject.WorldMatrix"/>) ∪ its physics box with the cube of ±8 round its
/// origin, as the server's graph links it (Engine.Server SceneGraph, GW:100A29C0); LINKINFINITE and a
/// box that touches no leaf — everywhere; INVISIBLE — nowhere (unlinked). The server's own extra
/// visibility box (<c>VisibilityBounds</c>) is not sent and is not here. Leaves are found again only
/// when the box, the flags or the models change.
/// </summary>
internal sealed class ClientSceneGraph(ClientWorld world, WorldVisibility visibility)
{
    private readonly Entry[] _entries = new Entry[WorldLimits.Objects + ClientWorld.ClientObjectSlots];
    private readonly Dictionary<int, (Box3? Box, ProceduralModelBounds? Procedural)> _modelBoxes = [];
    private readonly List<int> _scratch = [];

    public WorldVisibility Visibility { get; } = visibility;

    /// <summary>Whether the PVS row sees the object: everywhere always, INVISIBLE never, else when one of its leaves is seen.</summary>
    public bool Sees(ReadOnlySpan<byte> row, ClientObject obj)
    {
        if ((obj.Core.Flags & ObjectFlags.LinkInfinite) != 0)
        {
            return true;
        }

        if ((obj.Core.Flags & ObjectFlags.Invisible) != 0)
        {
            return false;
        }

        ref var entry = ref _entries[obj.Index];
        var box = Box(obj);
        var models = (obj.Core.Model0, obj.Core.Model1, obj.Core.Model2);
        if (!ReferenceEquals(entry.Owner, obj) || entry.Box != box || entry.Models != models)
        {
            // The leaves' array is kept from link to link: a moving object finds them every update.
            Visibility.LeavesOf(box, _scratch);
            entry.Owner = obj;
            entry.Box = box;
            entry.Models = models;
            if (entry.Leaves is null || entry.Leaves.Length < _scratch.Count)
            {
                entry.Leaves = new int[Math.Max(4, _scratch.Count)];
            }

            _scratch.CopyTo(entry.Leaves);
            entry.Count = _scratch.Count;
        }

        if (entry.Count == 0)
        {
            return true;
        }

        for (var i = 0; i < entry.Count; i++)
        {
            if (WorldVisibility.Sees(row, entry.Leaves![i]))
            {
                return true;
            }
        }

        return false;
    }

    // The box the graph links by: the physics box at the drawn place ∪ the slots' model boxes, moved
    // with the object or, with BoundsByMatrix, turned with it too.
    private Box3 Box(ClientObject obj)
    {
        var matrix = obj.WorldMatrix;
        var box = world.Physics.StateBounds(obj.Core.Physics, matrix);
        foreach (var model in (ReadOnlySpan<ushort>)[obj.Core.Model0, obj.Core.Model1, obj.Core.Model2])
        {
            if (model == 0 || ModelBox(model, obj.Core) is not { } local)
            {
                continue;
            }

            box = Box3.Union(box, (obj.Core.Flags & ObjectFlags.BoundsByMatrix) != 0
                ? Transform(local, matrix)
                : new Box3(local.Min + matrix.Translation, local.Max + matrix.Translation));
        }

        return box;
    }

    private Box3? ModelBox(int resource, in ObjectCore core)
    {
        if (world.Files is not { } files || resource >= world.Resources.Count)
        {
            return null;
        }

        if (!_modelBoxes.TryGetValue(resource, out var source))
        {
            var name = world.Resources.NameOf(resource);
            source = files.ProceduralBounds(name) is { } procedural ? (null, procedural)
                : (files.ModelBounds(name) is { } box ? VisibilityBox.Of(box) : null, null);
            _modelBoxes[resource] = source;
        }

        return source.Procedural is { } bounds ? VisibilityBox.Of(bounds.Box(ModelBoundsState.Of(core))) : source.Box;
    }

    private static Box3 Transform(in Box3 box, in Matrix4x4 matrix)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var corner = 0; corner < 8; corner++)
        {
            var point = Vector3.Transform(new Vector3((corner & 1) == 0 ? box.Min.X : box.Max.X, (corner & 2) == 0 ? box.Min.Y : box.Max.Y, (corner & 4) == 0 ? box.Min.Z : box.Max.Z), matrix);
            min = Vector3.Min(min, point);
            max = Vector3.Max(max, point);
        }

        return new Box3(min, max);
    }

    private struct Entry
    {
        public ClientObject? Owner;
        public Box3 Box;
        public (ushort, ushort, ushort) Models;
        public int[]? Leaves;
        public int Count;
    }
}
