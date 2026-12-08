namespace Reclave.Engine.Server.Navigation;

/// <summary>Исходная двоичная куча: при равенстве детей выбирается левый.</summary>
internal sealed class NavigationHeap(int capacity, Func<int, int> score)
{
    private readonly int[] _items = new int[capacity + 1];
    public int Count { get; private set; }
    public void Clear() => Count = 0;
    public void Push(int node)
    {
        if (Count == capacity) { throw new InvalidOperationException("Переполнение кучи навигации."); }
        var i = ++Count;
        var key = score(node);
        while (i > 1 && score(_items[i >> 1]) > key)
        { _items[i] = _items[i >> 1]; i >>= 1; }
        _items[i] = node;
    }
    public int Pop()
    {
        if (Count == 0) { return -1; }
        var top = _items[1]; var last = _items[Count--]; var key = score(last); var i = 1;
        while (i * 2 <= Count)
        {
            var child = i * 2;
            if (child != Count && score(_items[child + 1]) < score(_items[child])) { child++; }
            if (key <= score(_items[child])) { break; }
            _items[i] = _items[child]; i = child;
        }
        _items[i] = last;
        return top;
    }
}
