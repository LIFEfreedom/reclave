using System.Numerics;
using Reclave.Engine.Physics;

namespace Reclave.Engine.Server;

/// <summary>Whom a client gets objects of.</summary>
public enum InterestMode
{
    /// <summary>The objects its player's eye may see by the PVS, and those always of interest.</summary>
    Pvs,

    /// <summary>Every object, as the original without a scene graph (xdfdump --no-pvs, debugging).</summary>
    All,
}

/// <summary>
/// The server's scene graph (CWorld_ServerCore s+436; analysis/engine/visibility.md §Граф сцены): every
/// object linked to the portal leaves its box touches — the box of the models in its slots ∪ its
/// physics box with the cube of ±8 round its origin (GW:100A29C0) —; LINKINFINITE objects, and boxes
/// that touch no leaf, everywhere; INVISIBLE ones unlinked, which the interest takes for always
/// (fork 8). Relinked after each tick for what moved, changed its models or its flags: the original
/// relinks after every move, and nothing reads the graph during a tick here. A destroyed object goes
/// from the graph (Р15: the original left its last links behind), and a child's flags are its own
/// (Р15: the original read HASHDIRTY and INVISIBLE of the parent).
/// </summary>
internal sealed class SceneGraph
{
    private readonly ServerWorld _world;
    private readonly int[][] _leaves = new int[WorldLimits.Objects][];
    private readonly Link[] _links = new Link[WorldLimits.Objects];
    private readonly (Box3 Box, ObjectFlags Flags, ushort Generation, ushort Model0, ushort Model1, ushort Model2)[] _keys = new (Box3, ObjectFlags, ushort, ushort, ushort, ushort)[WorldLimits.Objects];
    private readonly Dictionary<int, (Box3? Box, ProceduralModelBounds? Procedural)> _modelBoxes = [];
    private readonly List<int> _scratch = [];

    public SceneGraph(ServerWorld world)
    {
        _world = world;
        WorldNumber = world.WorldNumber;
        Visibility = WorldVisibility.Of(world.Files.GetWorld(world.WorldName) is { Models.Count: > 0 } file ? file.Models[0] : null);
        Array.Fill(_leaves, []);
    }

    private enum Link : byte
    {
        None,
        Leaves,
        Everywhere,
        Invisible,
    }

    /// <summary>The world it links, by the server's count of worlds.</summary>
    public int WorldNumber { get; }

    /// <summary>The world's visibility, null for a world without PVS: then every object is of interest.</summary>
    public WorldVisibility? Visibility { get; }

    /// <summary>Links what changed since the last call, unlinks what went.</summary>
    public void Relink()
    {
        if (Visibility is not { } visibility)
        {
            return;
        }

        for (var index = 1; index < WorldLimits.Objects; index++)
        {
            if (_world[index] is not { IsDestroyed: false } obj)
            {
                _links[index] = Link.None;
                _keys[index] = default;
                continue;
            }

            ref readonly var core = ref obj.Core;
            var box = Box(index, core);
            var key = (box, core.Flags & (ObjectFlags.Invisible | ObjectFlags.LinkInfinite), obj.Generation, core.Model0, core.Model1, core.Model2);
            if (_links[index] != Link.None && _keys[index] == key)
            {
                continue;
            }

            _keys[index] = key;
            if ((core.Flags & ObjectFlags.Invisible) != 0)
            {
                _links[index] = Link.Invisible;
                continue;
            }

            if ((core.Flags & ObjectFlags.LinkInfinite) != 0)
            {
                _links[index] = Link.Everywhere;
                continue;
            }

            visibility.LeavesOf(box, _scratch);
            _links[index] = _scratch.Count == 0 ? Link.Everywhere : Link.Leaves;
            _leaves[index] = [.. _scratch];
        }
    }

