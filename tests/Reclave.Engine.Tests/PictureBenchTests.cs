using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;
using Xunit;

namespace Reclave.Engine.Tests;

/// <summary>
/// #31: the windowed screenshot bench of the picture (docs/plans/issue-31-picture.md). Without the
/// environment it only checks how it picks spots; with <c>RECLAVE_PICTURE_BENCH</c> (output folder) and
/// <c>RECLAVE_SBZ1</c> (the install's Sbz1) it scans the install's worlds for the eye under water, in a
/// depthfog medium (lava), BSP objects with LIGHTINGMODE 2 and the first player start of levels with a
/// depth fog (every level with its own XR_FOGCULLOFFSET), shoots each spot with the built
/// <c>reclave</c> (overbright 2 and, as <c>-ob1</c>, 1; with <c>RECLAVE_EXE_BEFORE</c> also an older
/// build as <c>-before</c>) and writes <c>spots.tsv</c> with the cameras, for the owner to shoot the
/// original from the same places.
/// </summary>
public sealed class PictureBenchTests
{
    [Fact]
    public void TheBenchPicksLitObjectsAndShootsSpotsOnRequest()
    {
        var objects = new[]
        {
            TestWorld.Node("a", ("CLASSNAME", "engine_path"), ("ORIGIN", "100 200 30"), ("BSPMODELINDEX", "1"), ("LIGHTINGMODE", "2")),
            TestWorld.Node("b", ("CLASSNAME", "static"), ("ORIGIN", "0 0 0"), ("BSPMODELINDEX", "2"), ("LIGHTINGMODE", "1")),
            TestWorld.Node("c", ("CLASSNAME", "model"), ("ORIGIN", "5 5 5"), ("LIGHTINGMODE", "2")),
        };
        var lit = LitObjects(objects).ToList();
        var only = Assert.Single(lit);
        Assert.Equal((new Vector3(100, 200, 30), 1, "engine_path"), only);
        var (yaw, pitch) = Look(Vector3.Zero, new Vector3(0, 10, 0));
        Assert.Equal((90f, 0f), (yaw, pitch));

        var output = Environment.GetEnvironmentVariable("RECLAVE_PICTURE_BENCH");
        var sbz1 = Environment.GetEnvironmentVariable("RECLAVE_SBZ1");
        if (output is not { Length: > 0 } || sbz1 is not { Length: > 0 })
        {
            return;
        }

        Directory.CreateDirectory(output);
        var executable = Environment.GetEnvironmentVariable("RECLAVE_EXE") ?? DesktopExecutable();
        var before = Environment.GetEnvironmentVariable("RECLAVE_EXE_BEFORE");
        var game = Path.GetDirectoryName(Path.GetFullPath(sbz1).TrimEnd('\\', '/'))!;
        var lines = new List<string> { "# world\tkind\tcamera (--camera x,y,z,yaw,pitch)\twhat\tfiles (overbright 2 / VID_OVERBRIGHT=1 / older build)" };
        var census = new Dictionary<string, int> { ["controller"] = 0, ["sequences>1"] = 0, ["surfaces"] = 0 };
        var counts = new Dictionary<string, int>();
        foreach (var path in Directory.GetFiles(Path.Combine(sbz1, "Worlds"), "*.xw").Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            World world;
            try { world = World.Open(path); }
            catch (InvalidDataException) { continue; }
            foreach (var surface in world.Models.SelectMany(model => model.Surfaces))
            {
                census["surfaces"]++;
                if (surface.Controller != 0) census["controller"]++;
                if (surface.Sequences.Count > 1) census["sequences>1"]++;
            }

            foreach (var spot in Spots(world))
            {
                // Every level with its own XR_FOGCULLOFFSET is shot; four of each other kind.
                var own = spot.Kind == "fogcull" && !spot.What.EndsWith("XR_FOGCULLOFFSET 0", StringComparison.Ordinal);
                if (counts.GetValueOrDefault(spot.Kind) >= 4 && !own) continue;
                counts[spot.Kind] = counts.GetValueOrDefault(spot.Kind) + 1;
                var camera = string.Create(CultureInfo.InvariantCulture, $"{spot.Eye.X:0},{spot.Eye.Y:0},{spot.Eye.Z:0},{spot.Yaw:0.#},{spot.Pitch:0.#}");
                var file = $"{name}-{spot.Kind}-{counts[spot.Kind]}";
                var shots = new List<string>();
                foreach (var (suffix, overbright, exe) in (ReadOnlySpan<(string, float, string?)>)[("", 2f, executable), ("-ob1", 1f, executable), ("-before", 2f, before)])
                {
                    if (exe is null) continue;
                    var settings = Path.Combine(output, $"{file}{suffix}.cfg");
                    File.WriteAllLines(settings, ["VID_DISPLAYMODE=Windowed", "VID_DISPLAY=0",
                        string.Create(CultureInfo.InvariantCulture, $"VID_OVERBRIGHT={overbright}")]);
                    var png = Path.Combine(output, file + suffix + ".png");
                    Shoot(exe, $"--game \"{game}\" --settings \"{settings}\" --world {name} --camera {camera} --no-sound --screenshot \"{png}\"");
                    File.Delete(settings);
                    shots.Add(Path.GetFileName(png));
                }

                lines.Add($"{name}\t{spot.Kind}\t{camera}\t{spot.What}\t{string.Join(" / ", shots)}");
            }
        }

        lines.Add(string.Create(CultureInfo.InvariantCulture,
            $"# surfaces of all world models {census["surfaces"]}: CONTROLLER ≠ 0 — {census["controller"]}, more than one sequence — {census["sequences>1"]}"));
        File.WriteAllLines(Path.Combine(output, "spots.tsv"), lines, Encoding.UTF8);
    }

