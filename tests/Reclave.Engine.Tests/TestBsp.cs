using System.Buffers.Binary;
using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Tests;
using Reclave.Formats.Worlds;

namespace Reclave.Engine.Tests;

/// <summary>
/// A convex volume of a synthetic level (<see cref="TestBsp.Level"/>): planes with outward normals —
/// n·p + d is positive outside — the medium inside (<see cref="TestBsp.Solid"/>, water, glass) and the
/// surface of its faces.
/// </summary>
internal sealed record TestBrush(Plane[] Planes, int Medium = TestBsp.Solid, int Surface = TestBsp.WallSurface)
{
    /// <summary>An axis-aligned box.</summary>
    public static TestBrush Box(Vector3 min, Vector3 max, int medium = TestBsp.Solid, int surface = TestBsp.WallSurface) => new(
        [
            new Plane(1, 0, 0, -max.X), new Plane(-1, 0, 0, min.X),
            new Plane(0, 1, 0, -max.Y), new Plane(0, -1, 0, min.Y),
            new Plane(0, 0, 1, -max.Z), new Plane(0, 0, -1, min.Z),
        ],
        medium,
        surface);

    /// <summary>
    /// A ramp over x in [x0, x1], y in [y0, y1] from the floor up to a slope that rises from z0 at x0
    /// to z1 at x1.
    /// </summary>
    public static TestBrush Ramp(float x0, float x1, float y0, float y1, float z0, float z1)
    {
        var normal = Vector3.Normalize(new Vector3(-(z1 - z0), 0, x1 - x0));
        return new(
        [
            new Plane(normal, -Vector3.Dot(normal, new Vector3(x0, 0, z0))),
            new Plane(1, 0, 0, -x1), new Plane(-1, 0, 0, x0),
            new Plane(0, 1, 0, -y1), new Plane(0, -1, 0, y0),
            new Plane(0, 0, -1, 0),
        ]);
    }
}

/// <summary>
/// Synthetic BSP models written as the game stores them: a closed box room of six inward faces and
/// a tree that ends in one air leaf listing them all; behind every face is solid space (node 0).
/// </summary>
internal static class TestBsp
{
    public const int Air = 0;
    public const int Solid = 1;
    public const int Glass = 2;
    public const int Water = 3;
    public const int Sky = 4;

    /// <summary>Поверхности <see cref="Level"/>: стены, лестницы (USER0 = 1) и небо.</summary>
    public const int WallSurface = 0;
    public const int LadderSurface = 1;
    public const int SkySurface = 2;

    /// <summary>The room x, y in [−half, half], z in [0, height].</summary>
    public static BspModel Room(float half = 100, float height = 200) => World(Room(half, height, glassAt: null)).Models[0];

    /// <summary>The room with a pane of glass across it at y = <paramref name="glassAt"/>: the far side is a glass leaf.</summary>
    public static BspModel RoomWithGlass(float glassAt) => World(Room(100, 200, glassAt)).Models[0];

    /// <summary>A world whose model 0 is the room, with the pane of glass when <paramref name="glassAt"/> is set.</summary>
    public static World RoomWorld(float half = 100, float height = 200, float? glassAt = null) => World(Room(half, height, glassAt));

    /// <summary>The room with a path record: elements of sequences of keys.</summary>
    public static World RoomWorld(PathKey[][][] paths) => World([Room(100, 200, null)], Paths(paths));

    /// <summary>
    /// A world whose model 0 holds its floor only as a medium: above z = 0 is air, below it a
    /// PhysSolid leaf, and no face anywhere near — the clip bottom under the lava of Kam-Zara.
    /// A box rests there by the centre fallback alone, never touching a face. The two faces of
    /// the model (a ceiling at z = 200, one deep at z = -200) only give it bounds.
    /// </summary>
    public static World MediumFloorWorld(params TestNode[] models) => World([MediumFloor(), .. models]);

