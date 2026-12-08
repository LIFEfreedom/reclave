using Microsoft.Xna.Framework.Graphics;

namespace Reclave.Rendering;

/// <summary>
/// The device side of <see cref="DynamicGeometry"/>: one dynamic vertex buffer and one 16-bit index
/// buffer used as rings. A frame's geometry is written once, after what the frames before wrote
/// (no-overwrite), and the ring starts again from 0 with a discard when it would not fit. The buffers
/// grow — the only allocation — when a frame needs more than they hold.
/// </summary>
public sealed class DynamicBuffers(GraphicsDevice device) : IDisposable
{
    private DynamicVertexBuffer? _vertices;
    private DynamicIndexBuffer? _indices;
    private int _vertexCursor;
    private int _indexCursor;

    /// <summary>
    /// Writes the geometry to the device and gives where its vertex 0 and index 0 landed; false when
    /// there is nothing to draw.
    /// </summary>
    public bool Upload(DynamicGeometry geometry, out DynamicVertexBuffer vertices, out DynamicIndexBuffer indices, out int baseVertex, out int baseIndex)
    {
        var vertexCount = geometry.VertexCount;
        var indexCount = geometry.IndexCount;
        if (vertexCount == 0 || indexCount == 0)
        {
            vertices = null!;
            indices = null!;
            baseVertex = baseIndex = 0;
            return false;
        }

        if (_vertices is null || _vertices.VertexCount < vertexCount)
        {
            _vertices?.Dispose();
            _vertices = new DynamicVertexBuffer(device, LayerVertex.VertexDeclaration, Capacity(vertexCount, 16384), BufferUsage.WriteOnly);
            _vertexCursor = _vertices.VertexCount;
        }

        if (_indices is null || _indices.IndexCount < indexCount)
        {
            _indices?.Dispose();
            _indices = new DynamicIndexBuffer(device, IndexElementSize.SixteenBits, Capacity(indexCount, 49152), BufferUsage.WriteOnly);
            _indexCursor = _indices.IndexCount;
        }

        var vertexOptions = SetDataOptions.NoOverwrite;
        if (_vertexCursor + vertexCount > _vertices.VertexCount)
        {
            _vertexCursor = 0;
            vertexOptions = SetDataOptions.Discard;
        }

        var indexOptions = SetDataOptions.NoOverwrite;
        if (_indexCursor + indexCount > _indices.IndexCount)
        {
            _indexCursor = 0;
            indexOptions = SetDataOptions.Discard;
        }

        // SetData wants arrays; the builder's own are read without a copy.
        _vertices.SetData(_vertexCursor * LayerVertex.Size, geometry.VertexArray, 0, vertexCount, LayerVertex.Size, vertexOptions);
        _indices.SetData(_indexCursor * sizeof(ushort), geometry.IndexArray, 0, indexCount, indexOptions);
        vertices = _vertices;
        indices = _indices;
        baseVertex = _vertexCursor;
        baseIndex = _indexCursor;
        _vertexCursor += vertexCount;
        _indexCursor += indexCount;
        return true;
    }

    public void Dispose()
    {
        _vertices?.Dispose();
        _indices?.Dispose();
        _vertices = null; _indices = null;
        _vertexCursor = _indexCursor = 0;
    }

    private static int Capacity(int needed, int least)
    {
        var capacity = least;
        while (capacity < needed)
        {
            capacity *= 2;
        }

        return capacity;
    }
}
