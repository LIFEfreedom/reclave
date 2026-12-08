using Reclave.Formats.Models;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Reclave.Rendering;

/// <summary>
/// An .xmd model in its own space (analysis/formats/xmd.md): one level of detail, the first vertex
/// frame, one batch per surface; the vertices are white, so an instance's light is its tint.
/// Skeletons are not applied: a model at rest.
/// </summary>
public sealed class ModelMesh : IDisposable
{
    private readonly List<MeshBatch> _batches;

    private ModelMesh(List<MeshBatch> batches, BoundingSphere bounds)
    {
        _batches = batches;
        Bounds = bounds;
    }

    public IReadOnlyList<MeshBatch> Batches => _batches;

    /// <summary>Encloses every vertex, in model space.</summary>
    public BoundingSphere Bounds { get; }

    public static ModelMesh Build(GraphicsDevice device, XmdModel model, TextureCache textures, Texture2D white, MaterialStateCache states, SceneSettings? settings = null, int level = 0)
    {
        var mesh = model.Levels[level];
        var groups = new Dictionary<int, (SurfaceMaterial Material, List<LayerVertex> Vertices)>();
        foreach (var cluster in mesh.Clusters)
        {
            if (!groups.TryGetValue(cluster.Surface, out var group))
            {
                var surface = XmdModel.DrawnSurface(model.Levels, level, cluster.Surface, name => textures.OriginalSize(name) is not null);
                group = (new SurfaceMaterial(surface, textures, white, states, settings), []);
                groups[cluster.Surface] = group;
            }

            if (group.Material.Hidden)
            {
                continue;
            }

            foreach (var index in cluster.Indices)
            {
                var p = cluster.Positions[index];
                var n = cluster.Normals[index];
                var uv = cluster.TextureCoordinates[index];
                group.Vertices.Add(new LayerVertex(new Vector3(p.X, p.Y, p.Z), new Vector3(n.X, n.Y, n.Z), new Vector2(uv.X, uv.Y), Vector2.Zero, Color.White));
            }
        }

        var batches = new List<MeshBatch>();
        var points = new List<Vector3>();
        foreach (var (material, vertices) in groups.Values)
        {
            if (vertices.Count < 3)
            {
                continue;
            }

            var buffer = new VertexBuffer(device, LayerVertex.VertexDeclaration, vertices.Count, BufferUsage.WriteOnly);
            var source = vertices.ToArray();
            if (material.NeedsTangents) SurfaceTangents.Fill(source);
            buffer.SetData(source);
            var bounds = BoundingBox.CreateFromPoints(vertices.Select(vertex => vertex.Position));
            batches.Add(new MeshBatch(material, -1, buffer, vertices.Count / 3, bounds, Vector2.One, Source: new ArraySegment<LayerVertex>(source)));
            points.Add(bounds.Min);
            points.Add(bounds.Max);
        }

        return new ModelMesh(batches, points.Count > 0 ? BoundingSphere.CreateFromPoints(points) : new BoundingSphere(Vector3.Zero, 0));
    }

    public void Dispose()
    {
        foreach (var batch in _batches)
        {
            batch.Vertices.Dispose();
        }

        _batches.Clear();
    }
}
