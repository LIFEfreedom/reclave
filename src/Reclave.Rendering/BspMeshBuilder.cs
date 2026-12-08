using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Numerics = System.Numerics;

namespace Reclave.Rendering;

/// <summary>
/// Triangles that share a surface and a lightmap page (-1: none). Vertex texel coordinates times
/// <see cref="TexelScale"/> give texture UVs (models store UVs directly: 1). With
/// <see cref="Indices"/> the triangles are indexed (characters: shared indices, vertices rewritten
/// every frame); the batch owns its vertices, not the indices. A skinned model's batches share one
/// buffer, each from its <see cref="BaseVertex"/> on (archive issue #242).
/// Source сохраняет исходный VB для Wave; деформация не накапливается между проходами/кадрами.
/// </summary>
// ReviewV2 №151: структура — `with` в SkinnedMesh.Upload/BuildCulledFlat копирует, а не аллоцирует.
public readonly record struct MeshBatch(SurfaceMaterial Material, int Page, VertexBuffer Vertices, int Triangles, BoundingBox Bounds, Vector2 TexelScale, IndexBuffer? Indices = null, ArraySegment<LayerVertex>? Source = null, int BaseVertex = 0);

/// <summary>Диапазон вершин одной грани внутри группы (материал, страница): Cull выбирает видимые диапазоны без пересборки.</summary>
public readonly record struct FlatFaceRange(int Face, int StartVertex, int VertexCount);

/// <summary>Индексы видимых диапазонов: подряд идущие вершины тех же фанов, что пересобирал Cull; чистая функция для тестов.</summary>
public static class FlatIndexSelector
{
    /// <summary>ReviewV4 #243 (#150): an index buffer is (re)created only when the visible
    /// set outgrows it - a visibility change without growth reuses the buffer, so the
    /// rebuilt counter counts growth, not frames.</summary>
    public static bool NeedsNewBuffer(int existingCount, int needed) => existingCount < needed;
    /// <summary>ReviewV6 #279 (R6-1): adaptive spline levels are quantized to quarter
    /// steps before the tessellation reads them. Two brushes sharing an edge then
    /// tessellate it identically whenever their raw levels fall in the same quantum -
    /// the old 0.25 deadband let the segment counts and points drift apart inside it.
    /// ReviewV7 R7-8: the rounding is to nearest, so it also rounds down (1.3 -> 1.25)
    /// and a side may get one segment fewer than the engine's own count; accepted -
    /// the shared-edge invariant, not the exact count, is what keeps cracks away.</summary>
    public static void QuantizeSplineLevels(Span<float> levels)
    {
        for (var i = 0; i < levels.Length; i++) { levels[i] = MathF.Round(levels[i] * 4f) / 4f; }
    }

    /// <summary>ReviewV7 R7-1: one shared edge's settled level, with hysteresis. The
    /// candidate is the quantized raw level; the settled level follows it only once
    /// the raw level has crossed the quantum boundary by a margin (3/16 up or down),
    /// so a camera jittering across the boundary (4.124 against 4.126) does not rebuild
    /// the brush every frame. The state is per shared edge, never per brush - two
    /// sharers settle identically and the R6-1 crack cannot come back.</summary>
    public static float SettleSplineLevel(float settled, bool initialized, float raw)
    {
        var candidate = MathF.Round(raw * 4f) / 4f;
        if (!initialized || candidate == settled) { return candidate; }
        if (candidate > settled) { return raw >= settled + 0.1875f ? candidate : settled; }
        return raw <= settled - 0.1875f ? candidate : settled;
    }

    /// <summary>Whether the built batch still matches the (quantized) levels: any change
    /// rebuilds, and no change means literally the same tessellation input.</summary>
    public static bool SplineLevelsSettled(ReadOnlySpan<float> built, ReadOnlySpan<float> next)
    {
        if (built.Length != next.Length) { return false; }
        for (var i = 0; i < built.Length; i++)
        {
            if (built[i] != next[i]) { return false; }
        }

        return true;
    }