    private static TestNode MediumFloor()
    {
        // planes: 0 unused, 1 the floor (front is above), 2 the ceiling, 3 the deep face
        byte[] planes = Floats(0, 0, 0, 0, 0, 0, 1, 0, 0, 0, -1, 200, 0, 0, 1, 200);
        byte[] vertices = Floats(-100, -100, 200, -100, 100, 200, 100, 100, 200, 100, -100, 200,
            -100, -100, -200, 100, -100, -200, 100, 100, -200, -100, 100, -200);
        byte[] indices = Ints(0, 1, 2, 3, 4, 5, 6, 7);
        byte[] faces =
        [
            .. Ints(-1, 0), .. Shorts(4, 0, 0, BspFace.PhysicalFlag | BspFace.DrawnFlag, 2, 0, 1, Air, 0, 0),
            .. Ints(-1, 4), .. Shorts(4, 0, 0, BspFace.PhysicalFlag | BspFace.DrawnFlag, 3, 0, 1, Air, 0, 0),
        ];
        byte[] surfaces = SurfaceBuilder.Surface("WALL", SurfaceFlags.Lighting, [[new TestLayer("WALL_TEX")]]);
        byte[] mediums =
        [
            .. Medium(MediumFlags.Air | MediumFlags.Visible | MediumFlags.Navigation, 0.001f, 0.02f),
            .. Medium(MediumFlags.PhysSolid, 1, 1),
        ];

        // node 0 is solid space; node 1 splits at the floor into the air leaf 2 and the PhysSolid leaf 3.
        byte[] nodes =
        [
            .. Shorts(0, 0, 1, 0), .. Ints(0), .. Shorts(0, 0),
            .. Shorts(1, 2, 3, 0), .. Ints(0), .. Shorts(0, 0),
            .. Shorts(0, 1, Air, 1), .. Ints(0), .. Shorts(0, 0),
            .. Shorts(0, 1, 1, 1), .. Ints(1), .. Shorts(0, 0),
        ];
        return TestNode.Dir(
            "BSPMODEL",
            0,
            TestNode.Leaf("VERSION", [], userData0: BspModel.Version),
            TestNode.Leaf("PLANES", planes, userData0: 4),
            TestNode.Leaf("VERTICES", vertices, userData0: 8),
            TestNode.Leaf("VERTEXINDICES", indices, userData0: 8),
            TestNode.Leaf("FACES", faces, userData0: 2, userData1: 0x200),
            TestNode.Leaf("MAPPINGS", Floats(0.25f, 0, 0, 0, 0, -0.25f, 0, 0), userData0: 1),
            TestNode.Leaf("SURFACES", surfaces, userData0: 1),
            TestNode.Leaf("BSPNODES", nodes, userData0: 4, userData1: 0x200),
            TestNode.Leaf("FACEINDICES", Ints(0, 1), userData0: 2),
            TestNode.Leaf("MEDIUMS", mediums, userData0: 2));
    }

    /// <summary>The room as model 0, then <paramref name="models"/> from 1 on, and a path record.</summary>
    public static World RoomWorld(PathKey[][][] paths, params TestNode[] models) => World([Room(100, 200, null), .. models], Paths(paths));

    /// <summary>
    /// A model solid inside the brush and air around it (a platform, a door): every plane has air in
    /// front, and behind all of them is solid space.
    /// </summary>
    public static TestNode Block(TestBrush brush)
    {
        var planes = new List<Vector4> { default };
        planes.AddRange(brush.Planes.Select(plane => new Vector4(plane.Normal, plane.D)));
        var vertices = new List<Vector3>();
        var faces = new List<(int[] Indices, int Plane)>();
        for (var k = 0; k < brush.Planes.Length; k++)
        {
            if (BrushFace(brush, k) is { Length: >= 3 } polygon)
            {
                faces.Add(([.. Enumerable.Range(vertices.Count, polygon.Length)], k + 1));
                vertices.AddRange(polygon);
            }
        }

        // plane, front, back, parent, first face, flags, portal leaf; node 0 is solid space.
        var count = brush.Planes.Length;
        var nodes = new List<int[]> { new[] { 0, 0, Solid, 0, 0, 0, 0 } };
        for (var k = 1; k <= count; k++)
        {
            nodes.Add([k, count + k, k < count ? k + 1 : 0, k - 1, 0, 0, 0]);
        }

        // Each leaf lists every face in a range of its own, as the leaves of the game's worlds do.
        for (var k = 1; k <= count; k++)
        {
            nodes.Add([0, faces.Count, Air, k, (k - 1) * faces.Count, 0, 0]);
        }

        var indices = faces.SelectMany(face => face.Indices).ToArray();
        var faceBytes = new List<byte>();
        var firstIndex = 0;
        foreach (var (faceIndices, plane) in faces)
        {
            faceBytes.AddRange([.. Ints(-1, firstIndex), .. Shorts(faceIndices.Length, 0, brush.Surface, BspFace.PhysicalFlag | BspFace.DrawnFlag, plane, 0, brush.Medium, Air, 0, 0)]);
            firstIndex += faceIndices.Length;
        }

        byte[] surfaces =
        [
            .. SurfaceBuilder.Surface("WALL", SurfaceFlags.Lighting, [[new TestLayer("WALL_TEX")]]),
            .. SurfaceBuilder.Surface("*PHYSLADDER", SurfaceFlags.Lighting, [[new TestLayer("LADDER_TEX")]], user0: 1),
            .. SurfaceBuilder.Surface("SKY", SurfaceFlags.Sky, [[new TestLayer("SKY_TEX")]]),
        ];
        byte[] mediums =
        [
            .. Medium(MediumFlags.Air | MediumFlags.Visible | MediumFlags.Navigation, 0.001f, 0.02f),
            .. Medium(MediumFlags.Solid, 1, 1),
            .. Medium(MediumFlags.Glass | MediumFlags.Visible, 1, 1),
            .. Medium(MediumFlags.Liquid | MediumFlags.Visible, 1, 0.1f),
            .. Medium(MediumFlags.Solid | MediumFlags.Sky, 1, 1),
        ];
        return TestNode.Dir(
            "BSPMODEL",
            0,
            TestNode.Leaf("VERSION", [], userData0: BspModel.Version),
            TestNode.Leaf("PLANES", Floats([.. planes.SelectMany(p => new[] { p.X, p.Y, p.Z, p.W })]), userData0: planes.Count),
            TestNode.Leaf("VERTICES", Floats([.. vertices.SelectMany(v => new[] { v.X, v.Y, v.Z })]), userData0: vertices.Count),
            TestNode.Leaf("VERTEXINDICES", Ints(indices), userData0: indices.Length),
            TestNode.Leaf("FACES", [.. faceBytes], userData0: faces.Count, userData1: 0x200),
            TestNode.Leaf("MAPPINGS", Floats(0.25f, 0, 0, 0, 0, -0.25f, 0, 0), userData0: 1),
            TestNode.Leaf("SURFACES", surfaces, userData0: 3),
            TestNode.Leaf("BSPNODES", [.. nodes.SelectMany(n => (byte[])[.. Shorts(n[0], n[1], n[2], n[3]), .. Ints(n[4]), .. Shorts(n[5], n[6])])], userData0: nodes.Count, userData1: 0x200),
            TestNode.Leaf("FACEINDICES", Ints([.. Enumerable.Range(0, count * faces.Count).Select(i => i % faces.Count)]), userData0: count * faces.Count),
            TestNode.Leaf("MEDIUMS", mediums, userData0: 5));
    }

