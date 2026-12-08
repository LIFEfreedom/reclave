using Reclave.Engine.Server.Navigation;

namespace Reclave.Game.Server.Navigation;

/// <summary>Держатели мест и живые запросы одного серверного мира.</summary>
public sealed class PathfindingWorld
{
    private readonly Dictionary<int, PathRequest> _requests = [];
    public PathfindingWorld(NavigationWorld navigation)
    {
        Navigation = navigation;
        GridPlaces = new SearchPlaces(user => Lost(user, false));
        GraphPlaces = new SearchPlaces(user => Lost(user, true));
    }
    public NavigationWorld Navigation { get; }
    public SearchPlaces GridPlaces { get; }
    public SearchPlaces GraphPlaces { get; }
    internal void Register(PathRequest request)
    {
        if (_requests.TryGetValue(request.Owner, out var old)) { old.Dispose(); }
        _requests[request.Owner] = request;
    }
    internal void Unregister(PathRequest request)
    {
        if (_requests.GetValueOrDefault(request.Owner) != request) { return; }
        _requests.Remove(request.Owner);
        // Ленивый участок может принадлежать PathFollow, а не полям запроса.
        for (var i = 1; i <= 2; i++)
        { if (Navigation.GridUser(i) == request.Owner) { Navigation.ReleaseGrid(i, Navigation.Tick); } }
        for (var i = 0; i < 2; i++)
        { if (Navigation.Graph?.User(i) == request.Owner) { Navigation.Graph.Release(i, Navigation.Tick); } }
    }
    private void Lost(int user, bool graph)
    { _requests.GetValueOrDefault(user)?.PlaceLost(graph); }
    public void CollectGrid()
    {
        for (var i = 1; i <= 2; i++)
        { if (!GridPlaces.Contains(Navigation.GridUser(i))) { Navigation.ReleaseGrid(i, -1); } }
    }
    public void CollectGraph()
    {
        if (Navigation.Graph is not { } graph) { return; }
        for (var i = 0; i < 2; i++)
        { if (!GraphPlaces.Contains(graph.User(i))) { graph.Release(i, -1); } }
    }
}

/// <summary>Два места: отзыв у слабейшего и подтверждение новым владельцем в следующем такте.</summary>
public sealed class SearchPlaces(Action<int> evict)
{
    private readonly Holder[] _holders = new Holder[2];
    private readonly record struct Holder(int User, byte Priority, bool Waiting, int Tick);
    public bool Contains(int user) => user != 0 && _holders.Any(h => h.User == user && !h.Waiting);
    internal void WriteDiagnostics(BinaryWriter writer)
    {
        foreach (var holder in _holders)
        { writer.Write(holder.User); writer.Write(holder.Priority); writer.Write(holder.Waiting); writer.Write(holder.Tick); }
    }
    public bool Request(int user, byte priority, int tick)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(user);
        for (var i = 0; i < _holders.Length; i++)
        {
            var h = _holders[i];
            if (h.User != user) { continue; }
            if (h.Waiting && h.Tick != tick) { _holders[i] = new(user, priority, false, -1); return true; }
            if (!h.Waiting) { _holders[i] = new(user, priority, true, tick); }
            return false;
        }
        for (var i = 0; i < _holders.Length; i++)
        {
            if (_holders[i].User == 0) { _holders[i] = new(user, priority, false, tick); return true; }
        }
        var weakest = -1; var min = 255;
        for (var i = 0; i < _holders.Length; i++)
        { if (_holders[i].Priority < min) { min = _holders[i].Priority; weakest = i; } }
        if (weakest < 0 || min >= priority) { return false; }
        evict(_holders[weakest].User);
        _holders[weakest] = new(user, priority, true, tick);
        return false;
    }
    public void Release(int user, int tick)
    {
        for (var i = 0; i < _holders.Length; i++)
        { if (_holders[i].User == user) { _holders[i] = new(0, 0, false, tick); } }
    }
}
