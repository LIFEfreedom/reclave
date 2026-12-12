using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Tests;
using Reclave.Formats.Worlds;
using Reclave.Rendering;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// Объёмный туман BSP (analysis/engine/fog-volumes.md) без GPU: чтение FOGPORTALS, туман вдоль пути
/// по среде, выбор туманных порталов по стороне камеры и видимости соседа, путь clipfog через дерево.
/// Синтетический мир — коридор из трёх листьев вдоль x (A | B | C, порталы на x = −100 и x = 100), лист
/// B в туманной среде, оба его портала с туманными порталами. Стенд снимков настоящих уровней —
/// <see cref="TheBenchPicksSpotsAndShootsThemOnRequest"/>.
/// </summary>
public sealed class FogVolumeTests
{
    private const uint FogColor = 0xFF336600;
    private const float Density = 1;
    private const float InverseAttenuation = 0.01f;

    [Fact]
    public void TheWorldReadsTheFogPortalsAndThePortalsNameThem()
    {
        var portals = FogCorridor().Models[0].Portals!;
        Assert.Equal([1, 2], portals.Portals.Select(p => p.FogPortal));
        Assert.Equal(
            [new BspFogPortal(0, 0, 0, 0), new BspFogPortal(12, 4, 0, 1), new BspFogPortal(16, 4, 1, 2)],
            portals.FogPortals.Portals);
        Assert.Equal([new BspFogPortalFace(12, 4), new BspFogPortalFace(16, 3), new BspFogPortalFace(19, 3)], portals.FogPortals.Faces);
    }

    [Fact]
    public void AFogPortalFaceOutsideItsPortalsVerticesIsRejected()
    {
        // The second fog portal's first face takes vertex 15, the first portal's.
        var error = Assert.Throws<InvalidDataException>(() => FogCorridor(badFaceVertex: 15));
        Assert.Contains("outside its portal", error.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() => FogCorridor(portalFog: 3));
    }

    [Fact]
    public void EachFogPortalRangeIsChecked()
    {
        // ReviewV9 F9-11: of the checks of FOGPORTALS only the low end of a face's vertices had a test.
        // Vertices past the world's 20, faces past the 3 there are, indices past the 22, a face of two
        // vertices, and the high end of a face past its portal's vertices.
        Rejected("Fog portal references out of range.", [0, 0, 0, 0, 12, 4, 0, 1, 16, 5, 1, 2], null);
        Rejected("Fog portal references out of range.", [0, 0, 0, 0, 12, 4, 0, 1, 16, 4, 1, 3], null);
        Rejected("Fog portal face references out of range.", null, [12, 4, 16, 3, 19, 4]);
        Rejected("Fog portal face references out of range.", null, [12, 4, 16, 3, 19, 2]);
        Rejected("Fog portal face vertex 19 outside its portal.", [0, 0, 0, 0, 12, 4, 0, 1, 16, 3, 1, 2], null);
        // A face no portal names is not one the engine draws: it may be anything.
        Assert.Equal(4, FogCorridor(fogFaceInts: [12, 4, 16, 3, 19, 3, 99, 0]).Models[0].Portals!.FogPortals.Faces.Count);

        static void Rejected(string message, int[]? portals, int[]? faces) =>
            Assert.Equal(message, Assert.Throws<InvalidDataException>(() => FogCorridor(fogPortalInts: portals, fogFaceInts: faces)).Message);
    }

    [Fact]
    public void AWorldWithoutFogPortalsHasNone()
    {
        var portals = TestBsp.Corridor().Models[0].Portals!;
        Assert.Empty(portals.FogPortals.Portals);
        Assert.All(portals.Portals, p => Assert.Equal(0, p.FogPortal));
        Assert.Null(FogVolumes.Of(TestBsp.Corridor().Models[0]));
    }