    public static World World(params TestNode[] models) => World(models, null);

    /// <summary>
    /// A world of three portal leaves along x for visibility (analysis/formats/pvs.md), above a floor at
    /// z = 0: A (x &lt; −100), B (−100 ≤ x &lt; 100) and C (x ≥ 100), joined by portals A–B and B–C; A
    /// sees A and B, B all three, C — by a short row, as four rows of the game are — only B: its own
    /// bit is the reader's to add. Below the floor is node 0, the solid leaf of portal leaf 0. No
    /// collision but the floor face.
    /// </summary>
    public static World Corridor(int userPortal = 0)
    {
        byte[] planes = Floats(0, 0, 1, 0, 0, 0, 1, 0, 1, 0, 0, 100, 1, 0, 0, -100);
        byte[] vertices = Floats(-300, -100, 0, 300, -100, 0, 300, 100, 0, -300, 100, 0,
            -100, -100, 0, -100, 100, 0, -100, 100, 200, -100, -100, 200,
            100, -100, 0, 100, 100, 0, 100, 100, 200, 100, -100, 200);
        byte[] indices = Ints(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11);
        byte[] face = [.. Ints(-1, 0), .. Shorts(4, 0, 0, BspFace.PhysicalFlag | BspFace.DrawnFlag, 0, 0, Solid, Air, 0, 0)];
        byte[] surfaces = SurfaceBuilder.Surface("WALL", SurfaceFlags.Lighting, [[new TestLayer("WALL_TEX")]]);
        byte[] mediums = [.. Medium(MediumFlags.Air | MediumFlags.Visible, 0.001f, 0.02f), .. Medium(MediumFlags.Solid, 1, 1)];

        // plane, front, back, parent, first face, flags, portal leaf: the floor (plane 1; plane 0 is the
        // face's — a node of plane 0 would be a leaf), then x = −100 splits A off, x = 100 C.
        byte[] nodes =
        [
            .. Shorts(0, 0, Solid, 0), .. Ints(0), .. Shorts(1, 0),
            .. Shorts(1, 2, 0, 0), .. Ints(0), .. Shorts(0, 0),
            .. Shorts(2, 3, 4, 1), .. Ints(0), .. Shorts(0, 0),
            .. Shorts(3, 5, 6, 2), .. Ints(0), .. Shorts(0, 0),
            .. Shorts(0, 0, Air, 2), .. Ints(0), .. Shorts(3, 1),
            .. Shorts(0, 0, Air, 3), .. Ints(0), .. Shorts(3, 3),
            .. Shorts(0, 0, Air, 3), .. Ints(0), .. Shorts(3, 2),
        ];

        // Rows as literals (1; three bits): A — leaves 1, 2; B — 1, 2, 3; C — 2 alone, four bits.
        byte[] pvs = [0x1D, 0x3D, 0x09];
        byte[] leaves =
        [
            .. PortalLeaf(0, 0, 0, default, default, 0, 0),
            .. PortalLeaf(1, 1, 0, new Vector3(-300, -100, 0), new Vector3(-100, 100, 200), 0, 8),
            .. PortalLeaf(1, 2, 1, new Vector3(-100, -100, 0), new Vector3(100, 100, 200), 1, 8),
            .. PortalLeaf(1, 1, 3, new Vector3(100, -100, 0), new Vector3(300, 100, 200), 2, 4),
        ];
        byte[] portals = [.. Ints(4), 4, 0, .. Shorts(userPortal, 2, 6, 4, 0, 0), .. Ints(8), 4, 0, .. Shorts(0, 3, 5, 6, 0, 0)];
        var model = TestNode.Dir(
            "BSPMODEL",
            0,
            TestNode.Leaf("VERSION", [], userData0: BspModel.Version),
            TestNode.Leaf("PLANES", planes, userData0: 4),
            TestNode.Leaf("VERTICES", vertices, userData0: 12),
            TestNode.Leaf("VERTEXINDICES", indices, userData0: 12),
            TestNode.Leaf("FACES", face, userData0: 1, userData1: 0x200),
            TestNode.Leaf("MAPPINGS", Floats(0.25f, 0, 0, 0, 0, -0.25f, 0, 0), userData0: 1),
            TestNode.Leaf("SURFACES", surfaces, userData0: 1),
            TestNode.Leaf("BSPNODES", nodes, userData0: 7, userData1: 0x200),
            TestNode.Leaf("FACEINDICES", Ints(0), userData0: 1),
            TestNode.Leaf("MEDIUMS", mediums, userData0: 2),
            TestNode.Leaf("PORTALLEAVES2", leaves, userData0: 4),
            TestNode.Leaf("PORTALS", portals, userData0: 2),
            TestNode.Leaf("PORTALINDICES", Shorts(0, 0, 1, 1), userData0: 4),
            TestNode.Leaf("PVS", pvs, userData0: pvs.Length));
        return World([model], null);
    }

