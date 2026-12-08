using Reclave.Rendering;
using Reclave.Formats.Worlds;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>ReviewV2 №150: выборка видимых диапазонов — те же вершины, что пересобирал Cull.</summary>
public sealed class FlatIndexSelectorTests
{
    private static readonly List<FlatFaceRange> Ranges =
    [
        new(0, 0, 6),
        new(1, 6, 3),
        new(2, 9, 6),
    ];

    [Fact]
    public void AllVisibleYieldsIdentitySequence()
    {
        var scratch = new int[15];
        var n = FlatIndexSelector.Gather(Ranges, [true, true, true], false, scratch);
        Assert.Equal(15, n);
        for (var i = 0; i < n; i++) { Assert.Equal(i, scratch[i]); }
    }

    [Fact]
    public void BufferIsRecreatedOnlyOnGrowth()
    {
        // ReviewV4 #243 (#150): same size or shrink reuses the buffer; growth recreates.
        Assert.False(FlatIndexSelector.NeedsNewBuffer(15, 15));
        Assert.False(FlatIndexSelector.NeedsNewBuffer(15, 12));
        Assert.True(FlatIndexSelector.NeedsNewBuffer(15, 16));
        Assert.True(FlatIndexSelector.NeedsNewBuffer(0, 3));
    }

    [Fact]
    public void SplineLevelsSettleOnlyWhenIdentical()
    {
        // ReviewV6 #279 (R6-1): the deadband is gone - levels are quantized, so any
        // remaining difference changes the tessellation and must rebuild.
        Assert.True(FlatIndexSelector.SplineLevelsSettled([4f, 5f], [4f, 5f]));
        Assert.False(FlatIndexSelector.SplineLevelsSettled([4f, 5f], [4.25f, 5f]));
        Assert.False(FlatIndexSelector.SplineLevelsSettled([4f], [4f, 5f]));
    }

    [Fact]
    public void QuantizedLevelsCoincideAcrossRawDrift()
    {
        // ReviewV6 #279 (R6-1): raw drift inside one quarter quantum (4.13 vs 4.24)
        // shares the built geometry exactly; a drift across a quantum (4.0 vs 4.24)
        // rebuilds - the old deadband let both segment counts and points diverge.
        float[] a = [4.13f, 5f], b = [4.24f, 5f];
        FlatIndexSelector.QuantizeSplineLevels(a);
        FlatIndexSelector.QuantizeSplineLevels(b);
        Assert.Equal([4.25f, 5f], a);
        Assert.Equal(a, b);
        Assert.True(FlatIndexSelector.SplineLevelsSettled(a, b));
        float[] c = [4.0f], d = [4.24f];
        FlatIndexSelector.QuantizeSplineLevels(c);
        FlatIndexSelector.QuantizeSplineLevels(d);
        Assert.False(FlatIndexSelector.SplineLevelsSettled(c, d));
    }

    [Fact]
    public void SharedEdgeHysteresisHoldsAcrossTheQuantumBoundary()
    {
        // ReviewV7 R7-1: raw jitter across the 4.125 boundary (4.124 <-> 4.126)
        // used to flip the quantum 4.0 <-> 4.25 and rebuild the brush every frame.
        var settled = FlatIndexSelector.SettleSplineLevel(0, false, 4.124f);
        Assert.Equal(4.0f, settled);
        for (var i = 0; i < 100; i++)
        {
            settled = FlatIndexSelector.SettleSplineLevel(settled, true, i % 2 == 0 ? 4.124f : 4.126f);
            Assert.Equal(4.0f, settled);
        }
        // A real move past the margin steps once, and both sharers of the edge -
        // settling from the same raw maximum - land on the same level.
        Assert.Equal(4.25f, FlatIndexSelector.SettleSplineLevel(settled, true, 4.30f));
        Assert.Equal(4.25f, FlatIndexSelector.SettleSplineLevel(settled, true, 4.30f));
        // And back down only past the lower margin.
        Assert.Equal(4.25f, FlatIndexSelector.SettleSplineLevel(4.25f, true, 4.10f));
        Assert.Equal(4.0f, FlatIndexSelector.SettleSplineLevel(4.25f, true, 4.05f));
    }

    [Fact]
    public void QuantizeRoundsToNearestQuarterIncludingDown()
    {
        // ReviewV7 R7-8: rounding is to nearest - 1.3 -> 1.25 may give one segment
        // fewer than the engine; the shared-edge invariant is what is pinned.
        float[] levels = [1.3f, 1.38f, 4.124f];
        FlatIndexSelector.QuantizeSplineLevels(levels);
        Assert.Equal([1.25f, 1.5f, 4.0f], levels);
    }