    [Fact]
    public void TheAmountIsTheLengthTimesTheMeanThicknessAndTheDensity()
    {
        var medium = Medium();
        // On the plane and below it the layer is whole: 300 units at density 1 → 300 · 1 · 1 / 512.
        Assert.Equal(300 * Density / 512, medium.Amount(new Vector3(0, 0, -50), new Vector3(300, 0, -50)), 4);
        Assert.Equal(300 * Density / 512, medium.Amount(new Vector3(0, 0, 0), new Vector3(300, 0, 0)), 4);
        // Halfway up the layer (z = 50, attenuation 100) both ends hold half of it.
        Assert.Equal(300 * 0.5f * Density / 512, medium.Amount(new Vector3(0, 0, 50), new Vector3(300, 0, 50)), 4);
        // The eye above the top: the path ends where it leaves the layer, z = 100.
        Assert.Equal(100 * 0.5f * Density / 512, medium.Amount(new Vector3(0, 0, 0), new Vector3(0, 0, 300)), 4);
        // A vertex above the top and the eye below: only the eye end moves, so the whole path counts.
        var expected = Vector3.Distance(new(0, 0, 150), new(0, 0, 50)) * ((0 + 0.5f) / 2) * Density / 512;
        Assert.Equal(expected, medium.Amount(new Vector3(0, 0, 150), new Vector3(0, 0, 50)), 4);
        // Both above the top: nothing.
        Assert.Equal(0, medium.Amount(new Vector3(0, 0, 200), new Vector3(500, 0, 300)));
    }

    [Fact]
    public void ThePathColorCutsTheClampedAmountToAByte()
    {
        var medium = Medium();
        var color = medium.PathColor(new Vector3(0, 0, 0), new Vector3(100, 0, 0));
        Assert.Equal((uint)(int)(100 * Density / 512 * 255), color >> 24);
        Assert.Equal(FogColor & 0xFFFFFF, color & 0xFFFFFF);
        Assert.Equal(255u, medium.PathColor(new Vector3(0, 0, 0), new Vector3(10000, 0, 0)) >> 24);
    }

    [Fact]
    public void PiecesCombineByStepsOfTheEyeSidesAlpha()
    {
        Assert.Equal(0x40102030u, FogMedium.Combine(0x40102030, 0x00FFFFFF));
        Assert.Equal(0xFF0A0B0Cu, FogMedium.Combine(0x40102030, 0xFF0A0B0C));
        // Step 0x20: red 0x10 → 0x80 is cut to 0x30, green 0x20 → 0x28 arrives, blue 0x30 → 0x00 is cut to 0x10.
        Assert.Equal(0x60302810u, FogMedium.Combine(0x40102030, 0x20802800));
        Assert.Equal(0xFF102030u, FogMedium.Combine(0xF0102030, 0x20102030));
    }

    [Fact]
    public void TheSoftwareTableCoordinateIsTheTexelCentreOfTheAlpha()
    {
        Assert.Equal(0.5f / 8, FogMedium.TableCoordinate(0, 8), 6);
        Assert.Equal(7.5f / 8, FogMedium.TableCoordinate(255, 8), 5);
        Assert.Equal(((127 / 255f * 7) + 0.5f) / 8, FogMedium.TableCoordinate(127, 8), 5);
    }

    [Fact]
    public void TheFogLeafHasItsFacesAndBothFogPortals()
    {
        var fog = FogVolumes.Of(FogCorridor().Models[0])!;
        var leaf = Assert.Single(fog.Leaves);
        Assert.Equal(2, leaf.Leaf);
        Assert.Equal([0], leaf.Faces);
        Assert.Equal([0, 1], leaf.Portals);
        Assert.Equal(Medium(), leaf.Medium);
    }

    [Fact]
    public void InsideTheLeafBothPortalsAreDrawnOverTheFaces()
    {
        var fog = FogVolumes.Of(FogCorridor().Models[0])!;
        var output = new FogVolumeGeometry();
        var eye = new Vector3(0, 0, 50);
        fog.Build(eye, null, output);
        Assert.Equal((1, 2), (output.Leaves, output.Portals));
        // The floor: four vertices, two triangles; the portals: one quad and two triangles.
        Assert.Equal(6, output.Indices(FogPass.Faces).Count);
        Assert.Equal(12, output.Indices(FogPass.Portals).Count);
        Assert.Empty(output.Indices(FogPass.AddedFaces));
        Assert.Equal(4 + 4 + 4, output.Vertices.Count);
        foreach (var vertex in output.Vertices)
        {
            Assert.Equal(FogColor | 0xFF000000, vertex.Color);
            Assert.Equal(Medium().Amount(vertex.Position, eye), vertex.TableCoordinate, 6);
        }
    }

