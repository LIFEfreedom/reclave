using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Reclave.Engine.Server.Navigation;
using Reclave.Formats.DataFiles;
using Reclave.Formats.Navigation;
using Reclave.Game.Server.Navigation;

namespace Reclave.XdfDump;

internal static partial class Program
{
    private static int NavGridCheck(string sbz1)
    {
        var worlds = 0; var grids = 0; var legacy = 0; var graphs = 0; long tiles = 0, planes = 0, nodes = 0, edges = 0;
        foreach (var path in FilesOf(Path.Combine(sbz1, "Worlds"), "*.xw", recursive: true).Order(StringComparer.OrdinalIgnoreCase))
        {
            using var file = DataFile.Open(path); worlds++;
            if (file.Find("NAVIGATIONGRID") is { } directory)
            {
                var version = NavigationGrid.Version(file, directory);
                if (version == 0x100) { legacy++; }
                else
                {
                    var grid = NavigationGrid.Read(file, directory); grids++; tiles += grid.TileCount; planes += grid.PlaneCount;
                    for (var i = 0; i < grid.PlaneCount; i++) { grid.DecodePlane(i); }
                    for (var i = 0; i < grid.TileCount; i++) { grid.DecodeTile(i); }
                    if (file.Find("NAVIGATIONGRAPH") is { } graphDirectory)
                    {
                        var graph = NavigationGraph.Read(file, graphDirectory); graphs++; nodes += graph.Nodes.Count; edges += graph.Edges.Count;
                        Require(graph.Nodes.All(n => n.Cell.X >= 0 && n.Cell.Y >= 0 && n.Cell.Z >= 0
                            && n.Cell.X < grid.Size.X && n.Cell.Y < grid.Size.Y && n.Cell.Z < grid.Size.Z), $"{path}: узел графа вне сетки");
                    }
                }
            }
            else { Require(file.Find("NAVIGATIONGRAPH") is null, $"{path}: граф без сетки"); }
        }
        Console.WriteLine(Invariant($"navgrid-check: {worlds} миров, {grids} сеток 0x200, {legacy} старых 0x100; {graphs} графов; {tiles} тайлов, {planes} плоскостей, {nodes} узлов, {edges} рёбер"));
        return 0;
    }

    private static (NavigationGrid Grid, NavigationGraph? Graph) ReadNavigation(string sbz1, string level)
    {
        using var file = DataFile.Open(Path.Combine(sbz1, "Worlds", Path.HasExtension(level) ? level : level + ".xw"));
        var grid = NavigationGrid.Read(file, file.Find("NAVIGATIONGRID") ?? throw new InvalidDataException($"Нет сетки {level}."));
        var graph = file.Find("NAVIGATIONGRAPH") is { } directory ? NavigationGraph.Read(file, directory) : null;
        return (grid, graph);
    }

    private static int NavCheck(string sbz1, string golden, string[] options)
    {
        if (options.Any(o => o is not ("--grid" or "--graph" or "--requests"))) { return Fail("nav-check: неизвестный параметр"); }
        if (options.Length == 0 || options.Contains("--grid", StringComparer.Ordinal)) { CheckGridGolden(sbz1, Path.Combine(golden, "grid.jsonl")); }
        if (options.Length == 0 || options.Contains("--graph", StringComparer.Ordinal)) { CheckGraphGolden(sbz1, Path.Combine(golden, "graph.jsonl")); }
        if (options.Length == 0 || options.Contains("--requests", StringComparer.Ordinal)) { CheckRequestsGolden(sbz1, Path.Combine(golden, "requests.jsonl")); }
        return 0;
    }