    [Fact]
    public void QuantizedAdaptiveDriftWithinOneQuantumDoesNotRebuild()
    {
        // ReviewV7 R7-9: 2.6646 and 2.7246 both quantize to 2.75 - the renderer
        // compares quantized levels, so this drift rebuilds nothing.
        float[] a = [2.6646f], b = [2.7246f];
        FlatIndexSelector.QuantizeSplineLevels(a);
        FlatIndexSelector.QuantizeSplineLevels(b);
        Assert.Equal([2.75f], a);
        Assert.True(FlatIndexSelector.SplineLevelsSettled(a, b));
    }

    [Fact]
    public void SharedEdgesResolveToOneSettledLevelForEverySharer()
    {
        // ReviewV6 #279: two brushes, one common edge (group 0). Their raw levels
        // differ (4.0 against 4.24); the group takes the maximum, settles it, and
        // writes the same level back to both - the tessellation input of the
        // common edge is then identical for both sharers. The maximum and the
        // hysteresis have their own tests just below.
        float[][] next = [[4.0f, 2f], [4.24f, 3f]];
        int[][] groups = [[0, 1], [0, 2]];
        var settled = new float[3];
        var settledInit = new bool[3];
        var resolved = new bool[2];
        FlatIndexSelector.ResolveSharedLevels(next, groups, [false, true], settled, settledInit, new float[3], new bool[3], resolved);
        Assert.Equal(4.25f, next[0][0]);
        Assert.Equal(next[0][0], next[1][0]);
        Assert.Equal(2f, next[0][1]);
        Assert.Equal(3f, next[1][1]);
        // The adaptive vote is the group's: one adaptive sharer makes both adaptive.
        Assert.True(resolved[0]);
        Assert.True(resolved[1]);
        // Camera jitter across the quantum boundary settles identically for both.
        next[0][0] = 4.124f;
        next[1][0] = 4.126f;
        FlatIndexSelector.ResolveSharedLevels(next, groups, [true, true], settled, settledInit, new float[3], new bool[3], resolved);
        Assert.Equal(4.25f, next[0][0]);
        Assert.Equal(next[0][0], next[1][0]);
    }

    [Theory]
    [InlineData(4.24f, 3f, 1f)]
    [InlineData(3f, 4.24f, 1f)]
    [InlineData(1f, 3f, 4.24f)]
    public void TheGroupTakesTheMaximumWhicheverSharerHasIt(float first, float second, float third)
    {
        float[][] next = [[first], [second], [third]];
        int[][] groups = [[0], [0], [0]];
        FlatIndexSelector.ResolveSharedLevels(next, groups, [true, true, true], new float[1], new bool[1], new float[1], new bool[1], new bool[3]);
        Assert.All(next, levels => Assert.Equal(4.25f, levels[0]));
    }

    [Fact]
    public void ResolvingHoldsTheSettledLevelAcrossFrames()
    {
        // The hysteresis lives in the state of the group: a frame must both read it and
        // write it, or a raw level near a quantum boundary flips the level every frame.
        float[][] next = [[4f]];
        int[][] groups = [[0]];
        var settled = new float[1];
        var initialized = new bool[1];
        void Resolve(float raw)
        {
            next[0][0] = raw;
            FlatIndexSelector.ResolveSharedLevels(next, groups, [true], settled, initialized, new float[1], new bool[1], new bool[1]);
        }

        Resolve(4f);
        Assert.Equal(4f, next[0][0]);
        Resolve(4.13f);
        Assert.Equal(4f, next[0][0]);
        Resolve(4.2f);
        Assert.Equal(4.25f, next[0][0]);
    }

    [Fact]
    public void CanonicalEdgeOrdersEndpointsEitherWayRound()
    {
        // ReviewV6 #279: the same edge written either way round by two brushes
        // must land in one group - X decides, then Y, then Z.
        var a = new System.Numerics.Vector3(1, 9, 9);
        var b = new System.Numerics.Vector3(2, 0, 0);
        Assert.Equal((a, b), FlatIndexSelector.CanonicalEdge(a, b));
        Assert.Equal((a, b), FlatIndexSelector.CanonicalEdge(b, a));
        var c = new System.Numerics.Vector3(1, 1, 9);
        var d = new System.Numerics.Vector3(1, 2, 0);
        Assert.Equal((c, d), FlatIndexSelector.CanonicalEdge(d, c));
        var e = new System.Numerics.Vector3(1, 1, 1);
        var f = new System.Numerics.Vector3(1, 1, 2);
        Assert.Equal((e, f), FlatIndexSelector.CanonicalEdge(f, e));
    }

