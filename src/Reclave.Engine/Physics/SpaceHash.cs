namespace Reclave.Engine.Physics;

/// <summary>
/// Where objects are in the plane (CWO_SpaceEnum, GameWorld.dll 100A69A0; analysis/engine/physics.md
/// §Хэш и привязка): a grid of 64×64 cells of 128 units for objects less than 129 across in X and
/// Y, one of 32×32 cells of 512 for those up to 512, and a list of the larger ones. Height does not
/// count, and a grid repeats every 8 192 and 16 384 units. A query gives every object whose cells
/// the box touches, once; the caller compares boxes and masks.
/// </summary>
internal sealed class SpaceHash
{
    private const float SmallLimit = 129;
    private const float LargeLimit = 512;

    private readonly Grid _small = new(7, 64);
    private readonly Grid _large = new(9, 32);
    private readonly List<int> _huge = [];
    private readonly byte[] _levels = new byte[WorldLimits.Objects];
    private readonly Box3[] _boxes = new Box3[WorldLimits.Objects];
    private readonly int[] _stamps = new int[WorldLimits.Objects];
    private int _stamp;

    public void Clear()
    {
        _small.Clear();
        _large.Clear();
        _huge.Clear();
        Array.Clear(_levels);
        Array.Clear(_stamps);
        _stamp = 0;
    }

    public void Insert(int index, in Box3 box)
    {
        Remove(index);
        var size = MathF.Max(box.Max.X - box.Min.X, box.Max.Y - box.Min.Y);
        if (size < SmallLimit)
        {
            _small.Add(index, box);
            _levels[index] = 1;
        }
        else if (size <= LargeLimit)
        {
            _large.Add(index, box);
            _levels[index] = 2;
        }
        else
        {
            _huge.Add(index);
            _levels[index] = 3;
        }

        _boxes[index] = box;
    }

    public void Remove(int index)
    {
        switch (_levels[index])
        {
            case 1:
                _small.Remove(index, _boxes[index]);
                break;
            case 2:
                _large.Remove(index, _boxes[index]);
                break;
            case 3:
                _huge.Remove(index);
                break;
        }

        _levels[index] = 0;
    }

    /// <summary>Adds to <paramref name="result"/> every object in the cells the box touches, once each.</summary>
    public void Query(in Box3 box, List<int> result)
    {
        if (++_stamp == int.MaxValue)
        {
            Array.Clear(_stamps);
            _stamp = 1;
        }

        foreach (var index in _huge)
        {
            Take(index, result);
        }

        _small.Collect(box, this, result);
        _large.Collect(box, this, result);
    }

    private void Take(int index, List<int> result)
    {
        if (_stamps[index] != _stamp)
        {
            _stamps[index] = _stamp;
            result.Add(index);
        }
    }

    // One grid; a cell is (coordinate >> shift) & (size − 1).
    private sealed class Grid(int shift, int size)
    {
        private readonly List<int>[] _cells = [.. Enumerable.Range(0, size * size).Select(_ => new List<int>())];

        public void Clear()
        {
            foreach (var cell in _cells)
            {
                cell.Clear();
            }
        }

        public void Add(int index, in Box3 box)
        {
            Range(box.Min.X, box.Max.X, out var x0, out var xs);
            Range(box.Min.Y, box.Max.Y, out var y0, out var ys);
            for (var y = 0; y < ys; y++)
            {
                for (var x = 0; x < xs; x++)
                {
                    _cells[Cell(x0 + x, y0 + y)].Add(index);
                }
            }
        }

        public void Remove(int index, in Box3 box)
        {
            Range(box.Min.X, box.Max.X, out var x0, out var xs);
            Range(box.Min.Y, box.Max.Y, out var y0, out var ys);
            for (var y = 0; y < ys; y++)
            {
                for (var x = 0; x < xs; x++)
                {
                    _cells[Cell(x0 + x, y0 + y)].Remove(index);
                }
            }
        }

        public void Collect(in Box3 box, SpaceHash hash, List<int> result)
        {
            Range(box.Min.X, box.Max.X, out var x0, out var xs);
            Range(box.Min.Y, box.Max.Y, out var y0, out var ys);
            for (var y = 0; y < ys; y++)
            {
                for (var x = 0; x < xs; x++)
                {
                    foreach (var index in _cells[Cell(x0 + x, y0 + y)])
                    {
                        hash.Take(index, result);
                    }
                }
            }
        }

        private int Cell(int x, int y) => (x & (size - 1)) + ((y & (size - 1)) * size);

        // The cells from min to max along one axis; a span of the whole grid or more — every cell.
        private void Range(float min, float max, out int first, out int count)
        {
            var cellSize = (float)(1 << shift);
            if (!float.IsFinite(min) || !float.IsFinite(max) || max - min >= cellSize * (size - 1) || MathF.Abs(min) > 1e9f || MathF.Abs(max) > 1e9f)
            {
                first = 0;
                count = size;
                return;
            }

            first = (int)MathF.Floor(min) >> shift;
            count = Math.Min(((int)MathF.Floor(max) >> shift) - first + 1, size);
        }
    }
}