    /// <summary>A world whose model 0 is a flat N-gon floor at z = 0 (plane 1): an N-gon past
    /// 255 non-collinear vertices overflowed the old fixed physics scratch.</summary>
    public static World FanWorld(int vertices)
    {
        byte[] planes = Floats(0, 0, 0, 0, 0, 0, 1, 0);
        var points = new List<float>(3 * vertices);
        for (var k = 0; k < vertices; k++)
        {
            // Clockwise seen from above, like the room floor: the normal (+z) side is inside.
            var angle = -2 * MathF.PI * k / vertices;
            points.Add(100 * MathF.Cos(angle));
            points.Add(100 * MathF.Sin(angle));
            points.Add(0);
        }

        byte[] face = [.. Ints(-1, 0), .. Shorts(vertices, 0, 0, BspFace.PhysicalFlag | BspFace.DrawnFlag, 1, 0, Solid, Air, 0, 0)];
        byte[] surfaces = SurfaceBuilder.Surface("WALL", SurfaceFlags.Lighting, [[new TestLayer("WALL_TEX")]]);
        byte[] mediums = [.. Medium(MediumFlags.Air | MediumFlags.Visible, 0.001f, 0.02f), .. Medium(MediumFlags.Solid, 1, 1)];
        byte[] nodes =
        [
            .. Shorts(0, 0, Solid, 0), .. Ints(0), .. Shorts(1, 0),
            .. Shorts(1, 2, 0, 0), .. Ints(0), .. Shorts(0, 0),
            .. Shorts(0, 1, Air, 1), .. Ints(0), .. Shorts(0, 0),
        ];
        var model = TestNode.Dir(
            "BSPMODEL",
            0,
            TestNode.Leaf("VERSION", [], userData0: BspModel.Version),
            TestNode.Leaf("PLANES", planes, userData0: 2),
            TestNode.Leaf("VERTICES", Floats([.. points]), userData0: vertices),
            TestNode.Leaf("VERTEXINDICES", Ints([.. Enumerable.Range(0, vertices)]), userData0: vertices),
            TestNode.Leaf("FACES", face, userData0: 1, userData1: 0x200),
            TestNode.Leaf("MAPPINGS", Floats(0.25f, 0, 0, 0, 0, -0.25f, 0, 0), userData0: 1),
            TestNode.Leaf("SURFACES", surfaces, userData0: 1),
            TestNode.Leaf("BSPNODES", nodes, userData0: 3, userData1: 0x200),
            TestNode.Leaf("FACEINDICES", Ints(0), userData0: 1),
            TestNode.Leaf("MEDIUMS", mediums, userData0: 2));
        return World([model], null);
    }

    // A PORTALLEAVES2 record, version 0x200: fog fields 0, the leaf's set, portals, box, the row's offset and bits.
    private static byte[] PortalLeaf(int set, int portalCount, int firstPortal, Vector3 min, Vector3 max, int pvsOffset, int pvsBits) =>
        [.. Shorts(0x200, 0, 0), .. Ints(set), .. Shorts(portalCount, firstPortal), .. Floats(min.X, min.Y, min.Z, max.X, max.Y, max.Z),
            .. Ints(0x8300, 0, pvsOffset, 0), .. Shorts(pvsBits, 0), .. new byte[8]];

