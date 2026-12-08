using System.Diagnostics;
using System.Numerics;
using Reclave.Engine.Physics;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;

namespace Reclave.XdfDump;

/// <summary>
/// Collision queries of the BSP models on the original's data (analysis/engine/collision.md §Проверено
/// на данных): every model of every world is built for physics; floors of model 0 are probed with
/// lines, boxes and spheres, and each result of the tree is compared with a test of every face of the
/// model; player starts must stand over a floor.
/// </summary>
internal static partial class Program
{
    private const MediumFlags DefaultSolid = MediumFlags.Solid | MediumFlags.PhysSolid | MediumFlags.Glass;
    private const MediumFlags CharacterSolid = DefaultSolid | MediumFlags.PlayerSolid;
    private const int FloorsPerWorld = 40;

    private static int CollisionCheck(string sbz1)
    {
        var root = Path.Combine(sbz1, "Worlds");
        var stats = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Count(string key, int add = 1) => stats[key] = stats.GetValueOrDefault(key) + add;
        var build = new Stopwatch();
        var queries = new Stopwatch();
        var starts = new List<string>();
        foreach (var path in Directory.EnumerateFiles(root, "*.xw", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.ChangeExtension(Path.GetRelativePath(root, path), null);
            var world = World.Open(path);
            Count("worlds");
            build.Start();
            var models = world.Models.Select(model => new BspCollision(model)).ToArray();
            build.Stop();
            Count("models", models.Length);
            Count("models with linked curved brushes", models.Count(model => model.HasLinkContext));
            if (models.Length == 0)
            {
                continue;
            }

            var model = world.Models[0];
            var collision = models[0];
            var random = new Random(StableHash(name));
            // Floors: drawn faces facing up with solid behind and open space above (a face with solid on
            // its front side is not listed in any leaf the tree can reach, in the engine too).
            var floors = Enumerable.Range(0, model.Faces.Count)
                .Where(f => (model.Faces[f].Flags & (BspFace.PhysicalFlag | BspFace.DrawnFlag)) == (BspFace.PhysicalFlag | BspFace.DrawnFlag)
                    && model.Planes[model.Faces[f].Plane].Normal.Z > 0.7f
                    && model.Mediums[model.Faces[f].Medium].MediumFlags == MediumFlags.Solid
                    && collision.FindLeaf(Centroid(model, collision, f) + (model.Planes[model.Faces[f].Plane].Normal * 0.1f)) > 0)
                .OrderBy(_ => random.Next())
                .Take(FloorsPerWorld)
                .ToList();
            queries.Start();
            foreach (var f in floors)
            {
                Count("floors");
                ProbeFloor(model, collision, f, Count);
            }

            foreach (var obj in world.Objects)
            {
                var className = obj.GetValue("CLASSNAME") ?? "";
                if (className.Equals("INFO_PLAYER_START", StringComparison.OrdinalIgnoreCase)
                    || className.Equals("INFO_START_LIGHT", StringComparison.OrdinalIgnoreCase)
                    || className.Equals("INFO_START_DARK", StringComparison.OrdinalIgnoreCase))
                {
                    var origin = Formats.Registry.ObjectPlacement.FromKeys(obj).Translation;
                    Count("starts");
                    var info = CollisionInfo.Create();
                    if (collision.IntersectLine(ModelTransform.Identity, origin + Vector3.UnitZ, origin - (Vector3.UnitZ * 1023), DefaultSolid, ref info))
                    {
                        Count("starts: floor below");
                        Count(info.Plane.Normal.Z > 0.6947f ? "starts: floor n.z > 0.6947" : "starts: floor steeper");
                        if (info.Plane.Normal.Z <= 0.6947f)
                        {
                            starts.Add(Invariant($"{name} {className} {origin}: floor {info.Plane.Normal} at {info.Point}, surface {info.Surface}"));
                        }
                        if (info.Surface is null)
                        {
                            Count("starts: floor without surface");
                        }
                    }
                    else
                    {
                        starts.Add(Invariant($"{name} {className} {origin}: no floor"));
                    }

                    var medium = collision.GetMediumFlags(ModelTransform.Identity, origin + Vector3.UnitZ);
                    Count((medium & MediumFlags.Solid) != 0 ? "starts: in solid" : "starts: in a volume");
                }
            }

            queries.Stop();
        }

        foreach (var (key, value) in stats)
        {
            Console.WriteLine(Invariant($"{key,-48} {value,8}"));
        }

        foreach (var line in starts)
        {
            Console.WriteLine(line);
        }

        Console.WriteLine(Invariant($"build {build.Elapsed.TotalSeconds:0.00} s, probes {queries.Elapsed.TotalSeconds:0.00} s"));
        return 0;
    }

    private static Vector3 Centroid(BspModel model, BspCollision collision, int f)
    {
        var polygon = collision.PhysicsPolygon(f);
        var center = Vector3.Zero;
        foreach (var index in polygon)
        {
            center += model.Vertices[index];
        }

        return center / polygon.Length;
    }

    private static void ProbeFloor(BspModel model, BspCollision collision, int f, Action<string, int> count)
    {
        var center = Centroid(model, collision, f);
        var identity = ModelTransform.Identity;

        // A line down through the floor, 1 above to 63 below.
        var from = center + Vector3.UnitZ;
        var to = center - (Vector3.UnitZ * 63);
        var info = CollisionInfo.Create();
        var hit = collision.IntersectLine(identity, from, to, DefaultSolid, ref info);
        count(hit ? "line with info: hit" : "line with info: miss", 1);
        var (bruteHit, bruteTime) = LineEveryFace(model, collision, from, to, DefaultSolid);
        count((hit, bruteHit) switch
        {
            (true, true) when MathF.Abs(info.Time - bruteTime) < 1e-4f => "line vs every face: same contact",
            (true, true) => "line vs every face: other contact",
            (true, false) => "line vs every face: tree only (curved brush)",
            (false, true) => "line vs every face: faces only (leaf lists)",
            _ => "line vs every face: both miss",
        }, 1);
        count(collision.IntersectLine(identity, from, to, DefaultSolid) ? "line without info: hit" : "line without info: miss", 1);

        // A character-sized box 1 above the floor and 1 into it; a sphere of 8 likewise.
        foreach (var (gap, label) in new[] { (1f, "above"), (-1f, "sunk") })
        {
            var box = new OrientedBox(center + new Vector3(0, 0, 28 + gap), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(12, 12, 28));
            var boxHit = collision.IntersectBox(identity, box, box, CharacterSolid);
            var boxBrute = BoxEveryFace(model, box, CharacterSolid);
            count(Invariant($"box {label}: {(boxHit ? "hit" : "miss")}"), 1);
            count(Invariant($"box {label} vs every face: {(boxHit == boxBrute ? "same" : boxHit ? "tree only" : "faces only")}"), 1);
            var boxInfo = CollisionInfo.Create();
            if (collision.IntersectBox(identity, box, box, CharacterSolid, ref boxInfo) != boxHit)
            {
                count("box: info and no-info disagree", 1);
            }

            var sphereCenter = center + new Vector3(0, 0, 8 + gap);
            var sphereHit = collision.IntersectSphere(identity, sphereCenter, 8, DefaultSolid);
            var sphereBrute = SphereEveryFace(model, collision, sphereCenter, 8, DefaultSolid);
            count(Invariant($"sphere {label}: {(sphereHit ? "hit" : "miss")}"), 1);
            count(Invariant($"sphere {label} vs every face: {(sphereHit == sphereBrute ? "same" : sphereHit ? "tree only" : "faces only")}"), 1);
        }
    }

    // The face test of the line on every face of the model, no tree: the earliest contact.
    private static (bool Hit, float Time) LineEveryFace(BspModel model, BspCollision collision, Vector3 a, Vector3 b, MediumFlags mask)
    {
        var best = float.MaxValue;
        for (var f = 0; f < model.Faces.Count; f++)
        {
            var face = model.Faces[f];
            if ((model.Mediums[face.Medium].MediumFlags & mask) == 0)
            {
                continue;
            }

            var bspPlane = model.Planes[face.Plane];
            var plane = new Plane(bspPlane.Normal, bspPlane.D);
            var d0 = CollisionMath.Distance(plane, a);
            var d1 = CollisionMath.Distance(plane, b);
            if (d0 < 0.001f || d1 > -0.001f)
            {
                continue;
            }

            var polygon = collision.PhysicsPolygon(f);
            var previous = model.Vertices[polygon[^1]];
            var inside = true;
            foreach (var index in polygon)
            {
                var current = model.Vertices[index];
                var cross = Vector3.Cross(current - previous, current - a);
                if (Vector3.Dot(cross, b) - Vector3.Dot(cross, a) > 0.001f)
                {
                    inside = false;
                    break;
                }

                previous = current;
            }

            if (inside)
            {
                var point = a + ((b - a) * (-1 / (d1 - d0) * d0));
                best = Math.Min(best, Vector3.Distance(a, point) / Vector3.Distance(a, b));
            }
        }

        return (best < float.MaxValue, best);
    }

    // The box test on every physical face of the mask, plus the engine's fallback of the centre.
    private static bool BoxEveryFace(BspModel model, in OrientedBox box, MediumFlags mask)
    {
        for (var f = 0; f < model.Faces.Count; f++)
        {
            var face = model.Faces[f];
            if ((face.Flags & BspFace.PhysicalFlag) == 0 || (model.Mediums[face.Medium].MediumFlags & mask) == 0 || face.VertexCount < 3)
            {
                continue;
            }

            var first = model.Vertices[model.VertexIndices[face.FirstIndex]];
            for (var i = 2; i < face.VertexCount; i++)
            {
                if (CollisionMath.TriangleBoxSeparation(first, model.Vertices[model.VertexIndices[face.FirstIndex + i - 1]], model.Vertices[model.VertexIndices[face.FirstIndex + i]], box) == 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The sphere test on every physical face that is not an inner side, without the tree's
    // conservative leaves.
    private static bool SphereEveryFace(BspModel model, BspCollision collision, Vector3 center, float radius, MediumFlags mask)
    {
        var none = CollisionInfo.Create();
        var points = new Vector3[64];
        for (var f = 0; f < model.Faces.Count; f++)
        {
            var face = model.Faces[f];
            if ((face.Flags & BspFace.PhysicalFlag) == 0 || (face.Flags & BspFace.InnerSideFlag) != 0 || (model.Mediums[face.Medium].MediumFlags & mask) == 0)
            {
                continue;
            }

            var polygon = collision.PhysicsPolygon(f);
            for (var i = 0; i < polygon.Length; i++)
            {
                points[i] = model.Vertices[polygon[i]];
            }

            var bspPlane = model.Planes[face.Plane];
            if (CollisionMath.SpherePolygon(points.AsSpan(0, polygon.Length), new Plane(bspPlane.Normal, bspPlane.D), center, radius, false, ref none))
            {
                return true;
            }
        }

        return false;
    }

    private static int StableHash(string text)
    {
        var hash = 17;
        foreach (var c in text)
        {
            hash = unchecked((hash * 31) + char.ToUpperInvariant(c));
        }

        return hash;
    }
}