    [Fact]
    public void ACurvedBrushInTheFogLeafGetsTheFogOfItsDrawnGrid()
    {
        // Brush 0 lies in B, the fog leaf; brush 1 in C, outside the fog. 100C42D0 / 100C2AE0: the
        // faces of a curved brush in a fog leaf get the same pass as the leaf's faces (Outland_Wastes roots).
        var model = FogCorridor(splineXs: [0, 200]).Models[0];
        var fog = FogVolumes.Of(model)!;
        Assert.Equal([0], Assert.Single(fog.Leaves).Splines);

        var asked = new List<(int Brush, int Face)>();
        bool Source(int brush, int face, SplineGrid grid)
        {
            asked.Add((brush, face));
            model.SplineBrushes[brush].Tessellate(face, 0.5f, grid);
            return true;
        }

        var output = new FogVolumeGeometry();
        var eye = new Vector3(0, 0, 150);
        fog.Build(eye, null, output, Source);
        Assert.Equal([(0, 0)], asked);
        var grid = new SplineGrid();
        model.SplineBrushes[0].Tessellate(0, 0.5f, grid);
        Assert.Equal(6 + (6 * (grid.Columns - 1) * (grid.Rows - 1)), output.Indices(FogPass.Faces).Count);
        var patch = output.Vertices.Skip(4).Take(grid.Count).ToArray();
        Assert.Equal(grid.Positions.ToArray(), patch.Select(v => v.Position));
        Assert.All(patch, v => Assert.Equal(Medium().Amount(v.Position, eye), v.TableCoordinate, 6));

        // Without a source the brushes are left out, as before.
        fog.Build(eye, null, output);
        Assert.Equal(6, output.Indices(FogPass.Faces).Count);
    }

    [Fact]
    public void APortalNeedsTheEyeOnTheFogSideAndTheLeafBehindVisible()
    {
        var fog = FogVolumes.Of(FogCorridor().Models[0])!;
        var output = new FogVolumeGeometry();

        // From A: A–B is seen from outside the fog, B–C still from its fog side (x < 100).
        fog.Build(new Vector3(-200, 0, 50), null, output);
        Assert.Equal(1, output.Portals);
        Assert.All(output.Indices(FogPass.Portals), i => Assert.Equal(100, output.Vertices[i].Position.X));

        // From C: only A–B, and only while A is visible.
        fog.Build(new Vector3(200, 0, 50), null, output);
        Assert.Equal(1, output.Portals);
        Assert.All(output.Indices(FogPass.Portals), i => Assert.Equal(-100, output.Vertices[i].Position.X));
        fog.Build(new Vector3(200, 0, 50), [false, false, true, true], output);
        Assert.Equal((1, 0), (output.Leaves, output.Portals));

        // On the plane counts as the fog side; an invisible fog leaf draws nothing.
        fog.Build(new Vector3(-100, 0, 50), null, output);
        Assert.Equal(2, output.Portals);
        fog.Build(new Vector3(0, 0, 50), [false, true, false, true], output);
        Assert.True(output.IsEmpty);
    }

    [Fact]
    public void ClipFogCountsOnlyThePathInsideTheFogRegion()
    {
        var fog = FogVolumes.Of(FogCorridor(clip: true).Models[0])!;
        var leaf = Assert.Single(fog.Leaves);
        Assert.True(leaf.Medium.Clip);
        var vertex = new Vector3(50, 0, 10);
        var eye = new Vector3(-200, 0, 10);
        var (color, coordinate) = fog.VertexFog(leaf, vertex, eye);
        var piece = leaf.Medium.PathColor(vertex, new Vector3(-100, 0, 10));
        Assert.Equal(piece | 0xFF000000, color);
        Assert.Equal(FogMedium.TableCoordinate(piece >> 24, 8), coordinate, 6);
        Assert.NotEqual(leaf.Medium.PathColor(vertex, eye), piece);

        // A path wholly outside the fog leaves no fog: alpha 0 and the table's first texel centre.
        (color, coordinate) = fog.VertexFog(leaf, new Vector3(-250, 0, 10), eye);
        Assert.Equal(0xFF000000u, color);
        Assert.Equal(0.5f / 8, coordinate, 6);
    }