    [Fact]
    public void NoneVisibleYieldsNothing()
    {
        var scratch = new int[15];
        Assert.Equal(0, FlatIndexSelector.Gather(Ranges, [false, false, false], false, scratch));
    }

    [Fact]
    public void PartialVisibilitySelectsVisibleRuns()
    {
        var scratch = new int[15];
        var n = FlatIndexSelector.Gather(Ranges, [true, false, true], false, scratch);
        Assert.Equal(12, n);
        for (var i = 0; i < 6; i++) { Assert.Equal(i, scratch[i]); }
        for (var i = 0; i < 6; i++) { Assert.Equal(9 + i, scratch[6 + i]); }
    }

    [Fact]
    public void WaveFacesSurviveCulling()
    {
        var scratch = new int[15];
        var n = FlatIndexSelector.Gather(Ranges, [false, false, false], true, scratch);
        Assert.Equal(15, n);
    }

    [Fact]
    public void OutOfRangeFacesAreSkipped()
    {
        var scratch = new int[15];
        var n = FlatIndexSelector.Gather(Ranges, [true], false, scratch);
        Assert.Equal(6, n);
    }

    [Fact]
    public void EmptyRangesYieldNothing()
    {
        var scratch = new int[4];
        Assert.Equal(0, FlatIndexSelector.Gather([], [true], false, scratch));
    }

    private static readonly List<BspFace> BoundsFaces =
    [
        new(0, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0),
        new(3, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0),
        new(6, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0),
    ];

    private static readonly List<System.Numerics.Vector3> BoundsVertices =
    [
        new(0, 0, 0), new(1, 0, 0), new(0, 1, 0),
        new(10, 10, 10), new(11, 10, 10), new(10, 11, 10),
        new(20, 0, 0), new(21, 0, 0), new(20, 1, 0),
    ];

    private static readonly List<int> BoundsIndices = [0, 1, 2, 3, 4, 5, 6, 7, 8];

    [Fact]
    public void PartialVisibilityBoundsCoverVisibleFacesOnly()
    {
        // ReviewV4 No.243 (#150): the culled batch keeps bounds of the visible faces
        // only - transparent batches sort by the bounds centre.
        var (min, max) = FlatIndexSelector.VisibleBounds(Ranges, [true, false, true], false, BoundsFaces, BoundsVertices, BoundsIndices);
        Assert.Equal(new System.Numerics.Vector3(0, 0, 0), min);
        Assert.Equal(new System.Numerics.Vector3(21, 1, 0), max);
    }

    [Fact]
    public void HiddenWaveFacesWidenBoundsWhenIncluded()
    {
        var (min, max) = FlatIndexSelector.VisibleBounds(Ranges, [false, false, false], true, BoundsFaces, BoundsVertices, BoundsIndices);
        Assert.Equal(new System.Numerics.Vector3(0, 0, 0), min);
        Assert.Equal(new System.Numerics.Vector3(21, 11, 10), max);
    }

    [Fact]
    public void OutOfRangeFacesDoNotBreakBounds()
    {
        var ranges = new List<FlatFaceRange>(Ranges) { new(5, 0, 3) };
        var (min, max) = FlatIndexSelector.VisibleBounds(ranges, [true, true, true], false, BoundsFaces, BoundsVertices, BoundsIndices);
        Assert.Equal(new System.Numerics.Vector3(0, 0, 0), min);
        Assert.Equal(new System.Numerics.Vector3(21, 11, 10), max);
    }

    [Fact]
    public void VisibilityChangeSelectsWithoutAllocating()
    {
        // ReviewV4 #242 (#151): Cull gathers the indices and bounds of every batch on each
        // visibility change - a camera walking through portals changes it often. The
        // ranges come as an interface, and foreach over it boxed an enumerator per call.
        bool[] visible = [true, false, true];
        var scratch = new int[15];
        FlatIndexSelector.Gather(Ranges, visible, false, scratch);
        FlatIndexSelector.VisibleBounds(Ranges, visible, false, BoundsFaces, BoundsVertices, BoundsIndices);
        var i = 0;
        var (silent, report) = FrameAllocationTests.Measure(() =>
        {
            visible[1] = (i++ & 1) != 0;
            FlatIndexSelector.Gather(Ranges, visible, false, scratch);
            FlatIndexSelector.VisibleBounds(Ranges, visible, false, BoundsFaces, BoundsVertices, BoundsIndices);
        });
        Assert.True(silent, report);
    }
}