    /// <summary>
    /// A level as model 0: the room x, y in [−half, half], z in [0, height] with convex brushes inside —
    /// solid blocks, steps, ramps, ladders, water — and the objects in OBJECTATTRIBS, a worldspawn
    /// first (only a worldspawn when none are given).
    /// </summary>
    public static World Level(float half, float height, IReadOnlyList<TestBrush> brushes, params (string Key, string Value)[][] objects) =>
        World([LevelModel(half, height, brushes)], null, objects.Length == 0 ? null : objects);
    public static World NavigableLevel(float half, float height, TestNode navigation) =>
        World([LevelModel(half, height, [])], null, navigation: navigation);

    /// <summary>The room with objects of its own in OBJECTATTRIBS, a worldspawn first.</summary>
    public static World RoomWorld(params (string Key, string Value)[][] objects) => World([Room(100, 200, null)], null, objects);

    private static World World(TestNode[] models, byte[]? paths, (string Key, string Value)[][]? placed = null, TestNode? navigation = null)
    {
        placed ??= [[("CLASSNAME", "WORLDSPAWN")]];
        byte[] objects = [.. placed.SelectMany(keys => (byte[])[.. Node("", "", (ushort)keys.Length), .. keys.SelectMany(key => Node(key.Key, key.Value, 0))])];
        TestNode[] nodes = paths is null
            ? [TestNode.Dir("BSPMODELS", models.Length, models), TestNode.Leaf("OBJECTATTRIBS", objects, userData0: placed.Length)]
            : [TestNode.Dir("BSPMODELS", models.Length, models), TestNode.Dir("RESOURCES", 1, TestNode.Leaf("RESOURCE", paths)), TestNode.Leaf("OBJECTATTRIBS", objects, userData0: placed.Length)];
        if (navigation is not null) { nodes = [.. nodes, navigation]; }
        var image = DataFileBuilder.Build(true, nodes);
        using var file = DataFile.Read(new MemoryStream(image));
        return Formats.Worlds.World.Read(file);
    }

    // A path record (analysis/formats/paths.md): version, count, offsets, then elements.
    private static byte[] Paths(PathKey[][][] elements)
    {
        var bodies = elements.Select(sequences =>
        {
            var body = new List<byte>();
            body.AddRange(Ints(PathLibrary.Version, sequences.Length));
            foreach (var keys in sequences)
            {
                body.AddRange(Ints(keys.Length));
                foreach (var key in keys)
                {
                    body.AddRange(Floats(key.Time, key.Position.X, key.Position.Y, key.Position.Z, key.Rotation.X, key.Rotation.Y, key.Rotation.Z, key.Rotation.W));
                }
            }

            return (byte[])[.. Ints(body.Count), .. body];
        }).ToArray();
        var record = new List<byte>(Ints(PathLibrary.Version, elements.Length));
        var offset = 8 + (4 * elements.Length);
        foreach (var body in bodies)
        {
            record.AddRange(Ints(offset));
            offset += body.Length;
        }

        foreach (var body in bodies)
        {
            record.AddRange(body);
        }

        return [.. record];
    }