    [Fact]
    public void ClipFogAddsTheConnectedFogLeavesAndTheAddFogPassIsSeparate()
    {
        // A is fog too (same region as B): the path from C's side through B into A collects both pieces.
        var fog = FogVolumes.Of(FogCorridor(clip: true, additive: true, fogInA: true).Models[0])!;
        Assert.Equal(2, fog.Leaves.Count);
        var b = fog.Leaves.Single(l => l.Leaf == 2);
        var vertex = new Vector3(50, 0, 10);
        var eye = new Vector3(-250, 0, 10);
        var near = b.Medium.PathColor(vertex, new Vector3(-100, 0, 10));
        var far = b.Medium.PathColor(new Vector3(-100, 0, 10), eye);
        Assert.Equal(FogMedium.Combine(near, far) | 0xFF000000, fog.VertexFog(b, vertex, eye).Color);

        var output = new FogVolumeGeometry();
        fog.Build(new Vector3(0, 0, 50), null, output);
        Assert.Empty(output.Indices(FogPass.Faces));
        Assert.Equal(6, output.Indices(FogPass.AddedFaces).Count);
        Assert.NotEmpty(output.Indices(FogPass.AddedPortals));
    }

    /// <summary>
    /// Стенд снимков: по запросу (RECLAVE_FOGVOLUME_BENCH — папка вывода, RECLAVE_SBZ1 — папка Sbz1
    /// установленной игры) выбирает на PelleDarkModels, Iellon_Dungeon и ancestors точки внутри туманных
    /// листьев и в соседних листьях за туманными порталами, снимает каждую собранным reclave с туманом и с
    /// --no-fog и пишет spots.tsv с камерами (--camera x,y,z,yaw,pitch) для сравнения с оригиналом.
    /// Без переменных проверяет выбор точек на синтетическом коридоре.
    /// </summary>
    [Fact]
    public void TheBenchPicksSpotsAndShootsThemOnRequest()
    {
        var spots = Spots(FogCorridor(), 3);
        Assert.Contains(spots, s => s.Kind == "inside" && s.Leaf == 2);
        Assert.Contains(spots, s => s.Kind == "outside" && s.Leaf == 2);
        var inside = spots.First(s => s.Kind == "inside");
        Assert.Equal(new Vector3(0, 0, 100), inside.Eye);

        var output = Environment.GetEnvironmentVariable("RECLAVE_FOGVOLUME_BENCH");
        var sbz1 = Environment.GetEnvironmentVariable("RECLAVE_SBZ1");
        if (output is not { Length: > 0 } || sbz1 is not { Length: > 0 })
        {
            return;
        }

        Directory.CreateDirectory(output);
        var executable = Environment.GetEnvironmentVariable("RECLAVE_EXE") ?? DesktopExecutable();
        var lines = new List<string> { "# world\tleaf\tkind\tcamera (--camera x,y,z,yaw,pitch)\tmedium\tfile (fog on / --no-fog)" };
        foreach (var name in (string[])["PelleDarkModels", "Iellon_Dungeon", "ancestors"])
        {
            var world = World.Open(Path.Combine(sbz1, "Worlds", name + ".xw"));
            foreach (var spot in Spots(world, 4))
            {
                var camera = string.Create(CultureInfo.InvariantCulture, $"{spot.Eye.X:0},{spot.Eye.Y:0},{spot.Eye.Z:0},{spot.Yaw:0.#},{spot.Pitch:0.#}");
                var file = $"{name}-{spot.Leaf}-{spot.Kind}";
                foreach (var (suffix, extra) in (ReadOnlySpan<(string, string)>)[("", ""), ("-nofog", " --no-fog")])
                {
                    var arguments = $"--game \"{Path.GetDirectoryName(Path.GetFullPath(sbz1).TrimEnd('\\', '/'))}\" --world {name} --camera {camera} --no-sound{extra} --screenshot \"{Path.Combine(output, file + suffix + ".png")}\"";
                    Shoot(executable, arguments);
                }

                var medium = spot.Medium;
                lines.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{name}\t{spot.Leaf}\t{spot.Kind}\t{camera}\tcolor {medium.Color:X8} density {medium.Density} 1/att {medium.InverseAttenuation} plane {medium.Plane} clip {medium.Clip} add {medium.Additive}\t{file}.png / {file}-nofog.png"));
            }
        }

        File.WriteAllLines(Path.Combine(output, "spots.tsv"), lines, Encoding.UTF8);
    }

    private sealed record Spot(int Leaf, string Kind, Vector3 Eye, float Yaw, float Pitch, FogMedium Medium);

