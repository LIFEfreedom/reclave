using Reclave.Formats.DataFiles;
using Reclave.Formats.Models;
using Reclave.Formats.Registry;
using Reclave.Formats.Surfaces;
using Reclave.Formats.Worlds;
using Reclave.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Numerics = System.Numerics;

namespace Reclave.LevelViewer;

/// <summary>
/// The .xmd models that level objects place (analysis/formats/xmd.md): the objects the engine
/// creates for them (TemplateLibrary.Spawn, template blocks included) of the classes model,
/// animmodel and engine_path whose MODEL key names a file under Sbz1\Models; values with ':' and
/// fire/smoke/leafdripper/flare are procedural models and are skipped. Each model is placed with
/// its object's matrix (ObjectPlacement: p_world = p · Rx·Ry·Rz + ORIGIN for ANGLES). Level of
/// detail 0 only, first vertex frame only.
/// </summary>
internal static class ModelScene
{
    private static readonly HashSet<string> Classes = new(StringComparer.OrdinalIgnoreCase) { "model", "animmodel", "engine_path" };
    private static readonly HashSet<string> Procedural = new(StringComparer.OrdinalIgnoreCase) { "fire", "smoke", "leafdripper", "flare" };

    public static List<MeshBatch> Build(GraphicsDevice device, World world, TemplateLibrary templates, string modelsDirectory, TextureCache textures, Texture2D white, MaterialStateCache states, LightProbe probe, out int instances)
    {
        var models = new Dictionary<string, XmdModel?>(StringComparer.OrdinalIgnoreCase);
        var materials = new Dictionary<(string, int), SurfaceMaterial>();
        var groups = new Dictionary<SurfaceMaterial, List<LayerVertex>>();
        instances = 0;
        foreach (var spawned in world.Objects.SelectMany(templates.Spawn))
        {
            if (!Classes.Contains(spawned.ClassName))
            {
                continue;
            }

            var name = spawned.Keys.GetValue("MODEL")?.Trim();
            if (string.IsNullOrEmpty(name) || name.Contains(':') || Procedural.Contains(name))
            {
                continue;
            }

            var path = name + ".xmd";
            if (!models.TryGetValue(path, out var model))
            {
                // The data separates folders with '\' and names files in any case (ReviewV12 R12-2).
                model = DataPath.Find(modelsDirectory, path) is { } file ? TryOpen(file) : null;
                models[path] = model;
            }

            if (model is null)
            {
                continue;
            }

            var m = spawned.Transform;
            var transform = new Matrix(m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44);
            var light = new Color(probe.Sample(transform.Translation + new Vector3(0, 0, 8)));
            var mesh = model.Levels[0];
            foreach (var cluster in mesh.Clusters)
            {
                if (!materials.TryGetValue((path, cluster.Surface), out var material))
                {
                    material = new SurfaceMaterial(mesh.Surfaces[cluster.Surface], textures, white, states);
                    materials[(path, cluster.Surface)] = material;
                }

                if (material.Hidden)
                {
                    continue;
                }

                if (!groups.TryGetValue(material, out var list))
                {
                    list = [];
                    groups[material] = list;
                }

                foreach (var index in cluster.Indices)
                {
                    var p = cluster.Positions[index];
                    var n = cluster.Normals[index];
                    var uv = cluster.TextureCoordinates[index];
                    list.Add(new LayerVertex(
                        Vector3.Transform(new Vector3(p.X, p.Y, p.Z), transform),
                        Vector3.TransformNormal(new Vector3(n.X, n.Y, n.Z), transform),
                        new Vector2(uv.X, uv.Y),
                        Vector2.Zero,
                        light));
                }
            }

            instances++;
        }

        var batches = new List<MeshBatch>();
        foreach (var (material, vertices) in groups)
        {
            var buffer = new VertexBuffer(device, LayerVertex.VertexDeclaration, vertices.Count, BufferUsage.WriteOnly);
            buffer.SetData(vertices.ToArray());
            batches.Add(new MeshBatch(material, -1, buffer, vertices.Count / 3, BoundingBox.CreateFromPoints(vertices.Select(vertex => vertex.Position)), Vector2.One));
        }

        return batches;
    }

    private static XmdModel? TryOpen(string path)
    {
        try
        {
            return XmdModel.Open(path);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }
}