    /// <summary>ReviewV7 R7-1/R7-2 + ReviewV6 #279: the canonical key of a spline
    /// edge - its endpoints in a fixed order, so the same edge written either way
    /// round by two brushes lands in one group.</summary>
    public static (Numerics.Vector3, Numerics.Vector3) CanonicalEdge(Numerics.Vector3 a, Numerics.Vector3 z)
    {
        if (a.X > z.X || a.X == z.X && (a.Y > z.Y || a.Y == z.Y && a.Z > z.Z)) { (a, z) = (z, a); }
        return (a, z);
    }

    /// <summary>ReviewV6 #279: shared edges resolve once per frame - the raw maximum
    /// of the sharers, adaptive if any sharer is, settled with hysteresis - and the
    /// settled level is written back into every sharer's level array, so all of
    /// them tessellate the common edge from the same input. The scratch and state
    /// arrays are the caller's (per drawing), so the frame allocates nothing.</summary>
    public static void ResolveSharedLevels(
        IReadOnlyList<float[]> nextLevels, IReadOnlyList<int[]> edgeGroups, ReadOnlySpan<bool> brushAdaptive,
        Span<float> settled, Span<bool> settledInit, Span<float> groupRaw, Span<bool> groupAdaptive, Span<bool> resolvedAdaptive)
    {
        groupRaw.Fill(float.MinValue);
        groupAdaptive.Clear();
        for (var i = 0; i < nextLevels.Count; i++)
        {
            var map = edgeGroups[i];
            for (var e = 0; e < map.Length; e++)
            {
                var group = map[e];
                if (nextLevels[i][e] > groupRaw[group]) { groupRaw[group] = nextLevels[i][e]; }
                groupAdaptive[group] = groupAdaptive[group] || brushAdaptive[i];
            }
        }
        for (var group = 0; group < settled.Length; group++)
        {
            settled[group] = SettleSplineLevel(settled[group], settledInit[group], groupRaw[group]);
            settledInit[group] = true;
        }
        for (var i = 0; i < nextLevels.Count; i++)
        {
            var map = edgeGroups[i];
            var adaptive = false;
            for (var e = 0; e < map.Length; e++)
            {
                nextLevels[i][e] = settled[map[e]];
                adaptive = adaptive || groupAdaptive[map[e]];
            }
            resolvedAdaptive[i] = adaptive;
        }
    }

    public static int Gather(IReadOnlyList<FlatFaceRange> ranges, bool[] visible, bool includeWaves, int[] scratch)
    {
        var n = 0;
        // ReviewV4 #242 (#151): by index - foreach over the interface boxed an enumerator
        // per batch on every visibility change of Cull.
        for (var r = 0; r < ranges.Count; r++)
        {
            var range = ranges[r];
            if (range.Face < visible.Length && (visible[range.Face] || includeWaves))
            {
                for (var v = range.StartVertex; v < range.StartVertex + range.VertexCount; v++) { scratch[n++] = v; }
            }
        }
        return n;
    }

    /// <summary>Bounds of the visible (or wave) ranges only, as the rebuilt geometry had.</summary>
    public static (Numerics.Vector3 Min, Numerics.Vector3 Max) VisibleBounds(
        IReadOnlyList<FlatFaceRange> ranges, bool[] visible, bool includeWaves,
        IReadOnlyList<BspFace> faces, IReadOnlyList<Numerics.Vector3> vertices, IReadOnlyList<int> vertexIndices)
    {
        var min = new Numerics.Vector3(float.MaxValue);
        var max = new Numerics.Vector3(float.MinValue);
        for (var r = 0; r < ranges.Count; r++)
        {
            var range = ranges[r];
            if (range.Face >= visible.Length || !visible[range.Face] && !includeWaves) { continue; }
            var face = faces[range.Face];
            for (var k = 0; k < face.VertexCount; k++)
            {
                var point = vertices[vertexIndices[face.FirstIndex + k]];
                min = Numerics.Vector3.Min(min, point);
                max = Numerics.Vector3.Max(max, point);
            }
        }
        return (min, max);
    }
}