    private static TestNode Room(float half, float height, float? glassAt)
    {
        // Plane 0 is never used; the inside is in front of each plane.
        var planes = new List<Vector4>
        {
            default,
            new(0, 0, 1, 0),
            new(0, 0, -1, height),
            new(1, 0, 0, half),
            new(-1, 0, 0, half),
            new(0, 1, 0, half),
            new(0, -1, 0, half),
        };
        var h = half;
        var vertices = new List<Vector3>
        {
            // floor z = 0, ceiling z = height
            new(-h, -h, 0), new(-h, h, 0), new(h, h, 0), new(h, -h, 0),
            new(-h, -h, height), new(h, -h, height), new(h, h, height), new(-h, h, height),
        };

        // Clockwise seen from inside (the normal's side).
        int[][] faces =
        [
            [0, 1, 2, 3], // floor, normal +z
            [4, 5, 6, 7], // ceiling, normal −z
            [0, 4, 7, 1], // x = −h, normal +x
            [3, 2, 6, 5], // x = +h, normal −x
            [0, 3, 5, 4], // y = −h, normal +y
            [1, 7, 6, 2], // y = +h, normal −y
        ];
        var facePlanes = new List<int> { 1, 2, 3, 4, 5, 6 };
        var faceMedia = new List<int> { Solid, Solid, Solid, Solid, Solid, Solid };
        // plane, front, back, parent, first face, flags, portal leaf
        List<int[]> nodes = [[0, 0, Solid, 0, 0, 0, 0]];
        for (var p = 1; p <= 6; p++)
        {
            nodes.Add([p, p + 1, 0, p - 1, 0, 0, 0]);
        }

        var faceList = new List<int>();
        if (glassAt is { } g)
        {
            // A pane facing −y at y = g: the room splits into the air leaf in front and a glass leaf behind.
            planes.Add(new Vector4(0, -1, 0, g));
            vertices.AddRange([new Vector3(-h, g, 0), new Vector3(-h, g, height), new Vector3(h, g, height), new Vector3(h, g, 0)]);
            faces = [.. faces, [8, 9, 10, 11]];
            facePlanes.Add(7);
            faceMedia.Add(Glass);
            nodes.Add([7, 8, 9, 7, 0, 0, 0]);
            nodes.Add([0, 7, Air, 7, 0, 0, 0]);
            nodes.Add([0, 0, Glass, 7, 7, 0, 0]);
            faceList.AddRange([0, 1, 2, 3, 4, 5, 6]);
        }
        else
        {
            nodes.Add([0, 6, Air, 6, 0, 0, 0]);
            faceList.AddRange([0, 1, 2, 3, 4, 5]);
        }

        var indices = faces.SelectMany(face => face).ToArray();
        var faceBytes = new List<byte>();
        var first = 0;
        for (var i = 0; i < faces.Length; i++)
        {
            faceBytes.AddRange([.. Ints(-1, first), .. Shorts(faces[i].Length, 0, 0, BspFace.PhysicalFlag | BspFace.DrawnFlag, facePlanes[i], 0, faceMedia[i], Air, 0, 0)]);
            first += faces[i].Length;
        }

        byte[] surfaces = SurfaceBuilder.Surface("WALL", SurfaceFlags.Lighting, [[new TestLayer("WALL_TEX")]]);
        byte[] mediums =
        [
            .. Medium(MediumFlags.Air | MediumFlags.Visible | MediumFlags.Navigation, 0.001f, 0.02f),
            .. Medium(MediumFlags.Solid, 1, 1),
            .. Medium(MediumFlags.Glass | MediumFlags.Visible, 1, 1),
        ];
        return TestNode.Dir(
            "BSPMODEL",
            0,
            TestNode.Leaf("VERSION", [], userData0: BspModel.Version),
            TestNode.Leaf("PLANES", Floats([.. planes.SelectMany(p => new[] { p.X, p.Y, p.Z, p.W })]), userData0: planes.Count),
            TestNode.Leaf("VERTICES", Floats([.. vertices.SelectMany(v => new[] { v.X, v.Y, v.Z })]), userData0: vertices.Count),
            TestNode.Leaf("VERTEXINDICES", Ints(indices), userData0: indices.Length),
            TestNode.Leaf("FACES", [.. faceBytes], userData0: faces.Length, userData1: 0x200),
            TestNode.Leaf("MAPPINGS", Floats(0.25f, 0, 0, 0, 0, -0.25f, 0, 0), userData0: 1),
            TestNode.Leaf("SURFACES", surfaces, userData0: 1),
            TestNode.Leaf("BSPNODES", [.. nodes.SelectMany(n => (byte[])[.. Shorts(n[0], n[1], n[2], n[3]), .. Ints(n[4]), .. Shorts(n[5], n[6])])], userData0: nodes.Count, userData1: 0x200),
            TestNode.Leaf("FACEINDICES", Ints([.. faceList]), userData0: faceList.Count),
            TestNode.Leaf("MEDIUMS", mediums, userData0: 3));
    }