    /// <summary>Whether an object is seen from a row: everywhere and INVISIBLE ones always, the others when a leaf of theirs is.</summary>
    public bool Sees(ReadOnlySpan<byte> row, int index)
    {
        switch (_links[index])
        {
            case Link.Everywhere or Link.Invisible:
                return true;
            case Link.Leaves:
                foreach (var leaf in _leaves[index])
                {
                    if (WorldVisibility.Sees(row, leaf))
                    {
                        return true;
                    }
                }

                return false;
            default:
                return false;
        }
    }

    /// <summary>Objects linked everywhere — by their flag or a box in a wall — and unlinked INVISIBLE ones.</summary>
    public (int Everywhere, int Invisible) Unbound()
    {
        var everywhere = 0;
        var invisible = 0;
        foreach (var link in _links)
        {
            everywhere += link == Link.Everywhere ? 1 : 0;
            invisible += link == Link.Invisible ? 1 : 0;
        }

        return (everywhere, invisible);
    }

    // The visibility box (+96, GW:100DC8D0) — the models' boxes in units of 8 (VisibilityBox, GW:100DAD90), moved with the object or, with
    // BoundsByMatrix, turned with it too; the remake takes the union of the slots where the original
    // kept the last model set (Р15) — ∪ the physics box. A procedural model's box reads the
    // animation words of the core (ModelBoundsState): the original's Model_Set passes no state.
    private Box3 Box(int index, in ObjectCore core)
    {
        var box = _world.Physics.Bounds(index);
        if (_world[index]?.VisibilityBounds is { } extra) box = Box3.Union(box, extra);
        var matrix = _world.WorldMatrix(index);
        foreach (var model in (ReadOnlySpan<ushort>)[core.Model0, core.Model1, core.Model2])
        {
            if (model == 0 || ModelBox(model, core) is not { } local)
            {
                continue;
            }

            box = Box3.Union(box, (core.Flags & ObjectFlags.BoundsByMatrix) != 0 ? Transform(local, matrix) : new Box3(local.Min + matrix.Translation, local.Max + matrix.Translation));
        }

        return box;
    }

