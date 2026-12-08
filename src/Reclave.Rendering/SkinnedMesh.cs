using Reclave.Formats.Models;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Numerics = System.Numerics;

namespace Reclave.Rendering;

/// <summary>
/// An .xmd drawn by a pose (analysis/formats/xmd.md, mesh deformation): one level's clusters, their
/// materials and index buffers, shared by every instance; an instance holds the vertices the CPU
/// skins into (Cluster_TransformBones, MXR.dll 10044200), as the engine does.
/// </summary>
public sealed class SkinnedModel : IDisposable
{
    private readonly List<IndexBuffer> _indices = [];

    private SkinnedModel(XmdModel model, XmdCluster[] clusters, SurfaceMaterial?[] materials, IndexBuffer?[] indices, float radius)
    {
        Model = model;
        Clusters = clusters;
        Materials = materials;
        Indices = indices;
        Radius = radius;
        _indices.AddRange(indices.OfType<IndexBuffer>());
    }

    public XmdModel Model { get; }

    public IReadOnlyList<XmdCluster> Clusters { get; }

    /// <summary>A cluster's material; null for one not drawn.</summary>
    public IReadOnlyList<SurfaceMaterial?> Materials { get; }

    public IReadOnlyList<IndexBuffer?> Indices { get; }

    /// <summary>Half the diagonal of the level's box: how far the model reaches from its origin.</summary>
    public float Radius { get; }

    public static SkinnedModel Build(GraphicsDevice device, XmdModel model, TextureCache textures, Texture2D white, MaterialStateCache states, SceneSettings? settings = null, int level = 0)
    {
        var mesh = model.Levels[level];
        var clusters = mesh.Clusters.ToArray();
        var materials = new SurfaceMaterial?[clusters.Length];
        var indices = new IndexBuffer?[clusters.Length];
        for (var i = 0; i < clusters.Length; i++)
        {
            var material = new SurfaceMaterial(XmdModel.DrawnSurface(model.Levels, level, clusters[i].Surface, name => textures.OriginalSize(name) is not null),
                textures, white, states, settings);
            if (material.Hidden || clusters[i].Indices.Length == 0)
            {
                continue;
            }

            var buffer = new IndexBuffer(device, IndexElementSize.SixteenBits, clusters[i].Indices.Length, BufferUsage.WriteOnly);
            buffer.SetData(clusters[i].Indices.Select(index => (ushort)index).ToArray());
            materials[i] = material;
            indices[i] = buffer;
        }

        var radius = Numerics.Vector3.Distance(mesh.BoundsMin, mesh.BoundsMax) / 2;
        return new SkinnedModel(model, clusters, materials, indices, radius);
    }

    /// <summary>Whether a pose of <paramref name="nodes"/> node matrices can skin it: no weight names a node beyond them, and a rigid cluster still needs node 0.</summary>
    public bool Fits(int nodes) => Fits(Clusters, nodes);

    internal static bool Fits(IReadOnlyList<XmdCluster> clusters, int nodes)
    {
        // A rigid cluster follows node 0, so a pose without matrices (a skeleton holding only
        // attach points, as weapons and props have) skins nothing; Skin would throw on it.
        if (nodes <= 0) { return clusters.Count == 0; }

        // ReviewV4 #242 (#151): asked on every skinned draw; plain loops - the LINQ
        // form made a closure and two iterators of every call.
        for (var c = 0; c < clusters.Count; c++)
        {
            if (clusters[c].BoneWeights is not { } weights)
            {
                continue;
            }

            for (var i = 0; i < weights.Nodes.Length; i++)
            {
                if (weights.Nodes[i] >= nodes)
                {
                    return false;
                }
            }
        }

        return true;
    }

    public SkinnedInstance CreateInstance(GraphicsDevice device) => new(this, device);

    public void Dispose()
    {
        foreach (var buffer in _indices)
        {
            buffer.Dispose();
        }

        _indices.Clear();
    }
}

/// <summary>
/// One drawing of a <see cref="SkinnedModel"/>: one dynamic vertex buffer for all its drawn clusters,
/// each batch's vertices from its <see cref="MeshBatch.BaseVertex"/> on, in world space, each
/// batch's box around its vertices of the last pose. <see cref="Skin"/> and <see cref="Place"/>
/// work on the CPU alone, so worker threads may pose instances, one thread an instance;
/// <see cref="Upload"/> hands the vertices to the GPU on the graphics device's thread, in one write
/// (archive issue #242: MonoGame 3.8.4 to 3.8.6.1 allocates on every SetData under NativeAOT, and a write
/// per cluster made a skinned model's upload a dozen of them a frame).
/// </summary>
public sealed class SkinnedInstance : IDisposable
{
    private readonly SkinnedModel _model;
    private readonly List<(int Cluster, ArraySegment<LayerVertex> Vertices)> _meshes = [];
    private readonly List<MeshBatch> _batches = [];
    private readonly BoundingBox[] _bounds;
    private readonly Numerics.Vector3[] _positions;
    private readonly Numerics.Vector3[] _normals;
    private readonly DynamicVertexBuffer? _buffer;
    // The clusters' vertices one after another, as the buffer holds them; each cluster is posed
    // straight into its part, which is also its batch's Source.
    private readonly LayerVertex[] _upload;
    private bool _uploaded = true;

