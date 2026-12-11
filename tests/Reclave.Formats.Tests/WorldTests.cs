using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;
using Xunit;

namespace Reclave.Formats.Tests;

public sealed class WorldTests
{
    // ReviewV9 F9-3: portals and faces may share ranges, and every portal walked every vertex of
    // every face it names - 2000 portals over the same 2000 faces of the same 2000 indices are
    // 8 * 10^9 steps. Each face and portal now costs a range query; one bad vertex is still found.
    // The shared ranges check in about the time of the same portals naming one face each.
    [Theory]
    [InlineData(-1)]
    [InlineData(1999)]
    public void FogPortalsSharingTheirFacesAreCheckedInLinearTime(int bad)
    {
        const int Count = 2000;
        var indices = Enumerable.Range(0, Count).ToArray();
        using var alone = FogPortals(Count, shared: false);
        var floor = Timing.Best(() => BspFogPortals.Read(alone, alone.Root[0], Count + 1, indices));

        var badIndices = (int[])indices.Clone();
        if (bad >= 0)
        {
            badIndices[bad] = Count;
        }

        using var shared = FogPortals(Count, shared: true);
        TimeSpan elapsed;
        if (bad < 0)
        {
            BspFogPortals? read = null;
            elapsed = Timing.Best(() => read = BspFogPortals.Read(shared, shared.Root[0], Count + 1, badIndices));
            Assert.Equal(Count, read!.Faces.Count);
        }
        else
        {
            InvalidDataException? error = null;
            elapsed = Timing.Best(() => error = Assert.Throws<InvalidDataException>(() => BspFogPortals.Read(shared, shared.Root[0], Count + 1, badIndices)));
            Assert.Equal($"Fog portal face vertex {Count} outside its portal.", error!.Message);
        }

        Timing.AssertNear(elapsed, floor, "with a face a portal");
    }

    // Count portals over vertices [0, Count) and Count faces over indices [0, Count): every portal
    // names all the faces when shared, else portal i names face i alone.
    private static DataFile FogPortals(int count, bool shared)
    {
        var portals = new byte[count * 16];
        var faces = new byte[count * 8];
        for (var i = 0; i < count; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(portals.AsSpan((i * 16) + 4), count);
            BinaryPrimitives.WriteInt32LittleEndian(portals.AsSpan((i * 16) + 8), shared ? 0 : i);
            BinaryPrimitives.WriteInt32LittleEndian(portals.AsSpan((i * 16) + 12), shared ? count : 1);
            BinaryPrimitives.WriteInt32LittleEndian(faces.AsSpan((i * 8) + 4), count);
        }

        var image = DataFileBuilder.Build(true, TestNode.Dir("BSPMODEL", 0,
            TestNode.Leaf("FOGPORTALS", portals, userData0: count),
            TestNode.Leaf("FOGPORTALFACES", faces, userData0: count)));
        return DataFile.Read(new MemoryStream(image));
    }