    // The room's six planes as in Room, then the brushes: each cuts the air leaves its box can reach
    // into air in front of its planes and its medium behind all of them (solid space is node 0). The
    // leaves' boxes follow the axis-aligned cuts, so the tree stays small. Every leaf that is not
    // solid lists every face; the physics tests each face by its own polygon.
    private static TestNode LevelModel(float half, float height, IReadOnlyList<TestBrush> brushes)
    {
        var planes = new List<Vector4>
        {
            default,
            new(0, 0, 1, 0),
            new(0, 0, -1, height),
            new(1, 0, 0, half),
            new(-1, 0, 0, half),
            new(0, 1, 0, half),
            new(0, -1, 0, half),
        };
        var h = half;
        var vertices = new List<Vector3>
        {
            new(-h, -h, 0), new(-h, h, 0), new(h, h, 0), new(h, -h, 0),
            new(-h, -h, height), new(h, -h, height), new(h, h, height), new(-h, h, height),
        };
        var faces = new List<(int[] Indices, int Plane, int Medium, int Surface)>
        {
            ([0, 1, 2, 3], 1, Solid, WallSurface),
            ([4, 5, 6, 7], 2, Solid, WallSurface),
            ([0, 4, 7, 1], 3, Solid, WallSurface),
            ([3, 2, 6, 5], 4, Solid, WallSurface),
            ([0, 3, 5, 4], 5, Solid, WallSurface),
            ([1, 7, 6, 2], 6, Solid, WallSurface),
        };

        // plane, front (face count of a leaf), back (medium of a leaf), parent, first face, flags, portal leaf
        var nodes = new List<int[]> { new[] { 0, 0, Solid, 0, 0, 0, 0 } };
        for (var p = 1; p <= 6; p++)
        {
            nodes.Add([p, p + 1, 0, p - 1, 0, 0, 0]);
        }

        nodes.Add([0, 0, Air, 6, 0, 0, 0]);
        var leaves = new List<(int Node, Box3 Bounds)> { (7, new Box3(new Vector3(-h, -h, 0), new Vector3(h, h, height))) };
        foreach (var brush in brushes)
        {
            var first = planes.Count;
            foreach (var plane in brush.Planes)
            {
                planes.Add(new Vector4(plane.Normal, plane.D));
            }

            for (var k = 0; k < brush.Planes.Length; k++)
            {
                if (BrushFace(brush, k) is { Length: >= 3 } polygon)
                {
                    faces.Add(([.. Enumerable.Range(vertices.Count, polygon.Length)], first + k, brush.Medium, brush.Surface));
                    vertices.AddRange(polygon);
                }
            }

            var kept = new List<(int Node, Box3 Bounds)>();
            foreach (var (leaf, bounds) in leaves)
            {
                if (brush.Planes.Any(plane => Distances(plane, bounds).Min >= 0))
                {
                    kept.Add((leaf, bounds));
                    continue;
                }

                // The cutting planes, the region behind each shrinking where the cut is axis-aligned.
                var cuts = new List<(int Plane, Box3 Front)>();
                var region = bounds;
                for (var k = 0; k < brush.Planes.Length; k++)
                {
                    var (min, max) = Distances(brush.Planes[k], region);
                    if (max > 0 && min < 0)
                    {
                        cuts.Add((first + k, Clip(region, brush.Planes[k], front: true)));
                        region = Clip(region, brush.Planes[k], front: false);
                    }
                }

                var parent = nodes[leaf][3];
                var node = leaf;
                if (cuts.Count == 0)
                {
                    nodes[leaf] = [0, 0, brush.Medium, parent, 0, 0, 0];
                    continue;
                }

                for (var c = 0; c < cuts.Count; c++)
                {
                    var frontLeaf = nodes.Count;
                    nodes.Add([0, 0, Air, node, 0, 0, 0]);
                    kept.Add((frontLeaf, cuts[c].Front));
                    int back;
                    if (c < cuts.Count - 1)
                    {
                        back = nodes.Count;
                        nodes.Add([0, 0, Air, node, 0, 0, 0]);
                    }
                    else if (brush.Medium == Solid)
                    {
                        back = 0;
                    }
                    else
                    {
                        back = nodes.Count;
                        nodes.Add([0, 0, brush.Medium, node, 0, 0, 0]);
                    }

                    nodes[node] = [cuts[c].Plane, frontLeaf, back, parent, 0, 0, 0];
                    parent = node;
                    node = back;
                }
            }

            leaves = kept;
        }

        var leafCount = 0;
        foreach (var n in nodes.Skip(1))
        {
            if (n[0] == 0)
            {
                n[1] = faces.Count;
                n[4] = leafCount++ * faces.Count;
            }
        }

        var indices = faces.SelectMany(face => face.Indices).ToArray();
        var faceBytes = new List<byte>();
        var firstIndex = 0;
        foreach (var (faceIndices, plane, medium, surface) in faces)
        {
            faceBytes.AddRange([.. Ints(-1, firstIndex), .. Shorts(faceIndices.Length, 0, surface, BspFace.PhysicalFlag | BspFace.DrawnFlag, plane, 0, medium, Air, 0, 0)]);
            firstIndex += faceIndices.Length;
        }

        byte[] surfaces =
        [
            .. SurfaceBuilder.Surface("WALL", SurfaceFlags.Lighting, [[new TestLayer("WALL_TEX")]]),
            .. SurfaceBuilder.Surface("*PHYSLADDER", SurfaceFlags.Lighting, [[new TestLayer("LADDER_TEX")]], user0: 1),
            .. SurfaceBuilder.Surface("SKY", SurfaceFlags.Sky, [[new TestLayer("SKY_TEX")]]),
        ];
        byte[] mediums =
        [
            .. Medium(MediumFlags.Air | MediumFlags.Visible | MediumFlags.Navigation, 0.001f, 0.02f),
            .. Medium(MediumFlags.Solid, 1, 1),
            .. Medium(MediumFlags.Glass | MediumFlags.Visible, 1, 1),
            .. Medium(MediumFlags.Liquid | MediumFlags.Visible, 1, 0.1f),
            .. Medium(MediumFlags.Solid | MediumFlags.Sky, 1, 1),
        ];
        return TestNode.Dir(
            "BSPMODEL",
            0,
            TestNode.Leaf("VERSION", [], userData0: BspModel.Version),
            TestNode.Leaf("PLANES", Floats([.. planes.SelectMany(p => new[] { p.X, p.Y, p.Z, p.W })]), userData0: planes.Count),
            TestNode.Leaf("VERTICES", Floats([.. vertices.SelectMany(v => new[] { v.X, v.Y, v.Z })]), userData0: vertices.Count),
            TestNode.Leaf("VERTEXINDICES", Ints(indices), userData0: indices.Length),
            TestNode.Leaf("FACES", [.. faceBytes], userData0: faces.Count, userData1: 0x200),
            TestNode.Leaf("MAPPINGS", Floats(0.25f, 0, 0, 0, 0, -0.25f, 0, 0), userData0: 1),
            TestNode.Leaf("SURFACES", surfaces, userData0: 3),
            TestNode.Leaf("BSPNODES", [.. nodes.SelectMany(n => (byte[])[.. Shorts(n[0], n[1], n[2], n[3]), .. Ints(n[4]), .. Shorts(n[5], n[6])])], userData0: nodes.Count, userData1: 0x200),
            TestNode.Leaf("FACEINDICES", Ints([.. Enumerable.Range(0, leafCount * faces.Count).Select(i => i % faces.Count)]), userData0: leafCount * faces.Count),
            TestNode.Leaf("MEDIUMS", mediums, userData0: 5));
    }