    // Inside: the centre of a fog leaf's box, looking at its first fog portal. Outside: the centre of the
    // leaf behind a fog portal, looking at the fog leaf's centre. A centre that lies in another leaf is skipped.
    private static List<Spot> Spots(World world, int leaves)
    {
        var model = world.Models[0];
        var portals = model.Portals!;
        var visibility = WorldVisibility.Of(model)!;
        var fog = FogVolumes.Of(model)!;
        var spots = new List<Spot>();
        Vector3 Centre(int leaf) => (portals.Leaves[leaf].BoundsMin + portals.Leaves[leaf].BoundsMax) / 2;
        Vector3 PortalCentre(BspPortal portal)
        {
            var sum = Vector3.Zero;
            for (var i = 0; i < portal.VertexCount; i++) sum += model.Vertices[model.VertexIndices[portal.FirstIndex + i]];
            return sum / portal.VertexCount;
        }

        foreach (var leaf in fog.Leaves.Where(l => l.Portals.Length > 0).OrderByDescending(l => l.Faces.Length).ThenBy(l => l.Leaf).Take(leaves))
        {
            var centre = Centre(leaf.Leaf);
            var first = portals.Portals[leaf.Portals[0]];
            if (visibility.LeafOf(centre) == leaf.Leaf)
            {
                var (yaw, pitch) = Look(centre, PortalCentre(first));
                spots.Add(new Spot(leaf.Leaf, "inside", centre, yaw, pitch, leaf.Medium));
            }

            foreach (var number in leaf.Portals)
            {
                var portal = portals.Portals[number];
                var front = model.Nodes[portal.FrontNode].PortalLeaf;
                var other = front == leaf.Leaf ? model.Nodes[portal.BackNode].PortalLeaf : front;
                var eye = Centre(other);
                if (other <= 0 || visibility.LeafOf(eye) != other)
                {
                    continue;
                }

                var (yaw, pitch) = Look(eye, centre);
                spots.Add(new Spot(leaf.Leaf, "outside", eye, yaw, pitch, leaf.Medium));
                break;
            }
        }

        return spots;
    }

    private static (float Yaw, float Pitch) Look(Vector3 from, Vector3 to)
    {
        var d = to - from;
        var yaw = MathF.Atan2(d.Y, d.X) * 180 / MathF.PI;
        var pitch = Math.Clamp(MathF.Atan2(d.Z, MathF.Sqrt((d.X * d.X) + (d.Y * d.Y))) * 180 / MathF.PI, -89, 89);
        return (yaw, pitch);
    }

    private static string DesktopExecutable()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Reclave.slnx"))) directory = directory.Parent;
        var configuration = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Debug{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ? "Debug" : "Release";
        return Path.Combine(directory!.FullName, "src", "Reclave.Desktop", "bin", configuration, "net11.0", "reclave.exe");
    }