/// <summary>Surfaces of a world by name (the engine keeps one surface per name), as materials.</summary>
public sealed class MaterialLibrary(TextureCache textures, Texture2D white, MaterialStateCache states, SceneSettings? settings = null)
{
    private readonly Dictionary<string, SurfaceMaterial> _materials = new(StringComparer.OrdinalIgnoreCase);

    public int Count => _materials.Count;

    public SurfaceMaterial Get(Surface surface)
    {
        if (!_materials.TryGetValue(surface.Name, out var material))
        {
            material = new SurfaceMaterial(surface, textures, white, states, settings);
            _materials[surface.Name] = material;
        }

        return material;
    }
}

/// <summary>
/// Turns BSP models into vertex buffers: faces as fans, spline faces tessellated like the engine
/// (SplineBrush.Tessellate), grouped by surface and lightmap page. Vertices carry texels of the
/// surface's reference texture and UVs in their lightmap page (MXR.dll 10068320, 1004FC50); every
/// model of a world file uses the lightmap pages of its model 0. Layout: analysis/formats/bsp.md.
/// Add models, each moved by an offset, then build their batches.
/// </summary>
public sealed class BspMeshBuilder(MaterialLibrary materials, LightmapPages pages, float splineDetail)
{
    private readonly Dictionary<(SurfaceMaterial, int), List<LayerVertex>> _groups = [];
    private readonly Dictionary<(SurfaceMaterial, int), List<FlatFaceRange>> _ranges = [];
    private Vector3 _min = new(float.MaxValue);
    private Vector3 _max = new(float.MinValue);
    // ReviewV4 #242: a patch's vertices and a batch's upload go through arrays kept for them.
    private LayerVertex[] _patch = [];
    private LayerVertex[] _upload = [];
    // Archive issue #242: and the tessellated face itself, its triangles walked by value.
    private readonly SplineGrid _grid = new();

    /// <summary>The spline detail a brush without edge levels is tessellated with.</summary>
    public float SplineDetail => splineDetail;

    /// <summary>
    /// Forgets what was added and keeps its lists and arrays: a drawing rebuilds a spline brush
    /// whenever the camera changes its level, and a builder anew each time grew every list
    /// again (ReviewV4 #242).
    /// </summary>
    public void Reset()
    {
        foreach (var list in _groups.Values) { list.Clear(); }
        foreach (var list in _ranges.Values) { list.Clear(); }
        _min = new Vector3(float.MaxValue);
        _max = new Vector3(float.MinValue);
        Faces = 0;
        SplineFaces = 0;
        Hidden = 0;
    }

    public int Faces { get; private set; }

    /// <summary>Диапазоны граней полного построения (visible: null); ключи те же, что у групп вершин.</summary>
    public IReadOnlyDictionary<(SurfaceMaterial, int), List<FlatFaceRange>> FlatFaceRanges => _ranges;

    public int SplineFaces { get; private set; }

    /// <summary>Faces of surfaces that are never drawn (tool surfaces, invisible).</summary>
    public int Hidden { get; private set; }

    /// <summary>Bounds of what was added; empty (min &gt; max) before anything was.</summary>
    public BoundingBox Bounds => new(_min, _max);

    public void Add(BspModel model, Vector3 offset)
    {
        AddFlat(model, offset);
        foreach (var brush in model.SplineBrushes) { AddSpline(model, brush, offset); }
    }

