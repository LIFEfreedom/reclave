using Microsoft.Xna.Framework;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

public sealed class SurfaceTangentsTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void TextureDirectionsFollowMirroredCoordinates(int direction)
    {
        LayerVertex[] vertices = [Vertex(0, 0, 0, 0), Vertex(2, 0, 0, direction), Vertex(0, 2, 1, 0)];
        SurfaceTangents.Fill(vertices);
        Assert.All(vertices, vertex =>
        {
            Assert.Equal(Vector3.UnitY, vertex.Binormal);
            Assert.Equal(direction * Vector3.UnitX, vertex.Tangent);
        });
    }

    [Fact]
    public void SharedIndexedVerticesReceiveDirectionsAndKeepTheirOtherAttributes()
    {
        LayerVertex[] vertices = [Vertex(0, 0, 0, 0), Vertex(2, 0, 1, 0), Vertex(0, 2, 0, 1), Vertex(2, 2, 1, 1)];
        var source = (LayerVertex[])vertices.Clone();
        SurfaceTangents.Fill(vertices, new ushort[] { 0, 1, 2, 1, 3, 2 });
        for (var i = 0; i < vertices.Length; i++)
        {
            Assert.Equal(Vector3.UnitX, vertices[i].Binormal);
            Assert.Equal(Vector3.UnitY, vertices[i].Tangent);
            Assert.Equal(source[i].Position, vertices[i].Position);
            Assert.Equal(source[i].Texel, vertices[i].Texel);
            Assert.Equal(source[i].Color, vertices[i].Color);
        }
    }

    [Fact]
    public void SuppliedWaterBasisIsPreservedEvenWhenItDiffersFromTriangleEdges()
    {
        LayerVertex V(float x, float y) => new(new Vector3(x, y, 0), Vector3.UnitZ, new Vector2(x, y), default,
            Color.White, tangent: Vector3.UnitX, binormal: -Vector3.UnitY);
        LayerVertex[] vertices = [V(0, 0), V(1, 0), V(0, 1)];
        var expected = (LayerVertex[])vertices.Clone();
        SurfaceTangents.Fill(vertices, new int[] { 0, 1, 2 });
        Assert.Equal(expected, vertices);
    }

    [Fact]
    public void ConstantTextureCoordinatesLeaveFiniteVerticesUnchanged()
    {
        LayerVertex[] vertices = [Vertex(0, 0, 0, 0), Vertex(2, 0, 0, 0), Vertex(0, 2, 0, 0)];
        var expected = (LayerVertex[])vertices.Clone();
        SurfaceTangents.Fill(vertices);
        Assert.Equal(expected, vertices);
    }

    private static LayerVertex Vertex(float x, float y, float u, float v) =>
        new(new Vector3(x, y, 0), Vector3.UnitZ, new Vector2(u, v), Vector2.One, Color.Red, Color.Blue);
}