    // The polygon of a brush's plane: a large square on it cut down to the part behind the other
    // planes, clockwise seen from the normal's side, as the game stores faces.
    private static Vector3[]? BrushFace(TestBrush brush, int k)
    {
        var plane = brush.Planes[k];
        var n = plane.Normal;
        var u = Vector3.Normalize(Vector3.Cross(MathF.Abs(n.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX, n));
        var v = Vector3.Cross(n, u);
        var center = -plane.D * n;
        const float Size = 100_000;
        var polygon = new List<Vector3>
        {
            center + ((-u - v) * Size), center + ((u - v) * Size), center + ((u + v) * Size), center + ((-u + v) * Size),
        };
        for (var j = 0; j < brush.Planes.Length && polygon.Count >= 3; j++)
        {
            if (j != k)
            {
                polygon = ClipBehind(polygon, brush.Planes[j]);
            }
        }

        var area = Vector3.Zero;
        for (var i = 1; i + 1 < polygon.Count; i++)
        {
            area += Vector3.Cross(polygon[i] - polygon[0], polygon[i + 1] - polygon[0]);
        }

        if (polygon.Count < 3 || area.Length() < 0.01f)
        {
            return null;
        }

        polygon.Reverse();
        return [.. polygon];
    }

    // Keeps the part of a polygon where n·p + d ≤ 0 (Sutherland–Hodgman).
    private static List<Vector3> ClipBehind(List<Vector3> polygon, Plane plane)
    {
        var result = new List<Vector3>();
        for (var i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            var da = Plane.DotCoordinate(plane, a);
            var db = Plane.DotCoordinate(plane, b);
            if (da <= 0)
            {
                result.Add(a);
            }

            if ((da < 0 && db > 0) || (da > 0 && db < 0))
            {
                result.Add(Vector3.Lerp(a, b, da / (da - db)));
            }
        }

        return result;
    }

    // The range of n·p + d over a box's corners.
    private static (float Min, float Max) Distances(Plane plane, in Box3 box)
    {
        var min = float.MaxValue;
        var max = float.MinValue;
        for (var corner = 0; corner < 8; corner++)
        {
            var p = new Vector3((corner & 1) == 0 ? box.Min.X : box.Max.X, (corner & 2) == 0 ? box.Min.Y : box.Max.Y, (corner & 4) == 0 ? box.Min.Z : box.Max.Z);
            var d = Plane.DotCoordinate(plane, p);
            min = MathF.Min(min, d);
            max = MathF.Max(max, d);
        }

        return (min, max);
    }

    // A box cut by an axis-aligned plane to one side; an oblique plane leaves it as it is.
    private static Box3 Clip(in Box3 box, Plane plane, bool front)
    {
        var n = plane.Normal;
        var axis = MathF.Abs(n.X) == 1 ? 0 : MathF.Abs(n.Y) == 1 ? 1 : MathF.Abs(n.Z) == 1 ? 2 : -1;
        if (axis < 0)
        {
            return box;
        }

        var sign = axis switch { 0 => n.X, 1 => n.Y, _ => n.Z };
        var at = -plane.D / sign;
        var min = box.Min;
        var max = box.Max;

        // In front of +x is x > at, of −x is x < at.
        var keepAbove = (sign > 0) == front;
        switch (axis)
        {
            case 0:
                (min.X, max.X) = keepAbove ? (MathF.Max(min.X, at), max.X) : (min.X, MathF.Min(max.X, at));
                break;
            case 1:
                (min.Y, max.Y) = keepAbove ? (MathF.Max(min.Y, at), max.Y) : (min.Y, MathF.Min(max.Y, at));
                break;
            default:
                (min.Z, max.Z) = keepAbove ? (MathF.Max(min.Z, at), max.Z) : (min.Z, MathF.Min(max.Z, at));
                break;
        }

        return new Box3(min, max);
    }

    private static byte[] Medium(MediumFlags flags, float density, float thickness)
    {
        var bytes = new byte[104];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, 0x103);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), (uint)flags);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(12), density);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(16), thickness);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20), 0xFFFFFFFF);
        return bytes;
    }

    private static byte[] Node(string key, string value, ushort children) =>
        [0x80, 0, 1, 0, .. SurfaceBuilder.String(key), .. SurfaceBuilder.String(value), .. Shorts(children)];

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