    private static void CheckGridGolden(string sbz1, string path)
    {
        var count = 0; string? level = null; GridSearch? search = null; double maxMs = 0;
        var maxExpanded = 0; long portions = 0;
        foreach (var line in File.ReadLines(path))
        {
            using var document = JsonDocument.Parse(line); var row = document.RootElement;
            var name = row.GetProperty("level").GetString()!;
            if (level != name)
            {
                if (level is not null) { Console.WriteLine(Invariant($"grid {level}: {count} записей совпали")); }
                level = name; var nav = ReadNavigation(sbz1, name);
                search = new GridSearch(new NavigationWorld(nav.Grid).Queries);
            }
            var input = row.GetProperty("size"); var expected = row.GetProperty("fixed");
            var body = new NavBody(input[0].GetSingle(), input[1].GetSingle(), input[2].GetSingle());
            var status = search!.Start(Vector(row.GetProperty("start")), Vector(row.GetProperty("goal")), body);
            var label = Invariant($"grid #{count + 1}, {level}, {row.GetProperty("size")}, budget={row.GetProperty("budget")}, max={row.GetProperty("maxtotal")}");
            Require(status == expected.GetProperty("est").GetInt32(), label + ": Start");
            var code = status;
            if (status == 0)
            {
                do
                {
                    var budget = row.GetProperty("budget").GetInt32(); var expanded = search.Expanded; var before = Stopwatch.GetTimestamp();
                    code = search.Step(ref budget, row.GetProperty("maxtotal").GetInt32());
                    maxMs = Math.Max(maxMs, Stopwatch.GetElapsedTime(before).TotalMilliseconds);
                    maxExpanded = Math.Max(maxExpanded, search.Expanded - expanded); portions++;
                } while (code == 1);
            }
            Require(code == expected.GetProperty("code").GetInt32(), label + Invariant($": code {code} != {expected.GetProperty("code")}"));
            Require(search.Issued == expected.GetProperty("issued").GetInt32(), label + ": issued");
            if (expected.GetProperty("nodes_hash").ValueKind != JsonValueKind.Null)
            {
                var text = new StringBuilder();
                foreach (var n in search.Nodes)
                {
                    text.Append(n.Cell.X == -12345 ? "X" : Invariant($"{n.Cell.X},{n.Cell.Y},{n.Cell.Z},{n.G},{n.H},{n.Flags},{n.ZFraction},{n.Vx},{n.Vy},{n.Vz};"));
                }
                Require(Sha1(Encoding.ASCII.GetBytes(text.ToString())) == expected.GetProperty("nodes_hash").GetString(), label + ": nodes_hash");
            }
            var result = search.Result(true);
            CheckPoints(result.Points, expected.GetProperty("points"), label);
            // grid_run пишет стоимость только полного пути; запросы отдельно проверяют стоимость частичного.
            Require((code == 0 ? result.Cost : 0) == expected.GetProperty("cost").GetInt32()
                && result.First == expected.GetProperty("first").GetInt32(), label + ": cost/first");
            count++;
        }
        Require(count > 0, $"Пустой эталон {path}");
        Console.WriteLine(Invariant($"nav-check grid: {count}/{count}, {portions} порций, максимум {maxExpanded} раскрытий; худшая порция {maxMs:F3} мс"));
    }

