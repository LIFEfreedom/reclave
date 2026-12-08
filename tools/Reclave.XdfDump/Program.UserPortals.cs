using System.Diagnostics;
using System.Numerics;
using System.Text.Json.Nodes;
using Reclave.Engine;
using Reclave.Engine.Server;
using Reclave.Engine.Client;
using Reclave.Game.Client;
using Reclave.Formats.Registry;
using Reclave.Game.Server;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int UserPortalCheck(string directory, string output)
    {
        var files = new ResourceManager(directory);
        var classes = new ServerClassRegistry(); GameServerClasses.Register(classes);
        var worlds = new JsonArray(); var samples = new JsonArray(); var states = new JsonArray();
        var distanceCases = new JsonArray();
        var clientClasses = new ClientClassRegistry(); GameClientClasses.Register(clientClasses);
        var worldRoot = Path.Combine(directory, "Worlds");
        foreach (var path in Directory.EnumerateFiles(worldRoot, "*.xw", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetRelativePath(worldRoot, path);
            var file = files.GetWorld(name)!;
            var sources = file.Objects.SelectMany(node => files.Templates.Spawn(node)).Where(s => s.ClassName.Equals("Func_UserPortal", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (sources.Length == 0) continue;
            var world = new ServerWorld(classes, files, new ServerOptions { Seed = 1, PauseUntilLoaded = false });
            world.ChangeWorld(name);
            var objects = world.Objects.OfType<UserPortalObject>().ToArray();
            Require(objects.Length == sources.Length, "Порталы не созданы: " + name);
            var rows = new JsonArray();
            foreach (var obj in objects)
            {
                if (obj.Core.Anim1 != short.MaxValue)
                {
                    var client = new ClientWorld(clientClasses, files);
                    var copy = client.CreateClientObject("Func_UserPortal", world.WorldMatrix(obj.Index))!;
                    copy.Core = obj.Core; copy.Core.Anim2 = 1;
                    var sink = new PortalProbeSink(); var distance = Math.Abs((int)obj.Core.Anim1);
                    var checks = new JsonArray();
                    foreach (var step in new[] { 0, distance, distance + 1 })
                    {
                        client.Render(sink, copy.WorldMatrix.Translation + (Vector3.UnitX * step));
                        Require(sink.Open == (step <= distance), "Дистанция портала: " + name);
                        checks.Add((JsonNode)new JsonObject { ["Step"] = step, ["Open"] = sink.Open });
                    }
                    distanceCases.Add((JsonNode)new JsonObject { ["World"] = name, ["Index"] = obj.Index, ["Distance"] = obj.Core.Anim1, ["Checks"] = checks });
                }
                rows.Add((JsonNode)new JsonObject { ["Index"] = obj.Index, ["Name"] = obj.Name, ["Number"] = obj.Core.Anim0,
                    ["Distance"] = obj.Core.Anim1, ["StateAfterSpawn"] = obj.Core.Anim2 });
            }
            worlds.Add((JsonNode)new JsonObject { ["World"] = name, ["Objects"] = rows });
            var model = file.Models[0];
            if (WorldVisibility.Of(model) is not { } visibility) continue;
            var view = new PortalView(model);
            foreach (var portal in model.Portals!.Portals.Where(p => p.UserPortal > 0))
            {
                var center = Vector3.Zero;
                for (var i = 0; i < portal.VertexCount; i++) center += model.Vertices[model.VertexIndices[portal.FirstIndex + i]];
                center /= portal.VertexCount;
                var normal = model.Planes[portal.Plane].Normal;
                foreach (var sign in new[] { 1, -1 })
                {
                    var eye = center + (normal * (32 * sign));
                    if (visibility.LeafOf(eye) < 0) continue;
                    var up = MathF.Abs(normal.Z) > 0.9f ? Vector3.UnitY : Vector3.UnitZ;
                    var projection = Matrix4x4.CreateLookAt(eye, center, up) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 16f / 9, 1, 4096);
                    var cases = new JsonArray();
                    foreach (var open in new[] { true, false, true })
                    {
                        view.SetState(portal.UserPortal, open); view.Update(eye, projection);
                        var leaves = new JsonArray();
                        for (var i = 1; i < view.VisibleLeaves.Length; i++) if (view.VisibleLeaves[i]) leaves.Add((JsonNode?)JsonValue.Create(i));
                        var start = Stopwatch.GetTimestamp();
                        for (var i = 0; i < 20; i++) view.Update(eye, projection);
                        cases.Add((JsonNode)new JsonObject { ["Open"] = open, ["Leaves"] = leaves,
                            ["Faces"] = view.VisibleFaces.Count(value => value), ["Tested"] = view.TestedPortals,
                            ["MeanCpuMs"] = Stopwatch.GetElapsedTime(start).TotalMilliseconds / 20 });
                    }
                    Require(JsonNode.DeepEquals(cases[0]!["Leaves"], cases[2]!["Leaves"]), "Возврат портала: " + name);
                    samples.Add((JsonNode)new JsonObject { ["World"] = name, ["Portal"] = portal.UserPortal, ["Side"] = sign,
                        ["Eye"] = new JsonArray(eye.X, eye.Y, eye.Z), ["Center"] = new JsonArray(center.X, center.Y, center.Z), ["Cases"] = cases });
                }
            }
        }
        var probe = new ServerWorld(classes, files, new ServerOptions { PauseUntilLoaded = false }); probe.ChangeWorld("Campaign");
        var keys = new RegistryNode("probe", ""); keys.SetValue("CLASSNAME", "Func_UserPortal");
        var target = probe.Create(keys, Matrix4x4.Identity);
        foreach (var (code, value, sender) in PortalMessages())
        {
            probe.Send(target, new ObjectMessage(code, value, 0, sender));
            states.Add((JsonNode)new JsonObject { ["Code"] = code, ["Value"] = value, ["Sender"] = sender, ["State"] = probe[target]!.Core.Anim2 });
        }
        File.WriteAllText(output, new JsonObject { ["Worlds"] = worlds, ["Samples"] = samples, ["Messages"] = states, ["DistanceCases"] = distanceCases }.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Func_UserPortal: {worlds.Count} миров, {worlds.Sum(w => w!["Objects"]!.AsArray().Count)} объектов, {samples.Count} видов, {states.Count} сообщений.");
        return 0;
    }

    private sealed class PortalProbeSink : IRenderSink
    {
        public bool Open;
        public void SetUserPortal(int portal, bool open) => Open = open;
        public void AddWorld(int model) { }
        public void AddSky(int model, int flags) { }
        public void SetFog(in ViewFog fog) { }
        public void AddModel(int model, in Matrix4x4 matrix, in ModelAnimation animation, float alpha = 1) { }
        public void AddSkinnedModel(int instance, int model, ReadOnlySpan<Matrix4x4> nodes, Vector3 origin, float alpha = 1) { }
    }

    private static IEnumerable<(int Code, int Value, int Sender)> PortalMessages()
    {
        foreach (var value in new[] { 2, 3, -1, 0 }) yield return (0x110, value, 0);
        for (var i = 10; i < 14; i++) yield return (0x201, 0, i);
        yield return (0x201, 1, 14);
        yield return (0x200, 1, 10); yield return (0x200, 1, 11);
        yield return (0x200, 0, 10); yield return (0x110, 0, 99);
        yield return (0x110, 2, 11); yield return (0x200, 1, 12);
        yield return (0x201, 0, 12); yield return (0x200, 0, 12);
    }
}
