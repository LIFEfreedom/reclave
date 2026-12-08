using System.Collections;

namespace Reclave.Engine.Client;

/// <summary>
/// The objects of a slot array that are there now, in the order of their slots, from slot
/// <c>first</c> on. A <c>foreach</c> takes the struct enumerator and allocates nothing: the HUD,
/// the camera and the subtitles walk <see cref="ClientWorld.Objects"/> every frame, and an iterator
/// was an allocation each time (ReviewV4 #242). LINQ still sees an <see cref="IEnumerable{T}"/>.
/// Like the iterator it replaces, it reads the slots as it goes.
/// </summary>
public readonly record struct ClientObjectSet : IEnumerable<ClientObject>
{
    private readonly ClientObject?[] _slots;
    private readonly int _first;

    internal ClientObjectSet(ClientObject?[] slots, int first)
    {
        _slots = slots;
        _first = first;
    }

    public Enumerator GetEnumerator() => new(_slots, _first);

    IEnumerator<ClientObject> IEnumerable<ClientObject>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator : IEnumerator<ClientObject>
    {
        private readonly ClientObject?[] _slots;
        private readonly int _first;
        private int _index;

        internal Enumerator(ClientObject?[] slots, int first)
        {
            _slots = slots;
            _first = first;
            _index = first - 1;
            Current = null!;
        }

        public ClientObject Current { get; private set; }

        readonly object IEnumerator.Current => Current;

        public bool MoveNext()
        {
            while (++_index < _slots.Length)
            {
                if (_slots[_index] is { } obj)
                {
                    Current = obj;
                    return true;
                }
            }

            _index = _slots.Length;
            Current = null!;
            return false;
        }

        public void Reset()
        {
            _index = _first - 1;
            Current = null!;
        }

        public readonly void Dispose()
        {
        }
    }
}
