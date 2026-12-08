using Microsoft.Xna.Framework;

namespace Reclave.Rendering;

/// <summary>Недостающие направления текстуры для bump-материалов; явный базис WaterTile сохраняется.</summary>
public static class SurfaceTangents
{
    public static void Fill(Span<LayerVertex> vertices)
    {
        for (var i = 0; i + 2 < vertices.Length; i += 3) Triangle(vertices, i, i + 1, i + 2);
    }

    public static void Fill(Span<LayerVertex> vertices, ReadOnlySpan<ushort> indices)
    {
        for (var i = 0; i + 2 < indices.Length; i += 3) Triangle(vertices, indices[i], indices[i + 1], indices[i + 2]);
    }

    public static void Fill(Span<LayerVertex> vertices, ReadOnlySpan<int> indices)
    {
        for (var i = 0; i + 2 < indices.Length; i += 3) Triangle(vertices, indices[i], indices[i + 1], indices[i + 2]);
    }

    private static bool HasBasis(in LayerVertex vertex) => vertex.Tangent.LengthSquared() > 1e-12f && vertex.Binormal.LengthSquared() > 1e-12f;

    private static void Triangle(Span<LayerVertex> vertices, int a, int b, int c)
    {
        if (HasBasis(vertices[a]) && HasBasis(vertices[b]) && HasBasis(vertices[c])) return;
        var p = vertices[b].Position - vertices[a].Position;
        var q = vertices[c].Position - vertices[a].Position;
        var u = vertices[b].Texel - vertices[a].Texel;
        var v = vertices[c].Texel - vertices[a].Texel;
        var determinant = u.X * v.Y - u.Y * v.X;
        if (Math.Abs(determinant) < 1e-12f) return;
        var binormal = (p * v.Y - q * u.Y) / determinant;
        var tangent = (q * u.X - p * v.X) / determinant;
        if (tangent.LengthSquared() < 1e-12f || binormal.LengthSquared() < 1e-12f) return;
        tangent.Normalize(); binormal.Normalize();
        Set(vertices, a, tangent, binormal); Set(vertices, b, tangent, binormal); Set(vertices, c, tangent, binormal);
    }

    private static void Set(Span<LayerVertex> vertices, int index, Vector3 tangent, Vector3 binormal)
    {
        var vertex = vertices[index];
        if (!HasBasis(vertex)) vertices[index] = new LayerVertex(vertex.Position, vertex.Normal, vertex.Texel, vertex.Lightmap,
            vertex.Color, vertex.Specular, tangent, binormal);
    }
}
