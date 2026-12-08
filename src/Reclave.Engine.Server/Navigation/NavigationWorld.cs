using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Formats.Navigation;
using Reclave.Formats.Surfaces;

namespace Reclave.Engine.Server.Navigation;

/// <summary>Кэш на 64 распакованных тайла и экземпляры поиска, принадлежащие одному миру.</summary>
public sealed class NavigationWorld
{
    private readonly NavigationGrid _grid;
    private readonly Action<NavCell, byte[]>? _bake;
    private readonly Dictionary<NavCell, (byte[] Values, long Time)> _cache = [];
    private readonly GridSearch[] _searches;
    private readonly bool[] _busy = new bool[2];
    private readonly int[] _users = new int[2];
    private readonly int[] _released = [-1, -1];
    private long _time;

    public NavigationWorld(NavigationGrid grid, NavigationGraph? graph = null, Action<NavCell, byte[]>? bake = null)
    {
        _grid = grid; _bake = bake;
        Queries = new GridQueries(grid.Size, grid.Origin, Value);
        _searches = [new GridSearch(Queries), new GridSearch(Queries)];
        Graph = graph is null ? null : new GraphSearch(graph, grid.Size);
    }
    public GridQueries Queries { get; }
    public GraphSearch? Graph { get; }
    public int CachedTiles => _cache.Count;
    public int Tick { get; set; } = 1;
    public long GridExpansions { get; private set; }

    public static NavigationWorld? Create(ServerWorld world)
    {
        var file = world.Files.GetWorld(world.WorldName);
        return file?.NavigationGrid is { } grid
            ? new NavigationWorld(grid, file.NavigationGraph, (tile, values) => Bake(world, grid, tile, values)) { Tick = world.Tick } : null;
    }
    private byte Value(NavCell c)
    {
        var tile = new NavCell(c.X >> 4, c.Y >> 4, c.Z >> 4);
        if (!_cache.TryGetValue(tile, out var cached))
        {
            if (_cache.Count == 64)
            {
                var oldest = _cache.MinBy(entry => entry.Value.Time).Key;
                _cache.Remove(oldest);
            }
            var values = _grid.DecodeTile(_grid.TileIndex(tile));
            _bake?.Invoke(tile, values);
            cached = (values, 0);
        }
        _cache[tile] = (cached.Values, ++_time);
        return cached.Values[(c.X & 15) + 16 * ((c.Y & 15) + 16 * (c.Z & 15))];
    }
    public void Invalidate(in Box3 box)
    {
        // Быстрый ответ 3×3×4 зависит и от соседних ячеек, в том числе трёх слоёв сверху.
        var min = (box.Min - new Vector3(8, 8, 24) - _grid.Origin) / 128;
        var max = (box.Max + new Vector3(8, 8, 0) - _grid.Origin) / 128;
        foreach (var tile in _cache.Keys.ToArray())
        {
            if (tile.X >= Math.Floor(min.X) && tile.X <= Math.Floor(max.X)
                && tile.Y >= Math.Floor(min.Y) && tile.Y <= Math.Floor(max.Y)
                && tile.Z >= Math.Floor(min.Z) && tile.Z <= Math.Floor(max.Z)) { _cache.Remove(tile); }
        }
    }
    private static void Bake(ServerWorld world, NavigationGrid grid, NavCell tile, byte[] values)
    {
        var min = grid.Origin + new Vector3(tile.X * 128, tile.Y * 128, tile.Z * 128);
        var bounds = new Box3(min, min + new Vector3(128));
        var selection = world.Physics.PushEmptySelection();
        try
        {
            var fastBounds = new Box3(bounds.Min - new Vector3(8, 8, 0), bounds.Max + new Vector3(8, 8, 24));
            world.Physics.SelectBox(selection, fastBounds, CollisionFlags.Navigation);
            var cleared = false;
            foreach (var index in world.Physics.GetSelection(selection))
            {
                var obj = world[index];
                if (obj is null || (obj.Core.Collision & (CollisionFlags.World | CollisionFlags.Trigger)) != 0
                    || obj.Core.Physics.Primitive != PrimitiveType.Model) { continue; }
                if (!cleared)
                { for (var i = 0; i < values.Length; i++) { values[i] &= unchecked((byte)~2); } cleared = true; }
                Cube(index, 0, 0, 0, 16);
            }
        }
        finally { world.Physics.PopSelection(); }
        void Cube(int index, int x, int y, int z, int side)
        {
            var cubeMin = min + new Vector3(x * 8, y * 8, z * 8);
            var flags = world.Physics.NavigationMediumFlags(index, new Box3(cubeMin, cubeMin + new Vector3(side * 8)));
            if ((flags & (MediumFlags.Solid | MediumFlags.PhysSolid | MediumFlags.PlayerSolid)) == 0) { return; }
            if ((flags & MediumFlags.Air) != 0 && side > 1)
            {
                var h = side / 2;
                for (var dz = 0; dz <= h; dz += h)
                for (var dy = 0; dy <= h; dy += h)
                for (var dx = 0; dx <= h; dx += h)
                { Cube(index, x + dx, y + dy, z + dz, h); }
                return;
            }
            // GW:10081DE0: a single cell with any solid in it is solid, air or not - a railing thinner
            // than a cell (the Mines_Of_Ungard lift cage) is still a wall for the paths.
            for (var iz = z; iz < z + side; iz++)
            for (var iy = y; iy < y + side; iy++)
            for (var ix = x; ix < x + side; ix++) { values[ix + 16 * (iy + 16 * iz)] = 0; }
        }
    }
    public int StartGrid(Vector3 from, Vector3 to, NavBody body, int user = 0, int id = -1)
    {
        for (var i = 0; i < 2; i++)
        {
            if (_busy[i] || (id != -1 && _released[i] != -1 && _released[i] == id)) { continue; }
            _busy[i] = true; _users[i] = user; _searches[i].Start(from, to, body); return i + 1;
        }
        return 0;
    }
    public int StepGrid(int index, ref int budget, int maxTotal = -1)
    {
        if (index is < 1 or > 2) { return 8; }
        if (!_busy[index - 1]) { return 9; }
        var search = _searches[index - 1]; var before = search.Expanded;
        var code = search.Step(ref budget, maxTotal); GridExpansions += search.Expanded - before; return code;
    }
    public NavPath GridResult(int index, bool partial = false) => index is >= 1 and <= 2 && _busy[index - 1]
        ? _searches[index - 1].Result(partial) : NavPath.Empty;
    public void ReleaseGrid(int index, int id)
    { if (index is >= 1 and <= 2) { _busy[index - 1] = false; _released[index - 1] = id; _users[index - 1] = 0; } }
    public int GridUser(int index) => index is >= 1 and <= 2 && _busy[index - 1] ? _users[index - 1] : 0;
    public IReadOnlyList<NavSearchNode> GridNodes(int index) => _searches[index - 1].Nodes;
}
