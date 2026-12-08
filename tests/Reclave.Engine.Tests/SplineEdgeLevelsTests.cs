using System.Buffers.Binary;
using System.Numerics;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Tests;
using Reclave.Formats.Worlds;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>ReviewV6 #279, decision 30: two real spline brushes with one curved edge, driven through
/// the frames the renderer runs - what it would build, without the GPU.</summary>
public sealed class SplineEdgeLevelsTests
{
    private const float Detail = .5f;
    private static readonly Vector3 Start = new(0, 0, 0);
    private static readonly Vector3 End = new(8, 0, 0);

    [Fact]
    public void SharersOfAnEdgeJoinOneGroupEitherWayRound()
    {
        // The second brush writes the edge the other way: 0 of both must be one group, and the
        // other three edges of each brush are their own.
        var groups = SplineEdgeLevels.GroupEdges([Brush(Start, End, 4), Brush(End, Start, -4)], out var count);
        Assert.Equal(groups[0][0], groups[1][0]);
        Assert.Equal(7, count);
        Assert.Equal(7, groups.SelectMany(group => group).Distinct().Count());
    }

    [Fact]
    public void ADifferentEdgeIsNotShared()
    {
        var groups = SplineEdgeLevels.GroupEdges([Brush(Start, End, 4), Brush(new(0, 0, 1), new(8, 0, 1), -4)], out var count);
        Assert.NotEqual(groups[0][0], groups[1][0]);
        Assert.Equal(8, count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCommonEdgeHasOneSetOfVerticesAlongACameraPath(bool reversed)
    {
        // The criterion of #279 as narrowed by decision 30: for a canonical group the vertices of
        // the common edge coincide at every step of a camera path, whichever sharer sees the
        // edge, with the levels drifting across quantum boundaries on the way.
        var frames = new Frames(Brush(Start, End, 4), reversed ? Brush(End, Start, -4, stepFromEnd: true) : Brush(Start, End, -4));
        var adaptive = 0;
        for (var step = 0; step < 600; step++)
        {
            var eye = new Vector3(4, 5 + (step * .2f), .5f);
            frames.Show(eye, first: step % 3 != 1, second: step % 3 != 2);
            adaptive += frames.Steps[0] == SplineBrushStep.Stored ? 0 : 1;
            var common = frames.CommonEdge(0);
            var other = frames.CommonEdge(1);
            Assert.Equal(common.Length, other.Length);
            for (var i = 0; i < common.Length; i++)
            {
                Assert.True(Vector3.Distance(common[i], other[i]) < .01f,
                    $"step {step}, point {i} of {common.Length}: {common[i]} against {other[i]}");
            }
        }

        // The path must have exercised the adaptive grids, not only the stored ones.
        Assert.True(adaptive > 100, $"adaptive on {adaptive} steps of 600");
    }

    [Fact]
    public void OneAdaptiveSharerMakesTheOtherAdaptive()
    {
        // The vote is the group's: the second brush sees none of its faces, so alone it would
        // stay on the stored grid, and the common edge would crack against the first.
        var frames = new Frames(Brush(Start, End, 4), Brush(Start, End, -4));
        var eye = new Vector3(4, 8, .5f);
        var own = new float[frames.Levels.Next(1).Length];
        Assert.False(frames.Brushes[1].CameraLevels(eye, Detail, own, new bool[1]));
        frames.Show(eye, first: true, second: false);
        Assert.Equal(SplineBrushStep.Rebuild, frames.Steps[0]);
        Assert.Equal(SplineBrushStep.Rebuild, frames.Steps[1]);
    }

    [Fact]
    public void AStillCameraRebuildsOnceAndThenKeeps()
    {
        var frames = new Frames(Brush(Start, End, 4), Brush(Start, End, -4));
        var eye = new Vector3(4, 8, .5f);
        frames.Show(eye, true, true);
        Assert.Equal([SplineBrushStep.Rebuild, SplineBrushStep.Rebuild], frames.Steps);
        for (var frame = 0; frame < 10; frame++)
        {
            frames.Show(eye, true, true);
            Assert.Equal([SplineBrushStep.Keep, SplineBrushStep.Keep], frames.Steps);
        }
    }

    [Fact]
    public void FacesNobodySeesAskForNoAdaptiveGrid()
    {
        var frames = new Frames(Brush(Start, End, 4), Brush(Start, End, -4));
        frames.Show(new Vector3(4, 8, .5f), false, false);
        Assert.Equal([SplineBrushStep.Stored, SplineBrushStep.Stored], frames.Steps);
    }

    [Fact]
    public void ASettledFrameAllocatesNothing()
    {
        // The frame runs for every drawn model (#242): a level that does not change costs no bytes.
        var frames = new Frames(Brush(Start, End, 4), Brush(Start, End, -4));
        var eye = new Vector3(4, 8, .5f);
        frames.Show(eye, true, true);
        frames.Show(eye, true, true);
        var levels = frames.Levels;
        var (silent, report) = FrameAllocationTests.Measure(() =>
        {
            levels.Resolve(eye, Detail);
            _ = levels.Step(0);
            _ = levels.Step(1);
        });
        Assert.True(silent, report);
    }

    [Fact]
    public void LeavingTheAdaptiveRangeDropsTheBuiltGrid()
    {
        // Far away the stored grid draws; back near, the same levels must build again - the
        // released batches are gone, however equal the levels look.
        var frames = new Frames(Brush(Start, End, 4), Brush(Start, End, -4));
        var near = new Vector3(4, 8, .5f);
        var far = new Vector3(4, 100_000, .5f);
        frames.Show(near, true, true);
        frames.Show(far, true, true);
        Assert.Equal([SplineBrushStep.Stored, SplineBrushStep.Stored], frames.Steps);
        frames.Show(near, true, true);
        Assert.Equal([SplineBrushStep.Rebuild, SplineBrushStep.Rebuild], frames.Steps);
    }

    [Fact]
    public void AJitteringCameraDoesNotRebuildTheBrushes()
    {
        // ReviewV7 R7-1: a camera shaking on a quantum boundary rebuilds nothing after the first frame.
        var frames = new Frames(Brush(Start, End, 4), Brush(Start, End, -4));
        var near = new Vector3(4, 8, .5f);
        frames.Show(near, true, true);
        var rebuilds = 0;
        for (var frame = 0; frame < 200; frame++)
        {
            frames.Show(near + new Vector3(0, frame % 2 == 0 ? .0005f : -.0005f, 0), true, true);
            rebuilds += frames.Steps.Count(step => step == SplineBrushStep.Rebuild);
        }

        Assert.Equal(0, rebuilds);
    }

    // The frames BspDrawing.Update runs: the same steps, with patches for batches.
    private sealed class Frames
    {
        private readonly SplinePatch[] _patches;

        public Frames(params SplineBrush[] brushes)
        {
            Brushes = brushes;
            var groups = SplineEdgeLevels.GroupEdges(brushes, out var count);
            Levels = new SplineEdgeLevels(brushes, groups, count);
            _patches = new SplinePatch[brushes.Length];
            Steps = new SplineBrushStep[brushes.Length];
        }

        public SplineBrush[] Brushes { get; }

        public SplineEdgeLevels Levels { get; }

        public SplineBrushStep[] Steps { get; }

        public void Show(Vector3 eye, bool first, bool second)
        {
            Levels.Visible[0][0] = first;
            Levels.Visible[1][0] = second;
            Levels.Resolve(eye, Detail);
            for (var i = 0; i < Brushes.Length; i++)
            {
                Steps[i] = Levels.Step(i);
                if (Steps[i] == SplineBrushStep.Stored) { _patches[i] = Brushes[i].Tessellate(0, Detail); }
                else if (Steps[i] == SplineBrushStep.Rebuild)
                {
                    _patches[i] = SplineEdgeLevels.Tessellate(Brushes[i], 0, Levels.Next(i));
                    Levels.Built(i);
                }
            }
        }

        // The grid's points on the common edge, in one order for both brushes.
        public Vector3[] CommonEdge(int brush) =>
            [.. _patches[brush].Positions.Where(point => MathF.Abs(point.Y) < 1e-4f).OrderBy(point => point.X)];
    }

    // A quad of one curved edge from a to z, arcing up in Z, and three straight ones out to y = side.
    // An edge written the other way round steps from its end, as the file's bit 16 says: every
    // such pair in the install does, or the two sides of a fractional level would miss each other.
    private static SplineBrush Brush(Vector3 a, Vector3 z, float side, bool stepFromEnd = false)
    {
        var far = new Vector3(0, side, 0);
        Vector3[] corners = [a, z, z + far, a + far];
        byte[] vertices = Floats([.. corners.SelectMany(corner => new[] { corner.X, corner.Y, corner.Z })]);
        byte[] edges =
        [
            .. Edge(a, z - a + new Vector3(0, 0, 8), new Vector3(0, 0, -8), 0, 1, 90),
            .. Edge(z, far, default, 1, 2, 0),
            .. Edge(a + far, z - a, default, 3, 2, 0),
            .. Edge(a + far, -far, default, 3, 0, 0),
        ];
        byte[] edgeIndices = Ints(stepFromEnd ? 0x10000 : 0, 1, 2 | 0x8000, 3);
        byte[] face =
        [
            .. Shorts(0x944, 4), .. Ints(0, 0), .. Shorts(1, 0x1A42),
            .. Floats(4, 0, 0, 0, 0, -4, 0, 20),
            .. Floats(0.5f, 0.75f, 0.125f, 0.0625f),
            .. Floats(0, 0, 0, 8, 4, 2),
        ];
        var directory = TestNode.Dir(
            "SPLINEBRUSH",
            0x65,
            TestNode.Leaf("PARAMETERS", Ints(0), userData0: 4),
            TestNode.Leaf("VERTICES", vertices, userData0: vertices.Length / 12),
            TestNode.Leaf("EDGES", edges, userData0: edges.Length / SplineBrush.EdgeSize),
            TestNode.Leaf("EDGEINDICES", edgeIndices, userData0: edgeIndices.Length / 4),
            TestNode.Leaf("FACES", face, userData0: face.Length / SplineBrush.FaceSize));
        using var file = DataFile.Read(new MemoryStream(DataFileBuilder.Build(true, directory)));
        return SplineBrush.Read(file, file.Find("SPLINEBRUSH")!);
    }

    private static byte[] Edge(Vector3 a, Vector3 b, Vector3 c, int start, int end, float angle) =>
        [.. Floats(a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z, 0, 0, 0), .. Shorts(1, 0, start, end, 0, -1), .. Floats(8, angle)];

    private static byte[] Ints(params int[] values) => [.. values.SelectMany(BitConverter.GetBytes)];

    private static byte[] Shorts(params int[] values) => [.. values.SelectMany(value => BitConverter.GetBytes((ushort)value))];

    private static byte[] Floats(params float[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), values[i]);
        }

        return bytes;
    }
}