    private static void Shoot(string executable, string arguments)
    {
        var start = new ProcessStartInfo(executable, arguments) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["RECLAVE_NO_MESSAGEBOX"] = "1";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(3)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"reclave {arguments} did not finish.");
        }

        Assert.True(process.ExitCode == 0, $"reclave {arguments}: exit {process.ExitCode}\n{stdout.Result}\n{stderr.Result}");
    }

    private static FogMedium Medium(bool clip = false, bool additive = false) =>
        new(new Vector4(0, 0, 1, 0), Density, InverseAttenuation, FogColor, clip, additive);

    /// <summary>
    /// The corridor of <see cref="TestBsp.Corridor"/> with leaf B (and A, if asked) in a fog medium: fog plane
    /// z = 0, attenuation 100, density 4. B's node lists the floor face. Portal A–B (plane x = −100) has fog
    /// portal 1 (a quad of its own four vertices), B–C (x = 100) fog portal 2 (the quad cut into two triangles).
    /// </summary>
    private static World FogCorridor(bool clip = false, bool additive = false, bool fogInA = false, int badFaceVertex = -1, int portalFog = 2,
        int[]? fogPortalInts = null, int[]? fogFaceInts = null, params float[] splineXs)
    {
        byte[] planes = Floats(0, 0, 1, 0, 0, 0, 1, 0, 1, 0, 0, 100, 1, 0, 0, -100);
        byte[] vertices = Floats(-300, -100, 0, 300, -100, 0, 300, 100, 0, -300, 100, 0,
            -100, -100, 0, -100, 100, 0, -100, 100, 200, -100, -100, 200,
            100, -100, 0, 100, 100, 0, 100, 100, 200, 100, -100, 200,
            -100, -100, 0, -100, 100, 0, -100, 100, 200, -100, -100, 200,
            100, -100, 0, 100, 100, 0, 100, 100, 200, 100, -100, 200);
        var secondFace = badFaceVertex < 0 ? 16 : badFaceVertex;
        byte[] indices = Ints(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, secondFace, 17, 18, 16, 18, 19);
        byte[] face = [.. Ints(-1, 0), .. Shorts(4, 0, 0, BspFace.PhysicalFlag | BspFace.DrawnFlag, 0, 0, 1, 0, 0, 0)];
        byte[] surfaces = SurfaceBuilder.Surface("WALL", SurfaceFlags.Lighting, [[new TestLayer("WALL_TEX")]]);
        var fogFlags = MediumFlags.Air | MediumFlags.Visible | MediumFlags.DualSided | MediumFlags.Fog | MediumFlags.Navigation |
            (clip ? MediumFlags.ClipFog : 0) | (additive ? MediumFlags.AddFog : 0);
        byte[] mediums = [.. MediumBytes(MediumFlags.Air | MediumFlags.Visible), .. MediumBytes(MediumFlags.Solid), .. MediumBytes(fogFlags)];

        // plane, front, back, parent, first face, flags, portal leaf: the floor, then x = −100 splits A off,
        // x = 100 C; B (node 6) lists the floor face.
        var aMedium = fogInA ? 2 : 0;
        byte[] nodes =
        [
            .. Shorts(0, 0, 1, 0), .. Ints(0), .. Shorts(1, 0),
            .. Shorts(1, 2, 0, 0), .. Ints(0), .. Shorts(0, 0),
            .. Shorts(2, 3, 4, 1), .. Ints(0), .. Shorts(0, 0),
            .. Shorts(3, 5, 6, 2), .. Ints(0), .. Shorts(0, 0),
            .. Shorts(0, 0, aMedium, 2), .. Ints(0), .. Shorts(3, 1),
            .. Shorts(0, 0, 0, 3), .. Ints(0), .. Shorts(3, 3),
            .. Shorts(0, 1, 2, 3), .. Ints(0), .. Shorts(3, 2),
        ];

        byte[] pvs = [0x1D, 0x3D, 0x09];
        var fogLeaf = (int)fogFlags;
        byte[] leaves =
        [
            .. PortalLeaf(0, 0, 0, default, default, 0, 0, 0, 0),
            .. PortalLeaf(1, 1, 0, new Vector3(-300, -100, 0), new Vector3(-100, 100, 200), fogInA ? fogLeaf : 0x8300, aMedium, 0, 8),
            .. PortalLeaf(1, 2, 1, new Vector3(-100, -100, 0), new Vector3(100, 100, 200), fogLeaf, 2, 1, 8),
            .. PortalLeaf(1, 1, 3, new Vector3(100, -100, 0), new Vector3(300, 100, 200), 0x8300, 0, 2, 4),
        ];
        byte[] portals = [.. Ints(4), 4, 0, .. Shorts(0, 2, 6, 4, 0, 1), .. Ints(8), 4, 0, .. Shorts(0, 3, 5, 6, 0, portalFog)];
        fogPortalInts ??= [0, 0, 0, 0, 12, 4, 0, 1, 16, 4, 1, 2];
        fogFaceInts ??= [12, 4, 16, 3, 19, 3];
        byte[] fogPortals = Ints(fogPortalInts);
        byte[] fogFaces = Ints(fogFaceInts);
        var model = TestNode.Dir(
            "BSPMODEL",
            0,
            TestNode.Leaf("VERSION", [], userData0: BspModel.Version),
            TestNode.Leaf("PLANES", planes, userData0: 4),
            TestNode.Leaf("VERTICES", vertices, userData0: 20),
            TestNode.Leaf("VERTEXINDICES", indices, userData0: 22),
            TestNode.Leaf("FACES", face, userData0: 1, userData1: 0x200),
            TestNode.Leaf("MAPPINGS", Floats(0.25f, 0, 0, 0, 0, -0.25f, 0, 0), userData0: 1),
            TestNode.Leaf("SURFACES", surfaces, userData0: 1),
            TestNode.Leaf("BSPNODES", nodes, userData0: 7, userData1: 0x200),
            TestNode.Leaf("FACEINDICES", Ints(0), userData0: 1),
            TestNode.Leaf("MEDIUMS", mediums, userData0: 3),
            TestNode.Leaf("PORTALLEAVES2", leaves, userData0: 4),
            TestNode.Leaf("PORTALS", portals, userData0: 2),
            TestNode.Leaf("PORTALINDICES", Shorts(0, 0, 1, 1), userData0: 4),
            TestNode.Leaf("PVS", pvs, userData0: pvs.Length),
            TestNode.Leaf("FOGPORTALS", fogPortals, userData0: fogPortalInts.Length / 4),
            TestNode.Leaf("FOGPORTALFACES", fogFaces, userData0: fogFaceInts.Length / 2),
            TestNode.Dir("SPLINEBRUSHES", 0, [.. splineXs.Select(FlatSpline)]));
        byte[] objects = [0x80, 0, 1, 0, .. SurfaceBuilder.String(""), .. SurfaceBuilder.String(""), .. Shorts(1),
            0x80, 0, 1, 0, .. SurfaceBuilder.String("CLASSNAME"), .. SurfaceBuilder.String("WORLDSPAWN"), .. Shorts(0)];
        var image = DataFileBuilder.Build(true, [TestNode.Dir("BSPMODELS", 1, model), TestNode.Leaf("OBJECTATTRIBS", objects, userData0: 1)]);
        using var file = DataFile.Read(new MemoryStream(image));
        return World.Read(file);

        byte[] MediumBytes(MediumFlags flags)
        {
            var bytes = new byte[104];
            BinaryPrimitives.WriteInt32LittleEndian(bytes, 0x103);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), (uint)flags);
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(12), 1);
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(16), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20), 0xFFFFFFFF);
            if ((flags & MediumFlags.Fog) != 0)
            {
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(0x48), 1);
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(0x50), Density);
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(0x54), InverseAttenuation);
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x58), FogColor);
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x5C), 128);
            }

            return bytes;
        }
    }

    private static byte[] PortalLeaf(int set, int portalCount, int firstPortal, Vector3 min, Vector3 max, int flags, int medium, int pvsOffset, int pvsBits) =>
        [.. Shorts(0x200, 0, 0), .. Ints(set), .. Shorts(portalCount, firstPortal), .. Floats(min.X, min.Y, min.Z, max.X, max.Y, max.Z),
            .. Ints(flags, medium, pvsOffset, 0), .. Shorts(pvsBits, 0), .. new byte[8]];

    // A flat 40 × 40 curved brush of one face at height 50 around (x, 0), its edges straight, surface 0.
    private static TestNode FlatSpline(float x)
    {
        Vector3[] corners = [new(x - 20, -20, 50), new(x + 20, -20, 50), new(x + 20, 20, 50), new(x - 20, 20, 50)];
        byte[] Edge(Vector3 start, Vector3 end, int from, int to) =>
            [.. Floats(start.X, start.Y, start.Z, end.X - start.X, end.Y - start.Y, end.Z - start.Z, 0, 0, 0, 0, 0, 0),
                .. Shorts(1, 0, from, to, 0, -1), .. Floats(Vector3.Distance(start, end), 0)];
        byte[] edges = [.. Edge(corners[0], corners[1], 0, 1), .. Edge(corners[1], corners[2], 1, 2), .. Edge(corners[3], corners[2], 3, 2), .. Edge(corners[3], corners[0], 3, 0)];
        return TestNode.Dir(
            "SPLINEBRUSH",
            0x65,
            TestNode.Leaf("PARAMETERS", Ints(0), userData0: 4),
            TestNode.Leaf("VERTICES", [.. corners.SelectMany(c => Floats(c.X, c.Y, c.Z))], userData0: 4),
            TestNode.Leaf("EDGES", edges, userData0: 4),
            TestNode.Leaf("EDGEINDICES", Ints(0, 1, 2 | 0x8000, 3), userData0: 4),
            TestNode.Leaf("FACES", [.. Shorts(0, 4), .. Ints(0, 0), .. Shorts(0, 0), .. new byte[SplineBrush.FaceSize - 16]], userData0: 1));
    }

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
