using System.Buffers.Binary;
using System.Numerics;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Worlds;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class SplineBrushTests
{
    // MXR10052CE0/10052D90, исходный x86; значения сохранены в
    // analysis/work/stage6/spline-adaptive-brush-original-golden.json.
    [Theory]
    [InlineData(8, 90, 0, 2.071356f, 7.5590553f)]
    [InlineData(128, 90, 0, 2.236717f, 8.571428f)]
    [InlineData(512, 135, 0, 4.9301395f, 16)]
    [InlineData(128, 0, 0, 1, 1)]
    [InlineData(128, 180, 0, 4.473434f, 16)]
    [InlineData(128, 90, 3, 3, 3)]
    public void StaticLevelsMatchOriginalX86(float length, float angle, int fixedSegments, float coarse, float fine)
    {
        var edge = new SplineEdge(default, default, default, default, 0, fixedSegments, 0, 1, 0, -1, length, angle);
        Assert.Equal(coarse, edge.Level(0));
        Assert.Equal(fine, edge.Level(1));
    }


    [Fact]
    public void ExplicitTessellationClampsToSixteen()
    {
        // An int16 segment count (up to 32767) bypasses the computed 16-segment ceiling;
        // a 32767 grid would allocate ~13 GB, so explicit values clamp to the same ceiling.
        var edge = new SplineEdge(default, default, default, default, 0, 32767, 0, 1, 0, -1, 8, 90);
        Assert.Equal(16, edge.Level(0.5f));
        Assert.Equal(16, edge.CameraLevel(new(4, 0, 0), new(0, 0, 0), new(8, 0, 0)));
    }

    [Fact]
    public void TessellateLevelsClampsHugeLevelsToSeventeenBySeventeen()
    {
        var patch = ReadBrush().TessellateLevels(0, [32767, 32767, 32767, 32767]);
        Assert.True(patch.Columns <= 17);
        Assert.True(patch.Rows <= 17);
        Assert.True(patch.Positions.Length <= (17 * 17));
    }

    [Theory]
    [InlineData(4, 0, 0, .5f, true, 7.539267f)]
    [InlineData(4, 36, 0, .5f, true, 7.539267f)]
    [InlineData(4, 79.14f, .5f, .5f, true, 2.6645858f)]
    [InlineData(4, 79.16f, .5f, .5f, false, 4.8152056f)]
    [InlineData(4, 1000, 0, .5f, false, 4.8152056f)]
    [InlineData(4, 0, 0, 0, true, 7.539267f)]
    [InlineData(4, 0, 0, 1, true, 7.539267f)]
    public void BrushCameraLevelsMatchOriginalX86(float x, float y, float z, float detail, bool adaptive, float expected)
    {
        var brush = ReadBrush();
        var levels = new float[brush.Edges.Count];
        var actual = brush.CameraLevels(new(x, y, z), detail, levels);
        Assert.Equal(adaptive, actual);
        Assert.Equal(expected, actual ? levels[0] : brush.Edges[0].Level(detail));
        if (actual) { Assert.Equal(new float[] { 1, 1, 1 }, levels[1..]); }
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 1)]
    public void CameraLevelsUseAdaptiveFlagOfSecondAdjacentFace(int face0, int face1)
    {
        var brush = ReadBrush(0x844, face0, face1, 0x100);
        var levels = new float[brush.Edges.Count];
        Assert.True(brush.CameraLevels(new(4, 0, 0), .5f, levels));
        Assert.Equal(7.539267f, levels[0]);
    }

    [Fact]
    public void CameraLevelsBeyondAdaptiveDistanceStillWritesLevels()
    {
        // A false from far away used to leave the span untouched (zeros on first
        // use); the renderer's shared-edge pass reads the levels either way, and
        // a zero level sized a 1x1 grid whose second column fell outside it.
        var brush = ReadBrush();
        var levels = new float[brush.Edges.Count];
        Assert.False(brush.CameraLevels(new(100000, 0, 0), .5f, levels));
        Assert.Equal(brush.Edges.Select(edge => edge.Level(.5f)).ToArray(), levels);
    }

    [Fact]
    public void TessellateLevelsWithZeroLevelsUsesCoarsestGrid()
    {
        var patch = ReadBrush().TessellateLevels(0, [0, 0, 0, 0]);
        Assert.Equal((2, 2), (patch.Columns, patch.Rows));
        Assert.Equal(4, patch.Positions.Length);
    }

    [Fact]
    public void NonAdaptiveFaceKeepsQualityMeshNearCamera()
    {
        var brush = ReadBrush(0x844);
        Assert.False(brush.CameraLevels(new(4, 0, 0), .5f, new float[brush.Edges.Count]));
        Assert.Equal(4.8152056f, brush.Edges[0].Level(.5f));
    }

    [Fact]
    public void AdaptiveGridChangesWithinSameSegmentCount()
    {
        var brush = ReadBrush();
        var first = new float[brush.Edges.Count];
        var second = new float[brush.Edges.Count];
        Assert.True(brush.CameraLevels(new(4, 79.14f, .5f), .5f, first));
        Assert.True(brush.CameraLevels(new(4, 77.5f, .5f), .5f, second));
        var a = brush.TessellateLevels(0, first);
        var b = brush.TessellateLevels(0, second);
        Assert.Equal((a.Columns, a.Rows), (b.Columns, b.Rows));
        Assert.NotEqual(a.Parameters[2], b.Parameters[2]);
        Assert.NotEqual(a.Positions[2], b.Positions[2]);
    }

    [Fact]
    public void AdaptiveBoundsUseRecomputedPatchInsteadOfStoredBounds()
    {
        var brush = ReadBrush();
        Assert.Equal(new Vector3(-0.4472136f, 0, 0), brush.Bounds.Min);
        Assert.Equal(new Vector3(8.447213f, 4.2425356f, 2), brush.Bounds.Max);
        Assert.Equal(2, brush.Faces[0].BoundsMax.Z);
    }

    [Theory]
    [InlineData(4, 0, 0, false)]
    [InlineData(4, 0, 2, true)]
    [InlineData(4, 2, -1, false)]
    [InlineData(4, 2, 1, true)]
    [InlineData(4, 2, 100, true)]
    [InlineData(100, 2, .5f, true)]
    public void FacingMatchesOriginalSupportPlanes(float x, float y, float z, bool expected)
    {
        Assert.Equal(expected, ReadBrush().IsFacing(0, new(x, y, z)));
    }

    [Fact]
    public void FrameVisibilityOverridesStoredVisibleBit()
    {
        var brush = ReadBrush();
        var levels = new float[brush.Edges.Count];
        Assert.False(brush.CameraLevels(new(4, 0, 2), .5f, levels, new bool[] { false }));
        Assert.True(brush.CameraLevels(new(4, 0, 2), .5f, levels, new bool[] { true }));
        var unmarked = ReadBrush(0x844);
        Assert.True(unmarked.CameraLevels(new(4, 0, 2), .5f, levels, new bool[] { true }));
    }

    [Fact]
    public void FacingRetainsOriginalFloatAccumulatorOnObliqueCubicPatch()
    {
        // Deserted_Temple, модель 0, кисть 291, грань 0: исходный MXR10059990
        // возвращает true. Vector3-полином/нормализация давали false.
        var vertices = Floats(956.8498f, -190.29439f, 22, 956.8498f, -190.29439f, 30,
            944.83203f, -202.3125f, 6, 939.1752f, -207.969f, 6);
        byte[] edges =
        [
            .. Edge(new(956.8498f, -190.29439f, 22), new(0, 0, 8), default, default, 0, 1, 0, -1),
            .. Edge(new(956.8498f, -190.29439f, 30), new(-44.550774f, -44.55079f, 24),
                new(18.403137f, 18.40316f, -48), new(8.473022f, 8.473022f, 0), 1, 3, 0, -1),
            .. Edge(new(944.83203f, -202.3125f, 6), new(-5.6568604f, -5.656494f, 0), default, default, 2, 3, 0, -1),
            .. Edge(new(956.8498f, -190.29439f, 22), new(-27.58022f, -27.579868f, 16),
                new(7.0892944f, 7.0872993f, -32), new(8.473145f, 8.474457f, 0), 0, 2, 0, -1),
        ];
        byte[] face = [.. Shorts(0x1144, 4), .. Ints(0, 0), .. Shorts(0, 0), .. new byte[72]];
        var brush = ReadBrush(vertices, edges, Ints(0x10000, 1, 2 | 0x18000, 3 | 0x8000), face);
        Assert.True(brush.IsFacing(0, new(946.5996f, -197.7186f, 100018)));
    }
    // Эталон получен исполнением исходных MXR100573F0/100638F0 в Unicorn,
    // FPCW=027f: analysis/work/stage6/spline-adaptive-original-golden.json.
    [Theory]
    [InlineData(64, 0, 0, 90, 0, 8.181818f)]
    [InlineData(64, 32, 0, 90, 0, 8.181818f)]
    [InlineData(64, 224, 0, 90, 0, 8.181818f)]
    [InlineData(64, 256, 0, 90, 0, 7.155844f)]
    [InlineData(64, 1000, 0, 90, 0, 2.4244928f)]
    [InlineData(-500, 0, 0, 90, 0, 3.946387f)]
    [InlineData(628, 0, 0, 90, 0, 3.946387f)]
    [InlineData(64, 100000, 0, 90, 0, 1.0137936f)]
    [InlineData(64, 0, 0, 180, 0, 16)]
    [InlineData(64, 0, 0, 0, 0, 1)]
    [InlineData(64, 100000, 0, 90, 3, 3)]
    public void CameraLevelMatchesOriginalX86(float x, float y, float z, float angle, int fixedSegments, float expected)
    {
        var edge = new SplineEdge(default,default,default,default,0,fixedSegments,0,1,0,-1,128,angle);
        Assert.Equal(expected, edge.CameraLevel(new(x,y,z),Vector3.Zero,new(128,0,0)));
    }

    [Fact]
    public void CameraLevelHandlesCollapsedEdgeAwayFromCameraAsOriginal()
    {
        var edge = new SplineEdge(default,default,default,default,0,0,0,1,0,-1,0,90);
        Assert.Equal(1,edge.CameraLevel(new(64,32,0),Vector3.Zero,Vector3.Zero));
    }

    [Fact]
    public void CameraLevelMatchesOriginalAtIellonMarkTriangle()
    {
        var edge = new SplineEdge(default,default,default,default,0,0,0,1,0,-1,32,90);
        Assert.Equal(7.6595745f,edge.CameraLevel(new(-388,-1610,-560),new(-399.5f,-1628.5f,-608),new(-382,-1602,-608)));
    }

    [Fact]
    public void CameraLevelMatchesOriginalForObliqueEdge()
    {
        var edge = new SplineEdge(default,default,default,default,0,0,0,1,0,-1,128,135);
        Assert.Equal(12.272727f,edge.CameraLevel(new(51.125f,70.375f,25.625f),new(1.25f,-13.75f,7.125f),new(111.125f,30.875f,-12.25f)));
    }

    [Fact]
    public void Read_DecodesEdgesAndFaces()
    {
        var brush = ReadBrush();

        Assert.Equal(4, brush.Vertices.Count);
        Assert.Equal(4, brush.Edges.Count);
        var bent = brush.Edges[0];
        Assert.Equal((0, 1, 0, -1), (bent.Start, bent.End, bent.Face0, bent.Face1));
        Assert.Equal((8f, 90f), (bent.Length, bent.Angle));
        Assert.Equal(new Vector3(8, 0, 0), bent.Evaluate(1));
        var face = Assert.Single(brush.Faces);
        Assert.Equal(SplineTextureMode.Planar, face.TextureMode);
        Assert.Equal((4, 0, 1, 0x1A42), (face.EdgeCount, face.FirstEdge, face.LightmapCount, face.Lightmap));
    }

    [Fact]
    public void Evaluate_AveragesTheRuledSurfacesBetweenOppositeEdges()
    {
        var brush = ReadBrush();

        // Corners are the edge end points, whatever direction each edge runs in.
        Assert.Equal(new Vector3(0, 0, 0), brush.Evaluate(0, 0, 0));
        Assert.Equal(new Vector3(8, 0, 0), brush.Evaluate(0, 1, 0));
        Assert.Equal(new Vector3(8, 4, 0), brush.Evaluate(0, 1, 1));
        Assert.Equal(new Vector3(0, 4, 0), brush.Evaluate(0, 0, 1));

        // Being the mean of two ruled surfaces, the patch meets a bent edge only at its ends: the
        // bulge of 2 shows as 1 on the boundary itself and as 0.5 in the middle of the patch.
        Assert.Equal(new Vector3(4, 0, 1), brush.Evaluate(0, 0.5f, 0));
        Assert.Equal(new Vector3(4, 2, 0.5f), brush.Evaluate(0, 0.5f, 0.5f));
    }

    [Fact]
    public void Level_BlendsTheCoarseAndFineLevelsOfABentEdge()
    {
        var brush = ReadBrush();

        // k = 12 - 1.5 * 8 / 128, coarse = 90/k + sqrt(0.7) * (1 - 90/k), fine = 90/k.
        var k = 12 - (1.5f * 8 / 128);
        var coarse = (90 / k) + (MathF.Sqrt(0.7f) * (1 - (90 / k)));
        Assert.Equal(coarse, brush.Edges[0].Level(0), 4);
        Assert.Equal(90 / k, brush.Edges[0].Level(1), 4);
        Assert.Equal(1f, brush.Edges[1].Level());
    }

    [Fact]
    public void Tessellate_SamplesThePatchOnTheEngineGrid()
    {
        var brush = ReadBrush();

        var patch = brush.Tessellate(0);

        // Level 4.8 along u gives 5 segments; the straight sides along v get 1.
        Assert.Equal((6, 2), (patch.Columns, patch.Rows));
        for (var i = 0; i < patch.Positions.Length; i++)
        {
            var (u, v) = (patch.Parameters[i].X, patch.Parameters[i].Y);
            Assert.True(Vector3.Distance(brush.Evaluate(0, u, v), patch.Positions[i]) < 1e-4f);
        }

        Assert.Equal(Vector2.Zero, patch.Parameters[0]);
        Assert.Equal(new Vector3(8, 4, 0), patch.Positions[^1]);
        Assert.Equal(10, patch.Triangles().Count);
        Assert.Equal(10, patch.Triangles().ToList().Count);

        // Triangles run clockwise seen from the normal, which points up out of the quad; the bulge
        // of the bottom edge tilts it inside the patch but not on the straight left side.
        Assert.True(Vector3.Distance(Vector3.UnitZ, brush.Normal(0, 0, 1)) < 1e-4f);
        Assert.True(brush.Normal(0, 0.5f, 1).Y > 0.2f);
        var (a, b, c) = patch.Triangles().First();
        var winding = Vector3.Cross(patch.Positions[b] - patch.Positions[a], patch.Positions[c] - patch.Positions[a]);
        Assert.True(Vector3.Dot(winding, Vector3.UnitZ) < 0);
    }

    [Fact]
    public void TrianglesWalkTheEnginesStripsByValue()
    {
        // Archive issue #242: the walk computes the strips instead of building an array per column;
        // the order is the strip's, every second triangle turned, as the iterator gave it.
        for (var columns = 0; columns <= 6; columns++)
        {
            for (var rows = 0; rows <= 6; rows++)
            {
                var walked = new List<(int, int, int)>();
                foreach (var triangle in new SplineTriangles(columns, rows)) { walked.Add(triangle); }
                Assert.Equal(Strips(columns, rows), walked);
                Assert.Equal(walked.Count, new SplineTriangles(columns, rows).Count);
            }
        }

        static List<(int, int, int)> Strips(int columns, int rows)
        {
            var triangles = new List<(int, int, int)>();
            for (var i = 0; i + 1 < columns; i++)
            {
                var strip = new int[rows * 2];
                for (var j = 0; j < rows; j++) { (strip[j * 2], strip[(j * 2) + 1]) = (((i + 1) * rows) + j, (i * rows) + j); }
                for (var k = 0; k + 2 < strip.Length; k++)
                {
                    triangles.Add(k % 2 == 0 ? (strip[k], strip[k + 1], strip[k + 2]) : (strip[k + 1], strip[k], strip[k + 2]));
                }
            }

            return triangles;
        }
    }

    [Fact]
    public void AKeptGridTessellatesLikeAFreshPatch()
    {
        // A grid grown by a finer face and reused for a coarser one holds what a patch of its own does.
        var brush = ReadBrush();
        var grid = new SplineGrid();
        brush.TessellateLevels(0, [9, 3, 9, 3], grid);
        Assert.Equal((10, 4), (grid.Columns, grid.Rows));
        foreach (var levels in (float[][])[[2, 1, 2, 1], [4.8f, 1, 4.8f, 1], [9, 3, 9, 3]])
        {
            brush.TessellateLevels(0, levels, grid);
            var patch = brush.TessellateLevels(0, levels);
            Assert.Equal((patch.Columns, patch.Rows), (grid.Columns, grid.Rows));
            Assert.Equal(patch.Positions, grid.Positions.ToArray());
            Assert.Equal(patch.Parameters, grid.Parameters.ToArray());
            Assert.Equal(patch.Triangles().ToList(), grid.Triangles().ToList());
        }

        brush.Tessellate(0, 0.5f, grid);
        Assert.Equal(brush.Tessellate(0).Positions, grid.Positions.ToArray());
    }

    [Fact]
    public void GridLevels_SplitOnlyTheBentDirectionByItsLength()
    {
        var brush = ReadBrush();

        // The bottom edge bends (C = (0, 0, -8)) and is about 9.5 long: level 0 (up to 16); v is flat.
        Assert.Equal((0, 0), brush.GridLevels(0));

        // The 9 × 9 sampling reaches the bulge of 1 in the patch's boundary, not the edge's 2.
        var (min, max) = brush.SampledBounds(0);
        Assert.Equal(Vector3.Zero, min);
        Assert.Equal(new Vector3(8, 4, 1), max);
    }

    [Fact]
    public void TextureCoordinates_FollowTheFaceMappingMode()
    {
        var brush = ReadBrush();

        Assert.Equal(new Vector2(12, -8), brush.TextureCoordinates(0, 0, 0, new Vector3(3, 2, 7)));
    }

    [Fact]
    public void ABrushOfManyFacesAndVerticesReadsInLinearTime()
    {
        // ReviewV9 F9-4: each face's visibility planes took the bounds of all the brush's vertices
        // again - 4000 faces over 200 000 vertices are 1.6 * 10^9 steps. The bounds and the sample
        // count they give are the brush's, taken once; the planes stay those of the lone face. The
        // brush reads in about the time of its faces over four vertices and one face over all of them.
        var single = ReadBrush();
        byte[] corners = Floats(0, 0, 0, 8, 0, 0, 8, 4, 0, 0, 4, 0);
        byte[] vertices = [.. corners, .. new byte[200_000 * 12]];
        byte[] edges =
        [
            .. Edge(new Vector3(0, 0, 0), new Vector3(8, 0, 8), new Vector3(0, 0, -8), Vector3.Zero, 0, 1, 0, -1, 90),
            .. Edge(new Vector3(8, 0, 0), new Vector3(0, 4, 0), Vector3.Zero, Vector3.Zero, 1, 2, 0, -1),
            .. Edge(new Vector3(0, 4, 0), new Vector3(8, 0, 0), Vector3.Zero, Vector3.Zero, 3, 2, 0, -1),
            .. Edge(new Vector3(0, 4, 0), new Vector3(0, -4, 0), Vector3.Zero, Vector3.Zero, 3, 0, 0, -1),
        ];
        byte[] face =
        [
            .. Shorts(0x944, 4), .. Ints(0, 0), .. Shorts(1, 0x1A42),
            .. Floats(4, 0, 0, 0, 0, -4, 0, 20),
            .. Floats(0.5f, 0.75f, 0.125f, 0.0625f),
            .. Floats(0, 0, 0, 8, 4, 2),
        ];
        byte[] edgeIndices = Ints(0, 1, 2 | 0x8000, 3);
        byte[] faces = [.. Enumerable.Repeat(face, 4000).SelectMany(bytes => bytes)];
        var floor = Timing.Best(() => ReadBrush(corners, edges, edgeIndices, faces)) +
            Timing.Best(() => ReadBrush(vertices, edges, edgeIndices, face));
        SplineBrush? brush = null;
        var elapsed = Timing.Best(() => brush = ReadBrush(vertices, edges, edgeIndices, faces));

        Assert.Equal(4000, brush!.Faces.Count);
        Timing.AssertNear(elapsed, floor, "the faces over four vertices and one face over all");
        foreach (var eye in new[] { new Vector3(4, 2, 10), new Vector3(4, 2, -10), new Vector3(4, -10, 1) })
        {
            Assert.Equal(single.IsFacing(0, eye), brush.IsFacing(3999, eye));
        }
    }

    // A flat 8 x 4 quad in z = 0 whose bottom edge bulges up to z = 2 in the middle:
    // P(t) = (8t, 0, 8t - 8t²). The top edge runs backwards (reversed bit set).
    private static SplineBrush ReadBrush(int flags = 0x944, int face0 = 0, int face1 = -1, int? secondFlags = null)
    {
        byte[] vertices = Floats(0, 0, 0, 8, 0, 0, 8, 4, 0, 0, 4, 0);
        byte[] edges =
        [
            .. Edge(new Vector3(0, 0, 0), new Vector3(8, 0, 8), new Vector3(0, 0, -8), Vector3.Zero, 0, 1, face0, face1, 90),
            .. Edge(new Vector3(8, 0, 0), new Vector3(0, 4, 0), Vector3.Zero, Vector3.Zero, 1, 2, 0, -1),
            .. Edge(new Vector3(0, 4, 0), new Vector3(8, 0, 0), Vector3.Zero, Vector3.Zero, 3, 2, 0, -1),
            .. Edge(new Vector3(0, 4, 0), new Vector3(0, -4, 0), Vector3.Zero, Vector3.Zero, 3, 0, 0, -1),
        ];
        byte[] edgeIndices = Ints(0, 1, 2 | 0x8000, 3);
        byte[] face =
        [
            .. Shorts(flags, 4), .. Ints(0, 0), .. Shorts(1, 0x1A42),
            .. Floats(4, 0, 0, 0, 0, -4, 0, 20),
            .. Floats(0.5f, 0.75f, 0.125f, 0.0625f),
            .. Floats(0, 0, 0, 8, 4, 2),
        ];
        if (secondFlags is { } second)
        {
            var secondFace = (byte[])face.Clone();
            BinaryPrimitives.WriteUInt16LittleEndian(secondFace, (ushort)second);
            face = [.. face, .. secondFace];
        }
        return ReadBrush(vertices, edges, edgeIndices, face);
    }

    private static SplineBrush ReadBrush(byte[] vertices, byte[] edges, byte[] edgeIndices, byte[] face)
    {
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

    private static byte[] Edge(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int start, int end, int face0, int face1, float angle = 0) =>
        [.. Floats(a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z, d.X, d.Y, d.Z), .. Shorts(1, 0, start, end, face0, face1), .. Floats(8, angle)];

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