    internal SkinnedInstance(SkinnedModel model, GraphicsDevice device)
    {
        _model = model;
        var largest = 0;
        var (offsets, total) = Layout(model);
        _upload = new LayerVertex[total];
        _buffer = total == 0 ? null : new DynamicVertexBuffer(device, LayerVertex.VertexDeclaration, total, BufferUsage.WriteOnly);
        for (var i = 0; i < model.Clusters.Count; i++)
        {
            largest = Math.Max(largest, model.Clusters[i].Positions.Length);
            if (offsets[i] < 0 || model.Materials[i] is not { } material || model.Indices[i] is not { } indices)
            {
                continue;
            }

            var cluster = model.Clusters[i];
            var source = new ArraySegment<LayerVertex>(_upload, offsets[i], cluster.Positions.Length);
            _meshes.Add((i, source));
            _batches.Add(new MeshBatch(material, -1, _buffer!, cluster.Triangles, default, Vector2.One, indices, source, offsets[i]));
        }

        _bounds = new BoundingBox[_meshes.Count];
        _positions = new Numerics.Vector3[largest];
        _normals = new Numerics.Vector3[largest];
    }

    public IReadOnlyList<MeshBatch> Batches => _batches;

    /// <summary>The model it draws.</summary>
    public SkinnedModel Model => _model;

    /// <summary>The box around the vertices of the last <see cref="Skin"/> or <see cref="Place"/>.</summary>
    public BoundingBox Bounds
    {
        get
        {
            if (_bounds.Length == 0)
            {
                return default;
            }

            var box = _bounds[0];
            for (var k = 1; k < _bounds.Length; k++)
            {
                box = BoundingBox.CreateMerged(box, _bounds[k]);
            }

            return box;
        }
    }

    /// <summary>
    /// The vertices by the node matrices of a pose (bind pose to world), lit by
    /// <paramref name="light"/>; drawn after <see cref="Upload"/>.
    /// </summary>
    public void Skin(ReadOnlySpan<Numerics.Matrix4x4> matrices, Color light)
    {
        for (var k = 0; k < _meshes.Count; k++)
        {
            var cluster = _model.Clusters[_meshes[k].Cluster];
            Skinning.Transform(cluster, matrices, _positions, _normals);
            Write(k, cluster, light);
        }

        _uploaded = false;
    }

    /// <summary>The vertices of a rigid model at a matrix; drawn after <see cref="Upload"/>.</summary>
    public void Place(in Numerics.Matrix4x4 matrix, Color light)
    {
        for (var k = 0; k < _meshes.Count; k++)
        {
            var cluster = _model.Clusters[_meshes[k].Cluster];
            for (var v = 0; v < cluster.Positions.Length; v++)
            {
                _positions[v] = Numerics.Vector3.Transform(cluster.Positions[v], matrix);
                _normals[v] = Numerics.Vector3.TransformNormal(cluster.Normals[v], matrix);
            }

            Write(k, cluster, light);
        }

        _uploaded = false;
    }

    /// <summary>
    /// Writes the vertices of the last <see cref="Skin"/> or <see cref="Place"/> into the vertex
    /// buffer, all clusters in one write, and puts each batch's box around them; nothing when they
    /// are there already.
    /// </summary>
    public void Upload()
    {
        if (_uploaded)
        {
            return;
        }

        for (var k = 0; k < _meshes.Count; k++)
        {
            _batches[k] = _batches[k] with { Bounds = _bounds[k] };
        }

        _buffer?.SetData(_upload, 0, _upload.Length, SetDataOptions.Discard);
        _uploaded = true;
    }

    /// <summary>
    /// Where each drawn cluster's vertices start in the instance's buffer, -1 for one not drawn,
    /// and how many vertices the buffer holds.
    /// </summary>
    internal static (int[] Offsets, int Total) Layout(SkinnedModel model) => Layout(model.Clusters, i => model.Materials[i] is not null && model.Indices[i] is not null);

    internal static (int[] Offsets, int Total) Layout(IReadOnlyList<XmdCluster> clusters, Func<int, bool> drawn)
    {
        var offsets = new int[clusters.Count];
        var total = 0;
        for (var i = 0; i < clusters.Count; i++)
        {
            offsets[i] = drawn(i) ? total : -1;
            if (offsets[i] >= 0) { total += clusters[i].Positions.Length; }
        }

        return (offsets, total);
    }

    public void Dispose()
    {
        _buffer?.Dispose();
        _batches.Clear();
        _meshes.Clear();
    }

    private void Write(int k, XmdCluster cluster, Color light)
    {
        var vertices = _meshes[k].Vertices.AsSpan();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var v = 0; v < vertices.Length; v++)
        {
            var p = new Vector3(_positions[v].X, _positions[v].Y, _positions[v].Z);
            var n = _normals[v];
            var uv = cluster.TextureCoordinates[v];
            vertices[v] = new LayerVertex(p, new Vector3(n.X, n.Y, n.Z), new Vector2(uv.X, uv.Y), Vector2.Zero, light);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }

        if (_batches[k].Material.NeedsTangents) SurfaceTangents.Fill(vertices, cluster.Indices);
        _bounds[k] = new BoundingBox(min, max);
    }
}