    /// <summary>Плоские грани модели; visible выбирает грани текущего вида.</summary>
    public void AddFlat(BspModel model, Vector3 offset, bool[]? visible = null)
    {
        var lightmaps = pages.Lightmaps;
        Vector2 PageUv(int page, Numerics.Vector2 texel) =>
            new(texel.X / lightmaps!.Pages[page].Width, texel.Y / lightmaps.Pages[page].Height);

        for (var f = 0; f < model.Faces.Count; f++)
        {
            var face = model.Faces[f];
            var material = materials.Get(model.Surfaces[face.Surface]);
            // Wave может пересечь границу портального листа исходной грани.
            if (visible is not null && !visible[f] && material.WavePadding == 0) continue;
            if (material.Hidden)
            {
                Hidden++;
                continue;
            }

            var mapping = model.Mappings[face.Mapping];
            var normal = model.Planes[face.Plane].Normal;
            var corners = new Numerics.Vector3[face.VertexCount];
            var texels = new Numerics.Vector2[face.VertexCount];
            for (var k = 0; k < corners.Length; k++)
            {
                corners[k] = model.Vertices[model.VertexIndices[face.FirstIndex + k]];
                texels[k] = mapping.Evaluate(corners[k]);
            }

            var lit = lightmaps is not null && face.Lightmap >= 0 && face.Lightmap < lightmaps.Placements.Count;
            var page = lit ? lightmaps!.Placements[face.Lightmap].Page : -1;
            var smallest = texels.Aggregate(Numerics.Vector2.Min);
            var list = Group(material, page);
            var start = list.Count;
            var fan = new LayerVertex[corners.Length];
            for (var k = 0; k < corners.Length; k++)
            {
                var lightmapUv = lit ? PageUv(page, lightmaps!.PageTexel(face.Lightmap, texels[k], smallest)) : Vector2.Zero;
                fan[k] = new LayerVertex(Xna(corners[k]) + offset, Xna(normal), new Vector2(texels[k].X, texels[k].Y), lightmapUv, Color.White);
            }

            // Fans keep the polygon's winding: clockwise seen from the plane normal.
            for (var k = 1; k + 1 < fan.Length; k++)
            {
                Add(list, fan[0]);
                Add(list, fan[k]);
                Add(list, fan[k + 1]);
            }
            if (list.Count > start)
            {
                if (!_ranges.TryGetValue((material, page), out var ranges)) { ranges = []; _ranges[(material, page)] = ranges; }
                ranges.Add(new FlatFaceRange(f, start, list.Count - start));
            }

            Faces++;
        }
    }

    /// <summary>Кривые грани кисти; edgeLevels содержит общий уровень каждого ребра.</summary>
    public void AddSpline(BspModel model, SplineBrush brush, Vector3 offset, ReadOnlySpan<float> edgeLevels = default)
    {
        var lightmaps = pages.Lightmaps;
        Vector2 PageUv(int page, Numerics.Vector2 texel) =>
            new(texel.X / lightmaps!.Pages[page].Width, texel.Y / lightmaps.Pages[page].Height);
        for (var f = 0; f < brush.Faces.Count; f++)
        {
            var face = brush.Faces[f];
            var material = materials.Get(model.Surfaces[face.Surface]);
            if (material.Hidden)
            {
                Hidden++;
                continue;
            }

            var lit = lightmaps is not null && face.HasLightmap && face.Lightmap < lightmaps.Placements.Count;
            var page = lit ? lightmaps!.Placements[face.Lightmap].Page : -1;
            var patch = _grid;
            if (edgeLevels.IsEmpty) { brush.Tessellate(f, splineDetail, patch); }
            else { SplineEdgeLevels.Tessellate(brush, f, edgeLevels, patch); }
            if (_patch.Length < patch.Count) { _patch = new LayerVertex[patch.Count]; }
            var vertices = _patch;
            for (var i = 0; i < patch.Count; i++)
            {
                var uv = patch.Parameters[i];
                var position = patch.Positions[i];
                var texel = brush.TextureCoordinates(f, uv.X, uv.Y, position);
                var lightmapUv = lit ? PageUv(page, lightmaps!.SplineTexel(face.Lightmap, uv)) : Vector2.Zero;
                vertices[i] = new LayerVertex(Xna(position) + offset, Xna(brush.Normal(f, uv.X, uv.Y)), new Vector2(texel.X, texel.Y), lightmapUv, Color.White);
            }

            var list = Group(material, page);
            foreach (var (a, b, c) in patch.Triangles())
            {
                Add(list, vertices[a]);
                Add(list, vertices[b]);
                Add(list, vertices[c]);
            }

            SplineFaces++;
        }
    }

