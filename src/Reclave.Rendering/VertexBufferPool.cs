using Microsoft.Xna.Framework.Graphics;

namespace Reclave.Rendering;

/// <summary>
/// Dynamic vertex buffers a spline rebuild takes and gives back (archive issue #242): a brush is
/// rebuilt whenever the camera changes its levels, and a new buffer per batch each time was a
/// device object, its weak reference and a write the frame paid for. A rented buffer holds at least
/// the vertices asked for - a batch draws its own count from its start, the rest is unused.
/// </summary>
public sealed class VertexBufferPool(GraphicsDevice device) : IDisposable
{
    private readonly List<DynamicVertexBuffer> _spare = [];

    /// <summary>Buffers made so far (a rebuild that finds a spare one makes none).</summary>
    public int Created { get; private set; }

    /// <summary>Buffers waiting to be rented again.</summary>
    public int Spare => _spare.Count;

    /// <summary>The smallest spare buffer that holds <paramref name="vertices"/>, else a new one rounded up to a power of two.</summary>
    public DynamicVertexBuffer Rent(int vertices)
    {
        var best = Pick(_spare, vertices, static buffer => buffer.VertexCount);
        if (best >= 0)
        {
            var buffer = _spare[best];
            _spare.RemoveAt(best);
            return buffer;
        }

        Created++;
        return new DynamicVertexBuffer(device, LayerVertex.VertexDeclaration, Capacity(vertices), BufferUsage.WriteOnly);
    }

    /// <summary>A buffer for the next rent; one not of this pool is disposed.</summary>
    public void Return(VertexBuffer buffer)
    {
        if (buffer is DynamicVertexBuffer dynamic && !dynamic.IsDisposed && dynamic.VertexDeclaration == LayerVertex.VertexDeclaration)
        {
            _spare.Add(dynamic);
        }
        else
        {
            buffer.Dispose();
        }
    }

    /// <summary>The index of the smallest of <paramref name="spare"/> that holds <paramref name="vertices"/>, -1 for none.</summary>
    internal static int Pick<T>(IReadOnlyList<T> spare, int vertices, Func<T, int> capacity)
    {
        var best = -1;
        for (var i = 0; i < spare.Count; i++)
        {
            var holds = capacity(spare[i]);
            if (holds >= vertices && (best < 0 || holds < capacity(spare[best]))) { best = i; }
        }

        return best;
    }

    /// <summary>The vertices a new buffer holds: a power of two, at least 256.</summary>
    internal static int Capacity(int vertices) => (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(vertices, 256));

    public void Dispose()
    {
        foreach (var buffer in _spare) { buffer.Dispose(); }
        _spare.Clear();
    }
}
