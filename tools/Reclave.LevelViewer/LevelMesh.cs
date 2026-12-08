using System.Globalization;
using Reclave.Formats.Registry;
using Reclave.Formats.Worlds;
using Reclave.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Numerics = System.Numerics;

namespace Reclave.LevelViewer;

/// <summary>
/// The BSP models of a world as the viewer draws them (BspMeshBuilder): model 0 is the level; the
/// others are drawn where objects put them (BSPMODELINDEX, ORIGIN), unless the object's class never
/// draws its model. Layout: analysis/formats/bsp.md.
/// </summary>
internal sealed class LevelMesh : IDisposable
{
    // Classes to which BSPMODELINDEX is only a volume. The client draws an object only through its
    // class's OnClientRender (client static 6, called by GameWorld.dll 100D2110); for these classes
    // it is CWObject's empty one (GameClasses.dll 10033A50), for trigger_ext and trigger_waterjump a
    // light switch (1006BBE0). areainfo, an AI area box, also keeps the model out of its model slots
    // (10080410). func_door is not a class in this build, so the engine creates no object. The
    // levels name these classes directly, never through a template.
    private static readonly HashSet<string> UndrawnClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "areainfo", "darkzone", "fleezone", "func_door", "trigger", "trigger_accpad", "trigger_aidie",
        "trigger_checkpoint", "trigger_damage", "trigger_destroy", "trigger_ext", "trigger_message",
        "trigger_teleport", "trigger_waterjump",
    };

    private readonly List<MeshBatch> _batches = [];

    private LevelMesh(BoundingBox bounds)
    {
        Bounds = bounds;
    }

    public IReadOnlyList<MeshBatch> Batches => _batches;

    public BoundingBox Bounds { get; }

    public int Faces { get; private set; }

    public int SplineFaces { get; private set; }

    public int Triangles { get; private set; }

    /// <summary>Faces of surfaces that are never drawn (tool surfaces, invisible).</summary>
    public int Hidden { get; private set; }

    public static LevelMesh Build(GraphicsDevice device, World world, MaterialLibrary materials, LightmapPages pages, float splineDetail)
    {
        var builder = new BspMeshBuilder(materials, pages, splineDetail);
        foreach (var (model, offset) in Instances(world))
        {
            builder.Add(model, offset);
        }

        var mesh = new LevelMesh(builder.Bounds) { Faces = builder.Faces, SplineFaces = builder.SplineFaces, Hidden = builder.Hidden };
        mesh.Add(builder.Build(device));
        return mesh;
    }

    /// <summary>Adds batches built elsewhere (the placed models).</summary>
    public void Add(IEnumerable<MeshBatch> batches)
    {
        foreach (var batch in batches)
        {
            _batches.Add(batch);
            Triangles += batch.Triangles;
        }
    }

    public void Dispose()
    {
        foreach (var batch in _batches)
        {
            batch.Vertices.Dispose();
        }

        _batches.Clear();
    }

    /// <summary>Eye position of the first INFO_PLAYER_START with an ORIGIN, if any.</summary>
    public static Vector3? PlayerStart(World world) =>
        world.Objects.FirstOrDefault(o =>
            string.Equals(o.GetValue("CLASSNAME"), "INFO_PLAYER_START", StringComparison.OrdinalIgnoreCase) && o.Find("ORIGIN") is not null) is { } start
            ? Xna(ObjectPlacement.ParseVector(start.GetValue("ORIGIN"))) + new Vector3(0, 0, 56)
            : null;

    private static Vector3 Xna(Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    private static IEnumerable<(BspModel Model, Vector3 Offset)> Instances(World world)
    {
        if (world.Models.Count > 0)
        {
            yield return (world.Models[0], Vector3.Zero);
        }

        foreach (var o in world.Objects)
        {
            if (int.TryParse(o.GetValue("BSPMODELINDEX"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) &&
                index > 0 && index < world.Models.Count && !UndrawnClasses.Contains(o.GetValue("CLASSNAME") ?? ""))
            {
                yield return (world.Models[index], Xna(ObjectPlacement.ParseVector(o.GetValue("ORIGIN"))));
            }
        }
    }
}