    [Fact]
    public void Read_DecodesGeometrySurfacesAndLightmaps()
    {
        using var file = DataFile.Read(new MemoryStream(BuildWorld()));

        var world = World.Read(file);

        var model = Assert.Single(world.Models);
        Assert.Equal(4, model.Vertices.Count);
        var face = Assert.Single(model.Faces);
        Assert.Equal(new BspFace(0, 4, 0, 1, 0x184, 0, 0, 1, 0, 0, 1), face);
        Assert.Equal(new BspPlane(Vector3.UnitZ, -212), model.Planes[face.Plane]);
        foreach (var index in model.VertexIndices)
        {
            var plane = model.Planes[0];
            Assert.Equal(0, Vector3.Dot(plane.Normal, model.Vertices[index]) + plane.D, 3);
        }

        Assert.Equal(new Vector4(0.25f, 0, 0, 2320), model.Mappings[0].U);
        Assert.Equal(["WALL", "WATER"], model.Surfaces.Select(surface => surface.Name));
        Assert.Equal("WALL_TEX", model.Surfaces[0].Sequences[0].KeyFrames[0].Layers[0].Texture);
        Assert.Equal("Test", model.Surfaces[0].Keys["OGR_NAME"]);
        Assert.Equal(["Z_WHITE", "WATERBUMP"], model.Surfaces[1].Sequences[0].KeyFrames[0].Layers.Select(layer => layer.Texture));
        Assert.Equal(SurfaceFlags.Transparent | SurfaceFlags.Chain, model.Surfaces[1].Flags);

        var lightmaps = model.Lightmaps!;
        Assert.Equal(0x20, lightmaps.Format);
        var lightmap = Assert.Single(lightmaps.Lightmaps);
        Assert.Equal((2, 1), (lightmap.Width, lightmap.Height));
        Assert.Equal([10, 20, 30, 40, 50, 60], lightmaps.Luxels(lightmap).ToArray());
        Assert.Equal(new BspLightmapPlacement(32, 2, 0, 0, 1, 0), Assert.Single(lightmaps.Placements));
        var page = Assert.Single(lightmaps.Pages);
        Assert.Equal((4, 2), (page.Width, page.Height));

        // B, G, R luxels land as R, G, B at (2, 0) of the page; the rest stays black.
        var rgba = lightmaps.BuildPage(0);
        Assert.Equal([30, 20, 10, 255, 60, 50, 40, 255], rgba[8..16]);
        Assert.Equal([0, 0, 0, 255], rgba[..4]);

        // The face's smallest s, t hit the first luxel's centre; one luxel is 32 units of s, t.
        var st = model.Mappings[face.Mapping].Evaluate(new Vector3(-196, 176, 212));
        Assert.Equal(new Vector2(1536, 896), st);
        Assert.Equal(new Vector2(3.5f, 0.5f), lightmaps.PageTexel(face.Lightmap, st + new Vector2(32, 0), st));

        // Spline faces spread u over 2·(w/2) − 1 luxels from the first luxel's centre.
        Assert.Equal(new Vector2(3.5f, 0.5f), lightmaps.SplineTexel(0, new Vector2(1, 0)));
        Assert.Equal("WORLDSPAWN", Assert.Single(world.Objects).GetValue("CLASSNAME"));
    }

