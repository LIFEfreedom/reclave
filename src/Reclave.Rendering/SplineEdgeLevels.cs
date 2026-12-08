using Reclave.Formats.Worlds;
using Numerics = System.Numerics;

namespace Reclave.Rendering;

/// <summary>What a drawing does with one spline brush this frame.</summary>
internal enum SplineBrushStep
{
    /// <summary>Not adaptive: the stored grid draws, a built one is released.</summary>
    Stored,

    /// <summary>Adaptive, and the built batches already match the levels.</summary>
    Keep,

    /// <summary>Adaptive, and the batches must be built from <see cref="SplineEdgeLevels.Next"/>.</summary>
    Rebuild,
}

/// <summary>
/// ReviewV6 #279: the adaptive levels of one drawing's spline brushes, frame by frame - all of it
/// but the GPU. Edges shared by several brushes form one canonical group, and the group, not the
/// brush, owns the level and the adaptive vote (decision 30), so every sharer tessellates the
/// common edge from the same input. The renderer only turns the steps into batches.
/// </summary>
internal sealed class SplineEdgeLevels
{
    private readonly IReadOnlyList<SplineBrush> _brushes;
    private readonly int[][] _edgeGroups;
    private readonly float[][] _built;
    private readonly float[][] _next;
    private readonly bool[] _hasBuilt;

    // Per canonical edge group: the frame's raw maximum, the adaptive vote (any sharer), and the
    // settled level with its hysteresis state.
    private readonly float[] _groupRaw;
    private readonly bool[] _groupAdaptive;
    private readonly float[] _settled;
    private readonly bool[] _settledInit;
    private readonly bool[] _brushAdaptive;
    private readonly bool[] _resolvedAdaptive;

    public SplineEdgeLevels(IReadOnlyList<SplineBrush> brushes, int[][] edgeGroups, int groupCount)
    {
        _brushes = brushes;
        _edgeGroups = edgeGroups;
        _built = new float[brushes.Count][];
        _next = new float[brushes.Count][];
        Visible = new bool[brushes.Count][];
        _hasBuilt = new bool[brushes.Count];
        _groupRaw = new float[groupCount];
        _groupAdaptive = new bool[groupCount];
        _settled = new float[groupCount];
        _settledInit = new bool[groupCount];
        _brushAdaptive = new bool[brushes.Count];
        _resolvedAdaptive = new bool[brushes.Count];
        for (var i = 0; i < brushes.Count; i++)
        {
            _built[i] = new float[brushes[i].Edges.Count];
            _next[i] = new float[brushes[i].Edges.Count];
            Visible[i] = new bool[brushes[i].Faces.Count];
        }
    }

    /// <summary>Per brush and face: whether the face shows this frame. The caller fills it before <see cref="Resolve"/>.</summary>
    public bool[][] Visible { get; }

    /// <summary>The canonical group of every edge of every brush: bit-identical endpoints, either way round.</summary>
    public static int[][] GroupEdges(IReadOnlyList<SplineBrush> brushes, out int groupCount)
    {
        var groups = new Dictionary<(Numerics.Vector3, Numerics.Vector3), int>();
        var edgeGroups = new int[brushes.Count][];
        for (var b = 0; b < edgeGroups.Length; b++)
        {
            var brush = brushes[b];
            edgeGroups[b] = new int[brush.Edges.Count];
            for (var e = 0; e < brush.Edges.Count; e++)
            {
                var edge = brush.Edges[e];
                var key = FlatIndexSelector.CanonicalEdge(brush.Vertices[edge.Start], brush.Vertices[edge.End]);
                if (!groups.TryGetValue(key, out var group)) { group = groups.Count; groups[key] = group; }
                edgeGroups[b][e] = group;
            }
        }

        groupCount = groups.Count;
        return edgeGroups;
    }

    /// <summary>A face's grid from the levels of the whole brush.</summary>
    public static SplinePatch Tessellate(SplineBrush brush, int face, ReadOnlySpan<float> edgeLevels)
    {
        var grid = new SplineGrid();
        Tessellate(brush, face, edgeLevels, grid);
        return new SplinePatch(grid.Columns, grid.Rows, grid.Positions.ToArray(), grid.Parameters.ToArray());
    }

    /// <summary>The same into a grid kept by the caller (a rebuild of the brush allocates nothing for it).</summary>
    public static void Tessellate(SplineBrush brush, int face, ReadOnlySpan<float> edgeLevels, SplineGrid grid)
    {
        Span<float> levels = stackalloc float[4];
        var first = brush.Faces[face].FirstEdge;
        for (var k = 0; k < 4; k++) { levels[k] = edgeLevels[brush.EdgeIndices[first + k] & 0x7FFF]; }
        brush.TessellateLevels(face, levels, grid);
    }

    /// <summary>Takes this frame's camera levels and settles the shared edges once.</summary>
    public void Resolve(Numerics.Vector3 eye, float detail)
    {
        for (var i = 0; i < _brushes.Count; i++)
        {
            _brushAdaptive[i] = _brushes[i].CameraLevels(eye, detail, _next[i], Visible[i]);
        }

        FlatIndexSelector.ResolveSharedLevels(_next, _edgeGroups, _brushAdaptive, _settled, _settledInit, _groupRaw, _groupAdaptive, _resolvedAdaptive);
        for (var i = 0; i < _brushes.Count; i++)
        {
            _hasBuilt[i] = _hasBuilt[i] && _resolvedAdaptive[i];
        }
    }

    public SplineBrushStep Step(int brush) =>
        !_resolvedAdaptive[brush] ? SplineBrushStep.Stored
        : _hasBuilt[brush] && FlatIndexSelector.SplineLevelsSettled(_built[brush], _next[brush]) ? SplineBrushStep.Keep
        : SplineBrushStep.Rebuild;

    /// <summary>The levels to build a <see cref="SplineBrushStep.Rebuild"/> from.</summary>
    public float[] Next(int brush) => _next[brush];

    /// <summary>The levels the brush's built batches were made from (after <see cref="Built"/>).</summary>
    public float[] BuiltLevels(int brush) => _built[brush];

    /// <summary>The batches of <see cref="Next"/> are built: they are what the next frame compares with.</summary>
    public void Built(int brush)
    {
        (_built[brush], _next[brush]) = (_next[brush], _built[brush]);
        _hasBuilt[brush] = true;
    }
}