    /// <summary>Vertex buffers of everything added, one batch per surface and lightmap page.</summary>
    public List<MeshBatch> Build(GraphicsDevice device) => Build(device, []);

    /// <summary>
    /// <see cref="Build(GraphicsDevice)"/> into <paramref name="batches"/>. ReviewV4 #242: a batch
    /// without a wave uploads from an array the builder keeps; a wave batch keeps its own copy as
    /// <see cref="MeshBatch.Source"/>, as before.
    /// </summary>
    public List<MeshBatch> Build(GraphicsDevice device, List<MeshBatch> batches) => Build(device, batches, null);

    /// <summary>
    /// The same with the vertex buffers rented from <paramref name="pool"/> (a spline rebuild; archive
    /// issue #242): the caller gives them back when it drops the batches.
    /// </summary>
    public List<MeshBatch> Build(GraphicsDevice device, List<MeshBatch> batches, VertexBufferPool? pool)
    {
        foreach (var ((material, page), vertices) in _groups)
        {
            if (vertices.Count == 0)
            {
                continue;
            }

            LayerVertex[]? source = null;
            var upload = material.HasWave ? source = vertices.ToArray() : Upload(vertices);
            if (material.NeedsTangents) SurfaceTangents.Fill(upload.AsSpan(0, vertices.Count));
            VertexBuffer buffer;
            if (pool is not null)
            {
                var rented = pool.Rent(vertices.Count);
                rented.SetData(upload, 0, vertices.Count, SetDataOptions.Discard);
                buffer = rented;
            }
            else
            {
                buffer = new VertexBuffer(device, LayerVertex.VertexDeclaration, vertices.Count, BufferUsage.WriteOnly);
                buffer.SetData(upload, 0, vertices.Count);
            }

            batches.Add(new MeshBatch(material, page, buffer, vertices.Count / 3, BoundsOf(upload.AsSpan(0, vertices.Count)),
                new Vector2(1 / material.ReferenceSize.X, 1 / material.ReferenceSize.Y), Source: source is null ? (ArraySegment<LayerVertex>?)null : new ArraySegment<LayerVertex>(source)));
        }

        return batches;
    }

    // The group's vertices in the kept upload array.
    private LayerVertex[] Upload(List<LayerVertex> vertices)
    {
        if (_upload.Length < vertices.Count) { _upload = new LayerVertex[vertices.Count]; }
        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(vertices).CopyTo(_upload);
        return _upload;
    }

    // The box of the vertices' positions, as BoundingBox.CreateFromPoints made it.
    internal static BoundingBox BoundsOf(ReadOnlySpan<LayerVertex> vertices)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var i = 0; i < vertices.Length; i++)
        {
            min = Vector3.Min(min, vertices[i].Position);
            max = Vector3.Max(max, vertices[i].Position);
        }

        return new BoundingBox(min, max);
    }

    private static Vector3 Xna(Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    private List<LayerVertex> Group(SurfaceMaterial material, int page)
    {
        if (!_groups.TryGetValue((material, page), out var list))
        {
            list = [];
            _groups[(material, page)] = list;
        }

        return list;
    }

    private void Add(List<LayerVertex> list, LayerVertex vertex)
    {
        list.Add(vertex);
        _min = Vector3.Min(_min, vertex.Position);
        _max = Vector3.Max(_max, vertex.Position);
    }
}