    [Fact]
    public void Read_RejectsAFaceOutsideTheIndices()
    {
        var image = BuildWorld(firstIndex: 1);

        using var file = DataFile.Read(new MemoryStream(image));
        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    [Fact]
    public void Read_RejectsLightmapPagesOverTheTexelBudget()
    {
        // ReviewV5 #260 (F5-3): pages are an atlas of the two LIGHTMAPS2 luxels - a world
        // of two empty 4096x4096 pages holds nothing, so it cannot ask for 32M texels.
        static byte[] EmptyPage() => [.. Shorts(0x200, 0x200), .. Ints(4096, 4096, 0)];
        var image = BuildWorld(pages: [.. EmptyPage(), .. EmptyPage()], pageCount: 2);

        using var file = DataFile.Read(new MemoryStream(image));
        var error = Assert.Throws<InvalidDataException>(() => World.Read(file));
        Assert.Contains("texel budget", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_RejectsExcessLightmapWorkBeforeReadingLaterElements()
    {
        // ReviewV6 #290 (#278 rest): the work bound bites while the layers are
        // read, not after the page - two 2x1 lightmaps, a 1x1 page (bound 4):
        // the second element's first layer already puts work at 6, so the refusal
        // names the work, and the out-of-range third element is never reached.
        // A page-level check would name the range instead.
        byte[] lightmaps = [.. Ints(0x100, 0x20, 2, 12), 2, 1, .. Ints(0), 2, 1, .. Ints(6), 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120];
        byte[] placements = [32, 1, 0, 0, 1, 0, 32, 1, 0, 0, 1, 0];
        byte[] page = [.. Shorts(0x200, 0x200), .. Ints(1, 1, 3), .. Shorts(0), 2, .. Shorts(0), 2, .. Shorts(9), 1];
        var image = BuildWorld(pages: page, lightmapData: lightmaps, placementData: placements, lightmapCount: 2);

        using var file = DataFile.Read(new MemoryStream(image));
        var error = Assert.Throws<InvalidDataException>(() => World.Read(file));
        Assert.Contains("more lightmap layers than its area allows", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_DecodesPortalsAndPvsRows()
    {
        using var file = DataFile.Read(new MemoryStream(BuildWorld(portals: true)));

        var model = Assert.Single(World.Read(file).Models);

        var portals = model.Portals!;
        Assert.Equal(3, model.PortalLeafCount);
        Assert.Equal(3, portals.LeafCount);
        Assert.True(portals.HasVisibility);
        Assert.Equal(2, portals.RowBytes);
        Assert.Equal(new BspPortalLeaf(1, 1, new Vector3(-196, -176, 0), new Vector3(0, 176, 212), 0x8300, 0, 1, 9, 1), portals.Leaves[2]);
        Assert.Equal(new BspPortal(0, 4, 5, 1, 2, 3), Assert.Single(portals.Portals));
        Assert.Equal([0, 0], portals.LeafPortals);

        // Leaf 1: a literal (1; 0, 1, 1) — it sees leaves 1 and 2.
        var row = new byte[portals.RowBytes];
        Assert.Equal(3, portals.DecodeRow(1, row));
        Assert.Equal([0x06, 0x00], row);

        // Leaf 2: a run (0; count 3 → 2·3 + 2 = 8; value 1), then a literal (1; 0, 1, 0).
        Assert.Equal(11, portals.DecodeRow(2, row));
        Assert.Equal([0xFF, 0x02], row);

        // Bits past the buffer are dropped; leaf 0 has an empty row.
        var shortRow = new byte[1];
        Assert.Equal(11, portals.DecodeRow(2, shortRow));
        Assert.Equal([0xFF], shortRow);
        Assert.Equal(0, portals.DecodeRow(0, row));
        Assert.Equal([0x00, 0x00], row);
    }

    [Fact]
    public void Read_LeavesPortalsNullWithoutPortalLeaves()
    {
        using var file = DataFile.Read(new MemoryStream(BuildWorld()));

        var model = Assert.Single(World.Read(file).Models);

        Assert.Null(model.Portals);
        Assert.Equal(0, model.PortalLeafCount);
    }

    [Fact]
    public void Read_RejectsALeafWithNegativePvsOffset()
    {
        var image = BuildWorld(portals: true, badPvsOffset: true);

        using var file = DataFile.Read(new MemoryStream(image));
        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    [Fact]
    public void Read_RejectsFacesWithoutMediums()
    {
        // The floor quad names medium 1, but the model carries no MEDIUMS entry.
        var image = BuildWorld(withMediums: false);

        using var file = DataFile.Read(new MemoryStream(image));
        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    [Fact]
    public void Read_RejectsNodesWithoutMediums()
    {
        using var file = DataFile.Read(new MemoryStream(WorldWithoutMediums()));

        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }


    // ReviewV3 F-2: a node cycle overflows the stack in PortalView.LinkFaces where it cannot
    // be caught, and a shared subtree takes exponential time — both are rejected at load.
    [Fact]
    public void Read_RejectsANodePointingAtItself()
    {
        using var file = DataFile.Read(new MemoryStream(WorldWithNodes(
            LeafNode(),
            InnerNode(front: 1, back: 0))));

        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    [Fact]
    public void Read_RejectsAnInnerNodeZero()
    {
        // Node 0 is the shared solid leaf: an inner node 0 with children 0 passes the
        // range checks and the cycle walk (child 0 is skipped), then hangs FindLeaf and
        // CombinedFlags. It must be rejected here.
        using var file = DataFile.Read(new MemoryStream(WorldWithNodes(
            InnerNode(front: 0, back: 0),
            InnerNode(front: 0, back: 0))));

        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    [Fact]
    public void Read_RejectsAnExcessivelyDeepChain()
    {
        // A 600-deep chain of inner nodes passes the range and cycle checks (every
        // node is visited once) but would overflow the runtime recursion. The data-based
        // cap (512, six times the measured install-data maximum of 77) rejects it here.
        var chain = Enumerable.Range(1, 600)
            .Select(i => InnerNode(front: i < 600 ? i + 1 : 0, back: 0))
            .ToArray();
        using var file = DataFile.Read(new MemoryStream(WorldWithNodes([LeafNode(), .. chain])));

        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    [Fact]
    // Node 3 is shared: reached from node 1 and again from node 2.
    public void Read_RejectsASharedInnerSubtree()
    {
        using var file = DataFile.Read(new MemoryStream(WorldWithNodes(
            LeafNode(),
            InnerNode(front: 2, back: 3),
            InnerNode(front: 3, back: 0),
            InnerNode(front: 0, back: 0))));

        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    // ReviewV10 F-2: the leaves' ranges of FACEINDICES could overlap, or one leaf hang under many nodes,
    // and the client linked every face of each: an .xw of 649 KB took 30 s.
    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(2, 2, false)]
    public void Read_RejectsLeavesThatListMoreFacesThanThereAre(int first, int second, bool reads)
    {
        using var file = DataFile.Read(new MemoryStream(WorldWithNodes(2, 2, [
            LeafNode(),
            InnerNode(front: 2, back: 3),
            LeafNode(first, 0),
            LeafNode(second, reads ? first : 0)])));
        if (reads) { Assert.Equal(2, Assert.Single(World.Read(file).Models).FaceIndices.Count); return; }
        Assert.Equal("The leaves list more faces than the 2 FACEINDICES.", Assert.Throws<InvalidDataException>(() => World.Read(file)).Message);
    }

    [Fact]
    public void Read_RejectsALeafUnderManyNodes()
    {
        using var file = DataFile.Read(new MemoryStream(WorldWithNodes(2, 2, [
            LeafNode(),
            InnerNode(front: 2, back: 3),
            InnerNode(front: 3, back: 0),
            LeafNode(2, 0)])));
        Assert.Throws<InvalidDataException>(() => World.Read(file));
    }

    // ReviewV11 F11-1: each face is built from its own corners; 1000 faces over one range of indices
    // in an .xw of 287 KB took 782 MB, and 10 000 of them all the memory.
    [Theory]
    [InlineData(2, 0, true)]
    [InlineData(2, 6, true)]
    [InlineData(2, 5, false)]
    public void Read_RejectsFacesThatMultiplyTheirIndices(int faces, int sharedIndices, bool reads)
    {
        using var file = DataFile.Read(new MemoryStream(WorldWithNodes(faces, 0, [], sharedIndices)));
        if (reads) { Assert.Equal(faces, Assert.Single(World.Read(file).Models).Faces.Count); return; }
        Assert.Equal("The faces have 6 corners over 5 VERTEXINDICES.", Assert.Throws<InvalidDataException>(() => World.Read(file)).Message);
    }

    private static byte[] WorldWithNodes(params byte[][] nodes) => WorldWithNodes(0, 0, nodes);

    // A world with caller-supplied BSP nodes over two planes (z = 212, then x = 0); every
    // InnerNode below splits on plane 1 (x = 0). Node 0 is the solid leaf, medium 0 is air. The faces
    // are triangles, each with its own three VERTEXINDICES; FACEINDICES names the first one.
    private static byte[] WorldWithNodes(int faces, int faceIndices, byte[][] nodes, int sharedIndices = 0)
    {
        var indices = sharedIndices > 0 ? sharedIndices : faces * 3;
        var model = TestNode.Dir(
            "BSPMODEL",
            0,
            TestNode.Leaf("VERSION", [], userData0: BspModel.Version),
            TestNode.Leaf("VERTICES", Floats(0, 0, 212, 1, 0, 212, 0, 1, 212), userData0: 3),
            TestNode.Leaf("VERTEXINDICES", Ints([.. Enumerable.Range(0, indices).Select(i => i % 3)]), userData0: indices),
            TestNode.Leaf("PLANES", Floats(0, 0, 1, -212, 1, 0, 0, 0), userData0: 2),
            TestNode.Leaf("MAPPINGS", Floats(0.25f, 0, 0, 0, 0, -0.25f, 0, 0), userData0: 1),
            TestNode.Leaf("FACES", [.. Enumerable.Range(0, faces).SelectMany(i =>
                (byte[])[.. Ints(-1, sharedIndices > 0 ? 0 : i * 3), .. Shorts(3, 0, 0, 0, 0, 0, 0, 0, 0, 0)])], userData0: faces, userData1: 0x200),
            TestNode.Leaf("SURFACES", SurfaceBuilder.Surface("WALL", SurfaceFlags.Lighting, [[new TestLayer("WALL_TEX")]]), userData0: 1),
            TestNode.Leaf("FACEINDICES", Ints(new int[faceIndices]), userData0: faceIndices),
            TestNode.Leaf("BSPNODES", [.. nodes.SelectMany(node => node)], userData0: nodes.Length),
            TestNode.Leaf("MEDIUMS", [.. Ints(0x103), .. Floats(0), .. Ints(0x8300), .. new byte[92]], userData0: 1));
        return DataFileBuilder.Build(
            true,
            TestNode.Dir("BSPMODELS", 1, model),
            TestNode.Leaf("OBJECTATTRIBS", [.. Node("", "", 1), .. Node("CLASSNAME", "WORLDSPAWN", 0)], userData0: 1));
    }

    private static byte[] LeafNode(int faces = 0, int firstFace = 0) =>
        [.. Shorts(0, faces, 0, 0), .. Ints(firstFace), .. Shorts(0, 0)];

    private static byte[] InnerNode(int front, int back) =>
        [.. Shorts(1, front, back, 0), .. Ints(0), .. Shorts(0, 0)];

    // One BSP model with a floor quad at z = 212 (the smallest model of Csd01.xw), two surfaces
    // (the second one with a chained second version), one 2x1 lightmap and one object. With
    // portals, the plane x = 0 splits the room into portal leaves 1 (x ≥ 0) and 2, joined by one
    // portal, user portal 5 (the floor quad's vertices stand in for its polygon).
    private static byte[] BuildWorld(int firstIndex = 0, bool portals = false, bool badPvsOffset = false, bool withMediums = true, byte[]? pages = null, int pageCount = 1, byte[]? lightmapData = null, byte[]? placementData = null, int lightmapCount = 1)
    {
        byte[] planes = portals ? Floats(0, 0, 1, -212, 1, 0, 0, 0) : Floats(0, 0, 1, -212);
        byte[] vertices = Floats(-196, 176, 212, 196, 176, 212, 196, -176, 212, -196, -176, 212);
        byte[] indices = Ints(0, 1, 2, 3);
        byte[] face = [.. Ints(-1, firstIndex), .. Shorts(4, 0, 1, 0x184, 0, 0, 1, 0, 0, 1)];
        byte[] mappings = Floats(0.25f, 0, 0, 2320, 0, -0.25f, 0, 1600);
        byte[] surfaces =
        [
            .. SurfaceBuilder.Surface("WALL", SurfaceFlags.Lighting, [[new TestLayer("WALL_TEX")]], new Dictionary<string, string> { ["OGR_NAME"] = "Test" }),
            .. SurfaceBuilder.Surface(
                "WATER",
                SurfaceFlags.Transparent,
                [[new TestLayer("Z_WHITE"), new TestLayer("WATERBUMP", RasterMode: RasterMode.AlphaBlend)]],
                next: SurfaceBuilder.Surface("WATER", SurfaceFlags.Transparent, [[new TestLayer("Z_WHITE")]])),
        ];
        byte[] lightmaps = lightmapData ?? [.. Ints(0x100, 0x20, 1, 6), 2, 1, .. Ints(0), 10, 20, 30, 40, 50, 60];
        byte[] placements = placementData ?? [32, 1, 0, 0, 1, 0];
        byte[] lightmapPages = pages ?? [.. Shorts(0x200, 0x200), .. Ints(4, 2, 1), .. Shorts(0), 1];
        byte[] objects = [.. Node("", "", 1), .. Node("CLASSNAME", "WORLDSPAWN", 0)];
        // Air, and the solid behind the floor.
        byte[] modelMediums = [.. Ints(0x103), .. Floats(0), .. Ints(0x8300), .. new byte[92], .. Ints(0x103), .. Floats(0), .. Ints(1), .. new byte[92]];
        List<TestNode> entries =
        [
            TestNode.Leaf("VERSION", [], userData0: BspModel.Version),
            TestNode.Leaf("PLANES", planes, userData0: planes.Length / 16),
            TestNode.Leaf("VERTICES", vertices, userData0: 4),
            TestNode.Leaf("VERTEXINDICES", indices, userData0: 4),
            TestNode.Leaf("FACES", face, userData0: 1, userData1: 0x200),
            TestNode.Leaf("MAPPINGS", mappings, userData0: 1),
            TestNode.Leaf("SURFACES", surfaces, userData0: 2),
            TestNode.Leaf("LIGHTMAPS2", lightmaps, userData0: lightmapCount),
            TestNode.Leaf("LIGHTMAPINFO2", placements, userData0: lightmapCount),
            TestNode.Leaf("LIGHTMAPCLUSTERS2", lightmapPages, userData0: pageCount),
        ];
        if (withMediums && !portals)
        {
            entries.Add(TestNode.Leaf("MEDIUMS", modelMediums, userData0: 2));
        }

        if (portals)
        {
            // Node 0 is the solid leaf (flag 1, portal leaf 0), node 1 splits by x, nodes 2 and 3 are
            // structural leaves (flags 3) of portal leaves 1 and 2.
            byte[] nodes =
            [
                .. Shorts(0, 0, 0, 0), .. Ints(0), .. Shorts(1, 0),
                .. Shorts(1, 2, 3, 0), .. Ints(0), .. Shorts(2, 0),
                .. Shorts(0, 0, 0, 1), .. Ints(0), .. Shorts(3, 1),
                .. Shorts(0, 0, 0, 1), .. Ints(0), .. Shorts(3, 2),
            ];
            // Air, and the solid behind the floor.
            byte[] mediums = [.. Ints(0x103), .. Floats(0), .. Ints(0x8300), .. new byte[92], .. Ints(0x103), .. Floats(0), .. Ints(1), .. new byte[92]];
            byte[] leaves =
            [
                .. Leaf(0, 0, 0, default, default, 0, 0, 0),
                .. Leaf(1, 1, 0, new Vector3(0, -176, 0), new Vector3(196, 176, 212), 0x8300, 0, 4),
                .. Leaf(1, 1, 1, new Vector3(-196, -176, 0), new Vector3(0, 176, 212), 0x8300, badPvsOffset ? unchecked((int)0x80000000) : 1, 9),
            ];
            byte[] portal = [.. Ints(0), 4, 0, .. Shorts(5, 1, 2, 3, 0, 0)];
            entries.AddRange(
                TestNode.Leaf("BSPNODES", nodes, userData0: 4, userData1: 0x200),
                TestNode.Leaf("MEDIUMS", mediums, userData0: 2),
                TestNode.Leaf("PORTALLEAVES2", leaves, userData0: 3),
                TestNode.Leaf("PORTALS", portal, userData0: 1),
                TestNode.Leaf("PORTALINDICES", Shorts(0, 0), userData0: 2),
                TestNode.Leaf("PVS", [0x0D, 0xB6, 0x00], userData0: 3));
        }

        var model = TestNode.Dir("BSPMODEL", 0, [.. entries]);
        return DataFileBuilder.Build(
            true,
            TestNode.Dir("BSPMODELS", 1, model),
            TestNode.Leaf("OBJECTATTRIBS", objects, userData0: 1));
    }

    // One inner BSP node and no MEDIUMS: the node rule fires before any leaf or face rule.
    private static byte[] WorldWithoutMediums()
    {
        var model = TestNode.Dir(
            "BSPMODEL",
            0,
            TestNode.Leaf("VERSION", [], userData0: BspModel.Version),
            TestNode.Leaf("VERTICES", [], userData0: 0),
            TestNode.Leaf("VERTEXINDICES", [], userData0: 0),
            TestNode.Leaf("PLANES", Floats(0, 0, 1, -212, 1, 0, 0, 0), userData0: 2),
            TestNode.Leaf("MAPPINGS", [], userData0: 0),
            TestNode.Leaf("FACES", [], userData0: 0, userData1: 0x200),
            TestNode.Leaf("SURFACES", [], userData0: 0),
            TestNode.Leaf("BSPNODES", [.. Shorts(1, 0, 0, 0), .. Ints(0), .. Shorts(0, 0)], userData0: 1));
        return DataFileBuilder.Build(
            true,
            TestNode.Dir("BSPMODELS", 1, model),
            TestNode.Leaf("OBJECTATTRIBS", [], userData0: 0));
    }

    // A PORTALLEAVES2 record, version 0x200: its two fog fields 0, set 1 unless it is leaf 0.
    private static byte[] Leaf(int set, int portalCount, int firstPortal, Vector3 min, Vector3 max, int mediumFlags, int pvsOffset, int pvsBits) =>
        [.. Shorts(0x200, 0, 0), .. Ints(set), .. Shorts(portalCount, firstPortal), .. Floats(min.X, min.Y, min.Z, max.X, max.Y, max.Z),
            .. Ints(mediumFlags, 0, pvsOffset, 0), .. Shorts(pvsBits, 0), .. new byte[8]];

    private static byte[] Padded(string text)
    {
        var chars = Encoding.ASCII.GetBytes(text);
        return [.. Ints(chars.Length), .. chars, .. Enumerable.Repeat((byte)' ', ((chars.Length + 3) & ~3) - chars.Length)];
    }

    private static byte[] Node(string key, string value, ushort children) =>
        [0x80, 0, 1, 0, .. Padded(key), .. Padded(value), .. Shorts(children)];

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