    private Box3? ModelBox(int resource, in ObjectCore core)
    {
        if (!_modelBoxes.TryGetValue(resource, out var source))
        {
            var name = _world.Resources.NameOf(resource);
            source = _world.Files.ProceduralBounds(name) is { } procedural ? (null, procedural)
                : (_world.Files.ModelBounds(name) is { } box ? VisibilityBox.Of(box) : null, null);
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
}

/// <summary>
/// What one client is to get (docs/plans/stage-4-network.md, step 7): the objects the PVS of its
/// player's eye sees (the answer to 0x20), everything linked everywhere or INVISIBLE (fork 8), its
/// own object and the game object, and the parents of all of these (a child never goes before its
/// parent) and what their copies need (<see cref="ServerObject.ClientNeeds"/>: the targets of a path
/// object). An object that left stays with the client for <see cref="Delay"/> ticks, updated, and then
/// goes as a deletion (fork 2): the original kept a frozen copy and sent the last move by a second PVS
/// over the client's positions. An eye outside the leaves takes the last leaf it was in; before any,
/// everything (Р15: the original's answer hung on the compiler's version).
/// </summary>
public sealed class SessionInterest
{
    /// <summary>Ticks an object that left the set stays with the client.</summary>
    public const int Delay = 20;

    private readonly int[] _lastSeen = new int[WorldLimits.Objects];
    private readonly bool[] _wanted = new bool[WorldLimits.Objects];
    private readonly bool[] _current = new bool[WorldLimits.Objects];
    private readonly Stack<int> _pending = new();
    private readonly List<int> _needs = [];
    private readonly List<int> _leaves = [];
    private WorldVisibility? _visibility;
    private int _world = -1;
    private int _eyeLeaf = -1;

    /// <summary>Objects in the set of the last update, the delayed ones left out.</summary>
    public int InSet { get; private set; }

    /// <summary>Whether the client is to have an object after this update.</summary>
    public bool Wants(int index) => _wanted[index];

    /// <summary>Объект виден сейчас, без задержки выхода и зависимостей ClientNeeds.</summary>
    public bool InCurrentSet(int index) => _current[index];

    /// <summary>
    /// Whether the set of the last update sees a point, as it would an object there: the leaves the
    /// cube of ±8 round it touches (the physics box the graph links with, GW:100A29C0), one of them
    /// seen; a cube in a wall or outside the level, and a set that takes everything, see it always.
    /// </summary>
    public bool Sees(Vector3 point)
    {
        if (_visibility is not { } visibility)
        {
            return true;
        }

        visibility.LeavesOf(new Box3(point - new Vector3(8), point + new Vector3(8)), _leaves);
        if (_leaves.Count == 0)
        {
            return true;
        }

        var row = visibility.Row(_eyeLeaf);
        foreach (var leaf in _leaves)
        {
            if (WorldVisibility.Sees(row, leaf))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The set for an update at the world's tick.</summary>
    internal void Update(ServerWorld world, SceneGraph? graph, Player? player, ObjectMirror mirror, InterestMode mode)
    {
        if (_world != world.WorldNumber)
        {
            _world = world.WorldNumber;
            _eyeLeaf = -1;
        }

        var tick = world.Tick;
        var camera = player?.Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraTarget) ?? 0;
        if (world[camera] is not { IsDestroyed: false } target
            || target.Generation != player?.Registry.GetInt(ClientRegistry.Main, ClientRegistry.ForceCameraGeneration)) { camera = 0; }
        var everything = mode == InterestMode.All || graph?.Visibility is null || player is not { Object: > 0 } || !Eye(world, graph.Visibility, camera > 0 ? camera : player.Object, player.Object);
        var row = everything ? default : graph!.Visibility!.Row(_eyeLeaf);
        _visibility = everything ? null : graph!.Visibility;
        InSet = 0;
        for (var index = 1; index < WorldLimits.Objects; index++)
        {
            _wanted[index] = false;
            _current[index] = false;
            if (world[index] is not { IsDestroyed: false } obj || (obj.Core.Flags & ObjectFlags.NoUpdate) != 0)
            {
                continue;
            }

            if (everything || index == player!.Object || index == camera || index == ServerWorld.GameObjectIndex || graph!.Sees(row, index))
            {
                _lastSeen[index] = tick;
                _wanted[index] = true;
                _current[index] = true;
                InSet++;
            }
            else
            {
                _wanted[index] = mirror.Generations[index] == obj.Generation && tick - _lastSeen[index] < Delay;
            }
        }

        // What the client is to have pulls in its parents and what its copies need (ClientNeeds), and
        // theirs in turn.
        for (var index = 1; index < WorldLimits.Objects; index++)
        {
            if (_wanted[index])
            {
                _pending.Push(index);
            }
        }

        while (_pending.TryPop(out var index))
        {
            var obj = world[index]!;
            _needs.Clear();
            _needs.Add(obj.Core.Parent);
            obj.ClientNeeds(_needs);
            foreach (var need in _needs)
            {
                if (need > 0 && need < WorldLimits.Objects && !_wanted[need] && world[need] is { IsDestroyed: false } other && (other.Core.Flags & ObjectFlags.NoUpdate) == 0)
                {
                    _wanted[need] = true;
                    _lastSeen[need] = tick;
                    _pending.Push(need);
                }
            }
        }
    }

    // The leaf of the player's eye — its answer to 0x20 —, or the last one it was in; false before any.
    private bool Eye(ServerWorld world, WorldVisibility visibility, int player, int fallback)
    {
        var answer = new System.Runtime.CompilerServices.StrongBox<Matrix4x4>(world.WorldMatrix(player));
        if (world.Send(player, new ObjectMessage(ObjectMessages.GetWorldMatrix, Data: answer)) == 0 && player != fallback)
        { answer.Value = world.WorldMatrix(fallback); world.Send(fallback, new ObjectMessage(ObjectMessages.GetWorldMatrix, Data: answer)); }
        var leaf = visibility.LeafOf(answer.Value.Translation);
        if (leaf > 0)
        {
            _eyeLeaf = leaf;
        }

        return _eyeLeaf > 0;
    }
}