    private sealed record Spot(string Kind, Vector3 Eye, float Yaw, float Pitch, string What);

    // Water: 24 units behind the largest upward face of model 0 whose medium behind is liquid (the
    // water's surface seen from below), where the physics also finds that medium, looking along the
    // face a little up. Lava: the same for a depthfog medium. Lit: a BSP object with LIGHTINGMODE 2
    // seen from 1.5 of its radius away, a little above.
    private static IEnumerable<Spot> Spots(World world)
    {
        if (world.Models.Count == 0)
        {
            yield break;
        }

        var model = world.Models[0];
        var collision = new Reclave.Engine.Physics.BspCollision(model);
        var identity = new Reclave.Engine.Physics.ModelTransform(Matrix4x4.Identity);
        foreach (var kind in (string[])["water", "lava"])
        {
            Spot? best = null;
            var bestArea = 0f;
            foreach (var face in model.Faces)
            {
                if (face.Medium < 0 || face.Medium >= model.Mediums.Count || face.VertexCount < 3) continue;
                var flags = (MediumFlags)model.Mediums[face.Medium].Flags;
                var faceKind = (flags & MediumFlags.DepthFog) != 0 ? "lava" : (flags & MediumFlags.Liquid) != 0 ? "water" : null;
                var normal = model.Planes[face.Plane].Normal;
                if (faceKind != kind || normal.Z < 0.7f) continue;
                var centre = Vector3.Zero;
                var min = new Vector3(float.MaxValue);
                var max = new Vector3(float.MinValue);
                for (var i = 0; i < face.VertexCount; i++)
                {
                    var vertex = model.Vertices[model.VertexIndices[face.FirstIndex + i]];
                    centre += vertex;
                    min = Vector3.Min(min, vertex);
                    max = Vector3.Max(max, vertex);
                }

                centre /= face.VertexCount;
                var area = (max.X - min.X) * (max.Y - min.Y);
                var eye = centre - (normal * 24);
                if (area <= bestArea || (collision.GetMediumFlags(identity, eye) & (MediumFlags.Liquid | MediumFlags.DepthFog)) == 0) continue;
                bestArea = area;
                var medium = model.Mediums[face.Medium];
                best = new Spot(kind, eye, 0, 10, string.Create(CultureInfo.InvariantCulture,
                    $"medium {face.Medium} flags 0x{medium.Flags:X} fog color {medium.FogColor:X8} density {medium.FogDensity} 1/att {medium.FogAttenuation}"));
            }

            if (best is not null) yield return best;
        }

        // Fog cull (XR_FOGCULLOFFSET): from the first player start, a little up, looking along its angle.
        // The worldsky comes as the template SKY_INDOOR, player starts as info_start_light/dark too.
        if (world.Objects.FirstOrDefault(o => o.Find("FOG_DEPTHFAR") is not null) is { } sky
            && sky.Find("FOG_DEPTHFAR") is { } far
            && world.Objects.FirstOrDefault(o => o.Find("CLASSNAME")?.Value.Trim() is { } name
                && (name.StartsWith("info_player_start", StringComparison.OrdinalIgnoreCase) || name.StartsWith("info_start", StringComparison.OrdinalIgnoreCase))) is { } start)
        {
            var eye = ObjectPlacement.ParseVector(start.Find("ORIGIN")?.Value) + new Vector3(0, 0, 64);
            var yaw = float.TryParse(start.Find("ANGLE")?.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var angle) ? angle : 0;
            yield return new Spot("fogcull", eye, yaw, 0, string.Create(CultureInfo.InvariantCulture,
                $"FOG_DEPTHFAR {far.Value.Trim()} XR_FOGCULLOFFSET {sky.Find("XR_FOGCULLOFFSET")?.Value.Trim() ?? "0"}"));
        }

        var lit = 0;
        foreach (var (origin, index, className) in LitObjects(world.Objects)
            .OrderBy(o => o.ClassName.Equals("static", StringComparison.OrdinalIgnoreCase) || o.ClassName.Equals("mergedsolid", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
        {
            if (index <= 0 || index >= world.Models.Count || world.Models[index].Vertices.Count == 0 || lit++ >= 2) continue;
            var vertices = world.Models[index].Vertices;
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var vertex in vertices)
            {
                min = Vector3.Min(min, vertex);
                max = Vector3.Max(max, vertex);
            }

            var target = origin + ((min + max) / 2);
            var radius = Math.Max(64, (max - min).Length() / 2);
            var eye = target + new Vector3(-radius * 1.5f, -radius * 0.5f, radius * 0.5f);
            var (yaw, pitch) = Look(eye, target);
            yield return new Spot("lightingmode2", eye, yaw, pitch, string.Create(CultureInfo.InvariantCulture,
                $"{className} BSPMODELINDEX {index} at {target.X:0},{target.Y:0},{target.Z:0}"));
        }
    }

    private static IEnumerable<(Vector3 Origin, int Model, string ClassName)> LitObjects(IEnumerable<RegistryNode> objects)
    {
        foreach (var node in objects)
        {
            if (node.Find("LIGHTINGMODE")?.Value.Trim() != "2" || node.Find("BSPMODELINDEX") is not { } model
                || !int.TryParse(model.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
            {
                continue;
            }

            yield return (ObjectPlacement.ParseVector(node.Find("ORIGIN")?.Value), index, node.Find("CLASSNAME")?.Value.Trim() ?? "");
        }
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
}
