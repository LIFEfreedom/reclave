using System.Numerics;
using Reclave.Engine;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;

namespace Reclave.XdfDump;

/// <summary>
/// Portals and PVS of every world (analysis/formats/pvs.md §Проверка): every row decodes inside the
/// engine's buffer, every used leaf sees itself and the leaves behind its portals, portals link leaves
/// that list them, player starts lie in portal leaves; prints how much of a level a leaf sees, the
/// worlds with fog portals and a census of what could create Func_Portal or Func_Mirror (archive #32).
/// </summary>
internal static partial class Program
{
    private static int PvsCheck(string sbz1)
    {
        var root = Path.Combine(sbz1, "Worlds");
        var stats = new SortedDictionary<string, long>(StringComparer.Ordinal);
        void Count(string key, long add = 1) => stats[key] = stats.GetValueOrDefault(key) + add;
        var problems = new List<string>();
        var notes = new List<string>();
        var levels = new List<(string Name, int Leaves, double SeenLeaves, double SeenObjects)>();
        var fogWorlds = new List<(string Name, string Models, int Portals, int Faces, int FogMediums)>();
        foreach (var path in Directory.EnumerateFiles(root, "*.xw", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.ChangeExtension(Path.GetRelativePath(root, path), null);
            var world = World.Open(path);
            Count("worlds");
            if (FogPortals(path, world) is { Portals: > 0 } fog)
            {
                Count("worlds with FOGPORTALS");
                Count("fog portals (FOGPORTALS records)", fog.Portals);
                Count("fog portal faces (FOGPORTALFACES records)", fog.Faces);
                fogWorlds.Add((name, fog.Models, fog.Portals, fog.Faces, fog.FogMediums));
            }
            else if (world.Models.Any(m => m.Mediums.Any(d => (d.Flags & (uint)MediumFlags.Fog) != 0)))
            {
                Count("worlds with a fog medium and no FOGPORTALS");
            }

            if (world.Models.Count == 0 || world.Models[0].Portals is not { } portals)
            {
                problems.Add(Invariant($"{name}: model 0 has no portal leaves"));
                continue;
            }

            var model = world.Models[0];
            Count("worlds with portal leaves");
            Count("submodels with portal leaves", world.Models.Skip(1).Count(m => m.Portals is not null));
            Count("portal leaves", portals.Leaves.Count);
            Count("portal leaves the tree uses (LeafCount)", portals.LeafCount);
            if (!portals.HasVisibility)
            {
                Count("worlds without PVS");
                continue;
            }

            Count("worlds with PVS");
            Count("portals", portals.Portals.Count);
            Count("user portals", portals.Portals.Count(p => p.UserPortal != 0));
            var used = model.Nodes.Where(n => n.IsStructuralLeaf).Select(n => n.PortalLeaf).ToHashSet();
            Count("used leaves", used.Count);
            var rows = new byte[portals.LeafCount][];
            foreach (var leaf in used)
            {
                var row = new byte[portals.RowBytes];
                var bits = portals.DecodeRow(leaf, row);
                rows[leaf] = row;
                Count("rows");
                if (bits > row.Length * 8)
                {
                    problems.Add(Invariant($"{name}: row {leaf} decodes to {bits} bits, past the {row.Length}-byte buffer"));
                }

                if (bits < portals.LeafCount)
                {
                    Count("rows shorter than LeafCount");
                }

                if (!Seen(row, leaf))
                {
                    Count("rows without their own leaf");
                }

                if (Seen(row, 0))
                {
                    problems.Add(Invariant($"{name}: row {leaf} sees leaf 0"));
                }
            }

            foreach (var leaf in used)
            {
                foreach (var other in used)
                {
                    if (Seen(rows[leaf], other))
                    {
                        Count("visible pairs");
                        Count(Seen(rows[other], leaf) ? "visible pairs: both ways" : "visible pairs: one way");
                    }
                }
            }

            for (var p = 0; p < portals.Portals.Count; p++)
            {
                var portal = portals.Portals[p];
                var front = model.Nodes[portal.FrontNode];
                var back = model.Nodes[portal.BackNode];
                if (!front.IsStructuralLeaf || !back.IsStructuralLeaf || !Lists(portals, front.PortalLeaf, p) || !Lists(portals, back.PortalLeaf, p))
                {
                    // Older compiles carry a second, unreferenced set of leaves with their own portals.
                    Count(portals.Leaves.Count > portals.LeafCount ? "portals not linking used leaves (two-set worlds)" : "portals not linking used leaves");
                    continue;
                }

                Count("portals linking used leaves");
                var plane = model.Planes[portal.Plane];
                var frontLeaf = portals.Leaves[front.PortalLeaf];
                Count(Vector3.Dot(plane.Normal, (frontLeaf.BoundsMin + frontLeaf.BoundsMax) / 2) + plane.D > 0 ? "portals: front leaf centre in front" : "portals: front leaf centre behind");
                if (!Seen(rows[front.PortalLeaf], back.PortalLeaf) || !Seen(rows[back.PortalLeaf], front.PortalLeaf))
                {
                    problems.Add(Invariant($"{name}: portal {p} joins leaves {front.PortalLeaf} and {back.PortalLeaf} that do not see each other"));
                }
            }

            // Player starts, and the objects a start would see if objects sat in the leaf of their origin
            // (the engine links them by box, so this only estimates the interest area).
            var origins = world.Objects.Select(o => ObjectPlacement.FromKeys(o).Translation).ToArray();
            var objectLeaves = origins.Select(o => FindPortalLeaf(model, o)).ToArray();
            var seenLeaves = new List<double>();
            var seenObjects = new List<double>();
            for (var i = 0; i < world.Objects.Count; i++)
            {
                var className = world.Objects[i].GetValue("CLASSNAME") ?? "";
                if (!className.Equals("INFO_PLAYER_START", StringComparison.OrdinalIgnoreCase)
                    && !className.Equals("INFO_START_LIGHT", StringComparison.OrdinalIgnoreCase)
                    && !className.Equals("INFO_START_DARK", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                Count("starts");
                var leaf = FindPortalLeaf(model, origins[i] + Vector3.UnitZ);
                if (leaf <= 0 || rows[leaf] is null)
                {
                    problems.Add(Invariant($"{name}: {className} at {origins[i]} lies in no used portal leaf ({leaf})"));
                    continue;
                }

                Count("starts in a used portal leaf");
                var row = rows[leaf];
                seenLeaves.Add(used.Count(l => Seen(row, l)) / (double)used.Count);
                seenObjects.Add(objectLeaves.Count(l => l > 0 && Seen(row, l)) / (double)Math.Max(1, objectLeaves.Count(l => l > 0)));
            }

            // User portals: the BSP numbers against the func_userportal objects that open and close them.
            // A number no object drives keeps View_Reset's state: open only when it is a multiple of 8.
            var bspNumbers = portals.Portals.Where(p => p.UserPortal != 0).Select(p => p.UserPortal).ToHashSet();
            var objectNumbers = new HashSet<int>();
            foreach (var o in world.Objects.Where(o => string.Equals(o.GetValue("CLASSNAME"), "FUNC_USERPORTAL", StringComparison.OrdinalIgnoreCase)))
            {
                Count("func_userportal objects");
                Count(o.GetValue("PORTALSTATE") is { } state ? $"func_userportal PORTALSTATE {state.Trim()}" : "func_userportal without PORTALSTATE");
                Count(o.GetValue("PORTALCLOSEDISTANCE") is null ? "func_userportal without PORTALCLOSEDISTANCE" : "func_userportal with PORTALCLOSEDISTANCE");
                if (int.TryParse(o.GetValue("USERPORTAL"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var number))
                {
                    objectNumbers.Add(number);
                    Count(bspNumbers.Contains(number) ? "func_userportal: number has BSP portals" : "func_userportal: number has no BSP portal");
                }
            }

            foreach (var number in bspNumbers.Where(n => !objectNumbers.Contains(n)))
            {
                Count("user portal numbers no object drives");
                notes.Add(Invariant($"{name}: user portal {number} has no func_userportal ({(number % 8 == 0 ? "open" : "closed")} for good)"));
            }

            Count("objects", origins.Length);
            Count("objects whose origin lies in a used leaf", objectLeaves.Count(l => l > 0 && rows[l] is not null));
            if (seenLeaves.Count > 0)
            {
                levels.Add((name, used.Count, seenLeaves.Average(), seenObjects.Average()));
            }
        }

        foreach (var (key, value) in stats)
        {
            Console.WriteLine(Invariant($"{key,-56} {value,9}"));
        }

        Console.WriteLine("from the player starts (leaf share, object share by origin):");
        foreach (var (name, leaves, seenLeaves, seenObjects) in levels.Where(l => l.Leaves >= 100))
        {
            Console.WriteLine(Invariant($"  {name,-28} {leaves,5} leaves  {seenLeaves,6:P1}  {seenObjects,6:P1}"));
        }

        var large = levels.Where(l => l.Leaves >= 100).ToList();
        if (large.Count > 0)
        {
            Console.WriteLine(Invariant($"  mean over {large.Count} levels of 100+ leaves: leaves {large.Average(l => l.SeenLeaves):P1}, objects {large.Average(l => l.SeenObjects):P1}"));
        }

        // Fog portals (analysis/formats/pvs.md §FOGPORTALS): only the BSP fog reads them, not visibility.
        Console.WriteLine(Invariant($"worlds with FOGPORTALS ({fogWorlds.Count}): BSP models, portals, faces, fog mediums of those models"));
        foreach (var (name, models, portalCount, faces, fogMediums) in fogWorlds)
        {
            Console.WriteLine(Invariant($"  {name,-28} model {models,-6} {portalCount,4} portals {faces,5} faces {fogMediums,3} fog mediums"));
        }

        PortalClassCensus(sbz1);
        foreach (var line in notes.Concat(problems))
        {
            Console.WriteLine(line);
        }

        return problems.Count == 0 ? 0 : 1;
    }

    // FOGPORTALS (16 bytes) and FOGPORTALFACES (8 bytes) of every BSP model of a world, and the fog
    // mediums of the models that have them.
    private static (string Models, int Portals, int Faces, int FogMediums) FogPortals(string path, World world)
    {
        using var file = DataFile.Open(path);
        var models = new List<int>();
        int portals = 0, faces = 0, fogMediums = 0;
        var directories = file.Find("BSPMODELS")?.FindAll("BSPMODEL").ToArray() ?? [];
        for (var m = 0; m < directories.Length; m++)
        {
            if (directories[m].Find("FOGPORTALS") is not { } fog)
            {
                continue;
            }

            models.Add(m);
            portals += fog.DataSize / 16;
            faces += (directories[m].Find("FOGPORTALFACES")?.DataSize ?? 0) / 8;
            fogMediums += m < world.Models.Count ? world.Models[m].Mediums.Count(d => (d.Flags & (uint)MediumFlags.Fog) != 0) : 0;
        }

        return (string.Join(",", models), portals, faces, fogMediums);
    }

    // Who could create Func_Portal or Func_Mirror (archive issue #32): level objects as written and as
    // templates spawn them, templates that resolve to the classes, the portal keys anywhere in the
    // registries, and the class names as bytes in any file of the install but media and local IDA exports.
    private static void PortalClassCensus(string sbz1)
    {
        string[] classes = ["FUNC_PORTAL", "FUNC_MIRROR"];
        string[] keys = ["PORTAL_WIDTH", "PORTAL_HEIGHT", "PORTAL_COLOR", "PORTAL_FLIP", "PORTAL_SURFACE"];
        bool IsClass(string? name) => name is not null && classes.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase);
        var stats = new SortedDictionary<string, long>(StringComparer.Ordinal);
        void Count(string key, long add = 1) => stats[key] = stats.GetValueOrDefault(key) + add;
        foreach (var c in classes)
        {
            Count($"{c}: level objects by CLASSNAME", 0);
            Count($"{c}: objects spawned by level objects through templates", 0);
            Count($"{c}: templates resolving to it", 0);
            Count($"{c}: RPG templates resolving to it", 0);
            Count($"{c}: registry values naming it", 0);
        }

        foreach (var key in keys)
        {
            Count($"level object keys {key}", 0);
            Count($"registry keys {key}", 0);
        }

        var resources = new ResourceManager(sbz1);
        foreach (var path in Directory.EnumerateFiles(Path.Combine(sbz1, "Worlds"), "*.xw", SearchOption.AllDirectories))
        {
            foreach (var obj in World.Open(path).Objects)
            {
                var className = obj.GetValue("CLASSNAME")?.Trim().ToUpperInvariant();
                if (IsClass(className))
                {
                    Count($"{className}: level objects by CLASSNAME");
                }

                foreach (var spawned in resources.Templates.Spawn(obj).Where(s => IsClass(s.ClassName)))
                {
                    Count($"{spawned.ClassName.Trim().ToUpperInvariant()}: objects spawned by level objects through templates");
                }

                CountPortalKeys(obj, "level object keys", keys, Count);
            }
        }

        foreach (var (library, label) in new[] { (resources.Templates, "templates"), (resources.RpgTemplates, "RPG templates") })
        {
            foreach (var name in library.Names)
            {
                var probe = new RegistryNode("", "");
                probe.Add(new RegistryNode("CLASSNAME", name));
                var chain = library.Chain(probe);
                if (IsClass(chain[^1]))
                {
                    Count($"{chain[^1].Trim().ToUpperInvariant()}: {label} resolving to it");
                }
            }
        }

        foreach (var path in Directory.EnumerateFiles(sbz1, "*.xrg", SearchOption.AllDirectories))
        {
            RegistryNode root;
            try
            {
                root = RegistryText.Load(path);
            }
            catch (InvalidDataException)
            {
                continue;
            }

            CountPortalKeys(root, "registry keys", keys, Count);
            foreach (var value in Values(root).Where(IsClass))
            {
                Count($"{value.Trim().ToUpperInvariant()}: registry values naming it");
            }
        }

        string[] skipped = [".bik", ".avi", ".xwc", ".xtc", ".xtx", ".asm", ".c", ".i64", ".id0", ".id1", ".id2", ".nam", ".til"];
        var files = 0;
        var hits = new List<string>();
        foreach (var path in Directory.EnumerateFiles(sbz1, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (skipped.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            files++;
            var bytes = File.ReadAllBytes(path);
            // Ascii.ToLowerInPlace stops at the first byte above 0x7F; binaries need every byte.
            for (var i = 0; i < bytes.Length; i++)
            {
                bytes[i] = bytes[i] is >= (byte)'A' and <= (byte)'Z' ? (byte)(bytes[i] | 0x20) : bytes[i];
            }
            var portal = Occurrences(bytes, "func_portal"u8);
            var mirror = Occurrences(bytes, "func_mirror"u8);
            if (portal + mirror > 0)
            {
                hits.Add(Invariant($"  {Path.GetRelativePath(sbz1, path)}: func_portal x{portal}, func_mirror x{mirror}"));
            }
        }

        Console.WriteLine("Func_Portal and Func_Mirror creators:");
        foreach (var (key, value) in stats)
        {
            Console.WriteLine(Invariant($"  {key,-72} {value,6}"));
        }

        Console.WriteLine(Invariant($"  class names as bytes in {files} files (no media, no IDA exports): {hits.Count} files"));
        foreach (var hit in hits)
        {
            Console.WriteLine(hit);
        }
    }

    private static void CountPortalKeys(RegistryNode node, string where, string[] keys, Action<string, long> count)
    {
        foreach (var child in node.Children)
        {
            var key = child.Key.Trim().TrimStart('*');
            if (keys.Contains(key, StringComparer.OrdinalIgnoreCase))
            {
                count(Invariant($"{where} {key.ToUpperInvariant()}"), 1);
            }

            CountPortalKeys(child, where, keys, count);
        }
    }

    private static IEnumerable<string> Values(RegistryNode node) => node.Children.SelectMany(c => Values(c).Prepend(c.Value));

    private static int Occurrences(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> word)
    {
        var count = 0;
        int at;
        while ((at = bytes.IndexOf(word)) >= 0)
        {
            count++;
            bytes = bytes[(at + word.Length)..];
        }

        return count;
    }

    private static bool Seen(byte[] row, int leaf) => (row[leaf >> 3] & (1 << (leaf & 7))) != 0;

    private static bool Lists(BspPortals portals, int leaf, int portal)
    {
        var record = portals.Leaves[leaf];
        for (var k = 0; k < record.PortalCount; k++)
        {
            if (portals.LeafPortals[record.FirstPortal + k] == portal)
            {
                return true;
            }
        }

        return false;
    }

    // The portal leaf of a point as SceneGraph_PVSGet finds it (MXR.dll 100C0F10): down from node 1 to
    // the first node with flag 1, front when n·p + d ≥ 0. Node 0, the shared solid leaf, has flag 1 in
    // most worlds and points to portal leaf 0, which sees nothing; -1 when the descent ends in a leaf
    // without the flag.
    private static int FindPortalLeaf(BspModel model, Vector3 point)
    {
        var index = 1;
        while (true)
        {
            var node = model.Nodes[index];
            if ((node.Flags & 1) != 0)
            {
                return node.PortalLeaf;
            }

            if (node.IsLeaf)
            {
                return -1;
            }

            var plane = model.Planes[node.Plane];
            index = Vector3.Dot(plane.Normal, point) + plane.D < 0 ? node.Back : node.Front;
        }
    }
}