    private static void CheckPoints(IReadOnlyList<NavPoint> points, JsonElement expected, string label)
    {
        Require(points.Count == expected.GetArrayLength(), label + Invariant($": points count {points.Count} != {expected.GetArrayLength()}"));
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i]; var e = expected[i];
            Require(p.Cell == Cell(e[0]) && p.Flags == e[1].GetInt32() && p.Sx == e[2].GetInt32() && p.Sy == e[3].GetInt32(), label + Invariant($": point #{i}, {p} != {e}"));
            var v = Vector(e[4]);
            Require(Math.Abs(p.Position.X - v.X) <= 0.001f && Math.Abs(p.Position.Y - v.Y) <= 0.001f && Math.Abs(p.Position.Z - v.Z) <= 0.001f, label + ": position");
        }
    }
    private static void CheckGraphGolden(string sbz1, string path)
    {
        var count = 0; string? level = null; GraphSearch? graph = null;
        foreach (var line in File.ReadLines(path))
        {
            using var document = JsonDocument.Parse(line); var row = document.RootElement;
            var name = row.GetProperty("level").GetString()!;
            if (level != name)
            {
                if (level is not null) { Console.WriteLine(Invariant($"graph {level}: {count} записей совпали")); }
                level = name; var nav = ReadNavigation(sbz1, name);
                graph = new GraphSearch(nav.Graph!, nav.Grid.Size);
            }
            var label = Invariant($"graph #{count + 1}, {level}");
            switch (row.GetProperty("kind").GetString())
            {
                case "graph-near":
                    CheckInts(graph!.Near(Cell(row.GetProperty("cell"))), row.GetProperty("fixed"), label + ": near"); break;
                case "graph-mutate":
                    var op = row.GetProperty("op"); var from = op[1].GetInt32(); var to = op[2].GetInt32();
                    if (op[0].GetString() == "disable") { graph!.Disable(from, to); }
                    else { graph!.SetCost(from, to, op[3].GetInt32()); }
                    Require(Sha1(graph.EdgeStates.ToArray()) == row.GetProperty("states_hash").GetString(), label + ": states_hash"); break;
                case "graph-search": CheckGraphRun(graph!, row, label); break;
                case "graph-misc": CheckGraphMisc(graph!, row, label); break;
                default: throw new InvalidDataException(label + ": неизвестная запись");
            }
            count++;
        }
        Require(count > 0, $"Пустой эталон {path}");
        Console.WriteLine(Invariant($"nav-check graph: {count}/{count}"));
    }
    private static void CheckGraphRun(GraphSearch graph, JsonElement row, string label)
    {
        var expected = row.GetProperty("fixed"); var fb = row.GetProperty("fallback");
        var fallback = fb.ValueKind == JsonValueKind.Null ? [] : Ints(fb);
        var index = graph.Start(row.GetProperty("frm").GetInt32(), row.GetProperty("to").GetInt32(), fallback, limit: row.GetProperty("flimit").GetInt32());
        Require(index == expected.GetProperty("inst").GetInt32(), label + ": inst");
        if (index < 0) { return; }
        var slices = row.GetProperty("slices");
        var budgets = slices.ValueKind == JsonValueKind.Null ? new List<int> { row.GetProperty("budget").GetInt32() } : Ints(slices).ToList();
        var steps = expected.GetProperty("steps"); var step = 0;
        for (var i = 0; i < budgets.Count; i++)
        {
            var budget = budgets[i]; var code = graph.Step(index, ref budget, out var hit, fallback.Length > 0);
            Require(step < steps.GetArrayLength(), label + ": лишний шаг"); var e = steps[step++];
            Require(code == e[0].GetInt32() && budget == e[1].GetInt32() && hit == NullableInt(e[2])
                && graph.State(index) == e[3].GetInt32() && graph.Nodes(index).Count == e[4].GetInt32()
                && graph.ResultIndex(index) == NullableInt(e[5]), label + ": step");
            if (code == 2) { budgets.AddRange([5, 5, 5]); }
            if (code is not (2 or 3)) { break; }
        }
        Require(step == steps.GetArrayLength(), label + ": steps count");
        var pool = expected.GetProperty("pool"); Require(graph.Nodes(index).Count == pool.GetArrayLength(), label + ": pool count");
        for (var i = 0; i < pool.GetArrayLength(); i++)
        {
            var n = graph.Nodes(index)[i]; var e = pool[i];
            Require(n.Node == e[0].GetInt32() && n.Parent == NullableInt(e[1]) && n.G == e[2].GetInt32() && n.H == e[3].GetInt32(), label + ": pool");
        }
        CheckGraphPath(graph.Result(index), expected.GetProperty("full"), label + ": full");
        CheckGraphPath(graph.Result(index, true), expected.GetProperty("partial"), label + ": partial");
        foreach (var probe in expected.GetProperty("path_to").EnumerateArray())
        { CheckGraphPath(graph.PathTo(index, probe[0].GetInt32()), probe, label + ": path_to", 1); }
        graph.Release(index, 7);
    }
    private static void CheckGraphMisc(GraphSearch graph, JsonElement row, string label)
    {
        foreach (var probe in row.GetProperty("nodecell").EnumerateArray())
        { Require(graph.NodeCell(probe[0].GetInt32()) == Cell(probe[1]), label + ": nodecell"); }
        var nn = graph.Graph.Nodes.Count;
        var matrix = new[] { graph.Start(-1, 0), graph.Start(0, nn), graph.Start(0, nn - 1), graph.Start(0, nn - 1), graph.Start(0, nn - 1) };
        CheckInts(matrix, row.GetProperty("start_matrix"), label + ": start_matrix");
        graph.Release(0, 5);
        var ids = new[] { graph.Start(0, Math.Min(1, nn - 1), id: 5), graph.Start(0, Math.Min(1, nn - 1), id: 6) };
        CheckInts(ids, row.GetProperty("start_id"), label + ": start_id");
        graph.Release(0, 7); graph.Release(1, 7);
    }
    private static void CheckGraphPath(int[]? path, JsonElement e, string label, int offset = 0)
    { Require((path is not null) == e[offset].GetBoolean(), label + ": ok"); CheckInts(path ?? [], e[offset + 1], label); }
    private static void CheckInts(IReadOnlyList<int> actual, JsonElement expected, string label) => Require(actual.SequenceEqual(Ints(expected)), label);
    private static int[] Ints(JsonElement value) => [.. value.EnumerateArray().Select(v => v.GetInt32())];
    private static int NullableInt(JsonElement value) => value.ValueKind == JsonValueKind.Null ? -1 : value.GetInt32();
    private static NavCell Cell(JsonElement value) => new(value[0].GetInt32(), value[1].GetInt32(), value[2].GetInt32());
    private static System.Numerics.Vector3 Vector(JsonElement value) => new(value[0].GetSingle(), value[1].GetSingle(), value[2].GetSingle());
    private static void Require(bool condition, string message) { if (!condition) { throw new InvalidDataException(message); } }

    private sealed class RequestReplay(JsonElement row, PathRequest request, System.Numerics.Vector3 snap, bool good)
    {
        public JsonElement Row { get; } = row;
        public PathRequest Request { get; } = request;
        public System.Numerics.Vector3 Snap { get; } = snap;
        public bool Good { get; } = good;
        public int Code { get; set; }
        public int Ticks { get; set; }
        public int Waits { get; set; }
    }
    private static void CheckRequestsGolden(string sbz1, string path)
    {
        var count = 0; string? part = null; PathfindingWorld? world = null;
        double maxMs = 0; long maxGridExpanded = 0;
        using var reader = new StreamReader(path);
        while (reader.ReadLine() is { } line)
        {
            using var document = JsonDocument.Parse(line); var row = document.RootElement;
            var level = row.GetProperty("level").GetString()!;
            var set = row.GetProperty("set").GetString()!;
            var group = set is "hold" or "patrol" ? "beh" : set;
            var key = level + "/" + group;
            if (part != key)
            {
                if (part is not null) { Console.WriteLine(Invariant($"requests {part}: {count} записей совпали")); }
                part = key; var nav = ReadNavigation(sbz1, level);
                world = new PathfindingWorld(new NavigationWorld(nav.Grid, nav.Graph is { Nodes.Count: > 0 } ? nav.Graph : null));
            }
            var sub = row.TryGetProperty("sub", out var value) ? value.GetString() : null;
            var wave = sub?.StartsWith("wave", StringComparison.Ordinal) == true;
            var rows = new List<JsonElement> { row.Clone() };
            if (wave)
            {
                var members = sub!.StartsWith("wave4", StringComparison.Ordinal) ? 4 : 8;
                for (var i = 1; i < members; i++)
                {
                    using var next = JsonDocument.Parse(reader.ReadLine() ?? throw new InvalidDataException("Оборвана волна запросов."));
                    var member = next.RootElement;
                    Require(member.GetProperty("sub").GetString() == sub && member.GetProperty("level").GetString() == level, "Смешанная волна запросов");
                    rows.Add(member.Clone());
                }
            }
            var cases = rows.Select(r => MakeRequest(world!, r)).ToArray();
            foreach (var replay in cases)
            {
                replay.Code = replay.Good ? TimedRequestStep(world!, replay, true, ref maxMs, ref maxGridExpanded) : -4;
                replay.Ticks = wave ? 1 : replay.Good ? 1 : 0;
            }
            if (wave)
            {
                for (var round = 0; round < 300 && cases.Any(c => c.Code is 1 or 2); round++)
                {
                    world!.Navigation.Tick++;
                    foreach (var replay in cases.Where(c => c.Code is 1 or 2))
                    { if (replay.Code == 2) { replay.Waits++; } replay.Code = TimedRequestStep(world, replay, false, ref maxMs, ref maxGridExpanded); replay.Ticks++; }
                }
            }
            else
            {
                var replay = cases[0];
                while (replay.Code is 1 or 2 && replay.Ticks < 300)
                { if (replay.Code == 2) { replay.Waits++; } world!.Navigation.Tick++; replay.Code = TimedRequestStep(world, replay, false, ref maxMs, ref maxGridExpanded); replay.Ticks++; }
            }
            foreach (var replay in cases)
            {
                var label = Invariant($"request #{count + 1}, {key}, uid={replay.Request.Owner}");
                CheckRequest(replay, label);
                if (replay.Row.GetProperty("follow").ValueKind != JsonValueKind.Null)
                { CheckFollow(replay.Request.Follow(), replay.Snap, replay.Row.GetProperty("follow"), label); }
                replay.Request.Release();
                count++;
            }
        }
        Require(count > 0, $"Пустой эталон {path}");
        Console.WriteLine(Invariant($"nav-check requests: {count}/{count}, худший New/Update {maxMs:F3} мс, максимум {maxGridExpanded} раскрытий сетки за вызов (с записью трассы)"));
    }
    private static int TimedRequestStep(PathfindingWorld world, RequestReplay replay, bool start, ref double maxMs, ref long maxGridExpanded)
    {
        var expanded = world.Navigation.GridExpansions; var before = Stopwatch.GetTimestamp();
        var code = start ? replay.Request.New(replay.Snap, Vector(replay.Row.GetProperty("goal"))) : replay.Request.Update();
        maxMs = Math.Max(maxMs, Stopwatch.GetElapsedTime(before).TotalMilliseconds);
        maxGridExpanded = Math.Max(maxGridExpanded, world.Navigation.GridExpansions - expanded);
        return code;
    }
    private static RequestReplay MakeRequest(PathfindingWorld world, JsonElement row)
    {
        var body = row.GetProperty("body");
        var request = new PathRequest(world, row.GetProperty("uid").GetInt32(),
            new NavBody(body[0].GetSingle(), body[1].GetSingle(), body[2].GetSingle(), row.GetProperty("step").GetSingle(), row.GetProperty("descent").GetSingle()),
            priority: row.GetProperty("prio").GetByte(), partial: row.GetProperty("partial").GetInt32() != 0) { Capture = true };
        var snap = world.Navigation.Queries.Snap(Vector(row.GetProperty("start")));
        if (snap == new System.Numerics.Vector3(float.MaxValue)) { snap = world.Navigation.Queries.Snap(Vector(row.GetProperty("start")), 20, 0); }
        return new(row, request, snap, snap != new System.Numerics.Vector3(float.MaxValue));
    }
    private static void CheckRequest(RequestReplay replay, string label)
    {
        var row = replay.Row; var req = replay.Request;
        Require(replay.Good == row.GetProperty("snap_ok").GetBoolean() && replay.Snap == Vector(row.GetProperty("snap")), label + ": snap");
        Require(replay.Code == row.GetProperty("code").GetInt32(), label + Invariant($": code {replay.Code} != {row.GetProperty("code")}"));
        Require(replay.Ticks == row.GetProperty("ticks").GetInt32(), label + Invariant($": ticks {replay.Ticks} != {row.GetProperty("ticks")}"));
        if (row.TryGetProperty("waits", out var waits)) { Require(replay.Waits == waits.GetInt32(), label + ": waits"); }
        CheckInts(req.Phases.Order().ToArray(), row.GetProperty("phases"), label + ": phases");
        CheckInts(req.GraphPath, row.GetProperty("graphpath"), label + ": graphpath");
        CheckNavPath(req.GridPath, row.GetProperty("gridpath"), label + ": gridpath");
        var legs = row.GetProperty("legs"); Require(req.Legs.Count == legs.GetArrayLength(), label + ": legs count");
        for (var i = 0; i < req.Legs.Count; i++)
        {
            var actual = req.Legs[i]; var e = legs[i]; var tag = label + Invariant($": leg#{i}");
            Require(actual.From == Vector(e.GetProperty("frm")) && actual.To == Vector(e.GetProperty("to"))
                && actual.Code == e.GetProperty("code").GetInt32() && actual.Limit == e.GetProperty("maxexp").GetInt32(), tag + ": input/code");
            var slices = e.GetProperty("slices"); Require(actual.Slices.Count == slices.GetArrayLength(), tag + ": slices count");
            for (var j = 0; j < actual.Slices.Count; j++)
            { Require(actual.Slices[j] == (slices[j][0].GetInt32(), slices[j][1].GetInt32()), tag + ": slice"); }
            var pool = e.GetProperty("pool"); Require(actual.Nodes.Count == pool.GetArrayLength(), tag + ": pool count");
            for (var j = 0; j < actual.Nodes.Count; j++)
            {
                var n = actual.Nodes[j]; var p = pool[j];
                if (p.ValueKind == JsonValueKind.Null) { Require(n.Cell.X == -12345, tag + ": dead node"); continue; }
                Require(n.Cell == new NavCell(p[0].GetInt32(), p[1].GetInt32(), p[2].GetInt32())
                    && n.G == p[3].GetInt32() && n.H == p[4].GetInt32() && n.Flags == p[5].GetInt32()
                    && n.ZFraction == p[6].GetInt32() && n.Vx == p[7].GetInt32() && n.Vy == p[8].GetInt32() && n.Vz == p[9].GetInt32(), tag + ": node");
            }
            CheckNavPath(actual.Path, e, tag);
        }
        var runs = row.GetProperty("runs"); Require(req.Runs.Count == runs.GetArrayLength(), label + ": runs count");
        for (var i = 0; i < req.Runs.Count; i++)
        {
            var actual = req.Runs[i]; var e = runs[i]; var tag = label + Invariant($": run#{i}");
            Require(actual.From == e.GetProperty("frm").GetInt32() && actual.To == e.GetProperty("to").GetInt32()
                && actual.Limit == e.GetProperty("flimit").GetInt32() && actual.Instance == e.GetProperty("inst").GetInt32(), tag + ": input/inst");
            var steps = e.GetProperty("steps"); Require(actual.Steps.Count == steps.GetArrayLength(), tag + ": steps count");
            for (var j = 0; j < actual.Steps.Count; j++)
            { Require(actual.Steps[j] == (steps[j][0].GetInt32(), NullableInt(steps[j][1]), steps[j][2].GetInt32()), tag + ": step"); }
        }
    }
    private static void CheckNavPath(NavPath path, JsonElement row, string label)
    {
        CheckPoints(path.Points, row.GetProperty("points"), label);
        Require(path.Cost == row.GetProperty("cost").GetInt32() && path.First == row.GetProperty("first").GetInt32(), label + ": cost/first");
    }
    private static void CheckFollow(PathFollow follow, System.Numerics.Vector3 start, JsonElement expected, string label)
    {
        var current = start; var waits = 0; var advances = 0; var index = 0; var outcome = "step-cap";
        var seen = new HashSet<(double X, double Y, double Z, int Graph, int Point)>();
        var points = expected.GetProperty("points");
        for (var step = 0; step < 4600; step++)
        {
            var next = follow.Next(current);
            Require(index < points.GetArrayLength(), label + ": extra follow point"); var p = points[index++];
            Require(next.Code == p.GetProperty("code").GetInt32() && next.Flags == p.GetProperty("flag").GetInt32()
                && next.Arrival == (p.GetProperty("arrival").GetInt32() != 0) && Near(next.Position, Vector(p.GetProperty("point"))), label + Invariant($": follow#{index - 1}, {next} != {p}"));
            if (next.Arrival) { outcome = "arrived"; break; }
            if (next.Code == 5 && !follow.HasLazySearch) { outcome = "fail"; break; }
            if (next.Code == 5 || (next.Code == 3 && follow.HasLazySearch))
            { if (++waits > 4000) { outcome = "leg-cap"; break; } continue; }
            var key = (Math.Round((double)next.Position.X, 1), Math.Round((double)next.Position.Y, 1), Math.Round((double)next.Position.Z, 1), follow.GraphIndex, follow.PointIndex);
            if (!seen.Add(key)) { outcome = "stuck-loop"; break; }
            current = next.Position; if (next.Code != 3) { advances++; }
            if (advances >= 600) { break; }
        }
        Require(index == points.GetArrayLength() && outcome == expected.GetProperty("outcome").GetString(), label + ": follow outcome");
        // Драйвер эталона освобождает запрос, но не Clear следования: сохраняем его дисциплину при сверке.
    }
    private static bool Near(System.Numerics.Vector3 a, System.Numerics.Vector3 b) =>
        Math.Abs((double)a.X - b.X) <= 0.001 && Math.Abs((double)a.Y - b.Y) <= 0.001 && Math.Abs((double)a.Z - b.Z) <= 0.001;

    // SHA-1 — формат исследовательского корпуса, только контроль совпадения данных.
    private static string Sha1(byte[] bytes) => Convert.ToHexStringLower(SHA1.HashData(bytes));
}
